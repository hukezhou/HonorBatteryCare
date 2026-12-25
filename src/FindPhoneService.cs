using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace BatteryCare
{
    /// <summary>
    /// 通过 ADB 安装/启动/停止手机端“找手机”辅助组件。
    /// 辅助 APK 内嵌在 BatteryCare.exe 中，首次使用时推送到手机；平时无后台进程。
    /// </summary>
    public static class FindPhoneService
    {
        public const string PackageName = "com.batterycare.findphone";
        public const string ActivityComponent = "com.batterycare.findphone/.FindPhoneActivity";
        public const string WirelessInfoReceiverComponent = "com.batterycare.findphone/.WirelessInfoReceiver";
        public const string WirelessInfoActivityComponent = "com.batterycare.findphone/.WirelessInfoActivity";
        public const int HelperVersionCode = 6;
        public const string ActionStop = "com.batterycare.findphone.ACTION_STOP";
        public const string ActionQueryBssid = "com.batterycare.findphone.ACTION_QUERY_BSSID";
        public const string WirelessInfoFileName = "wireless-info.txt";
        public const string WirelessInfoPath = "/sdcard/Android/data/" + PackageName + "/files/" + WirelessInfoFileName;

        private const string ResourceName = "FindPhoneHelper.apk";
        private static readonly object ExtractLock = new object();

        private sealed class AdbResult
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

        private static string Quote(string value)
        {
            return "\"" + (value ?? "").Replace("\"", "") + "\"";
        }

        private static string Shorten(string text, int max)
        {
            if (string.IsNullOrEmpty(text)) return "";
            text = text.Replace("\r", " ").Replace("\n", " ").Trim();
            if (text.Length <= max) return text;
            return text.Substring(0, max - 1) + "…";
        }

        public static string ExtractHelperApk(out string error)
        {
            error = null;
            try
            {
                lock (ExtractLock)
                {
                    string dir = Path.Combine(Path.GetTempPath(), "BatteryCare");
                    Directory.CreateDirectory(dir);
                    string path = Path.Combine(dir, "FindPhoneHelper-v" + HelperVersionCode + ".apk");
                    using (Stream stream = Assembly.GetExecutingAssembly()
                        .GetManifestResourceStream(ResourceName))
                    {
                        if (stream == null)
                        {
                            error = "内嵌的找手机辅助组件缺失，请重新构建 BatteryCare。";
                            return null;
                        }
                        bool needWrite = !File.Exists(path)
                            || new FileInfo(path).Length != stream.Length;
                        if (needWrite)
                        {
                            string temp = path + ".tmp";
                            using (var fs = new FileStream(temp, FileMode.Create,
                                FileAccess.Write, FileShare.None))
                            {
                                stream.CopyTo(fs);
                            }
                            if (File.Exists(path)) File.Delete(path);
                            File.Move(temp, path);
                        }
                    }
                    return path;
                }
            }
            catch (Exception ex)
            {
                error = "提取找手机辅助组件失败：" + ex.Message;
                return null;
            }
        }

        private static AdbResult RunAdb(ScrcpyEnvironment env, string serial,
            string arguments, int timeoutMs)
        {
            var result = new AdbResult();
            try
            {
                if (env == null || !env.HasAdb)
                {
                    result.StartError = "未找到可用的 adb.exe。";
                    return result;
                }
                string args = "";
                if (!string.IsNullOrEmpty(serial))
                    args = "-s " + Quote(serial) + " ";
                args += arguments;

                var psi = new ProcessStartInfo
                {
                    FileName = env.AdbPath,
                    Arguments = args,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8,
                    WorkingDirectory = env.Directory
                };
                string oldPath = psi.EnvironmentVariables["PATH"]
                    ?? Environment.GetEnvironmentVariable("PATH") ?? "";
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

        private static bool QueryInstalled(ScrcpyEnvironment env, string serial,
            out bool installed, out int versionCode, out string error)
        {
            installed = false;
            versionCode = 0;
            error = null;

            AdbResult pathResult = RunAdb(env, serial,
                "shell pm path " + PackageName, 6000);
            if (!pathResult.Started)
            {
                error = "无法执行 adb：" + (pathResult.StartError ?? "启动失败");
                return false;
            }
            if (pathResult.TimedOut)
            {
                error = "查询手机端找手机组件超时。";
                return false;
            }
            string pathText = pathResult.Combined;
            if (pathText.IndexOf("package:", StringComparison.OrdinalIgnoreCase) < 0)
            {
                // 未安装时 pm path 在部分系统上返回 exit 1 且无输出，属于正常情况。
                if (pathText.IndexOf("error:", StringComparison.OrdinalIgnoreCase) >= 0
                    || pathText.IndexOf("device offline", StringComparison.OrdinalIgnoreCase) >= 0
                    || pathText.IndexOf("unauthorized", StringComparison.OrdinalIgnoreCase) >= 0
                    || pathText.IndexOf("no devices", StringComparison.OrdinalIgnoreCase) >= 0
                    || pathText.IndexOf("cannot", StringComparison.OrdinalIgnoreCase) >= 0
                    || pathText.IndexOf("failed", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    error = "查询手机端找手机组件失败：" + Shorten(pathText, 240);
                    return false;
                }
                return true;
            }
            installed = true;

            AdbResult dump = RunAdb(env, serial,
                "shell dumpsys package " + PackageName, 6000);
            if (dump.Started && !dump.TimedOut)
            {
                Match m = Regex.Match(dump.Combined, @"versionCode=(\d+)");
                int parsed;
                if (m.Success && int.TryParse(m.Groups[1].Value, out parsed))
                    versionCode = parsed;
            }
            return true;
        }

        public static bool EnsureInstalled(ScrcpyEnvironment env, string serial,
            out string error)
        {
            error = null;
            if (env == null || !env.HasAdb)
            {
                error = "未找到可用的 adb.exe，请先选择 scrcpy 或安装 scrcpy。";
                return false;
            }
            if (string.IsNullOrWhiteSpace(serial))
            {
                error = "未选择已授权的手机。";
                return false;
            }

            bool installed;
            int versionCode;
            if (!QueryInstalled(env, serial, out installed, out versionCode, out error))
                return false;

            if (!installed || versionCode < HelperVersionCode)
            {
                string apkPath = ExtractHelperApk(out error);
                if (apkPath == null) return false;
                SettingsStore.Log("手机辅助组件：正在向手机安装 " + PackageName
                    + "（版本 " + HelperVersionCode + "）");
                AdbResult install = RunAdb(env, serial,
                    "install -r -g " + Quote(apkPath), 30000);
                if (!install.Started)
                {
                    error = "无法执行 adb install：" + (install.StartError ?? "启动失败");
                    return false;
                }
                if (install.TimedOut)
                {
                    error = "安装手机端找手机组件超时（30 秒）。请解锁手机并在弹窗中允许安装后重试。";
                    return false;
                }
                string text = install.Combined;
                if (install.ExitCode != 0
                    || text.IndexOf("Failure", StringComparison.OrdinalIgnoreCase) >= 0
                    || text.IndexOf("Exception", StringComparison.OrdinalIgnoreCase) >= 0
                    || text.IndexOf("Success", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    error = "安装手机端找手机组件失败：" + Shorten(text, 280)
                        + "。请确认手机已允许通过 ADB 安装应用。";
                    return false;
                }
                SettingsStore.Log("手机辅助组件：安装成功");
            }

            // 安装后显式授予所需权限；重复执行是安全的。
            // WRITE_SECURE_SETTINGS 用于 Android 13+ 开机后重新开启原生无线调试；
            // 位置/附近 Wi-Fi 权限用于读取当前 Wi-Fi BSSID。
            string[] permissions =
            {
                "android.permission.CAMERA",
                "android.permission.WRITE_SECURE_SETTINGS",
                "android.permission.ACCESS_FINE_LOCATION",
                "android.permission.ACCESS_COARSE_LOCATION",
                "android.permission.NEARBY_WIFI_DEVICES"
            };
            foreach (string permission in permissions)
            {
                try
                {
                    RunAdb(env, serial,
                        "shell pm grant " + PackageName + " " + permission, 6000);
                }
                catch { }
            }
            return true;
        }

        private static void ParseWirelessInfo(string text, ref string bssid, ref string ssid)
        {
            if (string.IsNullOrEmpty(text)) return;
            foreach (string rawLine in text.Split('\n'))
            {
                string line = rawLine.Trim('\r', ' ', '\t');
                if (line.StartsWith("bssid=", StringComparison.OrdinalIgnoreCase))
                {
                    string value = line.Substring("bssid=".Length).Trim();
                    if (value.Length > 0) bssid = value;
                }
                else if (line.StartsWith("ssid=", StringComparison.OrdinalIgnoreCase))
                {
                    string value = line.Substring("ssid=".Length).Trim();
                    if (value.Length > 0) ssid = value;
                }
            }
            Match m = Regex.Match(text, @"WIRELESS_INFO\s+bssid=(\S*)\s+ssid=([^\r\n]*)");
            if (m.Success)
            {
                string b = m.Groups[1].Value.Trim();
                string s = m.Groups[2].Value.Trim();
                if (b.Length > 0) bssid = b;
                if (s.Length > 0) ssid = s;
            }
        }

        private static bool IsValidBssid(string bssid)
        {
            if (string.IsNullOrWhiteSpace(bssid)) return false;
            if (!Regex.IsMatch(bssid.Trim(), @"^[0-9A-Fa-f]{2}(:[0-9A-Fa-f]{2}){5}$"))
                return false;
            return !string.Equals(bssid.Trim(), "02:00:00:00:00:00", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(bssid.Trim(), "00:00:00:00:00:00", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 通过辅助组件查询手机当前 Wi-Fi 的 BSSID（以及 SSID）。
        /// 需要辅助组件已安装且已授予位置/附近 Wi-Fi 权限。
        /// </summary>
        public static bool QueryWifiInfo(ScrcpyEnvironment env, string serial,
            out string bssid, out string ssid, out string error)
        {
            bssid = null;
            ssid = null;
            error = null;
            if (env == null || !env.HasAdb)
            {
                error = "未找到可用的 adb.exe。";
                return false;
            }
            if (string.IsNullOrWhiteSpace(serial))
            {
                error = "未选择已授权的手机。";
                return false;
            }

            try
            {
                RunAdb(env, serial, "shell rm -f " + Quote(WirelessInfoPath), 4000);
            }
            catch { }

            // 用无界面 Activity 而不是广播接收器：部分荣耀/华为系统会拦截后台广播
            // （BroadcastQueue shouldPreventSendBroadcast），显式启动 Activity 更可靠。
            AdbResult launch = RunAdb(env, serial,
                "shell am start -W -n " + WirelessInfoActivityComponent, 10000);
            if (!launch.Started)
            {
                error = "无法执行 adb：" + (launch.StartError ?? "启动失败");
                return false;
            }
            if (launch.TimedOut)
            {
                error = "查询手机 Wi-Fi 信息超时。";
                return false;
            }
            string launchText = launch.Combined;
            if (launchText.IndexOf("Error:", StringComparison.OrdinalIgnoreCase) >= 0
                || launchText.IndexOf("Exception", StringComparison.OrdinalIgnoreCase) >= 0
                || launchText.IndexOf("Permission Denial", StringComparison.OrdinalIgnoreCase) >= 0
                || launchText.IndexOf("does not exist", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                error = "启动 Wi-Fi 信息查询组件失败：" + Shorten(launchText, 200);
                return false;
            }

            for (int poll = 0; poll < 10; poll++)
            {
                Thread.Sleep(poll == 0 ? 200 : 150);
                AdbResult cat = RunAdb(env, serial,
                    "shell cat " + Quote(WirelessInfoPath), 5000);
                if (cat.Started && !cat.TimedOut && cat.ExitCode == 0)
                {
                    ParseWirelessInfo(cat.StdOut, ref bssid, ref ssid);
                    if (!string.IsNullOrEmpty(bssid)) break;
                }
            }

            if (string.IsNullOrEmpty(bssid))
            {
                // Some ROMs restrict /sdcard/Android/data from shell; the helper also logs the values.
                AdbResult log = RunAdb(env, serial,
                    "logcat -d -t 80 -s BatteryCareFindPhone:I", 5000);
                if (log.Started && !log.TimedOut)
                    ParseWirelessInfo(log.StdOut, ref bssid, ref ssid);
            }

            if (!IsValidBssid(bssid))
            {
                error = "未获取到手机当前 Wi-Fi 的 BSSID（" + (string.IsNullOrEmpty(bssid) ? "无返回" : bssid)
                    + "）。请确认手机已连接 Wi-Fi、已开启定位服务并已授予辅助组件位置权限。";
                bssid = null;
                return false;
            }
            bssid = bssid.Trim();
            return true;
        }

        private static bool CheckAmStart(AdbResult r, string action, out string error)
        {
            error = null;
            if (!r.Started)
            {
                error = "无法执行 adb：" + (r.StartError ?? "启动失败");
                return false;
            }
            if (r.TimedOut)
            {
                error = "调用手机端找手机组件超时。";
                return false;
            }
            string text = r.Combined;
            if (text.IndexOf("Error:", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("Error type", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("Permission Denial", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("does not exist", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("Exception", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                error = action + "找手机组件失败：" + Shorten(text, 280);
                return false;
            }
            if (r.ExitCode != 0
                && text.IndexOf("Starting:", StringComparison.OrdinalIgnoreCase) < 0)
            {
                error = action + "找手机组件失败：" + Shorten(text, 280);
                return false;
            }
            return true;
        }

        public static bool Start(ScrcpyEnvironment env, string serial, out string error)
        {
            return Start(env, serial, null, out error);
        }

        public static bool Start(ScrcpyEnvironment env, string serial, string runId,
            out string error)
        {
            if (!EnsureInstalled(env, serial, out error)) return false;
            string command = "shell am start -n " + ActivityComponent + " --es action start";
            if (!string.IsNullOrWhiteSpace(runId))
                command += " --es run " + runId.Trim();
            AdbResult r = RunAdb(env, serial, command, 10000);
            return CheckAmStart(r, "启动", out error);
        }

        public static bool Stop(ScrcpyEnvironment env, string serial, out string error)
        {
            error = null;
            if (env == null || !env.HasAdb)
            {
                error = "未找到可用的 adb.exe。";
                return false;
            }
            if (string.IsNullOrWhiteSpace(serial))
            {
                error = "没有正在找手机的设备。";
                return false;
            }
            // 用包内广播停止：界面未运行时不会启动 Activity，也不会点亮屏幕。
            AdbResult r = RunAdb(env, serial,
                "shell am broadcast -a " + ActionStop + " -p " + PackageName, 6000);
            if (!r.Started)
            {
                error = "无法执行 adb：" + (r.StartError ?? "启动失败");
                return false;
            }
            if (r.TimedOut)
            {
                error = "停止找手机超时。";
                return false;
            }
            string text = r.Combined;
            if (text.IndexOf("Error:", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("Permission Denial", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("Exception", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("device offline", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                error = "停止找手机失败：" + Shorten(text, 280);
                return false;
            }
            return true;
        }
    }
}
