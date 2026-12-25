using System;
using System.Collections.Generic;
using System.Threading;

namespace BatteryCare
{
    /// <summary>
    /// Android 11+ 原生“无线调试”（TLS + mDNS）。通过 USB 调试授权一次性把当前 Wi-Fi
    /// 的 BSSID 加入系统信任网络，并开启 adb_wifi_enabled；随后通过 mDNS 发现动态 TLS 端口。
    /// 同一台电脑的 USB ADB 公钥已存在于 adb_keys，无需额外的配对码。
    /// </summary>
    public static class NativeWirelessService
    {
        public const int MinSupportedSdk = 30;      // Android 11+
        public const int BootPersistenceMinSdk = 33; // Android 13+ (AOSP 修复了 Android 11/12 的信任网络解析 bug)

        private static string Shorten(string text, int max)
        {
            if (string.IsNullOrEmpty(text)) return "";
            text = text.Replace("\r", " ").Replace("\n", " ").Trim();
            if (text.Length <= max) return text;
            return text.Substring(0, max - 1) + "…";
        }

        public static bool GetSdk(ScrcpyEnvironment env, string usbSerial, out int sdk, out string error)
        {
            sdk = 0;
            error = null;
            if (env == null || !env.HasAdb)
            {
                error = "未找到可用的 adb.exe。";
                return false;
            }
            if (string.IsNullOrWhiteSpace(usbSerial))
            {
                error = "当前没有已授权的 USB 手机。";
                return false;
            }
            ScrcpyService.AdbResult r = ScrcpyService.RunAdb(env,
                "-s " + ScrcpyService.QuoteAdbArg(usbSerial) + " shell getprop ro.build.version.sdk", 6000);
            if (!r.Started)
            {
                error = "无法执行 adb：" + (r.StartError ?? "启动失败");
                return false;
            }
            if (r.TimedOut)
            {
                error = "读取手机 Android 版本超时。";
                return false;
            }
            string text = (r.StdOut ?? "").Trim();
            int lineEnd = text.IndexOfAny(new[] { '\r', '\n' });
            if (lineEnd >= 0) text = text.Substring(0, lineEnd).Trim();
            if (!int.TryParse(text, out sdk) || sdk <= 0)
            {
                error = "无法识别手机 Android API 版本：" + Shorten(r.Combined, 80);
                return false;
            }
            return true;
        }

        public static bool IsSupported(ScrcpyEnvironment env, string usbSerial, out int sdk, out string error)
        {
            if (!GetSdk(env, usbSerial, out sdk, out error)) return false;
            if (sdk < MinSupportedSdk)
            {
                error = "手机为 Android " + sdk + "，不支持原生无线调试（需要 Android 11+）。";
                return false;
            }
            return true;
        }

        /// <summary>
        /// 通过已授权的 USB 连接准备原生无线调试：安装/更新手机助手、查询 Wi-Fi BSSID、
        /// 调用系统 IAdbManager 信任当前网络并开启无线调试、用 mDNS 找到 TLS 端口并连接。
        /// </summary>
        public static bool Prepare(ScrcpyEnvironment env, string usbSerial,
            out string address, out string error)
        {
            address = null;
            error = null;
            int sdk;
            if (!IsSupported(env, usbSerial, out sdk, out error)) return false;

            string ip;
            if (!ScrcpyService.GetWifiAddress(env, usbSerial, out ip, out error)) return false;

            if (!FindPhoneService.EnsureInstalled(env, usbSerial, out error)) return false;

            string bssid;
            string ssid;
            if (!FindPhoneService.QueryWifiInfo(env, usbSerial, out bssid, out ssid, out error))
                return false;

            SettingsStore.Log("原生无线调试：USB 手机 " + usbSerial + "，Wi-Fi " + ip
                + "，BSSID " + bssid + (string.IsNullOrEmpty(ssid) ? "" : "，SSID " + ssid));

            // IAdbManager 事务码 4 = allowWirelessDebugging(boolean, String)，Android 11-16 保持一致。
            // shell 拥有 signature|privileged 的 MANAGE_DEBUGGING 权限；普通 App 没有。
            string command = "-s " + ScrcpyService.QuoteAdbArg(usbSerial)
                + " shell service call adb 4 i32 1 s16 '" + bssid + "'";
            ScrcpyService.AdbResult call = ScrcpyService.RunAdb(env, command, 8000);
            if (!call.Started)
            {
                error = "无法执行 adb：" + (call.StartError ?? "启动失败");
                return false;
            }
            if (call.TimedOut)
            {
                error = "调用系统原生无线调试超时。";
                return false;
            }
            string callText = call.Combined;
            if (callText.IndexOf("Exception", StringComparison.OrdinalIgnoreCase) >= 0
                || callText.IndexOf("Permission Denial", StringComparison.OrdinalIgnoreCase) >= 0
                || callText.IndexOf("Error:", StringComparison.OrdinalIgnoreCase) >= 0
                || callText.IndexOf("Failure", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                error = "开启原生无线调试失败：" + Shorten(callText, 200);
                return false;
            }

            bool enabled = false;
            string lastSetting = "";
            for (int poll = 0; poll < 8; poll++)
            {
                ScrcpyService.AdbResult st = ScrcpyService.RunAdb(env,
                    "-s " + ScrcpyService.QuoteAdbArg(usbSerial)
                    + " shell settings get global adb_wifi_enabled", 5000);
                if (st.Started && !st.TimedOut)
                {
                    lastSetting = (st.StdOut ?? "").Trim();
                    if (lastSetting == "1")
                    {
                        enabled = true;
                        break;
                    }
                }
                Thread.Sleep(250);
            }
            if (!enabled)
            {
                error = "系统未接受原生无线调试开关（adb_wifi_enabled="
                    + (string.IsNullOrEmpty(lastSetting) ? "未知" : Shorten(lastSetting, 40))
                    + "）。请确认手机 Wi-Fi 已连接且 BSSID 与当前网络一致。";
                return false;
            }

            SettingsStore.Log("原生无线调试：当前网络已信任并开启，等待 mDNS 公布 TLS 端口");
            string lastConnectError = null;
            for (int attempt = 0; attempt < 16; attempt++)
            {
                List<string> mdns = ScrcpyService.GetMdnsTlsConnectServices(env);
                string candidate = null;
                foreach (string addr in mdns)
                {
                    int colon = addr.LastIndexOf(':');
                    if (colon <= 0) continue;
                    string host = addr.Substring(0, colon);
                    if (string.Equals(host, ip, StringComparison.OrdinalIgnoreCase))
                    {
                        candidate = addr;
                        break;
                    }
                }
                if (candidate != null)
                {
                    string connected;
                    string connError;
                    if (ScrcpyService.ConnectWireless(env, candidate, out connected, out connError))
                    {
                        address = connected;
                        SettingsStore.Log("原生无线调试：已通过 mDNS 连接 " + address);
                        return true;
                    }
                    lastConnectError = connError;
                    if (!string.IsNullOrEmpty(connError)
                        && connError.IndexOf("未授权", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        error = connError;
                        return false;
                    }
                }
                if (attempt < 15) Thread.Sleep(500);
            }

            error = "已开启原生无线调试，但未发现匹配 " + ip + " 的 mDNS 端口（_adb-tls-connect._tcp）。"
                + (string.IsNullOrEmpty(lastConnectError) ? "" : " " + lastConnectError);
            return false;
        }

        /// <summary>
        /// 供手动“无线投屏”/“找手机”使用：Android 11+ 优先原生无线调试（TLS + mDNS），
        /// 失败或旧系统回退传统 adb tcpip 5555。
        /// </summary>
        public static bool PreparePreferred(ScrcpyEnvironment env, string usbSerial,
            out string address, out string error)
        {
            address = null;
            error = null;
            int sdk;
            string sdkError;
            if (!GetSdk(env, usbSerial, out sdk, out sdkError)
                || sdk < MinSupportedSdk)
            {
                return ScrcpyService.PrepareWireless(env, usbSerial, out address, out error);
            }

            string nativeAddress;
            string nativeError;
            if (Prepare(env, usbSerial, out nativeAddress, out nativeError))
            {
                address = nativeAddress;
                return true;
            }

            SettingsStore.Log("原生无线调试准备失败（" + (nativeError ?? "未知错误")
                + "），回退传统 TCP 5555");
            string legacyAddress;
            string legacyError;
            if (ScrcpyService.PrepareWireless(env, usbSerial, out legacyAddress, out legacyError))
            {
                address = legacyAddress;
                return true;
            }
            error = "原生无线调试：" + (nativeError ?? "失败")
                + "；TCP 5555：" + (legacyError ?? "失败");
            return false;
        }
    }
}
