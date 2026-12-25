using System;

namespace BatteryCare
{
    /// <summary>
    /// 让 F7 指示灯的亮灭跟随默认录音设备的静音状态：
    /// 麦克风开启（未静音）→ 灯亮；麦克风静音 → 灯灭。
    /// 在按键切换、程序启动、静音状态被其他程序改变、切换默认麦克风后都会同步。
    /// </summary>
    public sealed class MicLedSync
    {
        private readonly object _lock = new object();
        private bool _hasApplied;
        private bool _lastMuted;
        private DateTime _lastErrorLogUtc = DateTime.MinValue;

        public void Reset()
        {
            lock (_lock)
            {
                _hasApplied = false;
            }
        }

        public bool ApplyForMute(bool muted, bool force, out string error)
        {
            error = null;
            lock (_lock)
            {
                if (!force && _hasApplied && _lastMuted == muted)
                    return true;

                string setError;
                bool ledOn = !muted;
                if (!MicLedControl.TrySet(ledOn, out setError))
                {
                    error = setError;
                    DateTime now = DateTime.UtcNow;
                    if ((now - _lastErrorLogUtc).TotalSeconds >= 30)
                    {
                        _lastErrorLogUtc = now;
                        SettingsStore.Log("麦克风指示灯同步失败（请求"
                            + (ledOn ? "灯亮" : "灯灭") + "）：" + setError);
                    }
                    return false;
                }

                _hasApplied = true;
                _lastMuted = muted;
                SettingsStore.Log("麦克风指示灯同步：麦克风"
                    + (muted ? "静音 → 灯灭" : "开启 → 灯亮"));
                return true;
            }
        }

        public bool Poll(bool force, out string error)
        {
            error = null;
            bool muted;
            string muteError;
            if (!MicToggle.TryGetMute(out muted, out muteError))
            {
                error = muteError;
                DateTime now = DateTime.UtcNow;
                lock (_lock)
                {
                    if ((now - _lastErrorLogUtc).TotalSeconds >= 30)
                    {
                        _lastErrorLogUtc = now;
                        SettingsStore.Log("麦克风指示灯同步：读取默认录音设备失败：" + muteError);
                    }
                }
                return false;
            }
            return ApplyForMute(muted, force, out error);
        }
    }
}
