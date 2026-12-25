using System;
using System.Diagnostics;
using System.Text;

namespace BatteryCare
{
    public static class TaskScheduler
    {
        public const string TaskName = "HonorBatteryCare_AutoStart";

        public static bool Exists()
        {
            Result result = Run("/Query /TN \"" + TaskName + "\"");
            return result.ExitCode == 0;
        }

        public static Result Ensure(bool enabled, string exePath)
        {
            if (!enabled)
            {
                if (Exists())
                {
                    Result del = Run("/Delete /TN \"" + TaskName + "\" /F");
                    if (del.ExitCode == 0)
                        SettingsStore.Log("已删除开机自动恢复任务");
                    else
                        SettingsStore.Log("删除计划任务失败：" + del.Output);
                    return del;
                }
                return new Result { ExitCode = 0, Output = "任务未启用" };
            }

            string taskRun = "\\\"" + exePath + "\\\" --autostart";
            string args = "/Create /TN \"" + TaskName + "\" /TR \"" + taskRun + "\" /SC ONLOGON /RL HIGHEST /F";
            Result result = Run(args);
            if (result.ExitCode == 0)
                SettingsStore.Log("已创建/更新开机自动恢复任务：" + TaskName);
            else
                SettingsStore.Log("创建计划任务失败：" + result.Output);
            return result;
        }

        public static Result RunNow()
        {
            return Run("/Run /TN \"" + TaskName + "\"");
        }

        private static Result Run(string arguments)
        {
            try
            {
                var psi = new ProcessStartInfo("schtasks.exe", arguments)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.Default,
                    StandardErrorEncoding = Encoding.Default
                };
                using (var p = Process.Start(psi))
                {
                    if (p == null) return new Result { ExitCode = -1, Output = "无法启动 schtasks.exe" };
                    string stdout = p.StandardOutput.ReadToEnd();
                    string stderr = p.StandardError.ReadToEnd();
                    if (!p.WaitForExit(20000))
                    {
                        try { p.Kill(); } catch { }
                        return new Result { ExitCode = -1, Output = "schtasks 超时" };
                    }
                    string output = (stdout + (string.IsNullOrWhiteSpace(stderr) ? string.Empty : Environment.NewLine + stderr)).Trim();
                    return new Result { ExitCode = p.ExitCode, Output = output };
                }
            }
            catch (Exception ex)
            {
                return new Result { ExitCode = -1, Output = ex.Message };
            }
        }

        public struct Result
        {
            public int ExitCode;
            public string Output;
            public bool Success { get { return ExitCode == 0; } }
        }
    }
}
