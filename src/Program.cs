using System;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using WinFormsTimer = System.Windows.Forms.Timer;

namespace BatteryCare
{
    internal static class Program
    {
        private static Mutex _uiMutex;

        [STAThread]
        private static void Main(string[] args)
        {
            args = args ?? new string[0];
            bool autostart = HasArg(args, "--autostart");
            bool diagnose = HasArg(args, "--diagnose");
            bool selftest = HasArg(args, "--selftest");
            bool apply = HasArg(args, "--apply");
            bool installTask = HasArg(args, "--install-task");
            bool removeTask = HasArg(args, "--remove-task");
            bool full = HasArg(args, "--full");
            bool testToast = HasArg(args, "--test-toast");
            bool screenshot = HasArg(args, "--screenshot");
            bool toastShot = HasArg(args, "--toast-shot");
            bool hotkeyProbe = HasArg(args, "--hotkey-probe");
            bool testMic = HasArg(args, "--test-mic");
            bool testCamera = HasArg(args, "--test-camera");
            bool silent = HasArg(args, "--silent");
            bool ui = !diagnose && !selftest && !apply && !installTask && !removeTask && !full && !testToast && !screenshot && !toastShot && !hotkeyProbe && !testMic && !testCamera;

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => SettingsStore.LogException("界面线程异常", e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                var ex = e.ExceptionObject as Exception;
                SettingsStore.LogException("未处理异常", ex ?? new Exception("unknown"));
            };

            if (!Win32.IsAdministrator())
            {
                SettingsStore.Log("当前进程不是管理员；参数=" + string.Join(" ", args));
                if (autostart || apply)
                {
                    // 计划任务应该以最高权限运行；如果这里不是管理员，说明任务配置失败。
                    if (!silent)
                        MessageBox.Show("程序需要管理员权限才能读写充电上限。\n请右键以管理员身份运行。", "权限不足", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    Environment.Exit(2);
                    return;
                }

                if (Win32.RelaunchAsAdmin(string.Join(" ", args)))
                {
                    Environment.Exit(0);
                    return;
                }

                MessageBox.Show("程序需要管理员权限（UAC）才能读写充电上限。", "权限不足", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                Environment.Exit(2);
                return;
            }

            Win32.TryInitializeComSecurity();

            if (diagnose)
            {
                Environment.Exit(Diagnostics.Run(silent));
                return;
            }
            if (selftest)
            {
                Environment.Exit(Diagnostics.SelfTest(silent));
                return;
            }
            if (hotkeyProbe)
            {
                int seconds = 300;
                int idx = Array.FindIndex(args, a => string.Equals(a, "--hotkey-probe", StringComparison.OrdinalIgnoreCase));
                if (idx >= 0 && idx + 1 < args.Length)
                {
                    int parsed;
                    if (int.TryParse(args[idx + 1], out parsed)) seconds = parsed;
                }
                Environment.Exit(HotkeyProbe.Run(seconds));
                return;
            }
            if (testMic)
            {
                Environment.Exit(TestMic());
                return;
            }
            if (testCamera)
            {
                Environment.Exit(TestCamera());
                return;
            }
            if (apply)
            {
                Environment.Exit(Applier.ApplySaved());
                return;
            }
            if (full)
            {
                Environment.Exit(Applier.ApplyFull());
                return;
            }
            if (installTask || removeTask)
            {
                TaskScheduler.Result result = TaskScheduler.Ensure(installTask, Application.ExecutablePath);
                SettingsStore.Log((installTask ? "安装任务" : "删除任务") + "：ExitCode=" + result.ExitCode + " " + result.Output);
                Environment.Exit(result.ExitCode);
                return;
            }
            if (testToast)
            {
                ToastForm.ShowToast("充电提醒已就绪", "插电、达到上限和充满时都会以这种弹窗提醒你。", null);
                var timer = new WinFormsTimer { Interval = 7500 };
                timer.Tick += (s, e) =>
                {
                    timer.Stop();
                    Application.Exit();
                };
                timer.Start();
                Application.Run();
                Environment.Exit(0);
                return;
            }
            if (toastShot)
            {
                string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "BatteryCare_toast.png");
                var toast = ToastForm.ShowToast("充电提醒已就绪", "插电、达到上限和充满时都会以这种弹窗提醒你。", null);
                var timer = new WinFormsTimer { Interval = 1200 };
                timer.Tick += (s, e) =>
                {
                    timer.Stop();
                    try
                    {
                        using (var bmp = new System.Drawing.Bitmap(toast.Width, toast.Height))
                        {
                            toast.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, toast.Width, toast.Height));
                            bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
                        }
                        SettingsStore.Log("弹窗截图已保存：" + path);
                    }
                    catch (Exception ex)
                    {
                        SettingsStore.LogException("弹窗截图失败", ex);
                    }
                    Environment.Exit(0);
                };
                timer.Start();
                Application.Run();
                Environment.Exit(0);
                return;
            }
            if (screenshot)
            {
                string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "BatteryCare_ui.png");
                string bottomPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "BatteryCare_ui_bottom.png");
                var form = new MainForm(false);
                form.Show();
                int step = 0;
                var timer = new WinFormsTimer { Interval = 2000 };
                timer.Tick += (s, e) =>
                {
                    try
                    {
                        if (step == 0)
                        {
                            step = 1;
                            using (var bmp = new System.Drawing.Bitmap(form.Width, form.Height))
                            {
                                form.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, form.Width, form.Height));
                                bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
                            }
                            SettingsStore.Log("截图已保存：" + path);
                            form.ScrollToBottom();
                            return;
                        }
                    }
                    catch (Exception ex)
                    {
                        SettingsStore.LogException("截图失败", ex);
                    }
                    timer.Stop();
                    try
                    {
                        using (var bmp = new System.Drawing.Bitmap(form.Width, form.Height))
                        {
                            form.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, form.Width, form.Height));
                            bmp.Save(bottomPath, System.Drawing.Imaging.ImageFormat.Png);
                        }
                        SettingsStore.Log("截图已保存：" + bottomPath);
                    }
                    catch (Exception ex)
                    {
                        SettingsStore.LogException("截图失败", ex);
                    }
                    Environment.Exit(0);
                };
                timer.Start();
                Application.Run(form);
                Environment.Exit(0);
                return;
            }

            // UI 单实例：第二次启动时唤起已经运行的主窗口。
            bool created;
            _uiMutex = new Mutex(true, @"Global\HonorBatteryCare_UI", out created);
            if (!created)
            {
                if (!autostart)
                {
                    try
                    {
                        using (var show = EventWaitHandle.OpenExisting("HonorBatteryCare_Show"))
                            show.Set();
                    }
                    catch { }
                }
                return;
            }

            SettingsStore.Log("程序启动（管理员）；自动启动=" + autostart);
            try
            {
                Application.Run(new MainForm(autostart));
            }
            catch (Exception ex)
            {
                SettingsStore.LogException("主程序异常", ex);
                if (!autostart)
                    MessageBox.Show("程序异常：\n" + ex.Message + "\n\n日志：" + AppPaths.LogFile, "BatteryCare", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                try { _uiMutex.ReleaseMutex(); } catch { }
                try { _uiMutex.Dispose(); } catch { }
            }
        }

        private static int TestMic()
        {
            bool muted;
            string error;
            if (!MicToggle.TryGetMute(out muted, out error))
            {
                SettingsStore.Log("麦克风测试：读取初始状态失败：" + error);
                return 1;
            }
            SettingsStore.Log("麦克风测试：初始静音=" + muted);
            string ledError;
            bool ledOk = MicLedControl.TrySet(!muted, out ledError);
            SettingsStore.Log("麦克风测试：初始指示灯同步 " + (ledOk ? "成功" : "失败 - " + ledError));
            bool after;
            if (!MicToggle.TryToggle(out after, out error))
            {
                SettingsStore.Log("麦克风测试：切换失败：" + error);
                return 1;
            }
            SettingsStore.Log("麦克风测试：切换后静音=" + after);
            bool ledOk2 = MicLedControl.TrySet(!after, out ledError);
            SettingsStore.Log("麦克风测试：切换后指示灯同步 " + (ledOk2 ? "成功" : "失败 - " + ledError));
            if (after == muted)
            {
                SettingsStore.Log("麦克风测试：切换后状态未变化。");
                return 1;
            }
            bool restore;
            if (MicToggle.TryToggle(out restore, out error) && restore == muted)
            {
                bool ledOk3 = MicLedControl.TrySet(!restore, out ledError);
                SettingsStore.Log("麦克风测试：已恢复初始状态，静音=" + restore
                    + "；指示灯同步 " + (ledOk3 ? "成功" : "失败 - " + ledError));
                return (ledOk && ledOk2 && ledOk3) ? 0 : 1;
            }
            SettingsStore.Log("麦克风测试：恢复初始状态失败：" + error);
            return 1;
        }

        private static int TestCamera()
        {
            bool enabled;
            string error;
            if (!CameraToggle.TryGetEnabled(out enabled, out error))
            {
                SettingsStore.Log("摄像头测试：读取初始状态失败：" + error);
                return 1;
            }
            SettingsStore.Log("摄像头测试：初始启用=" + enabled);
            bool after;
            if (!CameraToggle.TryToggle(out after, out error))
            {
                SettingsStore.Log("摄像头测试：切换失败：" + error);
                return 1;
            }
            SettingsStore.Log("摄像头测试：切换后启用=" + after);
            if (after == enabled)
            {
                SettingsStore.Log("摄像头测试：切换后状态未变化。");
                return 1;
            }
            bool restore;
            if (CameraToggle.TryToggle(out restore, out error) && restore == enabled)
            {
                SettingsStore.Log("摄像头测试：已恢复初始状态，启用=" + restore);
                return 0;
            }
            SettingsStore.Log("摄像头测试：恢复初始状态失败：" + error);
            return 1;
        }

        private static bool HasArg(string[] args, string value)
        {
            return args.Any(a => string.Equals(a, value, StringComparison.OrdinalIgnoreCase));
        }
    }
}
