using System;
using System.Drawing;
using System.Windows.Forms;

namespace BatteryCare
{
    public sealed class ToastForm : Form
    {
        private static ToastForm _current;
        private readonly Timer _lifeTimer;
        private readonly Timer _fadeTimer;
        private readonly Action _clickAction;
        private readonly float _scale;
        private int _fadeStep;

        private float DpiScale()
        {
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                return Math.Max(1f, Math.Min(4f, g.DpiX / 96f));
        }

        private int S(int value)
        {
            return (int)Math.Round(value * _scale);
        }

        private ToastForm(string title, string message, Action clickAction, int durationMs)
        {
            _clickAction = clickAction;
            _scale = DpiScale();
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            Size = new Size(S(380), S(116));
            BackColor = Color.White;
            Padding = new Padding(1);
            Opacity = 0.97;

            var border = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle
            };
            Controls.Add(border);

            var picture = new PictureBox
            {
                Location = new Point(S(14), S(28)),
                Size = new Size(S(48), S(48)),
                SizeMode = PictureBoxSizeMode.Zoom,
                Image = Win32.AppIcon == null ? null : Win32.AppIcon.ToBitmap(),
                BackColor = Color.Transparent
            };
            border.Controls.Add(picture);

            var titleLabel = new Label
            {
                Text = title,
                Location = new Point(S(76), S(16)),
                Size = new Size(S(260), S(26)),
                Font = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold),
                ForeColor = Color.FromArgb(32, 32, 32),
                BackColor = Color.Transparent
            };
            border.Controls.Add(titleLabel);

            var messageLabel = new Label
            {
                Text = message,
                Location = new Point(S(76), S(48)),
                Size = new Size(S(286), S(58)),
                Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Regular),
                ForeColor = Color.FromArgb(80, 80, 80),
                BackColor = Color.Transparent
            };
            border.Controls.Add(messageLabel);

            var close = new Label
            {
                Text = "×",
                Location = new Point(S(348), S(4)),
                Size = new Size(S(24), S(24)),
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Regular),
                ForeColor = Color.FromArgb(120, 120, 120),
                BackColor = Color.Transparent,
                Cursor = Cursors.Hand
            };
            close.Click += (s, e) => CloseToast();
            border.Controls.Add(close);

            EventHandler click = (s, e) =>
            {
                try { if (_clickAction != null) _clickAction(); }
                catch { }
                CloseToast();
            };
            border.Click += click;
            titleLabel.Click += click;
            messageLabel.Click += click;
            picture.Click += click;

            _lifeTimer = new Timer { Interval = Math.Max(800, Math.Min(20000, durationMs)) };
            _lifeTimer.Tick += (s, e) =>
            {
                _lifeTimer.Stop();
                _fadeTimer.Start();
            };
            _fadeTimer = new Timer { Interval = 50 };
            _fadeTimer.Tick += (s, e) =>
            {
                _fadeStep++;
                Opacity = Math.Max(0.0, 0.97 - _fadeStep * 0.08);
                if (Opacity <= 0.05) CloseToast();
            };
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE
                cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW
                return cp;
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(area.Right - Width - S(18), area.Bottom - Height - S(18));
            _lifeTimer.Start();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            try { _lifeTimer.Dispose(); } catch { }
            try { _fadeTimer.Dispose(); } catch { }
            foreach (Control c in Controls)
            {
                foreach (Control child in c.Controls)
                {
                    PictureBox pic = child as PictureBox;
                    if (pic != null && pic.Image != null)
                    {
                        try { pic.Image.Dispose(); } catch { }
                    }
                }
            }
            if (ReferenceEquals(_current, this)) _current = null;
            base.OnFormClosed(e);
        }

        public static ToastForm ShowToast(string title, string message, Action clickAction, int durationMs = 6500)
        {
            if (_current != null && !_current.IsDisposed)
            {
                try { _current.CloseToast(); } catch { }
            }
            var toast = new ToastForm(title, message, clickAction, durationMs);
            _current = toast;
            toast.Show();
            return toast;
        }

        private void CloseToast()
        {
            try { Close(); } catch { }
        }
    }
}
