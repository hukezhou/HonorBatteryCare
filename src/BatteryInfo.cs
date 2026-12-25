using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Windows.Forms;
using System.Xml.Linq;

namespace BatteryCare
{
    public sealed class BatterySnapshot
    {
        public int Percent = -1;
        public bool PowerOnline;
        public bool Charging;
        public int RemainingCapacity;
        public int FullChargeCapacity;
        public int DesignCapacity;
        public int Voltage;
        public int ChargeRate;
        public int DischargeRate;
        public int CycleCount = -1;
        public string Name;
        public string Manufacturer;
        public string StatusText;
        public DateTime Timestamp;

        public bool HasBattery
        {
            get { return Percent >= 0 || RemainingCapacity > 0 || FullChargeCapacity > 0; }
        }

        public double HealthPercent
        {
            get
            {
                if (DesignCapacity <= 0 || FullChargeCapacity <= 0) return -1;
                return FullChargeCapacity * 100.0 / DesignCapacity;
            }
        }
    }

    public static class BatteryInfo
    {
        private static readonly object ReportLock = new object();
        private static DateTime _reportTime = DateTime.MinValue;
        private static int _reportDesign;
        private static int _reportFull;
        private static int _reportCycles = -1;
        private static string _reportName;
        private static string _reportManufacturer;
        private static string _lastQueryError;

        public static BatterySnapshot Read(bool includeHealth)
        {
            var snap = new BatterySnapshot { Timestamp = DateTime.Now };

            try
            {
                PowerStatus ps = SystemInformation.PowerStatus;
                if ((ps.BatteryChargeStatus & BatteryChargeStatus.NoSystemBattery) == 0)
                {
                    if (ps.BatteryLifePercent >= 0 && ps.BatteryLifePercent <= 1.0f)
                        snap.Percent = (int)Math.Round(ps.BatteryLifePercent * 100.0);
                    snap.PowerOnline = ps.PowerLineStatus == PowerLineStatus.Online;
                }
            }
            catch { }

            Dictionary<string, object> wb = QueryFirst(@"root\CIMV2", "SELECT * FROM Win32_Battery");
            int wbStatus = GetInt(wb, "BatteryStatus", 0);
            int wbDesign = GetInt(wb, "DesignCapacity", 0);
            int wbVoltage = GetInt(wb, "DesignVoltage", 0);
            string wbName = GetString(wb, "Name");
            if (wbDesign > 0) snap.DesignCapacity = wbDesign;
            if (wbVoltage > 0) snap.Voltage = wbVoltage;
            if (!string.IsNullOrWhiteSpace(wbName)) snap.Name = wbName;

            Dictionary<string, object> bs = QueryFirst(@"root\WMI", "SELECT * FROM BatteryStatus");
            if (bs != null)
            {
                snap.RemainingCapacity = GetInt(bs, "RemainingCapacity", 0);
                int v = GetInt(bs, "Voltage", 0);
                if (v > 0) snap.Voltage = v;
                snap.ChargeRate = GetInt(bs, "ChargeRate", 0);
                snap.DischargeRate = GetInt(bs, "DischargeRate", 0);
                snap.Charging = GetBool(bs, "Charging", false);
                bool online;
                if (TryGetBool(bs, "PowerOnline", out online)) snap.PowerOnline = online;
            }

            Dictionary<string, object> full = QueryFirst(@"root\WMI", "SELECT * FROM BatteryFullChargedCapacity");
            if (full != null)
            {
                int value = GetInt(full, "FullChargedCapacity", 0);
                if (value > 0) snap.FullChargeCapacity = value;
            }

            Dictionary<string, object> cycles = QueryFirst(@"root\WMI", "SELECT * FROM BatteryCycleCount");
            if (cycles != null)
            {
                snap.CycleCount = GetInt(cycles, "CycleCount", -1);
            }

            Dictionary<string, object> stat = QueryFirst(@"root\WMI", "SELECT * FROM BatteryStaticData");
            if (stat != null)
            {
                int design = GetInt(stat, "DesignedCapacity", 0);
                if (design > 0) snap.DesignCapacity = design;
                string deviceName = GetString(stat, "DeviceName");
                string manufacturer = GetString(stat, "ManufactureName");
                if (!string.IsNullOrWhiteSpace(deviceName)) snap.Name = deviceName;
                if (!string.IsNullOrWhiteSpace(manufacturer)) snap.Manufacturer = manufacturer;
            }

            // Win32_Battery 的状态值：1=放电，2=交流电，3=充满，6/7/8/9=充电
            if (bs == null || !bs.ContainsKey("Charging"))
            {
                if (wbStatus == 1) snap.Charging = false;
                else if (wbStatus == 6 || wbStatus == 7 || wbStatus == 8 || wbStatus == 9) snap.Charging = true;
                else if (wbStatus == 3) snap.Charging = false;
            }

            if (snap.Percent < 0 && snap.FullChargeCapacity > 0 && snap.RemainingCapacity > 0)
                snap.Percent = (int)Math.Round(snap.RemainingCapacity * 100.0 / snap.FullChargeCapacity);

            if (includeHealth)
            {
                if (snap.DesignCapacity <= 0 || snap.FullChargeCapacity <= 0 || snap.CycleCount < 0)
                {
                    EnsureReport();
                    if (snap.DesignCapacity <= 0 && _reportDesign > 0) snap.DesignCapacity = _reportDesign;
                    if (snap.FullChargeCapacity <= 0 && _reportFull > 0) snap.FullChargeCapacity = _reportFull;
                    if (snap.CycleCount < 0 && _reportCycles >= 0) snap.CycleCount = _reportCycles;
                    if (string.IsNullOrWhiteSpace(snap.Name)) snap.Name = _reportName;
                    if (string.IsNullOrWhiteSpace(snap.Manufacturer)) snap.Manufacturer = _reportManufacturer;
                }
            }
            else if (_reportTime != DateTime.MinValue)
            {
                if (snap.DesignCapacity <= 0) snap.DesignCapacity = _reportDesign;
                if (snap.FullChargeCapacity <= 0) snap.FullChargeCapacity = _reportFull;
                if (snap.CycleCount < 0) snap.CycleCount = _reportCycles;
            }

            if (snap.Percent < 0)
                snap.Percent = 0;

            if (snap.PowerOnline && snap.Charging) snap.StatusText = "充电中";
            else if (snap.PowerOnline && snap.Percent >= 99) snap.StatusText = "已充满";
            else if (snap.PowerOnline) snap.StatusText = "已接通电源（未充电）";
            else if (snap.HasBattery) snap.StatusText = "使用电池";
            else snap.StatusText = "未检测到电池";

            return snap;
        }

        private static void EnsureReport()
        {
            lock (ReportLock)
            {
                if (_reportTime != DateTime.MinValue && (DateTime.Now - _reportTime).TotalMinutes < 10)
                    return;

                string tmp = Path.Combine(Path.GetTempPath(), "BatteryCare_" + Guid.NewGuid().ToString("N") + ".xml");
                try
                {
                    var psi = new ProcessStartInfo("powercfg.exe", "/batteryreport /xml /output \"" + tmp + "\"");
                    psi.UseShellExecute = false;
                    psi.CreateNoWindow = true;
                    psi.RedirectStandardOutput = true;
                    psi.RedirectStandardError = true;
                    using (var p = Process.Start(psi))
                    {
                        if (p == null) return;
                        if (!p.WaitForExit(20000))
                        {
                            try { p.Kill(); } catch { }
                        }
                    }

                    if (!File.Exists(tmp))
                    {
                        SettingsStore.Log("生成电池报告失败：文件不存在");
                        return;
                    }

                    XDocument doc = XDocument.Load(tmp);
                    XElement battery = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Battery" && e.Parent != null && e.Parent.Name.LocalName == "Batteries");
                    if (battery == null)
                        battery = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Battery");

                    if (battery != null)
                    {
                        _reportDesign = ParseChildInt(battery, "DesignCapacity");
                        _reportFull = ParseChildInt(battery, "FullChargeCapacity");
                        _reportCycles = ParseChildInt(battery, "CycleCount");
                        _reportName = ParseChildString(battery, "Id");
                        _reportManufacturer = ParseChildString(battery, "Manufacturer");
                    }
                    _reportTime = DateTime.Now;
                }
                catch (Exception ex)
                {
                    _lastQueryError = ex.Message;
                    SettingsStore.Log("读取电池报告失败：" + ex.Message);
                }
                finally
                {
                    try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                }
            }
        }

        private static int ParseChildInt(XElement parent, string name)
        {
            XElement el = parent.Elements().FirstOrDefault(e => e.Name.LocalName == name);
            int value;
            if (el != null && int.TryParse(el.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
                return value;
            return 0;
        }

        private static string ParseChildString(XElement parent, string name)
        {
            XElement el = parent.Elements().FirstOrDefault(e => e.Name.LocalName == name);
            return el == null ? null : el.Value;
        }

        private static Dictionary<string, object> QueryFirst(string ns, string query)
        {
            try
            {
                using (var searcher = new ManagementObjectSearcher(ns, query))
                {
                    searcher.Options.Timeout = TimeSpan.FromSeconds(5);
                    using (ManagementObjectCollection results = searcher.Get())
                    {
                        foreach (ManagementObject mo in results)
                        {
                            var dict = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                            foreach (PropertyData prop in mo.Properties)
                            {
                                try { dict[prop.Name] = prop.Value; }
                                catch { }
                            }
                            return dict;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _lastQueryError = ex.Message;
            }
            return null;
        }

        private static int GetInt(Dictionary<string, object> dict, string name, int fallback)
        {
            object value;
            if (dict == null || !dict.TryGetValue(name, out value) || value == null)
                return fallback;
            try { return Convert.ToInt32(value, CultureInfo.InvariantCulture); }
            catch { return fallback; }
        }

        private static bool GetBool(Dictionary<string, object> dict, string name, bool fallback)
        {
            bool value;
            if (TryGetBool(dict, name, out value)) return value;
            return fallback;
        }

        private static bool TryGetBool(Dictionary<string, object> dict, string name, out bool value)
        {
            value = false;
            object raw;
            if (dict == null || !dict.TryGetValue(name, out raw) || raw == null)
                return false;
            try
            {
                if (raw is bool) { value = (bool)raw; return true; }
                value = Convert.ToInt32(raw, CultureInfo.InvariantCulture) != 0;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static string GetString(Dictionary<string, object> dict, string name)
        {
            object value;
            if (dict == null || !dict.TryGetValue(name, out value) || value == null)
                return null;
            return Convert.ToString(value);
        }

        public static string LastQueryError
        {
            get { return _lastQueryError; }
        }
    }
}
