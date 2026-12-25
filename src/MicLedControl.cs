using System;

namespace BatteryCare
{
    /// <summary>
    /// 控制 F7 按键上的麦克风指示灯。
    /// 协议：MICMUTE_LED_SET = 0x00000B04（ACPI \SMLS），
    /// 经 OemWMIfun 传入 [0x04, 0x0B, 灯状态, ...]，arg[2]=1 灯亮、0 灯灭。
    /// </summary>
    public static class MicLedControl
    {
        public static bool TrySet(bool ledOn, out string error)
        {
            error = null;
            try
            {
                byte[] input = new byte[64];
                input[0] = 0x04;
                input[1] = 0x0B;
                input[2] = (byte)(ledOn ? 1 : 0);
                byte[] output = ChargeControl.InvokeRaw(input);
                if (output == null || output.Length < 1)
                {
                    error = "WMI 返回数据为空";
                    return false;
                }
                if (output[0] != 0)
                {
                    error = "固件返回错误状态 0x" + output[0].ToString("X2");
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name + " - " + ex.Message;
                return false;
            }
        }
    }
}
