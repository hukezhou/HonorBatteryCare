using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace BatteryCare
{
    public sealed class ScrcpyDevice
    {
        public string Serial;
        public string State;
        public string Model;

        public bool IsAuthorized
        {
            get { return string.Equals(State, "device", StringComparison.OrdinalIgnoreCase); }
        }

        public bool IsWireless
        {
            get { return !string.IsNullOrEmpty(Serial) && Serial.IndexOf(':') >= 0; }
        }

        public override string ToString()
        {
            string name = string.IsNullOrWhiteSpace(Model) ? "Android 设备" : Model;
            string state;
            if (IsAuthorized) state = IsWireless ? "无线已授权" : "已授权";
            else if (string.Equals(State, "unauthorized", StringComparison.OrdinalIgnoreCase))
                state = IsWireless ? "无线未授权调试" : "未授权调试";
            else if (string.Equals(State, "offline", StringComparison.OrdinalIgnoreCase)) state = "离线";
            else state = State;
            return name + " · " + state + " (" + Serial + ")";
        }
    }

    public sealed class ScrcpyEnvironment
    {
        public string ScrcpyPath;
        public string AdbPath;
        public string Directory;
        public string Version;
        public string Error;

        public bool IsValid
        {
            get { return !string.IsNullOrEmpty(ScrcpyPath) && File.Exists(ScrcpyPath); }
        }

        public bool HasAdb
        {
            get { return !string.IsNullOrEmpty(AdbPath) && File.Exists(AdbPath); }
        }
    }

    public sealed class ScrcpyProbeResult
    {
        public ScrcpyEnvironment Environment = new ScrcpyEnvironment();
        public List<ScrcpyDevice> Devices = new List<ScrcpyDevice>();
        public string Error;
    }

    public sealed class WirelessDiscoveryResult
    {
        public List<ScrcpyDevice> Devices = new List<ScrcpyDevice>();
        public List<ScrcpyDevice> UnauthorizedDevices = new List<ScrcpyDevice>();
        public string Error;
        public string Detail;
    }

    /// <summary>
    /// 查找并调用外部安装的 scrcpy / adb，用于 USB 或无线手机投屏。
    /// BatteryCare 不打包 scrcpy；它通过 winget 或手动安装后自动发现。
    /// </summary>
    public static class ScrcpyService
    {
        private static readonly object LogLock = new object();

        public static ScrcpyEnvironment FindEnvironment(string configuredPath)
        {
            var env = new ScrcpyEnvironment();
            string scrcpy = null;

            try
            {
                if (!string.IsNullOrWhiteSpace(configuredPath) &&
                    string.Equals(Path.GetFileName(configuredPath.Trim().Trim('"')), "scrcpy.exe", StringComparison.OrdinalIgnoreCase) &&
                    File.Exists(configuredPath.Trim().Trim('"')))
                {
                    scrcpy = configuredPath.Trim().Trim('"');
                }

                if (scrcpy == null)
                {
                    string appDir = AppDomain.CurrentDomain.BaseDirectory;
                    scrcpy = SearchUnder(Path.Combine(appDir, "scrcpy"));
                    if (scrcpy == null)
                    {
                        string beside = Path.Combine(appDir, "scrcpy.exe");
                        if (File.Exists(beside)) scrcpy = beside;
                    }
                    if (scrcpy == null)
                    {
                        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                        string links = Path.Combine(local, "Microsoft", "WinGet", "Links", "scrcpy.exe");
                        if (File.Exists(links)) scrcpy = links;
                        if (scrcpy == null)
                        {
                            string packages = Path.Combine(local, "Microsoft", "WinGet", "Packages");
                            if (Directory.Exists(packages))
                            {
                                foreach (string dir in Directory.GetDirectories(packages, "Genymobile.scrcpy*"))
                                {
                                    scrcpy = SearchUnder(dir);
                                    if (scrcpy != null) break;
                                }
                            }
                        }
                        if (scrcpy == null)
                            scrcpy = SearchPath("scrcpy.exe");
                    }
                }
            }
            catch (Exception ex)
            {
                env.Error = "查找 scrcpy 异常：" + ex.Message;
            }

            if (string.IsNullOrEmpty(scrcpy))
            {
                if (string.IsNullOrEmpty(env.Error))
                    env.Error = "未找到 scrcpy.exe，请点击“选择 scrcpy...”或“安装 scrcpy”。";
                return env;
            }

            env.ScrcpyPath = scrcpy;
            try
            {
                env.Directory = Path.GetDirectoryName(scrcpy);
                env.Version = FileVersionInfo.GetVersionInfo(scrcpy).ProductVersion;
            }
            catch { env.Directory = Path.GetDirectoryName(scrcpy); }

            string adb = null;
            if (!string.IsNullOrEmpty(env.Directory))
            {
                string a = Path.Combine(env.Directory, "adb.exe");
                if (File.Exists(a)) adb = a;
            }
            if (adb == null)
            {
                string appDir = AppDomain.CurrentDomain.BaseDirectory;
                string appAdb = SearchUnderFile(Path.Combine(appDir, "scrcpy"), "adb.exe");
                if (appAdb != null) adb = appAdb;
            }
            if (adb == null)
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string links = Path.Combine(local, "Microsoft", "WinGet", "Links", "adb.exe");
                if (File.Exists(links)) adb = links;
                if (adb == null) adb = SearchPath("adb.exe");
            }
            if (adb == null)
            {
                env.Error = "已找到 scrcpy，但未找到 adb.exe。请确认使用的是带 adb 的 scrcpy 发行包。";
                return env;
            }
            env.AdbPath = adb;
            return env;
        }

        private static string SearchUnder(string root)
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return null;
            try
            {
                if (File.Exists(Path.Combine(root, "scrcpy.exe"))) return Path.Combine(root, "scrcpy.exe");
                foreach (string file in Directory.EnumerateFiles(root, "scrcpy.exe", SearchOption.AllDirectories))
                    return file;
            }
            catch { }
            return null;
        }

        private static string SearchUnderFile(string root, string fileName)
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return null;
            try
            {
                foreach (string file in Directory.EnumerateFiles(root, fileName, SearchOption.AllDirectories))
                    return file;
            }
            catch { }
            return null;
        }

        private static string SearchPath(string fileName)
        {
            try
            {
                string path = Environment.GetEnvironmentVariable("PATH") ?? "";
                foreach (string raw in path.Split(';'))
                {
                    string dir = raw.Trim().Trim('"');
                    if (dir.Length == 0) continue;
                    try { dir = Environment.ExpandEnvironmentVariables(dir); } catch { }
                    string candidate = Path.Combine(dir, fileName);
                    if (File.Exists(candidate)) return candidate;
                }
            }
            catch { }
            return null;
        }

        public static ScrcpyProbeResult Probe(string configuredPath)
        {
            var result = new ScrcpyProbeResult();
            result.Environment = FindEnvironment(configuredPath);
            if (!result.Environment.IsValid)
            {
                result.Error = result.Environment.Error;
                return result;
            }
            if (!result.Environment.HasAdb)
            {
                result.Error = result.Environment.Error;
                return result;
            }

            string error;
            List<ScrcpyDevice> devices = RunAdbDevices(result.Environment, out error);
            if (error != null)
            {
                result.Error = error;
                return result;
            }
            result.Devices = devices;
            return result;
        }

        private static List<ScrcpyDevice> RunAdbDevices(ScrcpyEnvironment env, out string error)
        {
            error = null;
            var devices = new List<ScrcpyDevice>();
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = env.AdbPath,
                    Arguments = "devices -l",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8,
                    WorkingDirectory = env.Directory
                };
                string oldPath = psi.EnvironmentVariables["PATH"] ?? Environment.GetEnvironmentVariable("PATH") ?? "";
                if (!string.IsNullOrEmpty(env.Directory))
                    psi.EnvironmentVariables["PATH"] = env.Directory + ";" + oldPath;

                using (Process p = Process.Start(psi))
                {
                    if (p == null)
                    {
                        error = "无法启动 adb.exe。";
                        return devices;
                    }
                    Task<string> outTask = p.StandardOutput.ReadToEndAsync();
                    Task<string> errTask = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(8000))
                    {
                        try { p.Kill(); } catch { }
                        error = "adb devices 超时（8 秒）。请确认手机连接和 USB 驱动正常。";
                        return devices;
                    }
                    string stdout = outTask.Result ?? "";
                    string stderr = errTask.Result ?? "";
                    if (p.ExitCode != 0)
                    {
                        error = "adb devices 失败（ExitCode=" + p.ExitCode + "）：" + Shorten(stderr + " " + stdout, 240);
                        return devices;
                    }
                    ParseDevices(stdout, devices);
                    return devices;
                }
            }
            catch (Exception ex)
            {
                error = "运行 adb devices 异常：" + ex.GetType().Name + " - " + ex.Message;
                return devices;
            }
        }

        private static void ParseDevices(string stdout, List<ScrcpyDevice> devices)
        {
            bool header = false;
            foreach (string rawLine in (stdout ?? "").Split('\n'))
            {
                string line = rawLine.Trim('\r', '\n', ' ', '\t');
                if (line.Length == 0) continue;
                if (line.StartsWith("List of devices", StringComparison.OrdinalIgnoreCase))
                {
                    header = true;
                    continue;
                }
                if (!header) continue;
                if (line.StartsWith("*")) continue;
                string[] parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2) continue;
                var dev = new ScrcpyDevice { Serial = parts[0], State = parts[1], Model = "" };
                for (int i = 2; i < parts.Length; i++)
                {
                    if (parts[i].StartsWith("model:", StringComparison.OrdinalIgnoreCase))
                    {
                        dev.Model = parts[i].Substring("model:".Length).Replace('_', ' ');
                        break;
                    }
                }
                devices.Add(dev);
            }
        }

        internal sealed class AdbResult
        {
            public bool Started;
            public bool TimedOut;
            public int ExitCode;
            public string StdOut = "";
            public string StdErr = "";
            public string StartError;

            public string Combined
            {
                get { return ((StdOut ?? "") + " " + (StdErr ?? "")).Trim(); }
            }
        }

        internal static string QuoteAdbArg(string value)
        {
            return "\"" + (value ?? "").Replace("\"", "") + "\"";
        }

        internal static AdbResult RunAdb(ScrcpyEnvironment env, string arguments, int timeoutMs)
        {
            var result = new AdbResult();
            try
            {
                if (env == null || !env.HasAdb)
                {
                    result.StartError = "未找到可用的 adb.exe。";
                    return result;
                }
                var psi = new ProcessStartInfo
                {
                    FileName = env.AdbPath,
                    Arguments = arguments,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8,
                    WorkingDirectory = env.Directory
                };
                string oldPath = psi.EnvironmentVariables["PATH"] ?? Environment.GetEnvironmentVariable("PATH") ?? "";
                if (!string.IsNullOrEmpty(env.Directory))
                    psi.EnvironmentVariables["PATH"] = env.Directory + ";" + oldPath;

                using (Process p = Process.Start(psi))
                {
                    if (p == null)
                    {
                        result.StartError = "无法启动 adb.exe。";
                        return result;
                    }
                    result.Started = true;
                    Task<string> outTask = p.StandardOutput.ReadToEndAsync();
                    Task<string> errTask = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(timeoutMs))
                    {
                        result.TimedOut = true;
                        try { p.Kill(); } catch { }
                        try { p.WaitForExit(1000); } catch { }
                        return result;
                    }
                    result.ExitCode = p.ExitCode;
                    result.StdOut = outTask.Result ?? "";
                    result.StdErr = errTask.Result ?? "";
                    return result;
                }
            }
            catch (Exception ex)
            {
                result.StartError = ex.GetType().Name + " - " + ex.Message;
                return result;
            }
        }

        /// <summary>校验并规范化无线调试地址；端口缺省为 5555。</summary>
        public static string NormalizeWirelessAddress(string raw, out string error)
        {
            error = null;
            string text = (raw ?? "").Trim();
            if (text.Length == 0)
            {
                error = "请输入手机无线调试地址，例如 192.168.1.20:5555。";
                return null;
            }
            if (text.Length > 255)
            {
                error = "无线调试地址过长。";
                return null;
            }
            foreach (char ch in text)
            {
                if (char.IsWhiteSpace(ch) || ch == '"' || ch == '\'' || ch == ';' || ch == '&'
                    || ch == '|' || ch == '/' || ch == '\\' || ch == '<' || ch == '>' || ch == '(' || ch == ')')
                {
                    error = "无线调试地址包含非法字符。";
                    return null;
                }
            }

            string host;
            int port = 5555;
            int colon = text.IndexOf(':');
            if (colon >= 0)
            {
                if (text.IndexOf(':', colon + 1) >= 0)
                {
                    error = "仅支持 IPv4 地址或主机名，例如 192.168.1.20:5555。";
                    return null;
                }
                host = text.Substring(0, colon);
                string portText = text.Substring(colon + 1);
                if (!int.TryParse(portText, System.Globalization.NumberStyles.None,
                        System.Globalization.CultureInfo.InvariantCulture, out port)
                    || port < 1 || port > 65535)
                {
                    error = "端口格式不正确，应为 1-65535，例如 5555。";
                    return null;
                }
            }
            else
            {
                host = text;
            }

            if (host.Length == 0)
            {
                error = "请输入手机 IP 地址或主机名。";
                return null;
            }
            bool onlyIpChars = true;
            foreach (char ch in host)
            {
                bool letter = (ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z');
                bool digit = ch >= '0' && ch <= '9';
                if (!(letter || digit || ch == '.' || ch == '-'))
                {
                    error = "地址格式不正确，请输入 IPv4 或主机名。";
                    return null;
                }
                if (letter) onlyIpChars = false;
            }
            if (onlyIpChars)
            {
                IPAddress parsedIp;
                if (!IPAddress.TryParse(host, out parsedIp)
                    || parsedIp.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
                {
                    error = "IPv4 地址格式不正确，例如 192.168.1.20。";
                    return null;
                }
            }
            return host + ":" + port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        private static bool IsWifiInterfaceName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return name.IndexOf("wlan", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("wifi", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string ParseWifiIpv4(string output)
        {
            if (string.IsNullOrEmpty(output)) return null;
            string iface = null;
            foreach (string rawLine in output.Split('\n'))
            {
                string trimmed = rawLine.TrimEnd('\r').TrimStart();
                if (trimmed.Length == 0) continue;
                if (char.IsDigit(trimmed[0]))
                {
                    int c1 = trimmed.IndexOf(':');
                    if (c1 > 0)
                    {
                        bool allDigits = true;
                        for (int i = 0; i < c1; i++)
                        {
                            if (!char.IsDigit(trimmed[i])) { allDigits = false; break; }
                        }
                        int c2 = c1 + 1 < trimmed.Length ? trimmed.IndexOf(':', c1 + 1) : -1;
                        if (allDigits && c2 > c1 + 1)
                        {
                            iface = trimmed.Substring(c1 + 1, c2 - c1 - 1).Trim();
                            continue;
                        }
                    }
                }
                if (!trimmed.StartsWith("inet ", StringComparison.OrdinalIgnoreCase)
                    && !trimmed.StartsWith("inet\t", StringComparison.OrdinalIgnoreCase))
                    continue;
                string[] parts = trimmed.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2) continue;
                string addr = parts[1];
                int slash = addr.IndexOf('/');
                if (slash >= 0) addr = addr.Substring(0, slash);
                if (!IsWifiInterfaceName(iface)) continue;
                IPAddress ip;
                if (!IPAddress.TryParse(addr, out ip)) continue;
                if (ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) continue;
                if (IPAddress.IsLoopback(ip)) continue;
                if (addr.StartsWith("169.254.", StringComparison.Ordinal)) continue;
                if (addr == "0.0.0.0") continue;
                return addr;
            }
            return null;
        }

        public static bool GetWifiAddress(ScrcpyEnvironment env, string serial, out string ip, out string error)
        {
            ip = null;
            error = null;
            if (env == null || !env.HasAdb)
            {
                error = "未找到可用的 adb.exe。";
                return false;
            }
            if (string.IsNullOrWhiteSpace(serial))
            {
                error = "当前没有可用的 USB 手机。";
                return false;
            }
            AdbResult r = RunAdb(env, "-s " + QuoteAdbArg(serial) + " shell ip -f inet addr show", 8000);
            if (!r.Started)
            {
                error = "无法执行 adb：" + (r.StartError ?? "启动失败");
                return false;
            }
            if (r.TimedOut)
            {
                error = "读取手机网络地址超时。";
                return false;
            }
            if (r.ExitCode != 0)
            {
                error = "读取手机网络地址失败：" + Shorten(r.Combined, 200);
                return false;
            }
            string parsed = ParseWifiIpv4(r.StdOut);
            if (parsed == null)
            {
                error = "未获取到手机 Wi-Fi/热点 IP。请确认手机已连接 Wi-Fi 或已开启热点，并保持 USB 授权。";
                return false;
            }
            ip = parsed;
            return true;
        }

        private static ScrcpyDevice FindDeviceBySerial(ScrcpyEnvironment env, string serial, out string error)
        {
            error = null;
            AdbResult r = RunAdb(env, "devices -l", 6000);
            if (!r.Started)
            {
                error = r.StartError ?? "无法启动 adb.exe。";
                return null;
            }
            if (r.TimedOut)
            {
                error = "adb devices 超时。";
                return null;
            }
            if (r.ExitCode != 0)
            {
                error = "adb devices 失败：" + Shorten(r.Combined, 200);
                return null;
            }
            var devices = new List<ScrcpyDevice>();
            ParseDevices(r.StdOut, devices);
            foreach (ScrcpyDevice d in devices)
            {
                if (string.Equals(d.Serial, serial, StringComparison.OrdinalIgnoreCase))
                    return d;
            }
            return null;
        }

        private sealed class LocalDiscoveryContext
        {
            public readonly List<string> Gateways = new List<string>();
            public readonly List<string> Arp = new List<string>();
            public readonly List<IPAddress> ScanTargets = new List<IPAddress>();
            public readonly HashSet<string> LocalIps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        private static uint IpToUInt(byte[] bytes)
        {
            return ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) | ((uint)bytes[2] << 8) | bytes[3];
        }

        private static IPAddress UIntToIp(uint value)
        {
            return new IPAddress(new byte[]
            {
                (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value
            });
        }

        private static int CountPrefixBits(uint mask)
        {
            int n = 0;
            for (int bit = 31; bit >= 0; bit--)
            {
                if ((mask & (1u << bit)) != 0) n++;
                else break;
            }
            return n;
        }

        private static bool IsTcpPortOpen(IPAddress address, int port, int timeoutMs)
        {
            var client = new TcpClient();
            try
            {
                IAsyncResult ar = client.BeginConnect(address, port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(timeoutMs)) return false;
                client.EndConnect(ar);
                return true;
            }
            catch { return false; }
            finally
            {
                try { client.Close(); } catch { }
            }
        }

        private static bool IsTcpEndpointOpen(string host, int port, int timeoutMs)
        {
            try
            {
                IPAddress ip;
                if (IPAddress.TryParse(host, out ip))
                {
                    return ip.AddressFamily == AddressFamily.InterNetwork
                        && IsTcpPortOpen(ip, port, timeoutMs);
                }
                IPAddress[] addresses = Dns.GetHostAddresses(host);
                foreach (IPAddress address in addresses)
                {
                    if (address.AddressFamily == AddressFamily.InterNetwork
                        && IsTcpPortOpen(address, port, timeoutMs))
                        return true;
                }
            }
            catch { }
            return false;
        }

        private static bool IsWirelessEndpointOpen(string address, int timeoutMs)
        {
            if (string.IsNullOrEmpty(address)) return false;
            int colon = address.LastIndexOf(':');
            if (colon <= 0) return false;
            int port;
            if (!int.TryParse(address.Substring(colon + 1), out port)) return false;
            return IsTcpEndpointOpen(address.Substring(0, colon), port, timeoutMs);
        }

        private static int CompareIpStrings(string a, string b)
        {
            IPAddress ia, ib;
            if (IPAddress.TryParse(a, out ia) && IPAddress.TryParse(b, out ib))
            {
                byte[] ba = ia.GetAddressBytes();
                byte[] bb = ib.GetAddressBytes();
                for (int i = 0; i < ba.Length; i++)
                {
                    int cmp = ba[i].CompareTo(bb[i]);
                    if (cmp != 0) return cmp;
                }
                return 0;
            }
            return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
        }

        private static List<string> ScanOpenTcpHosts(List<IPAddress> targets, int port, int timeoutMs)
        {
            var open = new ConcurrentBag<string>();
            try
            {
                Parallel.ForEach(targets, new ParallelOptions { MaxDegreeOfParallelism = 64 },
                    delegate(IPAddress ip)
                    {
                        try
                        {
                            if (IsTcpPortOpen(ip, port, timeoutMs))
                                open.Add(ip.ToString());
                        }
                        catch { }
                    });
            }
            catch { }
            List<string> list = open.ToList();
            list.Sort(CompareIpStrings);
            return list;
        }

        private static List<IPAddress> GetArpIpv4Addresses()
        {
            var list = new List<IPAddress>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = Path.Combine(Environment.SystemDirectory, "arp.exe"),
                    Arguments = "-a",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (Process p = Process.Start(psi))
                {
                    if (p == null) return list;
                    string output = p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(2000))
                    {
                        try { p.Kill(); } catch { }
                        return list;
                    }
                    foreach (Match m in Regex.Matches(output ?? "", @"\b(?:\d{1,3}\.){3}\d{1,3}\b"))
                    {
                        IPAddress ip;
                        if (!IPAddress.TryParse(m.Value, out ip)) continue;
                        if (ip.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(ip))
                            continue;
                        string s = ip.ToString();
                        if (seen.Add(s)) list.Add(ip);
                    }
                }
            }
            catch { }
            return list;
        }

        private static LocalDiscoveryContext CollectLocalDiscoveryContext()
        {
            var ctx = new LocalDiscoveryContext();
            var scanSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    try
                    {
                        if (ni.OperationalStatus != OperationalStatus.Up) continue;
                        NetworkInterfaceType type = ni.NetworkInterfaceType;
                        if (type != NetworkInterfaceType.Wireless80211
                            && type != NetworkInterfaceType.Ethernet)
                            continue;
                        string desc = ((ni.Name ?? "") + " " + (ni.Description ?? "")).ToLowerInvariant();
                        if (desc.IndexOf("loopback", StringComparison.Ordinal) >= 0
                            || desc.IndexOf("virtual", StringComparison.Ordinal) >= 0
                            || desc.IndexOf("vmware", StringComparison.Ordinal) >= 0
                            || desc.IndexOf("hyper-v", StringComparison.Ordinal) >= 0
                            || desc.IndexOf("virtualbox", StringComparison.Ordinal) >= 0
                            || desc.IndexOf("vpn", StringComparison.Ordinal) >= 0
                            || desc.IndexOf("tunnel", StringComparison.Ordinal) >= 0
                            || desc.IndexOf("tap-", StringComparison.Ordinal) >= 0
                            || desc.IndexOf("bluetooth", StringComparison.Ordinal) >= 0)
                            continue;

                        IPInterfaceProperties props = ni.GetIPProperties();
                        foreach (GatewayIPAddressInformation gw in props.GatewayAddresses)
                        {
                            IPAddress g = gw.Address;
                            if (g == null || g.AddressFamily != AddressFamily.InterNetwork
                                || IPAddress.IsLoopback(g))
                                continue;
                            string gs = g.ToString();
                            if (gs == "0.0.0.0") continue;
                            if (!ctx.Gateways.Contains(gs)) ctx.Gateways.Add(gs);
                        }

                        foreach (UnicastIPAddressInformation ua in props.UnicastAddresses)
                        {
                            IPAddress addr = ua.Address;
                            if (addr == null || addr.AddressFamily != AddressFamily.InterNetwork
                                || IPAddress.IsLoopback(addr) || ua.IPv4Mask == null)
                                continue;
                            string addrText = addr.ToString();
                            if (addrText.StartsWith("169.254.", StringComparison.Ordinal)) continue;
                            byte[] ab = addr.GetAddressBytes();
                            if (ab[0] == 0 && ab[1] == 0 && ab[2] == 0 && ab[3] == 0) continue;

                            ctx.LocalIps.Add(addrText);
                            uint ipU = IpToUInt(ab);
                            uint maskU = IpToUInt(ua.IPv4Mask.GetAddressBytes());
                            int prefix = CountPrefixBits(maskU);
                            uint start, end;
                            if (prefix < 24)
                            {
                                // 大网段只探测本机所在的 /24，避免扫描整个大网络。
                                uint baseU = ipU & 0xFFFFFF00u;
                                start = baseU + 1;
                                end = baseU + 254;
                            }
                            else if (prefix <= 30)
                            {
                                uint network = ipU & maskU;
                                uint broadcast = network | ~maskU;
                                start = network + 1;
                                end = broadcast - 1;
                            }
                            else
                            {
                                continue;
                            }

                            for (uint x = start; x <= end; x++)
                            {
                                string xs = UIntToIp(x).ToString();
                                if (xs.StartsWith("169.254.", StringComparison.Ordinal)) continue;
                                if (scanSeen.Add(xs))
                                {
                                    IPAddress pip;
                                    if (IPAddress.TryParse(xs, out pip))
                                    {
                                        ctx.ScanTargets.Add(pip);
                                        if (ctx.ScanTargets.Count >= 512) break;
                                    }
                                }
                            }
                        }
                    }
                    catch { }
                }
            }
            catch { }

            ctx.ScanTargets.RemoveAll(delegate(IPAddress p)
            {
                return ctx.LocalIps.Contains(p.ToString());
            });

            foreach (IPAddress arpIp in GetArpIpv4Addresses())
            {
                string s = arpIp.ToString();
                if (ctx.LocalIps.Contains(s) || IPAddress.IsLoopback(arpIp)) continue;
                if (!ctx.Arp.Contains(s)) ctx.Arp.Add(s);
            }
            return ctx;
        }

        private static bool ContainsWirelessSerial(List<ScrcpyDevice> devices, string serial)
        {
            foreach (ScrcpyDevice d in devices)
            {
                if (d != null && string.Equals(d.Serial, serial, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static ScrcpyDevice DiscoverWirelessCandidate(ScrcpyEnvironment env,
            string address, out bool unauthorized, out string error)
        {
            unauthorized = false;
            error = null;

            AdbResult cr = RunAdb(env, "connect " + QuoteAdbArg(address), 7000);
            if (!cr.Started)
            {
                error = "无法执行 adb：" + (cr.StartError ?? "启动失败");
                return null;
            }
            string connectText = cr.Combined;
            SettingsStore.Log("无线自动发现：adb connect " + address + " -> "
                + Shorten(connectText, 160));
            if (cr.TimedOut)
            {
                error = "adb connect 超时";
                try { RunAdb(env, "disconnect " + QuoteAdbArg(address), 3000); } catch { }
                return null;
            }

            string lastDetail = string.IsNullOrEmpty(connectText)
                ? ("adb connect ExitCode=" + cr.ExitCode)
                : Shorten(connectText, 160);
            for (int poll = 0; poll < 6; poll++)
            {
                string stateError;
                ScrcpyDevice found = FindDeviceBySerial(env, address, out stateError);
                if (found != null)
                {
                    if (found.IsAuthorized)
                    {
                        // 保留连接，刷新后可直接在下拉框中看到并使用该无线设备。
                        return new ScrcpyDevice
                        {
                            Serial = address,
                            State = "device",
                            Model = found.Model
                        };
                    }
                    if (string.Equals(found.State, "unauthorized", StringComparison.OrdinalIgnoreCase))
                    {
                        unauthorized = true;
                        error = "设备未授权，请在手机上点“允许调试”。";
                        // 保留 unauthorized 传输，便于界面显示并提示用户授权。
                        return new ScrcpyDevice
                        {
                            Serial = address,
                            State = found.State,
                            Model = found.Model
                        };
                    }
                    lastDetail = "设备状态：" + found.State;
                }
                else if (!string.IsNullOrEmpty(stateError))
                {
                    lastDetail = Shorten(stateError, 140);
                }
                if (poll < 5) Thread.Sleep(250);
            }

            error = "无法连接 " + address + "：" + lastDetail;
            try { RunAdb(env, "disconnect " + QuoteAdbArg(address), 3000); } catch { }
            return null;
        }

        private static void CollectWirelessCandidate(ScrcpyEnvironment env, string address,
            string source, WirelessDiscoveryResult result, StringBuilder detailNote)
        {
            bool unauthorized;
            string err;
            ScrcpyDevice dev = DiscoverWirelessCandidate(env, address, out unauthorized, out err);
            if (dev == null)
            {
                SettingsStore.Log("无线自动发现：" + source + "候选 " + address + " 连接失败："
                    + (string.IsNullOrEmpty(err) ? "未知错误" : Shorten(err, 140)));
                detailNote.Append(source + "候选 " + address + " 失败；");
                return;
            }
            if (unauthorized)
            {
                if (!ContainsWirelessSerial(result.UnauthorizedDevices, address))
                    result.UnauthorizedDevices.Add(dev);
                SettingsStore.Log("无线自动发现：发现未授权设备 " + address + "（" + source + "）");
                return;
            }
            if (!ContainsWirelessSerial(result.Devices, address))
                result.Devices.Add(dev);
            SettingsStore.Log("无线自动发现：通过" + source + "发现 " + dev.Serial);
        }

        /// <summary>
        /// 查询 adb 内置 mDNS 发现到的原生无线调试（_adb-tls-connect._tcp）地址。
        /// 端口每次开启无线调试都会变化，不能依赖上次保存的端口。
        /// </summary>
        public static List<string> GetMdnsTlsConnectServices(ScrcpyEnvironment env)
        {
            var addresses = new List<string>();
            if (env == null || !env.HasAdb) return addresses;
            AdbResult r = RunAdb(env, "mdns services", 5000);
            if (!r.Started || r.TimedOut) return addresses;
            foreach (string rawLine in (r.StdOut ?? "").Split('\n'))
            {
                string line = rawLine.Trim('\r', ' ', '\t');
                if (line.Length == 0) continue;
                if (line.IndexOf("_adb-tls-connect._tcp", StringComparison.OrdinalIgnoreCase) < 0) continue;
                string[] parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2) continue;
                string token = parts[parts.Length - 1];
                if (token.IndexOf(':') < 0) continue;
                string norm;
                string parseError;
                norm = NormalizeWirelessAddress(token, out parseError);
                if (norm == null) continue;
                bool exists = false;
                foreach (string existing in addresses)
                {
                    if (string.Equals(existing, norm, StringComparison.OrdinalIgnoreCase))
                    {
                        exists = true;
                        break;
                    }
                }
                if (!exists) addresses.Add(norm);
            }
            return addresses;
        }

        /// <summary>
        /// 仅通过 mDNS 查找原生无线调试设备（用于重启后的后台自动重连，不做局域网扫描）。
        /// 未发现地址时返回空结果且不报错，避免后台定时器刷日志。
        /// </summary>
        public static WirelessDiscoveryResult DiscoverMdnsWireless(ScrcpyEnvironment env)
        {
            var result = new WirelessDiscoveryResult();
            if (env == null || !env.HasAdb)
            {
                result.Error = "未找到可用的 adb.exe。";
                return result;
            }
            List<string> addresses = GetMdnsTlsConnectServices(env);
            if (addresses.Count == 0) return result;

            var detailNote = new StringBuilder();
            foreach (string addr in addresses)
            {
                CollectWirelessCandidate(env, addr, "mDNS 原生无线调试", result, detailNote);
            }

            if (result.Devices.Count > 0)
            {
                result.Detail = "mDNS 发现已授权 " + result.Devices.Count + " 台";
                SettingsStore.Log("mDNS 自动发现完成：" + result.Detail
                    + (detailNote.Length > 0 ? " [" + detailNote + "]" : ""));
            }
            else if (result.UnauthorizedDevices.Count > 0)
            {
                result.Detail = "mDNS 发现未授权 " + result.UnauthorizedDevices.Count + " 台";
                result.Error = "发现未授权的原生无线调试设备（" + result.UnauthorizedDevices[0].Serial
                    + "），请在手机上允许调试后重试。";
                SettingsStore.Log("mDNS 自动发现：" + result.Detail);
            }
            else
            {
                result.Error = "mDNS 发现 " + addresses.Count + " 个原生无线调试地址，但未能建立连接。";
            }
            return result;
        }

        /// <summary>
        /// 自动发现同网段无线设备：先查询 mDNS 原生无线调试（Android 11+），再尝试上次地址、
        /// 手机热点网关、ARP 邻居，并对本机局域网 /24 的 TCP 5555 端口做短时并发探测。
        /// 收集所有已授权设备，保留成功连接并记录未授权设备。
        /// </summary>
        public static WirelessDiscoveryResult DiscoverWireless(ScrcpyEnvironment env, string savedAddress)
        {
            var result = new WirelessDiscoveryResult();
            if (env == null || !env.HasAdb)
            {
                result.Error = "未找到可用的 adb.exe，请先选择 scrcpy 或安装 scrcpy。";
                return result;
            }

            var tried = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var detailNote = new StringBuilder();

            List<string> mdnsAddresses = GetMdnsTlsConnectServices(env);
            if (mdnsAddresses.Count > 0)
            {
                SettingsStore.Log("无线自动发现：mDNS 发现原生无线调试地址 "
                    + string.Join(",", mdnsAddresses.ToArray()));
                foreach (string addr in mdnsAddresses)
                {
                    if (!tried.Add(addr)) continue;
                    CollectWirelessCandidate(env, addr, "mDNS 原生无线调试", result, detailNote);
                }
            }

            string savedNorm = null;
            string savedErr;
            if (!string.IsNullOrWhiteSpace(savedAddress))
            {
                savedNorm = NormalizeWirelessAddress(savedAddress, out savedErr);
            }
            if (savedNorm != null && tried.Add(savedNorm))
            {
                if (!IsWirelessEndpointOpen(savedNorm, 300))
                {
                    SettingsStore.Log("无线自动发现：上次地址端口未开放 " + savedNorm);
                    detailNote.Append("上次地址不可达；");
                }
                else
                {
                    SettingsStore.Log("无线自动发现：尝试上次地址 " + savedNorm);
                    CollectWirelessCandidate(env, savedNorm, "上次地址", result, detailNote);
                }
            }

            LocalDiscoveryContext ctx = CollectLocalDiscoveryContext();

            foreach (string gateway in ctx.Gateways)
            {
                string cand = gateway + ":5555";
                if (!tried.Add(cand)) continue;
                if (!IsTcpEndpointOpen(gateway, 5555, 180)) continue;
                CollectWirelessCandidate(env, cand, "网关", result, detailNote);
            }

            var arpTargets = new List<IPAddress>();
            foreach (string neighbor in ctx.Arp)
            {
                string cand = neighbor + ":5555";
                if (!tried.Add(cand)) continue;
                IPAddress neighborIp;
                if (IPAddress.TryParse(neighbor, out neighborIp)) arpTargets.Add(neighborIp);
            }
            if (arpTargets.Count > 0)
            {
                List<string> arpOpen = ScanOpenTcpHosts(arpTargets, 5555, 150);
                foreach (string host in arpOpen)
                {
                    CollectWirelessCandidate(env, host + ":5555", "ARP 邻居", result, detailNote);
                }
            }

            var scanCandidates = new List<IPAddress>();
            foreach (IPAddress ip in ctx.ScanTargets)
            {
                if (!tried.Contains(ip + ":5555")) scanCandidates.Add(ip);
            }
            if (scanCandidates.Count > 0)
            {
                SettingsStore.Log("无线自动发现：扫描 " + scanCandidates.Count
                    + " 个局域网地址的 TCP 5555 端口");
                List<string> open = ScanOpenTcpHosts(scanCandidates, 5555, 170);
                SettingsStore.Log("无线自动发现：TCP 5555 开放地址 " + open.Count + " 个");
                foreach (string host in open)
                {
                    string cand = host + ":5555";
                    if (!tried.Add(cand)) continue;
                    CollectWirelessCandidate(env, cand, "局域网扫描", result, detailNote);
                }
            }

            int foundAuthorized = result.Devices.Count;
            int foundUnauthorized = result.UnauthorizedDevices.Count;
            if (foundAuthorized > 0 || foundUnauthorized > 0)
            {
                var parts = new List<string>();
                if (foundAuthorized > 0) parts.Add("已授权 " + foundAuthorized + " 台");
                if (foundUnauthorized > 0) parts.Add("未授权 " + foundUnauthorized + " 台");
                result.Detail = "发现 " + string.Join("、", parts.ToArray());
                if (foundAuthorized == 0)
                {
                    result.Error = "发现未授权无线设备（" + result.UnauthorizedDevices[0].Serial
                        + "），请在手机上点“允许调试”后刷新重试。";
                }
                SettingsStore.Log("无线自动发现完成：" + result.Detail
                    + (detailNote.Length > 0 ? " [" + detailNote + "]" : ""));
                return result;
            }

            result.Error = "未自动发现无线调试设备（原生无线调试或 TCP 5555）。请确认手机与电脑处于同一 Wi-Fi/局域网、路由器未开启客户端隔离；Android 12 及更早系统的手机重启后请先用 USB 连接一次。";
            result.Detail = detailNote.ToString()
                + "本机地址=" + string.Join(",", ctx.LocalIps.ToArray())
                + "; 网关=" + ctx.Gateways.Count
                + "; ARP=" + ctx.Arp.Count
                + "; 扫描=" + ctx.ScanTargets.Count;
            SettingsStore.Log("无线自动发现未找到设备：" + result.Detail);
            return result;
        }

        private static bool ConnectWirelessCore(ScrcpyEnvironment env, string address,
            int attempts, int retryDelayMs, out string error)
        {
            error = null;
            string lastDetail = null;
            for (int attempt = 1; attempt <= attempts; attempt++)
            {
                AdbResult cr = RunAdb(env, "connect " + QuoteAdbArg(address), 7000);
                if (!cr.Started)
                {
                    error = "无法执行 adb：" + (cr.StartError ?? "启动失败");
                    return false;
                }
                string connectText = cr.Combined;
                SettingsStore.Log("无线投屏：adb connect " + address
                    + (attempt > 1 ? "（第 " + attempt + " 次）" : "")
                    + " -> " + Shorten(connectText, 200));

                bool alreadyConnected = false;
                if (cr.TimedOut)
                {
                    lastDetail = "adb connect 超时";
                }
                else
                {
                    alreadyConnected = connectText.IndexOf("already connected", StringComparison.OrdinalIgnoreCase) >= 0;
                    lastDetail = string.IsNullOrEmpty(connectText)
                        ? ("adb connect ExitCode=" + cr.ExitCode)
                        : Shorten(connectText, 200);
                }

                for (int poll = 0; poll < 6; poll++)
                {
                    string stateError;
                    ScrcpyDevice device = FindDeviceBySerial(env, address, out stateError);
                    if (device != null)
                    {
                        if (device.IsAuthorized)
                            return true;
                        if (string.Equals(device.State, "unauthorized", StringComparison.OrdinalIgnoreCase))
                        {
                            error = "手机未授权无线调试。请在手机上确认允许调试，然后重试。";
                            return false;
                        }
                        lastDetail = "设备状态：" + device.State;
                    }
                    else if (!string.IsNullOrEmpty(stateError))
                    {
                        lastDetail = stateError;
                    }
                    if (poll < 5) Thread.Sleep(250);
                }

                if (alreadyConnected)
                {
                    // Clear a stale offline TCP transport before the next attempt.
                    RunAdb(env, "disconnect " + QuoteAdbArg(address), 4000);
                }
                if (attempt < attempts) Thread.Sleep(retryDelayMs);
            }
            error = "无法连接 " + address + "："
                + (string.IsNullOrEmpty(lastDetail) ? "连接失败" : lastDetail)
                + "。请确认手机与电脑处于同一 Wi-Fi/局域网，且路由器未开启客户端隔离。";
            return false;
        }

        /// <summary>通过已授权的 USB 手机开启 TCP/IP 调试并连接其无线地址。</summary>
        public static bool PrepareWireless(ScrcpyEnvironment env, string usbSerial,
            out string address, out string error)
        {
            address = null;
            error = null;
            if (env == null || !env.HasAdb)
            {
                error = "未找到可用的 adb.exe，请先选择 scrcpy 或安装 scrcpy。";
                return false;
            }
            if (string.IsNullOrWhiteSpace(usbSerial))
            {
                error = "当前没有已授权的 USB 手机。";
                return false;
            }

            string ip;
            if (!GetWifiAddress(env, usbSerial, out ip, out error))
                return false;

            string target = ip + ":5555";
            // 清除重启后残留的 offline 无线传输，避免后续 adb connect 返回 already connected。
            try { RunAdb(env, "disconnect " + QuoteAdbArg(target), 4000); } catch { }
            SettingsStore.Log("无线投屏：USB 设备 " + usbSerial + " 的无线地址为 " + ip + "，正在开启 TCP/IP 调试");
            AdbResult tr = RunAdb(env, "-s " + QuoteAdbArg(usbSerial) + " tcpip 5555", 15000);
            string tcpText = tr.Combined;
            SettingsStore.Log("无线投屏：adb tcpip 5555 -> " + Shorten(tcpText, 200));
            if (!tr.Started)
            {
                error = "无法执行 adb：" + (tr.StartError ?? "启动失败");
                return false;
            }
            if (tr.TimedOut)
            {
                error = "开启无线调试超时（adb tcpip 5555）。";
                return false;
            }
            if (tr.ExitCode != 0 || LooksLikeAdbError(tcpText))
            {
                error = "开启无线调试失败：" + (string.IsNullOrEmpty(tcpText)
                    ? "ExitCode=" + tr.ExitCode : Shorten(tcpText, 240));
                return false;
            }

            SettingsStore.Log("无线投屏：等待 " + target + " 可连接");
            Thread.Sleep(700);
            try { RunAdb(env, "disconnect " + QuoteAdbArg(target), 4000); } catch { }
            if (!ConnectWirelessCore(env, target, 5, 500, out error))
                return false;
            address = target;
            return true;
        }

        /// <summary>直接连接一个已开启无线调试的地址（未带端口时默认 5555）。</summary>
        public static bool ConnectWireless(ScrcpyEnvironment env, string rawAddress,
            out string address, out string error)
        {
            address = null;
            error = null;
            if (env == null || !env.HasAdb)
            {
                error = "未找到可用的 adb.exe，请先选择 scrcpy 或安装 scrcpy。";
                return false;
            }
            string normalized = NormalizeWirelessAddress(rawAddress, out error);
            if (normalized == null) return false;
            SettingsStore.Log("无线投屏：正在连接 " + normalized);
            if (!ConnectWirelessCore(env, normalized, 2, 700, out error))
                return false;
            address = normalized;
            return true;
        }

        private static bool LooksLikeAdbError(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            if (text.IndexOf("error:", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (text.IndexOf("failed", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (text.IndexOf("cannot", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        public static Process StartMirror(ScrcpyEnvironment env, ScrcpyDevice device, out string error)
        {
            error = null;
            if (env == null || !env.IsValid)
            {
                error = "未找到可用的 scrcpy。";
                return null;
            }
            try
            {
                string args = "";
                if (device != null && !string.IsNullOrEmpty(device.Serial))
                    args = "-s \"" + device.Serial.Replace("\"", "") + "\"";

                var psi = new ProcessStartInfo
                {
                    FileName = env.ScrcpyPath,
                    Arguments = args,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = env.Directory,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };
                string oldPath = psi.EnvironmentVariables["PATH"] ?? Environment.GetEnvironmentVariable("PATH") ?? "";
                if (!string.IsNullOrEmpty(env.Directory))
                    psi.EnvironmentVariables["PATH"] = env.Directory + ";" + oldPath;

                var p = Process.Start(psi);
                if (p == null)
                {
                    error = "无法启动 scrcpy.exe。";
                    return null;
                }
                p.OutputDataReceived += (s, e) => { if (!string.IsNullOrEmpty(e.Data)) LogScrcpy("out: " + e.Data); };
                p.ErrorDataReceived += (s, e) => { if (!string.IsNullOrEmpty(e.Data)) LogScrcpy("err: " + e.Data); };
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                SettingsStore.Log("启动 scrcpy：" + env.ScrcpyPath + (args.Length > 0 ? " " + args : ""));
                return p;
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name + " - " + ex.Message;
                return null;
            }
        }

        public static bool InstallWithWinget(out string output)
        {
            output = "";
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "winget.exe",
                    Arguments = "install --id Genymobile.scrcpy -e --accept-package-agreements --accept-source-agreements --disable-interactivity",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };
                using (Process p = Process.Start(psi))
                {
                    if (p == null)
                    {
                        output = "无法启动 winget.exe。";
                        return false;
                    }
                    Task<string> outTask = p.StandardOutput.ReadToEndAsync();
                    Task<string> errTask = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(300000))
                    {
                        try { p.Kill(); } catch { }
                        output = "winget 安装超时（5 分钟）。";
                        return false;
                    }
                    output = Shorten((outTask.Result ?? "") + "\r\n" + (errTask.Result ?? ""), 1200);
                    return p.ExitCode == 0;
                }
            }
            catch (Exception ex)
            {
                output = ex.GetType().Name + " - " + ex.Message;
                return false;
            }
        }

        private static void LogScrcpy(string text)
        {
            lock (LogLock)
            {
                try
                {
                    Directory.CreateDirectory(AppPaths.DataDir);
                    string file = Path.Combine(AppPaths.DataDir, "scrcpy.log");
                    FileInfo fi = new FileInfo(file);
                    if (fi.Exists && fi.Length > 512 * 1024)
                    {
                        try { File.Delete(file + ".old"); } catch { }
                        try { File.Move(file, file + ".old"); } catch { }
                    }
                    File.AppendAllText(file,
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + text + Environment.NewLine,
                        Encoding.UTF8);
                }
                catch { }
            }
        }

        private static string Shorten(string text, int max)
        {
            if (string.IsNullOrEmpty(text)) return "";
            text = text.Replace("\r", " ").Replace("\n", " ").Trim();
            return text.Length <= max ? text : text.Substring(0, max) + "...";
        }
    }
}
