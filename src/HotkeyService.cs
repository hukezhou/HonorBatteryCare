using System;
using System.Management;

namespace BatteryCare
{
    /// <summary>
    /// 监听 Windows ACPI WMI 的 OemWMIEvent。Honor 键盘的 Fn 快捷键
    /// （Fn+F7=647、Fn+F8=648 等）由固件通过该事件上报，Force 属性即快捷键编号。
    /// </summary>
    public sealed class HotkeyService : IDisposable
    {
        private ManagementEventWatcher _watcher;
        private readonly Action<int> _callback;
        private readonly object _debounceLock = new object();
        private int _lastForce = -1;
        private DateTime _lastTime = DateTime.MinValue;
        private bool _started;

        public bool IsRunning
        {
            get { return _started; }
        }

        public HotkeyService(Action<int> callback)
        {
            _callback = callback;
        }

        public bool Start()
        {
            if (_started) return true;
            try
            {
                var scope = new ManagementScope("root\\wmi");
                scope.Connect();
                var query = new WqlEventQuery("SELECT * FROM OemWMIEvent");
                _watcher = new ManagementEventWatcher(scope, query);
                _watcher.EventArrived += OnEventArrived;
                _watcher.Start();
                _started = true;
                SettingsStore.Log("Fn 快捷键监听已启动（OemWMIEvent）。");
                return true;
            }
            catch (Exception ex)
            {
                _started = false;
                try { if (_watcher != null) { _watcher.EventArrived -= OnEventArrived; _watcher.Dispose(); } } catch { }
                _watcher = null;
                SettingsStore.LogException("启动 Fn 快捷键监听失败", ex);
                return false;
            }
        }

        public void Stop()
        {
            if (!_started && _watcher == null) return;
            _started = false;
            try
            {
                if (_watcher != null)
                {
                    _watcher.EventArrived -= OnEventArrived;
                    _watcher.Stop();
                    _watcher.Dispose();
                }
            }
            catch (Exception ex)
            {
                SettingsStore.Log("停止 Fn 快捷键监听异常：" + ex.Message);
            }
            _watcher = null;
            SettingsStore.Log("Fn 快捷键监听已停止。");
        }

        private void OnEventArrived(object sender, EventArrivedEventArgs e)
        {
            try
            {
                var ev = e.NewEvent;
                if (ev == null) return;
                PropertyData prop = ev.Properties["Force"];
                if (prop == null || prop.Value == null) return;
                int force;
                if (!int.TryParse(Convert.ToString(prop.Value), out force)) return;

                lock (_debounceLock)
                {
                    DateTime now = DateTime.Now;
                    if (force == _lastForce && (now - _lastTime).TotalMilliseconds < 400)
                        return;
                    _lastForce = force;
                    _lastTime = now;
                }

                SettingsStore.Log("Fn 快捷键事件：Force=" + force);
                if (_callback != null) _callback(force);
            }
            catch (Exception ex)
            {
                SettingsStore.LogException("处理 Fn 快捷键事件异常", ex);
            }
        }

        public void Dispose()
        {
            Stop();
        }

        public static string Describe(int force)
        {
            switch (force)
            {
                case 641: return "亮度降低";
                case 642: return "亮度提高";
                case 644: return "静音";
                case 645: return "音量降低";
                case 646: return "音量提高";
                case 647: return "麦克风开关";
                case 648: return "摄像头开关";
                case 649: return "WiFi 开关";
                case 650: return "打开电脑管家";
                case 652:
                case 653: return "Win 功能键";
                case 643:
                case 675: return "触摸板";
                case 656:
                case 657: return "TBT";
                case 659:
                case 660: return "外设提示";
                case 662: return "充电器提示";
                case 672:
                case 673:
                case 677:
                case 678:
                case 680: return "性能模式";
                case 679: return "刷新率";
                case 689:
                case 690:
                case 691:
                case 692: return "自动键盘灯";
                default: return "未知功能";
            }
        }
    }
}
