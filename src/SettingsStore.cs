using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace BatteryCare
{
    public enum ChargeMode
    {
        House,
        Work,
        Travel,
        Custom
    }

    public struct Threshold
    {
        public int Start;
        public int Stop;

        public Threshold(int start, int stop)
        {
            Start = start;
            Stop = stop;
        }

        public override string ToString()
        {
            return Start.ToString(CultureInfo.InvariantCulture) + "% ↔ " + Stop.ToString(CultureInfo.InvariantCulture) + "%";
        }
    }

    public sealed class AppSettings
    {
        public ChargeMode Mode = ChargeMode.House;
        public int CustomStart = 40;
        public int CustomStop = 70;
        public bool AutoStart = true;
        public bool Notifications = true;
        public bool Hotkeys = true;
        public string ScrcpyPath = "";
        public string ScrcpyWirelessAddress = "";
        public bool FirstRunDone = false;
        public DateTime LastAppliedUtc = DateTime.MinValue;

        public static Threshold Preset(ChargeMode mode)
        {
            switch (mode)
            {
                case ChargeMode.House:
                    return new Threshold(40, 70);
                case ChargeMode.Work:
                    return new Threshold(70, 90);
                case ChargeMode.Travel:
                    return new Threshold(95, 100);
                default:
                    return new Threshold(40, 70);
            }
        }

        public Threshold GetThreshold()
        {
            if (Mode == ChargeMode.Custom)
            {
                return new Threshold(Clamp(CustomStart, 0, 95), Clamp(CustomStop, 40, 100));
            }
            return Preset(Mode);
        }

        public static int Clamp(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }

    public static class AppPaths
    {
        private static string _dataDir;

        public static string DataDir
        {
            get
            {
                if (_dataDir == null)
                {
                    string root = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
                    _dataDir = Path.Combine(root, "HonorBatteryCare");
                    try { Directory.CreateDirectory(_dataDir); } catch { }
                }
                return _dataDir;
            }
        }

        public static string SettingsFile
        {
            get { return Path.Combine(DataDir, "settings.ini"); }
        }

        public static string LogFile
        {
            get { return Path.Combine(DataDir, "app.log"); }
        }

        public static string DiagnoseFile
        {
            get { return Path.Combine(DataDir, "diagnose.log"); }
        }
    }

    public static class SettingsStore
    {
        private static readonly object LogLock = new object();

        public static AppSettings Load()
        {
            var s = new AppSettings();
            if (File.Exists(AppPaths.SettingsFile))
            {
                try
                {
                    foreach (string line in File.ReadAllLines(AppPaths.SettingsFile, Encoding.UTF8))
                    {
                        int idx = line.IndexOf('=');
                        if (idx <= 0) continue;
                        string key = line.Substring(0, idx).Trim();
                        string value = line.Substring(idx + 1).Trim();
                        switch (key)
                        {
                            case "Mode":
                                ChargeMode mode;
                                if (Enum.TryParse(value, true, out mode)) s.Mode = mode;
                                break;
                            case "CustomStart":
                                s.CustomStart = ParseInt(value, s.CustomStart);
                                break;
                            case "CustomStop":
                                s.CustomStop = ParseInt(value, s.CustomStop);
                                break;
                            case "AutoStart":
                                s.AutoStart = ParseBool(value, s.AutoStart);
                                break;
                            case "Notifications":
                                s.Notifications = ParseBool(value, s.Notifications);
                                break;
                            case "Hotkeys":
                                s.Hotkeys = ParseBool(value, s.Hotkeys);
                                break;
                            case "ScrcpyPath":
                                s.ScrcpyPath = value;
                                break;
                            case "ScrcpyWirelessAddress":
                                s.ScrcpyWirelessAddress = value;
                                break;
                            case "FirstRunDone":
                                s.FirstRunDone = ParseBool(value, s.FirstRunDone);
                                break;
                            case "LastAppliedUtc":
                                DateTime dt;
                                if (DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out dt))
                                    s.LastAppliedUtc = dt;
                                break;
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log("读取设置失败：" + ex.Message);
                }
            }

            s.CustomStart = AppSettings.Clamp(s.CustomStart, 0, 95);
            s.CustomStop = AppSettings.Clamp(s.CustomStop, 40, 100);

            if (!s.FirstRunDone)
            {
                TryDetectPcManagerMode(s);
                s.FirstRunDone = true;
                Save(s);
                Log("首次运行：已写入默认设置（" + DescribeMode(s.Mode) + "）");
            }

            return s;
        }

        private static void TryDetectPcManagerMode(AppSettings s)
        {
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\PCManager\MBAPowerManager"))
                {
                    if (key == null) return;
                    object statusObj = key.GetValue("PowerSafeManagerStatus");
                    object modeObj = key.GetValue("PowerSafeManagerMode");
                    int status = statusObj == null ? 0 : Convert.ToInt32(statusObj);
                    int mode = modeObj == null ? 0 : Convert.ToInt32(modeObj);
                    Log("检测到电脑管家电池设置：Status=" + status + ", Mode=" + mode);
                    if (status == 1)
                    {
                        if (mode == 0) s.Mode = ChargeMode.House;
                        else if (mode == 1) s.Mode = ChargeMode.Work;
                        else if (mode == 2) s.Mode = ChargeMode.Travel;
                        else s.Mode = ChargeMode.House;
                    }
                    else
                    {
                        s.Mode = ChargeMode.Travel; // 原来关闭限制时，默认不限制到 100%
                    }
                    Threshold t = AppSettings.Preset(s.Mode);
                    s.CustomStart = t.Start;
                    s.CustomStop = t.Stop;
                }
            }
            catch (Exception ex)
            {
                Log("读取电脑管家电池设置失败：" + ex.Message);
            }
        }

        public static void Save(AppSettings s)
        {
            try
            {
                Directory.CreateDirectory(AppPaths.DataDir);
                var sb = new StringBuilder();
                sb.AppendLine("Mode=" + s.Mode);
                sb.AppendLine("CustomStart=" + s.CustomStart.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("CustomStop=" + s.CustomStop.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("AutoStart=" + (s.AutoStart ? "true" : "false"));
                sb.AppendLine("Notifications=" + (s.Notifications ? "true" : "false"));
                sb.AppendLine("Hotkeys=" + (s.Hotkeys ? "true" : "false"));
                if (!string.IsNullOrEmpty(s.ScrcpyPath))
                    sb.AppendLine("ScrcpyPath=" + s.ScrcpyPath);
                if (!string.IsNullOrEmpty(s.ScrcpyWirelessAddress))
                    sb.AppendLine("ScrcpyWirelessAddress=" + s.ScrcpyWirelessAddress);
                sb.AppendLine("FirstRunDone=" + (s.FirstRunDone ? "true" : "false"));
                if (s.LastAppliedUtc != DateTime.MinValue)
                    sb.AppendLine("LastAppliedUtc=" + s.LastAppliedUtc.ToString("o", CultureInfo.InvariantCulture));
                File.WriteAllText(AppPaths.SettingsFile, sb.ToString(), Encoding.UTF8);
            }
            catch (Exception ex)
            {
                Log("保存设置失败：" + ex.Message);
            }
        }

        public static string DescribeMode(ChargeMode mode)
        {
            switch (mode)
            {
                case ChargeMode.House: return "家用 40% ↔ 70%";
                case ChargeMode.Work: return "办公 70% ↔ 90%";
                case ChargeMode.Travel: return "差旅 95% ↔ 100%";
                default: return "自定义";
            }
        }

        public static void Log(string message)
        {
            lock (LogLock)
            {
                try
                {
                    Directory.CreateDirectory(AppPaths.DataDir);
                    string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "  " + message + Environment.NewLine;
                    FileInfo fi = new FileInfo(AppPaths.LogFile);
                    if (fi.Exists && fi.Length > 2 * 1024 * 1024)
                    {
                        try { File.Delete(AppPaths.LogFile + ".old"); } catch { }
                        try { File.Move(AppPaths.LogFile, AppPaths.LogFile + ".old"); } catch { }
                    }
                    File.AppendAllText(AppPaths.LogFile, line, Encoding.UTF8);
                }
                catch { }
            }
        }

        public static void LogException(string context, Exception ex)
        {
            Log(context + "：" + ex.GetType().Name + " - " + ex.Message + Environment.NewLine + ex.StackTrace);
        }

        private static int ParseInt(string value, int fallback)
        {
            int v;
            return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : fallback;
        }

        private static bool ParseBool(string value, bool fallback)
        {
            if (string.IsNullOrWhiteSpace(value)) return fallback;
            bool v;
            if (bool.TryParse(value, out v)) return v;
            return value.Trim() == "1" ? true : value.Trim() == "0" ? false : fallback;
        }
    }
}
