using System;
using System.Runtime.InteropServices;

namespace BatteryCare
{
    /// <summary>
    /// 通过 Windows Core Audio 切换默认录音设备的静音状态。
    /// 不依赖荣耀驱动；静音后应用无法从默认麦克风录音。
    /// </summary>
    public static class MicToggle
    {
        private const int eCapture = 1;
        private const int eConsole = 0;
        private const int eCommunications = 2;

        [ComImport]
        [Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumeratorComObject
        {
        }

        [ComImport]
        [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
            [PreserveSig] int GetDevice(string id, out IMMDevice device);
            [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr client);
            [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr client);
        }

        [ComImport]
        [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams,
                [MarshalAs(UnmanagedType.IUnknown)] out object iface);
            [PreserveSig] int OpenPropertyStore(int access, out IntPtr properties);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
            [PreserveSig] int GetState(out int state);
        }

        [ComImport]
        [Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int GetChannelCount(out uint channelCount);
            [PreserveSig] int SetMasterVolumeLevel(float level, ref Guid eventContext);
            [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid eventContext);
            [PreserveSig] int GetMasterVolumeLevel(out float level);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
            [PreserveSig] int SetChannelVolumeLevel(uint channel, float level, ref Guid eventContext);
            [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid eventContext);
            [PreserveSig] int GetChannelVolumeLevel(uint channel, out float level);
            [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid eventContext);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
            [PreserveSig] int GetVolumeStepInfo(out uint step, out uint stepCount);
            [PreserveSig] int VolumeStepUp(ref Guid eventContext);
            [PreserveSig] int VolumeStepDown(ref Guid eventContext);
            [PreserveSig] int QueryHardwareSupport(out uint hardwareSupportMask);
            [PreserveSig] int GetVolumeRange(out float min, out float max, out float increment);
        }

        private static bool TryGetVolume(out IAudioEndpointVolume volume, out string error)
        {
            volume = null;
            error = null;
            IMMDevice device = null;
            try
            {
                var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                int hr = enumerator.GetDefaultAudioEndpoint(eCapture, eConsole, out device);
                if (hr != 0 || device == null)
                {
                    hr = enumerator.GetDefaultAudioEndpoint(eCapture, eCommunications, out device);
                }
                if (hr != 0 || device == null)
                {
                    error = "未找到默认录音设备（HRESULT=0x" + hr.ToString("X8") + "）";
                    return false;
                }

                Guid iid = typeof(IAudioEndpointVolume).GUID;
                object iface;
                hr = device.Activate(ref iid, 23, IntPtr.Zero, out iface);
                if (hr != 0 || iface == null)
                {
                    error = "无法访问录音设备音量接口（HRESULT=0x" + hr.ToString("X8") + "）";
                    return false;
                }
                volume = (IAudioEndpointVolume)iface;
                return true;
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name + " - " + ex.Message;
                return false;
            }
            finally
            {
                try { if (device != null) Marshal.ReleaseComObject(device); } catch { }
            }
        }

        public static bool TryGetMute(out bool muted, out string error)
        {
            muted = false;
            error = null;
            IAudioEndpointVolume volume;
            string getError;
            if (!TryGetVolume(out volume, out getError))
            {
                error = getError;
                return false;
            }
            try
            {
                int hr = volume.GetMute(out muted);
                if (hr != 0)
                {
                    error = "读取麦克风静音状态失败（HRESULT=0x" + hr.ToString("X8") + "）";
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name + " - " + ex.Message;
                return false;
            }
            finally
            {
                try { Marshal.ReleaseComObject(volume); } catch { }
            }
        }

        /// <summary>切换默认麦克风静音，返回切换后的状态。</summary>
        public static bool TryToggle(out bool nowMuted, out string error)
        {
            nowMuted = false;
            error = null;
            IAudioEndpointVolume volume;
            string getError;
            if (!TryGetVolume(out volume, out getError))
            {
                error = getError;
                return false;
            }
            try
            {
                bool current;
                int hr = volume.GetMute(out current);
                if (hr != 0)
                {
                    error = "读取麦克风静音状态失败（HRESULT=0x" + hr.ToString("X8") + "）";
                    return false;
                }
                Guid context = Guid.Empty;
                hr = volume.SetMute(!current, ref context);
                if (hr != 0)
                {
                    error = "设置麦克风静音失败（HRESULT=0x" + hr.ToString("X8") + "）";
                    return false;
                }
                bool after;
                if (volume.GetMute(out after) == 0)
                    nowMuted = after;
                else
                    nowMuted = !current;
                return true;
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name + " - " + ex.Message;
                return false;
            }
            finally
            {
                try { Marshal.ReleaseComObject(volume); } catch { }
            }
        }
    }
}
