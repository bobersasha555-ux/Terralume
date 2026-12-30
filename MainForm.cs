using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace TerraLume
{
    internal sealed class RoundedPanel : Panel
    {
        private bool _focused;
        public int Radius = 18;
        public Color FillNormal = Color.FromArgb(241, 243, 244);
        public Color FillFocused = Color.White;
        public Color FocusBorder = Color.FromArgb(15, 118, 110);

        public bool IsInputFocused
        {
            get { return _focused; }
            set { _focused = value; Invalidate(); }
        }

        public RoundedPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.White;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);

            Rectangle rect = new Rectangle(1, 1, Width - 3, Height - 3);
            int d = Math.Max(2, Radius * 2);
            using (GraphicsPath path = new GraphicsPath())
            {
                path.AddArc(rect.Left, rect.Top, d, d, 180, 90);
                path.AddArc(rect.Right - d, rect.Top, d, d, 270, 90);
                path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
                path.AddArc(rect.Left, rect.Bottom - d, d, d, 90, 90);
                path.CloseFigure();

                Color fill = _focused ? FillFocused : FillNormal;
                using (SolidBrush br = new SolidBrush(fill))
                    g.FillPath(br, path);

                if (_focused)
                {
                    using (Pen pen = new Pen(FocusBorder, 1.6f))
                        g.DrawPath(pen, path);
                }
            }
        }
    }

    internal sealed class BrowserTab
    {
        public WebView2 View;
        public bool Ready;
        public string LogicalUrl = "terralume://newtab";
        public string PendingUrl = "";
        public string Title = "Новая вкладка";
        public bool Loading;
        public int SearchSeq;
        public int ActiveSearchSeq;
        public readonly Stack<string> BackStack = new Stack<string>();
        public readonly Stack<string> ForwardStack = new Stack<string>();
        public bool IsNavigatingHistory;
        public int BlockedAds;
        public string YtAdBlockScriptId = "";
        public bool ReaderActive;
        public bool Translated;
        public string TranslatedLang = "";
    }

    internal sealed class MainForm : Form
    {
        private const string AppName = "TerraLume";
        private const string NewTabUrl = "terralume://newtab";
        private const string HomeUrl = "terralume://home";
        private const string SettingsUrl = "terralume://settings";
        private const string HistoryUrl = "terralume://history";
        private const string AiUrl = "terralume://ai";

        // Native Win32 helpers for frameless Chrome-style window with shadow, rounded corners & edge resize
        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();
        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, [MarshalAs(UnmanagedType.LPWStr)] string lParam);
        private const int EM_SETCUEBANNER = 0x1501;
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
        [DllImport("dwmapi.dll")]
        private static extern int DwmExtendFrameIntoClientArea(IntPtr hWnd, ref MARGINS pMarInset);

        [StructLayout(LayoutKind.Sequential)]
        private struct MARGINS { public int Left, Right, Top, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct NCCALCSIZE_PARAMS { public RECT rgrc0, rgrc1, rgrc2; public IntPtr lppos; }

        private const int WM_NCLBUTTONDOWN = 0xA1;
        private const int WM_NCCALCSIZE = 0x83;
        private const int WM_NCHITTEST = 0x84;
        private const int HTCAPTION = 2;
        private const int HTLEFT = 10;
        private const int HTRIGHT = 11;
        private const int HTTOP = 12;
        private const int HTTOPLEFT = 13;
        private const int HTTOPRIGHT = 14;
        private const int HTBOTTOM = 15;
        private const int HTBOTTOMLEFT = 16;
        private const int HTBOTTOMRIGHT = 17;
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWCP_ROUND = 2;
        private const int ResizeBorder = 6;

        private static readonly Regex HostRe = new Regex(
            @"^(?:localhost|(?:[a-z0-9-]+\.)+[a-z]{2,}|(?:\d{1,3}\.){3}\d{1,3})(?::\d{1,5})?(?:[/?#].*)?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private readonly TabStrip _tabStrip;
        private readonly PinnedBar _pinnedBar;
        private readonly List<PinnedItem> _pinnedItems;
        private readonly Panel _searchRow;
        private readonly Button _backBtn;
        private readonly Button _fwdBtn;
        private readonly Button _reloadBtn;
        private readonly Button _menuBtn;
        private readonly RoundedPanel _addrWrap;
        private readonly TextBox _addressBar;
        private readonly Panel _loadBarBg;
        private readonly Panel _loadBarFill;
        private readonly Panel _contentHost;
        private readonly AiRail _aiRail;
        private readonly AiSidePanel _aiPanel;
        private readonly VpnSidePanel _vpnPanel;
        private readonly LocalProxyBridge _proxyBridge;
        private readonly Panel _aiSplitter;
        private bool _aiDragging;
        private int _aiDragStartX;
        private int _aiDragStartW;
        private readonly ContextMenuStrip _menu;
        private readonly PictureBox _avatarBtn;
        private readonly Label _avatarEmailLbl;
        private readonly PictureBox _vpnBtn;
        private readonly VpnPopover _vpnPopover;
        private bool _vpnHover;
        private readonly PictureBox _antivirusBtn;
        private readonly AntivirusPopover _antivirusPopover;
        private readonly AntivirusAlertToast _avToast;
        private readonly System.Windows.Forms.Timer _avPulseTimer;
        private float _avPulsePhase;
        private bool _antivirusHover;
        private readonly PictureBox _adblockBtn;
        private readonly AdBlockPopover _adblockPopover;
        private bool _adblockHover;
        private readonly PictureBox _readerBtn;
        private bool _readerHover;
        private int _totalBlockedAds;
        private int _adBlockUiPending;
        private readonly PictureBox _downloadsBtn;
        private readonly DownloadsPopover _downloadsPopover;
        private bool _downloadsHover;
        private bool _downloadsDot;
        private readonly PictureBox _passwordsBtn;
        private readonly PasswordsPopover _passwordsPopover;
        private bool _passwordsHover;
        private readonly PictureBox _translateBtn;
        private readonly TranslatePopover _translatePopover;
        private bool _translateHover;
        private readonly System.Windows.Forms.Timer _iconAnimTimer;
        private float _abScale = 1f, _rdScale = 1f, _vpnScale = 1f, _avSecScale = 1f, _trScale = 1f, _dlScale = 1f, _pwScale = 1f, _avScale = 1f;
        private bool _avatarHover;
        private DateTime _lastChatTouchUtc = DateTime.MinValue;
        private readonly ProfilePopover _profilePopover;
        private UserProfile _profile;
        private byte[] _pendingRegAvatarBytes;
        private UserProfile _pendingMergedProfile;
        private string _pendingRegLogin = "";
        private string _pendingRegEmail = "";
        private string _pendingRegPass = "";
        private string _pendingRegPass2 = "";
        private string _pendingAuthFlow = "register";
        private UserProfile _pendingLoginProf;
        private WebView2 _welcomeView;
        private bool _welcomeReady;
        private bool _showingWelcome;

        private readonly List<BrowserTab> _tabs = new List<BrowserTab>();
        private WebView2 _homeView;
        private bool _homeReady;
        private bool _showingHome;
        private readonly AppSettings _cfg;
        private readonly SuggestionPopup _suggestPopup;
        private readonly Timer _suggestTimer;
        private readonly Timer _chatPollTimer;
        private readonly Timer _mediaTimer;
        private BrowserTab _mediaTab;
        private MiniPlayerBar _miniPlayer;
        private bool _miniPlayerWasVis;
        private bool _bgMusicPausedByBar;
        private WebView2 _customAudioView;
        private bool _customAudioReady;
        private bool _customAudioInitializing;
        private Action _pendingCustomAudioAction;
        private int _customAudioPlaySeq;
        private string _customAudioLoadedId = "";
        private double _customAudioCur;
        private double _customAudioDur;
        private BrowserTab _stageDockedTab;
        private bool _mediaDismissed;
        private bool _mediaPollBusy;
        private bool _mediaIsVideo;
        private bool _plStageCollapsed;
        private bool _stageVisibleFromHome;
        private bool _stageOverlayBlocked;
        private bool _stageHasNormRect;
        private double _stageNormX;
        private double _stageNormY;
        private double _stageNormW;
        private double _stageNormH;
        private Rectangle _stageLastBounds;
        private Panel _stageHdr;
        private Label _stageHdrLbl;
        private Button _stagePipBtn;
        private Button _stageTogBtn;
        private bool _stageHdrDragging;
        private bool _stageHdrMoved;
        private Point _stageHdrDragStartScreen;
        private Point _stageHdrStartLoc;
        private bool _stageFreeActive;
        private Timer _stageSnapAnimTimer;
        private readonly System.Diagnostics.Stopwatch _stageSnapSw = new System.Diagnostics.Stopwatch();
        private Point _stageSnapFrom;
        private Point _stageSnapTo;
        private string _stageSnapCorner = "center";
        private string _stageSiteLabel = "Видео";
        private string _stageLastHotCorner = "";
        private int _stageHdrH = 30;
        private readonly NotifyIcon _trayIcon;
        private long _lastNotifiedMsgId;
        private readonly Dictionary<string, string> _pendingJpgSaves = new Dictionary<string, string>();
        private readonly object _pendingJpgLock = new object();
        private bool _chatPollSeeded;
        private bool _chatPollBusy;
        private string _lastNotifyPeer = "";
        private bool _chatSoundEnabled = true;
        private int _chatUnreadCount;
        private int _suggestSeq;
        private int _homeSuggestSeq;
        private bool _suppressSuggest;
        private bool _userEditingAddress;
        private CoreWebView2Environment _env;
        private readonly string _startArg;
        private bool _closing;
        private bool _isFullscreen;
        private bool _isVideoFullscreen;
        private bool _preVidFsWasF11;
        private FormWindowState _preVidFsWindowState = FormWindowState.Normal;
        private Rectangle _preVidFsBounds;
        private bool _preVidFsTabStripVis = true;
        private bool _preVidFsSearchRowVis = true;
        private bool _preVidFsPinnedBarVis = true;
        private bool _preVidFsLoadBarVis = true;
        private bool _preVidFsAiRailVis = true;
        private bool _preVidFsAiPanelVis;
        private bool _preVidFsAiSplitterVis;
        private bool _preVidFsVpnPanelVis;
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
        [DllImport("user32.dll")]
        private static extern IntPtr BeginDeferWindowPos(int nNumWindows);
        [DllImport("user32.dll")]
        private static extern IntPtr DeferWindowPos(IntPtr hWinPosInfo, IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);
        [DllImport("user32.dll")]
        private static extern bool EndDeferWindowPos(IntPtr hWinPosInfo);
        private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);
        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);
        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();
        private const int WH_KEYBOARD_LL = 13;
        private const int WM_KEYDOWN_LL = 0x0100;
        private const int WM_SYSKEYDOWN_LL = 0x0104;
        private IntPtr _kbHookId = IntPtr.Zero;
        private LowLevelKeyboardProc _kbHookProc;
        private volatile bool _recordingBind;
        private int _lastHookTick;
        private static readonly int[] ZoomSteps = new int[] { 50, 67, 75, 80, 90, 100, 110, 125, 150, 175, 200, 250, 300 };
        private Form _zoomPopup;
        private Label _zoomPopupLbl;
        private System.Windows.Forms.Timer _zoomPopupTimer;
        private int _lastHookVk;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOZORDER = 0x0004;

        private FormWindowState _preFsWindowState = FormWindowState.Normal;
        private Rectangle _preFsBounds;
        private Timer _openAnimTimer;
        private readonly System.Diagnostics.Stopwatch _openAnimSw = new System.Diagnostics.Stopwatch();
        private double _openAnimStartOp;
        private int _openAnimDurationMs = 300;
        private int _openAnimTargetX;
        private int _openAnimTargetY;
        private int _openAnimLiftPx;
        private bool _didInitialShowAnim;
        private readonly bool _startBackground;

        public MainForm(string startArg)
        {
            _startBackground = string.Equals((startArg ?? "").Trim(), "--background", StringComparison.OrdinalIgnoreCase);
            _startArg = _startBackground ? null : startArg;
            _cfg = AppSettings.Load();
            Text = "Новая вкладка — " + AppName;
            BackColor = _cfg.IsDark ? Color.FromArgb(28, 29, 32) : Color.FromArgb(248, 250, 252);
            Size = new Size(1220, 790);
            MinimumSize = new Size(480, 360);
            StartPosition = FormStartPosition.CenterScreen;
            Opacity = 0.0;
            if (_startBackground) ShowInTaskbar = false;
            KeyPreview = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            // Вкладки (совмещены с кнопками управления окном — без отдельной панели заголовка)
            _tabStrip = new TabStrip();
            _tabStrip.Dock = DockStyle.Top;
            _tabStrip.TabSelected += SelectTab;
            _tabStrip.TabCloseRequested += CloseTab;
            _tabStrip.TabMuteToggleRequested += ToggleTabMute;
            _tabStrip.TabRightClicked += OnTabRightClicked;
            _tabStrip.TabMoved += OnTabMoved;
            _tabStrip.NewTabRequested += delegate { if (_cfg.AllowNewTabs) AddTab(NewTabUrl, true); };
            _tabStrip.SetShowNewTabButton(_cfg.AllowNewTabs);
            _tabStrip.SetLogoImage(CreateBrandIconBitmap(64));
            _tabStrip.HomeLogoClicked += delegate
            {
                ShowHome();
            };
            _tabStrip.WindowMinimizeRequested += delegate { WindowState = FormWindowState.Minimized; };
            _tabStrip.WindowMaximizeRequested += ToggleMaximize;
            _tabStrip.WindowCloseRequested += delegate { Close(); };
            _tabStrip.EmptySpaceDragRequested += delegate
            {
                ReleaseCapture();
                SendMessage(Handle, WM_NCLBUTTONDOWN, HTCAPTION, 0);
            };
            _tabStrip.EmptySpaceDoubleClickRequested += ToggleMaximize;

            // Одна поисковая строка
            _searchRow = new Panel();
            _searchRow.Dock = DockStyle.Top;
            _searchRow.Height = 56;
            _searchRow.BackColor = Color.White;
            _searchRow.Paint += delegate (object s, PaintEventArgs e)
            {
                Color lineCol = _cfg.IsDark ? Color.FromArgb(60, 64, 67) : Color.FromArgb(229, 231, 235);
                using (Pen p = new Pen(lineCol, 1))
                    e.Graphics.DrawLine(p, 0, _searchRow.Height - 1, _searchRow.Width, _searchRow.Height - 1);
            };

            _backBtn = MakeNavButton("←", "Назад (Alt+←)");
            _backBtn.Location = new Point(10, 10);
            _backBtn.Click += delegate { if (!_showingHome) GoBackTab(CurrentTab()); };

            _fwdBtn = MakeNavButton("→", "Вперёд (Alt+→)");
            _fwdBtn.Location = new Point(44, 10);
            _fwdBtn.Click += delegate { if (!_showingHome) GoForwardTab(CurrentTab()); };

            _reloadBtn = MakeNavButton("↻", "Обновить (Ctrl+R)");
            _reloadBtn.Location = new Point(78, 10);
            _reloadBtn.Click += delegate
            {
                if (_showingHome)
                {
                    RefreshHomeContent();
                    return;
                }
                ReloadTab(CurrentTab());
            };

            _menuBtn = MakeNavButton("⋮", "Меню");
            _menuBtn.Font = new Font("Segoe UI", 14f, FontStyle.Bold);
            _menuBtn.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            _menuBtn.Location = new Point(_searchRow.Width - 42, 10);
            _menuBtn.Click += ShowMenu;

            // Аватарка профиля по центру верхней панели (показывается на Главной и Новой вкладке)
            _avatarBtn = new PictureBox();
            _avatarBtn.Size = new Size(44, 44);
            _avatarBtn.Cursor = Cursors.Hand;
            _avatarBtn.Visible = false;
            _avatarBtn.Location = new Point((_searchRow.Width - 44) / 2, 0);
            _avatarBtn.MouseEnter += delegate { _avatarHover = true; StartIconAnim(); };
            _avatarBtn.MouseLeave += delegate { _avatarHover = false; StartIconAnim(); };
            _avatarBtn.Paint += PaintAvatarIcon;
            _avatarBtn.Click += ShowProfileMenu;

            _avatarEmailLbl = new Label();
            _avatarEmailLbl.AutoSize = false;
            _avatarEmailLbl.UseMnemonic = false;
            _avatarEmailLbl.AutoEllipsis = true;
            _avatarEmailLbl.TextAlign = ContentAlignment.TopCenter;
            _avatarEmailLbl.Font = new Font("Segoe UI", 7.5f);
            _avatarEmailLbl.Size = new Size(220, 18);
            _avatarEmailLbl.Cursor = Cursors.Hand;
            _avatarEmailLbl.Visible = false;
            _avatarEmailLbl.Click += ShowProfileMenu;

            // Круглый значок блокировщика рекламы слева от аватарки
            _adblockPopover = new AdBlockPopover();
            _adblockPopover.ToggleRequested += async delegate
            {
                _cfg.AdBlockEnabled = !_cfg.AdBlockEnabled;
                _cfg.Save();
                UpdateAdBlockBtn();
                BrowserTab ct = CurrentTab();
                if (_adblockPopover.Visible)
                    _adblockPopover.UpdateState(_cfg.AdBlockEnabled, _cfg.IsDark, _cfg.AccentColor, ct != null ? ct.BlockedAds : 0, _totalBlockedAds);
                for (int i = 0; i < _tabs.Count; i++)
                {
                    BrowserTab t = _tabs[i];
                    if (t != ct)
                    {
                        var _ = SyncAdBlockEarlyScriptAsync(t);
                    }
                }
                if (ct != null && ct.Ready)
                    await SyncAdBlockEarlyScriptAsync(ct);
                if (!_showingHome && ct != null && ct.Ready && ct.LogicalUrl != null &&
                    !ct.LogicalUrl.StartsWith("terralume://", StringComparison.OrdinalIgnoreCase))
                {
                    ReloadTab(ct);
                }
            };
            _adblockBtn = new PictureBox();
            _adblockBtn.Size = new Size(42, 42);
            _adblockBtn.Cursor = Cursors.Hand;
            _adblockBtn.BackColor = Color.Transparent;
            ToolTip abTip = new ToolTip();
            abTip.SetToolTip(_adblockBtn, "Блокировщик рекламы");
            _adblockBtn.MouseEnter += delegate { _adblockHover = true; StartIconAnim(); _adblockBtn.Invalidate(); };
            _adblockBtn.MouseLeave += delegate { _adblockHover = false; StartIconAnim(); _adblockBtn.Invalidate(); };
            _adblockBtn.Paint += PaintAdBlockIcon;
            _adblockBtn.Click += delegate
            {
                if (_vpnPopover != null && _vpnPopover.IsOpen) _vpnPopover.HideSmooth();
                if (_antivirusPopover != null && _antivirusPopover.Visible) _antivirusPopover.HideQuiet();
                if (_profilePopover != null && _profilePopover.Visible) _profilePopover.HideImmediate();
                BrowserTab ct = (!_showingHome) ? CurrentTab() : null;
                _adblockPopover.ToggleFromAnchor(_adblockBtn, this, _cfg.AdBlockEnabled, _cfg.IsDark, _cfg.AccentColor, ct != null ? ct.BlockedAds : 0, _totalBlockedAds);
            };

            // Круглый значок режима чтения слева от блокировщика рекламы
            _readerBtn = new PictureBox();
            _readerBtn.Size = new Size(42, 42);
            _readerBtn.Cursor = Cursors.Hand;
            _readerBtn.BackColor = Color.Transparent;
            ToolTip rdTip = new ToolTip();
            rdTip.SetToolTip(_readerBtn, "Режим чтения");
            _readerBtn.MouseEnter += delegate { _readerHover = true; StartIconAnim(); _readerBtn.Invalidate(); };
            _readerBtn.MouseLeave += delegate { _readerHover = false; StartIconAnim(); _readerBtn.Invalidate(); };
            _readerBtn.Paint += PaintReaderIcon;
            _readerBtn.Click += delegate
            {
                if (_vpnPopover != null && _vpnPopover.IsOpen) _vpnPopover.HideSmooth();
                if (_antivirusPopover != null && _antivirusPopover.Visible) _antivirusPopover.HideQuiet();
                if (_profilePopover != null && _profilePopover.Visible) _profilePopover.HideImmediate();
                if (_adblockPopover != null && _adblockPopover.Visible) _adblockPopover.Hide();
                if (_showingHome) return;
                BrowserTab ct = CurrentTab();
                if (ct == null || !ct.Ready || ct.View == null || ct.View.IsDisposed) return;
                if (string.IsNullOrEmpty(ct.LogicalUrl) || ct.LogicalUrl.StartsWith("terralume://", StringComparison.OrdinalIgnoreCase)) return;
                try
                {
                    ct.View.CoreWebView2.ExecuteScriptAsync(
                        ReaderMode.BuildToggleScript(_cfg.IsDark, _cfg.AccentColor, _cfg.FontFamily, _cfg.FontScale));
                }
                catch { }
            };

            // Круглый значок VPN (щит) справа от аватарки + плавно вылетающее окошко со всеми настройками VPN
            _vpnPopover = new VpnPopover();
            _vpnPopover.RouteStateChanged += delegate { UpdateVpnBtnTheme(); };
            _vpnBtn = new PictureBox();
            _vpnBtn.Size = new Size(42, 42);
            _vpnBtn.Cursor = Cursors.Hand;
            _vpnBtn.BackColor = Color.Transparent;
            ToolTip vpnTip = new ToolTip();
            vpnTip.SetToolTip(_vpnBtn, "VPN");
            _vpnBtn.MouseEnter += delegate { _vpnHover = true; StartIconAnim(); _vpnBtn.Invalidate(); };
            _vpnBtn.MouseLeave += delegate { _vpnHover = false; StartIconAnim(); _vpnBtn.Invalidate(); };
            _vpnBtn.Paint += PaintVpnIcon;
            _vpnBtn.Click += async delegate
            {
                if (_adblockPopover != null && _adblockPopover.Visible) _adblockPopover.Hide();
                if (_antivirusPopover != null && _antivirusPopover.Visible) _antivirusPopover.HideQuiet();
                if (_downloadsPopover != null && _downloadsPopover.Visible) _downloadsPopover.Hide();
                if (_passwordsPopover != null && _passwordsPopover.Visible) _passwordsPopover.Hide();
                if (_translatePopover != null && _translatePopover.Visible) _translatePopover.Hide();
                if (_profilePopover != null && _profilePopover.Visible) _profilePopover.HideImmediate();
                await _vpnPopover.ToggleFromAnchorAsync(_vpnBtn, this);
            };

            // Круглый значок Антивируса справа от VPN (веб-щит + автосканер сайтов + проверка загрузок через Windows Defender)
            BrowserAntivirus.SoundEnabled = _cfg.AntivirusSound;
            _avToast = new AntivirusAlertToast();
            _avPulseTimer = new System.Windows.Forms.Timer { Interval = 45 };
            _avPulseTimer.Tick += delegate
            {
                if (_closing || IsDisposed || _antivirusBtn == null) return;
                if (!BrowserAntivirus.AlertActive)
                {
                    _avPulseTimer.Stop();
                    _avPulsePhase = 0f;
                    _antivirusBtn.Invalidate();
                    return;
                }
                _avPulsePhase += 0.28f;
                _antivirusBtn.Invalidate();
            };
            _antivirusPopover = new AntivirusPopover();
            _avToast.Clicked += delegate
            {
                if (_closing || IsDisposed || _antivirusBtn == null) return;
                _antivirusPopover.ToggleFromAnchor(_antivirusBtn, this, _cfg.AntivirusEnabled, _cfg.IsDark, _cfg.AccentColor);
            };
            _antivirusPopover.ToggleRequested += delegate
            {
                _cfg.AntivirusEnabled = !_cfg.AntivirusEnabled;
                _cfg.Save();
                if (_antivirusBtn != null) _antivirusBtn.Invalidate();
                if (_antivirusPopover.Visible)
                    _antivirusPopover.UpdateState(_cfg.AntivirusEnabled, _cfg.IsDark, _cfg.AccentColor);
            };
            _antivirusPopover.SoundToggleRequested += delegate
            {
                _cfg.AntivirusSound = !_cfg.AntivirusSound;
                BrowserAntivirus.SoundEnabled = _cfg.AntivirusSound;
                _cfg.Save();
            };
            _antivirusPopover.OpenUrlRequested += delegate (string url)
            {
                BeginInvoke((Action)(delegate { AddTab(url, true); }));
            };
            BrowserAntivirus.StateChanged += delegate
            {
                try
                {
                    if (!_closing && !IsDisposed && IsHandleCreated && _antivirusBtn != null)
                        BeginInvoke((Action)(delegate
                        {
                            if (_closing || IsDisposed || _antivirusBtn == null) return;
                            if (BrowserAntivirus.AlertActive && !_avPulseTimer.Enabled)
                                _avPulseTimer.Start();
                            _antivirusBtn.Invalidate();
                        }));
                }
                catch { }
            };
            BrowserAntivirus.AlertRaised += delegate (string target, string reason)
            {
                try
                {
                    if (!_closing && !IsDisposed && IsHandleCreated && _antivirusBtn != null)
                        BeginInvoke((Action)(delegate
                        {
                            if (_closing || IsDisposed || _antivirusBtn == null) return;
                            if (!_avPulseTimer.Enabled) _avPulseTimer.Start();
                            _antivirusBtn.Invalidate();
                            _avToast.ShowAlert(_antivirusBtn, target, reason, _cfg.IsDark);
                        }));
                }
                catch { }
            };
            _antivirusBtn = new PictureBox();
            _antivirusBtn.Size = new Size(42, 42);
            _antivirusBtn.Cursor = Cursors.Hand;
            _antivirusBtn.BackColor = Color.Transparent;
            ToolTip avTip = new ToolTip();
            avTip.SetToolTip(_antivirusBtn, "Антивирус");
            _antivirusBtn.MouseEnter += delegate { _antivirusHover = true; StartIconAnim(); _antivirusBtn.Invalidate(); };
            _antivirusBtn.MouseLeave += delegate { _antivirusHover = false; StartIconAnim(); _antivirusBtn.Invalidate(); };
            _antivirusBtn.Paint += PaintAntivirusIcon;
            _antivirusBtn.Click += delegate
            {
                if (_vpnPopover != null && _vpnPopover.IsOpen) _vpnPopover.HideSmooth();
                if (_adblockPopover != null && _adblockPopover.Visible) _adblockPopover.Hide();
                if (_downloadsPopover != null && _downloadsPopover.Visible) _downloadsPopover.Hide();
                if (_passwordsPopover != null && _passwordsPopover.Visible) _passwordsPopover.Hide();
                if (_profilePopover != null && _profilePopover.Visible) _profilePopover.HideImmediate();
                _antivirusPopover.ToggleFromAnchor(_antivirusBtn, this, _cfg.AntivirusEnabled, _cfg.IsDark, _cfg.AccentColor);
            };

            // Кнопка меню загрузок и менеджер паролей на правой стороне панели
            _downloadsPopover = new DownloadsPopover();
            _downloadsBtn = new PictureBox();
            _downloadsBtn.Size = new Size(42, 42);
            _downloadsBtn.Cursor = Cursors.Hand;
            _downloadsBtn.BackColor = Color.Transparent;
            ToolTip dlTip = new ToolTip();
            dlTip.SetToolTip(_downloadsBtn, "Загрузки");
            _downloadsBtn.MouseEnter += delegate { _downloadsHover = true; StartIconAnim(); _downloadsBtn.Invalidate(); };
            _downloadsBtn.MouseLeave += delegate { _downloadsHover = false; StartIconAnim(); _downloadsBtn.Invalidate(); };
            _downloadsBtn.Paint += PaintDownloadsIcon;
            _downloadsBtn.Click += delegate
            {
                _downloadsDot = false;
                _downloadsBtn.Invalidate();
                if (_vpnPopover != null && _vpnPopover.IsOpen) _vpnPopover.HideSmooth();
                if (_adblockPopover != null && _adblockPopover.Visible) _adblockPopover.Hide();
                if (_antivirusPopover != null && _antivirusPopover.Visible) _antivirusPopover.HideQuiet();
                if (_passwordsPopover != null && _passwordsPopover.Visible) _passwordsPopover.Hide();
                if (_translatePopover != null && _translatePopover.Visible) _translatePopover.Hide();
                if (_profilePopover != null && _profilePopover.Visible) _profilePopover.HideImmediate();
                _downloadsPopover.ToggleFromAnchor(_downloadsBtn, this, _cfg.IsDark, _cfg.AccentColor);
            };

            _passwordsPopover = new PasswordsPopover();
            _passwordsPopover.SavedChanged += delegate { if (_passwordsBtn != null) _passwordsBtn.Invalidate(); };
            _passwordsPopover.AutofillRequested += delegate (string login, string pass)
            {
                BrowserTab ct = (!_showingHome) ? CurrentTab() : null;
                if (ct == null || !ct.Ready || ct.View == null || ct.View.IsDisposed) return;
                JavaScriptSerializer jss = new JavaScriptSerializer();
                string lJs = jss.Serialize(login ?? "");
                string pJs = jss.Serialize(pass ?? "");
                string script = "(function(){var L=" + lJs + ",P=" + pJs + ";function setV(el,v){if(!el)return;var s=Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype,'value').set;if(s)s.call(el,v);else el.value=v;el.dispatchEvent(new Event('input',{bubbles:true}));el.dispatchEvent(new Event('change',{bubbles:true}));}var pws=document.querySelectorAll('input[type=password]');if(pws.length){var pw=pws[0];setV(pw,P);if(L){var f=pw.form||document;var us=f.querySelectorAll('input[type=email],input[type=text],input[name*=user i],input[name*=login i],input[name*=mail i]');for(var i=0;i<us.length;i++){if(us[i]!==pw&&us[i].offsetParent!==null){setV(us[i],L);break;}}}}})();";
                try { ct.View.CoreWebView2.ExecuteScriptAsync(script); } catch { }
            };
            _passwordsBtn = new PictureBox();
            _passwordsBtn.Size = new Size(42, 42);
            _passwordsBtn.Cursor = Cursors.Hand;
            _passwordsBtn.BackColor = Color.Transparent;
            ToolTip pwTip = new ToolTip();
            pwTip.SetToolTip(_passwordsBtn, "Менеджер паролей");
            _passwordsBtn.MouseEnter += delegate { _passwordsHover = true; StartIconAnim(); _passwordsBtn.Invalidate(); };
            _passwordsBtn.MouseLeave += delegate { _passwordsHover = false; StartIconAnim(); _passwordsBtn.Invalidate(); };
            _iconAnimTimer = new System.Windows.Forms.Timer { Interval = 12 };
            _iconAnimTimer.Tick += OnIconAnimTick;
            _passwordsBtn.Paint += PaintPasswordsIcon;
            _passwordsBtn.Click += delegate
            {
                if (_vpnPopover != null && _vpnPopover.IsOpen) _vpnPopover.HideSmooth();
                if (_adblockPopover != null && _adblockPopover.Visible) _adblockPopover.Hide();
                if (_antivirusPopover != null && _antivirusPopover.Visible) _antivirusPopover.HideQuiet();
                if (_downloadsPopover != null && _downloadsPopover.Visible) _downloadsPopover.Hide();
                if (_translatePopover != null && _translatePopover.Visible) _translatePopover.Hide();
                if (_profilePopover != null && _profilePopover.Visible) _profilePopover.HideImmediate();
                BrowserTab ct = (!_showingHome) ? CurrentTab() : null;
                string curUrl = (ct != null) ? (ct.LogicalUrl ?? "") : "";
                _passwordsPopover.ToggleFromAnchor(_passwordsBtn, this, _cfg.IsDark, _cfg.AccentColor, curUrl);
            };

            // Кнопка перевода страницы слева от менеджера паролей
            _translatePopover = new TranslatePopover();
            _translatePopover.TranslateRequested += delegate (string langCode)
            {
                BrowserTab ct = (!_showingHome) ? CurrentTab() : null;
                if (ct == null || !ct.Ready || ct.View == null || ct.View.IsDisposed) return;
                if (string.IsNullOrEmpty(ct.LogicalUrl) || ct.LogicalUrl.StartsWith("terralume://", StringComparison.OrdinalIgnoreCase)) return;
                try
                {
                    ct.TranslatedLang = langCode;
                    _translatePopover.UpdateState(_cfg.IsDark, _cfg.AccentColor, ct.Translated, ct.TranslatedLang, "Перевод страницы...");
                    ct.View.CoreWebView2.ExecuteScriptAsync(PageTranslator.BuildStartScript(langCode));
                }
                catch { }
            };
            _translatePopover.RestoreRequested += delegate
            {
                BrowserTab ct = (!_showingHome) ? CurrentTab() : null;
                if (ct == null || !ct.Ready || ct.View == null || ct.View.IsDisposed) return;
                try { ct.View.CoreWebView2.ExecuteScriptAsync(PageTranslator.RestoreScript); } catch { }
            };
            _translateBtn = new PictureBox();
            _translateBtn.Size = new Size(42, 42);
            _translateBtn.Cursor = Cursors.Hand;
            _translateBtn.BackColor = Color.Transparent;
            ToolTip trTip = new ToolTip();
            trTip.SetToolTip(_translateBtn, "Перевести страницу");
            _translateBtn.MouseEnter += delegate { _translateHover = true; StartIconAnim(); _translateBtn.Invalidate(); };
            _translateBtn.MouseLeave += delegate { _translateHover = false; StartIconAnim(); _translateBtn.Invalidate(); };
            _translateBtn.Paint += PaintTranslateIcon;
            _translateBtn.Click += delegate
            {
                if (_vpnPopover != null && _vpnPopover.IsOpen) _vpnPopover.HideSmooth();
                if (_adblockPopover != null && _adblockPopover.Visible) _adblockPopover.Hide();
                if (_antivirusPopover != null && _antivirusPopover.Visible) _antivirusPopover.HideQuiet();
                if (_downloadsPopover != null && _downloadsPopover.Visible) _downloadsPopover.Hide();
                if (_passwordsPopover != null && _passwordsPopover.Visible) _passwordsPopover.Hide();
                if (_profilePopover != null && _profilePopover.Visible) _profilePopover.HideImmediate();
                BrowserTab ct = (!_showingHome) ? CurrentTab() : null;
                bool trOn = (ct != null && ct.Translated);
                string trLang = (ct != null) ? ct.TranslatedLang : "";
                _translatePopover.ToggleFromAnchor(_translateBtn, this, _cfg.IsDark, _cfg.AccentColor, trOn, trLang, "");
            };

            _profilePopover = new ProfilePopover();
            _profilePopover.SwitchAccountRequested += delegate (UserProfile target)
            {
                BeginInvoke((Action)(delegate { SwitchToAccount(target); }));
            };
            _profilePopover.GoogleChooserRequested += delegate
            {
                BeginInvoke((Action)(delegate { OpenGoogleSignInWindow(false); }));
            };
            _profilePopover.AddAccountRequested += delegate
            {
                BeginInvoke((Action)(async delegate { await ShowWelcomeAsync(""); }));
            };
            _profilePopover.PickAvatarRequested += delegate
            {
                BeginInvoke((Action)(delegate { ChooseCustomAvatar(); }));
            };
            _profilePopover.AccountSettingsRequested += delegate
            {
                BeginInvoke((Action)(delegate { OpenAccountSettingsDialog(); }));
            };
            _profilePopover.SignOutRequested += delegate
            {
                BeginInvoke((Action)(delegate { SignOutUser(); }));
            };

            _searchRow.Resize += delegate { LayoutSearchRow(); };

            _addrWrap = new RoundedPanel();
            _addrWrap.Location = new Point(116, 8);
            _addrWrap.Size = new Size(Math.Max(120, _searchRow.Width - 166), 36);
            _addrWrap.Anchor = AnchorStyles.Top | AnchorStyles.Left;

            _addressBar = new TextBox();
            _addressBar.BorderStyle = BorderStyle.None;
            _addressBar.Font = new Font("Segoe UI", 10.5f);
            _addressBar.BackColor = Color.FromArgb(241, 243, 244);
            _addressBar.ForeColor = Color.FromArgb(32, 33, 36);
            _addressBar.Location = new Point(20, 9);
            _addressBar.Width = _addrWrap.Width - 40;
            _addressBar.Anchor = AnchorStyles.Left;
            _addressBar.GotFocus += delegate
            {
                _addrWrap.IsInputFocused = true;
                _addressBar.BackColor = _addrWrap.FillFocused;
                BeginInvoke((Action)(delegate
                {
                    if (_addressBar.Focused && !_userEditingAddress)
                        _addressBar.SelectAll();
                }));
            };
            _addressBar.HandleCreated += delegate
            {
                try { SendMessage(_addressBar.Handle, EM_SETCUEBANNER, 1, "Адресная строка"); } catch { }
            };
            _addressBar.LostFocus += delegate
            {
                _addrWrap.IsInputFocused = false;
                _addressBar.BackColor = _addrWrap.FillNormal;
                // Небольшая задержка, чтобы клик по элементу списка успел сработать
                BeginInvoke((Action)(delegate
                {
                    if (!_addressBar.Focused && !(_suggestPopup.IsPopupVisible && _suggestPopup.Bounds.Contains(Cursor.Position)))
                    {
                        _userEditingAddress = false;
                        _suggestPopup.HideNoFocus();
                    }
                }));
            };
            _addressBar.TextChanged += delegate
            {
                if (!_suppressSuggest && _addressBar.Focused)
                {
                    _userEditingAddress = true;
                    // 1) МГНОВЕННЫЙ показ локальных + кэшированных подсказок (0 мс!)
                    ShowInstantSuggestions();
                    // 2) Короткий debounce (45 мс) для живого запроса в сеть
                    _suggestTimer.Stop();
                    _suggestTimer.Start();
                }
            };
            _addressBar.MouseDown += delegate
            {
                BeginInvoke((Action)(delegate
                {
                    if (_addressBar.Focused && !_userEditingAddress)
                        ShowHistoryDropdown();
                }));
            };
            _addressBar.KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Down && !_suggestPopup.IsPopupVisible)
                {
                    e.SuppressKeyPress = true;
                    ShowHistoryDropdown();
                }
                else if (e.KeyCode == Keys.Down && _suggestPopup.IsPopupVisible)
                {
                    e.SuppressKeyPress = true;
                    _suggestPopup.MoveSelection(1);
                }
                else if (e.KeyCode == Keys.Up && _suggestPopup.IsPopupVisible)
                {
                    e.SuppressKeyPress = true;
                    _suggestPopup.MoveSelection(-1);
                }
                else if (e.KeyCode == Keys.Escape)
                {
                    e.SuppressKeyPress = true;
                    if (_suggestPopup.IsPopupVisible)
                    {
                        DismissSuggestions();
                        _userEditingAddress = false;
                        UpdateAddressBar(CurrentTab(), true);
                    }
                    else if (!_showingHome)
                    {
                        ShowHome();
                    }
                }
                else if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    _userEditingAddress = false;
                    if (_suggestPopup.IsPopupVisible)
                    {
                        SuggestItem chosen = _suggestPopup.GetSelectedItem();
                        if (chosen != null)
                        {
                            DismissSuggestions();
                            ChooseSuggestion(chosen);
                            return;
                        }
                    }
                    DismissSuggestions();
                    SubmitAddress();
                }
                else if (e.Control && e.KeyCode == Keys.Back)
                {
                    e.SuppressKeyPress = true;
                    e.Handled = true;
                    DeletePreviousWord(_addressBar);
                }
            };
            _addrWrap.Controls.Add(_addressBar);

            _searchRow.Controls.Add(_backBtn);
            _searchRow.Controls.Add(_fwdBtn);
            _searchRow.Controls.Add(_reloadBtn);
            _searchRow.Controls.Add(_addrWrap);
            _miniPlayer = new MiniPlayerBar();
            _miniPlayer.PrevClicked += delegate { MiniPlayerAction("prev"); };
            _miniPlayer.PlayPauseClicked += delegate { MiniPlayerAction("play_pause"); };
            _miniPlayer.NextClicked += delegate { MiniPlayerAction("next"); };
            _miniPlayer.TitleClicked += delegate { MiniPlayerAction("open_tab"); };
            _miniPlayer.SeekRequested += delegate (double frac)
            {
                if (_mediaTab != null && _tabs.Contains(_mediaTab) && _mediaTab.Ready && !_mediaTab.View.IsDisposed)
                {
                    HandleMediaCommandAsync("seek", frac);
                }
                else if (_customAudioReady && _customAudioView != null && !_customAudioView.IsDisposed && CustomMusicStore.IsCustomId(_cfg.BgMusicTrack))
                {
                    string fStr = Math.Max(0.0, Math.Min(1.0, frac)).ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
                    try { _customAudioView.CoreWebView2.ExecuteScriptAsync("if(window.tlBgm)window.tlBgm.seekFrac(" + fStr + ");"); } catch { }
                }
            };
            _searchRow.Controls.Add(_miniPlayer);
            _searchRow.Controls.Add(_readerBtn);
            _searchRow.Controls.Add(_adblockBtn);
            _searchRow.Controls.Add(_avatarBtn);
            _searchRow.Controls.Add(_avatarEmailLbl);
            _searchRow.Controls.Add(_vpnBtn);
            _searchRow.Controls.Add(_antivirusBtn);
            _searchRow.Controls.Add(_translateBtn);
            _searchRow.Controls.Add(_passwordsBtn);
            _searchRow.Controls.Add(_downloadsBtn);
            _searchRow.Controls.Add(_menuBtn);

            // Тонкая полоса загрузки
            _loadBarBg = new Panel { Dock = DockStyle.Top, Height = 2, BackColor = Color.White };
            _loadBarFill = new Panel { Location = new Point(0, 0), Height = 2, Width = 0, BackColor = Color.FromArgb(15, 118, 110) };
            _loadBarBg.Controls.Add(_loadBarFill);

            // Панель закреплённых вкладок (чуть ниже строки поиска)
            _pinnedItems = PinnedStore.Load();
            _pinnedBar = new PinnedBar();
            _pinnedBar.Dock = DockStyle.Top;
            _pinnedBar.ItemClicked += OnPinnedClicked;
            _pinnedBar.PinCurrentRequested += delegate { PinTab(CurrentTab()); };
            _pinnedBar.UnpinRequested += UnpinItem;
            _pinnedBar.SetItems(_pinnedItems);
            LoadPinnedIconsAsync();

            // Контейнер вкладок
            _contentHost = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };

            // Локальный прокси-мост для мгновенного VPN/прокси только внутри TerraLume (без перезапуска и без влияния на Windows)
            _proxyBridge = new LocalProxyBridge();
            _proxyBridge.Start();
            List<ProxyServer> savedProxies = ProxyStore.Load();

            // Левая панель выбора ИИ (Gemini / DeepSeek / ChatGPT / Perplexity) + выдвижной боковой чат
            _aiRail = new AiRail();
            _aiRail.Visible = false;
            _aiPanel = new AiSidePanel();
            _aiPanel.Visible = false;
            _vpnPanel = new VpnSidePanel();
            _vpnPanel.Visible = false;
            _vpnPanel.Initialize(_proxyBridge, _cfg, savedProxies);
            _vpnPopover.Initialize(_proxyBridge, _cfg, savedProxies);
            _vpnPanel.RouteStateChanged += delegate { UpdateVpnBtnTheme(); };
            _aiSplitter = new Panel { Dock = DockStyle.Left, Width = 5, Visible = false, Cursor = Cursors.SizeWE };
            _aiSplitter.MouseDown += delegate (object s, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left) return;
                _aiDragging = true;
                _aiDragStartX = Cursor.Position.X;
                _aiDragStartW = _aiPanel.Width;
                _aiSplitter.Capture = true;
            };
            _aiSplitter.MouseMove += delegate
            {
                if (!_aiDragging) return;
                int nw = _aiDragStartW + (Cursor.Position.X - _aiDragStartX);
                int maxW = Math.Max(340, Math.Min(760, ClientSize.Width - 260));
                _aiPanel.Width = Math.Max(280, Math.Min(maxW, nw));
            };
            _aiSplitter.MouseUp += delegate
            {
                _aiDragging = false;
                _aiSplitter.Capture = false;
            };

            _aiRail.ProviderClicked += async delegate (AiProviderInfo info)
            {
                if (_aiPanel.Visible && string.Equals(_aiPanel.ActiveProviderId, info.Id, StringComparison.OrdinalIgnoreCase))
                {
                    CloseAiPanel();
                    return;
                }
                _vpnPanel.HidePanel();
                _aiRail.SetActiveProvider(info.Id);
                _aiSplitter.Visible = true;
                EnsureLeftDockOrder();
                await _aiPanel.ShowProviderAsync(info);
            };
            _aiRail.ProviderOpenInNewTabRequested += delegate (AiProviderInfo info)
            {
                if (info != null && !string.IsNullOrEmpty(info.Url))
                    BeginInvoke((Action)(delegate { AddTab(info.Url, true); }));
            };
            _aiPanel.CloseRequested += delegate { CloseAiPanel(); };
            _vpnPanel.CloseRequested += delegate { CloseAiPanel(); };
            _aiPanel.OpenInNewTabRequested += delegate (string url)
            {
                BeginInvoke((Action)(delegate { AddTab(url, true); }));
            };
            _vpnPanel.OpenUrlInTabRequested += delegate (string url)
            {
                BeginInvoke((Action)(delegate { AddTab(url, true); }));
            };

            Controls.Add(_contentHost);
            Controls.Add(_aiSplitter);
            Controls.Add(_aiPanel);
            Controls.Add(_vpnPanel);
            Controls.Add(_aiRail);
            Controls.Add(_loadBarBg);
            Controls.Add(_pinnedBar);
            Controls.Add(_searchRow);
            Controls.Add(_tabStrip);
            EnsureLeftDockOrder();

            // Меню "⋮" (как в Chrome)
            _menu = new ContextMenuStrip();
            _menu.ShowImageMargin = false;
            _menu.Font = new Font("Segoe UI", 9.75f);
            _menu.BackColor = Color.White;
            ToolStripMenuItem openFileItem = new ToolStripMenuItem("Открыть файл…	Ctrl+O");
            openFileItem.Padding = new Padding(12, 4, 24, 4);
            openFileItem.Click += delegate { OpenFileInBrowser(); };
            _menu.Items.Add(openFileItem);
            _menu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem settingsItem = new ToolStripMenuItem("Настройки");
            settingsItem.Padding = new Padding(12, 4, 24, 4);
            settingsItem.Click += delegate { OpenSettings(); };
            _menu.Items.Add(settingsItem);

            // Перетаскивание файлов прямо в окно браузера
            AllowDrop = true;
            DragEnter += delegate (object s, DragEventArgs de)
            {
                if (de.Data != null && de.Data.GetDataPresent(DataFormats.FileDrop))
                    de.Effect = DragDropEffects.Copy;
            };
            DragDrop += delegate (object s, DragEventArgs de)
            {
                if (de.Data == null || !de.Data.GetDataPresent(DataFormats.FileDrop))
                    return;
                string[] files = de.Data.GetData(DataFormats.FileDrop) as string[];
                if (files == null || files.Length == 0) return;
                OpenLocalPaths(files);
            };

            // Поповер быстрых подсказок для адресной строки
            _suggestPopup = new SuggestionPopup();
            _suggestPopup.ItemChosen += ChooseSuggestion;
            _suggestTimer = new Timer();
            _suggestTimer.Interval = 1;
            _suggestTimer.Tick += delegate
            {
                _suggestTimer.Stop();
                TriggerRemoteSuggestions();
            };

            // Системное уведомление и звук при новых входящих сообщениях (даже если открыта другая вкладка)
            _trayIcon = new NotifyIcon();
            _trayIcon.Text = AppName;
            try { _trayIcon.Icon = Icon ?? Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            _trayIcon.Visible = true;
            _trayIcon.BalloonTipClicked += delegate { OpenChatFromNotification(); };
            _trayIcon.Click += delegate
            {
                if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
                Activate();
            };

            _chatPollTimer = new Timer();
            _chatPollTimer.Interval = 4000;
            _chatPollTimer.Tick += delegate { PollIncomingMessagesBackground(); };
            _chatPollTimer.Start();

            _mediaTimer = new Timer();
            _mediaTimer.Interval = 1000;
            _mediaTimer.Tick += delegate { PollActiveMediaTabAsync(); };
            _mediaTimer.Start();

            // Создаём первую вкладку сразу при открытии окна
            ApplyThemeToUI(false);
            try { Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnSystemPrefChanged; } catch { }
            Shown += OnFirstShown;
            Move += delegate { _suggestPopup.HideNoFocus(); };
            Deactivate += delegate
            {
                // Не закрываем подсказки при показе собственного non-activating popup
                BeginInvoke((Action)(delegate
                {
                    if (Form.ActiveForm == null)
                        _suggestPopup.HideNoFocus();
                }));
            };
            Resize += delegate { _suggestPopup.HideNoFocus(); UpdateMaximizedPadding(); UpdateDockedStageBounds(); };
            FormClosing += delegate
            {
                _closing = true;
                try { Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnSystemPrefChanged; } catch { }
                try { _chatPollTimer.Stop(); _chatPollTimer.Dispose(); } catch { }
                try { _mediaTimer.Stop(); _mediaTimer.Dispose(); } catch { }
                try { if (_stageSnapAnimTimer != null) { _stageSnapAnimTimer.Stop(); _stageSnapAnimTimer.Dispose(); _stageSnapAnimTimer = null; } } catch { }
                try { if (_kbHookId != IntPtr.Zero) { UnhookWindowsHookEx(_kbHookId); _kbHookId = IntPtr.Zero; } } catch { }
                try { if (_openAnimTimer != null) { _openAnimTimer.Stop(); _openAnimTimer.Dispose(); _openAnimTimer = null; } } catch { }
                try { _trayIcon.Visible = false; _trayIcon.Dispose(); } catch { }
                _suggestPopup.HideNoFocus();
                _suggestPopup.Dispose();
                try { _profilePopover.HideImmediate(); _profilePopover.Dispose(); } catch { }
                try { _aiPanel.DisposeViews(); } catch { }
                try { BgMusicEngine.Stop(); } catch { }
                try { if (_customAudioView != null && !_customAudioView.IsDisposed) _customAudioView.Dispose(); } catch { }
                try { _proxyBridge.Stop(); } catch { }
                _cfg.Save();
            };
        }

        private static bool IsWordChar(char c)
        {
            return char.IsLetterOrDigit(c) || c == '_';
        }

        private static void DeletePreviousWord(TextBox tb)
        {
            string text = tb.Text;
            int selStart = tb.SelectionStart;
            int selLen = tb.SelectionLength;

            if (selLen > 0)
            {
                tb.Text = text.Remove(selStart, selLen);
                tb.SelectionStart = selStart;
                return;
            }

            if (selStart <= 0 || text.Length == 0)
                return;

            int pos = selStart;
            // Сначала пропускаем пробелы перед курсором
            while (pos > 0 && char.IsWhiteSpace(text[pos - 1]))
                pos--;

            if (pos > 0)
            {
                bool word = IsWordChar(text[pos - 1]);
                if (word)
                {
                    while (pos > 0 && IsWordChar(text[pos - 1]))
                        pos--;
                }
                else
                {
                    while (pos > 0 && !char.IsWhiteSpace(text[pos - 1]) && !IsWordChar(text[pos - 1]))
                        pos--;
                }
            }

            tb.Text = text.Remove(pos, selStart - pos);
            tb.SelectionStart = pos;
        }

        private void ToggleMaximize()
        {
            if (WindowState == FormWindowState.Maximized)
                WindowState = FormWindowState.Normal;
            else
                WindowState = FormWindowState.Maximized;
            UpdateMaximizedPadding();
        }

        private void UpdateMaximizedPadding()
        {
            if (_isFullscreen || _isVideoFullscreen)
            {
                _tabStrip.SetMaximized(true);
                Padding = Padding.Empty;
                return;
            }
            bool max = (WindowState == FormWindowState.Maximized);
            _tabStrip.SetMaximized(max);
            // При максимизации у Windows frameless окна рамка на 7-8px выходит за экран
            Padding = max ? new Padding(7, 7, 7, 7) : Padding.Empty;
        }

        private void InstallKeyboardHook()
        {
            if (_kbHookId != IntPtr.Zero) return;
            try
            {
                _kbHookProc = KeyboardHookCallback;
                _kbHookId = SetWindowsHookEx(WH_KEYBOARD_LL, _kbHookProc, IntPtr.Zero, 0);
            }
            catch { }
        }

        private bool DispatchBindAction(string id)
        {
            if (id == "open_browser")
            {
                BeginInvoke((Action)(delegate
                {
                    if (_closing || IsDisposed) return;
                    RestoreExistingWindow();
                }));
                return true;
            }
            if (id == "new_tab")
            {
                if (!_cfg.AllowNewTabs) return false;
                BeginInvoke((Action)(delegate { if (!_closing && !IsDisposed) AddTab(NewTabUrl, true); }));
                return true;
            }
            if (id == "close_tab")
            {
                BeginInvoke((Action)(delegate { if (!_closing && !IsDisposed) CloseTab(_tabStrip.SelectedIndex); }));
                return true;
            }
            if (id == "next_tab")
            {
                if (_tabs.Count <= 1) return false;
                BeginInvoke((Action)(delegate { if (!_closing && !IsDisposed && _tabs.Count > 1) SelectTab((_tabStrip.SelectedIndex + 1) % _tabs.Count); }));
                return true;
            }
            if (id == "prev_tab")
            {
                if (_tabs.Count <= 1) return false;
                BeginInvoke((Action)(delegate { if (!_closing && !IsDisposed && _tabs.Count > 1) SelectTab((_tabStrip.SelectedIndex - 1 + _tabs.Count) % _tabs.Count); }));
                return true;
            }
            if (id == "open_home")
            {
                BeginInvoke((Action)(delegate { if (!_closing && !IsDisposed) ShowHome(); }));
                return true;
            }
            if (id == "open_settings")
            {
                BeginInvoke((Action)(delegate { if (!_closing && !IsDisposed) AddTab(SettingsUrl, true); }));
                return true;
            }
            if (id == "focus_addr")
            {
                BeginInvoke((Action)(delegate
                {
                    if (_closing || IsDisposed) return;
                    if (_showingHome)
                    {
                        if (_homeReady && _homeView != null && !_homeView.IsDisposed)
                            _homeView.CoreWebView2.ExecuteScriptAsync("var q=document.getElementById('hq');if(q){q.focus();q.select();}");
                        return;
                    }
                    _addressBar.Focus();
                    _addressBar.SelectAll();
                    ShowHistoryDropdown();
                }));
                return true;
            }
            if (id == "reload")
            {
                BeginInvoke((Action)(delegate
                {
                    if (_closing || IsDisposed) return;
                    if (_showingHome) RefreshHomeContent();
                    else ReloadTab(CurrentTab());
                }));
                return true;
            }
            if (id == "back")
            {
                BeginInvoke((Action)(delegate { if (!_closing && !IsDisposed) GoBackTab(CurrentTab()); }));
                return true;
            }
            if (id == "forward")
            {
                BeginInvoke((Action)(delegate { if (!_closing && !IsDisposed) GoForwardTab(CurrentTab()); }));
                return true;
            }
            if (id == "media_play")
            {
                BeginInvoke((Action)(delegate { if (!_closing && !IsDisposed) HandleMediaCommandAsync("play_pause", 0); }));
                return true;
            }
            if (id == "media_mute")
            {
                BeginInvoke((Action)(delegate { if (!_closing && !IsDisposed) HandleMediaCommandAsync("mute", 0); }));
                return true;
            }
            return false;
        }

        private static readonly string[] HookBindOrder = new string[]
        {
            "open_browser", "new_tab", "close_tab", "next_tab", "prev_tab",
            "open_home", "open_settings", "reload",
            "back", "forward", "media_play", "media_mute"
        };

        private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (nCode >= 0 && (wParam == (IntPtr)WM_KEYDOWN_LL || wParam == (IntPtr)WM_SYSKEYDOWN_LL)
                    && !_closing && !IsDisposed && IsHandleCreated && !_recordingBind)
                {
                    int vk = Marshal.ReadInt32(lParam);
                    if (vk != (int)Keys.ControlKey && vk != (int)Keys.LControlKey && vk != (int)Keys.RControlKey
                        && vk != (int)Keys.Menu && vk != (int)Keys.LMenu && vk != (int)Keys.RMenu
                        && vk != (int)Keys.ShiftKey && vk != (int)Keys.LShiftKey && vk != (int)Keys.RShiftKey
                        && vk != (int)Keys.LWin && vk != (int)Keys.RWin)
                    {
                        bool ctrl = (GetAsyncKeyState((int)Keys.ControlKey) & 0x8000) != 0;
                        bool alt = (GetAsyncKeyState((int)Keys.Menu) & 0x8000) != 0;
                        bool shift = (GetAsyncKeyState((int)Keys.ShiftKey) & 0x8000) != 0;
                        bool win = (GetAsyncKeyState((int)Keys.LWin) & 0x8000) != 0 || (GetAsyncKeyState((int)Keys.RWin) & 0x8000) != 0;
                        Keys mainKey = (Keys)vk;

                        // Глобальный бинд «Открыть браузер» (по умолчанию Win+T) работает из любого окна
                        if (_cfg.MatchesBindEvent("open_browser", ctrl, alt, shift, win, mainKey))
                        {
                            int now = Environment.TickCount;
                            if (vk != _lastHookVk || unchecked(now - _lastHookTick) > 120)
                            {
                                _lastHookVk = vk;
                                _lastHookTick = now;
                                DispatchBindAction("open_browser");
                            }
                            return (IntPtr)1;
                        }

                        // Все остальные бинды работают независимо от того, какая вкладка или поле ввода в фокусе
                        if (!_showingWelcome && GetForegroundWindow() == Handle)
                        {
                            // Масштабирование Ctrl + '+' / '-' / '0' (по умолчанию 100%)
                            if (ctrl && !alt && !win)
                            {
                                int zDir = 0;
                                bool zReset = false;
                                if (mainKey == Keys.Oemplus || mainKey == Keys.Add) zDir = 1;
                                else if (mainKey == Keys.OemMinus || mainKey == Keys.Subtract) zDir = -1;
                                else if (mainKey == Keys.D0 || mainKey == Keys.NumPad0) zReset = true;
                                if (zDir != 0 || zReset)
                                {
                                    int nowZ = Environment.TickCount;
                                    if (vk != _lastHookVk || unchecked(nowZ - _lastHookTick) > 65)
                                    {
                                        _lastHookVk = vk;
                                        _lastHookTick = nowZ;
                                        BeginInvoke((Action)(delegate
                                        {
                                            if (_closing || IsDisposed) return;
                                            if (zReset) SetActiveZoom(100);
                                            else AdjustActiveZoom(zDir);
                                        }));
                                    }
                                    return (IntPtr)1;
                                }
                            }
                            for (int i = 1; i < HookBindOrder.Length; i++)
                            {
                                string bid = HookBindOrder[i];
                                if (_cfg.MatchesBindEvent(bid, ctrl, alt, shift, win, mainKey))
                                {
                                    int now = Environment.TickCount;
                                    if (vk != _lastHookVk || unchecked(now - _lastHookTick) > 80)
                                    {
                                        _lastHookVk = vk;
                                        _lastHookTick = now;
                                        if (DispatchBindAction(bid))
                                            return (IntPtr)1;
                                    }
                                    else
                                    {
                                        return (IntPtr)1;
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch { }
            return CallNextHookEx(_kbHookId, nCode, wParam, lParam);
        }

        private void ToggleFullscreen()
        {
            SetFullscreen(!_isFullscreen);
        }

        private void SetFullscreen(bool enable)
        {
            if (_isVideoFullscreen)
            {
                BrowserTab ct = CurrentTab();
                SetVideoFullscreen(false);
                if (ct != null && ct.Ready && !ct.View.IsDisposed)
                {
                    try { ct.View.CoreWebView2.ExecuteScriptAsync("if(document.fullscreenElement)document.exitFullscreen().catch(function(){});"); } catch { }
                }
                if (!enable) return;
            }
            if (_isFullscreen == enable) return;
            _suggestPopup.HideNoFocus();
            if (_vpnPopover != null && _vpnPopover.IsOpen) _vpnPopover.HideSmooth();
            if (_profilePopover != null) _profilePopover.HideImmediate();

            if (enable)
            {
                _preFsWindowState = WindowState;
                _preFsBounds = (WindowState == FormWindowState.Normal) ? Bounds : RestoreBounds;
                _isFullscreen = true;
                // На F11 скрываем только панель задач Windows — вкладки, поиск и панели браузера остаются на месте
                Padding = Padding.Empty;
                if (WindowState != FormWindowState.Normal)
                    WindowState = FormWindowState.Normal;
                Bounds = Screen.FromControl(this).Bounds;
                LayoutSearchRow();
                PerformLayout();
            }
            else
            {
                _isFullscreen = false;
                if (_preFsBounds.Width > 200 && _preFsBounds.Height > 150)
                    Bounds = _preFsBounds;
                WindowState = _preFsWindowState;
                UpdateMaximizedPadding();
                LayoutSearchRow();
                PerformLayout();
            }
        }

        private void SetVideoFullscreen(bool enable)
        {
            if (_isVideoFullscreen == enable) return;
            _suggestPopup.HideNoFocus();
            if (_vpnPopover != null && _vpnPopover.IsOpen) _vpnPopover.HideSmooth();
            if (_profilePopover != null) _profilePopover.HideImmediate();

            if (enable)
            {
                UndockMediaStage(true);
                _preVidFsWasF11 = _isFullscreen;
                _preVidFsWindowState = WindowState;
                _preVidFsBounds = (WindowState == FormWindowState.Normal) ? Bounds : RestoreBounds;
                _preVidFsTabStripVis = _tabStrip.Visible;
                _preVidFsSearchRowVis = _searchRow.Visible;
                _preVidFsPinnedBarVis = _pinnedBar.Visible;
                _preVidFsLoadBarVis = _loadBarBg.Visible;
                _preVidFsAiRailVis = _aiRail.Visible;
                _preVidFsAiPanelVis = _aiPanel.Visible;
                _preVidFsAiSplitterVis = _aiSplitter.Visible;
                _preVidFsVpnPanelVis = _vpnPanel.Visible;

                _isVideoFullscreen = true;
                _tabStrip.Visible = false;
                _searchRow.Visible = false;
                _pinnedBar.Visible = false;
                _loadBarBg.Visible = false;
                _aiRail.Visible = false;
                _aiPanel.Visible = false;
                _aiSplitter.Visible = false;
                _vpnPanel.Visible = false;

                Padding = Padding.Empty;
                if (WindowState != FormWindowState.Normal)
                    WindowState = FormWindowState.Normal;
                Bounds = Screen.FromControl(this).Bounds;
                PerformLayout();
                BrowserTab fsTab = CurrentTab();
                if (fsTab != null) TryBoostTabVideoQualityAsync(fsTab, true);
            }
            else
            {
                _isVideoFullscreen = false;
                _tabStrip.Visible = !_showingWelcome && _preVidFsTabStripVis;
                _searchRow.Visible = !_showingWelcome && _preVidFsSearchRowVis;
                _pinnedBar.Visible = !_showingWelcome && _cfg.ShowPinnedBar && _preVidFsPinnedBarVis;
                _loadBarBg.Visible = !_showingWelcome && _preVidFsLoadBarVis;
                _aiRail.Visible = !_showingWelcome && _cfg.ShowAiRail && _preVidFsAiRailVis;
                _aiPanel.Visible = !_showingWelcome && _cfg.ShowAiRail && _preVidFsAiPanelVis;
                _aiSplitter.Visible = !_showingWelcome && _cfg.ShowAiRail && _preVidFsAiSplitterVis;
                _vpnPanel.Visible = !_showingWelcome && _preVidFsVpnPanelVis;

                if (_preVidFsWasF11)
                {
                    _isFullscreen = true;
                    Padding = Padding.Empty;
                    Bounds = Screen.FromControl(this).Bounds;
                }
                else
                {
                    if (_preVidFsBounds.Width > 200 && _preVidFsBounds.Height > 150)
                        Bounds = _preVidFsBounds;
                    WindowState = _preVidFsWindowState;
                    UpdateMaximizedPadding();
                }
                EnsureLeftDockOrder();
                LayoutSearchRow();
                PerformLayout();
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Program.SaveMainHwnd(Handle);
            InstallKeyboardHook();
            try
            {
                int pref = DWMWCP_ROUND;
                DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
                MARGINS m = new MARGINS { Left = 0, Right = 0, Top = 1, Bottom = 0 };
                DwmExtendFrameIntoClientArea(Handle, ref m);
            }
            catch { }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (!_didInitialShowAnim && !_startBackground)
            {
                _didInitialShowAnim = true;
                StartSmoothOpenAnim(0.0, 300, WindowState == FormWindowState.Normal ? 18 : 0);
            }
        }

        private void StartSmoothOpenAnim(double startOpacity, int durationMs, int liftPx)
        {
            if (_closing || IsDisposed || !IsHandleCreated) return;
            try
            {
                if (_openAnimTimer != null)
                {
                    _openAnimTimer.Stop();
                    _openAnimTimer.Dispose();
                    _openAnimTimer = null;
                }
                _openAnimStartOp = Math.Max(0.0, Math.Min(0.95, startOpacity));
                _openAnimDurationMs = Math.Max(120, durationMs);
                _openAnimLiftPx = (WindowState == FormWindowState.Normal && !_isFullscreen) ? Math.Max(0, liftPx) : 0;
                _openAnimTargetX = Left;
                _openAnimTargetY = Top;

                Opacity = _openAnimStartOp;
                if (_openAnimLiftPx > 0)
                    SetWindowPos(Handle, IntPtr.Zero, _openAnimTargetX, _openAnimTargetY + _openAnimLiftPx, Width, Height, SWP_NOACTIVATE | SWP_NOSIZE | SWP_NOZORDER);

                _openAnimSw.Reset();
                _openAnimSw.Start();
                _openAnimTimer = new Timer();
                _openAnimTimer.Interval = 12;
                _openAnimTimer.Tick += OnOpenAnimTick;
                _openAnimTimer.Start();
            }
            catch
            {
                try { Opacity = 1.0; } catch { }
            }
        }

        private void OnOpenAnimTick(object sender, EventArgs e)
        {
            if (_closing || IsDisposed || !IsHandleCreated)
            {
                if (_openAnimTimer != null) { _openAnimTimer.Stop(); _openAnimTimer.Dispose(); _openAnimTimer = null; }
                return;
            }
            double t = Math.Min(1.0, _openAnimSw.Elapsed.TotalMilliseconds / (double)_openAnimDurationMs);
            double ease = 1.0 - Math.Pow(1.0 - t, 3.0);
            Opacity = _openAnimStartOp + (1.0 - _openAnimStartOp) * ease;
            if (_openAnimLiftPx > 0 && WindowState == FormWindowState.Normal && !_isFullscreen)
            {
                int dy = (int)Math.Round((1.0 - ease) * _openAnimLiftPx);
                SetWindowPos(Handle, IntPtr.Zero, _openAnimTargetX, _openAnimTargetY + dy, Width, Height, SWP_NOACTIVATE | SWP_NOSIZE | SWP_NOZORDER);
            }
            if (t >= 1.0)
            {
                Opacity = 1.0;
                if (_openAnimLiftPx > 0 && WindowState == FormWindowState.Normal && !_isFullscreen)
                    SetWindowPos(Handle, IntPtr.Zero, _openAnimTargetX, _openAnimTargetY, Width, Height, SWP_NOACTIVATE | SWP_NOSIZE | SWP_NOZORDER);
                _openAnimSw.Stop();
                if (_openAnimTimer != null)
                {
                    _openAnimTimer.Stop();
                    _openAnimTimer.Dispose();
                    _openAnimTimer = null;
                }
            }
        }

        private void RestoreExistingWindow()
        {
            try
            {
                bool wasHiddenOrMin = !Visible || !ShowInTaskbar || WindowState == FormWindowState.Minimized;
                if (wasHiddenOrMin) Opacity = 0.25;
                if (!ShowInTaskbar) ShowInTaskbar = true;
                if (!Visible) Show();
                if (WindowState == FormWindowState.Minimized)
                    WindowState = FormWindowState.Normal;
                bool wasTop = TopMost;
                TopMost = true;
                BringToFront();
                Activate();
                TopMost = wasTop;
                if (wasHiddenOrMin)
                    StartSmoothOpenAnim(0.25, 190, 8);
            }
            catch
            {
                try { Opacity = 1.0; } catch { }
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (Program.WM_SHOW_EXISTING != 0 && (uint)m.Msg == Program.WM_SHOW_EXISTING)
            {
                RestoreExistingWindow();
                m.Result = IntPtr.Zero;
                return;
            }
            if (m.Msg == Program.WM_COPYDATA && m.LParam != IntPtr.Zero)
            {
                try
                {
                    Program.COPYDATASTRUCT cds = (Program.COPYDATASTRUCT)Marshal.PtrToStructure(m.LParam, typeof(Program.COPYDATASTRUCT));
                    if (cds.dwData == new IntPtr(1) && cds.cbData > 0 && cds.lpData != IntPtr.Zero)
                    {
                        byte[] buf = new byte[cds.cbData];
                        Marshal.Copy(cds.lpData, buf, 0, cds.cbData);
                        string arg = System.Text.Encoding.UTF8.GetString(buf).Trim();
                        if (!string.IsNullOrEmpty(arg))
                        {
                            RestoreExistingWindow();
                            AddTab(arg, true);
                        }
                    }
                }
                catch { }
                m.Result = new IntPtr(1);
                return;
            }
            if (m.Msg == WM_NCCALCSIZE && m.WParam != IntPtr.Zero)
            {
                // Полностью убираем верхнюю системную полосу заголовка, сохраняя тень и Snap
                m.Result = IntPtr.Zero;
                return;
            }
            if (m.Msg == WM_NCHITTEST && !_isFullscreen && !_isVideoFullscreen && WindowState == FormWindowState.Normal)
            {
                base.WndProc(ref m);
                int lp = m.LParam.ToInt32();
                int x = (short)(lp & 0xFFFF);
                int y = (short)((lp >> 16) & 0xFFFF);
                Point pt = PointToClient(new Point(x, y));
                bool left = pt.X <= ResizeBorder;
                bool right = pt.X >= ClientSize.Width - ResizeBorder;
                bool top = pt.Y <= ResizeBorder;
                bool bottom = pt.Y >= ClientSize.Height - ResizeBorder;
                if (top && left) { m.Result = (IntPtr)HTTOPLEFT; return; }
                if (top && right) { m.Result = (IntPtr)HTTOPRIGHT; return; }
                if (bottom && left) { m.Result = (IntPtr)HTBOTTOMLEFT; return; }
                if (bottom && right) { m.Result = (IntPtr)HTBOTTOMRIGHT; return; }
                if (left) { m.Result = (IntPtr)HTLEFT; return; }
                if (right) { m.Result = (IntPtr)HTRIGHT; return; }
                if (top) { m.Result = (IntPtr)HTTOP; return; }
                if (bottom) { m.Result = (IntPtr)HTBOTTOM; return; }
                return;
            }
            base.WndProc(ref m);
        }

        private Button MakeNavButton(string text, string tip)
        {
            Button b = new Button();
            b.Text = "";
            b.Tag = text;
            b.Size = new Size(32, 32);
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.FlatAppearance.MouseOverBackColor = Color.FromArgb(241, 243, 244);
            b.FlatAppearance.MouseDownBackColor = Color.FromArgb(224, 226, 229);
            b.BackColor = Color.White;
            b.ForeColor = Color.FromArgb(95, 99, 104);
            b.Font = new Font("Segoe UI", 11.5f);
            b.Cursor = Cursors.Hand;
            b.TabStop = false;
            b.Paint += delegate (object s, PaintEventArgs e)
            {
                string glyph = Convert.ToString(b.Tag) ?? "";
                bool dark = _cfg != null && _cfg.IsDark;
                Color col;
                if (dark)
                    col = b.Enabled ? Color.White : Color.FromArgb(145, 255, 255, 255);
                else
                    col = b.Enabled ? Color.FromArgb(60, 64, 67) : Color.FromArgb(180, 184, 190);
                e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                using (SolidBrush br = new SolidBrush(col))
                using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    e.Graphics.DrawString(glyph, b.Font, br, new RectangleF(0, 0, b.Width, b.Height), sf);
                }
            };
            ToolTip tt = new ToolTip();
            tt.SetToolTip(b, tip);
            return b;
        }

        private void ShowMenu(object sender, EventArgs e)
        {
            Point pt = new Point(_menuBtn.Width - _menu.PreferredSize.Width, _menuBtn.Height + 2);
            _menu.Show(_menuBtn, pt);
        }

        public void OpenSettings()
        {
            for (int i = 0; i < _tabs.Count; i++)
            {
                if (string.Equals(_tabs[i].LogicalUrl.TrimEnd('/'), SettingsUrl, StringComparison.OrdinalIgnoreCase))
                {
                    SelectTab(i);
                    return;
                }
            }
            AddTab(SettingsUrl, true);
        }

        private async void OnFirstShown(object sender, EventArgs e)
        {
            // Прогреваем TLS-соединение и реестр в фоне (0 мс задержки старта)
            AutocompleteService.WarmUp();
            SearchEngine.WarmUp();
            ProxyGeneratorClient.WarmUpInBackground();
            AutoUpdater.CheckInBackground(this, false);
            bool autoBg = _cfg.AutoStartBackground;
            Task.Factory.StartNew(delegate { try { AppSettings.SetAutoStartBackground(autoBg); } catch { } });
            if (_startBackground)
            {
                _didInitialShowAnim = true;
                Hide();
            }
            _profile = AuthService.LoadProfile();
            // Запускаем фоновую музыку СРАЗУ параллельно с основным WebView2!
            if (_profile != null && _cfg.BgMusicEnabled)
            {
                ApplyAnyBgMusic(true);
                SyncMiniPlayerBgMusic();
            }
            try
            {
                string userData = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "TerraLume", "webview2_profile");
                Directory.CreateDirectory(userData);
                CoreWebView2EnvironmentOptions opts = new CoreWebView2EnvironmentOptions(
                    "--disable-features=msEdgeSidebarV2,TranslateUI,OptimizationHints"
                    + " --enable-gpu-rasterization"
                    + " --enable-zero-copy"
                    + " --ignore-gpu-blocklist"
                    + " --enable-hardware-overlays=single-fullscreen,single-on-top,underlay"
                    + " --enable-features=D3D11VideoDecoder,PlatformHEVCDecoderSupport"
                    + " --disable-background-media-suspend"
                    + " --disable-renderer-backgrounding"
                    + " --proxy-server=http://127.0.0.1:" + _proxyBridge.Port
                    + " --proxy-bypass-list=<-loopback>");
                _env = await CoreWebView2Environment.CreateAsync(null, userData, opts);
                _aiPanel.SetEnvironment(_env);
                _vpnPanel.SetEnvironment(_env);
                _vpnPopover.SetEnvironment(_env);
                await EnsureHomeViewAsync();
                if (_profile == null)
                {
                    await ShowWelcomeAsync("");
                    return;
                }
                _aiRail.Visible = true;
                UpdateAvatarUI();
                if (!string.IsNullOrEmpty(_profile.Username))
                {
                    string uCopy = _profile.Username;
                    string nCopy = _profile.Name;
                    Task.Factory.StartNew(delegate { ChatBackend.RegisterOrTouchUser(uCopy, nCopy); });
                }
                if (string.IsNullOrEmpty(_startArg))
                {
                    ShowHome();
                }
                else
                {
                    string initial = ParseInput(_startArg);
                    if (string.Equals(initial, HomeUrl, StringComparison.OrdinalIgnoreCase))
                        ShowHome();
                    else
                        AddTab(initial, true);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Не удалось запустить WebView2 Runtime:\n" + ex.Message,
                    AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private async Task ShowWelcomeAsync(string statusMsg)
        {
            UndockMediaStage(true);
            _showingWelcome = true;
            _showingHome = false;
            DismissSuggestions();
            _tabStrip.Visible = false;
            _searchRow.Visible = false;
            _pinnedBar.Visible = false;
            _loadBarBg.Visible = false;
            _aiRail.Visible = false;
            CloseAiPanel();
            Text = "Добро пожаловать — " + AppName;

            for (int i = 0; i < _tabs.Count; i++)
                _tabs[i].View.Visible = false;
            if (_homeView != null && !_homeView.IsDisposed)
                _homeView.Visible = false;

            if (_welcomeView == null)
            {
                _welcomeView = new WebView2();
                _welcomeView.Dock = DockStyle.Fill;
                _welcomeView.DefaultBackgroundColor = _cfg.IsDark ? Color.FromArgb(28, 29, 32) : Color.FromArgb(248, 250, 252);
                _contentHost.Controls.Add(_welcomeView);
                await _welcomeView.EnsureCoreWebView2Async(_env);
                if (_closing || _welcomeView.IsDisposed) return;
                _welcomeReady = true;
                _welcomeView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
                _welcomeView.CoreWebView2.Settings.AreDevToolsEnabled = false;
                _welcomeView.CoreWebView2.Settings.IsStatusBarEnabled = false;
                _welcomeView.CoreWebView2.WebMessageReceived += delegate (object s, CoreWebView2WebMessageReceivedEventArgs args)
                {
                    OnWelcomeWebMessage(args.TryGetWebMessageAsString());
                };
            }

            _welcomeView.Visible = true;
            _welcomeView.BringToFront();
            _welcomeView.CoreWebView2.NavigateToString(AuthService.RenderWelcomeHtml(_cfg, statusMsg));
        }

        private void OnWelcomeWebMessage(string rawJson)
        {
            if (string.IsNullOrEmpty(rawJson) || !_welcomeReady || _welcomeView == null || _welcomeView.IsDisposed)
                return;
            try
            {
                System.Web.Script.Serialization.JavaScriptSerializer js = new System.Web.Script.Serialization.JavaScriptSerializer();
                Dictionary<string, object> msg = js.DeserializeObject(rawJson) as Dictionary<string, object>;
                if (msg == null) return;
                object oAct;
                string act = msg.TryGetValue("action", out oAct) ? Convert.ToString(oAct) : "";

                if (act == "tl_login")
                {
                    object oL, oP;
                    string login = msg.TryGetValue("login", out oL) ? Convert.ToString(oL) : "";
                    string pass = msg.TryGetValue("password", out oP) ? Convert.ToString(oP) : "";
                    string err;
                    UserProfile prof = AuthService.SignInLocalByLogin(login, pass, false, out err);
                    if (prof == null)
                    {
                        Dictionary<string, object> er = new Dictionary<string, object>();
                        er["type"] = "tl_auth_err";
                        er["mode"] = "login";
                        er["error"] = err;
                        _welcomeView.CoreWebView2.PostWebMessageAsJson(js.Serialize(er));
                        return;
                    }
                    if (!AuthService.IsValidEmail(prof.Email))
                    {
                        Dictionary<string, object> er = new Dictionary<string, object>();
                        er["type"] = "tl_auth_err";
                        er["mode"] = "login";
                        er["error"] = "К этому аккаунту не привязана почта для подтверждения входа.";
                        _welcomeView.CoreWebView2.PostWebMessageAsJson(js.Serialize(er));
                        return;
                    }
                    _pendingAuthFlow = "login";
                    _pendingLoginProf = prof;
                    _pendingRegEmail = prof.Email.Trim().ToLowerInvariant();
                    string loginEmail = _pendingRegEmail;
                    Task.Factory.StartNew(delegate
                    {
                        string sendErr;
                        bool sent = EmailOtpService.SendCode(loginEmail, out sendErr);
                        BeginInvoke((Action)(delegate
                        {
                            if (_closing || IsDisposed || !_welcomeReady || _welcomeView == null || _welcomeView.IsDisposed) return;
                            JavaScriptSerializer jsUi = new JavaScriptSerializer();
                            if (sent)
                            {
                                Dictionary<string, object> vn = new Dictionary<string, object>();
                                vn["type"] = "tl_verify_needed";
                                vn["flow"] = "login";
                                vn["email"] = loginEmail;
                                _welcomeView.CoreWebView2.PostWebMessageAsJson(jsUi.Serialize(vn));
                            }
                            else
                            {
                                Dictionary<string, object> er = new Dictionary<string, object>();
                                er["type"] = "tl_auth_err";
                                er["mode"] = "login";
                                er["error"] = sendErr;
                                _welcomeView.CoreWebView2.PostWebMessageAsJson(jsUi.Serialize(er));
                            }
                        }));
                    });
                    return;
                }
                if (act == "pick_reg_avatar")
                {
                    BeginInvoke((Action)(delegate
                    {
                        try
                        {
                            using (OpenFileDialog ofd = new OpenFileDialog())
                            {
                                ofd.Title = "Выбрать аватарку";
                                ofd.Filter = "Изображения|*.png;*.jpg;*.jpeg;*.webp;*.bmp";
                                if (ofd.ShowDialog(this) != DialogResult.OK) return;
                                byte[] raw = File.ReadAllBytes(ofd.FileName);
                                if (raw == null || raw.Length < 32) return;
                                // Сжимаем до 256×256 JPEG для быстрого превью и анимации
                                try
                                {
                                    using (MemoryStream inMs = new MemoryStream(raw))
                                    using (Image src = Image.FromStream(inMs))
                                    using (Bitmap bmp = new Bitmap(256, 256))
                                    using (Graphics g = Graphics.FromImage(bmp))
                                    using (MemoryStream outMs = new MemoryStream())
                                    {
                                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                                        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;
                                        g.Clear(Color.White);
                                        float scale = Math.Max(256f / src.Width, 256f / src.Height);
                                        float dw = src.Width * scale, dh = src.Height * scale;
                                        g.DrawImage(src, (256f - dw) / 2f, (256f - dh) / 2f, dw, dh);
                                        ImageCodecInfo jpg = GetJpegCodec();
                                        if (jpg != null)
                                        {
                                            EncoderParameters ep = new EncoderParameters(1);
                                            ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 88L);
                                            bmp.Save(outMs, jpg, ep);
                                        }
                                        else
                                        {
                                            bmp.Save(outMs, ImageFormat.Png);
                                        }
                                        _pendingRegAvatarBytes = outMs.ToArray();
                                    }
                                }
                                catch
                                {
                                    _pendingRegAvatarBytes = raw;
                                }
                                if (_welcomeReady && _welcomeView != null && !_welcomeView.IsDisposed)
                                {
                                    Dictionary<string, object> ap = new Dictionary<string, object>();
                                    ap["type"] = "tl_reg_avatar";
                                    ap["dataUri"] = "data:image/jpeg;base64," + Convert.ToBase64String(_pendingRegAvatarBytes);
                                    _welcomeView.CoreWebView2.PostWebMessageAsJson(new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(ap));
                                }
                            }
                        }
                        catch { }
                    }));
                    return;
                }
                if (act == "clear_reg_avatar")
                {
                    _pendingRegAvatarBytes = null;
                    return;
                }
                if (act == "tl_register")
                {
                    object oL, oE, oP, oP2;
                    string login = msg.TryGetValue("login", out oL) ? Convert.ToString(oL) : "";
                    string email = msg.TryGetValue("email", out oE) ? Convert.ToString(oE) : "";
                    string pass = msg.TryGetValue("password", out oP) ? Convert.ToString(oP) : "";
                    string pass2 = msg.TryGetValue("password2", out oP2) ? Convert.ToString(oP2) : "";
                    string vErr = "";
                    string cleanLogin = (login ?? "").Trim().TrimStart('@');
                    string cleanEmail = (email ?? "").Trim().ToLowerInvariant();
                    if (!AuthService.IsValidLogin(cleanLogin))
                        vErr = "Логин: от 3 до 10 символов (латиница, цифры, точка или _).";
                    else if (string.IsNullOrEmpty(cleanEmail))
                        vErr = "Введите почту.";
                    else if (!AuthService.IsValidEmail(cleanEmail))
                        vErr = "Введите корректную почту.";
                    else if (string.IsNullOrEmpty(pass) || pass.Length < 4)
                        vErr = "Пароль должен содержать минимум 4 символа.";
                    else if (!string.Equals(pass, pass2, StringComparison.Ordinal))
                        vErr = "Пароли не совпадают.";
                    else if (AuthService.IsLoginTaken(cleanLogin))
                        vErr = "Этот логин уже занят. Выберите другой.";

                    if (!string.IsNullOrEmpty(vErr))
                    {
                        Dictionary<string, object> er = new Dictionary<string, object>();
                        er["type"] = "tl_auth_err";
                        er["mode"] = "register";
                        er["error"] = vErr;
                        _welcomeView.CoreWebView2.PostWebMessageAsJson(js.Serialize(er));
                        return;
                    }

                    // Сохраняем данные регистрации и СНАЧАЛА отправляем 6-значный код на почту (до объединения!)
                    _pendingAuthFlow = "register";
                    _pendingLoginProf = null;
                    _pendingRegLogin = cleanLogin;
                    _pendingRegEmail = cleanEmail;
                    _pendingRegPass = pass;
                    _pendingRegPass2 = pass2;

                    Task.Factory.StartNew(delegate
                    {
                        string sendErr;
                        bool sent = EmailOtpService.SendCode(cleanEmail, out sendErr);
                        BeginInvoke((Action)(delegate
                        {
                            if (_closing || IsDisposed || !_welcomeReady || _welcomeView == null || _welcomeView.IsDisposed) return;
                            JavaScriptSerializer jsUi = new JavaScriptSerializer();
                            if (sent)
                            {
                                Dictionary<string, object> vn = new Dictionary<string, object>();
                                vn["type"] = "tl_verify_needed";
                                vn["flow"] = "register";
                                vn["email"] = cleanEmail;
                                _welcomeView.CoreWebView2.PostWebMessageAsJson(jsUi.Serialize(vn));
                            }
                            else
                            {
                                Dictionary<string, object> er = new Dictionary<string, object>();
                                er["type"] = "tl_auth_err";
                                er["mode"] = "register";
                                er["error"] = sendErr;
                                _welcomeView.CoreWebView2.PostWebMessageAsJson(jsUi.Serialize(er));
                            }
                        }));
                    });
                    return;
                }
                if (act == "tl_resend_code")
                {
                    string emailCopy = _pendingRegEmail;
                    if (string.IsNullOrEmpty(emailCopy)) return;
                    Task.Factory.StartNew(delegate
                    {
                        string sendErr;
                        bool sent = EmailOtpService.SendCode(emailCopy, out sendErr);
                        if (!sent)
                        {
                            BeginInvoke((Action)(delegate
                            {
                                if (_closing || IsDisposed || !_welcomeReady || _welcomeView == null || _welcomeView.IsDisposed) return;
                                Dictionary<string, object> er = new Dictionary<string, object>();
                                er["type"] = "tl_auth_err";
                                er["mode"] = "verify";
                                er["error"] = sendErr;
                                _welcomeView.CoreWebView2.PostWebMessageAsJson(new JavaScriptSerializer().Serialize(er));
                            }));
                        }
                    });
                    return;
                }
                if (act == "tl_verify_code")
                {
                    object oCode;
                    string code = msg.TryGetValue("code", out oCode) ? (Convert.ToString(oCode) ?? "").Trim() : "";
                    string flowCopy = _pendingAuthFlow;
                    UserProfile loginProfCopy = _pendingLoginProf;
                    string emailCopy = _pendingRegEmail;
                    string loginCopy = _pendingRegLogin;
                    string passCopy = _pendingRegPass;
                    string pass2Copy = _pendingRegPass2;
                    Task.Factory.StartNew(delegate
                    {
                        string vErr;
                        bool ok = EmailOtpService.VerifyCode(emailCopy, code, out vErr);
                        BeginInvoke((Action)(delegate
                        {
                            if (_closing || IsDisposed || !_welcomeReady || _welcomeView == null || _welcomeView.IsDisposed) return;
                            JavaScriptSerializer jsUi = new JavaScriptSerializer();
                            if (!ok)
                            {
                                Dictionary<string, object> er = new Dictionary<string, object>();
                                er["type"] = "tl_auth_err";
                                er["mode"] = "verify";
                                er["error"] = vErr;
                                _welcomeView.CoreWebView2.PostWebMessageAsJson(jsUi.Serialize(er));
                                return;
                            }
                            if (flowCopy == "login" && loginProfCopy != null)
                            {
                                _pendingLoginProf = null;
                                _pendingAuthFlow = "register";
                                _pendingRegEmail = "";
                                AuthService.SaveProfile(loginProfCopy);
                                CompleteSignIn(loginProfCopy);
                                return;
                            }
                            // Код подтверждён — теперь проверяем объединение или создаём аккаунт!
                            string err;
                            UserProfile mergeCand;
                            UserProfile prof = AuthService.RegisterLocalByLogin(loginCopy, passCopy, pass2Copy, emailCopy, _pendingRegAvatarBytes, false, out mergeCand, out err);
                            if (prof != null)
                            {
                                _pendingRegAvatarBytes = null;
                                _pendingRegLogin = "";
                                _pendingRegEmail = "";
                                _pendingRegPass = "";
                                _pendingRegPass2 = "";
                                CompleteSignIn(prof);
                            }
                            else if (mergeCand != null)
                            {
                                Dictionary<string, object> mo = new Dictionary<string, object>();
                                mo["type"] = "tl_merge_offer";
                                mo["email"] = mergeCand.Email;
                                mo["existingName"] = mergeCand.Name;
                                mo["existingProvider"] = mergeCand.Provider;
                                mo["existingAvatar"] = AuthService.BuildAvatarDataUri(mergeCand);
                                mo["newName"] = loginCopy;
                                mo["newAvatar"] = (_pendingRegAvatarBytes != null && _pendingRegAvatarBytes.Length > 32)
                                    ? ("data:image/jpeg;base64," + Convert.ToBase64String(_pendingRegAvatarBytes))
                                    : "";
                                _welcomeView.CoreWebView2.PostWebMessageAsJson(jsUi.Serialize(mo));
                            }
                            else
                            {
                                Dictionary<string, object> er = new Dictionary<string, object>();
                                er["type"] = "tl_auth_err";
                                er["mode"] = "verify";
                                er["error"] = err;
                                _welcomeView.CoreWebView2.PostWebMessageAsJson(jsUi.Serialize(er));
                            }
                        }));
                    });
                    return;
                }
                if (act == "tl_register_merge")
                {
                    object oL, oE, oP, oP2;
                    string login = !string.IsNullOrEmpty(_pendingRegLogin) ? _pendingRegLogin : (msg.TryGetValue("login", out oL) ? Convert.ToString(oL) : "");
                    string email = !string.IsNullOrEmpty(_pendingRegEmail) ? _pendingRegEmail : (msg.TryGetValue("email", out oE) ? Convert.ToString(oE) : "");
                    string pass = !string.IsNullOrEmpty(_pendingRegPass) ? _pendingRegPass : (msg.TryGetValue("password", out oP) ? Convert.ToString(oP) : "");
                    string pass2 = !string.IsNullOrEmpty(_pendingRegPass2) ? _pendingRegPass2 : (msg.TryGetValue("password2", out oP2) ? Convert.ToString(oP2) : "");
                    string err;
                    UserProfile mergeCand;
                    UserProfile prof = AuthService.RegisterLocalByLogin(login, pass, pass2, email, _pendingRegAvatarBytes, true, out mergeCand, out err);
                    if (prof != null)
                    {
                        _pendingRegAvatarBytes = null;
                        _pendingRegLogin = "";
                        _pendingRegEmail = "";
                        _pendingRegPass = "";
                        _pendingRegPass2 = "";
                        _pendingMergedProfile = prof;
                    }
                    return;
                }
                if (act == "tl_merge_done")
                {
                    UserProfile mp = _pendingMergedProfile;
                    _pendingMergedProfile = null;
                    if (mp != null)
                    {
                        // Все существующие чаты (chats.json) и кастомизация (settings.json, обои, ярлыки)
                        // сохраняются и сразу применяются к объединённому аккаунту
                        CompleteSignIn(mp);
                        ApplyThemeToUI(true);
                    }
                    return;
                }
                if (act == "google_window")
                {
                    // Выходим из синхронного WebMessageReceived, иначе ShowDialog() блокирует
                    // инициализацию второго WebView2 с тем же CoreWebView2Environment!
                    BeginInvoke((Action)(delegate { OpenGoogleSignInWindow(false); }));
                    return;
                }
                if (act == "google_add_new")
                {
                    BeginInvoke((Action)(delegate { OpenGoogleSignInWindow(true); }));
                    return;
                }
                if (act == "use_saved")
                {
                    object oKey;
                    string key = msg.TryGetValue("key", out oKey) ? Convert.ToString(oKey) : "";
                    List<UserProfile> list = AuthService.LoadSavedProfiles();
                    for (int i = 0; i < list.Count; i++)
                    {
                        if (string.Equals(list[i].Email, key, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(list[i].Name, key, StringComparison.OrdinalIgnoreCase))
                        {
                            AuthService.SaveProfile(list[i]);
                            CompleteSignIn(list[i]);
                            return;
                        }
                    }
                    return;
                }
                if (act == "remove_saved")
                {
                    object oKey;
                    string key = msg.TryGetValue("key", out oKey) ? Convert.ToString(oKey) : "";
                    AuthService.RemoveSavedProfile(key);
                    _welcomeView.CoreWebView2.NavigateToString(AuthService.RenderWelcomeHtml(_cfg, ""));
                    return;
                }

                if (act == "skip_login")
                {
                    UserProfile guest = new UserProfile
                    {
                        Name = "Гость",
                        Email = "",
                        Provider = "guest"
                    };
                    CompleteSignIn(guest);
                }
            }
            catch { }
        }

        private void OpenGoogleSignInWindow(bool addNew)
        {
            using (GoogleSignInWindow dlg = new GoogleSignInWindow(_env, _cfg, addNew))
            {
                DialogResult res = dlg.ShowDialog(this);
                if (res == DialogResult.OK && dlg.ResultProfile != null)
                {
                    AuthService.SaveProfile(dlg.ResultProfile);
                    CompleteSignIn(dlg.ResultProfile);
                }
            }
        }

        private void CompleteSignIn(UserProfile prof)
        {
            _profile = prof;
            _showingWelcome = false;
            if (_welcomeView != null && !_welcomeView.IsDisposed)
                _welcomeView.Visible = false;
            _tabStrip.Visible = true;
            _searchRow.Visible = true;
            _pinnedBar.Visible = true;
            _loadBarBg.Visible = true;
            _aiRail.Visible = true;
            UpdateAvatarUI();
            if (!string.IsNullOrEmpty(_profile.Username))
            {
                string uCopy = _profile.Username;
                string nCopy = _profile.Name;
                Task.Factory.StartNew(delegate { ChatBackend.RegisterOrTouchUser(uCopy, nCopy); });
            }
            ShowHome();
        }

        private void EnsureLeftDockOrder()
        {
            if (_contentHost == null || _aiSplitter == null || _aiPanel == null || _vpnPanel == null || _aiRail == null)
                return;
            Controls.SetChildIndex(_contentHost, 0);
            Controls.SetChildIndex(_aiSplitter, 1);
            Controls.SetChildIndex(_aiPanel, 2);
            Controls.SetChildIndex(_vpnPanel, 3);
            Controls.SetChildIndex(_aiRail, 4);
            PerformLayout();
        }

        private void CloseAiPanel()
        {
            _aiPanel.HidePanel();
            _vpnPanel.HidePanel();
            _aiSplitter.Visible = false;
            _aiRail.SetActiveProvider("");
            UpdateVpnBtnTheme();
        }

        private void UpdateVpnPopoverState()
        {
            if (_vpnPopover == null) return;
            _vpnPopover.ApplyTheme();
        }

        private void ScheduleAdBlockUiUpdate()
        {
            if (System.Threading.Interlocked.Exchange(ref _adBlockUiPending, 1) != 0)
                return;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                System.Threading.Thread.Sleep(220);
                System.Threading.Interlocked.Exchange(ref _adBlockUiPending, 0);
                if (_closing || IsDisposed) return;
                try
                {
                    BeginInvoke((Action)(delegate { if (!_closing && !IsDisposed) UpdateAdBlockBtn(); }));
                }
                catch { }
            });
        }

        private async Task SyncAdBlockEarlyScriptAsync(BrowserTab tab)
        {
            if (tab == null || !tab.Ready || tab.View == null || tab.View.IsDisposed) return;
            CoreWebView2 core = tab.View.CoreWebView2;
            if (core == null) return;
            try
            {
                if (_cfg.AdBlockEnabled)
                {
                    if (string.IsNullOrEmpty(tab.YtAdBlockScriptId))
                    {
                        tab.YtAdBlockScriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(AdBlocker.YouTubeEarlyScript);
                    }
                    await core.ExecuteScriptAsync("window.__tlAbOff=false;");
                }
                else
                {
                    if (!string.IsNullOrEmpty(tab.YtAdBlockScriptId))
                    {
                        try { core.RemoveScriptToExecuteOnDocumentCreated(tab.YtAdBlockScriptId); } catch { }
                        tab.YtAdBlockScriptId = "";
                    }
                    await core.ExecuteScriptAsync("window.__tlAbOff=true;");
                }
            }
            catch { }
        }

        private void UpdateAdBlockBtn()
        {
            if (_adblockBtn == null) return;
            _adblockBtn.BackColor = _cfg.IsDark ? Color.FromArgb(53, 54, 58) : Color.White;
            _adblockBtn.Invalidate();
            if (_adblockPopover != null && _adblockPopover.Visible)
            {
                BrowserTab ct = (!_showingHome) ? CurrentTab() : null;
                _adblockPopover.UpdateState(_cfg.AdBlockEnabled, _cfg.IsDark, _cfg.AccentColor, ct != null ? ct.BlockedAds : 0, _totalBlockedAds);
            }
        }

        private void StartIconAnim()
        {
            if (_iconAnimTimer != null && !_iconAnimTimer.Enabled)
                _iconAnimTimer.Start();
        }

        private static bool StepScale(ref float cur, bool hov, Control c)
        {
            float tgt = hov ? 1.20f : 1.0f;
            float diff = tgt - cur;
            if (Math.Abs(diff) < 0.004f)
            {
                if (cur != tgt) { cur = tgt; if (c != null) c.Invalidate(); }
                return false;
            }
            cur += diff * 0.30f;
            if (c != null) c.Invalidate();
            return true;
        }

        private void OnIconAnimTick(object sender, EventArgs e)
        {
            bool any = false;
            any |= StepScale(ref _rdScale, _readerHover, _readerBtn);
            any |= StepScale(ref _abScale, _adblockHover, _adblockBtn);
            any |= StepScale(ref _vpnScale, _vpnHover, _vpnBtn);
            any |= StepScale(ref _avSecScale, _antivirusHover, _antivirusBtn);
            any |= StepScale(ref _trScale, _translateHover, _translateBtn);
            any |= StepScale(ref _dlScale, _downloadsHover, _downloadsBtn);
            any |= StepScale(ref _pwScale, _passwordsHover, _passwordsBtn);
            any |= StepScale(ref _avScale, _avatarHover, _avatarBtn);
            if (!any) _iconAnimTimer.Stop();
        }

        private void PaintAvatarIcon(object sender, PaintEventArgs e)
        {
            if (_avatarBtn == null || _avatarBtn.Image == null) return;
            Graphics g = e.Graphics;
            g.Clear(_cfg.IsDark ? Color.FromArgb(53, 54, 58) : Color.White);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            float sz = 36f * _avScale;
            float x = (_avatarBtn.Width - sz) * 0.5f;
            float y = (_avatarBtn.Height - sz) * 0.5f;
            using (GraphicsPath gp = new GraphicsPath())
            {
                gp.AddEllipse(x, y, sz, sz);
                g.SetClip(gp);
                g.DrawImage(_avatarBtn.Image, x, y, sz, sz);
                g.ResetClip();
            }
            if (_avatarHover)
            {
                using (Pen rp = new Pen(_cfg.AccentColor, 1.5f))
                    g.DrawEllipse(rp, x, y, sz, sz);
            }
        }

        private void PaintAdBlockIcon(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            g.TranslateTransform(_adblockBtn.Width * 0.5f, _adblockBtn.Height * 0.5f);
            g.ScaleTransform(_abScale, _abScale);
            g.TranslateTransform(-16.5f, -16.5f);
            bool dark = _cfg.IsDark;
            bool on = _cfg.AdBlockEnabled;
            Color onCol = Color.FromArgb(16, 185, 129);
            Color bgCircle = on
                ? Color.FromArgb(dark ? 42 : 28, onCol.R, onCol.G, onCol.B)
                : (_adblockHover
                    ? (dark ? Color.FromArgb(72, 75, 80) : Color.FromArgb(232, 234, 237))
                    : (dark ? Color.FromArgb(41, 42, 45) : Color.FromArgb(241, 243, 244)));
            Color borderCol = on
                ? (_adblockHover ? Color.FromArgb(52, 211, 153) : onCol)
                : (_adblockHover
                    ? _cfg.AccentColor
                    : (dark ? Color.FromArgb(80, 84, 90) : Color.FromArgb(210, 213, 218)));
            Color fgCol = on
                ? (dark ? Color.FromArgb(52, 211, 153) : Color.FromArgb(5, 150, 105))
                : (dark ? Color.FromArgb(190, 196, 204) : Color.FromArgb(95, 100, 108));

            using (SolidBrush br = new SolidBrush(bgCircle))
                g.FillEllipse(br, 1, 1, 31, 31);
            using (Pen bp = new Pen(borderCol, 1.2f))
                g.DrawEllipse(bp, 1, 1, 31, 31);

            // Перечёркнутый круг (блокировка рекламы)
            using (Pen ip = new Pen(fgCol, 1.8f))
            {
                ip.StartCap = LineCap.Round;
                ip.EndCap = LineCap.Round;
                g.DrawEllipse(ip, 9.5f, 9.5f, 14f, 14f);
                if (on)
                    g.DrawLine(ip, 12.2f, 20.8f, 20.8f, 12.2f);
            }

            // Компактный счётчик заблокированной рекламы на активной вкладке
            BrowserTab ct = (!_showingHome) ? CurrentTab() : null;
            int cnt = (on && ct != null) ? ct.BlockedAds : 0;
            if (cnt > 0)
            {
                string txt = cnt > 99 ? "99+" : cnt.ToString();
                using (Font bf = new Font("Segoe UI", 6.2f, FontStyle.Bold))
                {
                    float bw = Math.Max(14f, g.MeasureString(txt, bf).Width + 2f);
                    float bh = 12f;
                    RectangleF badge = new RectangleF(Width >= 0 ? (33f - bw) : 18f, 0f, bw, bh);
                    using (GraphicsPath gp = new GraphicsPath())
                    {
                        float d = bh;
                        gp.AddArc(badge.Left, badge.Top, d, d, 90, 180);
                        gp.AddArc(badge.Right - d, badge.Top, d, d, 270, 180);
                        gp.CloseFigure();
                        using (SolidBrush bb = new SolidBrush(onCol))
                            g.FillPath(bb, gp);
                    }
                    using (SolidBrush wb = new SolidBrush(Color.White))
                    using (StringFormat csf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        g.DrawString(txt, bf, wb, badge, csf);
                }
            }
        }

        private void TriggerDownloadFly(string fileName)
        {
            if (_closing || IsDisposed || _downloadsBtn == null) return;
            DownloadFlyForm.Play(this, _downloadsBtn, _cfg.AccentColor, _cfg.IsDark, fileName, delegate
            {
                if (_closing || IsDisposed) return;
                _dlScale = 1.34f;
                StartIconAnim();
                if (_downloadsBtn != null) _downloadsBtn.Invalidate();
            });
        }

        private void PaintDownloadsIcon(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(_downloadsBtn.Width * 0.5f, _downloadsBtn.Height * 0.5f);
            g.ScaleTransform(_dlScale, _dlScale);
            g.TranslateTransform(-16.5f, -16.5f);
            bool dark = _cfg.IsDark;
            bool active;
            double prog = DownloadsStore.GetActiveProgress(out active);
            Color bgCircle = _downloadsHover
                ? (dark ? Color.FromArgb(72, 75, 80) : Color.FromArgb(232, 234, 237))
                : (dark ? Color.FromArgb(41, 42, 45) : Color.FromArgb(241, 243, 244));
            Color borderCol = _downloadsHover ? _cfg.AccentColor : (dark ? Color.FromArgb(80, 84, 90) : Color.FromArgb(210, 213, 218));
            Color fg = active ? _cfg.AccentColor : (dark ? Color.FromArgb(226, 230, 235) : Color.FromArgb(65, 70, 76));

            using (SolidBrush br = new SolidBrush(bgCircle)) g.FillEllipse(br, 1, 1, 31, 31);
            using (Pen bp = new Pen(borderCol, 1.2f)) g.DrawEllipse(bp, 1, 1, 31, 31);
            if (active && prog >= 0)
            {
                using (Pen pp = new Pen(_cfg.AccentColor, 2.2f))
                    g.DrawArc(pp, 1.5f, 1.5f, 30f, 30f, -90f, (float)(prog * 360.0));
            }
            using (Pen ip = new Pen(fg, 1.8f))
            {
                ip.StartCap = LineCap.Round; ip.EndCap = LineCap.Round; ip.LineJoin = LineJoin.Round;
                g.DrawLine(ip, 16.5f, 9.5f, 16.5f, 18.5f);
                g.DrawLines(ip, new PointF[] { new PointF(12.5f, 15.0f), new PointF(16.5f, 19.2f), new PointF(20.5f, 15.0f) });
                g.DrawLine(ip, 11.2f, 22.8f, 21.8f, 22.8f);
            }
            if (_downloadsDot)
            {
                using (SolidBrush db = new SolidBrush(_cfg.AccentColor))
                    g.FillEllipse(db, 24, 3, 7, 7);
            }
        }

        private void PaintPasswordsIcon(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(_passwordsBtn.Width * 0.5f, _passwordsBtn.Height * 0.5f);
            g.ScaleTransform(_pwScale, _pwScale);
            g.TranslateTransform(-16.5f, -16.5f);
            bool dark = _cfg.IsDark;
            BrowserTab ct = (!_showingHome) ? CurrentTab() : null;
            bool hasMatch = (ct != null && !string.IsNullOrEmpty(ct.LogicalUrl) &&
                !ct.LogicalUrl.StartsWith("terralume://", StringComparison.OrdinalIgnoreCase) &&
                PasswordStore.HasForHost(ct.LogicalUrl));
            Color bgCircle = _passwordsHover
                ? (dark ? Color.FromArgb(72, 75, 80) : Color.FromArgb(232, 234, 237))
                : (dark ? Color.FromArgb(41, 42, 45) : Color.FromArgb(241, 243, 244));
            Color borderCol = (_passwordsHover || hasMatch) ? _cfg.AccentColor : (dark ? Color.FromArgb(80, 84, 90) : Color.FromArgb(210, 213, 218));
            Color fg = hasMatch ? _cfg.AccentColor : (dark ? Color.FromArgb(226, 230, 235) : Color.FromArgb(65, 70, 76));

            using (SolidBrush br = new SolidBrush(bgCircle)) g.FillEllipse(br, 1, 1, 31, 31);
            using (Pen bp = new Pen(borderCol, 1.2f)) g.DrawEllipse(bp, 1, 1, 31, 31);
            // Ключик
            using (Pen kp = new Pen(fg, 1.7f))
            {
                kp.StartCap = LineCap.Round; kp.EndCap = LineCap.Round;
                g.DrawEllipse(kp, 9.2f, 13.0f, 7.6f, 7.6f);
                g.DrawLine(kp, 16.4f, 15.2f, 23.0f, 11.4f);
                g.DrawLine(kp, 20.6f, 12.8f, 22.0f, 15.2f);
                g.DrawLine(kp, 23.0f, 11.4f, 24.1f, 13.4f);
            }
        }

        private void UpdateReaderBtn()
        {
            if (_readerBtn == null) return;
            _readerBtn.BackColor = _cfg.IsDark ? Color.FromArgb(53, 54, 58) : Color.White;
            _readerBtn.Invalidate();
        }

        private void PaintReaderIcon(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(_readerBtn.Width * 0.5f, _readerBtn.Height * 0.5f);
            g.ScaleTransform(_rdScale, _rdScale);
            g.TranslateTransform(-16.5f, -16.5f);
            bool dark = _cfg.IsDark;
            BrowserTab ct = (!_showingHome) ? CurrentTab() : null;
            bool on = (ct != null && ct.ReaderActive);
            Color ac = _cfg.AccentColor;
            Color bgCircle = on
                ? Color.FromArgb(dark ? 54 : 34, ac.R, ac.G, ac.B)
                : (_readerHover
                    ? (dark ? Color.FromArgb(72, 75, 80) : Color.FromArgb(232, 234, 237))
                    : (dark ? Color.FromArgb(41, 42, 45) : Color.FromArgb(241, 243, 244)));
            Color borderCol = on
                ? ac
                : (_readerHover
                    ? ac
                    : (dark ? Color.FromArgb(80, 84, 90) : Color.FromArgb(210, 213, 218)));
            Color fgCol = on
                ? (dark ? ControlPaint.Light(ac, 0.35f) : ac)
                : (dark ? Color.FromArgb(216, 222, 230) : Color.FromArgb(75, 82, 92));

            using (SolidBrush br = new SolidBrush(bgCircle))
                g.FillEllipse(br, 1, 1, 31, 31);
            using (Pen bp = new Pen(borderCol, 1.2f))
                g.DrawEllipse(bp, 1, 1, 31, 31);
            // Иконка открытой книги / статьи
            using (Pen kp = new Pen(fgCol, 1.6f))
            {
                kp.StartCap = LineCap.Round;
                kp.EndCap = LineCap.Round;
                kp.LineJoin = LineJoin.Round;
                // Левая страница
                g.DrawLines(kp, new PointF[] {
                    new PointF(16.5f, 11.5f),
                    new PointF(11.0f, 10.5f),
                    new PointF(9.5f, 11.5f),
                    new PointF(9.5f, 21.8f),
                    new PointF(16.5f, 22.8f)
                });
                // Правая страница
                g.DrawLines(kp, new PointF[] {
                    new PointF(16.5f, 11.5f),
                    new PointF(22.0f, 10.5f),
                    new PointF(23.5f, 11.5f),
                    new PointF(23.5f, 21.8f),
                    new PointF(16.5f, 22.8f)
                });
                // Корешок
                g.DrawLine(kp, 16.5f, 11.5f, 16.5f, 22.8f);
            }
        }

        private void UpdateTranslateBtn()
        {
            if (_translateBtn == null) return;
            _translateBtn.BackColor = _cfg.IsDark ? Color.FromArgb(53, 54, 58) : Color.White;
            _translateBtn.Invalidate();
        }

        private void PaintTranslateIcon(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            g.TranslateTransform(_translateBtn.Width * 0.5f, _translateBtn.Height * 0.5f);
            g.ScaleTransform(_trScale, _trScale);
            g.TranslateTransform(-16.5f, -16.5f);
            bool dark = _cfg.IsDark;
            BrowserTab ct = (!_showingHome) ? CurrentTab() : null;
            bool on = (ct != null && ct.Translated);
            Color ac = _cfg.AccentColor;
            Color bgCircle = on
                ? Color.FromArgb(dark ? 54 : 34, ac.R, ac.G, ac.B)
                : (_translateHover
                    ? (dark ? Color.FromArgb(72, 75, 80) : Color.FromArgb(232, 234, 237))
                    : (dark ? Color.FromArgb(41, 42, 45) : Color.FromArgb(241, 243, 244)));
            Color borderCol = (on || _translateHover)
                ? ac
                : (dark ? Color.FromArgb(80, 84, 90) : Color.FromArgb(210, 213, 218));
            Color fg = on
                ? (dark ? ControlPaint.Light(ac, 0.35f) : ac)
                : (dark ? Color.FromArgb(226, 230, 235) : Color.FromArgb(65, 70, 76));

            using (SolidBrush br = new SolidBrush(bgCircle)) g.FillEllipse(br, 1, 1, 31, 31);
            using (Pen bp = new Pen(borderCol, 1.2f)) g.DrawEllipse(bp, 1, 1, 31, 31);

            // Лаконичный значок перевода «A» + «文»
            using (Font f1 = new Font("Segoe UI", 9.2f, FontStyle.Bold))
            using (SolidBrush tb = new SolidBrush(fg))
            {
                g.DrawString("A", f1, tb, new PointF(7.2f, 8.0f));
            }
            using (Pen tp = new Pen(fg, 1.45f))
            {
                tp.StartCap = LineCap.Round; tp.EndCap = LineCap.Round;
                g.DrawLine(tp, 17.5f, 13.0f, 24.5f, 13.0f);
                g.DrawLine(tp, 21.0f, 10.6f, 21.0f, 13.0f);
                g.DrawLine(tp, 23.2f, 13.0f, 17.8f, 21.5f);
                g.DrawLine(tp, 18.8f, 15.6f, 23.8f, 21.5f);
            }
        }

        private void UpdateVpnBtnTheme()
        {
            if (_vpnBtn == null) return;
            _vpnBtn.BackColor = _cfg.IsDark ? Color.FromArgb(53, 54, 58) : Color.White;
            _vpnBtn.Invalidate();
            UpdateAdBlockBtn();
            UpdateReaderBtn();
            UpdateTranslateBtn();
            SyncMiniPlayerBgMusic();
            if (_antivirusBtn != null) { _antivirusBtn.BackColor = _vpnBtn.BackColor; _antivirusBtn.Invalidate(); }
            if (_downloadsBtn != null) { _downloadsBtn.BackColor = _vpnBtn.BackColor; _downloadsBtn.Invalidate(); }
            if (_passwordsBtn != null) { _passwordsBtn.BackColor = _vpnBtn.BackColor; _passwordsBtn.Invalidate(); }
            UpdateVpnPopoverState();
        }

        private void PaintAntivirusIcon(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(_antivirusBtn.Width * 0.5f, _antivirusBtn.Height * 0.5f);
            bool dark = _cfg.IsDark;
            bool on = _cfg.AntivirusEnabled;
            bool alert = BrowserAntivirus.AlertActive;
            float pulse = alert ? (0.5f + 0.5f * (float)Math.Sin(_avPulsePhase)) : 0f;
            float dynScale = _avSecScale * (alert ? (1.0f + 0.08f * pulse) : 1.0f);
            g.ScaleTransform(dynScale, dynScale);
            g.TranslateTransform(-16.5f, -16.5f);

            // Яркое пульсирующее красное кольцо при обнаружении угрозы / подозрительного файла!
            if (alert)
            {
                int ga = (int)(55 + 115 * pulse);
                using (SolidBrush halo = new SolidBrush(Color.FromArgb(ga, 239, 68, 68)))
                    g.FillEllipse(halo, -2f - 2f * pulse, -2f - 2f * pulse, 37f + 4f * pulse, 37f + 4f * pulse);
            }

            Color accentCol = alert ? Color.FromArgb(239, 68, 68) : Color.FromArgb(14, 165, 233);
            Color bgCircle = alert
                ? Color.FromArgb(215, 220, 38, 38)
                : (on
                    ? Color.FromArgb(dark ? 42 : 28, accentCol.R, accentCol.G, accentCol.B)
                    : (_antivirusHover
                        ? (dark ? Color.FromArgb(72, 75, 80) : Color.FromArgb(232, 234, 237))
                        : (dark ? Color.FromArgb(41, 42, 45) : Color.FromArgb(241, 243, 244))));
            Color borderCol = alert
                ? Color.FromArgb(254, 202, 202)
                : (on
                    ? (_antivirusHover ? Color.FromArgb(56, 189, 248) : accentCol)
                    : (_antivirusHover
                        ? _cfg.AccentColor
                        : (dark ? Color.FromArgb(80, 84, 90) : Color.FromArgb(210, 213, 218))));
            Color fgCol = alert
                ? Color.White
                : (on
                    ? (dark ? Color.FromArgb(56, 189, 248) : Color.FromArgb(2, 132, 199))
                    : (dark ? Color.FromArgb(190, 196, 204) : Color.FromArgb(95, 100, 108)));

            using (SolidBrush br = new SolidBrush(bgCircle))
                g.FillEllipse(br, 1, 1, 31, 31);
            using (Pen bp = new Pen(borderCol, alert ? 1.8f : 1.2f))
                g.DrawEllipse(bp, 1, 1, 31, 31);

            // Иконка антивируса: щит с защитным крестиком (при тревоге — восклицательный знак!)
            using (GraphicsPath sh = new GraphicsPath())
            {
                sh.AddLine(16.5f, 8.8f, 23.0f, 11.5f);
                sh.AddLine(23.0f, 11.5f, 23.0f, 16.0f);
                sh.AddBezier(23.0f, 16.0f, 23.0f, 20.2f, 20.1f, 23.0f, 16.5f, 24.4f);
                sh.AddBezier(16.5f, 24.4f, 12.9f, 23.0f, 10.0f, 20.2f, 10.0f, 16.0f);
                sh.AddLine(10.0f, 16.0f, 10.0f, 11.5f);
                sh.CloseFigure();
                using (Pen sp = new Pen(fgCol, 1.8f))
                {
                    sp.LineJoin = LineJoin.Round;
                    g.DrawPath(sp, sh);
                }
            }
            if (alert)
            {
                using (Pen cp = new Pen(Color.White, 2.0f))
                {
                    cp.StartCap = LineCap.Round;
                    cp.EndCap = LineCap.Round;
                    g.DrawLine(cp, 16.5f, 12.8f, 16.5f, 17.6f);
                }
                using (SolidBrush dot = new SolidBrush(Color.White))
                    g.FillEllipse(dot, 15.4f, 19.6f, 2.2f, 2.2f);
            }
            else
            {
                using (Pen cp = new Pen(fgCol, 1.8f))
                {
                    cp.StartCap = LineCap.Round;
                    cp.EndCap = LineCap.Round;
                    g.DrawLine(cp, 16.5f, 13.0f, 16.5f, 19.6f);
                    g.DrawLine(cp, 13.2f, 16.3f, 19.8f, 16.3f);
                }
            }
            if (BrowserAntivirus.Scanning && !alert)
            {
                using (SolidBrush sb = new SolidBrush(Color.FromArgb(56, 189, 248)))
                    g.FillEllipse(sb, 23, 2, 8, 8);
            }
        }

        private void PaintVpnIcon(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(_vpnBtn.Width * 0.5f, _vpnBtn.Height * 0.5f);
            g.ScaleTransform(_vpnScale, _vpnScale);
            g.TranslateTransform(-16.5f, -16.5f);
            bool dark = _cfg.IsDark;
            bool on = ProxyStore.Enabled;
            Color green = Color.FromArgb(16, 185, 129);
            Color bgCircle = on
                ? green
                : (_vpnHover
                    ? (dark ? Color.FromArgb(72, 75, 80) : Color.FromArgb(232, 234, 237))
                    : (dark ? Color.FromArgb(41, 42, 45) : Color.FromArgb(241, 243, 244)));
            Color borderCol = on
                ? green
                : (_vpnHover
                    ? _cfg.AccentColor
                    : (dark ? Color.FromArgb(80, 84, 90) : Color.FromArgb(210, 213, 218)));
            Color fgShield = on
                ? Color.White
                : (dark ? Color.FromArgb(226, 230, 235) : Color.FromArgb(65, 70, 76));

            using (SolidBrush br = new SolidBrush(bgCircle))
                g.FillEllipse(br, 1, 1, 31, 31);
            using (Pen bp = new Pen(borderCol, 1.2f))
                g.DrawEllipse(bp, 1, 1, 31, 31);

            // Векторный щит (VPN) по центру круга
            using (GraphicsPath sh = new GraphicsPath())
            {
                sh.AddLine(16.5f, 8.5f, 23.5f, 11.4f);
                sh.AddLine(23.5f, 11.4f, 23.5f, 16.2f);
                sh.AddBezier(23.5f, 16.2f, 23.5f, 20.6f, 20.4f, 23.5f, 16.5f, 25.0f);
                sh.AddBezier(16.5f, 25.0f, 12.6f, 23.5f, 9.5f, 20.6f, 9.5f, 16.2f);
                sh.AddLine(9.5f, 16.2f, 9.5f, 11.4f);
                sh.CloseFigure();

                using (Pen sp = new Pen(fgShield, 1.7f))
                {
                    sp.LineJoin = LineJoin.Round;
                    g.DrawPath(sp, sh);
                }
            }
            if (on)
            {
                using (Pen ck = new Pen(Color.White, 1.7f))
                {
                    ck.StartCap = LineCap.Round;
                    ck.EndCap = LineCap.Round;
                    ck.LineJoin = LineJoin.Round;
                    g.DrawLines(ck, new PointF[]
                    {
                        new PointF(13.5f, 16.8f),
                        new PointF(15.6f, 19.0f),
                        new PointF(19.8f, 14.5f)
                    });
                }
            }
        }

        private void ChooseCustomAvatar()
        {
            if (_profile == null) return;
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Title = "Выберите фото профиля";
                dlg.Filter = "Изображения|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif";
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    AuthService.SaveCustomAvatar(dlg.FileName, _profile);
                    UpdateAvatarUI();
                    string smallAv = AuthService.BuildSmallAvatarDataUri(_profile);
                    if (_homeReady && _homeView != null && !_homeView.IsDisposed)
                    {
                        try
                        {
                            Dictionary<string, object> ap = new Dictionary<string, object>();
                            ap["type"] = "my_avatar";
                            ap["dataUri"] = smallAv;
                            _homeView.CoreWebView2.PostWebMessageAsJson(new JavaScriptSerializer().Serialize(ap));
                        }
                        catch { }
                    }
                    string uCopy = _profile.Username ?? "";
                    string nCopy = _profile.Name ?? uCopy;
                    if (!string.IsNullOrEmpty(uCopy))
                        Task.Factory.StartNew(delegate { ChatBackend.RegisterOrTouchUser(uCopy, nCopy, smallAv); });
                }
            }
        }

        private static string FormatUnreadWord(int n)
        {
            int mod100 = n % 100;
            int mod10 = n % 10;
            if (mod100 >= 11 && mod100 <= 14) return "новых сообщ.";
            if (mod10 == 1) return "новое сообщ.";
            return "новых сообщ.";
        }

        private void UpdateTrayTooltip(int count)
        {
            if (count < 0) count = 0;
            _chatUnreadCount = count;
            if (_trayIcon == null) return;
            string tip = count > 0
                ? (AppName + " — " + (count > 99 ? "99+" : count.ToString()) + " " + FormatUnreadWord(count))
                : AppName;
            if (tip.Length > 63) tip = tip.Substring(0, 63);
            try { _trayIcon.Text = tip; } catch { }
        }

        private void ResetChatNotifyState()
        {
            _lastNotifiedMsgId = 0;
            _chatPollSeeded = false;
            _lastNotifyPeer = "";
            UpdateTrayTooltip(0);
        }

        private void OpenChatFromNotification()
        {
            if (WindowState == FormWindowState.Minimized)
                WindowState = FormWindowState.Normal;
            Show();
            Activate();
            if (_profile == null) return;
            ShowHome();
            string peer = _lastNotifyPeer;
            if (_homeReady && _homeView != null && !_homeView.IsDisposed)
            {
                BeginInvoke((Action)(delegate
                {
                    try
                    {
                        string peerJs = new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(peer ?? "");
                        _homeView.CoreWebView2.ExecuteScriptAsync("if(window.openChatFromNotify)window.openChatFromNotify(" + peerJs + ");");
                    }
                    catch { }
                }));
            }
        }

        private void PollIncomingMessagesBackground()
        {
            if (_closing || IsDisposed || _chatPollBusy || _profile == null || _showingWelcome)
                return;
            string myUser = _profile.Username ?? "";
            if (!AuthService.IsValidUsername(myUser))
                return;
            _chatPollBusy = true;
            Task.Factory.StartNew(delegate
            {
                try
                {
                    bool ok;
                    List<OnlineMessage> msgs = ChatBackend.FetchAllForUser(myUser, out ok);
                    if (!ok || _closing || IsDisposed) return;

                    OnlineMessage newestIncoming = null;
                    long maxInId = 0;
                    for (int i = 0; i < msgs.Count; i++)
                    {
                        OnlineMessage m = msgs[i];
                        if (!string.Equals(m.FromUser, myUser, StringComparison.OrdinalIgnoreCase))
                        {
                            if (m.Id > maxInId)
                            {
                                maxInId = m.Id;
                                newestIncoming = m;
                            }
                        }
                    }

                    if (!_chatPollSeeded)
                    {
                        _lastNotifiedMsgId = maxInId;
                        _chatPollSeeded = true;
                        return;
                    }

                    if (newestIncoming != null && maxInId > _lastNotifiedMsgId)
                    {
                        long prevLastId = _lastNotifiedMsgId;
                        int newDelta = 0;
                        for (int i = 0; i < msgs.Count; i++)
                        {
                            OnlineMessage m = msgs[i];
                            if (!string.Equals(m.FromUser, myUser, StringComparison.OrdinalIgnoreCase) && m.Id > prevLastId)
                                newDelta++;
                        }
                        if (newDelta < 1) newDelta = 1;
                        _lastNotifiedMsgId = maxInId;
                        string fromUser = newestIncoming.FromUser;
                        string bodyText = newestIncoming.Body ?? "";
                        OnlineUser senderInfo = ChatBackend.GetUser(fromUser);
                        string senderLabel = (senderInfo != null && !string.IsNullOrEmpty(senderInfo.DisplayName) && !string.Equals(senderInfo.DisplayName, fromUser, StringComparison.OrdinalIgnoreCase))
                            ? (senderInfo.DisplayName + " (@" + fromUser + ")")
                            : ("@" + fromUser);
                        string preview = bodyText.Length > 120 ? (bodyText.Substring(0, 117) + "…") : bodyText;

                        BeginInvoke((Action)(delegate
                        {
                            if (_closing || IsDisposed) return;
                            _lastNotifyPeer = fromUser;
                            if (!_showingHome)
                                UpdateTrayTooltip(_chatUnreadCount + newDelta);
                            if (_chatSoundEnabled)
                                ChatBackend.PlayNotificationChime();
                            try
                            {
                                _trayIcon.ShowBalloonTip(5000, "Сообщение от " + senderLabel, preview, ToolTipIcon.Info);
                            }
                            catch { }
                        }));
                    }
                }
                catch { }
                finally
                {
                    _chatPollBusy = false;
                }
            });
        }

        private void SwitchToAccount(UserProfile next)
        {
            if (next == null) return;
            _profile = next;
            ResetChatNotifyState();
            AuthService.SaveProfile(next);
            UpdateAvatarUI();
            if (!string.IsNullOrEmpty(next.Username))
            {
                string uCopy = next.Username;
                string nCopy = next.Name;
                Task.Factory.StartNew(delegate { ChatBackend.RegisterOrTouchUser(uCopy, nCopy); });
            }
            if (_homeReady && _homeView != null && !_homeView.IsDisposed)
                RefreshHomeContent();
        }

        private void ShowProfileMenu(object sender, EventArgs e)
        {
            if (_profile == null) return;
            List<UserProfile> saved = AuthService.LoadSavedProfiles();
            List<UserProfile> others = new List<UserProfile>();
            string curEmail = _profile.Email ?? "";
            string curName = _profile.Name ?? "";
            for (int i = 0; i < saved.Count; i++)
            {
                UserProfile sp = saved[i];
                bool isCurrent = (!string.IsNullOrEmpty(curEmail) && string.Equals(sp.Email, curEmail, StringComparison.OrdinalIgnoreCase))
                    || (string.IsNullOrEmpty(curEmail) && string.Equals(sp.Name, curName, StringComparison.OrdinalIgnoreCase));
                if (!isCurrent) others.Add(sp);
            }
            if (_vpnPopover != null && _vpnPopover.IsOpen)
                _vpnPopover.HideSmooth();
            _profilePopover.ToggleFromAnchor(_avatarBtn, this, _profile, others, _cfg.IsDark, _cfg.AccentColor);
        }

        private void OpenAccountSettingsDialog()
        {
            if (_profile == null) return;
            using (AccountSettingsDialog dlg = new AccountSettingsDialog(
                _profile,
                _chatSoundEnabled,
                _cfg.IsDark,
                _cfg.AccentColor,
                delegate { ChooseCustomAvatar(); },
                delegate { ChatBackend.PlayNotificationChime(); }))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    if (dlg.DeleteRequested)
                    {
                        AuthService.DeleteAccount(_profile);
                        _profile = null;
                        ResetChatNotifyState();
                        UpdateAvatarUI();
                        BeginInvoke((Action)(async delegate { await ShowWelcomeAsync(""); }));
                        return;
                    }
                    bool changedProfile = false;
                    bool changedUsername = false;

                    string newName = (dlg.ResultName ?? "").Trim();
                    string oldLogin = _profile.Login ?? "";
                    string oldName = _profile.Name ?? "";
                    if (newName.Length > 0 && !string.Equals(newName, oldName, StringComparison.Ordinal))
                    {
                        bool isTlAcct = string.Equals(_profile.Provider, "terralume", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(_profile.Provider, "google", StringComparison.OrdinalIgnoreCase)
                            || !string.IsNullOrEmpty(oldLogin);
                        if (isTlAcct)
                        {
                            if (AuthService.GetLoginNextChangeMs(_profile) <= 0 && AuthService.IsValidLogin(newName))
                            {
                                string newLoginNorm = newName.ToLowerInvariant();
                                _profile.Name = newName;
                                _profile.Login = newLoginNorm;
                                _profile.LoginChangedAtMs = AuthService.NowUnixMs();
                                AuthService.UpdateAccountLogin(oldLogin, _profile.Email, newName);
                                changedProfile = true;
                            }
                        }
                        else
                        {
                            _profile.Name = newName;
                            changedProfile = true;
                        }
                    }

                    string cleanUser = AuthService.NormalizeUsername(dlg.ResultUsername ?? "");
                    string curUser = _profile.Username ?? "";
                    if (!string.IsNullOrEmpty(cleanUser)
                        && !string.Equals(cleanUser, curUser, StringComparison.OrdinalIgnoreCase)
                        && AuthService.IsValidUsername(cleanUser)
                        && !AuthService.IsSameAsLogin(_profile, cleanUser)
                        && AuthService.GetUsernameNextChangeMs(_profile) <= 0)
                    {
                        _profile.Username = cleanUser;
                        _profile.NeedsMessengerUsername = false;
                        _profile.UsernameChangedAtMs = AuthService.NowUnixMs();
                        changedProfile = true;
                        changedUsername = true;
                    }

                    _chatSoundEnabled = dlg.ResultSoundEnabled;

                    if (changedProfile)
                    {
                        AuthService.SaveProfile(_profile);
                        if (changedUsername)
                        {
                            ResetChatNotifyState();
                            string uCopy = _profile.Username;
                            string nCopy = _profile.Name;
                            Task.Factory.StartNew(delegate { ChatBackend.RegisterOrTouchUser(uCopy, nCopy); });
                        }
                        else
                        {
                            string uCopy = _profile.Username;
                            string nCopy = _profile.Name;
                            if (!string.IsNullOrEmpty(uCopy))
                                Task.Factory.StartNew(delegate { ChatBackend.RegisterOrTouchUser(uCopy, nCopy); });
                        }
                        UpdateAvatarUI();
                        if (_homeReady && _homeView != null && !_homeView.IsDisposed)
                        {
                            try
                            {
                                List<SuggestItem> recent = HistoryStore.Match("", 40);
                                _homeView.CoreWebView2.NavigateToString(SearchEngine.RenderHomeHtml(_cfg, _pinnedItems, recent, _profile));
                            }
                            catch { }
                        }
                    }

                    if (_homeReady && _homeView != null && !_homeView.IsDisposed)
                    {
                        try
                        {
                            System.Web.Script.Serialization.JavaScriptSerializer js = new System.Web.Script.Serialization.JavaScriptSerializer();
                            Dictionary<string, object> snd = new Dictionary<string, object>();
                            snd["type"] = "sound_state";
                            snd["enabled"] = _chatSoundEnabled;
                            _homeView.CoreWebView2.PostWebMessageAsJson(js.Serialize(snd));
                        }
                        catch { }
                    }
                }
                else
                {
                    UpdateAvatarUI();
                }
            }
        }

        private void UpdateAvatarUI()
        {
            if (_profile == null) return;
            Image old = _avatarBtn.Image;
            _avatarBtn.Image = AuthService.LoadAvatarBitmap(_profile, 38, _cfg.AccentColor);
            if (old != null) old.Dispose();
            string header = string.IsNullOrEmpty(_profile.Username)
                ? (string.IsNullOrEmpty(_profile.Email) ? _profile.Name : (_profile.Name + " (" + _profile.Email + ")"))
                : (_profile.Name + " (@" + _profile.Username + ")");
            string subText = !string.IsNullOrEmpty(_profile.Username)
                ? ("@" + _profile.Username)
                : (!string.IsNullOrEmpty(_profile.Login) ? _profile.Login : (!string.IsNullOrEmpty(_profile.Name) ? _profile.Name : _profile.Email));
            _avatarEmailLbl.Text = subText;
            ToolTip tt = new ToolTip();
            tt.SetToolTip(_avatarBtn, header);
            tt.SetToolTip(_avatarEmailLbl, header);
            LayoutSearchRow();
        }

        private async void SignOutUser()
        {
            AuthService.SignOut();
            _profile = null;
            ResetChatNotifyState();
            for (int i = _tabs.Count - 1; i >= 0; i--)
            {
                _contentHost.Controls.Remove(_tabs[i].View);
                _tabs[i].View.Dispose();
                _tabs.RemoveAt(i);
                _tabStrip.RemoveTab(i);
            }
            await ShowWelcomeAsync("");
        }

        private async Task EnsureHomeViewAsync()
        {
            if (_homeView != null || _env == null) return;
            _homeView = new WebView2();
            _homeView.Dock = DockStyle.Fill;
            _homeView.DefaultBackgroundColor = _cfg.IsDark ? Color.FromArgb(28, 29, 32) : Color.FromArgb(248, 250, 252);
            _homeView.Visible = false;
            _homeView.KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.F11)
                {
                    e.Handled = true;
                    ToggleFullscreen();
                }
            };
            _contentHost.Controls.Add(_homeView);

            await _homeView.EnsureCoreWebView2Async(_env);
            if (_closing || _homeView.IsDisposed) return;

            _homeReady = true;
            CoreWebView2 core = _homeView.CoreWebView2;
            core.Profile.PreferredColorScheme = _cfg.IsDark
                ? CoreWebView2PreferredColorScheme.Dark
                : CoreWebView2PreferredColorScheme.Light;
            core.Settings.AreDefaultContextMenusEnabled = true;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;

            core.WebMessageReceived += delegate (object s, CoreWebView2WebMessageReceivedEventArgs args)
            {
                OnHomeWebMessage(args.TryGetWebMessageAsString());
            };

            // Любой переход или поиск со страницы Главная открывается в отдельной вкладке!
            core.NavigationStarting += delegate (object s, CoreWebView2NavigationStartingEventArgs args)
            {
                string target = args.Uri ?? "";
                if (target.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ||
                    target.StartsWith("about:", StringComparison.OrdinalIgnoreCase))
                    return;
                args.Cancel = true;
                if (string.Equals(target.TrimEnd('/'), HomeUrl, StringComparison.OrdinalIgnoreCase))
                    return;
                BeginInvoke((Action)(delegate { AddTab(target, true); }));
            };

            core.NewWindowRequested += delegate (object s, CoreWebView2NewWindowRequestedEventArgs args)
            {
                args.Handled = true;
                string target = args.Uri;
                if (!string.IsNullOrEmpty(target))
                    BeginInvoke((Action)(delegate { AddTab(target, true); }));
            };
        }

        private static string GetMediaSiteLabel(string url)
        {
            string dom = FaviconResolver.GetDomain(url ?? "").ToLowerInvariant();
            if (dom.Contains("music.yandex")) return "Яндекс Музыка";
            if (dom.Contains("youtube")) return "YouTube";
            if (dom.Contains("vk.com") || dom.Contains("vk.ru") || dom.Contains("vkvideo")) return "VK Музыка";
            if (dom.Contains("spotify")) return "Spotify";
            if (dom.Contains("soundcloud")) return "SoundCloud";
            if (dom.Contains("twitch")) return "Twitch";
            if (dom.Contains("rutube")) return "RuTube";
            return string.IsNullOrEmpty(dom) ? "Браузер" : dom;
        }

        private CoreWebView2Environment _bgmEnv;

        private async void EnsureCustomAudioInitAsync(string bootQuery, Action onReady)
        {
            if (_customAudioReady && _customAudioView != null && !_customAudioView.IsDisposed)
            {
                if (onReady != null) onReady();
                return;
            }
            _pendingCustomAudioAction = onReady;
            if (_customAudioInitializing) return;
            _customAudioInitializing = true;
            try
            {
                CustomMusicStore.EnsureHostHtml();
                if (_bgmEnv == null)
                {
                    string bgmUserData = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "TerraLume", "webview2_bgm");
                    Directory.CreateDirectory(bgmUserData);
                    CoreWebView2EnvironmentOptions bOpts = new CoreWebView2EnvironmentOptions(
                        "--autoplay-policy=no-user-gesture-required"
                        + " --disable-background-media-suspend"
                        + " --disable-renderer-backgrounding"
                        + " --disable-extensions"
                        + " --no-first-run"
                        + " --disable-default-apps"
                        + " --disable-sync"
                        + " --proxy-server=http://127.0.0.1:" + _proxyBridge.Port
                        + " --proxy-bypass-list=<-loopback>");
                    _bgmEnv = await CoreWebView2Environment.CreateAsync(null, bgmUserData, bOpts);
                }
                if (_closing || IsDisposed) return;

                _customAudioView = new WebView2();
                _customAudioView.Size = new Size(240, 240);
                _customAudioView.Location = new Point(-3000, -3000);
                _customAudioView.TabStop = false;
                Controls.Add(_customAudioView);

                await _customAudioView.EnsureCoreWebView2Async(_bgmEnv);
                if (_closing || IsDisposed || _customAudioView == null || _customAudioView.IsDisposed) return;
                _customAudioView.CoreWebView2.IsMuted = false;
                _customAudioView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                    "tl-bgm.local",
                    CustomMusicStore.MusicDir,
                    CoreWebView2HostResourceAccessKind.Allow);
                _customAudioView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
                _customAudioView.CoreWebView2.Settings.AreDevToolsEnabled = false;

                TaskCompletionSource<bool> navTcs = new TaskCompletionSource<bool>();
                _customAudioView.CoreWebView2.NavigationCompleted += delegate
                {
                    navTcs.TrySetResult(true);
                };
                string navUrl = "https://tl-bgm.local/host.html" + (string.IsNullOrEmpty(bootQuery) ? "" : ("?" + bootQuery));
                _customAudioView.CoreWebView2.Navigate(navUrl);
                await Task.WhenAny(navTcs.Task, Task.Delay(5000));
                if (_closing || IsDisposed || _customAudioView == null || _customAudioView.IsDisposed) return;
                _customAudioReady = true;
                Action act = _pendingCustomAudioAction;
                _pendingCustomAudioAction = null;
                if (act != null) act();
                else if (!_cfg.BgMusicEnabled || !CustomMusicStore.IsCustomId(_cfg.BgMusicTrack))
                    try { _customAudioView.CoreWebView2.ExecuteScriptAsync("if(window.tlBgm)window.tlBgm.pause();"); } catch { }
            }
            catch { }
            finally
            {
                _customAudioInitializing = false;
            }
        }

        private void PlayCustomBgMusicUrl(string trackId, string url, double vol, bool sameTrack)
        {
            string vJs = vol.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            if (!_customAudioReady && !_customAudioInitializing && !string.IsNullOrEmpty(url))
            {
                _customAudioLoadedId = trackId;
                string q = "file=" + Uri.EscapeDataString(url) + "&vol=" + vJs;
                EnsureCustomAudioInitAsync(q, null);
                return;
            }
            EnsureCustomAudioInitAsync(null, delegate
            {
                if (_closing || IsDisposed || !_customAudioReady || _customAudioView == null || _customAudioView.IsDisposed) return;
                if (!_cfg.BgMusicEnabled || !string.Equals(_cfg.BgMusicTrack, trackId, StringComparison.OrdinalIgnoreCase)) return;
                JavaScriptSerializer jss = new JavaScriptSerializer();
                string uJs = jss.Serialize(url);
                bool reuse = sameTrack && string.Equals(_customAudioLoadedId, trackId, StringComparison.OrdinalIgnoreCase);
                _customAudioLoadedId = trackId;
                string js = "if(window.tlBgm)window.tlBgm.playFile(" + uJs + "," + vJs + "," + (reuse ? "true" : "false") + ");";
                try { _customAudioView.CoreWebView2.ExecuteScriptAsync(js); } catch { }
            });
        }

        private void PlayCustomBgMusicYouTube(string trackId, string videoId, double vol, bool sameTrack)
        {
            string vJs = vol.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            // Мгновенный старт YouTube iframe сразу при загрузке host.html (без ожидания NavigationCompleted и iframe_api!)
            if (!_customAudioReady && !_customAudioInitializing && !string.IsNullOrEmpty(videoId))
            {
                _customAudioLoadedId = trackId;
                string q = "yt=" + Uri.EscapeDataString(videoId) + "&vol=" + vJs;
                EnsureCustomAudioInitAsync(q, null);
                return;
            }
            EnsureCustomAudioInitAsync(null, delegate
            {
                if (_closing || IsDisposed || !_customAudioReady || _customAudioView == null || _customAudioView.IsDisposed) return;
                if (!_cfg.BgMusicEnabled || !string.Equals(_cfg.BgMusicTrack, trackId, StringComparison.OrdinalIgnoreCase)) return;
                JavaScriptSerializer jss = new JavaScriptSerializer();
                string idJs = jss.Serialize(videoId);
                bool reuse = sameTrack && string.Equals(_customAudioLoadedId, trackId, StringComparison.OrdinalIgnoreCase);
                _customAudioLoadedId = trackId;
                string js = "if(window.tlBgm)window.tlBgm.playYt(" + idJs + "," + vJs + "," + (reuse ? "true" : "false") + ");";
                try { _customAudioView.CoreWebView2.ExecuteScriptAsync(js); } catch { }
            });
        }

        private void PlayCustomBgMusicTrack(CustomMusicTrack ct, bool forceRefreshYt)
        {
            if (ct == null) return;
            int seq = ++_customAudioPlaySeq;
            double vol = Math.Max(0.0, Math.Min(1.0, _cfg.BgMusicVolume / 100.0));
            bool alreadyLoaded = !forceRefreshYt && string.Equals(_customAudioLoadedId, ct.Id, StringComparison.OrdinalIgnoreCase);

            string ytId = ct.IsUrl ? CustomMusicStore.ExtractYouTubeId(ct.Source) : null;
            if (!string.IsNullOrEmpty(ytId))
            {
                // Сразу запускаем фоновое воспроизведение без открытия YouTube-вкладок
                PlayCustomBgMusicYouTube(ct.Id, ytId, vol, alreadyLoaded);

                // Если название ещё не подтянулось (равно ID), обновим его асинхронно
                bool needTitle = string.IsNullOrEmpty(ct.Title) || string.Equals(ct.Title, ytId, StringComparison.OrdinalIgnoreCase);
                if (needTitle)
                {
                    Task.Run(delegate
                    {
                        string resolvedTitle;
                        if (CustomMusicStore.TryFetchYouTubeTitle(ytId, out resolvedTitle) && !string.IsNullOrEmpty(resolvedTitle))
                        {
                            try
                            {
                                if (_closing || IsDisposed) return;
                                BeginInvoke((Action)(delegate
                                {
                                    if (_closing || IsDisposed || seq != _customAudioPlaySeq) return;
                                    if (CustomMusicStore.UpdateTitle(ct.Id, resolvedTitle))
                                    {
                                        BrowserTab cur = CurrentTab();
                                        if (cur != null && cur.LogicalUrl != null && cur.LogicalUrl.StartsWith(SettingsUrl, StringComparison.OrdinalIgnoreCase))
                                            ApplyThemeToUI(true, "custom", "music");
                                    }
                                }));
                            }
                            catch { }
                        }
                    });
                }
                return;
            }

            string url = CustomMusicStore.GetPlayableUrl(ct);
            PlayCustomBgMusicUrl(ct.Id, url, vol, alreadyLoaded);
        }

        private void ApplyAnyBgMusic(bool enabled)
        {
            if (!enabled)
            {
                _customAudioPlaySeq++;
                BgMusicEngine.Stop();
                if (_customAudioReady && _customAudioView != null && !_customAudioView.IsDisposed)
                    try { _customAudioView.CoreWebView2.ExecuteScriptAsync("if(window.tlBgm)window.tlBgm.pause();"); } catch { }
                return;
            }

            if (CustomMusicStore.IsCustomId(_cfg.BgMusicTrack))
            {
                CustomMusicTrack ct = CustomMusicStore.Get(_cfg.BgMusicTrack);
                if (ct == null)
                {
                    _cfg.BgMusicTrack = "aurora";
                    BgMusicEngine.Apply(true, _cfg.BgMusicTrack, _cfg.BgMusicVolume);
                    return;
                }
                BgMusicEngine.Stop();
                PlayCustomBgMusicTrack(ct, false);
            }
            else
            {
                _customAudioPlaySeq++;
                if (_customAudioReady && _customAudioView != null && !_customAudioView.IsDisposed)
                    try { _customAudioView.CoreWebView2.ExecuteScriptAsync("if(window.tlBgm)window.tlBgm.pause();"); } catch { }
                BgMusicEngine.Apply(true, _cfg.BgMusicTrack, _cfg.BgMusicVolume);
            }
        }

        private void SetAnyBgMusicVolume(int volPercent)
        {
            BgMusicEngine.SetVolume(volPercent);
            if (_customAudioReady && _customAudioView != null && !_customAudioView.IsDisposed)
            {
                string vJs = Math.Max(0.0, Math.Min(1.0, volPercent / 100.0)).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
                try { _customAudioView.CoreWebView2.ExecuteScriptAsync("if(window.tlBgm)window.tlBgm.setVolume(" + vJs + ");"); } catch { }
            }
        }

        private List<string> GetAllBgMusicIds()
        {
            List<string> ids = new List<string>();
            List<CustomMusicTrack> cust = CustomMusicStore.GetAll();
            for (int i = 0; i < cust.Count; i++) ids.Add(cust[i].Id);
            for (int i = 0; i < BgMusicCatalog.All.Count; i++) ids.Add(BgMusicCatalog.All[i].Id);
            return ids;
        }

        private async void PollCustomBgAudioAsync()
        {
            if (!_customAudioReady || _customAudioView == null || _customAudioView.IsDisposed) return;
            if (!CustomMusicStore.IsCustomId(_cfg.BgMusicTrack)) return;
            try
            {
                string raw = await _customAudioView.CoreWebView2.ExecuteScriptAsync(
                    "(function(){return window.tlBgm?window.tlBgm.state():null;})()");
                if (string.IsNullOrEmpty(raw) || raw == "null") return;
                JavaScriptSerializer jss = new JavaScriptSerializer();
                Dictionary<string, object> d = jss.DeserializeObject(raw) as Dictionary<string, object>;
                if (d == null) return;
                object oc, od;
                if (d.TryGetValue("cur", out oc) && oc != null) _customAudioCur = Convert.ToDouble(oc);
                if (d.TryGetValue("dur", out od) && od != null) _customAudioDur = Convert.ToDouble(od);
                SyncMiniPlayerBgMusic();
            }
            catch { }
        }

        private void MiniPlayerAction(string cmd)
        {
            if (_mediaTab != null && _tabs.Contains(_mediaTab) && _mediaTab.Ready && !_mediaTab.View.IsDisposed)
            {
                HandleMediaCommandAsync(cmd, 0);
                return;
            }
            if (_cfg.BgMusicEnabled || _bgMusicPausedByBar)
            {
                if (cmd == "play_pause")
                {
                    if (_cfg.BgMusicEnabled)
                    {
                        _cfg.BgMusicEnabled = false;
                        _bgMusicPausedByBar = true;
                        ApplyAnyBgMusic(false);
                    }
                    else
                    {
                        _cfg.BgMusicEnabled = true;
                        _bgMusicPausedByBar = false;
                        ApplyAnyBgMusic(true);
                    }
                    _cfg.Save();
                    SyncMiniPlayerBgMusic();
                }
                else if (cmd == "prev" || cmd == "next")
                {
                    List<string> ids = GetAllBgMusicIds();
                    if (ids.Count == 0) return;
                    int delta = (cmd == "next") ? 1 : -1;
                    int curIdx = 0;
                    for (int i = 0; i < ids.Count; i++)
                        if (string.Equals(ids[i], _cfg.BgMusicTrack, StringComparison.OrdinalIgnoreCase))
                        { curIdx = i; break; }
                    int nextIdx = (curIdx + delta + ids.Count) % ids.Count;
                    _cfg.BgMusicTrack = ids[nextIdx];
                    _customAudioCur = 0;
                    _customAudioDur = 0;
                    _cfg.BgMusicEnabled = true;
                    _bgMusicPausedByBar = false;
                    _cfg.Save();
                    ApplyAnyBgMusic(true);
                    SyncMiniPlayerBgMusic();
                }
                else if (cmd == "open_tab")
                {
                    OpenSettings();
                }
            }
        }

        private void SyncMiniPlayerBgMusic()
        {
            if (_miniPlayer == null || IsDisposed) return;
            if (_mediaTab != null && _tabs.Contains(_mediaTab) && !_mediaDismissed) return;
            // Мини-плеер в верхней панели показываем только для вкладок с медиа, НЕ для фоновой музыки
            _miniPlayer.UpdateState(_cfg.IsDark, _cfg.AccentColor, "", "", "", 0, 0, false, false);
            if (_miniPlayerWasVis)
            {
                _miniPlayerWasVis = false;
                LayoutSearchRow();
            }
        }

        private void PushMediaInactive()
        {
            _mediaIsVideo = false;
            UndockMediaStage(true);
            SyncMiniPlayerBgMusic();
            if (!_homeReady || _homeView == null || _homeView.IsDisposed) return;
            try
            {
                _homeView.CoreWebView2.PostWebMessageAsJson("{\"type\":\"media_state\",\"active\":false}");
            }
            catch { }
        }

        private async void PollActiveMediaTabAsync()
        {
            if (_closing || IsDisposed || _mediaPollBusy)
                return;
            bool homeVis = (_homeReady && _homeView != null && !_homeView.IsDisposed && _homeView.Visible);

            // Ищем активную вкладку со звуком (Яндекс Музыка, YouTube, VK и т.д.)
            if (_mediaTab != null && (!_tabs.Contains(_mediaTab) || !_mediaTab.Ready || _mediaTab.View.IsDisposed))
            {
                UndockMediaStage(false);
                _mediaTab = null;
            }

            bool curPlaying = false;
            if (_mediaTab != null)
            {
                try { curPlaying = _mediaTab.View.CoreWebView2.IsDocumentPlayingAudio; } catch { curPlaying = false; }
            }
            // Если текущая медиа-вкладка уже пристыкована с видео и просто стоит на паузе — не отпускаем её
            bool keepDockedPaused = (_mediaTab != null && _mediaIsVideo && _stageDockedTab == _mediaTab && !_mediaDismissed && homeVis);
            if (!curPlaying && !keepDockedPaused)
            {
                for (int i = 0; i < _tabs.Count; i++)
                {
                    BrowserTab t = _tabs[i];
                    if (t.Ready && !t.View.IsDisposed)
                    {
                        try
                        {
                            if (t.View.CoreWebView2.IsDocumentPlayingAudio)
                            {
                                if (_mediaTab != t) UndockMediaStage(true);
                                _mediaTab = t;
                                _mediaDismissed = false;
                                curPlaying = true;
                                break;
                            }
                        }
                        catch { }
                    }
                }
            }

            if (_mediaTab == null || _mediaDismissed)
            {
                UndockMediaStage(true);
                PushMediaInactive();
                return;
            }
            if (!homeVis)
                UndockMediaStage(true);

            BrowserTab target = _mediaTab;
            _mediaPollBusy = true;
            try
            {
                string raw = await target.View.CoreWebView2.ExecuteScriptAsync(MiniPlayerBar.MediaProbeScript);
                if (_closing || IsDisposed || _mediaTab != target)
                    return;
                if (string.IsNullOrEmpty(raw) || raw == "null")
                {
                    if (!curPlaying) { _mediaTab = null; PushMediaInactive(); }
                    return;
                }
                System.Web.Script.Serialization.JavaScriptSerializer js = new System.Web.Script.Serialization.JavaScriptSerializer();
                Dictionary<string, object> info = js.DeserializeObject(raw) as Dictionary<string, object>;
                if (info == null) return;

                bool hasEl = false;
                object oHas;
                if (info.TryGetValue("hasEl", out oHas) && oHas is bool) hasEl = (bool)oHas;
                bool paused = true;
                object oPaused;
                if (info.TryGetValue("paused", out oPaused) && oPaused is bool) paused = (bool)oPaused;
                bool isVideo = false;
                object oVid;
                if (info.TryGetValue("isVideo", out oVid) && oVid is bool) isVideo = (bool)oVid;
                bool playingNow = curPlaying || (hasEl && !paused);

                bool isMuted = false;
                try { isMuted = target.View.CoreWebView2.IsMuted; } catch { }
                object oTitle, oArtist, oArt, oCur, oDur, oVol;
                string title = info.TryGetValue("title", out oTitle) ? (Convert.ToString(oTitle) ?? "") : "";
                string artist = info.TryGetValue("artist", out oArtist) ? (Convert.ToString(oArtist) ?? "") : "";
                string artwork = info.TryGetValue("artwork", out oArt) ? (Convert.ToString(oArt) ?? "") : "";
                double cur = 0, dur = 0, vol = 1;
                if (info.TryGetValue("cur", out oCur) && oCur != null) try { cur = Convert.ToDouble(oCur); } catch { }
                if (info.TryGetValue("dur", out oDur) && oDur != null) try { dur = Convert.ToDouble(oDur); } catch { }
                if (info.TryGetValue("vol", out oVol) && oVol != null) try { vol = Convert.ToDouble(oVol); } catch { }

                string siteLabel = GetMediaSiteLabel(target.LogicalUrl);
                string dispTitle = string.IsNullOrEmpty(title) ? target.Title : title;
                if (_miniPlayer != null && !_miniPlayer.IsDisposed)
                {
                    _miniPlayer.UpdateState(_cfg.IsDark, _cfg.AccentColor, dispTitle, string.IsNullOrEmpty(artist) ? siteLabel : artist, artwork, cur, dur, playingNow, false);
                    bool wantVis = _miniPlayer.HasContent;
                    if (wantVis != _miniPlayerWasVis)
                    {
                        _miniPlayerWasVis = wantVis;
                        LayoutSearchRow();
                    }
                }

                if (!homeVis) return;

                _stageSiteLabel = siteLabel;
                if (_stageHdrLbl != null && !_stageHdrLbl.IsDisposed)
                    _stageHdrLbl.Text = "⠿  " + siteLabel + " · Открыть вкладку ↗";
                _mediaIsVideo = isVideo;
                SyncMediaStage(true);
                if (isVideo)
                    TryBoostTabVideoQualityAsync(target, false);

                Dictionary<string, object> payload = new Dictionary<string, object>();
                payload["type"] = "media_state";
                payload["active"] = true;
                payload["playing"] = playingNow;
                payload["muted"] = isMuted;
                payload["isVideo"] = isVideo;
                payload["title"] = dispTitle;
                payload["artist"] = artist;
                payload["artwork"] = artwork;
                payload["site"] = siteLabel;
                payload["cur"] = cur;
                payload["dur"] = dur;
                payload["vol"] = vol;
                _homeView.CoreWebView2.PostWebMessageAsJson(js.Serialize(payload));
            }
            catch { }
            finally
            {
                _mediaPollBusy = false;
            }
        }

        private Rectangle ComputeStagePixelRect()
        {
            if (!_stageHasNormRect || _homeView == null || _homeView.IsDisposed) return Rectangle.Empty;
            int hw = _homeView.Width;
            int hh = _homeView.Height;
            if (hw < 80 || hh < 80) return Rectangle.Empty;
            int x = _homeView.Left + (int)Math.Round(_stageNormX * hw);
            int y = _homeView.Top + (int)Math.Round(_stageNormY * hh);
            int w = (int)Math.Round(_stageNormW * hw);
            int h = (int)Math.Round(_stageNormH * hh);
            if (w < 80 || h < 45) return Rectangle.Empty;
            return new Rectangle(x, y, w, h);
        }

        private static void ApplyRoundedStageRegion(Control c, int radius)
        {
            if (c == null || c.IsDisposed) return;
            int w = c.Width, h = c.Height;
            if (w < 8 || h < 8) return;
            int r = Math.Min(radius, Math.Min(w / 2, h / 2));
            int d = r * 2;
            System.Drawing.Drawing2D.GraphicsPath path = new System.Drawing.Drawing2D.GraphicsPath();
            path.AddLine(0, 0, w, 0);
            path.AddLine(w, 0, w, h - r);
            path.AddArc(w - d, h - d, d, d, 0, 90);
            path.AddLine(w - r, h, r, h);
            path.AddArc(0, h - d, d, d, 90, 90);
            path.CloseFigure();
            Region old = c.Region;
            c.Region = new Region(path);
            path.Dispose();
            if (old != null) old.Dispose();
        }

        private int StageScale(int px)
        {
            return (int)Math.Round(px * (DeviceDpi / 96.0));
        }

        private static void ApplyTopRoundedRegion(Control c, int radius)
        {
            if (c == null || c.IsDisposed) return;
            int w = c.Width, h = c.Height;
            if (w < 8 || h < 8) return;
            int r = Math.Min(radius, Math.Min(w / 2, h));
            int d = r * 2;
            System.Drawing.Drawing2D.GraphicsPath path = new System.Drawing.Drawing2D.GraphicsPath();
            path.AddArc(0, 0, d, d, 180, 90);
            path.AddArc(w - d, 0, d, d, 270, 90);
            path.AddLine(w, h, 0, h);
            path.CloseFigure();
            Region old = c.Region;
            c.Region = new Region(path);
            path.Dispose();
            if (old != null) old.Dispose();
        }

        private void EnsureStageHeaderCreated()
        {
            if (_stageHdr != null && !_stageHdr.IsDisposed) return;
            _stageHdrH = StageScale(30);
            _stageHdr = new Panel
            {
                Height = _stageHdrH,
                BackColor = Color.FromArgb(16, 17, 22),
                Visible = false,
                Cursor = Cursors.SizeAll
            };

            _stageTogBtn = new Button
            {
                Text = "⌄",
                FlatStyle = FlatStyle.Flat,
                Width = StageScale(24),
                Height = StageScale(22),
                BackColor = Color.FromArgb(38, 40, 48),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                Cursor = Cursors.Hand,
                TabStop = false
            };
            _stageTogBtn.FlatAppearance.BorderSize = 0;
            _stageTogBtn.FlatAppearance.MouseOverBackColor = Color.FromArgb(68, 72, 86);
            _stageTogBtn.Click += delegate
            {
                _plStageCollapsed = true;
                UndockMediaStage(true);
                if (_homeReady && _homeView != null && !_homeView.IsDisposed)
                {
                    try { _homeView.CoreWebView2.ExecuteScriptAsync("if(window.tlSetStageHidden)window.tlSetStageHidden(true);"); } catch { }
                }
            };

            _stagePipBtn = new Button
            {
                Text = "⧉",
                FlatStyle = FlatStyle.Flat,
                Width = StageScale(24),
                Height = StageScale(22),
                BackColor = Color.FromArgb(38, 40, 48),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9f),
                Cursor = Cursors.Hand,
                TabStop = false
            };
            _stagePipBtn.FlatAppearance.BorderSize = 0;
            _stagePipBtn.FlatAppearance.MouseOverBackColor = Color.FromArgb(68, 72, 86);
            _stagePipBtn.Click += delegate { HandleMediaCommandAsync("pip", 0); };

            _stageHdrLbl = new Label
            {
                Text = "⠿  Видео · Открыть вкладку ↗",
                ForeColor = Color.FromArgb(228, 232, 238),
                BackColor = Color.Transparent,
                Font = new Font("Segoe UI", 8.75f, FontStyle.Bold),
                AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleLeft,
                Cursor = Cursors.SizeAll
            };

            EventHandler layoutHdr = delegate
            {
                if (_stageHdr == null || _stageHdr.IsDisposed) return;
                int bh = _stageTogBtn.Height;
                int by = (_stageHdr.Height - bh) / 2;
                int padR = StageScale(6);
                int gap = StageScale(4);
                _stageTogBtn.Location = new Point(_stageHdr.Width - padR - _stageTogBtn.Width, by);
                _stagePipBtn.Location = new Point(_stageTogBtn.Left - gap - _stagePipBtn.Width, by);
                _stageHdrLbl.Location = new Point(StageScale(10), 0);
                _stageHdrLbl.Size = new Size(Math.Max(40, _stagePipBtn.Left - StageScale(16)), _stageHdr.Height);
                ApplyTopRoundedRegion(_stageHdr, 14);
                ApplyTopRoundedRegion(_stageTogBtn, 11);
                ApplyTopRoundedRegion(_stagePipBtn, 11);
            };
            _stageHdr.Resize += layoutHdr;

            MouseEventHandler onDown = delegate (object s, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left || _stageDockedTab == null || _stageHdr == null) return;
                if (_stageSnapAnimTimer != null && _stageSnapAnimTimer.Enabled)
                {
                    _stageSnapAnimTimer.Stop();
                    _stageFreeActive = false;
                }
                _stageHdrDragging = true;
                _stageHdrMoved = false;
                _stageHdrDragStartScreen = Cursor.Position;
                _stageHdrStartLoc = _stageHdr.Location;
                _stageLastHotCorner = "";
                Control cap = s as Control;
                if (cap != null) cap.Capture = true;
            };
            MouseEventHandler onMove = delegate (object s, MouseEventArgs e)
            {
                if (!_stageHdrDragging || _stageDockedTab == null || _stageDockedTab.View.IsDisposed || _stageHdr == null) return;
                Point cur = Cursor.Position;
                int dx = cur.X - _stageHdrDragStartScreen.X;
                int dy = cur.Y - _stageHdrDragStartScreen.Y;
                if (!_stageHdrMoved)
                {
                    if (Math.Sqrt(dx * dx + dy * dy) < 5.0) return;
                    _stageHdrMoved = true;
                    _stageFreeActive = true;
                    NotifyHtmlDragState(true);
                }
                int totalH = _stageHdr.Height + _stageDockedTab.View.Height;
                int maxX = Math.Max(6, _contentHost.ClientSize.Width - _stageHdr.Width - 6);
                int maxY = Math.Max(6, _contentHost.ClientSize.Height - totalH - 6);
                int nx = Math.Max(6, Math.Min(maxX, _stageHdrStartLoc.X + dx));
                int ny = Math.Max(6, Math.Min(maxY, _stageHdrStartLoc.Y + dy));
                MoveStagePairAtomic(nx, ny);
                NotifyHtmlDragHighlight(nx + _stageHdr.Width / 2, ny + totalH / 2);
            };
            MouseEventHandler onUp = delegate (object s, MouseEventArgs e)
            {
                if (!_stageHdrDragging) return;
                _stageHdrDragging = false;
                Control cap = s as Control;
                if (cap != null) cap.Capture = false;
                if (!_stageHdrMoved)
                {
                    HandleMediaCommandAsync("open_tab", 0);
                    return;
                }
                NotifyHtmlDragState(false);
                if (_stageDockedTab == null || _stageDockedTab.View.IsDisposed || _stageHdr == null)
                {
                    _stageFreeActive = false;
                    return;
                }
                int cardW = _stageHdr.Width;
                int totalH = _stageHdr.Height + _stageDockedTab.View.Height;
                string bestCor;
                Point target = FindNearestCornerLocation(_stageHdr.Left, _stageHdr.Top, cardW, totalH, out bestCor);
                StartStageSnapAnimation(_stageHdr.Location, target, bestCor);
            };

            _stageHdr.MouseDown += onDown;
            _stageHdr.MouseMove += onMove;
            _stageHdr.MouseUp += onUp;
            _stageHdrLbl.MouseDown += onDown;
            _stageHdrLbl.MouseMove += onMove;
            _stageHdrLbl.MouseUp += onUp;

            _stageHdr.Controls.Add(_stageHdrLbl);
            _stageHdr.Controls.Add(_stagePipBtn);
            _stageHdr.Controls.Add(_stageTogBtn);
            _contentHost.Controls.Add(_stageHdr);
        }

        private void MoveStagePairAtomic(int x, int y)
        {
            if (_stageHdr == null || _stageHdr.IsDisposed || _stageDockedTab == null || _stageDockedTab.View == null || _stageDockedTab.View.IsDisposed)
                return;
            WebView2 v = _stageDockedTab.View;
            int vy = y + _stageHdr.Height;
            IntPtr hdwp = BeginDeferWindowPos(2);
            if (hdwp != IntPtr.Zero)
            {
                hdwp = DeferWindowPos(hdwp, _stageHdr.Handle, IntPtr.Zero, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
                if (hdwp != IntPtr.Zero)
                    hdwp = DeferWindowPos(hdwp, v.Handle, IntPtr.Zero, x, vy, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
                if (hdwp != IntPtr.Zero)
                    EndDeferWindowPos(hdwp);
            }
            else
            {
                _stageHdr.Location = new Point(x, y);
                v.Location = new Point(x, vy);
            }
        }

        private void SyncStagePairBounds(int x, int y, int w, int vidH)
        {
            if (_stageHdr == null || _stageHdr.IsDisposed || _stageDockedTab == null || _stageDockedTab.View == null || _stageDockedTab.View.IsDisposed)
                return;
            _stageHdr.Location = new Point(x, y);
            _stageDockedTab.View.Location = new Point(x, y + _stageHdr.Height);
            _stageLastBounds = new Rectangle(x, y + _stageHdr.Height, w, vidH);
        }

        private Point FindNearestCornerLocation(int curX, int curY, int cardW, int cardH, out string bestCorner)
        {
            int hw = Math.Max(cardW + 20, _contentHost.ClientSize.Width);
            int hh = Math.Max(cardH + 20, _contentHost.ClientSize.Height);
            int m = StageScale(18);
            int botC = StageScale(132);
            int botCorner = (hw <= StageScale(1680)) ? botC : m;

            string[] names = new string[] { "tl", "tr", "bl", "br", "center" };
            Point[] pts = new Point[]
            {
                new Point(m, m),
                new Point(Math.Max(m, hw - m - cardW), m),
                new Point(m, Math.Max(m, hh - botCorner - cardH)),
                new Point(Math.Max(m, hw - m - cardW), Math.Max(m, hh - botCorner - cardH)),
                new Point(Math.Max(m, (hw - cardW) / 2), Math.Max(m, hh - botC - cardH))
            };

            double cx = curX + cardW / 2.0;
            double cy = curY + cardH / 2.0;
            double bestD = double.MaxValue;
            int bestIdx = 4;
            for (int i = 0; i < names.Length; i++)
            {
                double dx = cx - (pts[i].X + cardW / 2.0);
                double dy = cy - (pts[i].Y + cardH / 2.0);
                double d = dx * dx + dy * dy;
                if (d < bestD) { bestD = d; bestIdx = i; }
            }
            bestCorner = names[bestIdx];
            return pts[bestIdx];
        }

        private void StartStageSnapAnimation(Point from, Point to, string corner)
        {
            _stageSnapFrom = from;
            _stageSnapTo = to;
            _stageSnapCorner = corner;
            _stageFreeActive = true;
            if (_stageSnapAnimTimer == null)
            {
                _stageSnapAnimTimer = new Timer();
                _stageSnapAnimTimer.Interval = 14;
                _stageSnapAnimTimer.Tick += delegate
                {
                    if (_closing || IsDisposed || _stageDockedTab == null || _stageDockedTab.View.IsDisposed || _stageHdr == null || _stageHdr.IsDisposed)
                    {
                        _stageSnapAnimTimer.Stop();
                        _stageFreeActive = false;
                        return;
                    }
                    double p = _stageSnapSw.Elapsed.TotalMilliseconds / 260.0;
                    if (p >= 1.0)
                    {
                        _stageSnapAnimTimer.Stop();
                        SyncStagePairBounds(_stageSnapTo.X, _stageSnapTo.Y, _stageHdr.Width, _stageDockedTab.View.Height);
                        _stageFreeActive = false;
                        _cfg.HomeVideoCorner = _stageSnapCorner;
                        _cfg.Save();
                        if (_homeReady && _homeView != null && !_homeView.IsDisposed)
                        {
                            try { _homeView.CoreWebView2.ExecuteScriptAsync("if(window.tlSetCornerQuiet)window.tlSetCornerQuiet('" + _stageSnapCorner + "');"); } catch { }
                        }
                        return;
                    }
                    double e = 1.0 - Math.Pow(1.0 - p, 3.0);
                    int ix = (int)Math.Round(_stageSnapFrom.X + (_stageSnapTo.X - _stageSnapFrom.X) * e);
                    int iy = (int)Math.Round(_stageSnapFrom.Y + (_stageSnapTo.Y - _stageSnapFrom.Y) * e);
                    MoveStagePairAtomic(ix, iy);
                };
            }
            _stageSnapSw.Reset();
            _stageSnapSw.Start();
            _stageSnapAnimTimer.Start();
        }

        private void NotifyHtmlDragState(bool on)
        {
            if (!_homeReady || _homeView == null || _homeView.IsDisposed) return;
            try
            {
                _homeView.CoreWebView2.ExecuteScriptAsync("if(window.tlNativeDragState)window.tlNativeDragState(" + (on ? "true" : "false") + ");");
            }
            catch { }
        }

        private void NotifyHtmlDragHighlight(int cx, int cy)
        {
            if (!_homeReady || _homeView == null || _homeView.IsDisposed || _stageHdr == null || _stageDockedTab == null) return;
            string cor;
            FindNearestCornerLocation(_stageHdr.Left, _stageHdr.Top, _stageHdr.Width, _stageHdr.Height + _stageDockedTab.View.Height, out cor);
            if (cor == _stageLastHotCorner) return;
            _stageLastHotCorner = cor;
            try
            {
                _homeView.CoreWebView2.ExecuteScriptAsync("if(window.tlNativeHotCorner)window.tlNativeHotCorner('" + cor + "');");
            }
            catch { }
        }

        private void UpdateDockedStageBounds()
        {
            if (_stageFreeActive || _stageDockedTab == null || _stageDockedTab.View == null || _stageDockedTab.View.IsDisposed)
                return;
            if (!_showingHome || _homeView == null || _homeView.IsDisposed || !_homeView.Visible)
                return;
            Rectangle rect = ComputeStagePixelRect();
            if (rect.IsEmpty) return;
            EnsureStageHeaderCreated();
            if (rect != _stageLastBounds)
            {
                _stageLastBounds = rect;
                _stageHdr.Bounds = new Rectangle(rect.X, Math.Max(0, rect.Y - _stageHdrH), rect.Width, _stageHdrH);
                _stageDockedTab.View.Bounds = rect;
                ApplyRoundedStageRegion(_stageDockedTab.View, 14);
            }
        }

        private async void TryBoostTabVideoQualityAsync(BrowserTab tab, bool fullscreen)
        {
            if (tab == null || !tab.Ready || tab.View == null || tab.View.IsDisposed) return;
            try
            {
                string fsFlag = fullscreen ? "true" : "false";
                string js = "(function(){try{"
                    + "var mp=document.getElementById('movie_player');"
                    + "if(!mp||!mp.getAvailableQualityLevels||!mp.setPlaybackQualityRange)return;"
                    + "var lv=mp.getAvailableQualityLevels()||[];"
                    + "if(!lv.length)return;"
                    + "var vid='';try{var vd=mp.getVideoData&&mp.getVideoData();vid=(vd&&vd.video_id)||'';}catch(_){}"
                    + "var fs=" + fsFlag + ";"
                    + "var key=vid+(fs?':fs':':n');"
                    + "if(!fs&&vid&&window.__tlBoostedVid===key)return;"
                    + "var sh=Math.max((window.screen&&window.screen.height)||1080,window.innerHeight||720);"
                    + "var order=fs?(sh>=2000?['hd2160','hd1440','hd1080','hd720']:sh>=1300?['hd1440','hd1080','hd720']:['hd1080','hd720']):['hd1080','hd720'];"
                    + "var best='';for(var i=0;i<order.length;i++){if(lv.indexOf(order[i])>=0){best=order[i];break;}}"
                    + "if(!best){for(var j=0;j<lv.length;j++){if(lv[j]&&lv[j]!=='auto'){best=lv[j];break;}}}"
                    + "if(!best)return;"
                    + "var cur=(mp.getPlaybackQuality&&mp.getPlaybackQuality())||'';"
                    + "var low=(cur==='tiny'||cur==='small'||cur==='medium'||cur==='large'||cur==='auto'||!cur);"
                    + "if(low||fs){"
                    + "var minQ=(best==='hd2160'||best==='hd1440'||best==='hd1080')?'hd720':best;"
                    + "if(lv.indexOf(minQ)<0)minQ=best;"
                    + "mp.setPlaybackQualityRange(minQ,best);"
                    + "if(vid)window.__tlBoostedVid=key;"
                    + "}"
                    + "}catch(_){}})()";
                await tab.View.CoreWebView2.ExecuteScriptAsync(js);
            }
            catch { }
        }

        private async void SetTabStageModeAsync(BrowserTab tab, bool enable)
        {
            if (tab == null || !tab.Ready || tab.View == null || tab.View.IsDisposed) return;
            try
            {
                string js = enable
                    ? "(function(){try{"
                      + "var v=window.__tlActiveVid;if(!v||v.tagName!=='VIDEO'||!v.videoWidth){var vs=document.querySelectorAll('video');v=null;for(var i=0;i<vs.length;i++){if(vs[i].videoWidth>0&&(!vs[i].paused||!v))v=vs[i];}window.__tlActiveVid=v;}"
                      + "if(!v)return;"
                      + "if(document.documentElement.dataset.tlSm==='1'&&window.__tlStageVid===v)return;"
                      + "var old=document.querySelectorAll('[data-tl-st]');for(var k=0;k<old.length;k++)old[k].removeAttribute('data-tl-st');"
                      + "var st=document.getElementById('__tlStageCss');"
                      + "if(!st){st=document.createElement('style');st.id='__tlStageCss';st.textContent="
                      + "'html[data-tl-sm=\"1\"],html[data-tl-sm=\"1\"] body{overflow:hidden!important;background:#000!important;margin:0!important;padding:0!important;width:100vw!important;height:100vh!important}'"
                      + "+'html[data-tl-sm=\"1\"] body *{visibility:hidden!important}'"
                      + "+'html[data-tl-sm=\"1\"] [data-tl-st=\"anc\"]{transform:none!important;filter:none!important;clip-path:none!important;perspective:none!important;contain:none!important;overflow:visible!important;z-index:auto!important;will-change:auto!important;opacity:1!important}'"
                      + "+'html[data-tl-sm=\"1\"] [data-tl-st=\"vid\"]{visibility:visible!important;position:fixed!important;left:0!important;top:0!important;right:0!important;bottom:0!important;width:100vw!important;height:100vh!important;max-width:none!important;max-height:none!important;min-width:0!important;min-height:0!important;margin:0!important;padding:0!important;transform:none!important;object-fit:contain!important;background:#000!important;z-index:2147483647!important;pointer-events:auto!important;opacity:1!important;cursor:pointer!important}';"
                      + "document.head.appendChild(st);}"
                      + "var p=v.parentElement;while(p&&p!==document.documentElement){p.setAttribute('data-tl-st','anc');p=p.parentElement;}"
                      + "v.setAttribute('data-tl-st','vid');"
                      + "window.__tlStageVid=v;"
                      + "document.documentElement.dataset.tlSm='1';"
                      + "if(!window.__tlStageClick){window.__tlStageClick=true;document.addEventListener('click',function(e){if(document.documentElement.dataset.tlSm!=='1')return;var sv=window.__tlStageVid;if(!sv)return;e.preventDefault();e.stopPropagation();if(sv.paused)sv.play().catch(function(){});else sv.pause();},true);}"
                      + "}catch(_){}})()"
                    : "(function(){try{"
                      + "delete document.documentElement.dataset.tlSm;"
                      + "var old=document.querySelectorAll('[data-tl-st]');for(var k=0;k<old.length;k++)old[k].removeAttribute('data-tl-st');"
                      + "var st=document.getElementById('__tlStageCss');if(st&&st.parentNode)st.parentNode.removeChild(st);"
                      + "window.__tlStageVid=null;"
                      + "window.dispatchEvent(new Event('resize'));"
                      + "}catch(_){}})()";
                await tab.View.CoreWebView2.ExecuteScriptAsync(js);
            }
            catch { }
        }

        private void UndockMediaStage(bool restoreCss)
        {
            if (_stageSnapAnimTimer != null && _stageSnapAnimTimer.Enabled)
                _stageSnapAnimTimer.Stop();
            _stageHdrDragging = false;
            _stageFreeActive = false;
            if (_stageHdr != null && !_stageHdr.IsDisposed)
                _stageHdr.Visible = false;
            BrowserTab docked = _stageDockedTab;
            _stageDockedTab = null;
            _stageLastBounds = Rectangle.Empty;
            if (docked == null || docked.View == null || docked.View.IsDisposed)
                return;
            try
            {
                Region old = docked.View.Region;
                docked.View.Region = null;
                if (old != null) old.Dispose();
                docked.View.Dock = DockStyle.Fill;
                if (_showingHome)
                    docked.View.Visible = false;
            }
            catch { }
            if (restoreCss)
            {
                SetTabStageModeAsync(docked, false);
                TryBoostTabVideoQualityAsync(docked, false);
            }
        }

        private void SyncMediaStage()
        {
            SyncMediaStage(false);
        }

        private void SyncMediaStage(bool ensureScript)
        {
            if (_stageFreeActive) return;

            bool shouldDock = !_closing && !IsDisposed && _showingHome
                && _homeReady && _homeView != null && !_homeView.IsDisposed && _homeView.Visible
                && _mediaTab != null && _tabs.Contains(_mediaTab) && _mediaTab.Ready && !_mediaTab.View.IsDisposed
                && _mediaIsVideo && !_mediaDismissed && !_plStageCollapsed
                && _stageVisibleFromHome && !_stageOverlayBlocked && _stageHasNormRect;

            if (!shouldDock)
            {
                UndockMediaStage(true);
                return;
            }

            Rectangle rect = ComputeStagePixelRect();
            if (rect.IsEmpty)
            {
                UndockMediaStage(true);
                return;
            }

            if (_stageDockedTab != null && _stageDockedTab != _mediaTab)
                UndockMediaStage(true);

            EnsureStageHeaderCreated();
            WebView2 v = _mediaTab.View;
            bool newlyDocked = (_stageDockedTab != _mediaTab);
            _stageDockedTab = _mediaTab;
            if (newlyDocked || v.Dock != DockStyle.None)
                v.Dock = DockStyle.None;
            if (newlyDocked || rect.Size != _stageLastBounds.Size || rect.Location != _stageLastBounds.Location)
            {
                bool sizeChanged = newlyDocked || rect.Size != _stageLastBounds.Size;
                _stageLastBounds = rect;
                int hy = Math.Max(0, rect.Y - _stageHdrH);
                if (sizeChanged)
                {
                    _stageHdr.Bounds = new Rectangle(rect.X, hy, rect.Width, _stageHdrH);
                    v.Bounds = rect;
                    ApplyRoundedStageRegion(v, 14);
                }
                else
                {
                    MoveStagePairAtomic(rect.X, hy);
                }
            }
            if (!_stageHdr.Visible) _stageHdr.Visible = true;
            if (!v.Visible) v.Visible = true;
            if (newlyDocked)
            {
                _stageHdr.BringToFront();
                v.BringToFront();
            }
            if (newlyDocked || ensureScript)
            {
                SetTabStageModeAsync(_mediaTab, true);
                TryBoostTabVideoQualityAsync(_mediaTab, false);
            }
        }

        private async void HandleMediaCommandAsync(string cmd, double val)
        {
            if (cmd == "stage_state")
            {
                _plStageCollapsed = (val >= 0.5);
                SyncMediaStage();
                return;
            }
            if (cmd == "pip")
            {
                try
                {
                    if (_mediaTab != null && _mediaTab.Ready && !_mediaTab.View.IsDisposed)
                        await _mediaTab.View.CoreWebView2.ExecuteScriptAsync("(function(){var v=window.__tlActiveVid||document.querySelector('video');if(!v)return;if(document.pictureInPictureElement)document.exitPictureInPicture().catch(function(){});else if(v.requestPictureInPicture)v.requestPictureInPicture().catch(function(){});})();");
                }
                catch { }
                return;
            }
            if (cmd == "dismiss")
            {
                _mediaDismissed = true;
                UndockMediaStage(true);
                PushMediaInactive();
                return;
            }
            if (_mediaTab == null || !_tabs.Contains(_mediaTab) || !_mediaTab.Ready || _mediaTab.View.IsDisposed)
                return;
            BrowserTab target = _mediaTab;
            if (cmd == "open_tab")
            {
                int ti = _tabs.IndexOf(target);
                if (ti >= 0) SelectTab(ti);
                return;
            }
            if (cmd == "mute")
            {
                try { target.View.CoreWebView2.IsMuted = !target.View.CoreWebView2.IsMuted; } catch { }
                PollActiveMediaTabAsync();
                return;
            }

            string js = "";
            if (cmd == "play_pause")
            {
                js = "(function(){var sels=['[data-test-id=\"PAUSE_BUTTON\"]','[data-test-id=\"PLAY_BUTTON\"]','.player-controls__btn_play','.ytp-play-button','.audio_page_player_play','button[aria-label*=\"Пауза\"]','button[aria-label*=\"Воспроизвести\"]','button[aria-label*=\"Pause\"]','button[aria-label*=\"Play\"]'];"
                   + "for(var i=0;i<sels.length;i++){var b=document.querySelector(sels[i]);if(b&&b.offsetParent!==null){b.click();return;}}"
                   + "var els=document.querySelectorAll('audio,video');for(var j=0;j<els.length;j++){var e=els[j];if(!e.paused){e.pause();return;}}if(els.length){var p=els[0].play();if(p&&p.catch)p.catch(function(){});}})();";
            }
            else if (cmd == "prev")
            {
                js = "(function(){var sels=['[data-test-id=\"PREVIOUS_TRACK_BUTTON\"]','.player-controls__btn_prev','.ytp-prev-button','.audio_page_player_prev','button[aria-label*=\"Предыдущ\"]','button[aria-label*=\"Previous\"]'];"
                   + "for(var i=0;i<sels.length;i++){var b=document.querySelector(sels[i]);if(b&&b.offsetParent!==null){b.click();return;}}"
                   + "var el=document.querySelector('audio,video');if(el)el.currentTime=0;})();";
            }
            else if (cmd == "next")
            {
                js = "(function(){var sels=['[data-test-id=\"NEXT_TRACK_BUTTON\"]','.player-controls__btn_next','.ytp-next-button','.audio_page_player_next','button[aria-label*=\"Следующ\"]','button[aria-label*=\"Next\"]'];"
                   + "for(var i=0;i<sels.length;i++){var b=document.querySelector(sels[i]);if(b&&b.offsetParent!==null){b.click();return;}}})();";
            }
            else if (cmd == "seek")
            {
                string fStr = Math.Max(0.0, Math.Min(1.0, val)).ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
                js = MiniPlayerBar.BuildSeekScript(fStr);
            }
            else if (cmd == "volume")
            {
                string vStr = Math.Max(0.0, Math.Min(1.0, val)).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
                js = "(function(){var els=document.querySelectorAll('audio,video');for(var i=0;i<els.length;i++){els[i].volume=" + vStr + ";}})();";
            }

            if (js.Length > 0)
            {
                try { await target.View.CoreWebView2.ExecuteScriptAsync(js); } catch { }
                PollActiveMediaTabAsync();
            }
        }

        private void ShowHome()
        {
            if (_isVideoFullscreen)
                SetVideoFullscreen(false);
            _userEditingAddress = false;
            DismissSuggestions();
            _showingHome = true;
            _tabStrip.SetHomeActive(true);
            _tabStrip.SetSelectedIndex(-1);

            for (int i = 0; i < _tabs.Count; i++)
                _tabs[i].View.Visible = false;

            if (_homeView != null && !_homeView.IsDisposed)
            {
                _homeView.Visible = true;
                _homeView.BringToFront();
            }

            RefreshHomeContent();
            Text = "Главная — " + AppName;
            _loadBarFill.Width = 0;
            LayoutSearchRow();
            _suppressSuggest = true;
            _addressBar.Text = "";
            _suppressSuggest = false;
            _backBtn.Enabled = false;
            _fwdBtn.Enabled = false;
            SyncMediaStage();
            if (_homeReady && _homeView != null && !_homeView.IsDisposed)
            {
                try { _homeView.CoreWebView2.ExecuteScriptAsync("if(window.tlReportStage)window.tlReportStage(true);"); } catch { }
            }
        }

        private bool UseCompactTopBar()
        {
            return true;
        }

        private void LayoutSearchRow()
        {
            if (_searchRow == null || _addrWrap == null || _addressBar == null || _avatarBtn == null)
                return;

            // Единая верхняя панель на абсолютно всех вкладках:
            // [← → ↻] [Адресная строка]       [аватар][VPN]       [⋮]
            int barW = _searchRow.ClientSize.Width;
            int barH = Math.Max(36, _searchRow.ClientSize.Height - 1);

            _backBtn.Location = new Point(10, (barH - _backBtn.Height) / 2);
            _fwdBtn.Location = new Point(44, (barH - _fwdBtn.Height) / 2);
            _reloadBtn.Location = new Point(78, (barH - _reloadBtn.Height) / 2);
            _menuBtn.Location = new Point(barW - 42, (barH - _menuBtn.Height) / 2);
            _downloadsBtn.Location = new Point(_menuBtn.Left - _downloadsBtn.Width - 2, (barH - _downloadsBtn.Height) / 2);
            _passwordsBtn.Location = new Point(_downloadsBtn.Left - _passwordsBtn.Width + 2, (barH - _passwordsBtn.Height) / 2);
            _translateBtn.Location = new Point(_passwordsBtn.Left - _translateBtn.Width + 2, (barH - _translateBtn.Height) / 2);

            _avatarBtn.Visible = (_profile != null);
            int avX = (barW - _avatarBtn.Width) / 2;
            int avY = (_profile != null && !string.IsNullOrEmpty(_avatarEmailLbl.Text)) ? 0 : ((barH - _avatarBtn.Height) / 2);
            _avatarBtn.Location = new Point(avX, avY);

            bool showEmail = (_profile != null && !string.IsNullOrEmpty(_avatarEmailLbl.Text));
            _avatarEmailLbl.Visible = showEmail;
            if (showEmail)
            {
                int desiredW = TextRenderer.MeasureText(_avatarEmailLbl.Text, _avatarEmailLbl.Font).Width + 12;
                int maxW = Math.Max(80, Math.Min(280, barW - 260));
                int lblW = Math.Max(80, Math.Min(maxW, desiredW));
                int lblX = (barW - lblW) / 2;
                _avatarEmailLbl.Size = new Size(lblW, 14);
                _avatarEmailLbl.Location = new Point(lblX, barH - 15);
            }

            int vpnX = _avatarBtn.Visible ? (_avatarBtn.Right + 4) : ((barW - _vpnBtn.Width) / 2);
            _vpnBtn.Visible = true;
            _vpnBtn.Location = new Point(vpnX, (barH - _vpnBtn.Height) / 2);

            _antivirusBtn.Visible = true;
            _antivirusBtn.Location = new Point(_vpnBtn.Right + 4, (barH - _antivirusBtn.Height) / 2);

            int abAnchorRight = _avatarBtn.Visible ? _avatarBtn.Left : _vpnBtn.Left;
            _adblockBtn.Visible = true;
            _adblockBtn.Location = new Point(abAnchorRight - _adblockBtn.Width - 4, (barH - _adblockBtn.Height) / 2);

            _readerBtn.Visible = true;
            _readerBtn.Location = new Point(_adblockBtn.Left - _readerBtn.Width - 4, (barH - _readerBtn.Height) / 2);

            int centerLimit = Math.Min(_readerBtn.Left, showEmail ? _avatarEmailLbl.Left : _readerBtn.Left);
            int maxLeft = Math.Max(0, centerLimit - 116 - 20);
            bool showMini = (_miniPlayer != null && _miniPlayer.HasContent && maxLeft >= 320);
            int miniW = showMini ? Math.Min(330, Math.Max(215, maxLeft - 140)) : 0;
            int addrMax = showMini ? Math.Max(0, maxLeft - miniW - 10) : maxLeft;
            int compactW = Math.Min(320, addrMax);
            _addrWrap.Visible = (compactW >= 110);
            if (_addrWrap.Visible)
            {
                int h = 32;
                _addrWrap.Location = new Point(116, (barH - h) / 2);
                _addrWrap.Size = new Size(compactW, h);
                _addressBar.Location = new Point(16, (h - _addressBar.Height) / 2);
                _addressBar.Width = Math.Max(40, compactW - 32);
                _addrWrap.Invalidate();
            }
            if (_miniPlayer != null)
            {
                _miniPlayer.Visible = showMini && _addrWrap.Visible;
                if (_miniPlayer.Visible)
                {
                    int mh = 44;
                    _miniPlayer.Location = new Point(_addrWrap.Right + 10, (barH - mh) / 2);
                    _miniPlayer.Size = new Size(miniW, mh);
                }
            }
        }

        private void RefreshHomeContent()
        {
            if (!_homeReady || _homeView == null || _homeView.IsDisposed)
                return;
            List<SuggestItem> recent = HistoryStore.Match("", 40);
            _homeView.CoreWebView2.NavigateToString(SearchEngine.RenderHomeHtml(_cfg, _pinnedItems, recent, _profile));
        }

        private void OnHomeWebMessage(string rawJson)
        {
            if (string.IsNullOrEmpty(rawJson) || !_homeReady || _homeView == null || _homeView.IsDisposed)
                return;
            try
            {
                System.Web.Script.Serialization.JavaScriptSerializer js = new System.Web.Script.Serialization.JavaScriptSerializer();
                Dictionary<string, object> msg = js.DeserializeObject(rawJson) as Dictionary<string, object>;
                if (msg == null) return;
                object oAct;
                string act = msg.TryGetValue("action", out oAct) ? Convert.ToString(oAct) : "";
                if (act == "toggle_fullscreen")
                {
                    ToggleFullscreen();
                    return;
                }
                if (act == "toggle_fullscreen")
                {
                    ToggleFullscreen();
                    return;
                }
                if (act == "media_ready")
                {
                    PollActiveMediaTabAsync();
                    return;
                }
                if (act == "set_video_corner")
                {
                    object oCor;
                    string vc = msg.TryGetValue("corner", out oCor) ? (Convert.ToString(oCor) ?? "").ToLowerInvariant() : "";
                    if (vc == "center" || vc == "tl" || vc == "tr" || vc == "bl" || vc == "br")
                    {
                        _cfg.HomeVideoCorner = vc;
                        _cfg.Save();
                    }
                    return;
                }
                if (act == "stage_rect")
                {
                    object oVis, oOv, oX, oY, oW, oH, oIw, oIh;
                    bool vis = false, ov = false;
                    if (msg.TryGetValue("vis", out oVis) && oVis is bool) vis = (bool)oVis;
                    if (msg.TryGetValue("ov", out oOv) && oOv is bool) ov = (bool)oOv;
                    double rx = 0, ry = 0, rw = 0, rh = 0, iw = 1, ih = 1;
                    System.Globalization.CultureInfo inv = System.Globalization.CultureInfo.InvariantCulture;
                    if (msg.TryGetValue("x", out oX) && oX != null) try { rx = Convert.ToDouble(oX, inv); } catch { }
                    if (msg.TryGetValue("y", out oY) && oY != null) try { ry = Convert.ToDouble(oY, inv); } catch { }
                    if (msg.TryGetValue("w", out oW) && oW != null) try { rw = Convert.ToDouble(oW, inv); } catch { }
                    if (msg.TryGetValue("h", out oH) && oH != null) try { rh = Convert.ToDouble(oH, inv); } catch { }
                    if (msg.TryGetValue("iw", out oIw) && oIw != null) try { iw = Convert.ToDouble(oIw, inv); } catch { }
                    if (msg.TryGetValue("ih", out oIh) && oIh != null) try { ih = Convert.ToDouble(oIh, inv); } catch { }
                    _stageVisibleFromHome = vis;
                    _stageOverlayBlocked = ov;
                    if (iw > 10 && ih > 10 && rw > 20 && rh > 12)
                    {
                        _stageNormX = rx / iw;
                        _stageNormY = ry / ih;
                        _stageNormW = rw / iw;
                        _stageNormH = rh / ih;
                        _stageHasNormRect = true;
                    }
                    else if (!vis)
                    {
                        _stageHasNormRect = false;
                    }
                    SyncMediaStage();
                    return;
                }
                if (act == "media_cmd")
                {
                    object oCmd, oVal;
                    string cmd = msg.TryGetValue("cmd", out oCmd) ? Convert.ToString(oCmd) : "";
                    double val = 0;
                    if (msg.TryGetValue("val", out oVal) && oVal != null)
                        try { val = Convert.ToDouble(oVal, System.Globalization.CultureInfo.InvariantCulture); } catch { }
                    HandleMediaCommandAsync(cmd, val);
                    return;
                }
                if (act == "toggle_sound")
                {
                    _chatSoundEnabled = !_chatSoundEnabled;
                    Dictionary<string, object> sres = new Dictionary<string, object>();
                    sres["type"] = "sound_state";
                    sres["enabled"] = _chatSoundEnabled;
                    _homeView.CoreWebView2.PostWebMessageAsJson(js.Serialize(sres));
                    return;
                }
                if (act == "unread_count")
                {
                    object oCnt;
                    int cnt = 0;
                    if (msg.TryGetValue("count", out oCnt))
                    {
                        try { cnt = Convert.ToInt32(oCnt); } catch { cnt = 0; }
                    }
                    UpdateTrayTooltip(cnt);
                    return;
                }
                if (act == "save_username")
                {
                    object oU;
                    string rawU = msg.TryGetValue("username", out oU) ? Convert.ToString(oU) : "";
                    string clean = AuthService.NormalizeUsername(rawU);
                    string curUser = _profile != null ? (_profile.Username ?? "") : "";
                    Dictionary<string, object> res = new Dictionary<string, object>();
                    res["type"] = "username_saved";
                    if (!AuthService.IsValidUsername(clean))
                    {
                        res["error"] = "Латиница, цифры, точка или _ (3–24 симв.)";
                        res["username"] = curUser;
                        res["nextChangeMs"] = AuthService.GetUsernameNextChangeMs(_profile);
                    }
                    else if (AuthService.IsSameAsLogin(_profile, clean))
                    {
                        res["error"] = "Юзернейм не может совпадать с логином.";
                        res["username"] = curUser;
                        res["nextChangeMs"] = AuthService.GetUsernameNextChangeMs(_profile);
                    }
                    else if (_profile != null && string.Equals(curUser, clean, StringComparison.OrdinalIgnoreCase))
                    {
                        // Тот же юзернейм — кулдаун не запускаем
                        res["error"] = "";
                        res["username"] = curUser;
                        res["nextChangeMs"] = AuthService.GetUsernameNextChangeMs(_profile);
                    }
                    else
                    {
                        long nextMs = AuthService.GetUsernameNextChangeMs(_profile);
                        if (nextMs > 0)
                        {
                            res["error"] = "Менять юзернейм можно раз в 7 дней. Осталось: "
                                + AuthService.FormatCooldownRemaining(nextMs)
                                + " (до " + AuthService.FormatNextChangeDateLocal(nextMs) + ").";
                            res["username"] = curUser;
                            res["nextChangeMs"] = nextMs;
                        }
                        else
                        {
                            if (_profile == null)
                                _profile = new UserProfile { Name = clean, Username = clean, UsernameChangedAtMs = AuthService.NowUnixMs(), Provider = "local" };
                            else
                            {
                                _profile.Username = clean;
                                _profile.NeedsMessengerUsername = false;
                                _profile.UsernameChangedAtMs = AuthService.NowUnixMs();
                            }
                            AuthService.SaveProfile(_profile);
                            ResetChatNotifyState();
                            UpdateAvatarUI();
                            res["error"] = "";
                            res["username"] = clean;
                            res["nextChangeMs"] = AuthService.GetUsernameNextChangeMs(_profile);
                            string nCopy = _profile.Name;
                            Task.Factory.StartNew(delegate { ChatBackend.RegisterOrTouchUser(clean, nCopy); });
                        }
                    }
                    _homeView.CoreWebView2.PostWebMessageAsJson(js.Serialize(res));
                    return;
                }
                if (act == "sync_chats")
                {
                    string myUser = _profile != null ? (_profile.Username ?? "") : "";
                    if (string.IsNullOrEmpty(myUser)) return;
                    string myNameSync = _profile != null ? (_profile.Name ?? myUser) : myUser;
                    string myAvSync = AuthService.BuildSmallAvatarDataUri(_profile);
                    bool doTouch = (DateTime.UtcNow - _lastChatTouchUtc).TotalSeconds >= 14.0;
                    if (doTouch) _lastChatTouchUtc = DateTime.UtcNow;
                    Task.Factory.StartNew(delegate
                    {
                        if (doTouch)
                            ChatBackend.RegisterOrTouchUser(myUser, myNameSync, myAvSync);
                        bool ok;
                        List<OnlineMessage> msgs = ChatBackend.FetchAllForUser(myUser, out ok);
                        if (_closing || IsDisposed || !_homeReady || _homeView == null || _homeView.IsDisposed) return;
                        List<string> peerList = new List<string>();
                        HashSet<string> peerSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        List<Dictionary<string, object>> arr = new List<Dictionary<string, object>>(msgs.Count);
                        for (int i = 0; i < msgs.Count; i++)
                        {
                            string peer = string.Equals(msgs[i].FromUser, myUser, StringComparison.OrdinalIgnoreCase)
                                ? msgs[i].ToUser : msgs[i].FromUser;
                            if (!string.IsNullOrEmpty(peer) && peerSeen.Add(peer))
                                peerList.Add(peer);
                            Dictionary<string, object> md = new Dictionary<string, object>();
                            md["id"] = msgs[i].Id;
                            md["from"] = msgs[i].FromUser;
                            md["to"] = msgs[i].ToUser;
                            md["text"] = msgs[i].Body;
                            md["ts"] = msgs[i].TsMs;
                            md["read"] = msgs[i].IsRead;
                            arr.Add(md);
                        }
                        Dictionary<string, string> avatarsMap = new Dictionary<string, string>();
                        Dictionary<string, object> presenceMap = new Dictionary<string, object>();
                        Dictionary<string, string> usersMap = ok ? ChatBackend.GetUsersFull(peerList, out avatarsMap, out presenceMap) : new Dictionary<string, string>();
                        Dictionary<string, object> payload = new Dictionary<string, object>();
                        payload["type"] = "chat_sync";
                        payload["ok"] = ok;
                        payload["messages"] = arr;
                        payload["users"] = usersMap;
                        payload["avatars"] = avatarsMap;
                        payload["presence"] = presenceMap;
                        payload["nowMs"] = AuthService.NowUnixMs();
                        try
                        {
                            BeginInvoke((Action)(delegate
                            {
                                if (_closing || !_homeReady || _homeView == null || _homeView.IsDisposed) return;
                                var serSync = new System.Web.Script.Serialization.JavaScriptSerializer();
                                serSync.MaxJsonLength = 8 * 1024 * 1024;
                                _homeView.CoreWebView2.PostWebMessageAsJson(serSync.Serialize(payload));
                            }));
                        }
                        catch { }
                    });
                    return;
                }
                if (act == "chat_typing")
                {
                    string myUser = _profile != null ? (_profile.Username ?? "") : "";
                    object oPeer;
                    string peer = msg.TryGetValue("to", out oPeer) ? Convert.ToString(oPeer) : "";
                    if (!string.IsNullOrEmpty(myUser))
                        Task.Factory.StartNew(delegate { ChatBackend.SetTyping(myUser, peer); });
                    return;
                }
                if (act == "chat_mark_read")
                {
                    string myUser = _profile != null ? (_profile.Username ?? "") : "";
                    object oPeer;
                    string peer = msg.TryGetValue("peer", out oPeer) ? Convert.ToString(oPeer) : "";
                    if (!string.IsNullOrEmpty(myUser) && !string.IsNullOrEmpty(peer))
                        Task.Factory.StartNew(delegate { ChatBackend.MarkRead(myUser, peer); });
                    return;
                }
                if (act == "open_chat_link")
                {
                    object oU;
                    string u = msg.TryGetValue("url", out oU) ? (Convert.ToString(oU) ?? "").Trim() : "";
                    if (u.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || u.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                        BeginInvoke((Action)(delegate { AddTab(u, true); }));
                    return;
                }
                if (act == "fetch_link_preview")
                {
                    object oU;
                    string u = msg.TryGetValue("url", out oU) ? (Convert.ToString(oU) ?? "").Trim() : "";
                    if (!u.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !u.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                        return;
                    Task.Factory.StartNew(delegate
                    {
                        LinkPreviewInfo lp = ChatBackend.FetchLinkPreview(u);
                        if (lp == null || _closing || IsDisposed || !_homeReady || _homeView == null || _homeView.IsDisposed) return;
                        Dictionary<string, object> p = new Dictionary<string, object>();
                        p["type"] = "link_preview";
                        p["url"] = u;
                        p["domain"] = lp.Domain;
                        p["title"] = lp.Title;
                        p["desc"] = lp.Description;
                        try
                        {
                            BeginInvoke((Action)(delegate
                            {
                                if (_closing || !_homeReady || _homeView == null || _homeView.IsDisposed) return;
                                _homeView.CoreWebView2.PostWebMessageAsJson(new JavaScriptSerializer().Serialize(p));
                            }));
                        }
                        catch { }
                    });
                    return;
                }
                if (act == "pick_chat_attachment")
                {
                    BeginInvoke((Action)(delegate
                    {
                        try
                        {
                            using (OpenFileDialog ofd = new OpenFileDialog())
                            {
                                ofd.Title = "Отправить фото или файл";
                                ofd.Filter = "Все файлы (*.*)|*.*|Изображения|*.png;*.jpg;*.jpeg;*.webp;*.gif;*.bmp";
                                if (ofd.ShowDialog(this) != DialogResult.OK) return;
                                string path = ofd.FileName;
                                string ext = (Path.GetExtension(path) ?? "").ToLowerInvariant();
                                string fname = Path.GetFileName(path) ?? "file";
                                byte[] raw = File.ReadAllBytes(path);
                                if (raw == null || raw.Length == 0) return;

                                bool isImg = (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".webp" || ext == ".bmp");
                                string bodyPayload = "";
                                if (isImg)
                                {
                                    using (MemoryStream ms = new MemoryStream(raw))
                                    using (Image src = Image.FromStream(ms))
                                    {
                                        int maxDim = 720;
                                        double sc = Math.Min(1.0, Math.Min((double)maxDim / src.Width, (double)maxDim / src.Height));
                                        int nw = Math.Max(1, (int)Math.Round(src.Width * sc));
                                        int nh = Math.Max(1, (int)Math.Round(src.Height * sc));
                                        using (Bitmap dst = new Bitmap(nw, nh, PixelFormat.Format24bppRgb))
                                        {
                                            using (Graphics g = Graphics.FromImage(dst))
                                            {
                                                g.Clear(Color.White);
                                                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                                                g.DrawImage(src, 0, 0, nw, nh);
                                            }
                                            using (MemoryStream outMs = new MemoryStream())
                                            {
                                                ImageCodecInfo jpg = GetJpegCodec();
                                                if (jpg != null)
                                                {
                                                    using (EncoderParameters ep = new EncoderParameters(1))
                                                    {
                                                        ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 80L);
                                                        dst.Save(outMs, jpg, ep);
                                                    }
                                                }
                                                else dst.Save(outMs, ImageFormat.Jpeg);
                                                bodyPayload = "::TL_IMG::data:image/jpeg;base64," + Convert.ToBase64String(outMs.ToArray()) + "::::";
                                            }
                                        }
                                    }
                                }
                                else
                                {
                                    if (raw.Length > 360 * 1024)
                                    {
                                        MessageBox.Show(this, "Максимальный размер файла для отправки в чат — 360 КБ.", "Файл слишком большой", MessageBoxButtons.OK, MessageBoxIcon.Information);
                                        return;
                                    }
                                    string safeName = fname.Replace("::", "_");
                                    bodyPayload = "::TL_FILE::" + safeName + "::" + raw.Length + "::application/octet-stream::" + Convert.ToBase64String(raw);
                                }
                                if (_homeReady && _homeView != null && !_homeView.IsDisposed)
                                {
                                    Dictionary<string, object> ap = new Dictionary<string, object>();
                                    ap["type"] = "chat_attach_payload";
                                    ap["body"] = bodyPayload;
                                    _homeView.CoreWebView2.PostWebMessageAsJson(new JavaScriptSerializer().Serialize(ap));
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            try { MessageBox.Show(this, "Не удалось прикрепить файл: " + ex.Message, "Чаты TerraLume", MessageBoxButtons.OK, MessageBoxIcon.Warning); } catch { }
                        }
                    }));
                    return;
                }
                if (act == "save_chat_file")
                {
                    object oFn, oB64;
                    string fname = msg.TryGetValue("name", out oFn) ? (Convert.ToString(oFn) ?? "file") : "file";
                    string b64 = msg.TryGetValue("b64", out oB64) ? (Convert.ToString(oB64) ?? "") : "";
                    if (string.IsNullOrEmpty(b64)) return;
                    if (b64.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                    {
                        int ci = b64.IndexOf(',');
                        if (ci >= 0) b64 = b64.Substring(ci + 1);
                    }
                    BeginInvoke((Action)(delegate
                    {
                        try
                        {
                            byte[] data = Convert.FromBase64String(b64);
                            using (SaveFileDialog sfd = new SaveFileDialog())
                            {
                                sfd.Title = "Сохранить файл из чата";
                                sfd.FileName = Path.GetFileName(fname);
                                if (sfd.ShowDialog(this) == DialogResult.OK)
                                {
                                    File.WriteAllBytes(sfd.FileName, data);
                                    DownloadsStore.RecordCompleted(sfd.FileName, "");
                                    _downloadsDot = true;
                                    TriggerDownloadFly(sfd.FileName);
                                    if (_downloadsBtn != null) _downloadsBtn.Invalidate();
                                    if (_downloadsPopover != null && _downloadsPopover.Visible) _downloadsPopover.RefreshData();
                                }
                            }
                        }
                        catch { }
                    }));
                    return;
                }
                if (act == "send_online_msg")
                {
                    string myUser = _profile != null ? (_profile.Username ?? "") : "";
                    object oTo, oText, oTmp;
                    string toUser = msg.TryGetValue("to", out oTo) ? Convert.ToString(oTo) : "";
                    string text = msg.TryGetValue("text", out oText) ? Convert.ToString(oText) : "";
                    string tmpId = msg.TryGetValue("tmpId", out oTmp) ? Convert.ToString(oTmp) : "";
                    string myName = _profile != null ? (_profile.Name ?? myUser) : myUser;
                    string myAv = AuthService.BuildSmallAvatarDataUri(_profile);
                    Task.Factory.StartNew(delegate
                    {
                        ChatBackend.RegisterOrTouchUser(myUser, myName, myAv);
                        string err;
                        OnlineMessage saved = ChatBackend.SendMessage(myUser, toUser, text, out err);
                        if (_closing || IsDisposed || !_homeReady || _homeView == null || _homeView.IsDisposed) return;
                        Dictionary<string, object> payload = new Dictionary<string, object>();
                        payload["type"] = "chat_sent";
                        payload["ok"] = (saved != null);
                        payload["tmpId"] = tmpId;
                        payload["to"] = toUser;
                        payload["error"] = err ?? "";
                        if (saved != null)
                        {
                            payload["id"] = saved.Id;
                            payload["ts"] = saved.TsMs;
                        }
                        try
                        {
                            BeginInvoke((Action)(delegate
                            {
                                if (_closing || !_homeReady || _homeView == null || _homeView.IsDisposed) return;
                                var serSync = new System.Web.Script.Serialization.JavaScriptSerializer();
                                serSync.MaxJsonLength = 8 * 1024 * 1024;
                                _homeView.CoreWebView2.PostWebMessageAsJson(serSync.Serialize(payload));
                            }));
                        }
                        catch { }
                    });
                    return;
                }
                if (act == "check_user")
                {
                    object oCU;
                    string rawU = msg.TryGetValue("username", out oCU) ? Convert.ToString(oCU) : "";
                    string cleanU = AuthService.NormalizeUsername(rawU);
                    Task.Factory.StartNew(delegate
                    {
                        Dictionary<string, object> payload = new Dictionary<string, object>();
                        payload["type"] = "chat_user_check";
                        payload["username"] = cleanU;
                        if (!AuthService.IsValidUsername(cleanU))
                        {
                            payload["exists"] = false;
                            payload["error"] = "Латиница, цифры, точка или _ (3–24 симв.)";
                        }
                        else
                        {
                            OnlineUser u = ChatBackend.GetUser(cleanU);
                            if (u == null)
                            {
                                payload["exists"] = false;
                                payload["error"] = "Пользователь @" + cleanU + " не найден. Он должен открыть TerraLume и задать этот юзернейм.";
                            }
                            else
                            {
                                payload["exists"] = true;
                                payload["username"] = u.Username;
                                payload["name"] = u.DisplayName;
                                payload["avatar"] = u.AvatarUrl ?? "";
                            }
                        }
                        if (_closing || IsDisposed || !_homeReady || _homeView == null || _homeView.IsDisposed) return;
                        try
                        {
                            BeginInvoke((Action)(delegate
                            {
                                if (_closing || !_homeReady || _homeView == null || _homeView.IsDisposed) return;
                                var serSync = new System.Web.Script.Serialization.JavaScriptSerializer();
                                serSync.MaxJsonLength = 8 * 1024 * 1024;
                                _homeView.CoreWebView2.PostWebMessageAsJson(serSync.Serialize(payload));
                            }));
                        }
                        catch { }
                    });
                    return;
                }
                if (act == "find_users")
                {
                    object oUQ;
                    string uq = msg.TryGetValue("q", out oUQ) ? Convert.ToString(oUQ) : "";
                    string myUser = _profile != null ? (_profile.Username ?? "") : "";
                    Task.Factory.StartNew(delegate
                    {
                        List<OnlineUser> users = ChatBackend.SearchUsers(uq, myUser);
                        if (_closing || IsDisposed || !_homeReady || _homeView == null || _homeView.IsDisposed) return;
                        List<Dictionary<string, string>> arr = new List<Dictionary<string, string>>(users.Count);
                        for (int i = 0; i < users.Count; i++)
                        {
                            Dictionary<string, string> ud = new Dictionary<string, string>();
                            ud["username"] = users[i].Username;
                            ud["name"] = users[i].DisplayName;
                            ud["avatar"] = users[i].AvatarUrl ?? "";
                            arr.Add(ud);
                        }
                        Dictionary<string, object> payload = new Dictionary<string, object>();
                        payload["type"] = "chat_users";
                        payload["users"] = arr;
                        try
                        {
                            BeginInvoke((Action)(delegate
                            {
                                if (_closing || !_homeReady || _homeView == null || _homeView.IsDisposed) return;
                                var serSync = new System.Web.Script.Serialization.JavaScriptSerializer();
                                serSync.MaxJsonLength = 8 * 1024 * 1024;
                                _homeView.CoreWebView2.PostWebMessageAsJson(serSync.Serialize(payload));
                            }));
                        }
                        catch { }
                    });
                    return;
                }
                if (act == "get_host_time")
                {
                    DateTime hnow = DateTime.Now;
                    Dictionary<string, object> tres = new Dictionary<string, object>();
                    tres["type"] = "host_time";
                    tres["y"] = hnow.Year;
                    tres["mo"] = hnow.Month;
                    tres["d"] = hnow.Day;
                    tres["h"] = hnow.Hour;
                    tres["mi"] = hnow.Minute;
                    tres["s"] = hnow.Second;
                    tres["ms"] = hnow.Millisecond;
                    _homeView.CoreWebView2.PostWebMessageAsJson(js.Serialize(tres));
                    return;
                }
                if (act == "save_home_shortcuts")
                {
                    object oHs;
                    string hsData = msg.TryGetValue("data", out oHs) ? Convert.ToString(oHs) : "";
                    SearchEngine.HomeShortcutsStore.SaveJson(hsData);
                    return;
                }
                if (act == "save_chats")
                {
                    object oData;
                    string data = msg.TryGetValue("data", out oData) ? Convert.ToString(oData) : "";
                    string acctKey = _profile != null ? (!string.IsNullOrEmpty(_profile.Email) ? _profile.Email : _profile.Username) : "";
                    SearchEngine.ChatStore.SaveJson(acctKey, data);
                    return;
                }
                if (act == "remove_recent")
                {
                    object oTarget;
                    string tgt = msg.TryGetValue("target", out oTarget) ? Convert.ToString(oTarget) : "";
                    if (!string.IsNullOrEmpty(tgt))
                        HistoryStore.RemoveByTarget(tgt);
                    return;
                }
                if (act != "suggest") return;

                object oQ, oSeq, oRemote;
                string q = msg.TryGetValue("q", out oQ) ? (Convert.ToString(oQ) ?? "").Trim() : "";
                int seq = msg.TryGetValue("seq", out oSeq) ? Convert.ToInt32(oSeq) : 0;
                bool wantRemote = msg.TryGetValue("remote", out oRemote) && Convert.ToBoolean(oRemote);
                _homeSuggestSeq = seq;

                if (!wantRemote)
                {
                    List<SuggestItem> instant = string.IsNullOrEmpty(q)
                        ? HistoryStore.Match("", 8)
                        : BuildSuggestionList(q, AutocompleteService.GetInstantCached(q));
                    PostHomeSuggestions(seq, instant);
                    return;
                }

                if (q.Length < 1 || (!q.Contains(" ") && HostRe.IsMatch(q)))
                    return;

                // Сразу пушим локальные + кэш (если в кэше уже есть — без ожидания сети)
                List<string> cachedNow = AutocompleteService.GetInstantCached(q);
                if (cachedNow.Count > 0)
                    PostHomeSuggestions(seq, BuildSuggestionList(q, cachedNow));

                Task.Factory.StartNew(delegate
                {
                    List<SuggestItem> merged = null;
                    try
                    {
                        List<string> remote = AutocompleteService.FetchRemoteSuggestions(q);
                        if (remote != null && remote.Count > 0)
                            merged = BuildSuggestionList(q, remote);
                    }
                    catch { }
                    if (merged == null || _closing || IsDisposed)
                        return;
                    try
                    {
                        BeginInvoke((Action)(delegate
                        {
                            if (seq != _homeSuggestSeq || _closing || !_homeReady || _homeView == null || _homeView.IsDisposed)
                                return;
                            PostHomeSuggestions(seq, merged);
                        }));
                    }
                    catch { }
                });
            }
            catch { }
        }

        private void PostHomeSuggestions(int seq, List<SuggestItem> items)
        {
            if (!_homeReady || _homeView == null || _homeView.IsDisposed)
                return;
            PostSuggestionsToWebView(_homeView, seq, items);
        }

        private static void PostSuggestionsToWebView(WebView2 view, int seq, List<SuggestItem> items)
        {
            if (view == null || view.IsDisposed || view.CoreWebView2 == null)
                return;
            try
            {
                List<Dictionary<string, string>> arr = new List<Dictionary<string, string>>(items != null ? items.Count : 0);
                if (items != null)
                {
                    for (int i = 0; i < items.Count; i++)
                    {
                        Dictionary<string, string> d = new Dictionary<string, string>();
                        d["kind"] = items[i].Kind ?? "search";
                        d["label"] = items[i].Label ?? "";
                        d["sub"] = items[i].SubText ?? "";
                        d["target"] = items[i].Target ?? "";
                        arr.Add(d);
                    }
                }
                Dictionary<string, object> payload = new Dictionary<string, object>();
                payload["type"] = "suggestions";
                payload["seq"] = seq;
                payload["items"] = arr;
                System.Web.Script.Serialization.JavaScriptSerializer js = new System.Web.Script.Serialization.JavaScriptSerializer();
                view.CoreWebView2.PostWebMessageAsJson(js.Serialize(payload));
            }
            catch { }
        }

        private BrowserTab CurrentTab()
        {
            if (_showingHome)
                return null;
            int idx = _tabStrip.SelectedIndex;
            if (idx >= 0 && idx < _tabs.Count)
                return _tabs[idx];
            return null;
        }

        private async void AddTab(string url, bool switchTo)
        {
            if (_env == null) return;
            BrowserTab tab = new BrowserTab();
            WebView2 view = new WebView2();
            view.Dock = DockStyle.Fill;
            view.DefaultBackgroundColor = Color.White;
            view.Visible = false;
            view.KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.F11)
                {
                    e.Handled = true;
                    ToggleFullscreen();
                }
            };
            tab.View = view;
            tab.LogicalUrl = url ?? NewTabUrl;

            _tabs.Add(tab);
            _contentHost.Controls.Add(view);
            int idx = _tabStrip.AddTab("Новая вкладка");

            if (switchTo)
            {
                _userEditingAddress = false;
                DismissSuggestions();
                SelectTab(idx);
            }

            try
            {
                await view.EnsureCoreWebView2Async(_env);
                if (_closing || view.IsDisposed) return;

                tab.Ready = true;
                CoreWebView2 core = view.CoreWebView2;
                core.Profile.PreferredColorScheme = _cfg.IsDark
                    ? CoreWebView2PreferredColorScheme.Dark
                    : CoreWebView2PreferredColorScheme.Light;
                core.WebMessageReceived += delegate (object s, CoreWebView2WebMessageReceivedEventArgs args)
                {
                    OnWebMessage(tab, args.TryGetWebMessageAsString());
                };
                core.Settings.AreDefaultContextMenusEnabled = true;
                core.Settings.AreDevToolsEnabled = true;
                core.Settings.IsStatusBarEnabled = false;
                core.ContextMenuRequested += delegate (object s, CoreWebView2ContextMenuRequestedEventArgs args)
                {
                    try
                    {
                        if (args.ContextMenuTarget != null &&
                            args.ContextMenuTarget.Kind == CoreWebView2ContextMenuTargetKind.Image &&
                            !string.IsNullOrEmpty(args.ContextMenuTarget.SourceUri))
                        {
                            string imgUri = args.ContextMenuTarget.SourceUri;
                            CoreWebView2ContextMenuItem saveJpgItem = core.Environment.CreateContextMenuItem(
                                "Сохранить фото как JPG…", null, CoreWebView2ContextMenuItemKind.Command);
                            saveJpgItem.CustomItemSelected += delegate
                            {
                                BeginInvoke((Action)(delegate { SaveImageAsJpg(tab, imgUri, ""); }));
                            };
                            args.MenuItems.Insert(0, saveJpgItem);
                        }
                    }
                    catch { }
                };

                core.NavigationStarting += delegate (object s, CoreWebView2NavigationStartingEventArgs args)
                {
                    if (args.Uri.StartsWith("terralume://", StringComparison.OrdinalIgnoreCase))
                    {
                        args.Cancel = true;
                        BeginInvoke((Action)(delegate { NavigateTab(tab, args.Uri); }));
                        return;
                    }
                    if (!args.Uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase) &&
                        !args.Uri.StartsWith("about:", StringComparison.OrdinalIgnoreCase))
                    {
                        if (_cfg.AntivirusEnabled)
                        {
                            string avReason;
                            if (BrowserAntivirus.CheckUrl(args.Uri, out avReason))
                            {
                                args.Cancel = true;
                                BrowserAntivirus.RecordBlockedSite(args.Uri, avReason);
                                string warnUrl = args.Uri;
                                string warnReason = avReason;
                                BeginInvoke((Action)(delegate
                                {
                                    if (_closing || IsDisposed || !tab.Ready || tab.View == null || tab.View.IsDisposed) return;
                                    try
                                    {
                                        string html = BrowserAntivirus.BuildWarningHtml(warnUrl, warnReason, _cfg.IsDark, _cfg.AccentColor);
                                        tab.View.CoreWebView2.NavigateToString(html);
                                    }
                                    catch { }
                                }));
                                return;
                            }
                        }
                        tab.BlockedAds = 0;
                        tab.ReaderActive = false;
                        tab.Translated = false;
                        tab.TranslatedLang = "";
                        if (tab == CurrentTab()) BeginInvoke((Action)(delegate { UpdateAdBlockBtn(); UpdateReaderBtn(); UpdateTranslateBtn(); }));
                    }
                    // Не даём Chromium восстанавливать мёртвый скелетон NavigateToString кнопкой «Назад/Вперёд» (в т.ч. с кнопки мыши)!
                    if (args.NavigationKind == CoreWebView2NavigationKind.BackOrForward &&
                        (args.Uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ||
                         args.Uri.StartsWith("about:", StringComparison.OrdinalIgnoreCase)))
                    {
                        if (!tab.IsNavigatingHistory && tab.BackStack.Count > 0 &&
                            tab.BackStack.Peek().StartsWith("terralume://", StringComparison.OrdinalIgnoreCase))
                        {
                            args.Cancel = true;
                            BeginInvoke((Action)(delegate { GoBackTab(tab); }));
                            return;
                        }
                    }
                    if (!args.Uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase) &&
                        !args.Uri.StartsWith("about:", StringComparison.OrdinalIgnoreCase))
                    {
                        // Не перетираем LogicalUrl и SearchSeq до фактического перехода (SourceChanged),
                        // иначе при сбое или нажатии «Обновить» Reload() перезагружал бы скелетоны поиска!
                        tab.PendingUrl = args.Uri;
                        tab.Loading = true;
                        if (tab == CurrentTab())
                            _loadBarFill.Width = Math.Max(40, _loadBarBg.Width / 4);
                    }
                };

                core.NavigationCompleted += delegate (object s, CoreWebView2NavigationCompletedEventArgs args)
                {
                    try
                    {
                        if (!tab.LogicalUrl.StartsWith("terralume://", StringComparison.OrdinalIgnoreCase))
                        {
                            if (_cfg.AdBlockEnabled)
                                core.ExecuteScriptAsync(AdBlocker.CosmeticScript);
                            if (_cfg.AntivirusEnabled)
                                core.ExecuteScriptAsync(BrowserAntivirus.PageScanScript);
                            core.ExecuteScriptAsync(PasswordStore.CaptureScript);
                        }
                    }
                    catch { }
                    tab.Loading = false;
                    tab.PendingUrl = "";
                    if (tab == CurrentTab())
                    {
                        _loadBarFill.Width = 0;
                        UpdateNavButtons(tab);
                    }
                    if (args.IsSuccess && !tab.LogicalUrl.StartsWith("terralume://", StringComparison.OrdinalIgnoreCase))
                    {
                        HistoryStore.Add(tab.Title, tab.LogicalUrl, false);
                    }
                    UpdateTabFaviconAsync(tab);
                };

                core.DocumentTitleChanged += delegate
                {
                    string dt = core.DocumentTitle;
                    if (!string.IsNullOrEmpty(dt))
                    {
                        tab.Title = dt;
                        int ti = _tabs.IndexOf(tab);
                        if (ti >= 0) _tabStrip.SetTabTitle(ti, dt);
                        if (tab == CurrentTab())
                            Text = dt + " — " + AppName;
                    }
                };

                core.SourceChanged += delegate
                {
                    string src = core.Source;
                    if (!string.IsNullOrEmpty(src) && !src.StartsWith("about:", StringComparison.OrdinalIgnoreCase) && !src.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!tab.IsNavigatingHistory &&
                            !string.IsNullOrEmpty(tab.LogicalUrl) &&
                            !string.Equals(tab.LogicalUrl, src, StringComparison.OrdinalIgnoreCase))
                        {
                            PushBackHistory(tab, tab.LogicalUrl);
                            tab.ForwardStack.Clear();
                        }
                        tab.IsNavigatingHistory = false;
                        tab.SearchSeq++;
                        tab.PendingUrl = "";
                        tab.LogicalUrl = src;
                        if (tab == CurrentTab())
                        {
                            UpdateAddressBar(tab);
                            UpdateNavButtons(tab);
                        }
                    }
                    else if (!string.IsNullOrEmpty(src) && !tab.LogicalUrl.StartsWith("terralume://", StringComparison.OrdinalIgnoreCase))
                    {
                        // Если WebView2 всё же откатился на внутреннюю data:/about:blank — принудительно перерисовываем свежий поиск из стека!
                        if (tab.BackStack.Count > 0 && tab.BackStack.Peek().StartsWith("terralume://", StringComparison.OrdinalIgnoreCase))
                        {
                            BeginInvoke((Action)(delegate
                            {
                                if (_closing || tab.View.IsDisposed || !tab.Ready) return;
                                GoBackTab(tab);
                            }));
                        }
                        else
                        {
                            BeginInvoke((Action)(delegate
                            {
                                if (_closing || tab.View.IsDisposed || !tab.Ready) return;
                                tab.View.CoreWebView2.ExecuteScriptAsync("if(window.tlRequestMissingCells)window.tlRequestMissingCells();");
                            }));
                        }
                    }
                };

                try
                {
                    core.DownloadStarting += delegate (object s, CoreWebView2DownloadStartingEventArgs args)
                    {
                        try
                        {
                            args.Cancel = false;
                            args.Handled = true;
                            CoreWebView2DownloadOperation op = args.DownloadOperation;
                            long tot = 0;
                            try { tot = (long)(op.TotalBytesToReceive ?? 0); } catch { }
                            DownloadEntry entry = DownloadsStore.Add(args.ResultFilePath, op.Uri, tot);
                            if (_cfg.AntivirusEnabled)
                            {
                                string preReason;
                                if (BrowserAntivirus.CheckDownloadStart(op.Uri, args.ResultFilePath, out preReason))
                                    BrowserAntivirus.RecordDownloadWarning(entry.FileName, preReason);
                            }
                            BeginInvoke((Action)(delegate
                            {
                                if (_closing || IsDisposed) return;
                                TriggerDownloadFly(entry.FileName);
                                _downloadsBtn.Invalidate();
                                if (_downloadsPopover != null && _downloadsPopover.Visible)
                                    _downloadsPopover.RefreshData();
                            }));
                            op.BytesReceivedChanged += delegate
                            {
                                long tr = 0;
                                try { tr = (long)(op.TotalBytesToReceive ?? 0); } catch { }
                                DownloadsStore.Update(entry, op.BytesReceived, tr, "downloading", op.ResultFilePath);
                                BeginInvoke((Action)(delegate
                                {
                                    if (_closing || IsDisposed) return;
                                    _downloadsBtn.Invalidate();
                                    if (_downloadsPopover != null && _downloadsPopover.Visible)
                                        _downloadsPopover.RefreshData();
                                }));
                            };
                            op.StateChanged += delegate
                            {
                                string st = "downloading";
                                if (op.State == CoreWebView2DownloadState.Completed) st = "completed";
                                else if (op.State == CoreWebView2DownloadState.Interrupted) st = "failed";
                                long tr = 0;
                                try { tr = (long)(op.TotalBytesToReceive ?? 0); } catch { }
                                DownloadsStore.Update(entry, op.BytesReceived, tr, st, op.ResultFilePath);
                                BeginInvoke((Action)(delegate
                                {
                                    if (_closing || IsDisposed) return;
                                    if (st == "completed")
                                    {
                                        _downloadsDot = true;
                                        if (_cfg.AntivirusEnabled && !string.IsNullOrEmpty(op.ResultFilePath))
                                            BrowserAntivirus.ScanFileAsync(op.ResultFilePath, null);
                                    }
                                    _downloadsBtn.Invalidate();
                                    if (_downloadsPopover != null && _downloadsPopover.Visible)
                                        _downloadsPopover.RefreshData();
                                }));
                            };
                        }
                        catch { }
                    };
                }
                catch { }

                core.FaviconChanged += delegate
                {
                    UpdateTabFaviconAsync(tab);
                };

                try
                {
                    // Не перехватываем Media/Font/Stylesheet/TextTrack/Websocket, чтобы потоковое видео (YouTube) грузилось без задержек!
                    CoreWebView2WebResourceContext[] filterContexts = new CoreWebView2WebResourceContext[]
                    {
                        CoreWebView2WebResourceContext.Script,
                        CoreWebView2WebResourceContext.XmlHttpRequest,
                        CoreWebView2WebResourceContext.Fetch,
                        CoreWebView2WebResourceContext.Image,
                        CoreWebView2WebResourceContext.Ping,
                        CoreWebView2WebResourceContext.Other
                    };
                    for (int fi = 0; fi < filterContexts.Length; fi++)
                        core.AddWebResourceRequestedFilter("*", filterContexts[fi]);

                    var _initAb = SyncAdBlockEarlyScriptAsync(tab);
                    var _initMp = core.AddScriptToExecuteOnDocumentCreatedAsync(MiniPlayerBar.MediaProbeInitScript);

                    core.WebResourceRequested += delegate (object s, CoreWebView2WebResourceRequestedEventArgs args)
                    {
                        try
                        {
                            if (args.ResourceContext != CoreWebView2WebResourceContext.Document)
                            {
                                string reqUri = args.Request != null ? (args.Request.Uri ?? "") : "";
                                if (AdBlocker.IsFastBypassUrl(reqUri))
                                    return;
                                if (_cfg.AntivirusEnabled)
                                {
                                    string avResReason;
                                    if (BrowserAntivirus.CheckResource(reqUri, out avResReason))
                                    {
                                        args.Response = AdBlocker.BuildBlockedResponse(core.Environment, args.ResourceContext, reqUri);
                                        return;
                                    }
                                }
                                if (_cfg.AdBlockEnabled && AdBlocker.ShouldBlock(reqUri))
                                {
                                    args.Response = AdBlocker.BuildBlockedResponse(core.Environment, args.ResourceContext, reqUri);
                                    tab.BlockedAds++;
                                    System.Threading.Interlocked.Increment(ref _totalBlockedAds);
                                    if (tab == CurrentTab())
                                        ScheduleAdBlockUiUpdate();
                                }
                            }
                        }
                        catch { }
                    };
                    core.DOMContentLoaded += delegate
                    {
                        try
                        {
                            if (!tab.LogicalUrl.StartsWith("terralume://", StringComparison.OrdinalIgnoreCase))
                            {
                                if (_cfg.AdBlockEnabled)
                                    core.ExecuteScriptAsync(AdBlocker.CosmeticScript);
                                if (_cfg.AntivirusEnabled)
                                    core.ExecuteScriptAsync(BrowserAntivirus.PageScanScript);
                                core.ExecuteScriptAsync(PasswordStore.CaptureScript);
                            }
                        }
                        catch { }
                    };
                }
                catch { }

                core.IsDocumentPlayingAudioChanged += delegate
                {
                    BeginInvoke((Action)(delegate
                    {
                        if (_closing || tab.View.IsDisposed || !tab.Ready) return;
                        try
                        {
                            if (core.IsDocumentPlayingAudio)
                            {
                                _mediaTab = tab;
                                _mediaDismissed = false;
                            }
                        }
                        catch { }
                        SyncTabAudioIndicator(tab);
                        PollActiveMediaTabAsync();
                    }));
                };

                core.IsMutedChanged += delegate
                {
                    BeginInvoke((Action)(delegate
                    {
                        if (_closing || tab.View.IsDisposed || !tab.Ready) return;
                        SyncTabAudioIndicator(tab);
                        if (_mediaTab == tab) PollActiveMediaTabAsync();
                    }));
                };

                core.ContainsFullScreenElementChanged += delegate
                {
                    BeginInvoke((Action)(delegate
                    {
                        if (_closing || tab.View.IsDisposed) return;
                        if (tab == CurrentTab() && !_showingHome)
                            SetVideoFullscreen(core.ContainsFullScreenElement);
                        else if (!core.ContainsFullScreenElement && _isVideoFullscreen)
                            SetVideoFullscreen(false);
                    }));
                };

                core.NewWindowRequested += delegate (object s, CoreWebView2NewWindowRequestedEventArgs args)
                {
                    string target = args.Uri ?? "";
                    bool isBlankPopup = string.IsNullOrEmpty(target) || string.Equals(target, "about:blank", StringComparison.OrdinalIgnoreCase);
                    bool isPopup = (args.WindowFeatures != null && args.WindowFeatures.HasSize)
                        || isBlankPopup
                        || IsAuthPopupUrl(target);
                    if (isPopup && _env != null && !IsDisposed && !_closing)
                    {
                        args.Handled = true;
                        CoreWebView2Deferral def = args.GetDeferral();
                        int pw = 520, ph = 680;
                        try
                        {
                            if (args.WindowFeatures != null && args.WindowFeatures.HasSize)
                            {
                                int fw = (int)args.WindowFeatures.Width;
                                int fh = (int)args.WindowFeatures.Height;
                                if (fw >= 320 && fw <= 1100) pw = fw;
                                if (fh >= 360 && fh <= 900) ph = fh;
                            }
                        }
                        catch { }
                        OpenAuthPopupAsync(args, def, pw, ph);
                        return;
                    }
                    args.Handled = true;
                    if (!string.IsNullOrEmpty(target))
                        BeginInvoke((Action)(delegate { AddTab(target, true); }));
                };

                NavigateTab(tab, tab.LogicalUrl);
                if (switchTo && tab.LogicalUrl == NewTabUrl && !_addressBar.Focused && !_userEditingAddress)
                {
                    _suppressSuggest = true;
                    _addressBar.Focus();
                    _suppressSuggest = false;
                    DismissSuggestions();
                }
            }
            catch (Exception ex)
            {
                if (!_closing)
                    MessageBox.Show("Ошибка вкладки: " + ex.Message, AppName);
            }
        }

        private static bool IsAuthPopupUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return false;
            string u = url.ToLowerInvariant();
            return u.Contains("accounts.google.")
                || u.Contains("accounts.youtube.")
                || u.Contains("appleid.apple.com")
                || u.Contains("login.microsoftonline.")
                || u.Contains("github.com/login/oauth")
                || u.Contains("discord.com/oauth2")
                || u.Contains("oauth.vk.")
                || u.Contains("id.vk.")
                || u.Contains("oauth.yandex.")
                || u.Contains("deviantart.com/users/login")
                || u.Contains("/o/oauth2")
                || u.Contains("/gsi/");
        }

        private async void OpenAuthPopupAsync(CoreWebView2NewWindowRequestedEventArgs args, CoreWebView2Deferral def, int pw, int ph)
        {
            Form pop = null;
            WebView2 popView = null;
            try
            {
                bool dark = _cfg != null && _cfg.IsDark;
                pop = new Form();
                pop.Text = "Вход — TerraLume";
                pop.StartPosition = FormStartPosition.CenterParent;
                pop.Size = new Size(pw, ph);
                pop.MinimumSize = new Size(380, 480);
                pop.BackColor = dark ? Color.FromArgb(24, 25, 31) : Color.White;
                pop.ShowInTaskbar = false;
                try { if (Icon != null) pop.Icon = Icon; } catch { }

                popView = new WebView2();
                popView.Dock = DockStyle.Fill;
                popView.DefaultBackgroundColor = pop.BackColor;
                pop.Controls.Add(popView);

                pop.FormClosed += delegate
                {
                    try { if (popView != null && !popView.IsDisposed) popView.Dispose(); } catch { }
                };

                pop.Show(this);
                await popView.EnsureCoreWebView2Async(_env);
                if (pop.IsDisposed || popView.IsDisposed) return;

                CoreWebView2 pcore = popView.CoreWebView2;
                pcore.Settings.AreDefaultScriptDialogsEnabled = true;
                pcore.Settings.IsGeneralAutofillEnabled = true;
                pcore.Settings.IsPasswordAutosaveEnabled = true;
                pcore.Profile.PreferredColorScheme = dark
                    ? CoreWebView2PreferredColorScheme.Dark
                    : CoreWebView2PreferredColorScheme.Light;

                pcore.DocumentTitleChanged += delegate
                {
                    try
                    {
                        if (!pop.IsDisposed && !string.IsNullOrEmpty(pcore.DocumentTitle))
                            pop.Text = pcore.DocumentTitle + " — TerraLume";
                    }
                    catch { }
                };
                pcore.WindowCloseRequested += delegate
                {
                    try { if (!pop.IsDisposed) pop.Close(); } catch { }
                };
                pcore.NewWindowRequested += delegate (object s2, CoreWebView2NewWindowRequestedEventArgs a2)
                {
                    string u2 = a2.Uri ?? "";
                    a2.Handled = true;
                    if (!string.IsNullOrEmpty(u2) && !string.Equals(u2, "about:blank", StringComparison.OrdinalIgnoreCase))
                        BeginInvoke((Action)(delegate { AddTab(u2, true); }));
                };

                args.NewWindow = pcore;
            }
            catch
            {
                try { if (pop != null && !pop.IsDisposed) pop.Close(); } catch { }
                try
                {
                    string fallback = args.Uri ?? "";
                    if (!string.IsNullOrEmpty(fallback) && !string.Equals(fallback, "about:blank", StringComparison.OrdinalIgnoreCase))
                        BeginInvoke((Action)(delegate { AddTab(fallback, true); }));
                }
                catch { }
            }
            finally
            {
                try { def.Complete(); } catch { }
            }
        }

        private void ReloadTab(BrowserTab t)
        {
            if (t == null || !t.Ready || t.View.IsDisposed)
                return;
            string u = t.LogicalUrl ?? "";
            if (u.StartsWith("terralume://", StringComparison.OrdinalIgnoreCase))
            {
                NavigateTab(t, u);
                return;
            }
            string src = "";
            try { src = t.View.CoreWebView2.Source ?? ""; } catch { }
            if (string.IsNullOrEmpty(src) ||
                src.StartsWith("about:", StringComparison.OrdinalIgnoreCase) ||
                src.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrEmpty(u))
                    NavigateTab(t, u);
                return;
            }
            t.View.CoreWebView2.Reload();
        }

        private static void PushBackHistory(BrowserTab tab, string url)
        {
            if (tab == null || string.IsNullOrEmpty(url)) return;
            if (url.Equals(NewTabUrl, StringComparison.OrdinalIgnoreCase)) return;
            if (tab.BackStack.Count > 0 && string.Equals(tab.BackStack.Peek(), url, StringComparison.OrdinalIgnoreCase))
                return;
            if (tab.BackStack.Count >= 50)
            {
                string[] arr = tab.BackStack.ToArray();
                tab.BackStack.Clear();
                for (int i = Math.Min(arr.Length - 1, 39); i >= 0; i--)
                    tab.BackStack.Push(arr[i]);
            }
            tab.BackStack.Push(url);
        }

        private void GoBackTab(BrowserTab t)
        {
            if (t == null || !t.Ready || t.View.IsDisposed) return;
            if (t.BackStack.Count > 0)
            {
                string prev = t.BackStack.Pop();
                if (!string.IsNullOrEmpty(t.LogicalUrl) && !string.Equals(t.LogicalUrl, prev, StringComparison.OrdinalIgnoreCase))
                    t.ForwardStack.Push(t.LogicalUrl);

                if (prev.StartsWith("terralume://", StringComparison.OrdinalIgnoreCase))
                {
                    NavigateTab(t, prev, true);
                    return;
                }
                t.IsNavigatingHistory = true;
                t.SearchSeq++;
                t.PendingUrl = "";
                t.LogicalUrl = prev;
                if (t == CurrentTab())
                {
                    UpdateAddressBar(t, true);
                    UpdateNavButtons(t);
                }
                string src = "";
                try { src = t.View.CoreWebView2.Source ?? ""; } catch { }
                if (!string.IsNullOrEmpty(src) && !src.StartsWith("about:", StringComparison.OrdinalIgnoreCase) && !src.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && t.View.CoreWebView2.CanGoBack)
                    t.View.CoreWebView2.GoBack();
                else
                    t.View.CoreWebView2.Navigate(prev);
                return;
            }
            if (t.View.CoreWebView2.CanGoBack)
                t.View.CoreWebView2.GoBack();
        }

        private void GoForwardTab(BrowserTab t)
        {
            if (t == null || !t.Ready || t.View.IsDisposed) return;
            if (t.ForwardStack.Count > 0)
            {
                string next = t.ForwardStack.Pop();
                if (!string.IsNullOrEmpty(t.LogicalUrl) && !string.Equals(t.LogicalUrl, next, StringComparison.OrdinalIgnoreCase))
                    PushBackHistory(t, t.LogicalUrl);

                if (next.StartsWith("terralume://", StringComparison.OrdinalIgnoreCase))
                {
                    NavigateTab(t, next, true);
                    return;
                }
                t.IsNavigatingHistory = true;
                t.SearchSeq++;
                t.PendingUrl = "";
                t.LogicalUrl = next;
                if (t == CurrentTab())
                {
                    UpdateAddressBar(t, true);
                    UpdateNavButtons(t);
                }
                string src = "";
                try { src = t.View.CoreWebView2.Source ?? ""; } catch { }
                if (!string.IsNullOrEmpty(src) && !src.StartsWith("about:", StringComparison.OrdinalIgnoreCase) && !src.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && t.View.CoreWebView2.CanGoForward)
                    t.View.CoreWebView2.GoForward();
                else
                    t.View.CoreWebView2.Navigate(next);
                return;
            }
            if (t.View.CoreWebView2.CanGoForward)
                t.View.CoreWebView2.GoForward();
        }

        private void NavigateTab(BrowserTab tab, string target)
        {
            NavigateTab(tab, target, false);
        }

        private void NavigateTab(BrowserTab tab, string target, bool fromHistory)
        {
            if (tab == null || !tab.Ready || tab.View.IsDisposed)
                return;

            string url = (target ?? "").Trim();
            if (url.Length == 0)
                url = NewTabUrl;

            if (!fromHistory && !string.IsNullOrEmpty(tab.LogicalUrl) && !string.Equals(tab.LogicalUrl, url, StringComparison.OrdinalIgnoreCase))
            {
                PushBackHistory(tab, tab.LogicalUrl);
                tab.ForwardStack.Clear();
            }

            tab.IsNavigatingHistory = false;
            tab.SearchSeq++;
            int mySeq = tab.SearchSeq;
            tab.LogicalUrl = url;
            int idx = _tabs.IndexOf(tab);
            if (tab == CurrentTab())
            {
                LayoutSearchRow();
                UpdateNavButtons(tab);
            }

            if (url.StartsWith("terralume://", StringComparison.OrdinalIgnoreCase))
            {
                Uri u;
                if (!Uri.TryCreate(url, UriKind.Absolute, out u))
                    url = NewTabUrl;
                Uri.TryCreate(url, UriKind.Absolute, out u);
                string host = (u != null ? u.Host : "newtab").ToLowerInvariant();

                if (host == "home")
                {
                    ShowHome();
                    return;
                }

                if (host == "history")
                {
                    tab.LogicalUrl = HistoryUrl;
                    tab.Title = "История";
                    if (idx >= 0)
                    {
                        _tabStrip.SetTabTitle(idx, tab.Title);
                        _tabStrip.SetTabFavicon(idx, CreateBrandIconBitmap());
                    }
                    tab.View.CoreWebView2.NavigateToString(SearchEngine.RenderHistoryHtml(_cfg, HistoryStore.GetAll()));
                    if (tab == CurrentTab())
                    {
                        Text = "История — " + AppName;
                        UpdateAddressBar(tab, true);
                        tab.View.Focus();
                    }
                    return;
                }

                if (host == "settings")
                {
                    tab.Title = "Настройки";
                    if (idx >= 0)
                    {
                        _tabStrip.SetTabTitle(idx, tab.Title);
                        _tabStrip.SetTabFavicon(idx, CreateBrandIconBitmap());
                    }
                    tab.View.CoreWebView2.NavigateToString(SearchEngine.RenderSettingsHtml(_cfg));
                    if (tab == CurrentTab())
                    {
                        Text = "Настройки — " + AppName;
                        UpdateAddressBar(tab, true);
                        tab.View.Focus();
                    }
                    return;
                }

                if (host == "ai")
                {
                    string q = ExtractQueryParam(u != null ? u.Query : "", "q").Trim();
                    tab.LogicalUrl = string.IsNullOrEmpty(q) ? AiUrl : (AiUrl + "?q=" + Uri.EscapeDataString(q));
                    tab.Title = string.IsNullOrEmpty(q) ? "ИИ TerraLume" : (q + " — ИИ TerraLume");
                    tab.SearchSeq++;
                    int aiSeq = tab.SearchSeq;
                    tab.ActiveSearchSeq = aiSeq;
                    if (idx >= 0)
                    {
                        _tabStrip.SetTabTitle(idx, tab.Title);
                        _tabStrip.SetTabFavicon(idx, CreateBrandIconBitmap());
                    }
                    AiOverviewResponse cachedAi = string.IsNullOrEmpty(q) ? null : SearchEngine.TryGetCachedAiOverview(q);
                    tab.View.CoreWebView2.NavigateToString(SearchEngine.RenderAiTabHtml(q, cachedAi, _cfg));
                    if (tab == CurrentTab())
                    {
                        Text = tab.Title + " — " + AppName;
                        UpdateAddressBar(tab, true);
                        tab.View.Focus();
                    }
                    if (!string.IsNullOrEmpty(q) && cachedAi == null)
                    {
                        Task<AiOverviewResponse> aiTask = Task.Factory.StartNew<AiOverviewResponse>(delegate
                        {
                            try
                            {
                                AiOverviewResponse util = SearchEngine.TryBuildUtilityAnswer(q);
                                if (util != null)
                                    return util;
                                SearchResponse wr = SearchEngine.TryGetCachedWebResponse(q, 1);
                                if (wr == null)
                                    wr = SearchEngine.Search(q, 1);
                                return SearchEngine.BuildAiOverview(q, wr);
                            }
                            catch { return null; }
                        });
                        PushSideAiWhenReady(tab, aiSeq, aiTask);
                    }
                    return;
                }

                if (host == "search")
                {
                    string q = ExtractQueryParam(u != null ? u.Query : "", "q");
                    string tabMode = ExtractQueryParam(u != null ? u.Query : "", "tab").ToLowerInvariant();
                    string pageStr = ExtractQueryParam(u != null ? u.Query : "", "page");
                    int pageNum = 1;
                    if (!int.TryParse(pageStr, out pageNum) || pageNum < 1)
                        pageNum = 1;
                    bool isImages = (tabMode == "images");
                    if (q.Length == 0)
                    {
                        NavigateTab(tab, NewTabUrl);
                        return;
                    }
                    tab.Title = q + (isImages ? " — Картинки TerraLume" : (pageNum > 1 ? " — стр. " + pageNum + " — Поиск TerraLume" : " — Поиск TerraLume"));
                    if (pageNum == 1)
                        HistoryStore.Add(q, url, true);
                    if (idx >= 0)
                    {
                        _tabStrip.SetTabTitle(idx, tab.Title);
                        _tabStrip.SetTabFavicon(idx, CreateBrandIconBitmap());
                    }
                    string reqUrl = url;
                    if (tab == CurrentTab())
                    {
                        Text = tab.Title + " — " + AppName;
                        UpdateAddressBar(tab, true);
                    }
                    if (isImages)
                    {
                        tab.View.CoreWebView2.NavigateToString(SearchEngine.RenderLoadingHtml(q, _cfg));
                        Task.Factory.StartNew(delegate
                        {
                            ImageSearchResponse imgResp = SearchEngine.SearchImages(q, _cfg.SafeSearch);
                            string htmlOut = SearchEngine.RenderImagesHtml(imgResp, _cfg);
                            if (_closing || IsDisposed) return;
                            try
                            {
                                BeginInvoke((Action)(delegate
                                {
                                    if (_closing || tab.View.IsDisposed || tab.SearchSeq != mySeq)
                                        return;
                                    tab.View.CoreWebView2.NavigateToString(htmlOut);
                                    if (tab == CurrentTab())
                                        _loadBarFill.Width = 0;
                                }));
                            }
                            catch { }
                        });
                        return;
                    }

                    // 0 мс мгновенный показ 3 колонок (Сайты | Картинки | Видео) — каждая ячейка догружается независимо и параллельно!
                    SearchResponse cachedWeb = SearchEngine.TryGetCachedWebResponse(q, pageNum);
                    SearchResponse shellResp = cachedWeb ?? new SearchResponse { Query = q, Page = pageNum, Results = null };
                    tab.View.CoreWebView2.NavigateToString(SearchEngine.RenderSearchHtml(shellResp, _cfg));
                    if (tab == CurrentTab())
                        _loadBarFill.Width = (cachedWeb != null) ? 0 : (_loadBarBg.Width / 2);

                    tab.ActiveSearchSeq = mySeq;
                    Task<SearchResponse> webTaskForAi = null;
                    if (cachedWeb == null)
                    {
                        Task<SearchResponse> webTask = Task.Factory.StartNew<SearchResponse>(delegate
                        {
                            try { return SearchEngine.Search(q, pageNum); } catch { return new SearchResponse { Query = q, Page = pageNum, Results = new List<SearchResult>(), Error = "Ошибка поиска." }; }
                        });
                        webTaskForAi = webTask;
                        PushSideSitesWhenReady(tab, mySeq, q, pageNum, webTask);
                    }
                    if (pageNum == 1 && SearchEngine.TryGetCachedAiOverview(q) == null)
                    {
                        SearchResponse aiSeedWeb = cachedWeb;
                        Task<SearchResponse> aiWebTask = webTaskForAi;
                        Task<AiOverviewResponse> aiTask = Task.Factory.StartNew<AiOverviewResponse>(delegate
                        {
                            try
                            {
                                SearchResponse wr = aiSeedWeb;
                                if (wr == null && aiWebTask != null)
                                    try { wr = aiWebTask.Result; } catch { }
                                return SearchEngine.BuildAiOverview(q, wr);
                            }
                            catch { return null; }
                        });
                        PushSideAiWhenReady(tab, mySeq, aiTask);
                    }
                    if (SearchEngine.TryGetCachedImages(q, true) == null)
                    {
                        Task<ImageSearchResponse> parallelImgTask = Task.Factory.StartNew<ImageSearchResponse>(delegate
                        {
                            try { return SearchEngine.SearchImages(q, true); } catch { return null; }
                        });
                        PushSideImagesWhenReady(tab, mySeq, parallelImgTask);
                    }
                    if (SearchEngine.TryGetCachedVideoResponse(q) == null)
                    {
                        Task<VideoSearchResponse> parallelVidTask = Task.Factory.StartNew<VideoSearchResponse>(delegate
                        {
                            try { return SearchEngine.SearchVideos(q); } catch { return null; }
                        });
                        PushSideVideosWhenReady(tab, mySeq, parallelVidTask);
                    }
                    if (SearchEngine.TryGetCachedShopResponse(q) == null)
                    {
                        Task<ShopSearchResponse> parallelShopTask = Task.Factory.StartNew<ShopSearchResponse>(delegate
                        {
                            try { return SearchEngine.SearchShopping(q); } catch { return null; }
                        });
                        PushSideShopWhenReady(tab, mySeq, parallelShopTask);
                    }
                    return;
                }

                // newtab
                tab.LogicalUrl = NewTabUrl;
                tab.Title = "Новая вкладка";
                if (idx >= 0)
                {
                    _tabStrip.SetTabTitle(idx, tab.Title);
                    _tabStrip.SetTabFavicon(idx, CreateBrandIconBitmap());
                }
                tab.View.CoreWebView2.NavigateToString(SearchEngine.RenderNewTabHtml(_cfg, HistoryStore.GetAll()));
                if (tab == CurrentTab())
                {
                    LayoutSearchRow();
                    Text = "Новая вкладка — " + AppName;
                    if (!_userEditingAddress)
                        UpdateAddressBar(tab, true);
                }
                return;
            }

            if (tab == CurrentTab())
            {
                _loadBarFill.Width = Math.Max(40, _loadBarBg.Width / 4);
                UpdateAddressBar(tab, true);
            }
            tab.View.CoreWebView2.Navigate(url);
        }

        private void SendSideImagesPayload(BrowserTab tab, ImageSearchResponse imgResp)
        {
            List<Dictionary<string, object>> arr = new List<Dictionary<string, object>>();
            if (imgResp != null && imgResp.Results != null)
            {
                int lim = Math.Min(30, imgResp.Results.Count);
                for (int i = 0; i < lim; i++)
                {
                    ImageResult im = imgResp.Results[i];
                    Dictionary<string, object> d = new Dictionary<string, object>();
                    d["title"] = im.Title ?? "";
                    d["thumb"] = im.ThumbUrl ?? "";
                    d["img"] = im.ImageUrl ?? "";
                    d["page"] = im.PageUrl ?? "";
                    d["dom"] = im.Domain ?? "";
                    d["nsfw"] = im.IsSensitive;
                    arr.Add(d);
                }
            }
            Dictionary<string, object> payload = new Dictionary<string, object>();
            payload["type"] = "side_images";
            payload["items"] = arr;
            payload["vqd"] = imgResp != null ? (imgResp.Vqd ?? "") : "";
            payload["next"] = imgResp != null ? (imgResp.NextPath ?? "") : "";
            System.Web.Script.Serialization.JavaScriptSerializer js = new System.Web.Script.Serialization.JavaScriptSerializer();
            tab.View.CoreWebView2.PostWebMessageAsJson(js.Serialize(payload));
        }

        private void SendSideAiPayload(BrowserTab tab, AiOverviewResponse aiResp)
        {
            Dictionary<string, object> payload = new Dictionary<string, object>();
            payload["type"] = "side_ai";
            payload["html"] = SearchEngine.RenderAiOverviewInnerHtml(aiResp);
            payload["badge"] = (aiResp != null && !string.IsNullOrEmpty(aiResp.Badge)) ? aiResp.Badge : "Обзор от ИИ";
            payload["wikiHtml"] = (aiResp != null && aiResp.Wiki != null) ? SearchEngine.RenderWikiCardHtml(aiResp.Wiki) : "";
            System.Web.Script.Serialization.JavaScriptSerializer js = new System.Web.Script.Serialization.JavaScriptSerializer();
            tab.View.CoreWebView2.PostWebMessageAsJson(js.Serialize(payload));
        }

        private void PushSideAiWhenReady(BrowserTab tab, int mySeq, Task<AiOverviewResponse> aiTask)
        {
            Task.Factory.StartNew(delegate
            {
                AiOverviewResponse aiResp = null;
                try { aiResp = aiTask.Result; } catch { }
                if (_closing || IsDisposed) return;
                try
                {
                    BeginInvoke((Action)(delegate
                    {
                        if (_closing || tab.View.IsDisposed || !tab.Ready || tab.SearchSeq != mySeq)
                            return;
                        SendSideAiPayload(tab, aiResp);
                    }));
                }
                catch { }
            });
        }

        private void SendSideSitesPayload(BrowserTab tab, SearchResponse webResp)
        {
            string metaLine;
            string inner = SearchEngine.RenderSitesInnerHtml(webResp, out metaLine);
            Dictionary<string, object> payload = new Dictionary<string, object>();
            payload["type"] = "side_sites";
            payload["html"] = inner;
            payload["meta"] = metaLine;
            payload["wikiHtml"] = (webResp != null && webResp.Wiki != null) ? SearchEngine.RenderWikiCardHtml(webResp.Wiki) : "";
            System.Web.Script.Serialization.JavaScriptSerializer js = new System.Web.Script.Serialization.JavaScriptSerializer();
            js.MaxJsonLength = 12 * 1024 * 1024;
            tab.View.CoreWebView2.PostWebMessageAsJson(js.Serialize(payload));
        }

        private void PushSideSitesWhenReady(BrowserTab tab, int mySeq, string query, int pageNum, Task<SearchResponse> webTask)
        {
            Task.Factory.StartNew(delegate
            {
                SearchResponse webResp = null;
                try { webResp = webTask.Result; } catch { }
                if (webResp == null)
                    webResp = new SearchResponse { Query = query, Page = pageNum, Results = new List<SearchResult>(), Error = "Не удалось загрузить результаты поиска." };
                if (_closing || IsDisposed) return;
                try
                {
                    BeginInvoke((Action)(delegate
                    {
                        if (_closing || tab.View.IsDisposed || !tab.Ready || tab.SearchSeq != mySeq)
                            return;
                        SendSideSitesPayload(tab, webResp);
                        if (tab == CurrentTab())
                            _loadBarFill.Width = 0;
                    }));
                }
                catch { }
            });
        }

        private void SendSideVideosPayload(BrowserTab tab, VideoSearchResponse vidResp)
        {
            List<Dictionary<string, object>> arr = new List<Dictionary<string, object>>();
            if (vidResp != null && vidResp.Results != null)
            {
                for (int i = 0; i < vidResp.Results.Count; i++)
                {
                    VideoResult v = vidResp.Results[i];
                    Dictionary<string, object> d = new Dictionary<string, object>();
                    d["title"] = v.Title ?? "";
                    d["url"] = v.Url ?? "";
                    d["thumb"] = v.ThumbUrl ?? "";
                    d["author"] = v.Author ?? "";
                    d["dur"] = SearchEngine.FormatDuration(v.DurationSec);
                    d["views"] = SearchEngine.FormatViews(v.Views);
                    d["dom"] = v.Domain ?? "rutube.ru";
                    d["nsfw"] = v.IsSensitive;
                    arr.Add(d);
                }
            }
            Dictionary<string, object> payload = new Dictionary<string, object>();
            payload["type"] = "side_videos";
            payload["items"] = arr;
            System.Web.Script.Serialization.JavaScriptSerializer js = new System.Web.Script.Serialization.JavaScriptSerializer();
            tab.View.CoreWebView2.PostWebMessageAsJson(js.Serialize(payload));
        }

        private void SendSideShopPayload(BrowserTab tab, ShopSearchResponse shopResp)
        {
            List<Dictionary<string, object>> arr = new List<Dictionary<string, object>>();
            if (shopResp != null && shopResp.Results != null)
            {
                for (int i = 0; i < shopResp.Results.Count; i++)
                {
                    ShopResult s = shopResp.Results[i];
                    Dictionary<string, object> d = new Dictionary<string, object>();
                    d["title"] = s.Title ?? "";
                    d["url"] = s.Url ?? "";
                    d["thumb"] = s.ThumbUrl ?? "";
                    d["dom"] = s.Domain ?? "";
                    d["store"] = s.StoreName ?? "";
                    d["price"] = s.Price ?? "";
                    d["snip"] = s.Snippet ?? "";
                    arr.Add(d);
                }
            }
            Dictionary<string, object> payload = new Dictionary<string, object>();
            payload["type"] = "side_shop";
            payload["items"] = arr;
            System.Web.Script.Serialization.JavaScriptSerializer js = new System.Web.Script.Serialization.JavaScriptSerializer();
            tab.View.CoreWebView2.PostWebMessageAsJson(js.Serialize(payload));
        }

        private void PushSideShopWhenReady(BrowserTab tab, int mySeq, Task<ShopSearchResponse> shopTask)
        {
            Task.Factory.StartNew(delegate
            {
                ShopSearchResponse shopResp = null;
                try { shopResp = shopTask.Result; } catch { }
                if (_closing || IsDisposed) return;
                try
                {
                    BeginInvoke((Action)(delegate
                    {
                        if (_closing || tab.View.IsDisposed || !tab.Ready || tab.SearchSeq != mySeq)
                            return;
                        SendSideShopPayload(tab, shopResp);
                    }));
                }
                catch { }
            });
        }

        private void PushSideVideosWhenReady(BrowserTab tab, int mySeq, Task<VideoSearchResponse> vidTask)
        {
            Task.Factory.StartNew(delegate
            {
                VideoSearchResponse vidResp = null;
                try { vidResp = vidTask.Result; } catch { }
                if (_closing || IsDisposed) return;
                try
                {
                    BeginInvoke((Action)(delegate
                    {
                        if (_closing || tab.View.IsDisposed || !tab.Ready || tab.SearchSeq != mySeq)
                            return;
                        SendSideVideosPayload(tab, vidResp);
                    }));
                }
                catch { }
            });
        }

        private void PushSideImagesWhenReady(BrowserTab tab, int mySeq, Task<ImageSearchResponse> imgTask)
        {
            Task.Factory.StartNew(delegate
            {
                ImageSearchResponse imgResp = null;
                try { imgResp = imgTask.Result; } catch { }
                if (_closing || IsDisposed) return;
                try
                {
                    BeginInvoke((Action)(delegate
                    {
                        if (_closing || tab.View.IsDisposed || !tab.Ready || tab.SearchSeq != mySeq)
                            return;
                        SendSideImagesPayload(tab, imgResp);
                    }));
                }
                catch { }
            });
        }

        private void DismissSuggestions()
        {
            _suggestSeq++;
            _suggestTimer.Stop();
            _suggestPopup.HideNoFocus();
        }

        private void SelectTab(int index)
        {
            if (index < 0 || index >= _tabs.Count)
                return;
            if (_isVideoFullscreen && _tabs[index] != CurrentTab())
                SetVideoFullscreen(false);
            _userEditingAddress = false;
            DismissSuggestions();
            _showingHome = false;
            UndockMediaStage(true);
            _tabStrip.SetHomeActive(false);
            if (_homeView != null && !_homeView.IsDisposed)
                _homeView.Visible = false;
            _tabStrip.SetSelectedIndex(index);
            for (int i = 0; i < _tabs.Count; i++)
            {
                _tabs[i].View.Visible = (i == index);
            }
            BrowserTab t = _tabs[index];
            t.View.BringToFront();
            LayoutSearchRow();
            Text = t.Title + " — " + AppName;
            _loadBarFill.Width = t.Loading ? Math.Max(40, _loadBarBg.Width / 3) : 0;
            UpdateAddressBar(t, true);
            UpdateNavButtons(t);
            UpdateAdBlockBtn();
            UpdateReaderBtn();
            UpdateTranslateBtn();
            SyncMiniPlayerBgMusic();
            if (_passwordsBtn != null) _passwordsBtn.Invalidate();
        }

        private void CloseTab(int index)
        {
            if (index < 0 || index >= _tabs.Count)
                return;
            BrowserTab tab = _tabs[index];
            if (_isVideoFullscreen && tab == CurrentTab())
                SetVideoFullscreen(false);
            if (_stageDockedTab == tab)
                UndockMediaStage(false);
            if (_mediaTab == tab)
            {
                _mediaTab = null;
                _mediaDismissed = false;
                PushMediaInactive();
            }
            _tabs.RemoveAt(index);
            _contentHost.Controls.Remove(tab.View);
            tab.View.Dispose();
            _tabStrip.RemoveTab(index);

            if (_tabs.Count == 0)
            {
                ShowHome();
                return;
            }
            int next = Math.Min(index, _tabs.Count - 1);
            SelectTab(next);
        }

        private void ToggleTabMute(int index)
        {
            if (index < 0 || index >= _tabs.Count) return;
            BrowserTab tab = _tabs[index];
            if (tab == null || !tab.Ready || tab.View == null || tab.View.IsDisposed) return;
            try
            {
                tab.View.CoreWebView2.IsMuted = !tab.View.CoreWebView2.IsMuted;
                SyncTabAudioIndicator(tab);
            }
            catch { }
        }

        private void SyncTabAudioIndicator(BrowserTab tab)
        {
            if (tab == null || _closing || IsDisposed) return;
            int idx = _tabs.IndexOf(tab);
            if (idx < 0 || !tab.Ready || tab.View == null || tab.View.IsDisposed) return;
            bool playing = false;
            bool muted = false;
            try
            {
                playing = tab.View.CoreWebView2.IsDocumentPlayingAudio;
                muted = tab.View.CoreWebView2.IsMuted;
            }
            catch { }
            _tabStrip.SetTabAudio(idx, playing, muted);
        }

        private void OnTabRightClicked(int index, Point pt)
        {
            if (index < 0 || index >= _tabs.Count) return;
            BrowserTab tab = _tabs[index];
            ContextMenuStrip tm = new ContextMenuStrip();
            tm.ShowImageMargin = false;
            tm.Font = new Font("Segoe UI", 9.25f);
            tm.BackColor = _cfg.IsDark ? Color.FromArgb(41, 42, 45) : Color.White;
            tm.ForeColor = _cfg.IsDark ? Color.FromArgb(232, 234, 237) : Color.FromArgb(32, 33, 36);

            bool pinned = IsPinned(tab.LogicalUrl);
            ToolStripMenuItem pinItem = new ToolStripMenuItem(pinned ? "Открепить" : "Закрепить ниже");
            pinItem.Click += delegate
            {
                if (pinned)
                {
                    PinnedItem existing = FindPinned(tab.LogicalUrl);
                    if (existing != null) UnpinItem(existing);
                }
                else
                {
                    PinTab(tab);
                }
            };
            ToolStripMenuItem closeItem = new ToolStripMenuItem("Закрыть вкладку");
            closeItem.Click += delegate { CloseTab(index); };
            tm.Items.Add(pinItem);
            tm.Items.Add(new ToolStripSeparator());
            tm.Items.Add(closeItem);
            tm.Show(_tabStrip, pt);
        }

        private bool IsPinned(string url)
        {
            return FindPinned(url) != null;
        }

        private PinnedItem FindPinned(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            for (int i = 0; i < _pinnedItems.Count; i++)
            {
                if (string.Equals(_pinnedItems[i].Url, url, StringComparison.OrdinalIgnoreCase))
                    return _pinnedItems[i];
            }
            return null;
        }

        private void PinTab(BrowserTab tab)
        {
            if (tab == null || string.IsNullOrEmpty(tab.LogicalUrl))
                return;
            if (tab.LogicalUrl.StartsWith("terralume://newtab", StringComparison.OrdinalIgnoreCase))
                return;
            if (IsPinned(tab.LogicalUrl))
                return;

            string title = tab.Title;
            if (string.IsNullOrEmpty(title))
                title = FaviconResolver.GetDomain(tab.LogicalUrl);
            PinnedItem item = new PinnedItem { Title = title, Url = tab.LogicalUrl };
            _pinnedItems.Add(item);
            PinnedStore.Save(_pinnedItems);
            _pinnedBar.SetItems(_pinnedItems);
            LoadSinglePinnedIconAsync(item);
        }

        private void UnpinItem(PinnedItem item)
        {
            if (item == null) return;
            for (int i = _pinnedItems.Count - 1; i >= 0; i--)
            {
                if (string.Equals(_pinnedItems[i].Url, item.Url, StringComparison.OrdinalIgnoreCase))
                {
                    if (_pinnedItems[i].Favicon != null)
                        _pinnedItems[i].Favicon.Dispose();
                    _pinnedItems.RemoveAt(i);
                }
            }
            PinnedStore.Save(_pinnedItems);
            _pinnedBar.SetItems(_pinnedItems);
        }

        private void OnPinnedClicked(PinnedItem item, bool newTab)
        {
            if (item == null || string.IsNullOrEmpty(item.Url)) return;
            if (newTab)
            {
                AddTab(item.Url, true);
                return;
            }
            // Если вкладка с таким адресом уже открыта — переключаемся на неё
            for (int i = 0; i < _tabs.Count; i++)
            {
                if (string.Equals(_tabs[i].LogicalUrl, item.Url, StringComparison.OrdinalIgnoreCase))
                {
                    SelectTab(i);
                    return;
                }
            }
            BrowserTab cur = CurrentTab();
            if (cur != null && cur.Ready)
                NavigateTab(cur, item.Url);
            else
                AddTab(item.Url, true);
        }

        private void LoadPinnedIconsAsync()
        {
            for (int i = 0; i < _pinnedItems.Count; i++)
                LoadSinglePinnedIconAsync(_pinnedItems[i]);
        }

        private void LoadSinglePinnedIconAsync(PinnedItem item)
        {
            if (item == null || string.IsNullOrEmpty(item.Url)) return;
            if (item.Url.StartsWith("terralume://", StringComparison.OrdinalIgnoreCase))
            {
                _pinnedBar.RefreshIcon(item.Url, CreateBrandIconBitmap());
                return;
            }
            string url = item.Url;
            Task.Factory.StartNew(delegate
            {
                byte[] b = FaviconResolver.ResolveBytes(url);
                Bitmap bmp = FaviconResolver.BytesToBitmap(b, 14);
                if (bmp == null)
                    bmp = FaviconResolver.CreateMonogramBitmap(FaviconResolver.GetDomain(url), 14);
                if (_closing || IsDisposed) { bmp.Dispose(); return; }
                try { BeginInvoke((Action)(delegate { _pinnedBar.RefreshIcon(url, bmp); })); }
                catch { bmp.Dispose(); }
            });
        }

        private void OnTabMoved(int fromIdx, int toIdx)
        {
            if (fromIdx >= 0 && fromIdx < _tabs.Count && toIdx >= 0 && toIdx < _tabs.Count)
            {
                BrowserTab item = _tabs[fromIdx];
                _tabs.RemoveAt(fromIdx);
                _tabs.Insert(toIdx, item);
            }
        }

        private void SubmitAddress()
        {
            DismissSuggestions();
            _userEditingAddress = false;
            string target = ParseInput(_addressBar.Text);
            if (target.Length == 0)
                return;
            if (string.Equals(target.TrimEnd('/'), HomeUrl, StringComparison.OrdinalIgnoreCase))
            {
                ShowHome();
                return;
            }
            BrowserTab tab = CurrentTab();
            if (tab == null || _showingHome)
            {
                AddTab(target, true);
                return;
            }
            NavigateTab(tab, target);
            if (tab.Ready) tab.View.Focus();
        }

        private void ChooseSuggestion(SuggestItem item)
        {
            if (item == null) return;
            _userEditingAddress = false;
            DismissSuggestions();
            _suppressSuggest = true;
            _addressBar.Text = item.Kind == "search" ? item.Label : item.Target;
            _suppressSuggest = false;
            BrowserTab tab = CurrentTab();
            if (tab == null || _showingHome)
            {
                AddTab(item.Target, true);
                return;
            }
            NavigateTab(tab, item.Target);
            if (tab.Ready) tab.View.Focus();
        }

        private void ShowHistoryDropdown()
        {
            if (!_addressBar.Focused || _closing)
                return;
            List<SuggestItem> hist = HistoryStore.Match("", 8);
            if (hist.Count > 0)
                ShowSuggestions(hist);
        }

        private void ShowInstantSuggestions()
        {
            if (!_addressBar.Focused || _closing)
                return;
            string raw = (_addressBar.Text ?? "").Trim();
            List<string> cached = AutocompleteService.GetInstantCached(raw);
            List<SuggestItem> local = BuildSuggestionList(raw, cached);
            ShowSuggestions(local);
        }

        private void TriggerRemoteSuggestions()
        {
            if (!_addressBar.Focused || _closing)
                return;

            string raw = (_addressBar.Text ?? "").Trim();
            int seq = ++_suggestSeq;

            if (raw.Length < 1 || (!raw.Contains(" ") && HostRe.IsMatch(raw)))
                return;

            Task.Factory.StartNew(delegate
            {
                List<string> remote = AutocompleteService.FetchRemoteSuggestions(raw);
                if (_closing || IsDisposed || remote == null || remote.Count == 0)
                    return;
                try
                {
                    BeginInvoke((Action)(delegate
                    {
                        if (seq != _suggestSeq || !_addressBar.Focused || _closing)
                            return;
                        List<SuggestItem> merged = BuildSuggestionList(raw, remote);
                        ShowSuggestions(merged);
                    }));
                }
                catch { }
            });
        }

        private static List<SuggestItem> BuildSuggestionList(string raw, List<string> remote)
        {
            List<SuggestItem> list = new List<SuggestItem>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (!string.IsNullOrEmpty(raw))
            {
                string parsed = ParseInput(raw);
                bool isUrl = !raw.Contains(" ") && HostRe.IsMatch(raw);
                list.Add(new SuggestItem
                {
                    Kind = isUrl ? "url" : "search",
                    Label = raw,
                    SubText = isUrl ? "Перейти на сайт" : "Поиск TerraLume",
                    Target = parsed
                });
                seen.Add(raw);
                seen.Add(parsed);
            }

            List<SuggestItem> hist = HistoryStore.Match(raw, string.IsNullOrEmpty(raw) ? 6 : 3);
            for (int i = 0; i < hist.Count && list.Count < 8; i++)
            {
                if (seen.Add(hist[i].Label) && seen.Add(hist[i].Target))
                    list.Add(hist[i]);
            }

            if (remote != null)
            {
                for (int i = 0; i < remote.Count && list.Count < 8; i++)
                {
                    string s = remote[i];
                    if (string.IsNullOrEmpty(s) || !seen.Add(s))
                        continue;
                    list.Add(new SuggestItem
                    {
                        Kind = "search",
                        Label = s,
                        SubText = "",
                        Target = "terralume://search?q=" + Uri.EscapeDataString(s)
                    });
                }
            }

            return list;
        }

        private void ShowSuggestions(List<SuggestItem> items)
        {
            if (items == null || items.Count == 0 || !_addressBar.Focused)
            {
                _suggestPopup.HideNoFocus();
                return;
            }
            Point screenPos = _addrWrap.PointToScreen(new Point(0, _addrWrap.Height + 4));
            _suggestPopup.SetItems(items, screenPos, _addrWrap.Width, this);
        }

        private void UpdateAddressBar(BrowserTab tab, bool force = false)
        {
            if (tab == null || (!force && _addressBar.Focused))
                return;
            _suppressSuggest = true;
            try
            {
                string u = tab.LogicalUrl ?? "";
                if (u.Length == 0 || u.Equals(NewTabUrl, StringComparison.OrdinalIgnoreCase) || u.Equals(HomeUrl, StringComparison.OrdinalIgnoreCase))
                {
                    _addressBar.Text = "";
                    return;
                }
                if (u.StartsWith("terralume://search", StringComparison.OrdinalIgnoreCase))
                {
                    Uri parsed;
                    if (Uri.TryCreate(u, UriKind.Absolute, out parsed))
                    {
                        _addressBar.Text = ExtractQueryParam(parsed.Query, "q");
                        return;
                    }
                }
                _addressBar.Text = u;
                _addressBar.SelectionStart = 0;
            }
            finally
            {
                _suppressSuggest = false;
            }
        }

        private async void UpdateTabFaviconAsync(BrowserTab tab)
        {
            if (tab == null || !tab.Ready || tab.View.IsDisposed || _closing)
                return;
            if (tab.LogicalUrl.StartsWith("terralume://", StringComparison.OrdinalIgnoreCase))
                return;

            string currentUrl = tab.LogicalUrl;
            string domain = FaviconResolver.GetDomain(currentUrl);

            // 1) WebView2 встроенный декодер (поддерживает ICO, PNG, JPG, GIF, WebP и SVG!)
            try
            {
                Stream iconStream = await tab.View.CoreWebView2.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png);
                if (iconStream != null && !_closing && !tab.View.IsDisposed)
                {
                    using (iconStream)
                    using (MemoryStream ms = new MemoryStream())
                    {
                        iconStream.CopyTo(ms);
                        if (ms.Length > 0)
                        {
                            ms.Position = 0;
                            using (Image raw = Image.FromStream(ms))
                            {
                                Bitmap bmp = new Bitmap(raw, new Size(16, 16));
                                int ti = _tabs.IndexOf(tab);
                                if (ti >= 0)
                                    _tabStrip.SetTabFavicon(ti, bmp);
                                else
                                    bmp.Dispose();
                            }
                            return;
                        }
                    }
                }
            }
            catch { }

            // 2) Читаем реальный <link rel*="icon"> прямо из DOM открытой страницы
            string domIconUrl = null;
            try
            {
                string js = "(function(){var ls=document.querySelectorAll('link[rel*=\"icon\"],link[rel*=\"apple-touch-icon\"]');for(var i=0;i<ls.length;i++){if(ls[i].href)return ls[i].href;}return '';})()";
                string res = await tab.View.CoreWebView2.ExecuteScriptAsync(js);
                if (!string.IsNullOrEmpty(res) && res.Length > 2)
                {
                    domIconUrl = res.Trim('"').Replace("\\/", "/");
                }
            }
            catch { }

            // 3) Универсальный FaviconResolver (кэш + DOM URL + HTML head + /favicon.ico + DuckDuckGo + Яндекс)
            try
            {
                byte[] bytes = await Task.Factory.StartNew<byte[]>(delegate
                {
                    return FaviconResolver.ResolveBytes(currentUrl, domIconUrl);
                });
                if (_closing || tab.View.IsDisposed || tab.LogicalUrl != currentUrl)
                    return;

                Bitmap bmp = FaviconResolver.BytesToBitmap(bytes, 16);
                if (bmp != null)
                {
                    int ti = _tabs.IndexOf(tab);
                    if (ti >= 0) _tabStrip.SetTabFavicon(ti, bmp);
                    else bmp.Dispose();
                    return;
                }
            }
            catch { }

            // 4) Если у сайта вообще нет favicon в интернете — аккуратная монограмма домена
            if (!string.IsNullOrEmpty(domain) && !_closing && !tab.View.IsDisposed && tab.LogicalUrl == currentUrl)
            {
                int ti = _tabs.IndexOf(tab);
                if (ti >= 0)
                    _tabStrip.SetTabFavicon(ti, FaviconResolver.CreateMonogramBitmap(domain, 16));
            }
        }

        private Bitmap CreateBrandIconBitmap(int size = 16)
        {
            try
            {
                if (Icon != null)
                {
                    using (Icon small = new Icon(Icon, size, size))
                        return small.ToBitmap();
                }
            }
            catch { }
            Bitmap bmp = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (SolidBrush br = new SolidBrush(Color.FromArgb(15, 118, 110)))
                    g.FillEllipse(br, 1, 1, size - 2, size - 2);
            }
            return bmp;
        }

        private void OnSystemPrefChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
        {
            if (_closing || IsDisposed || _cfg == null) return;
            if (!string.Equals(_cfg.Theme, "system", StringComparison.OrdinalIgnoreCase)) return;
            if (e.Category != Microsoft.Win32.UserPreferenceCategory.General && e.Category != Microsoft.Win32.UserPreferenceCategory.VisualStyle)
                return;
            try
            {
                if (InvokeRequired)
                    BeginInvoke((Action)(delegate { if (!_closing && !IsDisposed) ApplyThemeToUI(true); }));
                else
                    ApplyThemeToUI(true);
            }
            catch { }
        }

        private void ApplyThemeToUI(bool reloadInternalTabs)
        {
            ApplyThemeToUI(reloadInternalTabs, "general", "themes");
        }

        private void ApplyThemeToUI(bool reloadInternalTabs, string settingsSection)
        {
            ApplyThemeToUI(reloadInternalTabs, settingsSection, "themes");
        }

        private void ApplyThemeToUI(bool reloadInternalTabs, string settingsSection, string customTab)
        {
            bool dark = _cfg.IsDark;
            Color accent = _cfg.AccentColor;
            string customBgHex = AppSettings.CleanHex(_cfg.CustomBgHex);
            Color hostBg = dark ? Color.FromArgb(32, 33, 36) : Color.White;
            if (!string.IsNullOrEmpty(customBgHex))
            {
                try { hostBg = ColorTranslator.FromHtml(customBgHex); } catch { }
            }
            Color rowBg = dark ? Color.FromArgb(53, 54, 58) : Color.White;
            Color addrNormal = dark ? Color.FromArgb(32, 33, 36) : Color.FromArgb(241, 243, 244);
            Color addrFocus = dark ? Color.FromArgb(32, 33, 36) : Color.White;
            Color btnFg = dark ? Color.FromArgb(232, 234, 237) : Color.FromArgb(95, 99, 104);
            Color btnHover = dark ? Color.FromArgb(68, 70, 74) : Color.FromArgb(241, 243, 244);
            Color btnDown = dark ? Color.FromArgb(85, 88, 92) : Color.FromArgb(224, 226, 229);

            BackColor = hostBg;
            _contentHost.BackColor = hostBg;
            _aiRail.ApplyTheme(dark, accent);
            _aiPanel.ApplyTheme(dark, accent);
            _vpnPanel.ApplyTheme(dark, accent);
            _aiSplitter.BackColor = dark ? Color.FromArgb(46, 48, 52) : Color.FromArgb(232, 234, 237);
            _searchRow.BackColor = rowBg;
            _searchRow.Invalidate();
            _loadBarBg.BackColor = rowBg;
            _loadBarFill.BackColor = accent;

            _addrWrap.BackColor = rowBg;
            _addrWrap.FillNormal = addrNormal;
            _addrWrap.FillFocused = addrFocus;
            _addrWrap.FocusBorder = accent;
            _addrWrap.Radius = _cfg.AddressRadius;
            _addrWrap.Invalidate();

            _addressBar.BackColor = _addressBar.Focused ? addrFocus : addrNormal;
            _addressBar.ForeColor = dark ? Color.FromArgb(232, 234, 237) : Color.FromArgb(32, 33, 36);

            Button[] navs = new Button[] { _backBtn, _fwdBtn, _reloadBtn, _menuBtn };
            for (int i = 0; i < navs.Length; i++)
            {
                navs[i].BackColor = rowBg;
                navs[i].ForeColor = btnFg;
                navs[i].FlatAppearance.MouseOverBackColor = btnHover;
                navs[i].FlatAppearance.MouseDownBackColor = btnDown;
            }

            _menu.BackColor = dark ? Color.FromArgb(41, 42, 45) : Color.White;
            _menu.ForeColor = dark ? Color.FromArgb(232, 234, 237) : Color.FromArgb(32, 33, 36);
            if (_profilePopover != null) _profilePopover.ApplyTheme(dark, accent);
            _avatarBtn.BackColor = rowBg;
            _avatarEmailLbl.BackColor = rowBg;
            _avatarEmailLbl.ForeColor = dark ? Color.FromArgb(186, 192, 200) : Color.FromArgb(95, 99, 104);
            UpdateVpnBtnTheme();
            if (_profile != null) UpdateAvatarUI();

            _tabStrip.ApplyTheme(dark, _cfg.ShowTabFavicons);
            _tabStrip.SetShowNewTabButton(_cfg.AllowNewTabs);
            _tabStrip.SetAccent(accent);
            _pinnedBar.ApplyTheme(dark, accent);
            _pinnedBar.Visible = !_showingWelcome && !_isVideoFullscreen && _cfg.ShowPinnedBar;
            _aiRail.Visible = !_showingWelcome && !_isVideoFullscreen && _cfg.ShowAiRail;
            if (!_cfg.ShowAiRail) CloseAiPanel();
            _suggestPopup.ApplyTheme(dark, accent);

            if (_homeReady && _homeView != null && !_homeView.IsDisposed)
            {
                _homeView.DefaultBackgroundColor = !string.IsNullOrEmpty(customBgHex)
                    ? hostBg
                    : (dark ? Color.FromArgb(28, 29, 32) : Color.FromArgb(248, 250, 252));
                _homeView.CoreWebView2.Profile.PreferredColorScheme = dark
                    ? CoreWebView2PreferredColorScheme.Dark
                    : CoreWebView2PreferredColorScheme.Light;
                if (reloadInternalTabs)
                    RefreshHomeContent();
            }

            for (int i = 0; i < _tabs.Count; i++)
            {
                BrowserTab t = _tabs[i];
                if (t.Ready && !t.View.IsDisposed)
                {
                    t.View.DefaultBackgroundColor = hostBg;
                    t.View.CoreWebView2.Profile.PreferredColorScheme = dark
                        ? CoreWebView2PreferredColorScheme.Dark
                        : CoreWebView2PreferredColorScheme.Light;
                    if (reloadInternalTabs && t.LogicalUrl.StartsWith("terralume://", StringComparison.OrdinalIgnoreCase))
                    {
                        if (t.LogicalUrl.StartsWith(SettingsUrl, StringComparison.OrdinalIgnoreCase))
                        {
                            t.View.CoreWebView2.NavigateToString(SearchEngine.RenderSettingsHtml(_cfg, settingsSection, customTab));
                            SearchEngine.PendingSettingsScrollY = 0;
                            SearchEngine.PendingSeasonOpen = false;
                            SearchEngine.PendingSeasonTab = "";
                        }
                        else
                            NavigateTab(t, t.LogicalUrl);
                    }
                }
            }
        }

        private static bool IsInternalSearchPage(BrowserTab tab)
        {
            if (tab == null || !tab.Ready || tab.View.IsDisposed) return false;
            if (!string.IsNullOrEmpty(tab.LogicalUrl) &&
                (tab.LogicalUrl.StartsWith("terralume://search", StringComparison.OrdinalIgnoreCase)
                 || tab.LogicalUrl.StartsWith("terralume://ai", StringComparison.OrdinalIgnoreCase)))
                return true;
            string src = "";
            try { src = tab.View.CoreWebView2.Source ?? ""; } catch { }
            return src.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
                || src.StartsWith("about:", StringComparison.OrdinalIgnoreCase);
        }

        private bool RestoreSearchLogicalUrlIfNeeded(BrowserTab tab, string q, int page)
        {
            if (tab == null || string.IsNullOrEmpty(q)) return false;
            if (!string.IsNullOrEmpty(tab.LogicalUrl) &&
                (tab.LogicalUrl.StartsWith("terralume://search", StringComparison.OrdinalIgnoreCase)
                 || tab.LogicalUrl.StartsWith("terralume://ai", StringComparison.OrdinalIgnoreCase)))
                return false;
            int pg = Math.Max(1, page);
            string restoredUrl = "terralume://search?q=" + Uri.EscapeDataString(q) + "&tab=web" + (pg > 1 ? "&page=" + pg : "");
            tab.SearchSeq++;
            int mySeq = tab.SearchSeq;
            tab.ActiveSearchSeq = mySeq;
            tab.PendingUrl = "";
            tab.LogicalUrl = restoredUrl;
            tab.Title = q + (pg > 1 ? " — стр. " + pg + " — Поиск TerraLume" : " — Поиск TerraLume");
            int idx = _tabs.IndexOf(tab);
            if (idx >= 0)
            {
                _tabStrip.SetTabTitle(idx, tab.Title);
                _tabStrip.SetTabFavicon(idx, CreateBrandIconBitmap());
            }
            if (tab == CurrentTab())
            {
                Text = tab.Title + " — " + AppName;
                UpdateAddressBar(tab, true);
                UpdateNavButtons(tab);
            }

            // При возврате кнопкой «Назад» сразу восстанавливаем ВСЕ 5 ячеек (из кэша 0 мс или свежим запросом)!
            SearchResponse cachedWeb = SearchEngine.TryGetCachedWebResponse(q, pg);
            Task<SearchResponse> webTaskForAi = null;
            if (cachedWeb != null)
                SendSideSitesPayload(tab, cachedWeb);
            else
            {
                Task<SearchResponse> wt = Task.Factory.StartNew<SearchResponse>(delegate
                {
                    try { return SearchEngine.Search(q, pg); } catch { return new SearchResponse { Query = q, Page = pg, Results = new List<SearchResult>(), Error = "Ошибка поиска." }; }
                });
                webTaskForAi = wt;
                PushSideSitesWhenReady(tab, mySeq, q, pg, wt);
            }

            ImageSearchResponse cachedImg = SearchEngine.TryGetCachedImageResponse(q, true);
            if (cachedImg != null)
                SendSideImagesPayload(tab, cachedImg);
            else
            {
                Task<ImageSearchResponse> it = Task.Factory.StartNew<ImageSearchResponse>(delegate
                {
                    try { return SearchEngine.SearchImages(q, true); } catch { return null; }
                });
                PushSideImagesWhenReady(tab, mySeq, it);
            }

            VideoSearchResponse cachedVid = SearchEngine.TryGetCachedVideoResponse(q);
            if (cachedVid != null)
                SendSideVideosPayload(tab, cachedVid);
            else
            {
                Task<VideoSearchResponse> vt = Task.Factory.StartNew<VideoSearchResponse>(delegate
                {
                    try { return SearchEngine.SearchVideos(q); } catch { return null; }
                });
                PushSideVideosWhenReady(tab, mySeq, vt);
            }

            ShopSearchResponse cachedShop = SearchEngine.TryGetCachedShopResponse(q);
            if (cachedShop != null)
                SendSideShopPayload(tab, cachedShop);
            else
            {
                Task<ShopSearchResponse> st = Task.Factory.StartNew<ShopSearchResponse>(delegate
                {
                    try { return SearchEngine.SearchShopping(q); } catch { return null; }
                });
                PushSideShopWhenReady(tab, mySeq, st);
            }

            if (pg == 1)
            {
                AiOverviewResponse cachedAi = SearchEngine.TryGetCachedAiOverview(q);
                if (cachedAi != null)
                    SendSideAiPayload(tab, cachedAi);
                else
                {
                    SearchResponse seedWeb = cachedWeb;
                    Task<SearchResponse> aiWt = webTaskForAi;
                    Task<AiOverviewResponse> at = Task.Factory.StartNew<AiOverviewResponse>(delegate
                    {
                        try
                        {
                            SearchResponse wr = seedWeb;
                            if (wr == null && aiWt != null)
                                try { wr = aiWt.Result; } catch { }
                            return SearchEngine.BuildAiOverview(q, wr);
                        }
                        catch { return null; }
                    });
                    PushSideAiWhenReady(tab, mySeq, at);
                }
            }
            return true;
        }

        private void OnWebMessage(BrowserTab sourceTab, string rawJson)
        {
            if (sourceTab == null || string.IsNullOrEmpty(rawJson))
                return;

            try
            {
                System.Web.Script.Serialization.JavaScriptSerializer js = new System.Web.Script.Serialization.JavaScriptSerializer();
                Dictionary<string, object> msg = js.DeserializeObject(rawJson) as Dictionary<string, object>;
                if (msg == null) return;
                object actObj;
                string action = msg.TryGetValue("action", out actObj) ? Convert.ToString(actObj) : "";

                if (action == "tl_save_password")
                {
                    object oSite, oLogin, oPass;
                    string site = msg.TryGetValue("site", out oSite) ? (Convert.ToString(oSite) ?? "") : "";
                    string lg = msg.TryGetValue("login", out oLogin) ? (Convert.ToString(oLogin) ?? "") : "";
                    string pw = msg.TryGetValue("pass", out oPass) ? (Convert.ToString(oPass) ?? "") : "";
                    if (!string.IsNullOrEmpty(site) && !string.IsNullOrEmpty(pw))
                    {
                        PasswordStore.AddOrUpdate(site, lg, pw);
                        BeginInvoke((Action)(delegate
                        {
                            if (_closing || IsDisposed) return;
                            if (_passwordsBtn != null) _passwordsBtn.Invalidate();
                        }));
                    }
                    return;
                }

                if (action == "tl_av_page_alert")
                {
                    if (!_cfg.AntivirusEnabled) return;
                    object oCnt, oTgt, oRsn;
                    int cnt = 1;
                    if (msg.TryGetValue("count", out oCnt) && oCnt != null)
                        try { cnt = Math.Max(1, Math.Min(50, Convert.ToInt32(oCnt))); } catch { cnt = 1; }
                    string tgt = msg.TryGetValue("target", out oTgt) ? Convert.ToString(oTgt) : "";
                    string rsn = msg.TryGetValue("reason", out oRsn) ? Convert.ToString(oRsn) : "";
                    BrowserAntivirus.RecordPageAlert(tgt, rsn, cnt);
                    return;
                }

                if (action == "tl_av_back")
                {
                    BeginInvoke((Action)(delegate
                    {
                        if (_closing || IsDisposed) return;
                        GoBackTab(sourceTab);
                    }));
                    return;
                }

                if (action == "tl_av_proceed")
                {
                    object oUrl;
                    string u = msg.TryGetValue("url", out oUrl) ? Convert.ToString(oUrl) : "";
                    if (!string.IsNullOrEmpty(u))
                    {
                        BrowserAntivirus.AllowHostOnce(u);
                        BeginInvoke((Action)(delegate
                        {
                            if (_closing || IsDisposed) return;
                            NavigateTab(sourceTab, u);
                        }));
                    }
                    return;
                }

                if (action == "tl_tr_batch")
                {
                    object oRun, oLang, oIdxs, oTexts;
                    int runId = msg.TryGetValue("run", out oRun) ? Convert.ToInt32(oRun) : 0;
                    string lang = msg.TryGetValue("lang", out oLang) ? Convert.ToString(oLang) : "ru";
                    System.Collections.IList rawIdxs = msg.TryGetValue("idxs", out oIdxs) ? (oIdxs as System.Collections.IList) : null;
                    System.Collections.IList rawTexts = msg.TryGetValue("texts", out oTexts) ? (oTexts as System.Collections.IList) : null;
                    if (rawIdxs != null && rawTexts != null && rawIdxs.Count > 0 && rawIdxs.Count == rawTexts.Count)
                    {
                        List<int> idxs = new List<int>(rawIdxs.Count);
                        List<string> texts = new List<string>(rawTexts.Count);
                        for (int ti = 0; ti < rawIdxs.Count; ti++)
                        {
                            idxs.Add(Convert.ToInt32(rawIdxs[ti]));
                            texts.Add(Convert.ToString(rawTexts[ti]) ?? "");
                        }
                        Task.Factory.StartNew(delegate
                        {
                            List<string> outs = PageTranslator.TranslateBatch(texts, lang);
                            JavaScriptSerializer tjs = new JavaScriptSerializer();
                            string idxsJson = tjs.Serialize(idxs);
                            string outsJson = tjs.Serialize(outs);
                            try
                            {
                                BeginInvoke((Action)(delegate
                                {
                                    if (_closing || IsDisposed || !sourceTab.Ready || sourceTab.View == null || sourceTab.View.IsDisposed) return;
                                    try { sourceTab.View.CoreWebView2.ExecuteScriptAsync("if(window.tlTrApply)window.tlTrApply(" + runId + "," + idxsJson + "," + outsJson + ");"); } catch { }
                                }));
                            }
                            catch { }
                        });
                    }
                    return;
                }

                if (action == "tl_tr_start")
                {
                    object oLang;
                    string lang = msg.TryGetValue("lang", out oLang) ? Convert.ToString(oLang) : "ru";
                    sourceTab.Translated = true;
                    sourceTab.TranslatedLang = lang;
                    if (sourceTab == CurrentTab())
                        BeginInvoke((Action)(delegate { if (!_closing && !IsDisposed) { UpdateTranslateBtn(); if (_translatePopover != null && _translatePopover.Visible) _translatePopover.UpdateState(_cfg.IsDark, _cfg.AccentColor, true, lang, "Перевод 0%..."); } }));
                    return;
                }

                if (action == "tl_tr_prog")
                {
                    object oLang, oDone, oTot;
                    string lang = msg.TryGetValue("lang", out oLang) ? Convert.ToString(oLang) : "ru";
                    int done = msg.TryGetValue("done", out oDone) ? Convert.ToInt32(oDone) : 0;
                    int tot = msg.TryGetValue("total", out oTot) ? Math.Max(1, Convert.ToInt32(oTot)) : 1;
                    int pct = Math.Min(100, (int)Math.Round(100.0 * done / tot));
                    string stTxt = (done >= tot) ? ("Переведено: " + PageTranslator.GetLangLabel(lang)) : ("Перевод " + pct + "%...");
                    sourceTab.Translated = true;
                    sourceTab.TranslatedLang = lang;
                    if (sourceTab == CurrentTab())
                        BeginInvoke((Action)(delegate { if (!_closing && !IsDisposed) { UpdateTranslateBtn(); if (_translatePopover != null && _translatePopover.Visible) _translatePopover.UpdateState(_cfg.IsDark, _cfg.AccentColor, true, lang, stTxt); } }));
                    return;
                }

                if (action == "tl_tr_done")
                {
                    object oLang;
                    string lang = msg.TryGetValue("lang", out oLang) ? Convert.ToString(oLang) : "ru";
                    sourceTab.Translated = true;
                    sourceTab.TranslatedLang = lang;
                    if (sourceTab == CurrentTab())
                        BeginInvoke((Action)(delegate { if (!_closing && !IsDisposed) { UpdateTranslateBtn(); if (_translatePopover != null && _translatePopover.Visible) _translatePopover.UpdateState(_cfg.IsDark, _cfg.AccentColor, true, lang, "Переведено: " + PageTranslator.GetLangLabel(lang)); } }));
                    return;
                }

                if (action == "tl_tr_restored")
                {
                    sourceTab.Translated = false;
                    sourceTab.TranslatedLang = "";
                    if (sourceTab == CurrentTab())
                        BeginInvoke((Action)(delegate { if (!_closing && !IsDisposed) { UpdateTranslateBtn(); if (_translatePopover != null && _translatePopover.Visible) _translatePopover.UpdateState(_cfg.IsDark, _cfg.AccentColor, false, "", ""); } }));
                    return;
                }

                if (action == "tl_reader_state")
                {
                    object oAct;
                    bool on = msg.TryGetValue("active", out oAct) && oAct != null && Convert.ToBoolean(oAct);
                    sourceTab.ReaderActive = on;
                    if (sourceTab == CurrentTab())
                        BeginInvoke((Action)(delegate { if (!_closing && !IsDisposed) UpdateReaderBtn(); }));
                    return;
                }

                if (action == "tl_ad_hidden")
                {
                    if (!_cfg.AdBlockEnabled) return;
                    object oCnt;
                    int n = 1;
                    if (msg.TryGetValue("count", out oCnt) && oCnt != null)
                        try { n = Math.Max(1, Math.Min(100, Convert.ToInt32(oCnt))); } catch { n = 1; }
                    sourceTab.BlockedAds += n;
                    System.Threading.Interlocked.Add(ref _totalBlockedAds, n);
                    if (sourceTab == CurrentTab())
                        ScheduleAdBlockUiUpdate();
                    return;
                }

                if (action == "remove_recent")
                {
                    if (!sourceTab.LogicalUrl.Equals(NewTabUrl, StringComparison.OrdinalIgnoreCase))
                        return;
                    object oTarget;
                    string tgt = msg.TryGetValue("target", out oTarget) ? Convert.ToString(oTarget) : "";
                    if (!string.IsNullOrEmpty(tgt))
                        HistoryStore.RemoveByTarget(tgt);
                    return;
                }

                if (action == "remove_history")
                {
                    if (!sourceTab.LogicalUrl.StartsWith(HistoryUrl, StringComparison.OrdinalIgnoreCase))
                        return;
                    object oTarget;
                    string tgt = msg.TryGetValue("target", out oTarget) ? Convert.ToString(oTarget) : "";
                    if (!string.IsNullOrEmpty(tgt))
                        HistoryStore.RemoveByTarget(tgt);
                    return;
                }

                if (action == "clear_history")
                {
                    if (!sourceTab.LogicalUrl.StartsWith(HistoryUrl, StringComparison.OrdinalIgnoreCase))
                        return;
                    HistoryStore.ClearAll();
                    return;
                }

                if (action == "suggest")
                {
                    if (!sourceTab.LogicalUrl.Equals(NewTabUrl, StringComparison.OrdinalIgnoreCase))
                        return;
                    object oQ, oSeq, oRemote;
                    string q = msg.TryGetValue("q", out oQ) ? (Convert.ToString(oQ) ?? "").Trim() : "";
                    int seq = msg.TryGetValue("seq", out oSeq) ? Convert.ToInt32(oSeq) : 0;
                    bool wantRemote = msg.TryGetValue("remote", out oRemote) && Convert.ToBoolean(oRemote);
                    _homeSuggestSeq = seq;
                    string tabUrl = sourceTab.LogicalUrl;

                    if (!wantRemote)
                    {
                        List<SuggestItem> instant = string.IsNullOrEmpty(q)
                            ? HistoryStore.Match("", 8)
                            : BuildSuggestionList(q, AutocompleteService.GetInstantCached(q));
                        PostSuggestionsToWebView(sourceTab.View, seq, instant);
                        return;
                    }

                    if (q.Length < 1 || (!q.Contains(" ") && HostRe.IsMatch(q)))
                        return;

                    List<string> cachedNow = AutocompleteService.GetInstantCached(q);
                    if (cachedNow.Count > 0)
                        PostSuggestionsToWebView(sourceTab.View, seq, BuildSuggestionList(q, cachedNow));

                    Task.Factory.StartNew(delegate
                    {
                        List<SuggestItem> merged = null;
                        try
                        {
                            List<string> remote = AutocompleteService.FetchRemoteSuggestions(q);
                            if (remote != null && remote.Count > 0)
                                merged = BuildSuggestionList(q, remote);
                        }
                        catch { }
                        if (merged == null || _closing || IsDisposed)
                            return;
                        try
                        {
                            BeginInvoke((Action)(delegate
                            {
                                if (seq != _homeSuggestSeq || _closing || sourceTab.View.IsDisposed || sourceTab.LogicalUrl != tabUrl)
                                    return;
                                PostSuggestionsToWebView(sourceTab.View, seq, merged);
                            }));
                        }
                        catch { }
                    });
                    return;
                }

                // Страница поиска готова принять картинки (исключает потерю сообщения, в т.ч. после «Назад» со стороннего сайта)
                if (action == "side_images_ready")
                {
                    if (!IsInternalSearchPage(sourceTab))
                        return;
                    object qObj;
                    string q = msg.TryGetValue("query", out qObj) ? Convert.ToString(qObj) : "";
                    bool restored = RestoreSearchLogicalUrlIfNeeded(sourceTab, q, 1);
                    if (restored) return;
                    ImageSearchResponse cached = SearchEngine.TryGetCachedImageResponse(q, true);
                    if (cached != null && sourceTab.Ready && !sourceTab.View.IsDisposed)
                        SendSideImagesPayload(sourceTab, cached);
                    else if ((restored || sourceTab.ActiveSearchSeq != sourceTab.SearchSeq) && !string.IsNullOrEmpty(q))
                    {
                        int mySeq = sourceTab.SearchSeq;
                        Task<ImageSearchResponse> t = Task.Factory.StartNew<ImageSearchResponse>(delegate
                        {
                            try { return SearchEngine.SearchImages(q, true); } catch { return null; }
                        });
                        PushSideImagesWhenReady(sourceTab, mySeq, t);
                    }
                    return;
                }

                if (action == "side_sites_ready")
                {
                    if (!IsInternalSearchPage(sourceTab))
                        return;
                    object qObj, pObj;
                    string q = msg.TryGetValue("query", out qObj) ? Convert.ToString(qObj) : "";
                    int pg = 1;
                    if (msg.TryGetValue("page", out pObj) && pObj != null)
                        int.TryParse(Convert.ToString(pObj), out pg);
                    bool restored = RestoreSearchLogicalUrlIfNeeded(sourceTab, q, pg);
                    if (restored) return;
                    SearchResponse cached = SearchEngine.TryGetCachedWebResponse(q, pg);
                    if (cached != null && sourceTab.Ready && !sourceTab.View.IsDisposed)
                        SendSideSitesPayload(sourceTab, cached);
                    else if ((restored || sourceTab.ActiveSearchSeq != sourceTab.SearchSeq) && !string.IsNullOrEmpty(q))
                    {
                        int mySeq = sourceTab.SearchSeq;
                        Task<SearchResponse> t = Task.Factory.StartNew<SearchResponse>(delegate
                        {
                            try { return SearchEngine.Search(q, pg); } catch { return new SearchResponse { Query = q, Page = pg, Results = new List<SearchResult>(), Error = "Ошибка поиска." }; }
                        });
                        PushSideSitesWhenReady(sourceTab, mySeq, q, pg, t);
                    }
                    return;
                }

                if (action == "side_ai_ready")
                {
                    if (!IsInternalSearchPage(sourceTab))
                        return;
                    object qObj;
                    string q = msg.TryGetValue("query", out qObj) ? Convert.ToString(qObj) : "";
                    bool restored = RestoreSearchLogicalUrlIfNeeded(sourceTab, q, 1);
                    if (restored) return;
                    AiOverviewResponse cached = SearchEngine.TryGetCachedAiOverview(q);
                    if (cached != null && sourceTab.Ready && !sourceTab.View.IsDisposed)
                        SendSideAiPayload(sourceTab, cached);
                    else if ((restored || sourceTab.ActiveSearchSeq != sourceTab.SearchSeq) && !string.IsNullOrEmpty(q))
                    {
                        int mySeq = sourceTab.SearchSeq;
                        Task<AiOverviewResponse> t = Task.Factory.StartNew<AiOverviewResponse>(delegate
                        {
                            try { return SearchEngine.BuildAiOverview(q, SearchEngine.TryGetCachedWebResponse(q, 1)); } catch { return null; }
                        });
                        PushSideAiWhenReady(sourceTab, mySeq, t);
                    }
                    return;
                }

                if (action == "side_shop_ready")
                {
                    if (!IsInternalSearchPage(sourceTab))
                        return;
                    object qObj;
                    string q = msg.TryGetValue("query", out qObj) ? Convert.ToString(qObj) : "";
                    bool restored = RestoreSearchLogicalUrlIfNeeded(sourceTab, q, 1);
                    if (restored) return;
                    ShopSearchResponse cached = SearchEngine.TryGetCachedShopResponse(q);
                    if (cached != null && sourceTab.Ready && !sourceTab.View.IsDisposed)
                        SendSideShopPayload(sourceTab, cached);
                    else if ((restored || sourceTab.ActiveSearchSeq != sourceTab.SearchSeq) && !string.IsNullOrEmpty(q))
                    {
                        int mySeq = sourceTab.SearchSeq;
                        Task<ShopSearchResponse> t = Task.Factory.StartNew<ShopSearchResponse>(delegate
                        {
                            try { return SearchEngine.SearchShopping(q); } catch { return null; }
                        });
                        PushSideShopWhenReady(sourceTab, mySeq, t);
                    }
                    return;
                }

                if (action == "open_ai_tab")
                {
                    object qObj;
                    string q = msg.TryGetValue("query", out qObj) ? (Convert.ToString(qObj) ?? "").Trim() : "";
                    string target = string.IsNullOrEmpty(q) ? AiUrl : (AiUrl + "?q=" + Uri.EscapeDataString(q));
                    AddTab(target, true);
                    return;
                }

                if (action == "side_videos_ready")
                {
                    if (!IsInternalSearchPage(sourceTab))
                        return;
                    object qObj;
                    string q = msg.TryGetValue("query", out qObj) ? Convert.ToString(qObj) : "";
                    bool restored = RestoreSearchLogicalUrlIfNeeded(sourceTab, q, 1);
                    if (restored) return;
                    VideoSearchResponse cached = SearchEngine.TryGetCachedVideoResponse(q);
                    if (cached != null && sourceTab.Ready && !sourceTab.View.IsDisposed)
                        SendSideVideosPayload(sourceTab, cached);
                    else if ((restored || sourceTab.ActiveSearchSeq != sourceTab.SearchSeq) && !string.IsNullOrEmpty(q))
                    {
                        int mySeq = sourceTab.SearchSeq;
                        Task<VideoSearchResponse> t = Task.Factory.StartNew<VideoSearchResponse>(delegate
                        {
                            try { return SearchEngine.SearchVideos(q); } catch { return null; }
                        });
                        PushSideVideosWhenReady(sourceTab, mySeq, t);
                    }
                    return;
                }

                // Бесконечная подгрузка всех картинок (разрешена только со страницы terralume://search)
                if (action == "more_images")
                {
                    if (!IsInternalSearchPage(sourceTab))
                        return;
                    object qObj, vqdObj, nextObj;
                    string q = msg.TryGetValue("query", out qObj) ? Convert.ToString(qObj) : "";
                    string vqd = msg.TryGetValue("vqd", out vqdObj) ? Convert.ToString(vqdObj) : "";
                    string next = msg.TryGetValue("next", out nextObj) ? Convert.ToString(nextObj) : "";
                    string tabUrl = sourceTab.LogicalUrl;
                    Task.Factory.StartNew(delegate
                    {
                        ImageSearchResponse more = SearchEngine.SearchMoreImages(q, vqd, next);
                        string cardsJson = SearchEngine.BuildImageCardsJson(more.Results);
                        string nextJson = new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(more.NextPath ?? "");
                        if (_closing || IsDisposed) return;
                        try
                        {
                            BeginInvoke((Action)(delegate
                            {
                                if (_closing || sourceTab.View.IsDisposed || sourceTab.LogicalUrl != tabUrl)
                                    return;
                                sourceTab.View.CoreWebView2.ExecuteScriptAsync(
                                    "if(window.tlAppendImages)window.tlAppendImages(" + cardsJson + "," + nextJson + ");");
                            }));
                        }
                        catch { }
                    });
                    return;
                }

                if (action == "save_jpg")
                {
                    object uObj, tObj;
                    string u = msg.TryGetValue("url", out uObj) ? (Convert.ToString(uObj) ?? "").Trim() : "";
                    string ttl = msg.TryGetValue("title", out tObj) ? (Convert.ToString(tObj) ?? "").Trim() : "";
                    BeginInvoke((Action)(delegate { SaveImageAsJpg(sourceTab, u, ttl); }));
                    return;
                }
                if (action == "save_jpg_converted")
                {
                    object tokObj, dataObj;
                    string tok = msg.TryGetValue("token", out tokObj) ? (Convert.ToString(tokObj) ?? "") : "";
                    string data = msg.TryGetValue("data", out dataObj) ? (Convert.ToString(dataObj) ?? "") : "";
                    string outPath = "";
                    lock (_pendingJpgLock)
                    {
                        if (!string.IsNullOrEmpty(tok) && _pendingJpgSaves.TryGetValue(tok, out outPath))
                            _pendingJpgSaves.Remove(tok);
                    }
                    if (!string.IsNullOrEmpty(outPath) && data.StartsWith("data:image/jpeg;base64,", StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            byte[] jpgBytes = Convert.FromBase64String(data.Substring(data.IndexOf(',') + 1));
                            File.WriteAllBytes(outPath, jpgBytes);
                            DownloadsStore.RecordCompleted(outPath, "");
                            BeginInvoke((Action)(delegate
                            {
                                if (_closing || IsDisposed) return;
                                _downloadsDot = true;
                                TriggerDownloadFly(outPath);
                                if (_downloadsBtn != null) _downloadsBtn.Invalidate();
                                if (_downloadsPopover != null && _downloadsPopover.Visible) _downloadsPopover.RefreshData();
                            }));
                            if (sourceTab != null && sourceTab.Ready && !sourceTab.View.IsDisposed)
                                sourceTab.View.CoreWebView2.ExecuteScriptAsync("if(window.tlJpgSaved)window.tlJpgSaved(true);");
                        }
                        catch
                        {
                            if (sourceTab != null && sourceTab.Ready && !sourceTab.View.IsDisposed)
                                sourceTab.View.CoreWebView2.ExecuteScriptAsync("if(window.tlJpgSaved)window.tlJpgSaved(false);");
                        }
                    }
                    else if (!string.IsNullOrEmpty(outPath))
                    {
                        if (sourceTab != null && sourceTab.Ready && !sourceTab.View.IsDisposed)
                            sourceTab.View.CoreWebView2.ExecuteScriptAsync("if(window.tlJpgSaved)window.tlJpgSaved(false);");
                    }
                    return;
                }

                // Переключатель 18+ ("Показать" / "Скрыть"): сохраняем мгновенно (блюр переключается в странице без перезагрузки!)
                if (action == "set_safe")
                {
                    if (!sourceTab.LogicalUrl.StartsWith("terralume://search", StringComparison.OrdinalIgnoreCase))
                        return;
                    object valObj;
                    if (msg.TryGetValue("value", out valObj))
                    {
                        _cfg.SafeSearch = Convert.ToBoolean(valObj);
                        _cfg.Save();
                    }
                    return;
                }

                // Принимаем сообщения настроек только со страницы terralume://settings
                if (!sourceTab.LogicalUrl.StartsWith(SettingsUrl, StringComparison.OrdinalIgnoreCase))
                    return;

                object secObj;
                string sec = msg.TryGetValue("sec", out secObj) ? (Convert.ToString(secObj) ?? "custom") : "custom";
                if (sec != "general" && sec != "custom") sec = "custom";
                object ctabObj;
                string ctab = msg.TryGetValue("ctab", out ctabObj) ? (Convert.ToString(ctabObj) ?? "themes") : "themes";
                object syObj, sfObj, stObj;
                if (msg.TryGetValue("sy", out syObj) && syObj != null)
                    try { SearchEngine.PendingSettingsScrollY = Math.Max(0, Convert.ToInt32(syObj)); } catch { SearchEngine.PendingSettingsScrollY = 0; }
                if (msg.TryGetValue("sfopen", out sfObj) && sfObj != null)
                    try { SearchEngine.PendingSeasonOpen = Convert.ToInt32(sfObj) != 0; } catch { SearchEngine.PendingSeasonOpen = false; }
                if (msg.TryGetValue("seatab", out stObj) && stObj != null)
                    SearchEngine.PendingSeasonTab = Convert.ToString(stObj) ?? "";

                if (action == "check_update")
                {
                    AutoUpdater.CheckInBackground(this, true);
                    return;
                }
                if (action == "preset")
                {
                    object pidObj;
                    string pid = msg.TryGetValue("id", out pidObj) ? Convert.ToString(pidObj) : "";
                    _cfg.ApplyPreset(pid);
                    ApplyThemeToUI(true, "custom", ctab);
                    return;
                }
                if (action == "save_user_theme")
                {
                    object nmObj;
                    string nm = msg.TryGetValue("name", out nmObj) ? Convert.ToString(nmObj) : "";
                    UserTheme created = UserThemesStore.Add(nm, _cfg);
                    ApplyThemeToUI(true, "custom", "themes");
                    if (created != null && sourceTab.Ready && !sourceTab.View.IsDisposed)
                        sourceTab.View.CoreWebView2.ExecuteScriptAsync("showToast('Тема сохранена');");
                    return;
                }
                if (action == "apply_user_theme")
                {
                    object idObj;
                    string id = msg.TryGetValue("id", out idObj) ? Convert.ToString(idObj) : "";
                    UserTheme ut = UserThemesStore.Find(id);
                    if (ut != null && _cfg.ImportThemeJson(ut.DataJson))
                        ApplyThemeToUI(true, "custom", ctab);
                    return;
                }
                if (action == "delete_user_theme")
                {
                    object idObj;
                    string id = msg.TryGetValue("id", out idObj) ? Convert.ToString(idObj) : "";
                    UserThemesStore.Delete(id);
                    ApplyThemeToUI(true, "custom", "themes");
                    return;
                }
                if (action == "export_theme")
                {
                    try
                    {
                        Clipboard.SetText(_cfg.ExportThemeJson());
                        if (sourceTab.Ready && !sourceTab.View.IsDisposed)
                            sourceTab.View.CoreWebView2.ExecuteScriptAsync("showToast('Тема скопирована в буфер обмена');");
                    }
                    catch { }
                    return;
                }
                if (action == "import_theme")
                {
                    try
                    {
                        string clip = Clipboard.ContainsText() ? (Clipboard.GetText() ?? "").Trim() : "";
                        if (_cfg.ImportThemeJson(clip))
                            ApplyThemeToUI(true, "custom", ctab);
                        else if (sourceTab.Ready && !sourceTab.View.IsDisposed)
                            sourceTab.View.CoreWebView2.ExecuteScriptAsync("showToast('В буфере нет корректной темы JSON');");
                    }
                    catch { }
                    return;
                }
                if (action == "bgm_add_file")
                {
                    BeginInvoke((Action)(delegate
                    {
                        using (OpenFileDialog dlg = new OpenFileDialog())
                        {
                            dlg.Title = "Выберите аудиофайл для фоновой музыки";
                            dlg.Filter = "Аудиофайлы|*.mp3;*.wav;*.m4a;*.aac;*.ogg;*.flac;*.opus;*.webm;*.wma";
                            dlg.Multiselect = true;
                            if (dlg.ShowDialog(this) == DialogResult.OK)
                            {
                                CustomMusicTrack last = null;
                                for (int fi = 0; fi < dlg.FileNames.Length; fi++)
                                {
                                    CustomMusicTrack added = CustomMusicStore.AddFile(dlg.FileNames[fi]);
                                    if (added != null) last = added;
                                }
                                if (last != null)
                                {
                                    _cfg.BgMusicTrack = last.Id;
                                    _cfg.BgMusicEnabled = true;
                                    _bgMusicPausedByBar = false;
                                    _customAudioCur = 0; _customAudioDur = 0;
                                    _cfg.Save();
                                    ApplyAnyBgMusic(true);
                                    SyncMiniPlayerBgMusic();
                                    ApplyThemeToUI(true, "custom", "music");
                                }
                            }
                        }
                    }));
                    return;
                }
                if (action == "bgm_add_url")
                {
                    object oUrl, oTitle;
                    string u = msg.TryGetValue("url", out oUrl) ? (Convert.ToString(oUrl) ?? "").Trim() : "";
                    string t = msg.TryGetValue("title", out oTitle) ? (Convert.ToString(oTitle) ?? "").Trim() : "";
                    CustomMusicTrack added = CustomMusicStore.AddUrl(u, t);
                    if (added != null)
                    {
                        _cfg.BgMusicTrack = added.Id;
                        _cfg.BgMusicEnabled = true;
                        _bgMusicPausedByBar = false;
                        _customAudioCur = 0; _customAudioDur = 0;
                        _cfg.Save();
                        ApplyAnyBgMusic(true);
                        SyncMiniPlayerBgMusic();
                        ApplyThemeToUI(true, "custom", "music");
                    }
                    else
                    {
                        BeginInvoke((Action)(delegate
                        {
                            MessageBox.Show(this, "Укажите корректную прямую ссылку (http:// или https://).", AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }));
                    }
                    return;
                }
                if (action == "bgm_remove")
                {
                    object oId;
                    string id = msg.TryGetValue("id", out oId) ? (Convert.ToString(oId) ?? "").Trim() : "";
                    if (!string.IsNullOrEmpty(id))
                    {
                        bool wasCurrent = string.Equals(_cfg.BgMusicTrack, id, StringComparison.OrdinalIgnoreCase);
                        CustomMusicStore.Remove(id);
                        if (wasCurrent)
                        {
                            _customAudioLoadedId = "";
                            _customAudioCur = 0; _customAudioDur = 0;
                            _cfg.BgMusicTrack = "aurora";
                            _cfg.BgMusicEnabled = false;
                            _bgMusicPausedByBar = false;
                            _cfg.Save();
                            ApplyAnyBgMusic(false);
                            SyncMiniPlayerBgMusic();
                        }
                        ApplyThemeToUI(true, "custom", "music");
                    }
                    return;
                }
                if (action == "pick_wallpaper")
                {
                    BeginInvoke((Action)(delegate
                    {
                        using (OpenFileDialog dlg = new OpenFileDialog())
                        {
                            dlg.Title = "Выберите обои для главной страницы";
                            dlg.Filter = "Изображения|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif";
                            if (dlg.ShowDialog(this) == DialogResult.OK)
                            {
                                if (AppSettings.SaveWallpaper(dlg.FileName))
                                {
                                    _cfg.HomeBgStyle = "image";
                                    _cfg.Save();
                                    ApplyThemeToUI(true, "custom", "bg");
                                }
                                else
                                {
                                    MessageBox.Show(this, "Не удалось загрузить файл (максимум 6 МБ).", AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                                }
                            }
                        }
                    }));
                    return;
                }
                if (action == "clear_wallpaper")
                {
                    AppSettings.ClearWallpaper();
                    if (_cfg.HomeBgStyle == "image") _cfg.HomeBgStyle = "glow";
                    _cfg.Save();
                    ApplyThemeToUI(true, "custom", "bg");
                    return;
                }
                if (action == "reset")
                {
                    _cfg.Reset();
                    ApplyThemeToUI(true, "custom", ctab);
                    return;
                }
                if (action == "bind_rec_state")
                {
                    object oOn;
                    bool on = false;
                    if (msg.TryGetValue("on", out oOn) && oOn is bool) on = (bool)oOn;
                    _recordingBind = on;
                    return;
                }
                if (action == "set_bind")
                {
                    object oId, oVal;
                    if (!msg.TryGetValue("id", out oId)) return;
                    string bid = Convert.ToString(oId) ?? "";
                    string bval = msg.TryGetValue("value", out oVal) ? (Convert.ToString(oVal) ?? "") : "";
                    _cfg.SetBind(bid, bval);
                    _cfg.Save();
                    return;
                }
                if (action == "reset_binds")
                {
                    _cfg.ResetKeybinds();
                    _cfg.Save();
                    ApplyThemeToUI(true, "binds", ctab);
                    return;
                }
                if (action == "set")
                {
                    object keyObj;
                    object valObj;
                    if (!msg.TryGetValue("key", out keyObj) || !msg.TryGetValue("value", out valObj))
                        return;
                    string key = Convert.ToString(keyObj);
                    if (key == "theme")
                    {
                        string th = Convert.ToString(valObj).ToLowerInvariant();
                        if (th == "system" || th == "light" || th == "dark") _cfg.Theme = th;
                    }
                    else if (key == "accent")
                    {
                        string ac = AppSettings.CleanHex(Convert.ToString(valObj));
                        if (!string.IsNullOrEmpty(ac)) _cfg.Accent = ac;
                    }
                    else if (key == "accent2")
                    {
                        _cfg.Accent2 = AppSettings.CleanHex(Convert.ToString(valObj));
                    }
                    else if (key == "custom_bg")
                    {
                        _cfg.CustomBgHex = AppSettings.CleanHex(Convert.ToString(valObj));
                    }
                    else if (key == "address_radius")
                    {
                        int r = Convert.ToInt32(valObj);
                        if (r == 4 || r == 10 || r == 18) _cfg.AddressRadius = r;
                    }
                    else if (key == "ui_density")
                    {
                        string ud = Convert.ToString(valObj).ToLowerInvariant();
                        if (ud == "compact" || ud == "normal" || ud == "spacious") _cfg.UiDensity = ud;
                    }
                    else if (key == "home_bg_style")
                    {
                        string hb = Convert.ToString(valObj).ToLowerInvariant();
                        if (AppSettings.IsAllowed(hb, AppSettings.AllowedBgStyles)) _cfg.HomeBgStyle = hb;
                    }
                    else if (key == "live_wallpaper")
                    {
                        string lw = Convert.ToString(valObj).ToLowerInvariant();
                        if (lw == "off" || lw == "")
                        {
                            if (_cfg.HomeBgStyle == "live") _cfg.HomeBgStyle = "glow";
                        }
                        else if (AppSettings.IsAllowed(lw, AppSettings.AllowedLiveWallpapers))
                        {
                            _cfg.LiveWallpaper = lw;
                            _cfg.HomeBgStyle = "live";
                        }
                    }
                    else if (key == "cursor_wallpaper")
                    {
                        string cw = Convert.ToString(valObj).ToLowerInvariant();
                        if (cw == "off" || cw == "")
                        {
                            if (_cfg.HomeBgStyle == "cursor") _cfg.HomeBgStyle = "glow";
                        }
                        else if (AppSettings.IsAllowed(cw, AppSettings.AllowedCursorWallpapers))
                        {
                            _cfg.CursorWallpaper = cw;
                            _cfg.HomeBgStyle = "cursor";
                        }
                    }
                    else if (key == "season_wallpaper")
                    {
                        string sw = Convert.ToString(valObj).ToLowerInvariant();
                        if (sw == "off" || sw == "")
                        {
                            if (_cfg.HomeBgStyle == "season") _cfg.HomeBgStyle = "glow";
                        }
                        else if (SeasonWallpapers.IsValid(sw))
                        {
                            _cfg.SeasonWallpaper = sw;
                            _cfg.HomeBgStyle = "season";
                        }
                    }
                    else if (key == "wallpaper_dim")
                    {
                        int wd = Convert.ToInt32(valObj);
                        if (wd < 0) wd = 0; if (wd > 85) wd = 85;
                        _cfg.WallpaperDim = wd;
                    }
                    else if (key == "wallpaper_blur")
                    {
                        int wb = Convert.ToInt32(valObj);
                        if (wb < 0) wb = 0; if (wb > 20) wb = 20;
                        _cfg.WallpaperBlur = wb;
                    }
                    else if (key == "wallpaper_fit")
                    {
                        string wf = Convert.ToString(valObj).ToLowerInvariant();
                        if (wf == "cover" || wf == "contain" || wf == "tile") _cfg.WallpaperFit = wf;
                    }
                    else if (key == "home_bg_animate") _cfg.HomeBgAnimate = Convert.ToBoolean(valObj);
                    else if (key == "home_vignette") _cfg.HomeVignette = Convert.ToBoolean(valObj);
                    else if (key == "glass_cards") _cfg.GlassCards = Convert.ToBoolean(valObj);
                    else if (key == "home_card_opacity")
                    {
                        int op = Convert.ToInt32(valObj);
                        if (op < 40) op = 40; if (op > 100) op = 100;
                        _cfg.HomeCardOpacity = op;
                    }
                    else if (key == "shadow_depth")
                    {
                        string sd = Convert.ToString(valObj).ToLowerInvariant();
                        if (sd == "none" || sd == "soft" || sd == "deep") _cfg.ShadowDepth = sd;
                    }
                    else if (key == "enable_animations") _cfg.EnableAnimations = Convert.ToBoolean(valObj);
                    else if (key == "font_family")
                    {
                        string ff = Convert.ToString(valObj).Trim();
                        for (int i = 0; i < AppSettings.AllowedFonts.Length; i++)
                            if (string.Equals(ff, AppSettings.AllowedFonts[i], StringComparison.OrdinalIgnoreCase)) _cfg.FontFamily = AppSettings.AllowedFonts[i];
                    }
                    else if (key == "font_scale")
                    {
                        int fs = Convert.ToInt32(valObj);
                        if (fs == 90 || fs == 100 || fs == 110 || fs == 120) _cfg.FontScale = fs;
                    }
                    else if (key == "clock_style")
                    {
                        string cs = Convert.ToString(valObj).ToLowerInvariant();
                        if (cs == "large" || cs == "compact" || cs == "seconds" || cs == "minimal" || cs == "hidden") _cfg.ClockStyle = cs;
                    }
                    else if (key == "clock_font")
                    {
                        string cf = Convert.ToString(valObj).ToLowerInvariant();
                        if (cf == "same" || cf == "thin" || cf == "bold" || cf == "mono" || cf == "serif") _cfg.ClockFont = cf;
                    }
                    else if (key == "show_clock_date") _cfg.ShowClockDate = Convert.ToBoolean(valObj);
                    else if (key == "home_clock_pos")
                    {
                        string cp = Convert.ToString(valObj).ToLowerInvariant();
                        if (cp == "center" || cp == "top") _cfg.HomeClockPos = cp;
                    }
                    else if (key == "home_greeting") _cfg.HomeGreeting = Convert.ToBoolean(valObj);
                    else if (key == "home_greeting_name")
                    {
                        string gn = (Convert.ToString(valObj) ?? "").Trim();
                        if (gn.Length > 32) gn = gn.Substring(0, 32);
                        _cfg.HomeGreetingName = gn;
                    }
                    else if (key == "home_custom_title")
                    {
                        string ct = (Convert.ToString(valObj) ?? "").Trim();
                        if (ct.Length > 32) ct = ct.Substring(0, 32);
                        _cfg.HomeCustomTitle = ct;
                    }
                    else if (key == "show_home_logo") _cfg.ShowHomeLogo = Convert.ToBoolean(valObj);
                    else if (key == "home_search_placeholder")
                    {
                        string sp = (Convert.ToString(valObj) ?? "").Trim();
                        if (sp.Length > 48) sp = sp.Substring(0, 48);
                        _cfg.HomeSearchPlaceholder = sp;
                    }
                    else if (key == "shortcut_shape")
                    {
                        string ss = Convert.ToString(valObj).ToLowerInvariant();
                        if (ss == "rounded" || ss == "circle" || ss == "square" || ss == "pill") _cfg.ShortcutShape = ss;
                    }
                    else if (key == "shortcut_size")
                    {
                        string sz = Convert.ToString(valObj).ToLowerInvariant();
                        if (sz == "sm" || sz == "md" || sz == "lg") _cfg.ShortcutSize = sz;
                    }
                    else if (key == "shortcut_labels") _cfg.ShortcutLabels = Convert.ToBoolean(valObj);
                    else if (key == "show_home_player") _cfg.ShowHomePlayer = Convert.ToBoolean(valObj);
                    else if (key == "home_player_pos")
                    {
                        string pp = Convert.ToString(valObj).ToLowerInvariant();
                        if (pp == "bottom" || pp == "bottom-right" || pp == "top-left") _cfg.HomePlayerPos = pp;
                    }
                    else if (key == "show_home_shortcuts") _cfg.ShowHomeShortcuts = Convert.ToBoolean(valObj);
                    else if (key == "show_home_chats") _cfg.ShowHomeChats = Convert.ToBoolean(valObj);
                    else if (key == "show_ai_overview") _cfg.ShowAiOverview = Convert.ToBoolean(valObj);
                    else if (key == "show_pinned_bar") _cfg.ShowPinnedBar = Convert.ToBoolean(valObj);
                    else if (key == "show_ai_rail") _cfg.ShowAiRail = Convert.ToBoolean(valObj);
                    else if (key == "show_newtab_logo") _cfg.ShowNewTabLogo = Convert.ToBoolean(valObj);
                    else if (key == "show_tab_favicons") _cfg.ShowTabFavicons = Convert.ToBoolean(valObj);
                    else if (key == "search_cell_mode") _cfg.SearchCellMode = Convert.ToBoolean(valObj);
                    else if (key == "allow_new_tabs")
                    {
                        _cfg.AllowNewTabs = Convert.ToBoolean(valObj);
                        _cfg.Save();
                        _tabStrip.SetShowNewTabButton(_cfg.AllowNewTabs);
                        return;
                    }
                    else if (key == "bg_music_enabled")
                    {
                        _cfg.BgMusicEnabled = Convert.ToBoolean(valObj);
                        _bgMusicPausedByBar = false;
                        ApplyAnyBgMusic(_cfg.BgMusicEnabled);
                        SyncMiniPlayerBgMusic();
                        _cfg.Save();
                        string lbl = CustomMusicStore.IsCustomId(_cfg.BgMusicTrack) && CustomMusicStore.Get(_cfg.BgMusicTrack) != null
                            ? CustomMusicStore.Get(_cfg.BgMusicTrack).Title
                            : BgMusicCatalog.Get(_cfg.BgMusicTrack).Title;
                        JavaScriptSerializer bjs = new JavaScriptSerializer();
                        try { sourceTab.View.CoreWebView2.ExecuteScriptAsync("if(window.tlSyncBgm)window.tlSyncBgm(" + (_cfg.BgMusicEnabled ? "true" : "false") + "," + bjs.Serialize(_cfg.BgMusicTrack) + "," + bjs.Serialize(lbl) + ");"); } catch { }
                        return;
                    }
                    else if (key == "bg_music_track")
                    {
                        string mt = (Convert.ToString(valObj) ?? "").Trim();
                        if (BgMusicCatalog.IsValid(mt) || (CustomMusicStore.IsCustomId(mt) && CustomMusicStore.Get(mt) != null))
                        {
                            _cfg.BgMusicTrack = mt;
                            _cfg.BgMusicEnabled = true;
                            _bgMusicPausedByBar = false;
                            _customAudioCur = 0; _customAudioDur = 0;
                            ApplyAnyBgMusic(true);
                            SyncMiniPlayerBgMusic();
                            _cfg.Save();
                            string lbl = CustomMusicStore.IsCustomId(_cfg.BgMusicTrack) && CustomMusicStore.Get(_cfg.BgMusicTrack) != null
                                ? CustomMusicStore.Get(_cfg.BgMusicTrack).Title
                                : BgMusicCatalog.Get(_cfg.BgMusicTrack).Title;
                            JavaScriptSerializer bjs = new JavaScriptSerializer();
                            try { sourceTab.View.CoreWebView2.ExecuteScriptAsync("if(window.tlSyncBgm)window.tlSyncBgm(true," + bjs.Serialize(_cfg.BgMusicTrack) + "," + bjs.Serialize(lbl) + ");"); } catch { }
                        }
                        return;
                    }
                    else if (key == "bg_music_volume")
                    {
                        int mv = Convert.ToInt32(valObj);
                        if (mv < 0) mv = 0; if (mv > 100) mv = 100;
                        _cfg.BgMusicVolume = mv;
                        SetAnyBgMusicVolume(mv);
                        _cfg.Save();
                        return;
                    }
                    else if (key == "autostart_bg")
                    {
                        _cfg.AutoStartBackground = Convert.ToBoolean(valObj);
                        _cfg.Save();
                        AppSettings.SetAutoStartBackground(_cfg.AutoStartBackground);
                        return;
                    }
                    _cfg.Save();
                    ApplyThemeToUI(true, sec, ctab);
                }
            }
            catch { }
        }

        private static ImageCodecInfo GetJpegCodec()
        {
            ImageCodecInfo[] codecs = ImageCodecInfo.GetImageEncoders();
            for (int i = 0; i < codecs.Length; i++)
                if (codecs[i].FormatID == ImageFormat.Jpeg.Guid) return codecs[i];
            return null;
        }

        private static bool SaveBytesAsJpgGdi(byte[] rawBytes, string outPath)
        {
            if (rawBytes == null || rawBytes.Length == 0) return false;
            try
            {
                using (MemoryStream ms = new MemoryStream(rawBytes))
                using (Image src = Image.FromStream(ms))
                using (Bitmap dst = new Bitmap(src.Width, src.Height, PixelFormat.Format24bppRgb))
                {
                    using (Graphics g = Graphics.FromImage(dst))
                    {
                        g.Clear(Color.White);
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.DrawImage(src, 0, 0, src.Width, src.Height);
                    }
                    ImageCodecInfo jpg = GetJpegCodec();
                    if (jpg != null)
                    {
                        using (EncoderParameters ep = new EncoderParameters(1))
                        {
                            ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 93L);
                            dst.Save(outPath, jpg, ep);
                        }
                    }
                    else
                    {
                        dst.Save(outPath, ImageFormat.Jpeg);
                    }
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static string SuggestJpgFileName(string url, string title)
        {
            string baseName = (title ?? "").Trim();
            if (baseName.Length == 0 && !string.IsNullOrEmpty(url) && !url.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    Uri u = new Uri(url);
                    baseName = Path.GetFileNameWithoutExtension(u.AbsolutePath ?? "");
                }
                catch { }
            }
            if (string.IsNullOrEmpty(baseName)) baseName = "image";
            char[] inv = Path.GetInvalidFileNameChars();
            for (int i = 0; i < inv.Length; i++) baseName = baseName.Replace(inv[i], '_');
            baseName = baseName.Trim(' ', '.', '_');
            if (baseName.Length == 0) baseName = "image";
            if (baseName.Length > 60) baseName = baseName.Substring(0, 60).Trim();
            return baseName + ".jpg";
        }

        private static string GuessImageMime(byte[] bytes, string url, string contentType)
        {
            if (bytes != null && bytes.Length >= 12)
            {
                if (bytes[0] == 0x52 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x46 &&
                    bytes[8] == 0x57 && bytes[9] == 0x45 && bytes[10] == 0x42 && bytes[11] == 0x50)
                    return "image/webp";
                if (bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
                    return "image/png";
                if (bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
                    return "image/jpeg";
                if (bytes[0] == 0x47 && bytes[1] == 0x49 && bytes[2] == 0x46)
                    return "image/gif";
                if (bytes[4] == 0x66 && bytes[5] == 0x74 && bytes[6] == 0x79 && bytes[7] == 0x70)
                    return "image/avif";
            }
            if (!string.IsNullOrEmpty(contentType) && contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                return contentType.Split(';')[0].Trim();
            if (!string.IsNullOrEmpty(url))
            {
                string lu = url.ToLowerInvariant();
                if (lu.Contains(".webp")) return "image/webp";
                if (lu.Contains(".png")) return "image/png";
                if (lu.Contains(".avif")) return "image/avif";
            }
            return "image/jpeg";
        }

        private void SaveImageAsJpg(BrowserTab tab, string url, string title)
        {
            if (string.IsNullOrEmpty(url)) return;
            bool isData = url.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase);
            bool isHttp = url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
            if (!isData && !isHttp) return;

            string outPath = "";
            using (SaveFileDialog dlg = new SaveFileDialog())
            {
                dlg.Title = "Сохранить фото как JPG";
                dlg.Filter = "JPEG изображение (*.jpg)|*.jpg";
                dlg.DefaultExt = "jpg";
                dlg.AddExtension = true;
                dlg.FileName = SuggestJpgFileName(url, title);
                try { dlg.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures); } catch { }
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                outPath = dlg.FileName;
                if (!outPath.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) && !outPath.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase))
                    outPath += ".jpg";
            }

            Task.Factory.StartNew(delegate
            {
                byte[] rawBytes = null;
                string mime = "image/jpeg";
                try
                {
                    if (isData)
                    {
                        int comma = url.IndexOf(',');
                        if (comma > 0)
                        {
                            string hdr = url.Substring(5, comma - 5);
                            int semi = hdr.IndexOf(';');
                            mime = semi > 0 ? hdr.Substring(0, semi) : hdr;
                            rawBytes = Convert.FromBase64String(url.Substring(comma + 1));
                        }
                    }
                    else
                    {
                        HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                        req.Timeout = 15000;
                        req.ReadWriteTimeout = 15000;
                        req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36";
                        req.Accept = "image/*,*/*;q=0.8";
                        if (_proxyBridge != null && _proxyBridge.Enabled)
                            req.Proxy = new WebProxy("127.0.0.1", _proxyBridge.Port);
                        using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                        using (Stream st = resp.GetResponseStream())
                        using (MemoryStream ms = new MemoryStream())
                        {
                            st.CopyTo(ms);
                            rawBytes = ms.ToArray();
                            mime = GuessImageMime(rawBytes, url, resp.ContentType);
                        }
                    }
                }
                catch { }

                if (rawBytes == null || rawBytes.Length == 0)
                {
                    BeginInvoke((Action)(delegate
                    {
                        if (tab != null && tab.Ready && !tab.View.IsDisposed)
                            tab.View.CoreWebView2.ExecuteScriptAsync("if(window.tlJpgSaved)window.tlJpgSaved(false);");
                        else
                            MessageBox.Show(this, "Не удалось скачать изображение.", AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }));
                    return;
                }

                // Быстрый путь: нативный GDI+ (PNG/JPG/BMP/GIF)
                if (SaveBytesAsJpgGdi(rawBytes, outPath))
                {
                    DownloadsStore.RecordCompleted(outPath, url);
                    BeginInvoke((Action)(delegate
                    {
                        _downloadsDot = true;
                        TriggerDownloadFly(outPath);
                        if (_downloadsBtn != null) _downloadsBtn.Invalidate();
                        if (_downloadsPopover != null && _downloadsPopover.Visible) _downloadsPopover.RefreshData();
                        if (tab != null && tab.Ready && !tab.View.IsDisposed)
                            tab.View.CoreWebView2.ExecuteScriptAsync("if(window.tlJpgSaved)window.tlJpgSaved(true);");
                    }));
                    return;
                }

                // Универсальный путь через Chromium <canvas>: WebP / AVIF / любые современные форматы → JPG без CORS!
                string token = Guid.NewGuid().ToString("N");
                string dataUri = "data:" + mime + ";base64," + Convert.ToBase64String(rawBytes);
                lock (_pendingJpgLock) { _pendingJpgSaves[token] = outPath; }
                string js = "(function(){var im=new Image();im.onload=function(){try{var c=document.createElement('canvas');c.width=im.naturalWidth||im.width;c.height=im.naturalHeight||im.height;var ctx=c.getContext('2d');ctx.fillStyle='#FFFFFF';ctx.fillRect(0,0,c.width,c.height);ctx.drawImage(im,0,0);window.chrome.webview.postMessage(JSON.stringify({action:'save_jpg_converted',token:'" + token + "',data:c.toDataURL('image/jpeg',0.93)}));}catch(e){window.chrome.webview.postMessage(JSON.stringify({action:'save_jpg_converted',token:'" + token + "',data:''}));}};im.onerror=function(){window.chrome.webview.postMessage(JSON.stringify({action:'save_jpg_converted',token:'" + token + "',data:''}));};im.src='" + dataUri + "';})();";
                BeginInvoke((Action)(delegate
                {
                    if (tab != null && tab.Ready && !tab.View.IsDisposed)
                        tab.View.CoreWebView2.ExecuteScriptAsync(js);
                    else
                    {
                        lock (_pendingJpgLock) { _pendingJpgSaves.Remove(token); }
                    }
                }));
            });
        }

        private void ReloadSettingsVpnTab(BrowserTab t)
        {
            if (t == null || t.View.IsDisposed || !t.Ready) return;
            t.View.CoreWebView2.NavigateToString(SearchEngine.RenderSettingsHtml(_cfg).Replace("if(location.hash==='#vpn')showSec('vpn');", "showSec('vpn');"));
        }

        private static void PostVpnSettingsMsg(BrowserTab t, string text)
        {
            if (t == null || t.View.IsDisposed || !t.Ready) return;
            try
            {
                Dictionary<string, string> d = new Dictionary<string, string>();
                d["type"] = "vpn_msg";
                d["text"] = text ?? "";
                t.View.CoreWebView2.PostWebMessageAsJson(new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(d));
            }
            catch { }
        }

        private void UpdateNavButtons(BrowserTab tab)
        {
            bool ready = tab != null && tab.Ready && tab.View.CoreWebView2 != null;
            _backBtn.Enabled = ready && (tab.BackStack.Count > 0 || tab.View.CoreWebView2.CanGoBack);
            _fwdBtn.Enabled = ready && (tab.ForwardStack.Count > 0 || tab.View.CoreWebView2.CanGoForward);
        }

        private void OpenFileInBrowser()
        {
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Title = "Открыть файл в " + AppName;
                dlg.Multiselect = true;
                dlg.Filter = "Все поддерживаемые|*.html;*.htm;*.xhtml;*.svg;*.pdf;*.txt;*.md;*.json;*.xml;*.css;*.js;*.png;*.jpg;*.jpeg;*.gif;*.webp;*.bmp;*.ico;*.mp4;*.webm;*.mp3;*.wav;*.ogg"
                    + "|Веб-страницы|*.html;*.htm;*.xhtml;*.svg"
                    + "|Изображения|*.png;*.jpg;*.jpeg;*.gif;*.webp;*.bmp;*.ico"
                    + "|Документы|*.pdf;*.txt;*.md;*.json;*.xml"
                    + "|Видео и аудио|*.mp4;*.webm;*.mp3;*.wav;*.ogg"
                    + "|Все файлы|*.*";
                if (dlg.ShowDialog(this) == DialogResult.OK && dlg.FileNames != null && dlg.FileNames.Length > 0)
                    OpenLocalPaths(dlg.FileNames);
            }
        }

        private void OpenLocalPaths(string[] paths)
        {
            if (paths == null || paths.Length == 0 || _showingWelcome) return;
            for (int i = 0; i < paths.Length; i++)
            {
                string fileUri = LocalPathToFileUri(paths[i]);
                if (!string.IsNullOrEmpty(fileUri))
                    AddTab(fileUri, i == paths.Length - 1);
            }
        }

        private static string LocalPathToFileUri(string rawPath)
        {
            string p = (rawPath ?? "").Trim();
            if (p.Length >= 2 && ((p[0] == '"' && p[p.Length - 1] == '"') || (p[0] == '\'' && p[p.Length - 1] == '\'')))
                p = p.Substring(1, p.Length - 2).Trim();
            if (p.Length == 0) return "";
            if (p.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
                return p;
            try
            {
                bool looksLocal = (p.Length >= 3 && char.IsLetter(p[0]) && p[1] == ':' && (p[2] == '\\' || p[2] == '/'))
                    || p.StartsWith("\\\\");
                if (looksLocal || File.Exists(p) || Directory.Exists(p))
                {
                    string full = Path.GetFullPath(p);
                    return new Uri(full).AbsoluteUri;
                }
            }
            catch { }
            return "";
        }

        private static string ParseInput(string text)
        {
            string raw = (text ?? "").Trim();
            if (raw.Length == 0)
                return "";
            string fileUri = LocalPathToFileUri(raw);
            if (!string.IsNullOrEmpty(fileUri))
                return fileUri;
            if (Regex.IsMatch(raw, @"^(?:https?|file|ftp|terralume)://", RegexOptions.IgnoreCase))
                return raw;
            if (!raw.Contains(" ") && HostRe.IsMatch(raw))
            {
                if (raw.StartsWith("localhost", StringComparison.OrdinalIgnoreCase) || raw.StartsWith("127.") || raw.StartsWith("192.168."))
                    return "http://" + raw;
                return "https://" + raw;
            }
            return "terralume://search?q=" + Uri.EscapeDataString(raw);
        }

        private static string ExtractQueryParam(string query, string name)
        {
            if (string.IsNullOrEmpty(query))
                return "";
            string[] parts = query.TrimStart('?').Split('&');
            for (int i = 0; i < parts.Length; i++)
            {
                int eq = parts[i].IndexOf('=');
                if (eq > 0 && string.Equals(parts[i].Substring(0, eq), name, StringComparison.OrdinalIgnoreCase))
                {
                    string val = parts[i].Substring(eq + 1).Replace('+', ' ');
                    return Uri.UnescapeDataString(val);
                }
            }
            return "";
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (_showingWelcome)
                return base.ProcessCmdKey(ref msg, keyData);
            if (_recordingBind)
                return base.ProcessCmdKey(ref msg, keyData);
            if (keyData == Keys.F11)
            {
                ToggleFullscreen();
                return true;
            }
            if (keyData == Keys.Escape)
            {
                if (_isVideoFullscreen)
                {
                    BrowserTab ct = CurrentTab();
                    SetVideoFullscreen(false);
                    if (ct != null && ct.Ready && !ct.View.IsDisposed)
                    {
                        try { ct.View.CoreWebView2.ExecuteScriptAsync("if(document.fullscreenElement)document.exitFullscreen().catch(function(){});"); } catch { }
                    }
                    return true;
                }
                if (_suggestPopup.IsPopupVisible)
                {
                    DismissSuggestions();
                    _userEditingAddress = false;
                    UpdateAddressBar(CurrentTab(), true);
                    return true;
                }
                if (_isFullscreen)
                {
                    SetFullscreen(false);
                    return true;
                }
                return false;
            }
            if (_cfg.MatchesBind("new_tab", keyData) && _cfg.AllowNewTabs) { AddTab(NewTabUrl, true); return true; }
            if (_cfg.MatchesBind("close_tab", keyData)) { CloseTab(_tabStrip.SelectedIndex); return true; }
            if (_cfg.MatchesBind("open_home", keyData)) { ShowHome(); return true; }
            if (_cfg.MatchesBind("open_settings", keyData)) { AddTab(SettingsUrl, true); return true; }
            if (_cfg.MatchesBind("media_play", keyData)) { HandleMediaCommandAsync("play_pause", 0); return true; }
            if (_cfg.MatchesBind("media_mute", keyData)) { HandleMediaCommandAsync("mute", 0); return true; }
            if (keyData == (Keys.Alt | Keys.D))
            {
                if (_showingHome)
                {
                    if (_homeReady && _homeView != null && !_homeView.IsDisposed)
                        _homeView.CoreWebView2.ExecuteScriptAsync("var q=document.getElementById('hq');if(q){q.focus();q.select();}");
                    return true;
                }
                _addressBar.Focus();
                _addressBar.SelectAll();
                ShowHistoryDropdown();
                return true;
            }
            if (_cfg.MatchesBind("reload", keyData) || keyData == Keys.F5)
            {
                if (_showingHome) { RefreshHomeContent(); return true; }
                ReloadTab(CurrentTab());
                return true;
            }
            if (_cfg.MatchesBind("back", keyData)) { GoBackTab(CurrentTab()); return true; }
            if (_cfg.MatchesBind("forward", keyData)) { GoForwardTab(CurrentTab()); return true; }
            if (_cfg.MatchesBind("next_tab", keyData) && _tabs.Count > 1) { SelectTab((_tabStrip.SelectedIndex + 1) % _tabs.Count); return true; }
            if (_cfg.MatchesBind("prev_tab", keyData) && _tabs.Count > 1) { SelectTab((_tabStrip.SelectedIndex - 1 + _tabs.Count) % _tabs.Count); return true; }
            if (keyData == (Keys.Control | Keys.Oemplus) || keyData == (Keys.Control | Keys.Shift | Keys.Oemplus) || keyData == (Keys.Control | Keys.Add)) { AdjustActiveZoom(1); return true; }
            if (keyData == (Keys.Control | Keys.OemMinus) || keyData == (Keys.Control | Keys.Shift | Keys.OemMinus) || keyData == (Keys.Control | Keys.Subtract)) { AdjustActiveZoom(-1); return true; }
            if (keyData == (Keys.Control | Keys.D0) || keyData == (Keys.Control | Keys.NumPad0)) { SetActiveZoom(100); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private WebView2 GetActiveZoomView()
        {
            if (_showingHome)
                return (_homeReady && _homeView != null && !_homeView.IsDisposed) ? _homeView : null;
            BrowserTab ct = CurrentTab();
            return (ct != null && ct.Ready && ct.View != null && !ct.View.IsDisposed) ? ct.View : null;
        }

        private void AdjustActiveZoom(int dir)
        {
            WebView2 v = GetActiveZoomView();
            if (v == null) return;
            int curPct = 100;
            try { curPct = (int)Math.Round(v.ZoomFactor * 100.0); } catch { }
            int targetPct = curPct;
            if (dir > 0)
            {
                targetPct = ZoomSteps[ZoomSteps.Length - 1];
                for (int i = 0; i < ZoomSteps.Length; i++)
                {
                    if (ZoomSteps[i] > curPct + 1) { targetPct = ZoomSteps[i]; break; }
                }
            }
            else if (dir < 0)
            {
                targetPct = ZoomSteps[0];
                for (int i = ZoomSteps.Length - 1; i >= 0; i--)
                {
                    if (ZoomSteps[i] < curPct - 1) { targetPct = ZoomSteps[i]; break; }
                }
            }
            SetActiveZoom(targetPct);
        }

        private void SetActiveZoom(int pct)
        {
            WebView2 v = GetActiveZoomView();
            if (v == null) return;
            int clamped = Math.Max(ZoomSteps[0], Math.Min(ZoomSteps[ZoomSteps.Length - 1], pct));
            try { v.ZoomFactor = clamped / 100.0; } catch { return; }
            ShowZoomPopup(clamped);
        }

        private void ShowZoomPopup(int pct)
        {
            try
            {
                bool dark = _cfg != null && _cfg.IsDark;
                if (_zoomPopup == null || _zoomPopup.IsDisposed)
                {
                    _zoomPopup = new Form();
                    _zoomPopup.FormBorderStyle = FormBorderStyle.None;
                    _zoomPopup.ShowInTaskbar = false;
                    _zoomPopup.StartPosition = FormStartPosition.Manual;
                    _zoomPopup.TopMost = true;
                    _zoomPopup.Size = new Size(78, 32);
                    _zoomPopupLbl = new Label();
                    _zoomPopupLbl.Dock = DockStyle.Fill;
                    _zoomPopupLbl.TextAlign = ContentAlignment.MiddleCenter;
                    _zoomPopupLbl.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
                    _zoomPopup.Controls.Add(_zoomPopupLbl);
                    _zoomPopup.Paint += delegate (object s, PaintEventArgs pe)
                    {
                        using (Pen pen = new Pen(dark ? Color.FromArgb(72, 76, 86) : Color.FromArgb(208, 214, 224), 1))
                            pe.Graphics.DrawRectangle(pen, 0, 0, _zoomPopup.Width - 1, _zoomPopup.Height - 1);
                    };
                    _zoomPopupTimer = new System.Windows.Forms.Timer();
                    _zoomPopupTimer.Interval = 1100;
                    _zoomPopupTimer.Tick += delegate
                    {
                        _zoomPopupTimer.Stop();
                        if (_zoomPopup != null && !_zoomPopup.IsDisposed) _zoomPopup.Hide();
                    };
                    using (GraphicsPath gp = new GraphicsPath())
                    {
                        int r = 10, d = r * 2;
                        gp.AddArc(0, 0, d, d, 180, 90);
                        gp.AddArc(_zoomPopup.Width - d, 0, d, d, 270, 90);
                        gp.AddArc(_zoomPopup.Width - d, _zoomPopup.Height - d, d, d, 0, 90);
                        gp.AddArc(0, _zoomPopup.Height - d, d, d, 90, 90);
                        gp.CloseFigure();
                        _zoomPopup.Region = new Region(gp);
                    }
                }
                _zoomPopup.BackColor = dark ? Color.FromArgb(36, 38, 44) : Color.White;
                _zoomPopupLbl.BackColor = _zoomPopup.BackColor;
                _zoomPopupLbl.ForeColor = dark ? Color.FromArgb(240, 242, 246) : Color.FromArgb(24, 28, 36);
                _zoomPopupLbl.Text = pct + "%";
                Point hostScreen = _contentHost.PointToScreen(new Point(_contentHost.Width - _zoomPopup.Width - 18, 14));
                _zoomPopup.Location = hostScreen;
                if (!_zoomPopup.Visible)
                {
                    if (!_zoomPopup.IsHandleCreated) _zoomPopup.CreateControl();
                    SetWindowPos(_zoomPopup.Handle, new IntPtr(-1), hostScreen.X, hostScreen.Y, _zoomPopup.Width, _zoomPopup.Height, 0x0010 | 0x0040);
                }
                _zoomPopup.Invalidate();
                _zoomPopupTimer.Stop();
                _zoomPopupTimer.Start();
            }
            catch { }
        }
    }

    internal sealed class GoogleSignInWindow : Form
    {
        private const string AccountChooserUrl = "https://accounts.google.com/AccountChooser?hl=ru&continue=https%3A%2F%2Fmyaccount.google.com%2F";
        private const string AddSessionUrl = "https://accounts.google.com/AddSession?hl=ru&continue=https%3A%2F%2Fmyaccount.google.com%2F";
        private readonly string _startUrl;
        private readonly CoreWebView2Environment _env;
        private readonly AppSettings _cfg;
        private readonly WebView2 _view;
        private readonly Label _urlLabel;
        private readonly Button _backBtn;
        private readonly Button _reloadBtn;
        private bool _completed;
        private bool _finishing;

        public UserProfile ResultProfile { get; private set; }

        public GoogleSignInWindow(CoreWebView2Environment env, AppSettings cfg)
            : this(env, cfg, false)
        {
        }

        public GoogleSignInWindow(CoreWebView2Environment env, AppSettings cfg, bool addNew)
        {
            _env = env;
            _cfg = cfg;
            _startUrl = addNew ? AddSessionUrl : AccountChooserUrl;

            bool dark = _cfg != null && _cfg.IsDark;
            Color barBg = dark ? Color.FromArgb(41, 42, 45) : Color.FromArgb(248, 249, 250);
            Color fg = dark ? Color.FromArgb(232, 234, 237) : Color.FromArgb(32, 33, 36);
            Color line = dark ? Color.FromArgb(60, 64, 67) : Color.FromArgb(229, 231, 235);
            Color pillBg = dark ? Color.FromArgb(32, 33, 36) : Color.FromArgb(241, 243, 244);

            Text = "Вход в аккаунт Google — TerraLume";
            Size = new Size(560, 720);
            MinimumSize = new Size(440, 520);
            StartPosition = FormStartPosition.CenterParent;
            BackColor = dark ? Color.FromArgb(28, 29, 32) : Color.White;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            Panel top = new Panel();
            top.Dock = DockStyle.Top;
            top.Height = 46;
            top.BackColor = barBg;
            top.Paint += delegate (object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(line, 1))
                    e.Graphics.DrawLine(p, 0, top.Height - 1, top.Width, top.Height - 1);
            };

            _backBtn = MakeBarBtn("←", fg, barBg);
            _backBtn.Location = new Point(8, 8);
            _backBtn.Click += delegate { if (_view.CoreWebView2 != null && _view.CoreWebView2.CanGoBack) _view.CoreWebView2.GoBack(); };

            _reloadBtn = MakeBarBtn("↻", fg, barBg);
            _reloadBtn.Location = new Point(40, 8);
            _reloadBtn.Click += delegate { if (_view.CoreWebView2 != null) _view.CoreWebView2.Reload(); };

            Panel urlPill = new Panel();
            urlPill.BackColor = pillBg;
            urlPill.Location = new Point(78, 9);
            urlPill.Size = new Size(top.Width - 88, 28);
            urlPill.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

            _urlLabel = new Label();
            _urlLabel.Dock = DockStyle.Fill;
            _urlLabel.UseMnemonic = false;
            _urlLabel.TextAlign = ContentAlignment.MiddleLeft;
            _urlLabel.Padding = new Padding(8, 0, 8, 0);
            _urlLabel.Font = new Font("Segoe UI", 8.8f);
            _urlLabel.ForeColor = dark ? Color.FromArgb(154, 160, 166) : Color.FromArgb(95, 99, 104);
            _urlLabel.AutoEllipsis = true;
            _urlLabel.Text = "🔒 " + _startUrl;
            urlPill.Controls.Add(_urlLabel);

            top.Controls.Add(_backBtn);
            top.Controls.Add(_reloadBtn);
            top.Controls.Add(urlPill);

            _view = new WebView2();
            _view.Dock = DockStyle.Fill;
            _view.DefaultBackgroundColor = dark ? Color.FromArgb(28, 29, 32) : Color.White;

            Controls.Add(_view);
            Controls.Add(top);

            Shown += async delegate { await InitAsync(); };
            FormClosing += delegate { _completed = true; };
        }

        private static Button MakeBarBtn(string text, Color fg, Color bg)
        {
            Button b = new Button();
            b.Text = text;
            b.Size = new Size(30, 30);
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.BackColor = bg;
            b.ForeColor = fg;
            b.Font = new Font("Segoe UI", 11f);
            b.Cursor = Cursors.Hand;
            return b;
        }

        private async Task InitAsync()
        {
            try
            {
                await _view.EnsureCoreWebView2Async(_env);
                if (IsDisposed || _completed) return;

                CoreWebView2 core = _view.CoreWebView2;
                core.Profile.PreferredColorScheme = (_cfg != null && _cfg.IsDark)
                    ? CoreWebView2PreferredColorScheme.Dark
                    : CoreWebView2PreferredColorScheme.Light;
                core.Settings.AreDefaultContextMenusEnabled = true;
                core.Settings.AreDevToolsEnabled = false;
                core.Settings.IsStatusBarEnabled = false;

                core.SourceChanged += delegate
                {
                    UpdateUrlBar(core.Source);
                };

                core.NavigationCompleted += async delegate (object s, CoreWebView2NavigationCompletedEventArgs args)
                {
                    if (_completed || _finishing || IsDisposed) return;
                    string url = core.Source ?? "";
                    UpdateUrlBar(url);
                    if (!args.IsSuccess && args.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
                    {
                        _urlLabel.Text = "⚠ Ошибка загрузки (" + args.WebErrorStatus + ")";
                        return;
                    }
                    if (IsSignedInDestination(url))
                    {
                        await Task.Delay(900);
                        if (_completed || _finishing || IsDisposed) return;
                        await FinishAndExtractAsync();
                    }
                };

                core.Navigate(_startUrl);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Не удалось открыть окно входа Google:\n" + ex.Message, "TerraLume", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                Close();
            }
        }

        private void UpdateUrlBar(string url)
        {
            if (IsDisposed) return;
            Uri uri;
            if (Uri.TryCreate(url, UriKind.Absolute, out uri))
            {
                string lockMark = uri.Scheme == "https" ? "🔒 " : "⚠ ";
                _urlLabel.Text = lockMark + url;
            }
            else
            {
                _urlLabel.Text = url ?? "";
            }
        }

        private static bool IsSignedInDestination(string url)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri)) return false;
            string host = (uri.Host ?? "").ToLowerInvariant();
            if (host == "myaccount.google.com") return true;
            return false;
        }

        private async Task FinishAndExtractAsync()
        {
            if (_finishing || _completed || IsDisposed) return;
            _finishing = true;

            string name = "Аккаунт Google";
            string email = "";
            string avatarUrl = "";

            try
            {
                if (_view.CoreWebView2 != null)
                {
                    string script = @"(function(){
                        var res = { name:'', email:'', avatar:'' };
                        var imgs = document.querySelectorAll('img[src*=""googleusercontent.com""]');
                        for (var i = 0; i < imgs.length; i++) {
                            var im = imgs[i];
                            if (im.src && (im.naturalWidth >= 24 || im.width >= 24)) {
                                if (!res.avatar) res.avatar = im.src;
                            }
                        }
                        var els = document.querySelectorAll('[aria-label*=""@""], a[aria-label*=""Google""]');
                        for (var j = 0; j < els.length; j++) {
                            var al = els[j].getAttribute('aria-label') || '';
                            var m = al.match(/[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}/);
                            if (m && !res.email) {
                                res.email = m[0];
                                var nm = al.replace(/^[^:]+:\s*/, '').replace(/\([^)]*\)\s*$/, '').trim();
                                if (nm && nm.indexOf('@') < 0) res.name = nm;
                            }
                        }
                        if (!res.email) {
                            var bodyTxt = (document.body ? document.body.innerText : '') || '';
                            var em = bodyTxt.match(/[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}/);
                            if (em) res.email = em[0];
                        }
                        return JSON.stringify(res);
                    })();";

                    string raw = await _view.CoreWebView2.ExecuteScriptAsync(script);
                    System.Web.Script.Serialization.JavaScriptSerializer js = new System.Web.Script.Serialization.JavaScriptSerializer();
                    string inner = js.DeserializeObject(raw) as string;
                    if (!string.IsNullOrEmpty(inner))
                    {
                        Dictionary<string, object> d = js.DeserializeObject(inner) as Dictionary<string, object>;
                        if (d != null)
                        {
                            object oN, oE, oA;
                            if (d.TryGetValue("name", out oN) && !string.IsNullOrEmpty(Convert.ToString(oN)))
                                name = Convert.ToString(oN).Trim();
                            if (d.TryGetValue("email", out oE) && !string.IsNullOrEmpty(Convert.ToString(oE)))
                                email = Convert.ToString(oE).Trim();
                            if (d.TryGetValue("avatar", out oA) && !string.IsNullOrEmpty(Convert.ToString(oA)))
                                avatarUrl = Convert.ToString(oA).Trim();
                        }
                    }
                }
            }
            catch { }

            string localAvatar = "";
            if (!string.IsNullOrEmpty(avatarUrl))
            {
                localAvatar = await Task.Factory.StartNew(delegate { return AuthService.DownloadAvatarFromUrl(avatarUrl); });
            }

            if (string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(email))
                name = email.Split('@')[0];

            ResultProfile = new UserProfile
            {
                Name = name,
                Email = email,
                AvatarUrl = avatarUrl,
                AvatarLocalPath = localAvatar,
                Provider = "google"
            };
            _completed = true;
            DialogResult = DialogResult.OK;
            Close();
        }
    }

    internal sealed class ProfilePopover : Form
    {
        public event Action<UserProfile> SwitchAccountRequested;
        public event Action GoogleChooserRequested;
        public event Action AddAccountRequested;
        public event Action AccountSettingsRequested;
        public event Action PickAvatarRequested;
        public event Action SignOutRequested;

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWCP_ROUND = 2;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOZORDER = 0x0004;

        private const int PopW = 304;
        private const int CardRadius = 18;
        private const int ItemRadius = 11;
        private const int PadX = 10;
        private const int HeaderH = 88;
        private const int AccountRowH = 48;
        private const int ActionRowH = 38;
        private const int DividerH = 11;
        private const int PadBottom = 10;
        private const int AnimTicks = 9;

        private sealed class PopItem
        {
            public string Kind; // "account" | "google_switch" | "add" | "avatar" | "signout"
            public string Title;
            public string Sub;
            public UserProfile Account;
            public Rectangle Bounds;
            public Bitmap AvatarBmp;
        }

        private UserProfile _profile;
        private Bitmap _headerAvatar;
        private readonly List<PopItem> _items = new List<PopItem>();
        private readonly List<int> _dividersY = new List<int>();
        private Rectangle _headerCardRect;
        private int _hoverIdx = -1;
        private bool _dark = true;
        private Color _accent = Color.FromArgb(124, 58, 237);
        private bool _isOpen;
        private DateTime _lastHideUtc = DateTime.MinValue;
        private readonly Timer _animTimer;
        private int _animTick;
        private int _targetX;
        private int _targetY;

        public ProfilePopover()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = false;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            KeyPreview = true;
            _animTimer = new Timer();
            _animTimer.Interval = 14;
            _animTimer.Tick += OnAnimTick;

            Deactivate += delegate
            {
                if (_isOpen)
                    HideImmediate();
            };
            KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Escape)
                {
                    e.Handled = true;
                    HideImmediate();
                }
            };
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= 0x20000; // CS_DROPSHADOW
                cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW
                return cp;
            }
        }

        public void ApplyTheme(bool dark, Color accent)
        {
            _dark = dark;
            _accent = accent;
            BackColor = dark ? Color.FromArgb(32, 33, 38) : Color.White;
            if (_isOpen) Invalidate();
        }

        public void HideImmediate()
        {
            _animTimer.Stop();
            if (_isOpen)
            {
                _isOpen = false;
                _lastHideUtc = DateTime.UtcNow;
                if ((ContainsFocus || Form.ActiveForm == this) && Owner != null && !Owner.IsDisposed && Owner.Visible)
                {
                    try { Owner.Activate(); } catch { }
                }
                Visible = false;
                Opacity = 1.0;
            }
        }

        public void ToggleFromAnchor(Control anchor, Form owner, UserProfile profile, List<UserProfile> others, bool dark, Color accent)
        {
            if (_isOpen)
            {
                HideImmediate();
                return;
            }
            if ((DateTime.UtcNow - _lastHideUtc).TotalMilliseconds < 180)
                return;

            _dark = dark;
            _accent = accent;
            _profile = profile;
            BackColor = dark ? Color.FromArgb(32, 33, 38) : Color.White;
            RebuildLayout(others);

            Point anchorScreen = anchor.PointToScreen(new Point(anchor.Width / 2, anchor.Height));
            Screen scr = Screen.FromControl(anchor);
            int x = anchorScreen.X - Width / 2;
            int y = anchorScreen.Y + 8;
            if (x < scr.WorkingArea.Left + 8) x = scr.WorkingArea.Left + 8;
            if (x + Width > scr.WorkingArea.Right - 8) x = scr.WorkingArea.Right - Width - 8;
            if (y + Height > scr.WorkingArea.Bottom - 8) y = anchorScreen.Y - anchor.Height - Height - 8;

            _targetX = x;
            _targetY = y;
            ApplyRoundedRegion();

            _hoverIdx = -1;
            _animTick = 0;
            Opacity = 0.15;
            Location = new Point(_targetX, _targetY - 7);
            _isOpen = true;
            if (owner != null && Owner != owner) Owner = owner;
            if (!Visible)
                Show();
            Activate();
            Invalidate();
            _animTimer.Start();
        }

        private void OnAnimTick(object sender, EventArgs e)
        {
            if (!_isOpen || IsDisposed || !IsHandleCreated)
            {
                _animTimer.Stop();
                return;
            }
            _animTick++;
            double t = Math.Min(1.0, (double)_animTick / AnimTicks);
            double ease = 1.0 - Math.Pow(1.0 - t, 3.0);
            Opacity = 0.15 + 0.85 * ease;
            int dy = (int)Math.Round((1.0 - ease) * 7.0);
            SetWindowPos(Handle, IntPtr.Zero, _targetX, _targetY - dy, Width, Height, SWP_NOACTIVATE | SWP_NOSIZE | SWP_NOZORDER);
            if (t >= 1.0)
            {
                Opacity = 1.0;
                _animTimer.Stop();
            }
        }

        private void ApplyRoundedRegion()
        {
            try
            {
                int pref = DWMWCP_ROUND;
                DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
            }
            catch { }
            Region oldReg = Region;
            using (GraphicsPath rp = MakeRoundRect(new Rectangle(0, 0, Width, Height), CardRadius))
            {
                Region = new Region(rp);
            }
            if (oldReg != null) oldReg.Dispose();
        }

        private void ClearItemBitmaps()
        {
            if (_headerAvatar != null) { _headerAvatar.Dispose(); _headerAvatar = null; }
            for (int i = 0; i < _items.Count; i++)
            {
                if (_items[i].AvatarBmp != null)
                {
                    _items[i].AvatarBmp.Dispose();
                    _items[i].AvatarBmp = null;
                }
            }
            _items.Clear();
            _dividersY.Clear();
        }

        private static Color PickAccountBadgeColor(string seed, Color fallback)
        {
            Color[] palette = new Color[]
            {
                Color.FromArgb(14, 165, 233),
                Color.FromArgb(16, 185, 129),
                Color.FromArgb(245, 158, 11),
                Color.FromArgb(236, 72, 153),
                Color.FromArgb(99, 102, 241),
                Color.FromArgb(20, 184, 166)
            };
            if (string.IsNullOrEmpty(seed)) return fallback;
            int h = Math.Abs(seed.ToLowerInvariant().GetHashCode());
            return palette[h % palette.Length];
        }

        private void RebuildLayout(List<UserProfile> others)
        {
            ClearItemBitmaps();
            if (_profile != null)
                _headerAvatar = AuthService.LoadAvatarBitmap(_profile, 44, _accent);

            int y = 10;
            _headerCardRect = new Rectangle(PadX, y, PopW - PadX * 2, HeaderH - 12);
            y = _headerCardRect.Bottom + 8;

            _dividersY.Add(y + DividerH / 2);
            y += DividerH;

            if (others != null && others.Count > 0)
            {
                for (int i = 0; i < others.Count; i++)
                {
                    UserProfile target = others[i];
                    string sub = !string.IsNullOrEmpty(target.Email)
                        ? target.Email
                        : (!string.IsNullOrEmpty(target.Username) ? ("@" + target.Username) : "");
                    string seed = !string.IsNullOrEmpty(target.Email) ? target.Email : target.Name;
                    _items.Add(new PopItem
                    {
                        Kind = "account",
                        Title = string.IsNullOrEmpty(target.Name) ? sub : target.Name,
                        Sub = sub,
                        Account = target,
                        Bounds = new Rectangle(PadX, y, PopW - PadX * 2, AccountRowH),
                        AvatarBmp = AuthService.LoadAvatarBitmap(target, 30, PickAccountBadgeColor(seed, _accent))
                    });
                    y += AccountRowH + 2;
                }
                _dividersY.Add(y + DividerH / 2);
                y += DividerH;
            }

            _items.Add(new PopItem
            {
                Kind = "add",
                Title = "Добавить аккаунт",
                Bounds = new Rectangle(PadX, y, PopW - PadX * 2, ActionRowH)
            });
            y += ActionRowH + 4;

            _dividersY.Add(y + DividerH / 2);
            y += DividerH;

            _items.Add(new PopItem
            {
                Kind = "settings",
                Title = "Настройки аккаунта…",
                Bounds = new Rectangle(PadX, y, PopW - PadX * 2, ActionRowH)
            });
            y += ActionRowH + 2;

            _items.Add(new PopItem
            {
                Kind = "avatar",
                Title = "Выбрать фото профиля…",
                Bounds = new Rectangle(PadX, y, PopW - PadX * 2, ActionRowH)
            });
            y += ActionRowH + 2;

            _items.Add(new PopItem
            {
                Kind = "signout",
                Title = "Выйти из аккаунта",
                Bounds = new Rectangle(PadX, y, PopW - PadX * 2, ActionRowH)
            });
            y += ActionRowH + PadBottom;

            Size = new Size(PopW, y);
        }

        private static GraphicsPath MakeRoundRect(RectangleF r, float radius)
        {
            GraphicsPath p = new GraphicsPath();
            float d = Math.Min(radius * 2f, Math.Min(r.Width, r.Height));
            if (d <= 0.5f) { p.AddRectangle(r); return p; }
            p.AddArc(r.Left, r.Top, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int idx = -1;
            for (int i = 0; i < _items.Count; i++)
            {
                if (_items[i].Bounds.Contains(e.Location))
                {
                    idx = i;
                    break;
                }
            }
            if (idx != _hoverIdx)
            {
                _hoverIdx = idx;
                Cursor = idx >= 0 ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hoverIdx != -1)
            {
                _hoverIdx = -1;
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (_headerCardRect.Contains(e.Location))
            {
                HideImmediate();
                if (AccountSettingsRequested != null)
                    AccountSettingsRequested();
                return;
            }
            for (int i = 0; i < _items.Count; i++)
            {
                if (_items[i].Bounds.Contains(e.Location))
                {
                    PopItem item = _items[i];
                    HideImmediate();
                    if (item.Kind == "account" && SwitchAccountRequested != null)
                        SwitchAccountRequested(item.Account);
                    else if (item.Kind == "google_switch" && GoogleChooserRequested != null)
                        GoogleChooserRequested();
                    else if (item.Kind == "add" && AddAccountRequested != null)
                        AddAccountRequested();
                    else if (item.Kind == "settings" && AccountSettingsRequested != null)
                        AccountSettingsRequested();
                    else if (item.Kind == "avatar" && PickAvatarRequested != null)
                        PickAvatarRequested();
                    else if (item.Kind == "signout" && SignOutRequested != null)
                        SignOutRequested();
                    return;
                }
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            Color bg = _dark ? Color.FromArgb(34, 35, 40) : Color.White;
            Color cardBg = _dark ? Color.FromArgb(44, 46, 53) : Color.FromArgb(245, 247, 250);
            Color borderCol = _dark ? Color.FromArgb(66, 69, 78) : Color.FromArgb(224, 228, 234);
            Color divCol = _dark ? Color.FromArgb(56, 58, 66) : Color.FromArgb(232, 236, 240);
            Color hoverBg = _dark ? Color.FromArgb(52, 54, 63) : Color.FromArgb(241, 244, 248);
            Color dangerHoverBg = _dark ? Color.FromArgb(66, 38, 42) : Color.FromArgb(254, 238, 238);
            Color dangerFg = _dark ? Color.FromArgb(252, 129, 129) : Color.FromArgb(220, 38, 38);
            Color fg = _dark ? Color.FromArgb(240, 242, 246) : Color.FromArgb(28, 30, 34);
            Color muted = _dark ? Color.FromArgb(156, 163, 175) : Color.FromArgb(100, 116, 139);
            Color iconFg = _dark ? Color.FromArgb(196, 202, 212) : Color.FromArgb(75, 85, 99);
            Color accentSoft = Color.FromArgb(_dark ? 45 : 28, _accent.R, _accent.G, _accent.B);
            Color accentText = _dark ? Color.FromArgb(Math.Min(255, _accent.R + 68), Math.Min(255, _accent.G + 78), Math.Min(255, _accent.B + 45)) : _accent;

            g.Clear(bg);

            // Карточка активного профиля сверху
            using (GraphicsPath hp = MakeRoundRect(_headerCardRect, 14))
            using (SolidBrush hbr = new SolidBrush(cardBg))
                g.FillPath(hbr, hp);

            if (_headerAvatar != null)
            {
                Rectangle avRect = new Rectangle(_headerCardRect.Left + 13, _headerCardRect.Top + (_headerCardRect.Height - 44) / 2, 44, 44);
                g.DrawImage(_headerAvatar, avRect);
                using (Pen rp = new Pen(Color.FromArgb(_dark ? 115 : 90, _accent), 1.5f))
                    g.DrawEllipse(rp, avRect.X - 2.5f, avRect.Y - 2.5f, avRect.Width + 4.0f, avRect.Height + 4.0f);
            }

            if (_profile != null)
            {
                int tx = _headerCardRect.Left + 68;
                int tw = _headerCardRect.Right - tx - 10;
                string nameTxt = string.IsNullOrEmpty(_profile.Name) ? "Профиль" : _profile.Name;
                string userTxt = !string.IsNullOrEmpty(_profile.Username) ? ("@" + _profile.Username) : "";
                string mailTxt = _profile.Email ?? "";

                using (StringFormat sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap, LineAlignment = StringAlignment.Near })
                {
                    int ty = _headerCardRect.Top + (string.IsNullOrEmpty(mailTxt) ? 18 : 11);
                    using (Font fn = new Font("Segoe UI", 10f, FontStyle.Bold))
                    using (SolidBrush nb = new SolidBrush(fg))
                        g.DrawString(nameTxt, fn, nb, new RectangleF(tx, ty, tw, 20), sf);

                    if (!string.IsNullOrEmpty(userTxt))
                    {
                        using (Font fu = new Font("Segoe UI", 8.5f, FontStyle.Bold))
                        using (SolidBrush ub = new SolidBrush(accentText))
                            g.DrawString(userTxt, fu, ub, new RectangleF(tx, ty + 20, tw, 16), sf);
                    }
                    if (!string.IsNullOrEmpty(mailTxt))
                    {
                        int my = string.IsNullOrEmpty(userTxt) ? (ty + 22) : (ty + 37);
                        using (Font fm = new Font("Segoe UI", 8f))
                        using (SolidBrush mb = new SolidBrush(muted))
                            g.DrawString(mailTxt, fm, mb, new RectangleF(tx, my, tw, 16), sf);
                    }
                }
            }

            // Мягкие разделители
            using (Pen dp = new Pen(divCol, 1f))
            {
                for (int i = 0; i < _dividersY.Count; i++)
                    g.DrawLine(dp, 18, _dividersY[i], Width - 18, _dividersY[i]);
            }

            // Пункты меню со скруглённым hover
            using (StringFormat sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap, LineAlignment = StringAlignment.Center })
            using (Font fTitle = new Font("Segoe UI", 9.3f, FontStyle.Regular))
            using (Font fAccTitle = new Font("Segoe UI", 9.1f, FontStyle.Bold))
            using (Font fSub = new Font("Segoe UI", 7.8f))
            {
                for (int i = 0; i < _items.Count; i++)
                {
                    PopItem it = _items[i];
                    bool hover = (i == _hoverIdx);
                    bool isDanger = (it.Kind == "signout");

                    if (hover)
                    {
                        using (GraphicsPath ip = MakeRoundRect(it.Bounds, ItemRadius))
                        using (SolidBrush hbr = new SolidBrush(isDanger ? dangerHoverBg : hoverBg))
                            g.FillPath(hbr, ip);
                    }

                    if (it.Kind == "account")
                    {
                        if (it.AvatarBmp != null)
                        {
                            Rectangle av = new Rectangle(it.Bounds.Left + 10, it.Bounds.Top + (it.Bounds.Height - 30) / 2, 30, 30);
                            g.DrawImage(it.AvatarBmp, av);
                        }
                        int tx = it.Bounds.Left + 48;
                        int tw = it.Bounds.Right - tx - 10;
                        using (SolidBrush tb = new SolidBrush(fg))
                            g.DrawString(it.Title, fAccTitle, tb, new RectangleF(tx, it.Bounds.Top + 6, tw, 19), sf);
                        if (!string.IsNullOrEmpty(it.Sub))
                        {
                            using (SolidBrush sb = new SolidBrush(muted))
                                g.DrawString(it.Sub, fSub, sb, new RectangleF(tx, it.Bounds.Top + 24, tw, 16), sf);
                        }
                        continue;
                    }

                    Color curFg = (isDanger && hover) ? dangerFg : fg;
                    Color curIc = (isDanger && hover) ? dangerFg : (it.Kind == "add" ? accentText : iconFg);
                    int icCx = it.Bounds.Left + 21;
                    int icCy = it.Bounds.Top + it.Bounds.Height / 2;

                    if (it.Kind == "add")
                    {
                        using (SolidBrush cb = new SolidBrush(accentSoft))
                            g.FillEllipse(cb, icCx - 11, icCy - 11, 22, 22);
                    }
                    DrawActionIcon(g, it.Kind, icCx, icCy, curIc);

                    using (SolidBrush tb = new SolidBrush(curFg))
                        g.DrawString(it.Title, fTitle, tb, new RectangleF(it.Bounds.Left + 40, it.Bounds.Top, it.Bounds.Width - 48, it.Bounds.Height), sf);
                }
            }

            // Тонкая сглаженная рамка по скруглённому периметру
            using (GraphicsPath bp = MakeRoundRect(new RectangleF(0.8f, 0.8f, Width - 2.2f, Height - 2.2f), CardRadius))
            using (Pen bpen = new Pen(borderCol, 1.2f))
                g.DrawPath(bpen, bp);
        }

        private static void DrawActionIcon(Graphics g, string kind, int cx, int cy, Color col)
        {
            using (Pen p = new Pen(col, 1.6f))
            {
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                p.LineJoin = LineJoin.Round;

                if (kind == "add")
                {
                    g.DrawLine(p, cx - 4.5f, cy, cx + 4.5f, cy);
                    g.DrawLine(p, cx, cy - 4.5f, cx, cy + 4.5f);
                }
                else if (kind == "google_switch")
                {
                    // Две встречные стрелки переключения
                    g.DrawLine(p, cx - 6, cy - 2.5f, cx + 6, cy - 2.5f);
                    g.DrawLine(p, cx + 3, cy - 5.5f, cx + 6, cy - 2.5f);
                    g.DrawLine(p, cx + 6, cy + 2.5f, cx - 6, cy + 2.5f);
                    g.DrawLine(p, cx - 3, cy + 5.5f, cx - 6, cy + 2.5f);
                }
                else if (kind == "settings")
                {
                    // Минималистичная шестерёнка настроек аккаунта
                    g.DrawEllipse(p, cx - 2.6f, cy - 2.6f, 5.2f, 5.2f);
                    g.DrawEllipse(p, cx - 5.2f, cy - 5.2f, 10.4f, 10.4f);
                    for (int t = 0; t < 8; t++)
                    {
                        double ang = t * Math.PI / 4.0;
                        float x1 = cx + (float)(Math.Cos(ang) * 5.0);
                        float y1 = cy + (float)(Math.Sin(ang) * 5.0);
                        float x2 = cx + (float)(Math.Cos(ang) * 6.9);
                        float y2 = cy + (float)(Math.Sin(ang) * 6.9);
                        g.DrawLine(p, x1, y1, x2, y2);
                    }
                }
                else if (kind == "avatar")
                {
                    // Минималистичная иконка фото / камеры
                    using (GraphicsPath rp = MakeRoundRect(new RectangleF(cx - 6.5f, cy - 4.5f, 13f, 9.5f), 2.5f))
                        g.DrawPath(p, rp);
                    g.DrawLine(p, cx - 2.8f, cy - 4.5f, cx - 1.8f, cy - 6.5f);
                    g.DrawLine(p, cx - 1.8f, cy - 6.5f, cx + 1.8f, cy - 6.5f);
                    g.DrawLine(p, cx + 1.8f, cy - 6.5f, cx + 2.8f, cy - 4.5f);
                    g.DrawEllipse(p, cx - 2.3f, cy - 2.0f, 4.6f, 4.6f);
                }
                else if (kind == "signout")
                {
                    // Выход: скоба двери + стрелка вправо
                    g.DrawLine(p, cx - 1, cy - 6, cx - 5.5f, cy - 6);
                    g.DrawLine(p, cx - 5.5f, cy - 6, cx - 5.5f, cy + 6);
                    g.DrawLine(p, cx - 5.5f, cy + 6, cx - 1, cy + 6);
                    g.DrawLine(p, cx - 2, cy, cx + 6, cy);
                    g.DrawLine(p, cx + 3, cy - 3.2f, cx + 6, cy);
                    g.DrawLine(p, cx + 3, cy + 3.2f, cx + 6, cy);
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _animTimer.Stop();
                _animTimer.Dispose();
                ClearItemBitmaps();
            }
            base.Dispose(disposing);
        }
    }

    internal sealed class AccountSettingsDialog : Form
    {
        public string ResultName { get; private set; }
        public string ResultUsername { get; private set; }
        public bool ResultSoundEnabled { get; private set; }
        public bool DeleteRequested { get; private set; }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWCP_ROUND = 2;

        private const int DlgW = 468;
        private const int DlgH = 482;
        private const float CardRadius = 18f;

        private readonly UserProfile _profile;
        private readonly bool _dark;
        private readonly Color _accent;
        private readonly Action _pickAvatarAction;
        private readonly Action _testSoundAction;
        private readonly long _nextChangeMs;
        private readonly long _loginNextChangeMs;
        private readonly bool _isLoginProfile;

        private readonly bool _nameCanEdit;
        private readonly bool _userCanEdit;
        private Bitmap _avatarBmp;
        private readonly TextBox _nameBox;
        private readonly TextBox _userBox;
        private bool _soundOn;
        private bool _nameFocused;
        private bool _userFocused;
        private string _errorText = "";

        private bool _confirmDeleteMode;
        private string _hoverId = "";
        private string _pressId = "";
        private bool _dragging;
        private Point _dragStartMouse;
        private Point _dragStartForm;

        private Timer _fadeTimer;

        // Цветовая палитра
        private readonly Color _bg;
        private readonly Color _cardBg;
        private readonly Color _cardBorder;
        private readonly Color _inputBg;
        private readonly Color _inputBorder;
        private readonly Color _fg;
        private readonly Color _muted;
        private readonly Color _secBtnBg;
        private readonly Color _secBtnHover;
        private readonly Color _divider;

        // Геометрия интерактивных элементов
        private readonly Rectangle _closeRect = new Rectangle(422, 12, 32, 32);
        private readonly Rectangle _heroRect = new Rectangle(20, 56, 428, 102);
        private readonly Rectangle _avatarRect = new Rectangle(36, 71, 72, 72);
        private readonly Rectangle _photoBtnRect = new Rectangle(340, 90, 90, 34);
        private readonly Rectangle _fieldsCardRect = new Rectangle(20, 174, 428, 198);
        private readonly Rectangle _nameInputRect = new Rectangle(38, 212, 392, 38);
        private readonly Rectangle _userInputRect = new Rectangle(38, 312, 392, 38);
        private readonly Rectangle _errRect = new Rectangle(20, 384, 428, 26);
        private readonly Rectangle _delBtnRect = new Rectangle(20, 430, 146, 36);
        private readonly Rectangle _cancelBtnRect = new Rectangle(242, 430, 92, 36);
        private readonly Rectangle _saveBtnRect = new Rectangle(342, 430, 106, 36);

        // Геометрия оверлея подтверждения удаления
        private readonly Rectangle _cfCardRect = new Rectangle(40, 129, 388, 224);
        private readonly Rectangle _cfCancelRect = new Rectangle(64, 299, 162, 36);
        private readonly Rectangle _cfDeleteRect = new Rectangle(242, 299, 162, 36);

        public AccountSettingsDialog(UserProfile profile, bool soundEnabled, bool dark, Color accent, Action pickAvatarAction, Action testSoundAction)
        {
            _profile = profile;
            _dark = dark;
            _accent = accent;
            _pickAvatarAction = pickAvatarAction;
            _testSoundAction = testSoundAction;
            _soundOn = soundEnabled;
            _nextChangeMs = AuthService.GetUsernameNextChangeMs(profile);
            _loginNextChangeMs = AuthService.GetLoginNextChangeMs(profile);
            _isLoginProfile = string.Equals(profile.Provider, "terralume", StringComparison.OrdinalIgnoreCase)
                || string.Equals(profile.Provider, "google", StringComparison.OrdinalIgnoreCase)
                || !string.IsNullOrEmpty(profile.Login);

            _bg = dark ? Color.FromArgb(20, 21, 27) : Color.FromArgb(245, 247, 251);
            _cardBg = dark ? Color.FromArgb(29, 31, 39) : Color.White;
            _cardBorder = dark ? Color.FromArgb(46, 49, 62) : Color.FromArgb(224, 230, 240);
            _inputBg = dark ? Color.FromArgb(17, 18, 24) : Color.FromArgb(244, 246, 251);
            _inputBorder = dark ? Color.FromArgb(52, 56, 72) : Color.FromArgb(212, 219, 232);
            _fg = dark ? Color.FromArgb(242, 244, 250) : Color.FromArgb(18, 22, 32);
            _muted = dark ? Color.FromArgb(148, 156, 174) : Color.FromArgb(100, 112, 132);
            _secBtnBg = dark ? Color.FromArgb(40, 43, 55) : Color.FromArgb(232, 237, 245);
            _secBtnHover = dark ? Color.FromArgb(54, 58, 74) : Color.FromArgb(218, 225, 238);
            _divider = dark ? Color.FromArgb(42, 45, 58) : Color.FromArgb(226, 232, 242);

            Text = "Настройки аккаунта — TerraLume";
            FormBorderStyle = FormBorderStyle.None;
            AutoScaleMode = AutoScaleMode.None;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(DlgW, DlgH);
            BackColor = _bg;
            ForeColor = _fg;
            DoubleBuffered = true;
            KeyPreview = true;
            Opacity = 0.0;

            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);

            _avatarBmp = AuthService.LoadAvatarBitmap(profile, 72, accent);

            // Поле имени / логина (без рамок, внутри скруглённого контейнера)
            _nameBox = new TextBox();
            _nameBox.BorderStyle = BorderStyle.None;
            _nameBox.BackColor = _inputBg;
            _nameBox.ForeColor = _fg;
            _nameBox.Font = new Font("Segoe UI", 10.5f);
            _nameBox.Location = new Point(_nameInputRect.X + 12, _nameInputRect.Y + 9);
            _nameBox.Width = _nameInputRect.Width - 24;
            _nameBox.MaxLength = _isLoginProfile ? 10 : 48;
            _nameBox.Text = (_isLoginProfile && !string.IsNullOrEmpty(profile.Login)) ? profile.Login : (profile.Name ?? "");
            _nameCanEdit = !_isLoginProfile || (_loginNextChangeMs <= 0);
            _nameBox.ReadOnly = !_nameCanEdit;
            _nameBox.TabStop = _nameCanEdit;
            if (!_nameCanEdit)
            {
                _nameBox.BackColor = dark ? Color.FromArgb(24, 25, 32) : Color.FromArgb(236, 239, 245);
                _nameBox.ForeColor = _muted;
                _nameBox.Cursor = Cursors.Default;
            }
            _nameBox.GotFocus += delegate { if (_nameCanEdit) { _nameFocused = true; Invalidate(_fieldsCardRect); } };
            _nameBox.LostFocus += delegate { _nameFocused = false; Invalidate(_fieldsCardRect); };
            _nameBox.TextChanged += delegate { if (_errorText.Length > 0) { _errorText = ""; Invalidate(_errRect); } };
            Controls.Add(_nameBox);

            // Поле юзернейма (после префикса @)
            _userBox = new TextBox();
            _userBox.BorderStyle = BorderStyle.None;
            _userBox.BackColor = _inputBg;
            _userBox.ForeColor = _fg;
            _userBox.Font = new Font("Segoe UI", 10.5f);
            _userBox.Location = new Point(_userInputRect.X + 34, _userInputRect.Y + 9);
            _userBox.Width = _userInputRect.Width - 46;
            _userBox.MaxLength = 24;
            _userBox.Text = profile.Username ?? "";
            _userCanEdit = (_nextChangeMs <= 0);
            _userBox.ReadOnly = !_userCanEdit;
            _userBox.TabStop = _userCanEdit;
            if (!_userCanEdit)
            {
                _userBox.BackColor = dark ? Color.FromArgb(24, 25, 32) : Color.FromArgb(236, 239, 245);
                _userBox.ForeColor = _muted;
                _userBox.Cursor = Cursors.Default;
            }
            _userBox.GotFocus += delegate { if (_userCanEdit) { _userFocused = true; Invalidate(_fieldsCardRect); } };
            _userBox.LostFocus += delegate { _userFocused = false; Invalidate(_fieldsCardRect); };
            _userBox.TextChanged += delegate { if (_errorText.Length > 0) { _errorText = ""; Invalidate(_errRect); } };
            Controls.Add(_userBox);

            _fadeTimer = new Timer();
            _fadeTimer.Interval = 12;
            _fadeTimer.Tick += delegate
            {
                double next = Opacity + 0.14;
                if (next >= 1.0)
                {
                    Opacity = 1.0;
                    _fadeTimer.Stop();
                }
                else
                {
                    Opacity = next;
                }
            };
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= 0x00020000; // CS_DROPSHADOW
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                int pref = DWMWCP_ROUND;
                DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
            }
            catch { }
            using (GraphicsPath rp = MakeRoundRect(new RectangleF(0, 0, Width, Height), CardRadius))
                Region = new Region(rp);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            _fadeTimer.Start();
            if (_nameCanEdit)
            {
                _nameBox.Focus();
                _nameBox.SelectionStart = _nameBox.Text.Length;
            }
            else if (_userCanEdit)
            {
                _userBox.Focus();
                _userBox.SelectionStart = _userBox.Text.Length;
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                if (_confirmDeleteMode)
                {
                    SetConfirmDeleteMode(false);
                }
                else
                {
                    DialogResult = DialogResult.Cancel;
                    Close();
                }
                return;
            }
            if (e.KeyCode == Keys.Enter && !_confirmDeleteMode)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                TrySave();
                return;
            }
            base.OnKeyDown(e);
        }

        private void SetConfirmDeleteMode(bool on)
        {
            _confirmDeleteMode = on;
            _hoverId = "";
            _pressId = "";
            _nameBox.Visible = !on;
            _userBox.Visible = !on;
            Invalidate();
        }

        private string HitTestId(Point pt)
        {
            if (_confirmDeleteMode)
            {
                if (_cfCancelRect.Contains(pt)) return "cf_cancel";
                if (_cfDeleteRect.Contains(pt)) return "cf_delete";
                if (_closeRect.Contains(pt)) return "close";
                return "";
            }
            if (_closeRect.Contains(pt)) return "close";
            if (_avatarRect.Contains(pt) || _photoBtnRect.Contains(pt)) return "photo";
            if (_delBtnRect.Contains(pt)) return "delete";
            if (_cancelBtnRect.Contains(pt)) return "cancel";
            if (_saveBtnRect.Contains(pt)) return "save";
            return "";
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            string hit = HitTestId(e.Location);
            if (!string.IsNullOrEmpty(hit))
            {
                _pressId = hit;
                Invalidate();
                return;
            }
            if (!_confirmDeleteMode && _nameInputRect.Contains(e.Location) && _nameCanEdit)
            {
                _nameBox.Focus();
                return;
            }
            if (!_confirmDeleteMode && _userInputRect.Contains(e.Location) && _userCanEdit)
            {
                _userBox.Focus();
                return;
            }
            if (e.Y <= 54)
            {
                _dragging = true;
                _dragStartMouse = Cursor.Position;
                _dragStartForm = Location;
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragging)
            {
                Point cur = Cursor.Position;
                Location = new Point(_dragStartForm.X + (cur.X - _dragStartMouse.X), _dragStartForm.Y + (cur.Y - _dragStartMouse.Y));
                return;
            }
            string hit = HitTestId(e.Location);
            if (hit != _hoverId)
            {
                _hoverId = hit;
                Cursor = string.IsNullOrEmpty(hit) ? Cursors.Default : Cursors.Hand;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_dragging)
            {
                _dragging = false;
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            string hit = HitTestId(e.Location);
            string pressed = _pressId;
            _pressId = "";
            Invalidate();
            if (string.IsNullOrEmpty(hit) || hit != pressed) return;

            if (hit == "close")
            {
                if (_confirmDeleteMode) SetConfirmDeleteMode(false);
                else { DialogResult = DialogResult.Cancel; Close(); }
            }
            else if (hit == "cancel")
            {
                DialogResult = DialogResult.Cancel;
                Close();
            }
            else if (hit == "photo")
            {
                if (_pickAvatarAction != null)
                {
                    _pickAvatarAction();
                    Bitmap old = _avatarBmp;
                    _avatarBmp = AuthService.LoadAvatarBitmap(_profile, 72, _accent);
                    if (old != null) old.Dispose();
                    Invalidate(_heroRect);
                }
            }
            else if (hit == "save")
            {
                TrySave();
            }
            else if (hit == "delete")
            {
                SetConfirmDeleteMode(true);
            }
            else if (hit == "cf_cancel")
            {
                SetConfirmDeleteMode(false);
            }
            else if (hit == "cf_delete")
            {
                DeleteRequested = true;
                DialogResult = DialogResult.OK;
                Close();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (!_dragging && _hoverId.Length > 0)
            {
                _hoverId = "";
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        private void TrySave()
        {
            string name = (_nameBox.Text ?? "").Trim();
            if (name.Length == 0)
            {
                _errorText = _isLoginProfile ? "Введите логин." : "Введите имя профиля.";
                Invalidate(_errRect);
                return;
            }
            if (_isLoginProfile && _nameCanEdit && !AuthService.IsValidLogin(name))
            {
                _errorText = "Логин: 3–10 символов (латиница, цифры, точка или _).";
                Invalidate(_errRect);
                return;
            }
            string rawU = _userBox.Text ?? "";
            string cleanU = AuthService.NormalizeUsername(rawU);
            if (_userCanEdit && !string.IsNullOrEmpty(cleanU) && !AuthService.IsValidUsername(cleanU))
            {
                _errorText = "Юзернейм: 3–24 символа (латиница, цифры, точка или _).";
                Invalidate(_errRect);
                return;
            }
            string effLogin = (_isLoginProfile && _nameCanEdit) ? AuthService.NormalizeUsername(name) : AuthService.NormalizeUsername(_profile.Login ?? "");
            string effUser = _userCanEdit ? cleanU : AuthService.NormalizeUsername(_profile.Username ?? "");
            if (!string.IsNullOrEmpty(effLogin) && !string.IsNullOrEmpty(effUser) && string.Equals(effLogin, effUser, StringComparison.OrdinalIgnoreCase))
            {
                _errorText = "Юзернейм не может совпадать с логином.";
                Invalidate(_errRect);
                return;
            }
            ResultName = _nameCanEdit ? name : (_profile.Name ?? "");
            ResultUsername = _userCanEdit ? cleanU : (_profile.Username ?? "");
            ResultSoundEnabled = _soundOn;
            DialogResult = DialogResult.OK;
            Close();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;

            g.Clear(_bg);

            // Мягкое акцентное свечение в верхнем левом углу
            using (GraphicsPath glowPath = new GraphicsPath())
            {
                glowPath.AddEllipse(-90, -80, 340, 240);
                using (PathGradientBrush pgb = new PathGradientBrush(glowPath))
                {
                    pgb.CenterColor = Color.FromArgb(_dark ? 42 : 24, _accent);
                    pgb.SurroundColors = new Color[] { Color.Transparent };
                    g.FillPath(pgb, glowPath);
                }
            }

            // 1. Заголовок окна
            using (SolidBrush accDot = new SolidBrush(_accent))
                g.FillEllipse(accDot, 22, 23, 8, 8);
            using (Font tf = new Font("Segoe UI", 12.2f, FontStyle.Bold))
            using (SolidBrush tb = new SolidBrush(_fg))
                g.DrawString("Настройки аккаунта", tf, tb, 38, 15);

            // Кнопка закрытия ×
            if (_hoverId == "close")
            {
                using (SolidBrush cb = new SolidBrush(_dark ? Color.FromArgb(72, 239, 68, 68) : Color.FromArgb(40, 239, 68, 68)))
                    g.FillEllipse(cb, _closeRect);
            }
            Color xCol = (_hoverId == "close") ? Color.FromArgb(248, 113, 113) : _muted;
            using (Pen xp = new Pen(xCol, 1.8f))
            {
                xp.StartCap = LineCap.Round;
                xp.EndCap = LineCap.Round;
                int cx = _closeRect.X + _closeRect.Width / 2;
                int cy = _closeRect.Y + _closeRect.Height / 2;
                g.DrawLine(xp, cx - 5, cy - 5, cx + 5, cy + 5);
                g.DrawLine(xp, cx + 5, cy - 5, cx - 5, cy + 5);
            }

            // 2. Карточка профиля (Hero)
            using (GraphicsPath hp = MakeRoundRect(_heroRect, 16f))
            {
                Color c1 = _dark ? Mix(_cardBg, _accent, 0.14f) : Mix(Color.White, _accent, 0.08f);
                using (LinearGradientBrush hbr = new LinearGradientBrush(_heroRect, c1, _cardBg, LinearGradientMode.Horizontal))
                    g.FillPath(hbr, hp);
                using (Pen hpen = new Pen(_cardBorder, 1f))
                    g.DrawPath(hpen, hp);
            }

            // Аватар с акцентным кольцом
            Rectangle ringRect = new Rectangle(_avatarRect.X - 3, _avatarRect.Y - 3, _avatarRect.Width + 6, _avatarRect.Height + 6);
            using (Pen rp = new Pen(_accent, 2.2f))
                g.DrawEllipse(rp, ringRect);
            if (_avatarBmp != null)
                g.DrawImage(_avatarBmp, _avatarRect);
            if (_hoverId == "photo" && _avatarRect.Contains(PointToClient(Cursor.Position)))
            {
                using (SolidBrush ov = new SolidBrush(Color.FromArgb(120, 0, 0, 0)))
                    g.FillEllipse(ov, _avatarRect);
            }
            // Мини-значок камеры в углу аватара
            Rectangle camBadge = new Rectangle(_avatarRect.Right - 22, _avatarRect.Bottom - 22, 23, 23);
            using (SolidBrush cbb = new SolidBrush(_accent))
                g.FillEllipse(cbb, camBadge);
            using (Pen cbp = new Pen(_cardBg, 2f))
                g.DrawEllipse(cbp, camBadge);
            using (Pen icp = new Pen(Color.White, 1.4f))
            {
                icp.LineJoin = LineJoin.Round;
                float camX = camBadge.X + 5.5f;
                float camY = camBadge.Y + 7.5f;
                using (GraphicsPath crp = MakeRoundRect(new RectangleF(camX, camY, 12f, 8.5f), 2f))
                    g.DrawPath(icp, crp);
                g.DrawEllipse(icp, camX + 4f, camY + 2.2f, 4f, 4f);
            }

            // Имя, почта, бейдж провайдера
            string displayName = (_isLoginProfile && !string.IsNullOrEmpty(_profile.Login)) ? _profile.Login : (_profile.Name ?? "TerraLume");
            string mail = string.IsNullOrEmpty(_profile.Email) ? "Без привязанной почты" : _profile.Email;
            bool isGoogle = string.Equals(_profile.Provider, "google", StringComparison.OrdinalIgnoreCase);
            string provText = isGoogle ? "Google аккаунт" : "TerraLume ID";

            using (Font nf = new Font("Segoe UI", 12.5f, FontStyle.Bold))
            using (SolidBrush nb = new SolidBrush(_fg))
            using (StringFormat sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                g.DrawString(displayName, nf, nb, new RectangleF(124, 71, 208, 26), sf);

            using (Font mf = new Font("Segoe UI", 8.8f))
            using (SolidBrush mb = new SolidBrush(_muted))
            using (StringFormat sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                g.DrawString(mail, mf, mb, new RectangleF(124, 97, 208, 19), sf);

            using (Font bf = new Font("Segoe UI", 7.8f, FontStyle.Bold))
            {
                SizeF bsz = g.MeasureString(provText, bf);
                RectangleF pill = new RectangleF(124, 122, bsz.Width + 16, 20);
                using (GraphicsPath pp = MakeRoundRect(pill, 10f))
                using (SolidBrush pb = new SolidBrush(Color.FromArgb(_dark ? 52 : 28, _accent)))
                using (Pen ppen = new Pen(Color.FromArgb(_dark ? 90 : 60, _accent), 1f))
                {
                    g.FillPath(pb, pp);
                    g.DrawPath(ppen, pp);
                }
                using (SolidBrush ptb = new SolidBrush(_dark ? Mix(_accent, Color.White, 0.45f) : _accent))
                using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString(provText, bf, ptb, pill, sf);
            }

            // Кнопка "Фото"
            DrawPillButton(g, _photoBtnRect, "Фото", _hoverId == "photo", _pressId == "photo", _secBtnBg, _secBtnHover, _fg, Color.Transparent, 10f, 9f, false);

            // 3. Карточка полей (Логин + Юзернейм)
            using (GraphicsPath fp = MakeRoundRect(_fieldsCardRect, 15f))
            using (SolidBrush fbr = new SolidBrush(_cardBg))
            using (Pen fpen = new Pen(_cardBorder, 1f))
            {
                g.FillPath(fbr, fp);
                g.DrawPath(fpen, fp);
            }

            // Поле 1: Логин
            using (Font lf = new Font("Segoe UI", 8.8f, FontStyle.Bold))
            using (SolidBrush lb = new SolidBrush(_fg))
                g.DrawString(_isLoginProfile ? "Имя профиля (логин)" : "Имя профиля", lf, lb, 38, 188);

            if (_isLoginProfile && _loginNextChangeMs > 0)
                DrawCooldownBadge(g, "Через " + AuthService.FormatCooldownRemaining(_loginNextChangeMs), 430, 186);

            DrawInputShell(g, _nameInputRect, _nameFocused, _nameCanEdit);
            string nameHint = _isLoginProfile
                ? (_loginNextChangeMs > 0
                    ? ("Доступно после " + AuthService.FormatNextChangeDateLocal(_loginNextChangeMs))
                    : "Латиница, цифры, точка или _ (3–10 симв.). Раз в 7 дней.")
                : "Отображается в браузере и профиле.";
            using (Font hf = new Font("Segoe UI", 7.8f))
            using (SolidBrush hb = new SolidBrush(_muted))
                g.DrawString(nameHint, hf, hb, 38, 254);

            // Разделитель внутри карточки
            using (Pen dp = new Pen(_divider, 1f))
                g.DrawLine(dp, 38, 276, 430, 276);

            // Поле 2: Юзернейм
            using (Font lf = new Font("Segoe UI", 8.8f, FontStyle.Bold))
            using (SolidBrush lb = new SolidBrush(_fg))
                g.DrawString("Юзернейм", lf, lb, 38, 288);
            using (Font sf2 = new Font("Segoe UI", 8.2f))
            using (SolidBrush sb2 = new SolidBrush(_muted))
                g.DrawString("для чатов и приветствия", sf2, sb2, 108, 289);

            if (_nextChangeMs > 0)
                DrawCooldownBadge(g, "Через " + AuthService.FormatCooldownRemaining(_nextChangeMs), 430, 286);

            DrawInputShell(g, _userInputRect, _userFocused, _userCanEdit);
            // Префикс @ внутри поля юзернейма
            Rectangle atBadge = new Rectangle(_userInputRect.X + 4, _userInputRect.Y + 4, 26, _userInputRect.Height - 8);
            using (GraphicsPath ap = MakeRoundRect(atBadge, 7f))
            using (SolidBrush ab = new SolidBrush(Color.FromArgb(_dark ? 42 : 24, _accent)))
                g.FillPath(ab, ap);
            using (Font af = new Font("Segoe UI", 10.5f, FontStyle.Bold))
            using (SolidBrush atb = new SolidBrush(_accent))
            using (StringFormat asf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString("@", af, atb, atBadge, asf);

            string userHint = _nextChangeMs > 0
                ? ("Доступно после " + AuthService.FormatNextChangeDateLocal(_nextChangeMs))
                : "Латиница, цифры, точка или _ (3–24 симв.). Раз в 7 дней.";
            using (Font hf = new Font("Segoe UI", 7.8f))
            using (SolidBrush hb = new SolidBrush(_muted))
                g.DrawString(userHint, hf, hb, 38, 354);

            // 4. Ошибка (только если есть)
            if (!string.IsNullOrEmpty(_errorText))
            {
                using (GraphicsPath ep = MakeRoundRect(_errRect, 8f))
                using (SolidBrush eb = new SolidBrush(_dark ? Color.FromArgb(62, 239, 68, 68) : Color.FromArgb(30, 220, 38, 38)))
                using (Pen epen = new Pen(Color.FromArgb(130, 239, 68, 68), 1f))
                {
                    g.FillPath(eb, ep);
                    g.DrawPath(epen, ep);
                }
                using (Font ef = new Font("Segoe UI", 8.2f, FontStyle.Bold))
                using (SolidBrush etb = new SolidBrush(_dark ? Color.FromArgb(254, 202, 202) : Color.FromArgb(185, 28, 28)))
                using (StringFormat esf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter })
                    g.DrawString(_errorText, ef, etb, _errRect, esf);
            }

            // 5. Нижняя панель кнопок
            using (Pen fdp = new Pen(_divider, 1f))
                g.DrawLine(fdp, 20, 418, DlgW - 20, 418);

            Color delBg = _dark ? Color.FromArgb(48, 239, 68, 68) : Color.FromArgb(254, 226, 226);
            Color delHover = _dark ? Color.FromArgb(76, 239, 68, 68) : Color.FromArgb(254, 202, 202);
            Color delFg = _dark ? Color.FromArgb(252, 165, 165) : Color.FromArgb(185, 28, 28);
            DrawPillButton(g, _delBtnRect, "Удалить аккаунт", _hoverId == "delete", _pressId == "delete", delBg, delHover, delFg, Color.FromArgb(120, 239, 68, 68), 10f, 8.8f, true);

            DrawPillButton(g, _cancelBtnRect, "Отмена", _hoverId == "cancel", _pressId == "cancel", _secBtnBg, _secBtnHover, _fg, Color.Transparent, 10f, 9f, false);

            Color saveHover = Mix(_accent, Color.White, 0.14f);
            DrawPillButton(g, _saveBtnRect, "Сохранить", _hoverId == "save", _pressId == "save", _accent, saveHover, Color.White, Color.Transparent, 10f, 9.2f, true);

            // 7. Оверлей подтверждения удаления
            if (_confirmDeleteMode)
                DrawDeleteConfirmOverlay(g);

            // Внешняя тонкая рамка окна
            using (GraphicsPath bp = MakeRoundRect(new RectangleF(0.6f, 0.6f, Width - 1.8f, Height - 1.8f), CardRadius))
            using (Pen bpen = new Pen(_dark ? Color.FromArgb(62, 66, 84) : Color.FromArgb(208, 215, 228), 1.1f))
                g.DrawPath(bpen, bp);
        }

        private void DrawDeleteConfirmOverlay(Graphics g)
        {
            using (GraphicsPath bgp = MakeRoundRect(new RectangleF(0, 0, Width, Height), CardRadius))
            using (SolidBrush ov = new SolidBrush(Color.FromArgb(_dark ? 185 : 135, 10, 11, 16)))
                g.FillPath(ov, bgp);

            using (GraphicsPath cp = MakeRoundRect(_cfCardRect, 16f))
            using (SolidBrush cb = new SolidBrush(_cardBg))
            using (Pen cpen = new Pen(Color.FromArgb(120, 239, 68, 68), 1.2f))
            {
                g.FillPath(cb, cp);
                g.DrawPath(cpen, cp);
            }

            Rectangle warnCircle = new Rectangle(_cfCardRect.X + (_cfCardRect.Width - 46) / 2, _cfCardRect.Y + 20, 46, 46);
            using (SolidBrush wcb = new SolidBrush(Color.FromArgb(_dark ? 54 : 30, 239, 68, 68)))
                g.FillEllipse(wcb, warnCircle);
            using (Font wf = new Font("Segoe UI", 18f, FontStyle.Bold))
            using (SolidBrush wb = new SolidBrush(Color.FromArgb(248, 113, 113)))
            using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString("!", wf, wb, warnCircle, sf);

            string label = !string.IsNullOrEmpty(_profile.Email) ? _profile.Email : (_profile.Name ?? "аккаунт");
            using (Font tf = new Font("Segoe UI", 12.2f, FontStyle.Bold))
            using (SolidBrush tb = new SolidBrush(_fg))
            using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center })
                g.DrawString("Удалить аккаунт?", tf, tb, new RectangleF(_cfCardRect.X + 20, _cfCardRect.Y + 74, _cfCardRect.Width - 40, 26), sf);

            using (Font df = new Font("Segoe UI", 8.8f))
            using (SolidBrush db = new SolidBrush(_muted))
            using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center })
                g.DrawString("«" + label + "»\nбудет удалён с этого устройства.\nЭто действие нельзя отменить.", df, db, new RectangleF(_cfCardRect.X + 20, _cfCardRect.Y + 104, _cfCardRect.Width - 40, 56), sf);

            DrawPillButton(g, _cfCancelRect, "Отмена", _hoverId == "cf_cancel", _pressId == "cf_cancel", _secBtnBg, _secBtnHover, _fg, Color.Transparent, 10f, 9.2f, false);
            DrawPillButton(g, _cfDeleteRect, "Удалить", _hoverId == "cf_delete", _pressId == "cf_delete", Color.FromArgb(220, 38, 38), Color.FromArgb(239, 68, 68), Color.White, Color.Transparent, 10f, 9.2f, true);
        }

        private void DrawInputShell(Graphics g, Rectangle r, bool focused, bool enabled)
        {
            using (GraphicsPath ip = MakeRoundRect(r, 10f))
            {
                using (SolidBrush ib = new SolidBrush(enabled ? _inputBg : (_dark ? Color.FromArgb(24, 25, 32) : Color.FromArgb(236, 239, 245))))
                    g.FillPath(ib, ip);
                Color bc = focused ? _accent : _inputBorder;
                float bw = focused ? 1.6f : 1f;
                using (Pen ipen = new Pen(bc, bw))
                    g.DrawPath(ipen, ip);
            }
        }

        private void DrawCooldownBadge(Graphics g, string text, int rightX, int topY)
        {
            using (Font cf = new Font("Segoe UI", 7.4f, FontStyle.Bold))
            {
                SizeF sz = g.MeasureString(text, cf);
                RectangleF rect = new RectangleF(rightX - sz.Width - 14, topY, sz.Width + 14, 18);
                using (GraphicsPath cp = MakeRoundRect(rect, 9f))
                using (SolidBrush cb = new SolidBrush(_dark ? Color.FromArgb(46, 245, 158, 11) : Color.FromArgb(30, 217, 119, 6)))
                    g.FillPath(cb, cp);
                using (SolidBrush ctb = new SolidBrush(_dark ? Color.FromArgb(252, 211, 77) : Color.FromArgb(180, 83, 9)))
                using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString(text, cf, ctb, rect, sf);
            }
        }

        private static void DrawPillButton(Graphics g, Rectangle r, string text, bool hover, bool pressed, Color bg, Color bgHover, Color fg, Color border, float radius, float fontSize, bool bold)
        {
            Rectangle rr = pressed ? new Rectangle(r.X, r.Y + 1, r.Width, r.Height) : r;
            using (GraphicsPath bp = MakeRoundRect(rr, radius))
            {
                using (SolidBrush br = new SolidBrush(hover ? bgHover : bg))
                    g.FillPath(br, bp);
                if (border.A > 0)
                {
                    using (Pen pen = new Pen(border, 1f))
                        g.DrawPath(pen, bp);
                }
            }
            using (Font f = new Font("Segoe UI", fontSize, bold ? FontStyle.Bold : FontStyle.Regular))
            using (SolidBrush tb = new SolidBrush(fg))
            using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(text, f, tb, rr, sf);
        }

        private static Color Mix(Color a, Color b, float t)
        {
            if (t < 0f) t = 0f;
            if (t > 1f) t = 1f;
            return Color.FromArgb(
                a.A + (int)((b.A - a.A) * t),
                a.R + (int)((b.R - a.R) * t),
                a.G + (int)((b.G - a.G) * t),
                a.B + (int)((b.B - a.B) * t));
        }

        private static GraphicsPath MakeRoundRect(RectangleF r, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float d = radius * 2f;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_fadeTimer != null) { _fadeTimer.Stop(); _fadeTimer.Dispose(); _fadeTimer = null; }
                if (_avatarBmp != null) { _avatarBmp.Dispose(); _avatarBmp = null; }
            }
            base.Dispose(disposing);
        }
    }
}
