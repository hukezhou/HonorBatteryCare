using System;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading;

namespace BatteryCare
{
    /// <summary>
    /// 通过 Windows 配置管理器禁用/启用内置摄像头设备（Honor Camera）。
    /// 摄像头关闭后，Windows 相机应用及其他程序都无法访问摄像头。
    /// </summary>
    public static class CameraToggle
    {
        private const int CR_SUCCESS = 0;
        private const uint DN_STARTED = 0x00000008;
        private const uint DN_HAS_PROBLEM = 0x00000400;
        private const uint CM_PROB_DISABLED = 22;

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Locate_DevNodeW(out uint pdnDevInst, string pDeviceID, uint ulFlags);

        [DllImport("cfgmgr32.dll")]
        private static extern int CM_Get_DevNode_Status(out uint pulStatus, out uint pulProblemNumber, uint dnDevInst, uint ulFlags);

        [DllImport("cfgmgr32.dll")]
        private static extern int CM_Disable_DevNode(uint dnDevInst, uint ulFlags);

        [DllImport("cfgmgr32.dll")]
        private static extern int CM_Enable_DevNode(uint dnDevInst, uint ulFlags);

        private static readonly object IdLock = new object();
        private static string _cameraId;

        private static string FindCameraId(out string cameraName)
        {
            cameraName = null;
            string fallback = null;
            string fallbackName = null;
            try
            {
                using (var searcher = new ManagementObjectSearcher(
                    "SELECT Name, DeviceID, Manufacturer FROM Win32_PnPEntity WHERE PNPClass = 'Camera'"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        string id = Convert.ToString(obj["DeviceID"]);
                        string name = Convert.ToString(obj["Name"]);
                        if (string.IsNullOrEmpty(id)) continue;
                        if (fallback == null) { fallback = id; fallbackName = name; }
                        if (name != null && (name.IndexOf("Honor", StringComparison.OrdinalIgnoreCase) >= 0) ||
                            id.IndexOf("VID_3277", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            cameraName = name;
                            return id;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                SettingsStore.Log("查找摄像头设备失败：" + ex.Message);
            }
            cameraName = fallbackName;
            return fallback;
        }

        private static bool TryGetCameraId(out string id, out string error)
        {
            error = null;
            lock (IdLock)
            {
                if (string.IsNullOrEmpty(_cameraId)) _cameraId = FindCameraId(out _);
                id = _cameraId;
            }
            if (string.IsNullOrEmpty(id))
            {
                error = "未找到内置摄像头（Win32_PnPEntity，PNPClass=Camera）。";
                return false;
            }
            if (!_cameraIdValidated)
            {
                string name;
                string found = FindCameraId(out name);
                if (!string.IsNullOrEmpty(found))
                {
                    id = found;
                    lock (IdLock) { _cameraId = found; }
                    _cameraIdValidated = true;
                }
                else
                {
                    _cameraIdValidated = true; // 设备处于禁用状态时 WMI 可能暂时查不到，沿用缓存 ID
                }
            }
            return true;
        }

        private static bool _cameraIdValidated;

        public static bool TryGetEnabled(out bool enabled, out string error)
        {
            enabled = false;
            error = null;
            string id;
            if (!TryGetCameraId(out id, out error)) return false;
            uint devInst;
            int cr = CM_Locate_DevNodeW(out devInst, id, 0);
            if (cr != CR_SUCCESS)
            {
                // 设备被禁用后可能无法定位；清缓存重试一次。
                lock (IdLock) { _cameraId = null; _cameraIdValidated = false; }
                if (!TryGetCameraId(out id, out error)) return false;
                cr = CM_Locate_DevNodeW(out devInst, id, 0);
            }
            if (cr != CR_SUCCESS)
            {
                error = "定位摄像头设备失败（CONFIGRET=" + cr + "）。";
                return false;
            }
            uint status, problem;
            cr = CM_Get_DevNode_Status(out status, out problem, devInst, 0);
            if (cr == CR_SUCCESS)
            {
                enabled = problem == 0 && (status & DN_STARTED) != 0;
                return true;
            }
            // 已禁用的设备可能返回 CR_NO_SUCH_DEVNODE；实际状态以尝试启用/禁用为准。
            if (cr == 0x0000000D || cr == 0x00000025)
            {
                enabled = false;
                return true;
            }
            error = "读取摄像头状态失败（CONFIGRET=" + cr + "）。";
            return false;
        }

        /// <summary>切换摄像头启用状态，返回切换后的状态。</summary>
        public static bool TryToggle(out bool nowEnabled, out string error)
        {
            nowEnabled = false;
            error = null;
            string id;
            if (!TryGetCameraId(out id, out error)) return false;
            uint devInst;
            int cr = CM_Locate_DevNodeW(out devInst, id, 0);
            if (cr != CR_SUCCESS)
            {
                lock (IdLock) { _cameraId = null; _cameraIdValidated = false; }
                if (!TryGetCameraId(out id, out error)) return false;
                cr = CM_Locate_DevNodeW(out devInst, id, 0);
            }
            if (cr != CR_SUCCESS)
            {
                error = "定位摄像头设备失败（CONFIGRET=" + cr + "）。";
                return false;
            }

            bool wasEnabled = true;
            uint status, problem;
            cr = CM_Get_DevNode_Status(out status, out problem, devInst, 0);
            if (cr == CR_SUCCESS)
            {
                wasEnabled = problem == 0 && (status & DN_STARTED) != 0;
            }
            else if (cr == 0x0000000D || cr == 0x00000025)
            {
                wasEnabled = false;
            }

            bool targetEnabled = !wasEnabled;
            cr = targetEnabled ? CM_Enable_DevNode(devInst, 0) : CM_Disable_DevNode(devInst, 0);
            if (cr != CR_SUCCESS)
            {
                error = (targetEnabled ? "启用" : "关闭") + "摄像头设备失败（CONFIGRET=" + cr + "）。";
                return false;
            }

            // 等待 PnP 管理器完成状态切换；超时也以调用成功为准。
            for (int i = 0; i < 15; i++)
            {
                Thread.Sleep(100);
                uint s2, p2;
                int cr2 = CM_Get_DevNode_Status(out s2, out p2, devInst, 0);
                bool state = cr2 == CR_SUCCESS && p2 == 0 && (s2 & DN_STARTED) != 0;
                if (state == targetEnabled)
                {
                    nowEnabled = state;
                    return true;
                }
            }
            nowEnabled = targetEnabled;
            return true;
        }
    }
}
