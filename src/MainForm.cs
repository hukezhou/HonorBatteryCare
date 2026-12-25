using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using WinFormsTimer = System.Windows.Forms.Timer;

namespace BatteryCare
{
    public class MainForm : Form
    {
        private readonly bool _autostart;
        private AppSettings _settings;

        private StableScrollPanel _scroll;
        private Label _lblPercent;
        private Label _lblStatus;
        private Label _lblRemain;
        private Label _lblPower;
        private Label _lblDevice;
        private BatteryBar _bar;

        private Label _lblDesign;
        private Label _lblFull;
        private Label _lblHealth;
        private Label _lblCycles;
        private Label _lblHealthState;

        private RadioButton _rdoHouse;
        private RadioButton _rdoWork;
        private RadioButton _rdoTravel;
        private RadioButton _rdoCustom;
        private Panel _customPanel;
        private TrackBar _trackStart;
        private TrackBar _trackStop;
        private Label _lblStartValue;
        private Label _lblStopValue;
        private Label _lblCurrent;
        private Label _lblApplyStatus;
        private Label _lblHint;
        private Button _btnApply;
        private Button _btnFull;
        private Button _btnRefresh;
        private Button _btnDiagnose;
        private CheckBox _chkAutoStart;
        private CheckBox _chkNotifications;
        private CheckBox _chkHotkeys;
        private Label _lblHotkeyStatus;
        private LinkLabel _lnkLog;
        private HotkeyService _hotkeyService;
        private readonly MicLedSync _micLedSync = new MicLedSync();
        private WinFormsTimer _micLedTimer;

        private ComboBox _cmbScrcpyDevice;
        private Label _lblScrcpyStatus;
        private Button _btnScrcpyRefresh;
        private Button _btnScrcpyStart;
        private Button _btnScrcpyWireless;
        private Button _btnScrcpyPath;
        private Button _btnScrcpyInstall;
        private ScrcpyEnvironment _scrcpyEnv;
        private List<ScrcpyDevice> _scrcpyDevices = new List<ScrcpyDevice>();
        private Process _scrcpyProcess;
        private bool _scrcpyRefreshing;
        private bool _scrcpyInstalling;
        private bool _scrcpyWirelessBusy;

        private Button _btnFindPhone;
        private bool _findPhoneBusy;
        private string _findPhoneActiveSerial;
        private string _findPhoneActiveLabel;
        private string _findPhoneRunId;
        private WinFormsTimer _findPhoneStopTimer;
        private Process _findPhoneWatcherProcess;
        private int _findPhoneWatchToken;

        private WinFormsTimer _scrcpyAutoWirelessTimer;
        private volatile bool _autoWirelessRunning;
        private readonly Dictionary<string, DateTime> _autoWirelessNextTry =
            new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _autoWirelessKnownTarget =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _autoWirelessNoIpLogged =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> _autoWirelessSdk =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, DateTime> _autoNativeNextTry =
            new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        private DateTime _autoMdnsNextTry = DateTime.MinValue;

        private NotifyIcon _tray;
        private ContextMenuStrip _trayMenu;
        private ToolStripMenuItem _menuAutoStart;
        private WinFormsTimer _batteryTimer;
        private WinFormsTimer _healthTimer;

        private BatterySnapshot _lastSnapshot;
        private BatterySnapshot _prevSnapshot;
        private Threshold? _lastThresholds;
        private bool _initializedNotifications;
        private bool _refreshing;
        private bool _thresholdRefreshing;
        private bool _loading = true;
        private bool _updatingTracks;
        private bool _reallyExit;
        private bool _disposed;
        private bool _showedTrayHint;
        private DateTime _nextHealthRefresh = DateTime.MinValue;
        private readonly Dictionary<string, DateTime> _lastToasts = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

        private EventWaitHandle _showEvent;
        private Thread _showThread;

        private readonly float _scale;
        private readonly Font _fontTitle = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold);
        private readonly Font _fontBig = new Font("Microsoft YaHei UI", 28f, FontStyle.Bold);
        private readonly Font _fontBody = new Font("Microsoft YaHei UI", 9f, FontStyle.Regular);
        private readonly Font _fontBodyBold = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
        private readonly Font _fontSmall = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Regular);
        private readonly Color _textPrimary = Color.FromArgb(32, 32, 32);
        private readonly Color _textSecondary = Color.FromArgb(90, 90, 90);
        private readonly Color _green = Color.FromArgb(38, 180, 113);
        private readonly Color _orange = Color.FromArgb(230, 150, 40);
        private readonly Color _red = Color.FromArgb(220, 70, 70);
        private readonly Color _blue = Color.FromArgb(37, 105, 255);

        public MainForm(bool autostart)
        {
            _autostart = autostart;
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                _scale = g.DpiX / 96f;
            if (_scale < 1f || _scale > 4f)
                _scale = 1f;

            Text = "电池管理 · 荣耀电脑管家功能剥离版";
            Icon = Win32.AppIcon;
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = true;
            AutoScaleMode = AutoScaleMode.None;
            Size = new Size(S(760), S(405));
            MinimumSize = new Size(S(700), S(360));
            BackColor = Color.FromArgb(245, 247, 250);
            KeyPreview = true;
            SettingsStore.Log("界面缩放=" + _scale.ToString("0.###"));
            if (_autostart)
            {
                ShowInTaskbar = false;
                WindowState = FormWindowState.Minimized;
                Opacity = 0;
            }

            _settings = SettingsStore.Load();
            InitializeUi();
            InitializeTray();
            InitializeShowEvent();

            Load += MainForm_Load;
            Shown += MainForm_Shown;
            FormClosing += MainForm_FormClosing;
            FormClosed += MainForm_FormClosed;
        }

        private int S(int value)
        {
            return (int)Math.Round(value * _scale);
        }

        private void InitializeUi()
        {
            _scroll = new StableScrollPanel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                BackColor = Color.FromArgb(245, 247, 250),
                AutoScrollMinSize = new Size(S(728), S(986))
            };
            Controls.Add(_scroll);

            Panel cardBattery = CreateCard("电池状态", 14, 12, 714, 160);
            _lblPercent = AddLabel(cardBattery, "--%", 20, 34, 140, 50, _fontBig, _textPrimary);
            _lblStatus = AddLabel(cardBattery, "正在读取...", 168, 44, 400, 28, new Font("Microsoft YaHei UI", 12f, FontStyle.Bold), _textSecondary);
            _bar = new BatteryBar { Location = new Point(S(20), S(82)), Size = new Size(S(690), S(16)), Value = 0 };
            cardBattery.Controls.Add(_bar);
            _lblRemain = AddLabel(cardBattery, "容量信息读取中...", 20, 104, 350, 20, _fontBody, _textSecondary);
            _lblPower = AddLabel(cardBattery, "", 380, 104, 320, 20, _fontBody, _textSecondary);
            _lblDevice = AddLabel(cardBattery, "", 20, 128, 690, 20, _fontSmall, _textSecondary);

            Panel cardHealth = CreateCard("电池健康", 14, 182, 714, 108);
            AddLabel(cardHealth, "设计容量", 20, 32, 160, 18, _fontSmall, _textSecondary);
            AddLabel(cardHealth, "满充容量", 200, 32, 160, 18, _fontSmall, _textSecondary);
            AddLabel(cardHealth, "健康度", 380, 32, 150, 18, _fontSmall, _textSecondary);
            AddLabel(cardHealth, "循环次数", 560, 32, 150, 18, _fontSmall, _textSecondary);
            _lblDesign = AddLabel(cardHealth, "N/A", 20, 50, 160, 24, _fontBodyBold, _textPrimary);
            _lblFull = AddLabel(cardHealth, "N/A", 200, 50, 160, 24, _fontBodyBold, _textPrimary);
            _lblHealth = AddLabel(cardHealth, "N/A", 380, 50, 150, 24, _fontBodyBold, _textPrimary);
            _lblCycles = AddLabel(cardHealth, "N/A", 560, 50, 150, 24, _fontBodyBold, _textPrimary);
            _lblHealthState = AddLabel(cardHealth, "数据来源：Windows 电池报告", 20, 78, 690, 20, _fontSmall, _textSecondary);

            Panel cardLimit = CreateCard("充电上限（电池安全管理）", 14, 300, 714, 234);
            _rdoHouse = AddRadio(cardLimit, "家用 40% ↔ 70%（最护电池）", 20, 36, 230);
            _rdoWork = AddRadio(cardLimit, "办公 70% ↔ 90%", 260, 36, 230);
            _rdoTravel = AddRadio(cardLimit, "差旅 95% ↔ 100%", 470, 36, 240);
            _rdoCustom = AddRadio(cardLimit, "自定义", 20, 64, 140);

            _customPanel = new Panel
            {
                Location = new Point(S(20), S(94)),
                Size = new Size(S(690), S(54)),
                BackColor = Color.FromArgb(247, 249, 252)
            };
            cardLimit.Controls.Add(_customPanel);

            AddLabel(_customPanel, "起充", 10, 8, 36, 20, _fontBody, _textSecondary);
            _trackStart = new TrackBar
            {
                Location = new Point(S(48), 0),
                Size = new Size(S(220), S(45)),
                Minimum = 0,
                Maximum = 95,
                TickFrequency = 5,
                SmallChange = 1,
                LargeChange = 5,
                Value = 40
            };
            _customPanel.Controls.Add(_trackStart);
            _lblStartValue = AddLabel(_customPanel, "40%", 272, 10, 50, 20, _fontBodyBold, _textPrimary);

            AddLabel(_customPanel, "停充", 330, 8, 36, 20, _fontBody, _textSecondary);
            _trackStop = new TrackBar
            {
                Location = new Point(S(370), 0),
                Size = new Size(S(220), S(45)),
                Minimum = 40,
                Maximum = 100,
                TickFrequency = 5,
                SmallChange = 1,
                LargeChange = 5,
                Value = 70
            };
            _customPanel.Controls.Add(_trackStop);
            _lblStopValue = AddLabel(_customPanel, "70%", 595, 10, 50, 20, _fontBodyBold, _textPrimary);

            _lblCurrent = AddLabel(cardLimit, "当前实际：读取中...", 20, 126, 690, 20, _fontBodyBold, _textPrimary);
            _lblApplyStatus = AddLabel(cardLimit, "", 440, 158, 270, 20, _fontSmall, _textSecondary);
            _btnApply = AddButton(cardLimit, "应用", 20, 150, 110, 34, true, BtnApply_Click);
            _btnFull = AddButton(cardLimit, "恢复充满 95↔100", 140, 150, 190, 34, false, BtnFull_Click);
            _btnRefresh = AddButton(cardLimit, "刷新", 340, 150, 90, 34, false, BtnRefresh_Click);
            AddLabel(cardLimit, "写入立即生效；重启或卸载电脑管家后，由开机任务自动写回。", 20, 194, 690, 20, _fontSmall, _textSecondary);

            Panel cardOptions = CreateCard("选项", 14, 544, 714, 112);
            _chkAutoStart = new CheckBox
            {
                Text = "登录时自动恢复充电上限（计划任务）",
                Location = new Point(S(20), S(34)),
                Size = new Size(S(360), S(24)),
                Font = _fontBody,
                ForeColor = _textPrimary,
                BackColor = Color.White
            };
            cardOptions.Controls.Add(_chkAutoStart);
            _chkNotifications = new CheckBox
            {
                Text = "充电弹窗提醒（插电、到上限、充满）",
                Location = new Point(S(380), S(34)),
                Size = new Size(S(320), S(24)),
                Font = _fontBody,
                ForeColor = _textPrimary,
                BackColor = Color.White
            };
            cardOptions.Controls.Add(_chkNotifications);
            _btnDiagnose = AddButton(cardOptions, "接口诊断", 20, 68, 110, 30, false, BtnDiagnose_Click);
            _lnkLog = new LinkLabel
            {
                Text = "打开日志目录",
                Location = new Point(S(142), S(74)),
                Size = new Size(S(110), S(20)),
                Font = _fontSmall,
                LinkColor = _blue,
                ActiveLinkColor = _blue,
                BackColor = Color.White
            };
            _lnkLog.LinkClicked += (s, e) => Win32.OpenFolder(AppPaths.DataDir);
            cardOptions.Controls.Add(_lnkLog);
            _lblHint = AddLabel(cardOptions, "纯 Windows WMI，无需荣耀电脑管家、服务或驱动。", 270, 72, 430, 20, _fontSmall, _textSecondary);

            Panel cardHotkeys = CreateCard("Fn 快捷键（麦克风 / 摄像头）", 14, 668, 714, 116);
            _chkHotkeys = new CheckBox
            {
                Text = "启用 Fn+F7 麦克风静音 / Fn+F8 摄像头开关",
                Location = new Point(S(20), S(36)),
                Size = new Size(S(560), S(24)),
                Font = _fontBody,
                ForeColor = _textPrimary,
                BackColor = Color.White
            };
            cardHotkeys.Controls.Add(_chkHotkeys);
            _lblHotkeyStatus = AddLabel(cardHotkeys, "正在启动热键监听...", 20, 78, 680, 20, _fontSmall, _textSecondary);

            Panel cardScrcpy = CreateCard("手机投屏（scrcpy）", 14, 796, 714, 150);
            AddLabel(cardScrcpy, "设备", 20, 42, 40, 20, _fontBody, _textSecondary);
            _cmbScrcpyDevice = new ComboBox
            {
                Location = new Point(S(60), S(36)),
                Size = new Size(S(400), S(26)),
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = _fontBody,
                ForeColor = _textPrimary,
                BackColor = Color.White
            };
            cardScrcpy.Controls.Add(_cmbScrcpyDevice);
            _btnScrcpyRefresh = AddButton(cardScrcpy, "刷新设备", 474, 34, 100, 32, false, BtnScrcpyRefresh_Click);
            _btnScrcpyStart = AddButton(cardScrcpy, "开始投屏", 584, 34, 116, 32, true, BtnScrcpyStart_Click);
            _lblScrcpyStatus = AddLabel(cardScrcpy, "点击“刷新设备”检测 scrcpy 和已连接手机。", 20, 74, 690, 20, _fontSmall, _textSecondary);
            _btnScrcpyPath = AddButton(cardScrcpy, "选择 scrcpy...", 20, 102, 130, 30, false, BtnScrcpyPath_Click);
            _btnScrcpyInstall = AddButton(cardScrcpy, "安装 scrcpy", 160, 102, 120, 30, false, BtnScrcpyInstall_Click);
            _btnScrcpyWireless = AddButton(cardScrcpy, "无线投屏", 292, 102, 116, 30, false, BtnScrcpyWireless_Click);
            _btnFindPhone = AddButton(cardScrcpy, "找手机", 420, 102, 104, 30, false, BtnFindPhone_Click);
            AddLabel(cardScrcpy, "无线仅限可信局域网。", 536, 108, 160, 20, _fontSmall, _textSecondary);

            AddLabel(_scroll, "BatteryCare 1.0 · 非官方工具，使用风险自负；不修改系统文件，只调用 Windows 固件接口。", 14, 958, 714, 20, _fontSmall, _textSecondary);

            // Wire events.
            _rdoHouse.CheckedChanged += Radio_CheckedChanged;
            _rdoWork.CheckedChanged += Radio_CheckedChanged;
            _rdoTravel.CheckedChanged += Radio_CheckedChanged;
            _rdoCustom.CheckedChanged += Radio_CheckedChanged;
            _trackStart.Scroll += Track_Scroll;
            _trackStop.Scroll += Track_Scroll;
            _chkAutoStart.CheckedChanged += ChkAutoStart_CheckedChanged;
            _chkNotifications.CheckedChanged += ChkNotifications_CheckedChanged;
            _chkHotkeys.CheckedChanged += ChkHotkeys_CheckedChanged;
            _cmbScrcpyDevice.SelectedIndexChanged += CmbScrcpyDevice_SelectedIndexChanged;
            _btnScrcpyStart.Enabled = false;
            _btnScrcpyWireless.Enabled = false;
            _btnFindPhone.Enabled = false;
        }

        private Panel CreateCard(string title, int x, int y, int width, int height)
        {
            var panel = new Panel
            {
                Location = new Point(S(x), S(y)),
                Size = new Size(S(width), S(height)),
                BackColor = Color.White
            };
            _scroll.Controls.Add(panel);
            AddLabel(panel, title, 20, 10, width - 40, 24, _fontTitle, _textPrimary);
            return panel;
        }

        private Label AddLabel(Control parent, string text, int x, int y, int width, int height, Font font, Color color)
        {
            var label = new Label
            {
                Text = text,
                Location = new Point(S(x), S(y)),
                Size = new Size(S(width), S(height)),
                Font = font,
                ForeColor = color,
                BackColor = Color.Transparent,
                TextAlign = ContentAlignment.TopLeft,
                AutoEllipsis = true
            };
            parent.Controls.Add(label);
            return label;
        }

        private RadioButton AddRadio(Control parent, string text, int x, int y, int width)
        {
            var radio = new RadioButton
            {
                Text = text,
                Location = new Point(S(x), S(y)),
                Size = new Size(S(width), S(24)),
                Font = _fontBody,
                ForeColor = _textPrimary,
                BackColor = Color.White,
                AutoSize = false
            };
            parent.Controls.Add(radio);
            return radio;
        }

        private Button AddButton(Control parent, string text, int x, int y, int width, int height, bool primary, EventHandler click)
        {
            var button = new Button
            {
                Text = text,
                Location = new Point(S(x), S(y)),
                Size = new Size(S(width), S(height)),
                Font = _fontBodyBold,
                FlatStyle = FlatStyle.Flat,
                BackColor = primary ? _blue : Color.White,
                ForeColor = primary ? Color.White : _blue,
                Cursor = Cursors.Hand,
                UseVisualStyleBackColor = false
            };
            button.FlatAppearance.BorderSize = primary ? 0 : 1;
            button.FlatAppearance.BorderColor = _blue;
            button.Click += click;
            parent.Controls.Add(button);
            return button;
        }

        private void InitializeTray()
        {
            _trayMenu = new ContextMenuStrip();
            var open = new ToolStripMenuItem("打开主界面");
            open.Click += (s, e) => ShowFromTray();
            _trayMenu.Items.Add(open);
            var apply = new ToolStripMenuItem("应用当前设置");
            apply.Click += (s, e) => ApplyCurrent(false);
            _trayMenu.Items.Add(apply);
            var full = new ToolStripMenuItem("恢复充满 95↔100");
            full.Click += (s, e) => ApplyFull();
            _trayMenu.Items.Add(full);
            _trayMenu.Items.Add(new ToolStripSeparator());
            _menuAutoStart = new ToolStripMenuItem("开机自动恢复");
            _menuAutoStart.CheckOnClick = true;
            _menuAutoStart.Click += (s, e) =>
            {
                bool value = _menuAutoStart.Checked;
                if (_chkAutoStart.Checked != value)
                    _chkAutoStart.Checked = value;
                else
                    EnsureTaskAsync(true);
            };
            _trayMenu.Items.Add(_menuAutoStart);
            _trayMenu.Items.Add(new ToolStripSeparator());
            var exit = new ToolStripMenuItem("退出");
            exit.Click += (s, e) => ExitApplication();
            _trayMenu.Items.Add(exit);

            _tray = new NotifyIcon
            {
                Icon = Win32.AppIcon,
                Text = "电池管理 · BatteryCare",
                Visible = true,
                ContextMenuStrip = _trayMenu
            };
            _tray.DoubleClick += (s, e) => ShowFromTray();
        }

        private void InitializeShowEvent()
        {
            try
            {
                _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "HonorBatteryCare_Show");
                _showThread = new Thread(() =>
                {
                    while (!_disposed)
                    {
                        try
                        {
                            _showEvent.WaitOne();
                        }
                        catch
                        {
                            break;
                        }
                        if (_disposed) break;
                        try
                        {
                            BeginInvoke(new Action(ShowFromTray));
                        }
                        catch
                        {
                            break;
                        }
                    }
                });
                _showThread.IsBackground = true;
                _showThread.Start();
            }
            catch { }
        }

        public void ScrollToBottom()
        {
            _scroll.AutoScrollPosition = new Point(0, _scroll.VerticalScroll.Maximum);
        }

        private void MainForm_Load(object sender, EventArgs e)
        {
            LoadSettingsToUi();
            _loading = false;

            _batteryTimer = new WinFormsTimer { Interval = 2000 };
            _batteryTimer.Tick += (s, a) => RefreshBatteryAsync(_nextHealthRefresh <= DateTime.Now);
            _batteryTimer.Start();

            _healthTimer = new WinFormsTimer { Interval = 60000 };
            _healthTimer.Tick += (s, a) => RefreshBatteryAsync(true);
            _healthTimer.Start();

            _findPhoneStopTimer = new WinFormsTimer { Interval = 62000 };
            _findPhoneStopTimer.Tick += (s, a) =>
            {
                _findPhoneStopTimer.Stop();
                if (!string.IsNullOrEmpty(_findPhoneActiveSerial)) StopFindPhoneAsync(true);
            };

            _scrcpyAutoWirelessTimer = new WinFormsTimer { Interval = 3000 };
            _scrcpyAutoWirelessTimer.Tick += (s, a) => AutoRecoverWirelessTick();
            _scrcpyAutoWirelessTimer.Start();

            RefreshBatteryAsync(true);
            RefreshThresholdAsync();
            EnsureTaskAsync(false);

            if (_settings.Hotkeys)
                StartHotkeys();
            else
                UpdateHotkeyStatus("快捷键监听已关闭。");

            if (_settings.AutoStart)
                SettingsStore.Log("启动：开机自动恢复已启用");
        }

        private void MainForm_Shown(object sender, EventArgs e)
        {
            if (_autostart)
            {
                Hide();
                ShowInTaskbar = false;
                BeginInvoke(new Action(() =>
                {
                    ApplyCurrent(true);
                    RefreshScrcpyAsync(false);
                }));
            }
            else
            {
                ShowInTaskbar = true;
                RefreshScrcpyAsync(false);
            }

            if (!_settings.AutoStart)
                _chkAutoStart.Checked = false;
            UpdateTrayAutoStartCheck();
        }

        private void MainForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (!_reallyExit)
            {
                e.Cancel = true;
                Hide();
                ShowInTaskbar = false;
                if (!_showedTrayHint)
                {
                    _showedTrayHint = true;
                    try
                    {
                        _tray.BalloonTipTitle = "电池管理";
                        _tray.BalloonTipText = "程序已最小化到托盘，继续监控电池。";
                        _tray.BalloonTipIcon = ToolTipIcon.Info;
                        _tray.ShowBalloonTip(3000);
                    }
                    catch { }
                }
            }
        }

        private void MainForm_FormClosed(object sender, FormClosedEventArgs e)
        {
            _disposed = true;
            try
            {
                if (_scrcpyAutoWirelessTimer != null)
                {
                    _scrcpyAutoWirelessTimer.Stop();
                    _scrcpyAutoWirelessTimer.Dispose();
                    _scrcpyAutoWirelessTimer = null;
                }
            }
            catch { }
            try { CancelFindPhoneWatcher(); } catch { }
            try
            {
                if (_findPhoneStopTimer != null)
                {
                    _findPhoneStopTimer.Stop();
                    _findPhoneStopTimer.Dispose();
                    _findPhoneStopTimer = null;
                }
            }
            catch { }
            try
            {
                if (!string.IsNullOrEmpty(_findPhoneActiveSerial)
                    && _scrcpyEnv != null && _scrcpyEnv.HasAdb)
                {
                    string ignored;
                    FindPhoneService.Stop(_scrcpyEnv, _findPhoneActiveSerial, out ignored);
                }
            }
            catch { }
            try { if (_micLedTimer != null) { _micLedTimer.Stop(); _micLedTimer.Dispose(); _micLedTimer = null; } } catch { }
            try { if (_hotkeyService != null) { _hotkeyService.Dispose(); _hotkeyService = null; } } catch { }
            try { if (_batteryTimer != null) _batteryTimer.Dispose(); } catch { }
            try { if (_healthTimer != null) _healthTimer.Dispose(); } catch { }
            try { if (_tray != null) { _tray.Visible = false; _tray.Dispose(); } } catch { }
            try { if (_showEvent != null) _showEvent.Close(); } catch { }
            Win32.DisposeIcon();
        }

        private void LoadSettingsToUi()
        {
            _loading = true;
            try
            {
                switch (_settings.Mode)
                {
                    case ChargeMode.House: _rdoHouse.Checked = true; break;
                    case ChargeMode.Work: _rdoWork.Checked = true; break;
                    case ChargeMode.Travel: _rdoTravel.Checked = true; break;
                    default: _rdoCustom.Checked = true; break;
                }

                Threshold currentThreshold = _settings.GetThreshold();
                _updatingTracks = true;
                _trackStart.Value = AppSettings.Clamp(currentThreshold.Start, _trackStart.Minimum, _trackStart.Maximum);
                _trackStop.Value = AppSettings.Clamp(currentThreshold.Stop, _trackStop.Minimum, _trackStop.Maximum);
                _updatingTracks = false;
                UpdateTrackLabels();
                _customPanel.Enabled = _rdoCustom.Checked;

                _chkAutoStart.Checked = _settings.AutoStart;
                _chkNotifications.Checked = _settings.Notifications;
                _chkHotkeys.Checked = _settings.Hotkeys;
                UpdateTrayAutoStartCheck();
            }
            finally
            {
                _loading = false;
            }
        }

        private void Radio_CheckedChanged(object sender, EventArgs e)
        {
            if (_loading) return;
            var radio = sender as RadioButton;
            if (radio == null || !radio.Checked) return;

            if (radio == _rdoHouse) _settings.Mode = ChargeMode.House;
            else if (radio == _rdoWork) _settings.Mode = ChargeMode.Work;
            else if (radio == _rdoTravel) _settings.Mode = ChargeMode.Travel;
            else _settings.Mode = ChargeMode.Custom;

            if (_settings.Mode != ChargeMode.Custom)
            {
                Threshold preset = AppSettings.Preset(_settings.Mode);
                _settings.CustomStart = preset.Start;
                _settings.CustomStop = preset.Stop;
                _updatingTracks = true;
                _trackStart.Value = preset.Start;
                _trackStop.Value = preset.Stop;
                _updatingTracks = false;
                UpdateTrackLabels();
            }

            _customPanel.Enabled = _settings.Mode == ChargeMode.Custom;
            SettingsStore.Save(_settings);
            _lblApplyStatus.Text = "未应用（点击“应用”生效）";
        }

        private void Track_Scroll(object sender, EventArgs e)
        {
            if (_loading || _updatingTracks) return;

            int start = _trackStart.Value;
            int stop = _trackStop.Value;
            if (start >= stop)
            {
                if (ReferenceEquals(sender, _trackStart))
                    stop = Math.Min(_trackStop.Maximum, start + 1);
                else
                    start = Math.Max(_trackStart.Minimum, stop - 1);
            }

            _updatingTracks = true;
            _trackStart.Value = start;
            _trackStop.Value = stop;
            _updatingTracks = false;
            UpdateTrackLabels();

            _settings.Mode = ChargeMode.Custom;
            _settings.CustomStart = start;
            _settings.CustomStop = stop;
            if (!_rdoCustom.Checked)
            {
                _loading = true;
                _rdoCustom.Checked = true;
                _loading = false;
            }
            _customPanel.Enabled = true;
            SettingsStore.Save(_settings);
            _lblApplyStatus.Text = "未应用（点击“应用”生效）";
        }

        private void UpdateTrackLabels()
        {
            _lblStartValue.Text = _trackStart.Value + "%";
            _lblStopValue.Text = _trackStop.Value + "%";
        }

        private void ChkAutoStart_CheckedChanged(object sender, EventArgs e)
        {
            if (_loading) return;
            _settings.AutoStart = _chkAutoStart.Checked;
            SettingsStore.Save(_settings);
            UpdateTrayAutoStartCheck();
            EnsureTaskAsync(true);
        }

        private void ChkNotifications_CheckedChanged(object sender, EventArgs e)
        {
            if (_loading) return;
            _settings.Notifications = _chkNotifications.Checked;
            SettingsStore.Save(_settings);
        }

        private void ChkHotkeys_CheckedChanged(object sender, EventArgs e)
        {
            if (_loading) return;
            _settings.Hotkeys = _chkHotkeys.Checked;
            SettingsStore.Save(_settings);
            if (_settings.Hotkeys)
                StartHotkeys();
            else
            {
                StopHotkeys();
                UpdateHotkeyStatus("快捷键监听已关闭。");
            }
        }

        private void StartHotkeys()
        {
            if (_hotkeyService != null && _hotkeyService.IsRunning) return;
            StopHotkeys();
            _hotkeyService = new HotkeyService(force =>
            {
                if (_disposed) return;
                try
                {
                    BeginInvoke(new Action(() => HandleHotkey(force)));
                }
                catch
                {
                }
            });
            if (_hotkeyService.Start())
                UpdateHotkeyStatus("监听中：Fn+F7 麦克风（F7 灯随麦克风同步），Fn+F8 摄像头");
            else
                UpdateHotkeyStatus("热键监听启动失败，详见日志。");
            StartMicLedSync(true);
        }

        private void StopHotkeys()
        {
            StopMicLedSync();
            if (_hotkeyService == null) return;
            try { _hotkeyService.Dispose(); } catch { }
            _hotkeyService = null;
        }

        private void StartMicLedSync(bool force)
        {
            try
            {
                if (_micLedTimer == null)
                {
                    _micLedTimer = new WinFormsTimer { Interval = 1500 };
                    _micLedTimer.Tick += (s, e) => PollMicLed(false);
                }
                _micLedTimer.Start();
                PollMicLed(force);
            }
            catch (Exception ex)
            {
                SettingsStore.LogException("启动麦克风指示灯同步异常", ex);
            }
        }

        private void StopMicLedSync()
        {
            try { if (_micLedTimer != null) _micLedTimer.Stop(); } catch { }
            _micLedSync.Reset();
        }

        private void PollMicLed(bool force)
        {
            string error;
            try
            {
                _micLedSync.Poll(force, out error);
            }
            catch (Exception ex)
            {
                SettingsStore.LogException("同步麦克风指示灯异常", ex);
            }
        }

        private void UpdateHotkeyStatus(string text)
        {
            if (_lblHotkeyStatus == null || _lblHotkeyStatus.IsDisposed) return;
            try
            {
                if (_lblHotkeyStatus.InvokeRequired)
                    _lblHotkeyStatus.BeginInvoke(new Action(() => { _lblHotkeyStatus.Text = text; }));
                else
                    _lblHotkeyStatus.Text = text;
            }
            catch { }
        }

        private void HandleHotkey(int force)
        {
            if (!_settings.Hotkeys) return;
            string desc = HotkeyService.Describe(force);
            SettingsStore.Log("Fn 快捷键触发：" + force + "（" + desc + "）");

            if (force == 647) // 麦克风
            {
                bool muted;
                string error;
                if (MicToggle.TryToggle(out muted, out error))
                {
                    string ledError;
                    bool ledOk = _micLedSync.ApplyForMute(muted, true, out ledError);
                    SettingsStore.Log("Fn+F7 麦克风：" + (muted ? "已静音" : "已开启")
                        + "；指示灯：" + (ledOk ? "已同步" : "同步失败 - " + ledError));
                    string subtitle = "Fn+F7 · 默认录音设备";
                    if (!ledOk) subtitle += " · 指示灯同步失败";
                    ToastForm.ShowToast(muted ? "麦克风已静音" : "麦克风已开启",
                        subtitle, null, 2600);
                }
                else
                {
                    SettingsStore.Log("Fn+F7 麦克风切换失败：" + error);
                    ToastForm.ShowToast("麦克风切换失败", error, null, 3600);
                }
            }
            else if (force == 648) // 摄像头
            {
                bool enabled;
                string error;
                if (CameraToggle.TryToggle(out enabled, out error))
                {
                    SettingsStore.Log("Fn+F8 摄像头：" + (enabled ? "已开启" : "已关闭"));
                    ToastForm.ShowToast(enabled ? "摄像头已开启" : "摄像头已关闭",
                        "Fn+F8 · Honor Camera", null, 2400);
                }
                else
                {
                    SettingsStore.Log("Fn+F8 摄像头切换失败：" + error);
                    ToastForm.ShowToast("摄像头切换失败", error, null, 3600);
                }
            }
            else if (force == 650) // 原“打开荣耀电脑管家”键，改为打开本程序
            {
                SettingsStore.Log("Fn 电脑管家键：打开 BatteryCare 主界面");
                ShowFromTray();
            }
            else
            {
                SettingsStore.Log("Fn 快捷键 " + force + " 暂未接管动作（" + desc + "）。");
            }
        }

        private bool IsScrcpyEnvReady()
        {
            return _scrcpyEnv != null && _scrcpyEnv.IsValid && _scrcpyEnv.HasAdb;
        }

        private ScrcpyDevice GetSelectedScrcpyDevice()
        {
            if (_cmbScrcpyDevice == null) return null;
            try
            {
                int index = _cmbScrcpyDevice.SelectedIndex;
                if (index < 0 || index >= _cmbScrcpyDevice.Items.Count) return null;
                return _cmbScrcpyDevice.Items[index] as ScrcpyDevice;
            }
            catch
            {
                return null;
            }
        }

        private void UpdateScrcpyActionButtons()
        {
            if (_btnScrcpyStart == null) return;
            bool envOk = IsScrcpyEnvReady();
            bool scanning = _scrcpyWirelessBusy || _scrcpyRefreshing;
            ScrcpyDevice dev = GetSelectedScrcpyDevice();
            _btnScrcpyStart.Enabled = !scanning && envOk && dev != null && dev.IsAuthorized;
            if (_btnScrcpyWireless != null)
                _btnScrcpyWireless.Enabled = !scanning && envOk;
            if (_btnScrcpyRefresh != null)
                _btnScrcpyRefresh.Enabled = !scanning;
            if (_btnScrcpyPath != null)
                _btnScrcpyPath.Enabled = !scanning;
            if (_btnScrcpyInstall != null)
                _btnScrcpyInstall.Enabled = !scanning && !_scrcpyInstalling;
            if (_btnFindPhone != null)
            {
                bool findActive = !string.IsNullOrEmpty(_findPhoneActiveSerial);
                _btnFindPhone.Text = findActive ? "停止找手机" : "找手机";
                _btnFindPhone.Enabled = !scanning && !_findPhoneBusy && envOk
                    && (findActive || (dev != null && dev.IsAuthorized));
            }
        }

        private void CmbScrcpyDevice_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_btnScrcpyStart == null) return;
            UpdateScrcpyActionButtons();
        }

        private void SetScrcpyStatus(string text)
        {
            if (_lblScrcpyStatus == null || _lblScrcpyStatus.IsDisposed) return;
            try
            {
                if (_lblScrcpyStatus.InvokeRequired)
                    _lblScrcpyStatus.BeginInvoke(new Action(() => { _lblScrcpyStatus.Text = text; }));
                else
                    _lblScrcpyStatus.Text = text;
            }
            catch { }
        }

        private void RefreshScrcpyAsync(bool userInitiated)
        {
            if (_scrcpyRefreshing || _scrcpyWirelessBusy) return;
            if (IsDisposed) return;
            string previousSerial = null;
            ScrcpyDevice previous = GetSelectedScrcpyDevice();
            if (previous != null) previousSerial = previous.Serial;
            _scrcpyRefreshing = true;
            UpdateScrcpyActionButtons();
            SetScrcpyStatus(userInitiated
                ? "正在刷新设备并自动发现同网段无线设备（约 3–4 秒）..."
                : "正在检测 scrcpy 和已连接手机...");
            string configured = _settings.ScrcpyPath ?? "";
            string savedAddress = _settings != null ? _settings.ScrcpyWirelessAddress : null;
            bool discoverWireless = userInitiated;
            Task.Run(() =>
            {
                ScrcpyProbeResult result;
                string discoveryStatus = null;
                try
                {
                    result = ScrcpyService.Probe(configured);
                    if (discoverWireless && result != null && string.IsNullOrEmpty(result.Error)
                        && result.Environment != null && result.Environment.IsValid
                        && result.Environment.HasAdb)
                    {
                        WirelessDiscoveryResult discovery = null;
                        try
                        {
                            discovery = ScrcpyService.DiscoverWireless(result.Environment, savedAddress);
                        }
                        catch (Exception ex)
                        {
                            discoveryStatus = "自动发现异常：" + ex.GetType().Name + " - " + ex.Message;
                            SettingsStore.LogException("刷新设备时自动发现异常", ex);
                        }
                        try
                        {
                            ScrcpyProbeResult refreshed = ScrcpyService.Probe(configured);
                            if (refreshed != null && string.IsNullOrEmpty(refreshed.Error))
                                result = refreshed;
                            else if (refreshed != null)
                                result.Error = refreshed.Error;
                        }
                        catch (Exception ex)
                        {
                            SettingsStore.LogException("刷新设备后重新探测异常", ex);
                            discoveryStatus = "重新探测设备异常：" + ex.Message;
                        }
                        if (discovery != null)
                        {
                            int authorized = discovery.Devices != null ? discovery.Devices.Count : 0;
                            int unauthorized = discovery.UnauthorizedDevices != null ? discovery.UnauthorizedDevices.Count : 0;
                            string summary = "本次自动发现已授权无线设备 " + authorized + " 台";
                            if (unauthorized > 0)
                                summary += "，未授权 " + unauthorized + " 台（请在手机上点“允许调试”）";
                            discoveryStatus = summary;
                        }
                    }
                }
                catch (Exception ex)
                {
                    result = new ScrcpyProbeResult();
                    result.Error = ex.GetType().Name + " - " + ex.Message;
                }
                if (IsDisposed) return;
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        if (IsDisposed) return;
                        _scrcpyRefreshing = false;
                        ApplyScrcpyProbe(result, previousSerial, discoveryStatus);
                    }));
                }
                catch
                {
                    _scrcpyRefreshing = false;
                }
            });
        }

        private void ApplyScrcpyProbe(ScrcpyProbeResult result, string preferSerial = null,
            string extraStatus = null)
        {
            if (IsDisposed) return;
            _scrcpyEnv = result != null ? result.Environment : null;
            _scrcpyDevices = result != null && result.Devices != null ? result.Devices : new List<ScrcpyDevice>();

            try
            {
                _cmbScrcpyDevice.BeginUpdate();
                try
                {
                    if (_cmbScrcpyDevice.Items.Count > 0)
                        _cmbScrcpyDevice.SelectedIndex = -1;
                    _cmbScrcpyDevice.Items.Clear();
                    foreach (ScrcpyDevice d in _scrcpyDevices)
                        _cmbScrcpyDevice.Items.Add(d);
                }
                finally
                {
                    _cmbScrcpyDevice.EndUpdate();
                }

                ScrcpyDevice selected = null;
                if (!string.IsNullOrEmpty(preferSerial))
                {
                    foreach (ScrcpyDevice d in _scrcpyDevices)
                    {
                        if (string.Equals(d.Serial, preferSerial, StringComparison.OrdinalIgnoreCase))
                        {
                            selected = d;
                            break;
                        }
                    }
                }
                if (selected == null)
                {
                    foreach (ScrcpyDevice d in _scrcpyDevices)
                    {
                        if (d.IsAuthorized) { selected = d; break; }
                    }
                }
                if (selected != null && _cmbScrcpyDevice.Items.Count > 0)
                    _cmbScrcpyDevice.SelectedItem = selected;
                else if (_scrcpyDevices.Count > 0 && _cmbScrcpyDevice.Items.Count > 0)
                    _cmbScrcpyDevice.SelectedIndex = 0;
            }
            catch (Exception ex)
            {
                SettingsStore.LogException("更新投屏设备列表异常", ex);
            }

            bool scrcpyOk = IsScrcpyEnvReady();
            if (!scrcpyOk)
            {
                string err = _scrcpyEnv != null && !string.IsNullOrEmpty(_scrcpyEnv.Error)
                    ? _scrcpyEnv.Error
                    : (result != null && !string.IsNullOrEmpty(result.Error) ? result.Error : "未找到 scrcpy。");
                SetScrcpyStatus(err);
                UpdateScrcpyActionButtons();
                return;
            }

            if (result != null && !string.IsNullOrEmpty(result.Error))
            {
                SetScrcpyStatus("scrcpy 已找到，但检测手机失败：" + result.Error);
                UpdateScrcpyActionButtons();
                return;
            }

            string version = string.IsNullOrEmpty(_scrcpyEnv.Version) ? "" : " " + _scrcpyEnv.Version;
            ScrcpyDevice authorized = null;
            bool hasUnauthorized = false;
            foreach (ScrcpyDevice d in _scrcpyDevices)
            {
                if (d.IsAuthorized) { if (authorized == null) authorized = d; }
                else if (string.Equals(d.State, "unauthorized", StringComparison.OrdinalIgnoreCase)) hasUnauthorized = true;
            }

            string statusText;
            if (_scrcpyDevices.Count == 0)
            {
                statusText = "scrcpy" + version + " 已就绪，但未检测到手机。请连接 USB 并开启调试，或点击“无线投屏”。";
            }
            else if (authorized == null)
            {
                statusText = hasUnauthorized
                    ? "检测到手机，但尚未授权调试：请在手机上点“允许 USB 调试”（无线调试请确认允许）后刷新。"
                    : "检测到设备，但设备当前不可用（状态：" + _scrcpyDevices[0].State + "）。";
            }
            else
            {
                statusText = "scrcpy" + version + " 已找到 · 已授权设备 " + CountAuthorized()
                    + " 台；USB 可直接开始，无线请点“无线投屏”。";
            }
            if (!string.IsNullOrEmpty(extraStatus))
                statusText = statusText + "；" + extraStatus;
            SetScrcpyStatus(statusText);
            UpdateScrcpyActionButtons();
        }

        private int CountAuthorized()
        {
            int n = 0;
            foreach (ScrcpyDevice d in _scrcpyDevices) if (d.IsAuthorized) n++;
            return n;
        }

        private void BtnScrcpyRefresh_Click(object sender, EventArgs e)
        {
            RefreshScrcpyAsync(true);
        }

        private void BtnScrcpyPath_Click(object sender, EventArgs e)
        {
            try
            {
                using (var dlg = new OpenFileDialog())
                {
                    dlg.Title = "选择 scrcpy.exe";
                    dlg.Filter = "scrcpy.exe|scrcpy.exe|可执行文件|*.exe|所有文件|*.*";
                    dlg.CheckFileExists = true;
                    dlg.Multiselect = false;
                    if (!string.IsNullOrEmpty(_settings.ScrcpyPath) && File.Exists(_settings.ScrcpyPath))
                    {
                        try { dlg.InitialDirectory = Path.GetDirectoryName(_settings.ScrcpyPath); } catch { }
                    }
                    if (dlg.ShowDialog(this) == DialogResult.OK)
                    {
                        _settings.ScrcpyPath = dlg.FileName;
                        SettingsStore.Save(_settings);
                        SettingsStore.Log("手动指定 scrcpy：" + dlg.FileName);
                        RefreshScrcpyAsync(true);
                    }
                }
            }
            catch (Exception ex)
            {
                SettingsStore.LogException("选择 scrcpy 路径异常", ex);
            }
        }

        private void BtnScrcpyInstall_Click(object sender, EventArgs e)
        {
            if (_scrcpyInstalling || _scrcpyWirelessBusy || _scrcpyRefreshing) return;
            _scrcpyInstalling = true;
            UpdateScrcpyActionButtons();
            SetScrcpyStatus("正在通过 winget 安装 scrcpy，请稍候（可能需要几分钟）...");
            Task.Run(() =>
            {
                string output;
                bool ok = ScrcpyService.InstallWithWinget(out output);
                if (IsDisposed) return;
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        _scrcpyInstalling = false;
                        UpdateScrcpyActionButtons();
                        SettingsStore.Log("winget 安装 scrcpy " + (ok ? "成功" : "失败") + "：" + output);
                        if (!ok)
                            MessageBox.Show("安装 scrcpy 失败：\n" + output + "\n\n也可以手动下载 scrcpy 后用“选择 scrcpy...”指定路径。",
                                "手机投屏", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        RefreshScrcpyAsync(false);
                    }));
                }
                catch { _scrcpyInstalling = false; }
            });
        }

        private bool StartScrcpyMirror(ScrcpyDevice dev)
        {
            if (_scrcpyProcess != null && !_scrcpyProcess.HasExited)
            {
                SetScrcpyStatus("投屏窗口已在运行，请切换到 scrcpy 窗口。");
                return true;
            }
            if (!IsScrcpyEnvReady())
            {
                MessageBox.Show("未找到可用的 scrcpy / adb，请先点击“刷新设备”或“选择 scrcpy...”。",
                    "手机投屏", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                RefreshScrcpyAsync(false);
                return false;
            }
            if (dev == null || !dev.IsAuthorized)
            {
                MessageBox.Show("没有已授权的手机。请连接手机并授权 USB 调试，或点击“无线投屏”。",
                    "手机投屏", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            string error;
            Process proc = ScrcpyService.StartMirror(_scrcpyEnv, dev, out error);
            if (proc == null)
            {
                SettingsStore.Log("启动 scrcpy 失败：" + error);
                MessageBox.Show("启动 scrcpy 失败：\n" + error, "手机投屏", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            _scrcpyProcess = proc;
            proc.EnableRaisingEvents = true;
            proc.Exited += (s, a) =>
            {
                try
                {
                    int code = -1;
                    try { code = proc.ExitCode; } catch { }
                    SettingsStore.Log("scrcpy 已退出，ExitCode=" + code);
                    if (IsDisposed) return;
                    BeginInvoke(new Action(() =>
                    {
                        if (ReferenceEquals(_scrcpyProcess, proc)) _scrcpyProcess = null;
                        SetScrcpyStatus("投屏已结束。需要时再次点击“开始投屏”或“无线投屏”。");
                        RefreshScrcpyAsync(false);
                    }));
                }
                catch { }
            };
            string name = string.IsNullOrWhiteSpace(dev.Model) ? dev.Serial : dev.Model;
            bool wireless = dev.IsWireless;
            SettingsStore.Log((wireless ? "无线" : "USB") + "手机投屏已启动：" + name + "（" + dev.Serial + "）");
            SetScrcpyStatus((wireless ? "无线投屏已启动：" : "投屏已启动：") + name
                + "。关闭 scrcpy 窗口即可结束投屏。");
            ToastForm.ShowToast(wireless ? "无线投屏已启动" : "手机投屏已启动", name + " · scrcpy", null, 2200);
            return true;
        }

        private void BtnScrcpyStart_Click(object sender, EventArgs e)
        {
            try
            {
                if (_scrcpyWirelessBusy || _scrcpyRefreshing) return;
                ScrcpyDevice dev = GetSelectedScrcpyDevice();
                if (dev == null || !dev.IsAuthorized)
                {
                    MessageBox.Show("没有已授权的手机。请连接手机并授权 USB 调试，或点击“无线投屏”。",
                        "手机投屏", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                StartScrcpyMirror(dev);
            }
            catch (Exception ex)
            {
                SettingsStore.LogException("启动手机投屏异常", ex);
                MessageBox.Show("启动手机投屏异常：\n" + ex.Message, "手机投屏", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private static ScrcpyDevice FindAuthorizedDevice(List<ScrcpyDevice> devices, bool wireless)
        {
            if (devices == null) return null;
            foreach (ScrcpyDevice d in devices)
            {
                if (d != null && d.IsAuthorized && d.IsWireless == wireless) return d;
            }
            return null;
        }

        private string PromptWirelessAddress(string failureReason = null)
        {
            string initial = _settings != null && _settings.ScrcpyWirelessAddress != null
                ? _settings.ScrcpyWirelessAddress : "";
            string hint = string.IsNullOrEmpty(failureReason)
                ? "请确认手机已开启无线调试，且与电脑处于同一 Wi-Fi/局域网；刚重启过请先用 USB 连接一次。"
                : failureReason;
            if (hint.Length > 110) hint = hint.Substring(0, 108) + "…";
            using (var dlg = new Form())
            {
                dlg.Text = "无线投屏 - 手动输入地址";
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.MinimizeBox = false;
                dlg.MaximizeBox = false;
                dlg.ShowInTaskbar = false;
                dlg.AutoScaleMode = AutoScaleMode.None;
                dlg.ClientSize = new Size(S(430), S(204));
                dlg.BackColor = Color.White;
                dlg.Font = _fontBody;

                AddLabel(dlg, "自动发现未成功，可手动输入手机无线调试地址（IP 或 IP:端口，默认 5555）：",
                    20, 16, 392, 22, _fontBody, _textPrimary);
                AddLabel(dlg, hint,
                    20, 40, 392, 56, _fontSmall, _textSecondary);
                var txt = new TextBox
                {
                    Location = new Point(S(20), S(103)),
                    Size = new Size(S(390), S(26)),
                    Font = _fontBody,
                    Text = initial,
                    ForeColor = _textPrimary,
                    BackColor = Color.White
                };
                dlg.Controls.Add(txt);

                Button btnOk = AddButton(dlg, "连接并投屏", 200, 158, 110, 30, true, (s, e) =>
                {
                    string err;
                    string normalized = ScrcpyService.NormalizeWirelessAddress(txt.Text, out err);
                    if (normalized == null)
                    {
                        MessageBox.Show(dlg, err, "无线投屏", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        txt.Focus();
                        return;
                    }
                    txt.Text = normalized;
                    dlg.Tag = normalized;
                    dlg.DialogResult = DialogResult.OK;
                });
                Button btnCancel = AddButton(dlg, "取消", 320, 158, 90, 30, false, (s, e) =>
                {
                    dlg.DialogResult = DialogResult.Cancel;
                });
                dlg.AcceptButton = btnOk;
                dlg.CancelButton = btnCancel;
                dlg.Shown += (s, e) =>
                {
                    try { txt.Focus(); txt.SelectAll(); } catch { }
                };
                if (dlg.ShowDialog(this) == DialogResult.OK)
                    return dlg.Tag as string;
                return null;
            }
        }

        private ScrcpyDevice PromptWirelessDiscoveredDevice(List<ScrcpyDevice> devices)
        {
            if (devices == null || devices.Count == 0) return null;
            using (var dlg = new Form())
            {
                dlg.Text = "无线投屏 - 选择设备";
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.MinimizeBox = false;
                dlg.MaximizeBox = false;
                dlg.ShowInTaskbar = false;
                dlg.AutoScaleMode = AutoScaleMode.None;
                dlg.ClientSize = new Size(S(430), S(212));
                dlg.BackColor = Color.White;
                dlg.Font = _fontBody;

                AddLabel(dlg, "自动发现多台无线设备，请选择要投屏的手机：",
                    20, 14, 392, 22, _fontBody, _textPrimary);
                var list = new ListBox
                {
                    Location = new Point(S(20), S(42)),
                    Size = new Size(S(390), S(110)),
                    Font = _fontBody,
                    ForeColor = _textPrimary,
                    BackColor = Color.White,
                    IntegralHeight = false
                };
                foreach (ScrcpyDevice d in devices) list.Items.Add(d);
                if (list.Items.Count > 0) list.SelectedIndex = 0;
                dlg.Controls.Add(list);

                Button btnOk = AddButton(dlg, "连接并投屏", 200, 166, 110, 30, true, (s, e) =>
                {
                    if (list.SelectedItem == null) return;
                    dlg.Tag = list.SelectedItem;
                    dlg.DialogResult = DialogResult.OK;
                });
                Button btnCancel = AddButton(dlg, "取消", 320, 166, 90, 30, false, (s, e) =>
                {
                    dlg.DialogResult = DialogResult.Cancel;
                });
                dlg.AcceptButton = btnOk;
                dlg.CancelButton = btnCancel;
                list.DoubleClick += (s, e) =>
                {
                    if (list.SelectedItem == null) return;
                    dlg.Tag = list.SelectedItem;
                    dlg.DialogResult = DialogResult.OK;
                };
                dlg.Shown += (s, e) =>
                {
                    try { list.Focus(); } catch { }
                };
                if (dlg.ShowDialog(this) == DialogResult.OK)
                    return dlg.Tag as ScrcpyDevice;
                return null;
            }
        }

        private void BtnScrcpyWireless_Click(object sender, EventArgs e)
        {
            try
            {
                if (_scrcpyWirelessBusy || _scrcpyRefreshing) return;
                if (_scrcpyProcess != null && !_scrcpyProcess.HasExited)
                {
                    SetScrcpyStatus("投屏窗口已在运行，请切换到 scrcpy 窗口。");
                    return;
                }
                if (!IsScrcpyEnvReady())
                {
                    MessageBox.Show("未找到可用的 scrcpy / adb，请先点击“刷新设备”或“选择 scrcpy...”。",
                        "无线投屏", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    RefreshScrcpyAsync(false);
                    return;
                }
                ScrcpyDevice dev = GetSelectedScrcpyDevice();
                if (dev != null && dev.IsAuthorized)
                {
                    if (dev.IsWireless)
                    {
                        StartScrcpyMirror(dev);
                        return;
                    }
                    BeginWirelessOperation(dev.Serial, null);
                    return;
                }
                ScrcpyDevice fallbackWireless = FindAuthorizedDevice(_scrcpyDevices, true);
                if (fallbackWireless != null)
                {
                    StartScrcpyMirror(fallbackWireless);
                    return;
                }
                ScrcpyDevice fallbackUsb = FindAuthorizedDevice(_scrcpyDevices, false);
                if (fallbackUsb != null)
                {
                    BeginWirelessOperation(fallbackUsb.Serial, null);
                    return;
                }
                // 自动发现：刷新 adb 设备，自动尝试上次地址、热点网关、ARP 邻居及局域网 5555 端口。
                BeginWirelessOperation(null, null);
            }
            catch (Exception ex)
            {
                SettingsStore.LogException("无线投屏异常", ex);
                MessageBox.Show("无线投屏异常：\n" + ex.Message, "无线投屏", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void AutoRecoverWirelessTick()
        {
            if (_disposed || _autoWirelessRunning) return;
            if (!IsScrcpyEnvReady()) return;
            if (_scrcpyWirelessBusy || _scrcpyRefreshing || _findPhoneBusy
                || !string.IsNullOrEmpty(_findPhoneActiveSerial))
                return;
            if (_scrcpyProcess != null && !_scrcpyProcess.HasExited) return;

            ScrcpyEnvironment env = _scrcpyEnv;
            string configured = _settings != null ? (_settings.ScrcpyPath ?? "") : "";
            _autoWirelessRunning = true;
            Task.Run(() =>
            {
                string recoveredAddress = null;
                string recoveredUsb = null;
                string recoveredModel = null;
                bool recoveredFromUsb = false;
                bool recoveredNative = false;
                ScrcpyProbeResult probe = null;
                try
                {
                    ScrcpyProbeResult current = ScrcpyService.Probe(configured);
                    if (current == null || !string.IsNullOrEmpty(current.Error)
                        || current.Environment == null || !current.Environment.HasAdb)
                        return;
                    env = current.Environment;

                    var usbDevices = new List<ScrcpyDevice>();
                    var presentUsb = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var wirelessSerials = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (ScrcpyDevice d in current.Devices)
                    {
                        if (d == null || !d.IsAuthorized) continue;
                        if (d.IsWireless)
                            wirelessSerials.Add(d.Serial);
                        else
                        {
                            usbDevices.Add(d);
                            presentUsb.Add(d.Serial);
                        }
                    }

                    var stale = new List<string>();
                    foreach (string key in _autoWirelessNextTry.Keys)
                        if (!presentUsb.Contains(key)) stale.Add(key);
                    foreach (string key in stale) _autoWirelessNextTry.Remove(key);
                    stale.Clear();
                    foreach (string key in _autoWirelessKnownTarget.Keys)
                        if (!presentUsb.Contains(key)) stale.Add(key);
                    foreach (string key in stale) _autoWirelessKnownTarget.Remove(key);
                    stale.Clear();
                    foreach (string key in _autoWirelessNoIpLogged)
                        if (!presentUsb.Contains(key)) stale.Add(key);
                    foreach (string key in stale) _autoWirelessNoIpLogged.Remove(key);
                    stale.Clear();
                    foreach (string key in _autoNativeNextTry.Keys)
                        if (!presentUsb.Contains(key)) stale.Add(key);
                    foreach (string key in stale) _autoNativeNextTry.Remove(key);
                    stale.Clear();
                    foreach (string key in _autoWirelessSdk.Keys)
                        if (!presentUsb.Contains(key)) stale.Add(key);
                    foreach (string key in stale) _autoWirelessSdk.Remove(key);

                    foreach (ScrcpyDevice usb in usbDevices)
                    {
                        string knownTarget;
                        if (_autoWirelessKnownTarget.TryGetValue(usb.Serial, out knownTarget)
                            && wirelessSerials.Contains(knownTarget))
                        {
                            continue;
                        }

                        DateTime nextTry;
                        if (_autoWirelessNextTry.TryGetValue(usb.Serial, out nextTry)
                            && DateTime.UtcNow < nextTry)
                        {
                            continue;
                        }

                        string ip, ipError;
                        if (!ScrcpyService.GetWifiAddress(env, usb.Serial, out ip, out ipError))
                        {
                            _autoWirelessNextTry[usb.Serial] = DateTime.UtcNow.AddSeconds(4);
                            if (_autoWirelessNoIpLogged.Add(usb.Serial))
                            {
                                SettingsStore.Log("自动恢复无线：USB 手机 " + usb.Serial
                                    + " 暂未获取到 Wi-Fi IP（" + (ipError ?? "等待 Wi-Fi 连接") + "），稍后重试");
                            }
                            continue;
                        }
                        _autoWirelessNoIpLogged.Remove(usb.Serial);

                        string existingWireless = null;
                        foreach (string ws in wirelessSerials)
                        {
                            if (ws.StartsWith(ip + ":", StringComparison.OrdinalIgnoreCase))
                            {
                                existingWireless = ws;
                                break;
                            }
                        }
                        if (existingWireless != null)
                        {
                            _autoWirelessKnownTarget[usb.Serial] = existingWireless;
                            _autoWirelessNextTry.Remove(usb.Serial);
                            continue;
                        }

                        string address = null;
                        string error = null;
                        bool ok = false;
                        bool nativeOk = false;

                        int sdk;
                        if (!_autoWirelessSdk.TryGetValue(usb.Serial, out sdk))
                        {
                            string sdkError;
                            if (NativeWirelessService.GetSdk(env, usb.Serial, out sdk, out sdkError))
                                _autoWirelessSdk[usb.Serial] = sdk;
                            else
                                sdk = 0;
                        }
                        if (sdk >= NativeWirelessService.MinSupportedSdk)
                        {
                            DateTime nativeNext;
                            if (!_autoNativeNextTry.TryGetValue(usb.Serial, out nativeNext)
                                || DateTime.UtcNow >= nativeNext)
                            {
                                SettingsStore.Log("自动恢复无线：检测到 USB 手机 " + usb
                                    + "，优先准备原生无线调试（信任当前 Wi-Fi + mDNS TLS）");
                                string nativeAddress = null;
                                string nativeError = null;
                                bool nativeResult = false;
                                try
                                {
                                    nativeResult = NativeWirelessService.Prepare(env, usb.Serial,
                                        out nativeAddress, out nativeError);
                                }
                                catch (Exception ex)
                                {
                                    nativeError = ex.GetType().Name + " - " + ex.Message;
                                }
                                if (nativeResult && !string.IsNullOrEmpty(nativeAddress))
                                {
                                    ok = true;
                                    nativeOk = true;
                                    address = nativeAddress;
                                    _autoNativeNextTry.Remove(usb.Serial);
                                }
                                else
                                {
                                    nativeError = string.IsNullOrEmpty(nativeError) ? "未知错误" : nativeError;
                                    _autoNativeNextTry[usb.Serial] = DateTime.UtcNow.AddSeconds(30);
                                    SettingsStore.Log("自动恢复无线：原生无线调试未成功（" + nativeError
                                        + "），改试传统 TCP 5555");
                                    error = nativeError;
                                }
                            }
                        }

                        if (!ok)
                        {
                            string target = ip + ":5555";
                            if (wirelessSerials.Contains(target))
                            {
                                _autoWirelessKnownTarget[usb.Serial] = target;
                                _autoWirelessNextTry.Remove(usb.Serial);
                                continue;
                            }
                            SettingsStore.Log("自动恢复无线：检测到 USB 手机 " + usb
                                + "，正在自动执行 adb tcpip 5555 并连接 " + target);
                            try
                            {
                                ok = ScrcpyService.PrepareWireless(env, usb.Serial, out address, out error);
                            }
                            catch (Exception ex)
                            {
                                error = ex.GetType().Name + " - " + ex.Message;
                            }
                        }

                        if (ok && !string.IsNullOrEmpty(address))
                        {
                            recoveredAddress = address;
                            recoveredUsb = usb.Serial;
                            recoveredModel = usb.Model;
                            recoveredFromUsb = true;
                            recoveredNative = nativeOk;
                            _autoWirelessKnownTarget[usb.Serial] = address;
                            _autoWirelessNextTry.Remove(usb.Serial);
                            break;
                        }
                        _autoWirelessNextTry[usb.Serial] = DateTime.UtcNow.AddSeconds(5);
                        SettingsStore.Log("自动恢复无线失败（USB " + usb.Serial + "）："
                            + (error ?? "未知错误"));
                    }

                    if (recoveredAddress == null && usbDevices.Count == 0 && wirelessSerials.Count == 0)
                    {
                        DateTime now = DateTime.UtcNow;
                        if (now >= _autoMdnsNextTry)
                        {
                            _autoMdnsNextTry = now.AddSeconds(8);
                            WirelessDiscoveryResult mdns = ScrcpyService.DiscoverMdnsWireless(env);
                            if (mdns != null && mdns.Devices != null && mdns.Devices.Count > 0)
                            {
                                ScrcpyDevice mdnsDevice = mdns.Devices[0];
                                recoveredAddress = mdnsDevice.Serial;
                                recoveredUsb = "mDNS";
                                recoveredModel = string.IsNullOrEmpty(mdnsDevice.Model)
                                    ? "Android 设备" : mdnsDevice.Model;
                                recoveredFromUsb = false;
                                recoveredNative = true;
                                SettingsStore.Log("自动恢复无线：通过 mDNS 发现原生无线调试 "
                                    + recoveredAddress + "（" + recoveredModel + "）");
                            }
                        }
                    }

                    if (recoveredAddress != null)
                    {
                        try { probe = ScrcpyService.Probe(configured); }
                        catch { }
                    }
                }
                catch (Exception ex)
                {
                    SettingsStore.LogException("自动恢复无线异常", ex);
                }
                finally
                {
                    _autoWirelessRunning = false;
                }

                if (recoveredAddress != null && !IsDisposed)
                {
                    try
                    {
                        BeginInvoke(new Action(() =>
                        {
                            if (IsDisposed) return;
                            if (_settings != null)
                            {
                                _settings.ScrcpyWirelessAddress = recoveredAddress;
                                SettingsStore.Save(_settings);
                            }
                            if (probe != null)
                                ApplyScrcpyProbe(probe, recoveredAddress);
                            else
                                UpdateScrcpyActionButtons();
                            string transport = recoveredNative ? "原生无线调试" : "USB 引导";
                            SetScrcpyStatus(recoveredFromUsb
                                ? "检测到手机重新连接，已自动恢复无线 ADB（" + transport + "）："
                                    + recoveredAddress + "；现在可以拔掉 USB 线。"
                                : "检测到手机无线调试已恢复，已自动连接：" + recoveredAddress + "。");
                            SettingsStore.Log("自动恢复无线：已通过" + transport + "连接 "
                                + recoveredAddress + "（" + recoveredModel + "）");
                            ToastForm.ShowToast("已自动恢复无线连接",
                                (string.IsNullOrWhiteSpace(recoveredModel) ? recoveredUsb : recoveredModel)
                                + " · " + recoveredAddress, null, 2600);
                        }));
                    }
                    catch { }
                }
            });
        }

        private void BtnFindPhone_Click(object sender, EventArgs e)
        {
            try
            {
                if (_scrcpyWirelessBusy || _scrcpyRefreshing || _findPhoneBusy) return;
                if (!string.IsNullOrEmpty(_findPhoneActiveSerial))
                {
                    StopFindPhoneAsync(false);
                    return;
                }
                if (!IsScrcpyEnvReady())
                {
                    MessageBox.Show("未找到可用的 adb，请先点击“刷新设备”或“选择 scrcpy...”。",
                        "找手机", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    RefreshScrcpyAsync(false);
                    return;
                }
                ScrcpyDevice dev = GetSelectedScrcpyDevice();
                if (dev == null || !dev.IsAuthorized)
                {
                    MessageBox.Show("请先在下拉框选择一台已授权的手机（USB 或无线），再点击“找手机”。",
                        "找手机", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                StartFindPhoneAsync(dev);
            }
            catch (Exception ex)
            {
                SettingsStore.LogException("找手机异常", ex);
                MessageBox.Show("找手机异常：\n" + ex.Message, "找手机",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void StartFindPhoneAsync(ScrcpyDevice selected)
        {
            _findPhoneBusy = true;
            UpdateScrcpyActionButtons();
            SetScrcpyStatus("正在准备找手机（优先无线 ADB）...");
            SettingsStore.Log("找手机：准备在 " + selected + " 上启动（优先无线 ADB）");
            string configured = _settings.ScrcpyPath ?? "";
            ScrcpyEnvironment env = _scrcpyEnv;
            bool mirrorRunning = _scrcpyProcess != null && !_scrcpyProcess.HasExited;
            string runId = Guid.NewGuid().ToString("N");

            Task.Run(() =>
            {
                string targetSerial = null;
                string transport = null;
                string error = null;
                string fallback = null;
                string wirelessAddress = null;
                ScrcpyProbeResult probe = null;
                string displayName = string.IsNullOrWhiteSpace(selected.Model)
                    ? selected.Serial : selected.Model;
                bool ok = false;
                try
                {
                    if (env == null || !env.HasAdb)
                    {
                        error = "未找到可用的 adb.exe。";
                    }
                    else if (selected.IsWireless)
                    {
                        targetSerial = selected.Serial;
                        transport = "无线 ADB";
                    }
                    else
                    {
                        if (!mirrorRunning)
                        {
                            try
                            {
                                string wa, we;
                                bool wok = NativeWirelessService.PreparePreferred(env, selected.Serial,
                                    out wa, out we);
                                if (wok && !string.IsNullOrEmpty(wa))
                                {
                                    targetSerial = wa;
                                    transport = "无线 ADB";
                                    wirelessAddress = wa;
                                    try { probe = ScrcpyService.Probe(configured); }
                                    catch { }
                                }
                                else
                                {
                                    fallback = we ?? "无线连接失败";
                                }
                            }
                            catch (Exception ex)
                            {
                                fallback = ex.Message;
                            }
                        }
                        else
                        {
                            SettingsStore.Log("找手机：投屏正在运行，避免中断当前连接，直接使用 USB ADB");
                        }
                        if (string.IsNullOrEmpty(targetSerial))
                        {
                            targetSerial = selected.Serial;
                            transport = "USB ADB（无线未建立，已回退）";
                            if (!mirrorRunning)
                                SettingsStore.Log("找手机：无线自动连接失败，回退 USB：" + fallback);
                        }
                    }

                    if (!string.IsNullOrEmpty(targetSerial))
                    {
                        ok = FindPhoneService.Start(env, targetSerial, runId, out error);
                        if (ok && !string.IsNullOrEmpty(wirelessAddress))
                        {
                            try { probe = ScrcpyService.Probe(configured); }
                            catch { }
                        }
                    }
                }
                catch (Exception ex)
                {
                    ok = false;
                    error = ex.GetType().Name + " - " + ex.Message;
                }

                if (IsDisposed) return;
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        if (IsDisposed) return;
                        _findPhoneBusy = false;
                        if (ok)
                        {
                            _findPhoneActiveSerial = targetSerial;
                            _findPhoneActiveLabel = displayName;
                            _findPhoneRunId = runId;
                            if (_findPhoneStopTimer != null)
                            {
                                _findPhoneStopTimer.Stop();
                                _findPhoneStopTimer.Start();
                            }
                            StartFindPhoneStopWatcher(targetSerial, runId);
                            if (!string.IsNullOrEmpty(wirelessAddress))
                            {
                                _settings.ScrcpyWirelessAddress = wirelessAddress;
                                SettingsStore.Save(_settings);
                                if (probe != null)
                                    ApplyScrcpyProbe(probe, wirelessAddress);
                            }
                            UpdateScrcpyActionButtons();
                            SetScrcpyStatus("找手机已启动：" + displayName + "（" + transport
                                + "）；手机响铃、闪光灯闪烁并彩色闪屏；再次点击可停止，60 秒自动停止。");
                            SettingsStore.Log("找手机：已启动 " + displayName + "（" + targetSerial
                                + "，" + transport + "）");
                            ToastForm.ShowToast("找手机已启动",
                                displayName + " · " + transport + " · 60 秒后自动停止", null, 3200);
                        }
                        else
                        {
                            _findPhoneRunId = null;
                            SettingsStore.Log("找手机失败：" + error);
                            SetScrcpyStatus("找手机失败：" + error);
                            UpdateScrcpyActionButtons();
                            MessageBox.Show(
                                "找手机失败：\n" + error
                                + "\n\n请确认手机已授权调试；首次使用如提示安装，请在手机上允许通过 ADB 安装应用后重试。",
                                "找手机", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }
                    }));
                }
                catch
                {
                    _findPhoneBusy = false;
                }
            });
        }

        private void StopFindPhoneAsync(bool dueTimeout)
        {
            if (_findPhoneBusy) return;
            string serial = _findPhoneActiveSerial;
            if (string.IsNullOrEmpty(serial)) return;
            _findPhoneBusy = true;
            CancelFindPhoneWatcher();
            if (_findPhoneStopTimer != null) _findPhoneStopTimer.Stop();
            UpdateScrcpyActionButtons();
            SetScrcpyStatus(dueTimeout ? "找手机时间到，正在停止..." : "正在停止找手机...");
            ScrcpyEnvironment env = _scrcpyEnv;
            Task.Run(() =>
            {
                string error = null;
                bool ok = false;
                try
                {
                    ok = env != null && env.HasAdb && FindPhoneService.Stop(env, serial, out error);
                    if (!ok && string.IsNullOrEmpty(error))
                        error = "未找到可用的 adb.exe。";
                }
                catch (Exception ex)
                {
                    error = ex.GetType().Name + " - " + ex.Message;
                }
                if (IsDisposed) return;
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        if (IsDisposed) return;
                        _findPhoneBusy = false;
                        _findPhoneActiveSerial = null;
                        _findPhoneActiveLabel = null;
                        _findPhoneRunId = null;
                        if (_findPhoneStopTimer != null) _findPhoneStopTimer.Stop();
                        UpdateScrcpyActionButtons();
                        if (ok)
                        {
                            SetScrcpyStatus(dueTimeout ? "找手机时间到，已自动停止。" : "找手机已停止。");
                            SettingsStore.Log("找手机：已停止（" + (dueTimeout ? "超时" : "手动") + "）");
                        }
                        else
                        {
                            SettingsStore.Log("找手机：停止命令失败：" + error);
                            SetScrcpyStatus("停止找手机失败：" + error);
                            if (!dueTimeout)
                            {
                                MessageBox.Show(
                                    "停止找手机失败：\n" + error
                                    + "\n\n手机端仍会在 60 秒后自动停止，也可在手机上点按屏幕停止。",
                                    "找手机", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            }
                        }
                    }));
                }
                catch
                {
                    _findPhoneBusy = false;
                    _findPhoneActiveSerial = null;
                    _findPhoneActiveLabel = null;
                    _findPhoneRunId = null;
                }
            });
        }

        private void CancelFindPhoneWatcher()
        {
            _findPhoneWatchToken++;
            Process process = _findPhoneWatcherProcess;
            _findPhoneWatcherProcess = null;
            if (process == null) return;
            try { if (!process.HasExited) process.Kill(); } catch { }
            try { process.Dispose(); } catch { }
        }

        /// <summary>
        /// 监听手机端找手机组件的 logcat 停止事件（按本次启动的唯一 runId 过滤，不是状态轮询）。
        /// 用户在手机屏幕点按停止、手机端超时/点击按钮停止时，及时把电脑端按钮恢复为“找手机”。
        /// </summary>
        private void StartFindPhoneStopWatcher(string serial, string runId)
        {
            CancelFindPhoneWatcher();
            ScrcpyEnvironment env = _scrcpyEnv;
            if (env == null || !env.HasAdb || string.IsNullOrWhiteSpace(serial)
                || string.IsNullOrWhiteSpace(runId))
                return;
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = env.AdbPath,
                    Arguments = "-s " + ScrcpyService.QuoteAdbArg(serial)
                        + " logcat -T 200 -v brief -s BatteryCareFindPhone:I",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8,
                    WorkingDirectory = env.Directory
                };
                string oldPath = psi.EnvironmentVariables["PATH"]
                    ?? Environment.GetEnvironmentVariable("PATH") ?? "";
                if (!string.IsNullOrEmpty(env.Directory))
                    psi.EnvironmentVariables["PATH"] = env.Directory + ";" + oldPath;

                Process process = new Process { StartInfo = psi };
                int token = _findPhoneWatchToken;
                string marker = "find phone stopped run=" + runId;
                process.OutputDataReceived += (s, e) =>
                {
                    if (e == null || string.IsNullOrEmpty(e.Data)) return;
                    if (e.Data.IndexOf(marker, StringComparison.Ordinal) < 0) return;
                    string reason = "stopped";
                    int reasonIndex = e.Data.IndexOf("reason=", StringComparison.Ordinal);
                    if (reasonIndex >= 0)
                        reason = e.Data.Substring(reasonIndex + "reason=".Length).Trim();
                    try { if (!process.HasExited) process.Kill(); } catch { }
                    if (IsDisposed) return;
                    try
                    {
                        BeginInvoke(new Action(() =>
                        {
                            if (IsDisposed || token != _findPhoneWatchToken) return;
                            HandleFindPhoneStoppedOnPhone(serial, runId, reason);
                        }));
                    }
                    catch { }
                };
                process.Start();
                _findPhoneWatcherProcess = process;
                process.BeginOutputReadLine();
            }
            catch
            {
                // 监听失败时仍由 62 秒 PC 定时器兜底恢复按钮。
            }
        }

        private void HandleFindPhoneStoppedOnPhone(string serial, string runId, string reason)
        {
            if (IsDisposed || _findPhoneBusy) return;
            if (!string.Equals(_findPhoneActiveSerial, serial, StringComparison.OrdinalIgnoreCase))
                return;
            if (!string.Equals(_findPhoneRunId, runId, StringComparison.OrdinalIgnoreCase))
                return;

            CancelFindPhoneWatcher();
            _findPhoneActiveSerial = null;
            _findPhoneActiveLabel = null;
            _findPhoneRunId = null;
            if (_findPhoneStopTimer != null) _findPhoneStopTimer.Stop();
            UpdateScrcpyActionButtons();

            string how;
            string r = reason ?? "";
            if (string.Equals(r, "timeout", StringComparison.OrdinalIgnoreCase)) how = "60 秒自动停止";
            else if (string.Equals(r, "screen tap", StringComparison.OrdinalIgnoreCase)) how = "手机屏幕点按停止";
            else if (string.Equals(r, "stop button", StringComparison.OrdinalIgnoreCase)) how = "手机界面按钮停止";
            else if (r.IndexOf("activity stopped", StringComparison.OrdinalIgnoreCase) >= 0) how = "手机界面退出";
            else how = string.IsNullOrEmpty(r) ? "手机端停止" : r;
            SetScrcpyStatus("找手机已在手机端停止（" + how + "）。");
            SettingsStore.Log("找手机：手机端已停止（" + how + "，" + serial + "），已恢复按钮状态");
        }

        private void BeginWirelessOperation(string usbSerial, string manualAddress)
        {
            _scrcpyWirelessBusy = true;
            UpdateScrcpyActionButtons();
            string configured = _settings.ScrcpyPath ?? "";
            ScrcpyEnvironment env = _scrcpyEnv;
            bool autoDiscover = usbSerial == null && manualAddress == null;
            if (usbSerial != null)
            {
                SetScrcpyStatus("正在通过 USB 手机开启无线调试并连接...");
                SettingsStore.Log("无线投屏：使用 USB 设备 " + usbSerial + " 自动开启无线调试");
            }
            else if (manualAddress != null)
            {
                SetScrcpyStatus("正在连接无线设备 " + manualAddress + "...");
                SettingsStore.Log("无线投屏：连接指定地址 " + manualAddress);
            }
            else
            {
                SetScrcpyStatus("正在自动发现无线设备（同 Wi-Fi/热点，约几秒）...");
                SettingsStore.Log("无线投屏：开始自动发现无线设备（上次地址、热点网关、ARP 邻居、局域网 5555）");
            }

            Task.Run(() =>
            {
                string address = null;
                string error = null;
                bool ok = false;
                List<ScrcpyDevice> discovered = null;
                try
                {
                    if (usbSerial != null)
                    {
                        ok = NativeWirelessService.PreparePreferred(env, usbSerial, out address, out error);
                    }
                    else if (manualAddress != null)
                    {
                        ok = ScrcpyService.ConnectWireless(env, manualAddress, out address, out error);
                    }
                    else
                    {
                        ScrcpyProbeResult fresh = ScrcpyService.Probe(configured);
                        if (!string.IsNullOrEmpty(fresh.Error))
                        {
                            ok = false;
                            error = fresh.Error;
                        }
                        else
                        {
                            env = fresh.Environment;
                            ScrcpyDevice freshWireless = null;
                            ScrcpyDevice freshUsb = null;
                            bool hasUnauthorizedUsb = false;
                            foreach (ScrcpyDevice d in fresh.Devices)
                            {
                                if (d.IsAuthorized)
                                {
                                    if (d.IsWireless)
                                    {
                                        if (freshWireless == null) freshWireless = d;
                                    }
                                    else if (freshUsb == null)
                                    {
                                        freshUsb = d;
                                    }
                                }
                                else if (!d.IsWireless
                                    && string.Equals(d.State, "unauthorized", StringComparison.OrdinalIgnoreCase))
                                {
                                    hasUnauthorizedUsb = true;
                                }
                            }

                            if (freshWireless != null)
                            {
                                address = freshWireless.Serial;
                                ok = true;
                            }
                            else if (freshUsb != null)
                            {
                                ok = NativeWirelessService.PreparePreferred(env, freshUsb.Serial, out address, out error);
                            }
                            else
                            {
                                WirelessDiscoveryResult discovery = ScrcpyService.DiscoverWireless(env,
                                    _settings != null ? _settings.ScrcpyWirelessAddress : null);
                                if (discovery.Devices.Count == 1)
                                {
                                    ok = ScrcpyService.ConnectWireless(env, discovery.Devices[0].Serial,
                                        out address, out error);
                                }
                                else if (discovery.Devices.Count > 1)
                                {
                                    discovered = discovery.Devices;
                                    ok = false;
                                }
                                else
                                {
                                    ok = false;
                                    if (discovery.UnauthorizedDevices != null
                                        && discovery.UnauthorizedDevices.Count > 0)
                                    {
                                        error = "发现未授权无线设备（"
                                            + discovery.UnauthorizedDevices[0].Serial
                                            + "），请在手机上点“允许调试”后重试。";
                                    }
                                    else
                                    {
                                        error = hasUnauthorizedUsb
                                            ? "检测到 USB 手机但尚未授权调试，请先在手机上点“允许 USB 调试”，或开启 TCP/IP 5555 无线调试后再试。"
                                            : (discovery.Error ?? "未自动发现无线设备。");
                                    }
                                }
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    ok = false;
                    error = ex.GetType().Name + " - " + ex.Message;
                }
                ScrcpyProbeResult probe = null;
                if (ok)
                {
                    try { probe = ScrcpyService.Probe(configured); }
                    catch { }
                }
                if (IsDisposed) return;
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        if (IsDisposed) return;
                        _scrcpyWirelessBusy = false;
                        if (discovered != null && discovered.Count > 1)
                        {
                            UpdateScrcpyActionButtons();
                            SetScrcpyStatus("自动发现 " + discovered.Count + " 台无线设备，请选择要投屏的手机。");
                            ScrcpyDevice chosen = PromptWirelessDiscoveredDevice(discovered);
                            if (chosen == null)
                            {
                                SetScrcpyStatus("已取消无线投屏。");
                                return;
                            }
                            BeginWirelessOperation(null, chosen.Serial);
                            return;
                        }
                        if (!ok)
                        {
                            SettingsStore.Log("无线投屏失败：" + error);
                            SetScrcpyStatus("无线连接失败：" + error);
                            UpdateScrcpyActionButtons();
                            if (autoDiscover)
                            {
                                string manual = PromptWirelessAddress(error);
                                if (!string.IsNullOrEmpty(manual))
                                    BeginWirelessOperation(null, manual);
                                return;
                            }
                            MessageBox.Show(
                                "无线投屏连接失败：\n" + error
                                + "\n\n请确认手机与电脑处于同一 Wi-Fi/局域网，且路由器未开启客户端隔离；首次使用请保持 USB 连接。",
                                "无线投屏", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            return;
                        }

                        SettingsStore.Log("无线投屏：已连接 " + address);
                        _settings.ScrcpyWirelessAddress = address;
                        SettingsStore.Save(_settings);
                        if (probe != null)
                            ApplyScrcpyProbe(probe, address);
                        else
                            UpdateScrcpyActionButtons();
                        ScrcpyDevice wireless = GetSelectedScrcpyDevice();
                        if (wireless == null || !wireless.IsAuthorized
                            || !string.Equals(wireless.Serial, address, StringComparison.OrdinalIgnoreCase))
                        {
                            wireless = new ScrcpyDevice { Serial = address, State = "device", Model = "Android 设备" };
                            _scrcpyDevices.Add(wireless);
                            _cmbScrcpyDevice.Items.Add(wireless);
                            _cmbScrcpyDevice.SelectedItem = wireless;
                        }
                        UpdateScrcpyActionButtons();
                        StartScrcpyMirror(wireless);
                    }));
                }
                catch
                {
                    _scrcpyWirelessBusy = false;
                }
            });
        }

        private void EnsureTaskAsync(bool userInitiated)
        {
            bool enabled = _settings.AutoStart;
            string exe = Application.ExecutablePath;
            Task.Run(() =>
            {
                TaskScheduler.Result result;
                try { result = TaskScheduler.Ensure(enabled, exe); }
                catch (Exception ex)
                {
                    SettingsStore.LogException("计划任务操作异常", ex);
                    result = new TaskScheduler.Result { ExitCode = -1, Output = ex.Message };
                }

                if (IsDisposed) return;
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        if (result.ExitCode == 0)
                        {
                            _lblHint.Text = enabled
                                ? "已启用开机自动恢复；卸载电脑管家后仍会生效。"
                                : "已关闭开机自动恢复。";
                        }
                        else
                        {
                            _lblHint.Text = "计划任务操作失败，详见日志。";
                            SettingsStore.Log("计划任务操作失败：" + result.Output);
                            if (userInitiated)
                                MessageBox.Show("创建/删除计划任务失败：\n" + result.Output, "计划任务", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }
                    }));
                }
                catch { }
            });
        }

        private void BtnApply_Click(object sender, EventArgs e)
        {
            ApplyCurrent(false);
        }

        private void BtnFull_Click(object sender, EventArgs e)
        {
            ApplyFull();
        }

        private void BtnRefresh_Click(object sender, EventArgs e)
        {
            RefreshBatteryAsync(true);
            RefreshThresholdAsync();
        }

        private void BtnDiagnose_Click(object sender, EventArgs e)
        {
            try
            {
                Cursor.Current = Cursors.WaitCursor;
                int code = Diagnostics.Run(false);
                RefreshBatteryAsync(true);
                RefreshThresholdAsync();
                if (code != 0)
                    _lblApplyStatus.Text = "诊断发现问题，详见日志。";
            }
            finally
            {
                Cursor.Current = Cursors.Default;
            }
        }

        private void ApplyFull()
        {
            if (_rdoTravel.Checked)
            {
                ApplyCurrent(false);
                return;
            }
            _rdoTravel.Checked = true;
            ApplyCurrent(false);
        }

        private void ApplyCurrent(bool quietSuccess)
        {
            if (IsDisposed) return;
            Threshold threshold;
            if (quietSuccess)
            {
                threshold = _settings.GetThreshold();
            }
            else
            {
                Threshold fromUi = GetThresholdFromUi();
                if (fromUi.Start >= fromUi.Stop)
                {
                    MessageBox.Show("起充阈值必须小于停充阈值。", "阈值无效", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                threshold = fromUi;
            }

            if (threshold.Start < 0 || threshold.Stop > 100 || threshold.Start > 95 || threshold.Stop < 40)
            {
                string msg = "阈值范围无效。起充范围 0-95，停充范围 40-100，且起充必须小于停充。";
                SettingsStore.Log("拒绝应用：" + msg + "（" + threshold + "）");
                if (!quietSuccess)
                    MessageBox.Show(msg, "阈值无效", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!quietSuccess && _lastSnapshot != null && _lastSnapshot.PowerOnline && _lastSnapshot.Percent > threshold.Stop + 1)
            {
                DialogResult r = MessageBox.Show(
                    "当前电量 " + _lastSnapshot.Percent + "% 高于停充上限 " + threshold.Stop + "%。\n" +
                    "应用后会立即暂停充电（电量不会自动下降），是否继续？",
                    "确认修改", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (r != DialogResult.Yes) return;
            }

            _btnApply.Enabled = false;
            _btnFull.Enabled = false;
            _btnRefresh.Enabled = false;
            Cursor.Current = Cursors.WaitCursor;
            try
            {
                ChargeControl.Set(threshold.Start, threshold.Stop);
                Threshold actual = ChargeControl.Read();
                _lastThresholds = actual;
                _settings.Mode = _rdoCustom.Checked ? ChargeMode.Custom : (_rdoHouse.Checked ? ChargeMode.House : (_rdoWork.Checked ? ChargeMode.Work : ChargeMode.Travel));
                if (_settings.Mode == ChargeMode.Custom)
                {
                    _settings.CustomStart = threshold.Start;
                    _settings.CustomStop = threshold.Stop;
                }
                _settings.LastAppliedUtc = DateTime.UtcNow;
                SettingsStore.Save(_settings);
                SettingsStore.Log("应用充电上限成功：请求 " + threshold + "，实际 " + actual);

                UpdateThresholdUi(actual);
                _lblApplyStatus.Text = "已应用 · " + DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
                if (!quietSuccess)
                {
                    ToastForm.ShowToast("充电上限已应用",
                        "当前设置：" + actual + "。" + (actual.Stop < 100 ? "达到上限后会暂停充电。" : "将充满至 100%。"),
                        ShowFromTray);
                }
            }
            catch (Exception ex)
            {
                SettingsStore.LogException("应用充电上限失败（请求 " + threshold + "）", ex);
                if (!quietSuccess)
                    MessageBox.Show("应用失败：\n" + ex.Message + "\n\n请查看日志：" + AppPaths.LogFile, "应用失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                else if (_settings.Notifications)
                    ToastForm.ShowToast("自动恢复失败", "无法写回充电上限，请打开程序查看日志。", ShowFromTray);
            }
            finally
            {
                _btnApply.Enabled = true;
                _btnFull.Enabled = true;
                _btnRefresh.Enabled = true;
                Cursor.Current = Cursors.Default;
            }
        }

        private Threshold GetThresholdFromUi()
        {
            if (_rdoHouse.Checked) return AppSettings.Preset(ChargeMode.House);
            if (_rdoWork.Checked) return AppSettings.Preset(ChargeMode.Work);
            if (_rdoTravel.Checked) return AppSettings.Preset(ChargeMode.Travel);
            return new Threshold(_trackStart.Value, _trackStop.Value);
        }

        private void RefreshThresholdAsync()
        {
            if (_thresholdRefreshing) return;
            _thresholdRefreshing = true;
            Task.Run(() =>
            {
                Threshold? threshold = null;
                string error = null;
                try { threshold = ChargeControl.Read(); }
                catch (Exception ex) { error = ex.Message; }
                if (IsDisposed) return;
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        _thresholdRefreshing = false;
                        if (threshold.HasValue)
                        {
                            _lastThresholds = threshold;
                            UpdateThresholdUi(threshold.Value);
                            SettingsStore.Log("读取当前阈值：" + threshold.Value);
                        }
                        else
                        {
                            _lastThresholds = null;
                            _lblCurrent.Text = "当前实际：未读取到（可点击“接口诊断”查看原因）";
                            if (!string.IsNullOrWhiteSpace(error))
                                SettingsStore.Log("读取当前阈值失败：" + error);
                        }
                    }));
                }
                catch { }
            });
        }

        private void UpdateThresholdUi(Threshold threshold)
        {
            Threshold configured = _settings.GetThreshold();
            string suffix = threshold.Start == configured.Start && threshold.Stop == configured.Stop ? "（与设置一致）" : "（与设置不同）";
            _lblCurrent.Text = "当前实际：" + threshold + suffix;
        }

        private void RefreshBatteryAsync(bool includeHealth)
        {
            if (_refreshing) return;
            _refreshing = true;
            if (includeHealth) _nextHealthRefresh = DateTime.Now.AddMinutes(5);
            Task.Run(() =>
            {
                BatterySnapshot snapshot = null;
                Exception error = null;
                try { snapshot = BatteryInfo.Read(includeHealth); }
                catch (Exception ex) { error = ex; }
                if (IsDisposed) return;
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        _refreshing = false;
                        if (snapshot == null)
                        {
                            _lblStatus.Text = "读取电池信息失败";
                            if (error != null) SettingsStore.LogException("读取电池信息失败", error);
                            return;
                        }
                        _lastSnapshot = snapshot;
                        UpdateBatteryUi(snapshot);
                        if (includeHealth) UpdateHealthUi(snapshot);
                        EvaluateNotifications(snapshot);
                    }));
                }
                catch { }
            });
        }

        private void UpdateBatteryUi(BatterySnapshot b)
        {
            _lblPercent.Text = b.Percent + "%";
            _bar.Value = b.Percent;
            _bar.Invalidate();
            _lblStatus.Text = b.StatusText;
            if (b.PowerOnline && b.Charging) _lblStatus.ForeColor = _green;
            else if (b.PowerOnline) _lblStatus.ForeColor = _orange;
            else _lblStatus.ForeColor = _textPrimary;

            if (b.FullChargeCapacity > 0)
                _lblRemain.Text = "剩余 " + (b.RemainingCapacity / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) +
                                  " Wh / 满充 " + (b.FullChargeCapacity / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " Wh";
            else if (b.RemainingCapacity > 0)
                _lblRemain.Text = "剩余 " + (b.RemainingCapacity / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " Wh";
            else
                _lblRemain.Text = "容量信息不可用";

            string power = b.PowerOnline ? "已接通电源" : "电池供电";
            if (b.Voltage > 0) power += " · " + (b.Voltage / 1000.0).ToString("0.00", CultureInfo.InvariantCulture) + " V";
            if (b.Charging && b.ChargeRate > 0) power += " · 充电 " + b.ChargeRate + " mW";
            else if (!b.Charging && b.DischargeRate > 0) power += " · 放电 " + b.DischargeRate + " mW";
            _lblPower.Text = power;

            string device = b.Name ?? "未知电池";
            if (!string.IsNullOrWhiteSpace(b.Manufacturer)) device += " · " + b.Manufacturer;
            _lblDevice.Text = device;
        }

        private void UpdateHealthUi(BatterySnapshot b)
        {
            _lblDesign.Text = b.DesignCapacity > 0
                ? (b.DesignCapacity / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " Wh"
                : "N/A";
            _lblFull.Text = b.FullChargeCapacity > 0
                ? (b.FullChargeCapacity / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " Wh"
                : "N/A";
            _lblCycles.Text = b.CycleCount >= 0 ? b.CycleCount.ToString(CultureInfo.InvariantCulture) : "N/A";
            if (b.HealthPercent > 0)
            {
                _lblHealth.Text = b.HealthPercent.ToString("0.0", CultureInfo.InvariantCulture) + "%";
                _lblHealth.ForeColor = b.HealthPercent >= 90 ? _green : (b.HealthPercent >= 80 ? _orange : _red);
                _lblHealthState.Text = b.HealthPercent >= 90
                    ? "电池健康良好，继续保持避免长期满电和高温。"
                    : (b.HealthPercent >= 80 ? "电池健康一般，建议保持 20%-80% 区间并减少高温充电。" : "电池损耗较明显，建议尽快做一次完整充放电校准并考虑更换。");
            }
            else
            {
                _lblHealth.Text = "N/A";
                _lblHealth.ForeColor = _textPrimary;
                _lblHealthState.Text = "无法读取设计容量；可点击“接口诊断”查看电池报告数据。";
            }
        }

        private void EvaluateNotifications(BatterySnapshot b)
        {
            if (!_settings.Notifications) return;
            if (!_initializedNotifications)
            {
                _prevSnapshot = b;
                _initializedNotifications = true;
                return;
            }

            BatterySnapshot prev = _prevSnapshot;
            if (prev == null)
            {
                _prevSnapshot = b;
                return;
            }

            int stop = _lastThresholds.HasValue ? _lastThresholds.Value.Stop : _settings.GetThreshold().Stop;

            if (!prev.PowerOnline && b.PowerOnline)
            {
                ShowToastOnce("ac-on", "已接通电源", "当前电量 " + b.Percent + "%" + (stop < 100 ? "，充电上限 " + stop + "%。" : "，将充电至 100%。"));
            }
            else if (prev.PowerOnline && !b.PowerOnline)
            {
                ShowToastOnce("ac-off", "已切换为电池供电", "当前电量 " + b.Percent + "%。");
            }

            if (b.PowerOnline && !prev.Charging && b.Charging)
            {
                ShowToastOnce("charge-start", "开始充电", "当前 " + b.Percent + "%" + (stop < 100 ? "，目标上限 " + stop + "%。" : "，目标 100%。"));
            }
            else if (b.PowerOnline && prev.Charging && !b.Charging)
            {
                if (b.Percent >= 99)
                    ShowToastOnce("full", "电池已充满", "当前 100%，可以拔掉电源了。");
                else if (stop < 100 && b.Percent >= stop - 2)
                    ShowToastOnce("limit", "已按上限暂停充电", "电量保持在 " + stop + "% 以下，有助于延长电池寿命。");
                else
                    ShowToastOnce("charge-stop", "已暂停充电", "当前电量 " + b.Percent + "%。");
            }

            _prevSnapshot = b;
        }

        private void ShowToastOnce(string key, string title, string message)
        {
            DateTime last;
            if (_lastToasts.TryGetValue(key, out last) && (DateTime.Now - last).TotalMinutes < 5)
                return;
            _lastToasts[key] = DateTime.Now;
            try { ToastForm.ShowToast(title, message, ShowFromTray); }
            catch { }
        }

        private void ShowFromTray()
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action(ShowFromTray)); } catch { }
                return;
            }
            Show();
            Opacity = 1;
            ShowInTaskbar = true;
            WindowState = FormWindowState.Normal;
            Activate();
            BringToFront();
            RefreshBatteryAsync(true);
            RefreshThresholdAsync();
            RefreshScrcpyAsync(false);
        }

        private void UpdateTrayAutoStartCheck()
        {
            if (_menuAutoStart != null)
                _menuAutoStart.Checked = _settings != null && _settings.AutoStart;
        }

        private void ExitApplication()
        {
            _reallyExit = true;
            Close();
        }

        /// <summary>
        /// 内部滚动容器：点击按钮时控件启停/焦点变化会触发 WinForms 自动
        /// ScrollControlIntoView，把内容滚回上方；这里保持用户当前滚动位置不变。
        /// 用户滚轮/拖动右侧滚动条仍由系统正常处理。
        /// </summary>
        private sealed class StableScrollPanel : Panel
        {
            protected override Point ScrollToControl(Control activeControl)
            {
                return DisplayRectangle.Location;
            }
        }

        private sealed class BatteryBar : Panel
        {
            private int _value;

            public int Value
            {
                get { return _value; }
                set
                {
                    int v = value;
                    if (v < 0) v = 0;
                    if (v > 100) v = 100;
                    if (_value == v) return;
                    _value = v;
                    Invalidate();
                }
            }

            public BatteryBar()
            {
                DoubleBuffered = true;
                BackColor = Color.Transparent;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var rect = new Rectangle(0, 2, Width - 1, Height - 5);
                using (var path = RoundedRect(rect, Height / 2))
                {
                    using (var back = new SolidBrush(Color.FromArgb(232, 237, 243)))
                        g.FillPath(back, path);
                    int fillWidth = (int)Math.Round((rect.Width - 4) * (_value / 100.0));
                    if (fillWidth > 0)
                    {
                        var fillRect = new Rectangle(rect.X + 2, rect.Y + 2, fillWidth, rect.Height - 4);
                        using (var fillPath = RoundedRect(fillRect, Math.Max(2, (rect.Height - 4) / 2)))
                        using (var brush = new SolidBrush(_value >= 40 ? Color.FromArgb(38, 180, 113) : Color.FromArgb(230, 150, 40)))
                            g.FillPath(brush, fillPath);
                    }
                }
            }

            private static GraphicsPath RoundedRect(Rectangle rect, int radius)
            {
                var path = new GraphicsPath();
                int d = Math.Max(2, radius * 2);
                if (d > rect.Height) d = rect.Height;
                path.AddArc(rect.X, rect.Y, d, d, 180, 90);
                path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
                path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
                path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
                path.CloseFigure();
                return path;
            }
        }
    }
}
