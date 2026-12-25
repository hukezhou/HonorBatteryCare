using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Windows.Forms;

namespace BatteryCare
{
    public static class Win32
    {
        [DllImport("ole32.dll", PreserveSig = true)]
        private static extern int CoInitializeSecurity(
            IntPtr pVoid,
            int cAuthSvc,
            IntPtr asAuthSvc,
            IntPtr pReserved1,
            uint dwAuthnLevel,
            uint dwImpLevel,
            IntPtr pAuthList,
            uint dwCapabilities,
            IntPtr pReserved3);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        public static bool IsAdministrator()
        {
            try
            {
                using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
                {
                    var principal = new WindowsPrincipal(identity);
                    return principal.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool RelaunchAsAdmin(string arguments)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = Application.ExecutablePath,
                    Arguments = arguments ?? string.Empty,
                    UseShellExecute = true,
                    Verb = "runas"
                };
                Process.Start(psi);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static void TryInitializeComSecurity()
        {
            try
            {
                // RPC_C_AUTHN_LEVEL_DEFAULT=0, RPC_C_IMP_LEVEL_IMPERSONATE=3, EOAC_NONE=0
                int hr = CoInitializeSecurity(IntPtr.Zero, -1, IntPtr.Zero, IntPtr.Zero, 0, 3, IntPtr.Zero, 0, IntPtr.Zero);
                // RPC_E_TOO_LATE 表示 COM 已经初始化，忽略即可。
                if (hr != 0 && hr != unchecked((int)0x80010119))
                    SettingsStore.Log("CoInitializeSecurity 返回 0x" + hr.ToString("X8") + "（可忽略）");
            }
            catch (Exception ex)
            {
                SettingsStore.Log("CoInitializeSecurity 调用异常：" + ex.Message);
            }
        }

        private static IntPtr _iconHandle = IntPtr.Zero;
        private static Icon _icon;

        public static Icon AppIcon
        {
            get
            {
                if (_icon == null) CreateIcon();
                return _icon;
            }
        }

        private static void CreateIcon()
        {
            try
            {
                using (var bmp = new Bitmap(64, 64))
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);

                    var bodyRect = new Rectangle(7, 9, 46, 46);
                    using (var path = RoundedRect(bodyRect, 8))
                    using (var bodyBrush = new SolidBrush(Color.FromArgb(38, 180, 113)))
                        g.FillPath(bodyBrush, path);

                    using (var terminalBrush = new SolidBrush(Color.FromArgb(38, 180, 113)))
                        g.FillRectangle(terminalBrush, new Rectangle(53, 24, 4, 16));

                    using (var innerBrush = new SolidBrush(Color.White))
                        g.FillRectangle(innerBrush, new Rectangle(15, 17, 30, 30));

                    using (var pen = new Pen(Color.White, 3f))
                    {
                        g.DrawLine(pen, 37, 20, 27, 32);
                        g.DrawLine(pen, 27, 32, 36, 32);
                        g.DrawLine(pen, 36, 32, 27, 44);
                    }

                    IntPtr handle = bmp.GetHicon();
                    _iconHandle = handle;
                    _icon = Icon.FromHandle(handle);
                }
            }
            catch
            {
                _icon = SystemIcons.Shield;
            }
        }

        private static GraphicsPath RoundedRect(Rectangle rect, int radius)
        {
            var path = new GraphicsPath();
            int d = radius * 2;
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static void DisposeIcon()
        {
            try
            {
                if (_iconHandle != IntPtr.Zero)
                {
                    DestroyIcon(_iconHandle);
                    _iconHandle = IntPtr.Zero;
                }
            }
            catch { }
            try
            {
                if (_icon != null && !ReferenceEquals(_icon, SystemIcons.Shield))
                    _icon.Dispose();
            }
            catch { }
            _icon = null;
        }

        public static void OpenFolder(string path)
        {
            try { Process.Start("explorer.exe", "\"" + path + "\""); }
            catch { }
        }
    }
}
