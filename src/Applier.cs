using System;

namespace BatteryCare
{
    public static class Applier
    {
        public static int ApplyFull()
        {
            try
            {
                ChargeControl.Set(95, 100);
                Threshold actual = ChargeControl.Read();
                SettingsStore.Log("应急恢复充满成功：" + actual);
                return 0;
            }
            catch (Exception ex)
            {
                SettingsStore.LogException("应急恢复充满失败", ex);
                return 1;
            }
        }

        public static int ApplySaved()
        {
            AppSettings settings = SettingsStore.Load();
            Threshold t = settings.GetThreshold();
            if (t.Start >= t.Stop)
            {
                SettingsStore.Log("应用失败：无效阈值 " + t);
                return 3;
            }
            try
            {
                ChargeControl.Set(t.Start, t.Stop);
                Threshold actual = ChargeControl.Read();
                settings.LastAppliedUtc = DateTime.UtcNow;
                SettingsStore.Save(settings);
                SettingsStore.Log("后台应用成功：" + actual + "（请求 " + t + "）");
                return 0;
            }
            catch (Exception ex)
            {
                SettingsStore.LogException("后台应用失败" + Environment.NewLine + "请求：" + t, ex);
                return 1;
            }
        }
    }
}
