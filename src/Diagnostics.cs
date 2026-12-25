using System;
using System.Globalization;
using System.IO;
using System.ServiceProcess;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace BatteryCare
{
    public static class Diagnostics
    {
        public static int Run(bool silent)
        {
            var sb = new StringBuilder();
            sb.AppendLine("=== BatteryCare 诊断 ===");
            sb.AppendLine("时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
            sb.AppendLine("程序：" + Application.ExecutablePath);
            sb.AppendLine("管理员：" + Win32.IsAdministrator());
            sb.AppendLine("系统：" + Environment.OSVersion.VersionString);
            sb.AppendLine();

            sb.AppendLine("--- WMI 实例 ---");
            sb.AppendLine(ChargeControl.GetDiagnosticInfo());

            sb.AppendLine("--- 当前阈值 ---");
            bool readOk = false;
            string thresholdText = "读取失败";
            try
            {
                Threshold t = ChargeControl.Read();
                readOk = true;
                thresholdText = t.ToString();
                sb.AppendLine("读取成功：" + thresholdText);
            }
            catch (Exception ex)
            {
                sb.AppendLine("读取失败：" + ex.Message);
                SettingsStore.LogException("诊断读取阈值失败", ex);
            }

            sb.AppendLine();
            sb.AppendLine("--- 电池信息 ---");
            try
            {
                BatterySnapshot b = BatteryInfo.Read(true);
                sb.AppendLine("电量：" + b.Percent + "%");
                sb.AppendLine("状态：" + b.StatusText);
                sb.AppendLine("电源：" + (b.PowerOnline ? "已接通" : "电池供电") + "，充电：" + b.Charging);
                sb.AppendLine("剩余容量：" + b.RemainingCapacity + " mWh");
                sb.AppendLine("满充容量：" + b.FullChargeCapacity + " mWh");
                sb.AppendLine("设计容量：" + b.DesignCapacity + " mWh");
                sb.AppendLine("健康度：" + (b.HealthPercent < 0 ? "N/A" : b.HealthPercent.ToString("0.0", CultureInfo.InvariantCulture) + "%"));
                sb.AppendLine("循环次数：" + (b.CycleCount < 0 ? "N/A" : b.CycleCount.ToString(CultureInfo.InvariantCulture)));
                sb.AppendLine("电压：" + b.Voltage + " mV");
                sb.AppendLine("型号：" + (b.Name ?? "N/A") + " / " + (b.Manufacturer ?? "N/A"));
                if (!string.IsNullOrWhiteSpace(BatteryInfo.LastQueryError))
                    sb.AppendLine("WMI 查询提示：" + BatteryInfo.LastQueryError);
            }
            catch (Exception ex)
            {
                sb.AppendLine("电池信息读取失败：" + ex.Message);
                SettingsStore.LogException("诊断读取电池信息失败", ex);
            }

            sb.AppendLine();
            sb.AppendLine("--- 电脑管家设置 ---");
            sb.AppendLine(ReadPcManagerSettings());

            sb.AppendLine();
            sb.AppendLine("--- 驱动服务 ---");
            sb.AppendLine(ReadServiceStatus("HNOs2ECx64"));

            sb.AppendLine();
            sb.AppendLine("--- 开机任务 ---");
            sb.AppendLine("任务名：" + TaskScheduler.TaskName + "，存在：" + TaskScheduler.Exists());

            string report = sb.ToString();
            try
            {
                File.WriteAllText(AppPaths.DiagnoseFile, report, Encoding.UTF8);
            }
            catch (Exception ex)
            {
                SettingsStore.Log("写入诊断文件失败：" + ex.Message);
            }
            SettingsStore.Log("诊断完成；阈值=" + thresholdText + "；电池=" + (readOk ? "ok" : "fail"));

            if (!silent)
            {
                MessageBox.Show(report, "电池接口诊断", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            return readOk ? 0 : 1;
        }

        public static int SelfTest(bool silent)
        {
            var sb = new StringBuilder();
            sb.AppendLine("=== BatteryCare 自检 ===");
            sb.AppendLine("时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
            sb.AppendLine("管理员：" + Win32.IsAdministrator());
            sb.AppendLine(ChargeControl.GetDiagnosticInfo());
            sb.AppendLine();

            AppSettings settings = SettingsStore.Load();
            Threshold original;
            bool originalRead = false;
            try
            {
                original = ChargeControl.Read();
                originalRead = true;
                sb.AppendLine("原始阈值（读取）：" + original);
            }
            catch (Exception ex)
            {
                original = settings.GetThreshold();
                sb.AppendLine("原始阈值读取失败：" + ex.Message);
                sb.AppendLine("使用设置中的阈值作为恢复值：" + original);
            }

            bool testOk = false;
            bool restoreOk = false;
            try
            {
                sb.AppendLine("写入测试阈值：95% ↔ 100% ...");
                ChargeControl.Set(95, 100);
                Threshold t = ChargeControl.Read();
                sb.AppendLine("写入后读取：" + t);
                testOk = true;
            }
            catch (Exception ex)
            {
                sb.AppendLine("写入测试失败：" + ex.Message);
                SettingsStore.LogException("自检写入测试失败", ex);
            }
            finally
            {
                try
                {
                    sb.AppendLine("恢复原始阈值：" + original + " ...");
                    ChargeControl.Set(original.Start, original.Stop);
                    Threshold t = ChargeControl.Read();
                    sb.AppendLine("恢复后读取：" + t);
                    restoreOk = true;
                }
                catch (Exception ex)
                {
                    sb.AppendLine("恢复原始阈值失败：" + ex.Message);
                    SettingsStore.LogException("自检恢复失败", ex);
                    try
                    {
                        ChargeControl.Set(40, 70);
                        sb.AppendLine("已回退到 40% ↔ 70%");
                        restoreOk = true;
                    }
                    catch (Exception ex2)
                    {
                        sb.AppendLine("回退 40% ↔ 70% 也失败：" + ex2.Message);
                    }
                }
            }

            BatterySnapshot b = null;
            try { b = BatteryInfo.Read(true); } catch { }
            if (b != null)
            {
                sb.AppendLine();
                sb.AppendLine("电量：" + b.Percent + "%，状态：" + b.StatusText);
                sb.AppendLine("充电：" + b.Charging + "，电源：" + b.PowerOnline);
            }

            string report = sb.ToString();
            try { File.WriteAllText(Path.Combine(AppPaths.DataDir, "selftest.log"), report, Encoding.UTF8); } catch { }
            SettingsStore.Log("自检完成：testOk=" + testOk + "，restoreOk=" + restoreOk + "，originalRead=" + originalRead);
            if (!silent)
                MessageBox.Show(report, "电池接口自检", MessageBoxButtons.OK, testOk && restoreOk ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            return testOk && restoreOk ? 0 : 1;
        }

        public static string ReadPcManagerSettings()
        {
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\PCManager\MBAPowerManager"))
                {
                    if (key == null) return "未安装或没有电池设置键";
                    object status = key.GetValue("PowerSafeManagerStatus");
                    object mode = key.GetValue("PowerSafeManagerMode");
                    return "PowerSafeManagerStatus=" + (status ?? "<null>") + "，PowerSafeManagerMode=" + (mode ?? "<null>");
                }
            }
            catch (Exception ex)
            {
                return "读取失败：" + ex.Message;
            }
        }

        private static string ReadServiceStatus(string name)
        {
            try
            {
                using (var sc = new ServiceController(name))
                {
                    return name + "：" + sc.Status;
                }
            }
            catch (Exception ex)
            {
                return name + "：不存在或不可读（" + ex.Message + "）";
            }
        }
    }
}
