using System;
using System.IO;
using System.Management;
using System.Threading;

namespace BatteryCare
{
    /// <summary>
    /// 只读诊断：订阅 ACPI WMI 的 OemWMIEvent，记录按键事件码。
    /// </summary>
    public static class HotkeyProbe
    {
        private static readonly object LogLock = new object();
        private static string _logPath;

        public static int Run(int seconds)
        {
            _logPath = Path.Combine(AppPaths.DataDir, "hotkey_probe.log");
            try
            {
                File.WriteAllText(_logPath,
                    "=== Hotkey probe start " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ===\r\n", System.Text.Encoding.UTF8);
            }
            catch { }

            Log("管理员=" + Win32.IsAdministrator() + "，等待 " + seconds + " 秒；请按 Fn+F7 / Fn+F8 等键。");
            ManagementEventWatcher watcher = null;
            DateTime sawMic = DateTime.MinValue;
            DateTime sawCam = DateTime.MinValue;
            int count = 0;
            try
            {
                var query = new WqlEventQuery("SELECT * FROM OemWMIEvent");
                watcher = new ManagementEventWatcher(new ManagementScope("root\\wmi"), query);
                watcher.EventArrived += (s, e) =>
                {
                    Interlocked.Increment(ref count);
                    try
                    {
                        var ev = e.NewEvent;
                        var sb = new System.Text.StringBuilder();
                        sb.Append("EVENT #").Append(count).Append(" @ ").Append(DateTime.Now.ToString("HH:mm:ss.fff"));
                        int force = -1;
                        foreach (PropertyData p in ev.Properties)
                        {
                            string value = p.Value == null ? "<null>" : p.Value.ToString();
                            sb.Append(" | ").Append(p.Name).Append("=").Append(value);
                            if (string.Equals(p.Name, "Force", StringComparison.OrdinalIgnoreCase))
                            {
                                int.TryParse(value, out force);
                            }
                        }
                        sb.Append(" | parsedForce=").Append(force);
                        Log(sb.ToString());
                        if (force == 647) sawMic = DateTime.Now;
                        if (force == 648) sawCam = DateTime.Now;
                    }
                    catch (Exception ex)
                    {
                        Log("事件处理异常：" + ex);
                    }
                };
                watcher.Start();
                Log("OemWMIEvent 订阅成功。");
            }
            catch (Exception ex)
            {
                Log("订阅失败：" + ex);
                return 1;
            }

            DateTime deadline = DateTime.Now.AddSeconds(Math.Max(5, seconds));
            try
            {
                while (DateTime.Now < deadline)
                {
                    Thread.Sleep(150);
                    if (sawMic != DateTime.MinValue && sawCam != DateTime.MinValue)
                    {
                        DateTime latest = sawMic > sawCam ? sawMic : sawCam;
                        if ((DateTime.Now - latest).TotalSeconds >= 5)
                            break;
                    }
                }
            }
            catch { }
            try { watcher.Stop(); watcher.Dispose(); } catch { }
            Log("=== Hotkey probe end; count=" + count + " ===");
            return 0;
        }

        private static void Log(string text)
        {
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + text + "\r\n";
            lock (LogLock)
            {
                try { File.AppendAllText(_logPath, line, System.Text.Encoding.UTF8); } catch { }
            }
            try { SettingsStore.Log("热键探针：" + text); } catch { }
        }
    }
}
