using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.Win32;

namespace PCoreBinder
{
    public class MainWindow : Window, IDisposable
    {
        private readonly CpuTopologyService _topology;
        private readonly AntiCheatGuard _guard;
        private readonly AppConfig _config;
        private readonly ProcessMonitorService _monitor;
        private readonly string _configPath;
        private readonly bool _isAdmin;
        private readonly bool _isDemoMode;

        private Border _rootFrame;
        private Border _windowOutline;
        private Button _minCaptionBtn;
        private Button _maxCaptionBtn;
        private Button _closeCaptionBtn;
        private bool _dwmRoundCornersApplied;
        private Border[] _navItems;
        private Grid[] _pages;
        private int _currentTab;

        // 动态刷新控件引用
        private TextBlock _sidebarStatsTb;
        private TextBlock _statBoundGamesTb;
        private TextBlock _statDemotedBgTb;
        private TextBlock _statShieldTb;
        private CheckBox _autoMonitorToggle;
        private TextBlock _monitorSummary;
        private StackPanel _presetsPanel;
        private StackPanel _runningPanel;
        private TextBox _runningSearchBox;
        private CheckBox _showAllProcsCheck;
        private TextBlock _runningCountTb;
        private StackPanel _bgRulesPanel;
        private TextBox _bgAddNameBox;
        private StackPanel _logPanel;
        private Button _fgCountdownBtn;
        private DispatcherTimer _fgCountdownTimer;
        private int _fgCountdownLeft;
        private Button[] _delayButtons;
        private int _logRefreshPending;
        private int _stateRefreshPending;
        private bool _loadFailureShown;

        private volatile bool _forceExit;
        private bool _disposed;
        private TrayService _tray;

        public bool ForceExit
        {
            get { return _forceExit; }
            set { _forceExit = value; }
        }

        public MainWindow(
            CpuTopologyService topology,
            AntiCheatGuard guard,
            AppConfig config,
            ProcessMonitorService monitor,
            string configPath,
            bool isAdmin,
            bool isDemoMode)
        {
            _topology = topology;
            _guard = guard;
            _config = config;
            _monitor = monitor;
            _configPath = configPath;
            _isAdmin = isAdmin;
            _isDemoMode = isDemoMode;

            InitializeWindowShell();
            BuildLayout();
            UpdateWindowChromeState();

            if (!_isDemoMode)
            {
                _monitor.LogAdded += OnMonitorLogAdded;
                _monitor.StateUpdated += OnMonitorStateUpdated;
                _monitor.SilentOrBalloonNotify += OnMonitorNotify;
                _tray = new TrayService(_config.AutoMonitorEnabled);
                _tray.HoverSnapshotProvider = BuildTrayHoverSnapshot;
                _tray.ShowRequested += ShowFromTray;
                _tray.ToggleAutoMonitorRequested += delegate
                {
                    // 共用 Checked / Unchecked 路径，避免保存、刷新和写日志两遍。
                    _autoMonitorToggle.IsChecked = !_config.AutoMonitorEnabled;
                };
                _tray.BindForegroundRequested += StartForegroundBindCountdown;
                _tray.DemoteBackgroundRequested += delegate
                {
                    _monitor.DemoteBackgroundToECores(false);
                };
                _tray.RestoreAllRequested += delegate
                {
                    _monitor.RestoreAllTrackedProcesses();
                };
                _tray.ExitRequested += ExitCompletely;
            }

            RefreshAllViews();
            if (!_isDemoMode)
            {
                _monitor.RunMonitorCycle();
                _monitor.StartTimer();
            }
        }

        private void InitializeWindowShell()
        {
            Title = "PCoreBinder - 游戏大核自动绑定助手";
            Width = 1040;
            Height = 700;
            MinWidth = 920;
            MinHeight = 610;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            Background = Brushes.Transparent;
            FontFamily = WinUiControls.MainFont;
            Foreground = WinUiControls.TextPrimary;

            // 应用全局细滚动条样式
            Resources.Add(typeof(ScrollBar), WinUiControls.CreateSlimScrollBarStyle());

            string icoPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "assets", "app.ico");
            if (File.Exists(icoPath))
            {
                try
                {
                    Icon = BitmapFrame.Create(new Uri(icoPath, UriKind.Absolute));
                }
                catch
                {
                }
            }

            WindowChrome chrome = new WindowChrome();
            chrome.CaptionHeight = 36;
            chrome.GlassFrameThickness = new Thickness(-1);
            chrome.CornerRadius = new CornerRadius(8);
            chrome.ResizeBorderThickness = new Thickness(6);
            chrome.UseAeroCaptionButtons = false;
            WindowChrome.SetWindowChrome(this, chrome);
            StateChanged += delegate { UpdateWindowChromeState(); };
            DpiChanged += delegate { UpdateWindowChromeState(); };
            Activated += delegate { UpdateWindowChromeState(); };
            Deactivated += delegate { UpdateWindowChromeState(); };
            SizeChanged += delegate { if (WindowState == WindowState.Maximized) UpdateWindowChromeState(); };
            LocationChanged += delegate { if (WindowState == WindowState.Maximized) UpdateWindowChromeState(); };
            PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.System && e.SystemKey == Key.F4)
                {
                    e.Handled = true;
                    Close();
                }
            };
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            HwndSource source = HwndSource.FromHwnd(hwnd);
            if (source != null)
            {
                source.AddHook(WndProc);
                if (source.CompositionTarget != null) source.CompositionTarget.BackgroundColor = Colors.Transparent;
            }

            long style = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_STYLE).ToInt64();
            if ((style & NativeMethods.WS_SYSMENU) != 0)
            {
                NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_STYLE, new IntPtr(style & ~NativeMethods.WS_SYSMENU));
                NativeMethods.SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
                    NativeMethods.SWP_FRAMECHANGED | NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE |
                    NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
            }

            try
            {
                int dark = 0;
                NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));

                int round = NativeMethods.DWMWCP_ROUND;
                _dwmRoundCornersApplied = NativeMethods.DwmSetWindowAttribute(hwnd,
                    NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int)) == 0;

                int mica = NativeMethods.DWMSBT_MAINWINDOW;
                int hr = NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_SYSTEMBACKDROP_TYPE, ref mica, sizeof(int));
                if (hr != 0 && _rootFrame != null)
                {
                    _rootFrame.Background = WinUiControls.BgFallback;
                }
            }
            catch
            {
                if (_rootFrame != null)
                {
                    _rootFrame.Background = WinUiControls.BgFallback;
                }
            }
            UpdateWindowChromeState();
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg != NativeMethods.WM_NCHITTEST || hwnd == IntPtr.Zero || !IsVisible ||
                WindowState == WindowState.Minimized || ActualWidth <= 0 || ActualHeight <= 0)
                return IntPtr.Zero;

            HwndSource source = PresentationSource.FromVisual(this) as HwndSource;
            if (source == null || source.IsDisposed || source.CompositionTarget == null) return IntPtr.Zero;

            // 副屏可以位于主屏左侧或上方。只让按钮矩形覆盖六像素的缩放热区。
            Point screen = new Point((short)(lParam.ToInt64() & 0xFFFF),
                (short)((lParam.ToInt64() >> 16) & 0xFFFF));
            Point point = PointFromScreen(screen);
            if (IsOverCaptionButton(_minCaptionBtn, point) || IsOverCaptionButton(_maxCaptionBtn, point) ||
                IsOverCaptionButton(_closeCaptionBtn, point))
            {
                handled = true;
                return new IntPtr(NativeMethods.HTCLIENT);
            }
            return IntPtr.Zero;
        }

        private bool IsOverCaptionButton(Button button, Point point)
        {
            if (button == null || !button.IsVisible || button.ActualWidth <= 0 || button.ActualHeight <= 0 ||
                !IsAncestorOf(button)) return false;
            Point local = TranslatePoint(point, button);
            return local.X >= 0 && local.X < button.ActualWidth && local.Y >= 0 && local.Y < button.ActualHeight;
        }

        private Thickness GetMaximizedMargin()
        {
            HwndSource source = PresentationSource.FromVisual(this) as HwndSource;
            if (source == null || source.IsDisposed || source.CompositionTarget == null) return new Thickness(0);
            IntPtr hwnd = source.Handle;
            NativeMethods.RECT bounds;
            if (hwnd == IntPtr.Zero || !NativeMethods.GetWindowRect(hwnd, out bounds)) return new Thickness(0);

            System.Drawing.Rectangle work = System.Windows.Forms.Screen.FromHandle(hwnd).WorkingArea;
            Matrix fromDevice = source.CompositionTarget.TransformFromDevice;
            Vector topLeft = fromDevice.Transform(new Vector(work.Left - bounds.Left, work.Top - bounds.Top));
            Vector bottomRight = fromDevice.Transform(new Vector(bounds.Right - work.Right, bounds.Bottom - work.Bottom));
            return new Thickness(Math.Max(0, topLeft.X), Math.Max(0, topLeft.Y),
                Math.Max(0, bottomRight.X), Math.Max(0, bottomRight.Y));
        }

        internal void UpdateWindowChromeState()
        {
            if (_rootFrame == null || _closeCaptionBtn == null || WindowState == WindowState.Minimized) return;
            bool maximized = WindowState == WindowState.Maximized;
            _rootFrame.Margin = maximized ? GetMaximizedMargin() : new Thickness(0);
            _rootFrame.CornerRadius = new CornerRadius(maximized ? 0 : 8);
            if (_windowOutline != null)
            {
                _windowOutline.Visibility = maximized ? Visibility.Collapsed : Visibility.Visible;
                _windowOutline.BorderThickness = new Thickness(1.0 / VisualTreeHelper.GetDpi(this).DpiScaleX);
            }

            bool active = _isDemoMode || IsActive;
            CornerRadius square = new CornerRadius(0);
            CornerRadius closeRadius = maximized || (!_isDemoMode && _dwmRoundCornersApplied)
                ? square : new CornerRadius(0, 8, 0, 0);
            WinUiControls.UpdateCaptionButtonVisual(_minCaptionBtn, CaptionButtonKind.Minimize, square, active);
            WinUiControls.UpdateCaptionButtonVisual(_maxCaptionBtn,
                maximized ? CaptionButtonKind.Restore : CaptionButtonKind.Maximize, square, active);
            WinUiControls.UpdateCaptionButtonVisual(_closeCaptionBtn, CaptionButtonKind.Close, closeRadius, active);
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            if (!_forceExit && !_isDemoMode)
            {
                e.Cancel = true;
                Hide();
                return;
            }
            base.OnClosing(e);
        }

        private void PostToUi(Action action)
        {
            if (_forceExit || Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
            Dispatcher.BeginInvoke(new Action(delegate
            {
                if (!_forceExit) action();
            }));
        }

        public void ShowFromTray()
        {
            if (!Dispatcher.CheckAccess())
            {
                PostToUi(ShowFromTray);
                return;
            }
            if (_forceExit) return;
            Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            RefreshAllViews();
        }

        public void ExitCompletely()
        {
            if (!Dispatcher.CheckAccess())
            {
                PostToUi(ExitCompletely);
                return;
            }
            try { Dispose(); }
            finally
            {
                Application app = Application.Current;
                if (app != null && !Dispatcher.HasShutdownStarted) app.Shutdown();
            }
        }

        public void Dispose()
        {
            Dispatcher.VerifyAccess();
            if (_disposed) return;
            _disposed = true;
            _forceExit = true;
            if (_isDemoMode) return;

            _monitor.LogAdded -= OnMonitorLogAdded;
            _monitor.StateUpdated -= OnMonitorStateUpdated;
            _monitor.SilentOrBalloonNotify -= OnMonitorNotify;
            if (_fgCountdownTimer != null) _fgCountdownTimer.Stop();
            _monitor.StopTimer();
            try
            {
                if (_config.RestoreOnExit) _monitor.RestoreAllTrackedProcesses();
            }
            finally
            {
                if (_tray != null) _tray.Dispose();
                _tray = null;
            }
        }

        private void BuildLayout()
        {
            _rootFrame = new Border();
            _rootFrame.Background = WinUiControls.NavPaneBg;
            _rootFrame.CornerRadius = new CornerRadius(8);

            Grid outer = new Grid();
            outer.RowDefinitions.Add(new RowDefinition { Height = new GridLength(36) });
            outer.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // 顶部沉浸式标题栏
            UIElement titleBar = BuildTitleBar();
            Grid.SetRow(titleBar, 0);
            Panel.SetZIndex(titleBar, 1);
            outer.Children.Add(titleBar);

            // 下部 NavigationView 分栏
            Grid body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(216) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            UIElement navPane = BuildSidebar();
            Grid.SetColumn(navPane, 0);
            body.Children.Add(navPane);

            Border contentWell = new Border();
            contentWell.Background = WinUiControls.ContentWellBg;
            contentWell.BorderBrush = WinUiControls.CardBorder;
            contentWell.BorderThickness = new Thickness(1, 1, 0, 0);
            contentWell.CornerRadius = new CornerRadius(10, 0, 0, 0);
            contentWell.Padding = new Thickness(24, 18, 24, 18);

            Grid pageHost = new Grid();
            _pages = new Grid[4];
            _pages[0] = BuildOverviewAndPresetsPage();
            _pages[1] = BuildRunningProcessesPage();
            _pages[2] = BuildBackgroundECorePage();
            _pages[3] = BuildSecuritySettingsPage();

            for (int i = 0; i < _pages.Length; i++)
            {
                _pages[i].Visibility = (i == 0) ? Visibility.Visible : Visibility.Collapsed;
                pageHost.Children.Add(_pages[i]);
            }

            contentWell.Child = pageHost;
            Grid.SetColumn(contentWell, 1);
            body.Children.Add(contentWell);

            Grid.SetRow(body, 1);
            outer.Children.Add(body);

            // 描边叠在客户区上、标题按钮下，不参与内容内缩。离屏由截图绘制一次描边。
            if (!_isDemoMode)
            {
                _windowOutline = new Border
                {
                    BorderBrush = WinUiControls.BrushFromHex("#22000000"),
                    CornerRadius = new CornerRadius(8),
                    IsHitTestVisible = false
                };
                Grid.SetRowSpan(_windowOutline, 2);
                outer.Children.Add(_windowOutline);
            }

            _rootFrame.Child = outer;
            Content = _rootFrame;
        }

        private UIElement BuildTitleBar()
        {
            Grid bar = new Grid();
            bar.Background = Brushes.Transparent;
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel left = new StackPanel();
            left.Orientation = Orientation.Horizontal;
            left.VerticalAlignment = VerticalAlignment.Center;
            left.Margin = new Thickness(14, 0, 0, 0);

            FrameworkElement logo = (FrameworkElement)WinUiControls.CreateLogoImage(20);
            logo.VerticalAlignment = VerticalAlignment.Center;
            left.Children.Add(logo);

            TextBlock title = new TextBlock();
            title.Text = "PCoreBinder";
            title.FontFamily = WinUiControls.MainFont;
            title.FontSize = 12.5;
            title.FontWeight = FontWeights.SemiBold;
            title.Foreground = WinUiControls.TextPrimary;
            title.VerticalAlignment = VerticalAlignment.Center;
            title.Margin = new Thickness(10, 0, 8, 0);
            left.Children.Add(title);

            Border verBadge = WinUiControls.CreateBadge("v1.1 · Fluent", "accent");
            verBadge.VerticalAlignment = VerticalAlignment.Center;
            verBadge.Padding = new Thickness(6, 1.5, 6, 1.5);
            left.Children.Add(verBadge);

            Grid.SetColumn(left, 0);
            bar.Children.Add(left);

            StackPanel right = new StackPanel();
            right.Orientation = Orientation.Horizontal;
            right.VerticalAlignment = VerticalAlignment.Center;
            right.HorizontalAlignment = HorizontalAlignment.Right;
            right.SnapsToDevicePixels = true;

            Border permBadge = WinUiControls.CreateBadge(_isDemoMode ? "演示数据" : (_isAdmin ? "管理员模式" : "标准模式"),
                _isDemoMode ? "accent" : (_isAdmin ? "pcore" : "waiting"));
            permBadge.VerticalAlignment = VerticalAlignment.Center;
            permBadge.Margin = new Thickness(0, 0, 12, 0);
            WindowChrome.SetIsHitTestVisibleInChrome(permBadge, true);
            permBadge.ToolTip = _isAdmin ? "已获管理员权限，可管理大部分用户态游戏进程" : "标准用户权限；如需管理管理员运行的游戏，请以管理员身份运行 PCoreBinder.exe";
            right.Children.Add(permBadge);

            _minCaptionBtn = WinUiControls.CreateCaptionButton(CaptionButtonKind.Minimize, new CornerRadius(0));
            _maxCaptionBtn = WinUiControls.CreateCaptionButton(CaptionButtonKind.Maximize, new CornerRadius(0));
            _closeCaptionBtn = WinUiControls.CreateCaptionButton(CaptionButtonKind.Close, new CornerRadius(0, 8, 0, 0));
            WindowChrome.SetIsHitTestVisibleInChrome(_minCaptionBtn, true);
            WindowChrome.SetIsHitTestVisibleInChrome(_maxCaptionBtn, true);
            WindowChrome.SetIsHitTestVisibleInChrome(_closeCaptionBtn, true);
            _minCaptionBtn.Click += delegate { WindowState = WindowState.Minimized; };
            _maxCaptionBtn.Click += delegate
            {
                WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            };
            _closeCaptionBtn.Click += delegate { Close(); };
            // 125% 缩放时每键 57.5 物理像素会分别取整，按整组校准后仍恰好占用 138 DIP。
            StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal };
            buttons.Children.Add(_minCaptionBtn);
            buttons.Children.Add(_maxCaptionBtn);
            buttons.Children.Add(_closeCaptionBtn);
            right.Children.Add(new Viewbox { Width = 138, Height = 36, Stretch = Stretch.Fill, Child = buttons });

            Grid.SetColumn(right, 1);
            bar.Children.Add(right);

            return bar;
        }

        private UIElement BuildSidebar()
        {
            Grid side = new Grid();
            side.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            side.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            StackPanel navStack = new StackPanel();
            navStack.Margin = new Thickness(0, 8, 0, 0);

            _navItems = new Border[4];
            _navItems[0] = WinUiControls.CreateNavItem("\uE80F", "总览与预设", true, delegate { SwitchTab(0); });
            _navItems[1] = WinUiControls.CreateNavItem("\uE9D9", "运行进程", false, delegate { SwitchTab(1); });
            _navItems[2] = WinUiControls.CreateNavItem("\uE945", "后台压小核", false, delegate { SwitchTab(2); });
            _navItems[3] = WinUiControls.CreateNavItem("\uE72E", "安全与设置", false, delegate { SwitchTab(3); });

            for (int i = 0; i < _navItems.Length; i++)
            {
                navStack.Children.Add(_navItems[i]);
            }

            Grid.SetRow(navStack, 0);
            side.Children.Add(navStack);

            // 左下角硬件快照小卡片
            StackPanel footSp = new StackPanel();
            TextBlock cpuShort = new TextBlock();
            cpuShort.Text = ShortenCpuName(_topology.CpuName);
            cpuShort.FontFamily = WinUiControls.MainFont;
            cpuShort.FontSize = 12;
            cpuShort.FontWeight = FontWeights.SemiBold;
            cpuShort.Foreground = WinUiControls.TextPrimary;
            cpuShort.TextTrimming = TextTrimming.CharacterEllipsis;
            cpuShort.ToolTip = _topology.CpuName;
            footSp.Children.Add(cpuShort);

            TextBlock maskInfo = new TextBlock();
            maskInfo.Text = string.Format("P: 0x{0:X}  |  E: 0x{1:X}", _topology.PCoreMask, _topology.ECoreMask);
            maskInfo.FontFamily = WinUiControls.MonoFont;
            maskInfo.FontSize = 10.5;
            maskInfo.Foreground = WinUiControls.Accent;
            maskInfo.TextWrapping = TextWrapping.Wrap;
            maskInfo.Margin = new Thickness(0, 4, 0, 0);
            footSp.Children.Add(maskInfo);

            _sidebarStatsTb = new TextBlock();
            _sidebarStatsTb.Text = "巡检间隔 3s · 零驱动";
            _sidebarStatsTb.FontFamily = WinUiControls.MainFont;
            _sidebarStatsTb.FontSize = 11;
            _sidebarStatsTb.Foreground = WinUiControls.TextTertiary;
            _sidebarStatsTb.Margin = new Thickness(0, 4, 0, 0);
            footSp.Children.Add(_sidebarStatsTb);

            Border footCard = new Border();
            footCard.Background = WinUiControls.CardSurface;
            footCard.BorderBrush = WinUiControls.CardBorder;
            footCard.BorderThickness = new Thickness(1);
            footCard.CornerRadius = new CornerRadius(8);
            footCard.Padding = new Thickness(12, 10, 12, 10);
            footCard.Margin = new Thickness(10, 8, 10, 12);
            footCard.Child = footSp;

            Grid.SetRow(footCard, 1);
            side.Children.Add(footCard);

            return side;
        }

        public void SwitchTab(int index)
        {
            if (index < 0 || index >= _pages.Length)
            {
                return;
            }
            _currentTab = index;
            for (int i = 0; i < _pages.Length; i++)
            {
                _pages[i].Visibility = (i == index) ? Visibility.Visible : Visibility.Collapsed;
                WinUiControls.SetNavItemSelected(_navItems[i], i == index);
            }

            if (index == 0)
            {
                RefreshPresetsView();
            }
            else if (index == 1 && !_isDemoMode)
            {
                RefreshRunningProcessesList();
            }
            else if (index == 2)
            {
                RefreshBackgroundRulesView();
            }
            else if (index == 3)
            {
                RefreshLogsView();
            }
        }

        private StackPanel BuildPageHeader(string title, string subtitle)
        {
            StackPanel sp = new StackPanel();
            sp.Margin = new Thickness(0, 0, 0, 14);

            TextBlock t = new TextBlock();
            t.Text = title;
            t.FontFamily = WinUiControls.MainFont;
            t.FontSize = 21;
            t.FontWeight = FontWeights.SemiBold;
            t.Foreground = WinUiControls.TextPrimary;
            sp.Children.Add(t);

            TextBlock s = new TextBlock();
            s.Text = subtitle;
            s.FontFamily = WinUiControls.MainFont;
            s.FontSize = 12;
            s.Foreground = WinUiControls.TextSecondary;
            s.TextWrapping = TextWrapping.Wrap;
            s.Margin = new Thickness(0, 3, 0, 0);
            sp.Children.Add(s);

            return sp;
        }

        // ==================== 页签 1：总览与预设 ====================
        private Grid BuildOverviewAndPresetsPage()
        {
            Grid page = new Grid();
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            page.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            StackPanel header = BuildPageHeader(
                "总览与预设",
                _topology.AllCoreMask == 0 ? _topology.SummaryText : "根据 CPU 拓扑选择性能核，勾选预设后在游戏启动时自动绑定一次。");
            Grid.SetRow(header, 0);
            page.Children.Add(header);

            // 1. CPU 拓扑英雄卡片 + 24 核色块矩阵
            Grid heroTop = new Grid();
            heroTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            heroTop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel heroLeft = new StackPanel();
            TextBlock cpuTitle = new TextBlock();
            cpuTitle.Text = _topology.CpuName;
            cpuTitle.FontFamily = WinUiControls.MainFont;
            cpuTitle.FontSize = 15;
            cpuTitle.FontWeight = FontWeights.SemiBold;
            cpuTitle.Foreground = WinUiControls.TextPrimary;
            cpuTitle.TextTrimming = TextTrimming.CharacterEllipsis;
            cpuTitle.ToolTip = _topology.CpuName;
            heroLeft.Children.Add(cpuTitle);

            WrapPanel pills = new WrapPanel();
            pills.Orientation = Orientation.Horizontal;
            pills.Margin = new Thickness(0, 6, 0, 0);
            if (_topology.AllCoreMask == 0)
            {
                pills.Children.Add(WinUiControls.CreateBadge("绑定已暂停", "shield"));
            }
            else
            {
                Border pPill = WinUiControls.CreateBadge(string.Format("{0} · {1} 线程",
                    _topology.IsHybrid ? "大核 P-Core" : "同构 CPU", _topology.PCoreLogicalCount), "pcore");
                pPill.ToolTip = "CPU " + _topology.PCoreRangeText;
                pPill.Margin = new Thickness(0, 0, 8, 0);
                pills.Children.Add(pPill);
                if (_topology.ECoreLogicalCount > 0)
                {
                    Border ePill = WinUiControls.CreateBadge(string.Format("小核 E-Core · {0} 线程", _topology.ECoreLogicalCount), "ecore");
                    ePill.ToolTip = "CPU " + _topology.ECoreRangeText;
                    ePill.Margin = new Thickness(0, 0, 8, 0);
                    pills.Children.Add(ePill);
                }
                pills.Children.Add(WinUiControls.CreateBadge(_topology.HyperThreadingEnabled ? "超线程已开启" : "未检测到超线程", "neutral"));
            }
            heroLeft.Children.Add(pills);

            Grid.SetColumn(heroLeft, 0);
            heroTop.Children.Add(heroLeft);

            // 右侧三联 KPI 统计
            StackPanel kpiRow = new StackPanel();
            kpiRow.Orientation = Orientation.Horizontal;
            kpiRow.VerticalAlignment = VerticalAlignment.Center;
            kpiRow.Children.Add(BuildMiniKpi("已绑大核", "0", WinUiControls.PCoreFg, out _statBoundGamesTb));
            kpiRow.Children.Add(BuildMiniKpi("已压小核", "0", WinUiControls.ECoreFg, out _statDemotedBgTb));
            kpiRow.Children.Add(BuildMiniKpi("反作弊豁免", "0", WinUiControls.ShieldFg, out _statShieldTb));
            Grid.SetColumn(kpiRow, 1);
            heroTop.Children.Add(kpiRow);

            // 24 核（动态）拓扑可视化网格
            StackPanel heroBody = new StackPanel();
            heroBody.Children.Add(heroTop);

            System.Windows.Controls.Primitives.UniformGrid coreGrid = new System.Windows.Controls.Primitives.UniformGrid();
            int cols = _topology.TotalLogicalCores <= 16 ? _topology.TotalLogicalCores : 12;
            coreGrid.Columns = Math.Max(1, cols);
            coreGrid.Margin = new Thickness(-2, 12, -2, 0);
            for (int i = 0; i < _topology.Cores.Count; i++)
            {
                coreGrid.Children.Add(WinUiControls.CreateCpuTile(_topology.Cores[i]));
            }
            // 最小高度时给预设列表保留可操作空间。超过三行的矩阵可独立滚动。
            ScrollViewer matrix = new ScrollViewer { MaxHeight = 120, Content = coreGrid,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            heroBody.Children.Add(matrix);

            Border heroCard = WinUiControls.CreateCard(heroBody, new Thickness(16, 14, 16, 14), new Thickness(0, 0, 0, 10));
            Grid.SetRow(heroCard, 1);
            page.Children.Add(heroCard);

            // 2. 自动监控总开关卡片
            _autoMonitorToggle = WinUiControls.CreateToggleSwitch(_config.AutoMonitorEnabled, delegate(bool val)
            {
                _config.AutoMonitorEnabled = val;
                SaveConfig();
                if (!_isDemoMode) _monitor.ReconcileRules();
                UpdateStatsAndTray();
                _monitor.AddLog(LogLevel.Info, val ? "已开启后台自动监控预设" : "已暂停后台自动监控预设");
            });
            _autoMonitorToggle.IsEnabled = _topology.AllCoreMask != 0;
            Border autoCard = WinUiControls.CreateSettingsCard(
                "\uE945",
                "后台自动监控预设游戏",
                MonitorSummaryText(),
                _autoMonitorToggle,
                WinUiControls.Accent, out _monitorSummary);
            Grid.SetRow(autoCard, 2);
            page.Children.Add(autoCard);

            // 3. 预设游戏列表卡片（填充剩余高度）
            Grid presetCardGrid = new Grid();
            presetCardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            presetCardGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            Grid presetToolbar = new Grid();
            presetToolbar.Margin = new Thickness(0, 0, 0, 10);
            presetToolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            presetToolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel ptLeft = new StackPanel();
            ptLeft.Orientation = Orientation.Horizontal;
            ptLeft.VerticalAlignment = VerticalAlignment.Center;
            TextBlock ptTitle = new TextBlock();
            ptTitle.Text = "预设游戏自动绑定清单";
            ptTitle.FontFamily = WinUiControls.MainFont;
            ptTitle.FontSize = 14;
            ptTitle.FontWeight = FontWeights.SemiBold;
            ptTitle.Foreground = WinUiControls.TextPrimary;
            ptLeft.Children.Add(ptTitle);
            Grid.SetColumn(ptLeft, 0);
            presetToolbar.Children.Add(ptLeft);

            StackPanel ptBtns = new StackPanel();
            ptBtns.Orientation = Orientation.Horizontal;

            Button pickProcBtn = WinUiControls.CreateSubtleButton("从运行列表选", "\uE71D", new Thickness(10, 5, 10, 5));
            pickProcBtn.Margin = new Thickness(0, 0, 8, 0);
            pickProcBtn.Click += delegate { SwitchTab(1); };
            ptBtns.Children.Add(pickProcBtn);

            Button manualBtn = WinUiControls.CreateSubtleButton("手动输入", "\uE70F", new Thickness(10, 5, 10, 5));
            manualBtn.Margin = new Thickness(0, 0, 8, 0);
            manualBtn.Click += delegate { ShowAddPresetDialog(); };
            ptBtns.Children.Add(manualBtn);

            Button browseBtn = WinUiControls.CreatePrimaryButton("选择 .exe 添加", "\uE710", new Thickness(12, 5, 12, 5));
            browseBtn.Click += delegate { BrowseAndAddPresetExe(); };
            ptBtns.Children.Add(browseBtn);

            Grid.SetColumn(ptBtns, 1);
            presetToolbar.Children.Add(ptBtns);

            Grid.SetRow(presetToolbar, 0);
            presetCardGrid.Children.Add(presetToolbar);

            ScrollViewer sv = new ScrollViewer();
            sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _presetsPanel = new StackPanel();
            sv.Content = _presetsPanel;
            Grid.SetRow(sv, 1);
            presetCardGrid.Children.Add(sv);

            Border presetCard = WinUiControls.CreateCard(presetCardGrid, new Thickness(16, 13, 16, 13), new Thickness(0));
            Grid.SetRow(presetCard, 3);
            page.Children.Add(presetCard);

            return page;
        }

        private string MonitorSummaryText()
        {
            if (_topology.AllCoreMask == 0) return _topology.SummaryText;
            return string.Format("每 3 秒检查一次，发现游戏后等待 {0} 秒。{1} · 目标掩码 0x{2:X}",
                _config.BindDelaySeconds, _config.UseSoftCpuSets ? "CPU Sets 软引导" : "亲和性硬绑定",
                _topology.GetEffectivePCoreMask(_config.PrimaryThreadsOnly));
        }

        private Border BuildMiniKpi(string label, string value, Brush color, out TextBlock valueTb)
        {
            Border b = new Border();
            b.Background = WinUiControls.SubtleItemBg;
            b.BorderBrush = WinUiControls.CardBorder;
            b.BorderThickness = new Thickness(1);
            b.CornerRadius = new CornerRadius(6);
            b.Padding = new Thickness(12, 6, 12, 6);
            b.Margin = new Thickness(8, 0, 0, 0);
            b.MinWidth = 74;

            StackPanel sp = new StackPanel();
            sp.HorizontalAlignment = HorizontalAlignment.Center;

            valueTb = new TextBlock();
            valueTb.Text = value;
            valueTb.FontFamily = WinUiControls.MainFont;
            valueTb.FontSize = 18;
            valueTb.FontWeight = FontWeights.Bold;
            valueTb.Foreground = color;
            valueTb.HorizontalAlignment = HorizontalAlignment.Center;
            sp.Children.Add(valueTb);

            TextBlock lb = new TextBlock();
            lb.Text = label;
            lb.FontFamily = WinUiControls.MainFont;
            lb.FontSize = 10.5;
            lb.Foreground = WinUiControls.TextTertiary;
            lb.HorizontalAlignment = HorizontalAlignment.Center;
            sp.Children.Add(lb);

            b.Child = sp;
            return b;
        }

        // ==================== 页签 2：运行进程 ====================
        private Grid BuildRunningProcessesPage()
        {
            Grid page = new Grid();
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            page.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            StackPanel header = BuildPageHeader(
                "运行进程",
                "只在本页按需刷新进程列表，支持按名称、窗口标题或 PID 搜索。");
            Grid.SetRow(header, 0);
            page.Children.Add(header);

            // 工具栏
            Grid tbGrid = new Grid();
            tbGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            tbGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            tbGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _runningSearchBox = WinUiControls.CreateFluentTextBox("搜索进程名 / 标题 / PID");
            _runningSearchBox.Height = 32;
            _runningSearchBox.TextChanged += delegate
            {
                if (!_isDemoMode) RefreshRunningProcessesList();
            };
            Grid.SetColumn(_runningSearchBox, 0);
            tbGrid.Children.Add(_runningSearchBox);

            StackPanel midSp = new StackPanel();
            midSp.Orientation = Orientation.Horizontal;
            midSp.VerticalAlignment = VerticalAlignment.Center;
            midSp.Margin = new Thickness(14, 0, 14, 0);

            _showAllProcsCheck = WinUiControls.CreateFluentCheckBox(false, delegate
            {
                if (!_isDemoMode) RefreshRunningProcessesList();
            });
            midSp.Children.Add(_showAllProcsCheck);

            TextBlock showAllLbl = new TextBlock();
            showAllLbl.Text = "显示后台进程";
            showAllLbl.FontSize = 12;
            showAllLbl.Foreground = WinUiControls.TextSecondary;
            showAllLbl.VerticalAlignment = VerticalAlignment.Center;
            showAllLbl.Margin = new Thickness(7, 0, 12, 0);
            midSp.Children.Add(showAllLbl);

            _runningCountTb = new TextBlock();
            _runningCountTb.Text = "共 0 项";
            _runningCountTb.FontSize = 11.5;
            _runningCountTb.Foreground = WinUiControls.TextTertiary;
            _runningCountTb.VerticalAlignment = VerticalAlignment.Center;
            midSp.Children.Add(_runningCountTb);

            Grid.SetColumn(midSp, 1);
            tbGrid.Children.Add(midSp);

            StackPanel rightBtns = new StackPanel();
            rightBtns.Orientation = Orientation.Horizontal;

            _fgCountdownBtn = WinUiControls.CreatePrimaryButton("3秒后绑前台窗口", "\uE7C1", new Thickness(12, 5, 12, 5));
            _fgCountdownBtn.Margin = new Thickness(0, 0, 8, 0);
            _fgCountdownBtn.IsEnabled = _topology.AllCoreMask != 0;
            _fgCountdownBtn.ToolTip = "点击后立刻切回游戏窗口，倒计时结束自动将前台游戏绑定至大核";
            _fgCountdownBtn.Click += delegate { StartForegroundBindCountdown(); };
            rightBtns.Children.Add(_fgCountdownBtn);

            Button refreshBtn = WinUiControls.CreateSubtleButton("刷新", "\uE72C", new Thickness(12, 5, 12, 5));
            refreshBtn.Click += delegate { RefreshRunningProcessesList(); };
            rightBtns.Children.Add(refreshBtn);

            Grid.SetColumn(rightBtns, 2);
            tbGrid.Children.Add(rightBtns);

            Border tbCard = WinUiControls.CreateCard(tbGrid, new Thickness(14, 10, 14, 10), new Thickness(0, 0, 0, 10));
            Grid.SetRow(tbCard, 1);
            page.Children.Add(tbCard);

            // 列表容器
            ScrollViewer sv = new ScrollViewer();
            sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _runningPanel = new StackPanel();
            Grid.SetIsSharedSizeScope(_runningPanel, true);
            sv.Content = _runningPanel;

            Border listCard = WinUiControls.CreateCard(sv, new Thickness(12, 10, 12, 10), new Thickness(0));
            Grid.SetRow(listCard, 2);
            page.Children.Add(listCard);

            return page;
        }

        // ==================== 页签 3：后台压小核 ====================
        private Grid BuildBackgroundECorePage()
        {
            Grid page = new Grid();
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            page.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            StackPanel header = BuildPageHeader(
                "后台压小核（增强模式）",
                _topology.ECoreMask != 0 ? "将勾选的后台进程分配到能效核，为游戏保留更多性能核资源。" :
                    (_topology.AllCoreMask == 0 ? _topology.SummaryText : "未检测到独立能效核，后台压小核功能不可用。"));
            Grid.SetRow(header, 0);
            page.Children.Add(header);

            // 1. 四层安全漏斗徽章说明卡
            StackPanel funnelRow = new StackPanel();
            funnelRow.Orientation = Orientation.Horizontal;
            funnelRow.Children.Add(WinUiControls.CreateBadge("1. 跳过 Session 0", "neutral"));
            funnelRow.Children.Add(CreateArrowLabel());
            funnelRow.Children.Add(WinUiControls.CreateBadge("2. 豁免桌面、音频与反作弊", "shield"));
            funnelRow.Children.Add(CreateArrowLabel());
            funnelRow.Children.Add(WinUiControls.CreateBadge("3. 保护前台与全部预设", "pcore"));
            funnelRow.Children.Add(CreateArrowLabel());
            funnelRow.Children.Add(WinUiControls.CreateBadge("4. 按快照还原", "ecore"));

            Border funnelCard = WinUiControls.CreateCard(funnelRow, new Thickness(14, 10, 14, 10), new Thickness(0, 0, 0, 10));
            Grid.SetRow(funnelCard, 1);
            page.Children.Add(funnelCard);

            // 2. 操作栏卡片
            Grid actionGrid = new Grid();
            actionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            actionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            actionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel actBtns = new StackPanel();
            actBtns.Orientation = Orientation.Horizontal;

            Button demoteBtn = WinUiControls.CreateECoreButton(
                "一键压入小核",
                "\uE74B",
                new Thickness(14, 7, 14, 7));
            demoteBtn.Margin = new Thickness(0, 0, 10, 0);
            demoteBtn.IsEnabled = _topology.ECoreMask != 0;
            demoteBtn.ToolTip = "目标 CPU " + _topology.ECoreRangeText;
            demoteBtn.Click += delegate
            {
                if (_isDemoMode) return;
                _monitor.DemoteBackgroundToECores(false);
                RefreshBackgroundRulesView();
            };
            actBtns.Children.Add(demoteBtn);

            Button restoreBgBtn = WinUiControls.CreateSubtleButton("快照原样还原", "\uE7A7", new Thickness(12, 7, 12, 7));
            restoreBgBtn.Click += delegate
            {
                if (_isDemoMode) return;
                _monitor.RestoreDemotedBackground();
                RefreshBackgroundRulesView();
            };
            actBtns.Children.Add(restoreBgBtn);

            Grid.SetColumn(actBtns, 0);
            actionGrid.Children.Add(actBtns);

            StackPanel autoDemoteSp = new StackPanel();
            autoDemoteSp.Orientation = Orientation.Horizontal;
            autoDemoteSp.VerticalAlignment = VerticalAlignment.Center;
            TextBlock adLabel = new TextBlock();
            adLabel.Text = "检测到预设游戏运行时自动压制后台";
            adLabel.FontSize = 12;
            adLabel.Foreground = WinUiControls.TextSecondary;
            adLabel.VerticalAlignment = VerticalAlignment.Center;
            adLabel.Margin = new Thickness(0, 0, 10, 0);
            autoDemoteSp.Children.Add(adLabel);

            CheckBox autoDemoteToggle = WinUiControls.CreateToggleSwitch(_config.AutoDemoteBgOnGame, delegate(bool v)
            {
                _config.AutoDemoteBgOnGame = v;
                SaveConfig();
                if (!_isDemoMode) _monitor.ReconcileRules();
                _monitor.AddLog(LogLevel.Info, v ? "已开启游戏联动自动压制后台小核" : "已关闭游戏联动自动压制后台小核");
            });
            autoDemoteToggle.IsEnabled = _topology.ECoreMask != 0;
            autoDemoteSp.Children.Add(autoDemoteToggle);

            Grid.SetColumn(autoDemoteSp, 2);
            actionGrid.Children.Add(autoDemoteSp);

            Border actionCard = WinUiControls.CreateCard(actionGrid, new Thickness(14, 11, 14, 11), new Thickness(0, 0, 0, 10));
            Grid.SetRow(actionCard, 2);
            page.Children.Add(actionCard);

            // 3. 规则列表卡片（带新增输入框）
            Grid rulesCardGrid = new Grid();
            rulesCardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            rulesCardGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            Grid addRow = new Grid();
            addRow.Margin = new Thickness(0, 0, 0, 10);
            addRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            addRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(240) });
            addRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock listTitle = new TextBlock();
            listTitle.Text = "后台规则（勾选后参与压制）";
            listTitle.FontSize = 14;
            listTitle.FontWeight = FontWeights.SemiBold;
            listTitle.Foreground = WinUiControls.TextPrimary;
            listTitle.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(listTitle, 0);
            addRow.Children.Add(listTitle);

            _bgAddNameBox = WinUiControls.CreateFluentTextBox("新增后台进程名（如 obs64.exe）");
            _bgAddNameBox.Height = 30;
            _bgAddNameBox.Margin = new Thickness(0, 0, 8, 0);
            Grid.SetColumn(_bgAddNameBox, 1);
            addRow.Children.Add(_bgAddNameBox);

            Button addBgBtn = WinUiControls.CreateSubtleButton("添加规则", "\uE710", new Thickness(10, 4, 10, 4));
            addBgBtn.Click += delegate { AddCustomBackgroundRule(); };
            Grid.SetColumn(addBgBtn, 2);
            addRow.Children.Add(addBgBtn);

            Grid.SetRow(addRow, 0);
            rulesCardGrid.Children.Add(addRow);

            ScrollViewer sv = new ScrollViewer();
            sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _bgRulesPanel = new StackPanel();
            Grid.SetIsSharedSizeScope(_bgRulesPanel, true);
            sv.Content = _bgRulesPanel;
            Grid.SetRow(sv, 1);
            rulesCardGrid.Children.Add(sv);

            Border rulesCard = WinUiControls.CreateCard(rulesCardGrid, new Thickness(16, 13, 16, 13), new Thickness(0));
            Grid.SetRow(rulesCard, 3);
            page.Children.Add(rulesCard);

            return page;
        }

        private TextBlock CreateArrowLabel()
        {
            TextBlock tb = new TextBlock();
            tb.Text = "›";
            tb.Foreground = WinUiControls.TextTertiary;
            tb.FontSize = 14;
            tb.Margin = new Thickness(8, -1, 8, 0);
            tb.VerticalAlignment = VerticalAlignment.Center;
            return tb;
        }

        // ==================== 页签 4：安全与设置 ====================
        private Grid BuildSecuritySettingsPage()
        {
            Grid page = new Grid();
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            page.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            StackPanel header = BuildPageHeader(
                "安全与设置",
                "纯标准 Win32 最小权限 API (0x1200) · 零内存读写 · 零注入 · 零驱动 · 无开机自启动");
            Grid.SetRow(header, 0);
            page.Children.Add(header);

            StackPanel settingsStack = new StackPanel();

            // 绑定模式切换
            CheckBox softModeToggle = WinUiControls.CreateToggleSwitch(_config.UseSoftCpuSets, delegate(bool v)
            {
                _config.UseSoftCpuSets = v;
                SaveConfig();
                _monitor.AddLog(LogLevel.Info, v ? "已切换至 Win11 CPU Sets 软引导模式" : "已切换至任务管理器同级硬绑定 (Affinity) 模式");
            });
            settingsStack.Children.Add(WinUiControls.CreateSettingsCard(
                "\uE950",
                "使用 Win11 CPU Sets 软引导模式",
                "关闭时使用亲和性硬绑定。开启后由系统调度，仍受已有亲和性掩码限制。",
                softModeToggle,
                WinUiControls.Accent));

            // 仅绑定物理大核主线程
            CheckBox primaryOnlyToggle = WinUiControls.CreateToggleSwitch(_config.PrimaryThreadsOnly, delegate(bool v)
            {
                _config.PrimaryThreadsOnly = v;
                SaveConfig();
                _monitor.AddLog(LogLevel.Info, v ? "超线程开启时将仅绑定物理大核主线程" : "将绑定全部大核逻辑线程");
            });
            settingsStack.Children.Add(WinUiControls.CreateSettingsCard(
                "\uE7F8",
                "仅绑定物理大核主线程（超线程自适应）",
                _topology.AllCoreMask == 0 ? _topology.SummaryText : _topology.HyperThreadingEnabled
                    ? string.Format("当前已开启超线程，勾选后仅绑 {0} 个物理主线程 (0x{1:X})", _topology.PCorePhysicalCount, _topology.PCorePrimaryMask)
                    : string.Format("未检测到大核超线程，当前掩码为 0x{0:X}。开启超线程后自动适配。", _topology.PCoreMask),
                primaryOnlyToggle,
                WinUiControls.PCoreFg));

            // 启动缓冲延迟选择
            StackPanel delayBtns = new StackPanel();
            delayBtns.Orientation = Orientation.Horizontal;
            int[] delays = new int[] { 0, 3, 5, 8 };
            _delayButtons = new Button[delays.Length];
            for (int i = 0; i < delays.Length; i++)
            {
                int sec = delays[i];
                Button db = (sec == _config.BindDelaySeconds)
                    ? WinUiControls.CreatePrimaryButton(sec + "s", null, new Thickness(10, 4, 10, 4))
                    : WinUiControls.CreateSubtleButton(sec + "s", null, new Thickness(10, 4, 10, 4));
                db.Margin = new Thickness(i == 0 ? 0 : 6, 0, 0, 0);
                db.Tag = sec;
                db.Click += delegate
                {
                    _config.BindDelaySeconds = sec;
                    SaveConfig();
                    UpdateDelayButtonsHighlight();
                    _monitor.AddLog(LogLevel.Info, string.Format("自动绑定启动缓冲延迟已设为 {0} 秒", sec));
                };
                _delayButtons[i] = db;
                delayBtns.Children.Add(db);
            }
            settingsStack.Children.Add(WinUiControls.CreateSettingsCard(
                "\uE823",
                "游戏启动后安全缓冲延迟",
                "为游戏初始化预留时间，推荐 3 秒。",
                delayBtns,
                WinUiControls.ShieldFg));

            // 静默通知开关
            CheckBox silentToggle = WinUiControls.CreateToggleSwitch(_config.SilentMode, delegate(bool v)
            {
                _config.SilentMode = v;
                SaveConfig();
                _monitor.AddLog(LogLevel.Info, v ? "已开启完全静默模式（不弹通知不抢焦点）" : "已开启托盘气泡提示");
            });
            settingsStack.Children.Add(WinUiControls.CreateSettingsCard(
                "\uEA8F",
                "完全静默模式（推荐全屏游戏）",
                "后台绑定时仅更新界面与托盘状态，不弹出气泡通知。",
                silentToggle,
                WinUiControls.ECoreFg));

            // 退出自动还原
            CheckBox restoreExitToggle = WinUiControls.CreateToggleSwitch(_config.RestoreOnExit, delegate(bool v)
            {
                _config.RestoreOnExit = v;
                SaveConfig();
            });
            settingsStack.Children.Add(WinUiControls.CreateSettingsCard(
                "\uE7A7",
                "彻底退出时自动恢复全部托管进程",
                "退出 PCoreBinder 时自动将已绑大核与已压小核的进程按快照 1:1 还原",
                restoreExitToggle,
                WinUiControls.TextSecondary));

            Grid.SetRow(settingsStack, 1);
            page.Children.Add(settingsStack);

            // 底部实时安全日志卡片
            Grid logCardGrid = new Grid();
            logCardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            logCardGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            Grid logHead = new Grid();
            logHead.Margin = new Thickness(0, 0, 0, 8);
            logHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            logHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel lhLeft = new StackPanel();
            lhLeft.Orientation = Orientation.Horizontal;
            TextBlock lhTitle = new TextBlock();
            lhTitle.Text = "五重反作弊防护与实时运行日志";
            lhTitle.FontSize = 13.5;
            lhTitle.FontWeight = FontWeights.SemiBold;
            lhTitle.Foreground = WinUiControls.TextPrimary;
            lhTitle.VerticalAlignment = VerticalAlignment.Center;
            lhLeft.Children.Add(lhTitle);

            Border safeTag = WinUiControls.CreateBadge("最小权限 0x1200 · 拒绝访问即熔断", "pcore");
            safeTag.Margin = new Thickness(10, 0, 0, 0);
            lhLeft.Children.Add(safeTag);
            Grid.SetColumn(lhLeft, 0);
            logHead.Children.Add(lhLeft);

            Button clearLogBtn = WinUiControls.CreateSubtleButton("清空", "\uE74D", new Thickness(10, 3, 10, 3));
            clearLogBtn.Click += delegate
            {
                _monitor.ClearLogs();
                RefreshLogsView();
            };
            Grid.SetColumn(clearLogBtn, 1);
            logHead.Children.Add(clearLogBtn);

            Grid.SetRow(logHead, 0);
            logCardGrid.Children.Add(logHead);

            Border logBg = new Border();
            logBg.Background = WinUiControls.BrushFromHex("#FFF5F7FA");
            logBg.BorderBrush = WinUiControls.CardBorder;
            logBg.BorderThickness = new Thickness(1);
            logBg.CornerRadius = new CornerRadius(6);
            logBg.Padding = new Thickness(10, 8, 10, 8);

            ScrollViewer logSv = new ScrollViewer();
            logSv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _logPanel = new StackPanel();
            logSv.Content = _logPanel;
            logBg.Child = logSv;

            Grid.SetRow(logBg, 1);
            logCardGrid.Children.Add(logBg);

            Border logCard = WinUiControls.CreateCard(logCardGrid, new Thickness(16, 12, 16, 12), new Thickness(0, 4, 0, 0));
            Grid.SetRow(logCard, 2);
            page.Children.Add(logCard);

            return page;
        }

        private void UpdateDelayButtonsHighlight()
        {
            if (_delayButtons == null) return;
            for (int i = 0; i < _delayButtons.Length; i++)
            {
                int sec = (int)_delayButtons[i].Tag;
                bool active = sec == _config.BindDelaySeconds;
                _delayButtons[i].Style = active
                    ? WinUiControls.BuildFluentButtonStyle(WinUiControls.Accent, WinUiControls.AccentHover, WinUiControls.AccentPressed, WinUiControls.AccentDarkText, WinUiControls.Accent, new CornerRadius(5), new Thickness(10, 4, 10, 4))
                    : WinUiControls.BuildFluentButtonStyle(WinUiControls.SubtleButtonBg, WinUiControls.SubtleButtonHover, WinUiControls.SubtleButtonPressed, WinUiControls.TextPrimary, WinUiControls.SubtleButtonBorder, new CornerRadius(5), new Thickness(10, 4, 10, 4));
            }
        }

        // ==================== 视图刷新 ====================
        private void RefreshAllViews()
        {
            RefreshPresetsView();
            RefreshBackgroundRulesView();
            RefreshLogsView();
            UpdateStatsAndTray();
            if (_currentTab == 1 && !_isDemoMode)
            {
                RefreshRunningProcessesList();
            }
        }

        private TrayHoverSnapshot BuildTrayHoverSnapshot()
        {
            return new TrayHoverSnapshot
            {
                AutoMonitorEnabled = _config.AutoMonitorEnabled,
                PowerPlan = PowerPlanService.GetActivePowerPlan(),
                ActivePCoreProcesses = _monitor.GetEffectivePCoreProcessLabels()
            };
        }

        private void UpdateStatsAndTray()
        {
            int bound = _monitor.ActiveBoundGameCount;
            int demoted = _monitor.ActiveDemotedBgCount;
            int shielded = _monitor.ShieldSkippedCount;

            if (_isDemoMode)
            {
                bound = 1;
                demoted = 23;
                shielded = 1;
            }

            if (_statBoundGamesTb != null) _statBoundGamesTb.Text = bound.ToString();
            if (_statDemotedBgTb != null) _statDemotedBgTb.Text = demoted.ToString();
            if (_statShieldTb != null) _statShieldTb.Text = shielded.ToString();
            if (_sidebarStatsTb != null)
            {
                _sidebarStatsTb.Text = string.Format("{0} · 预设 {1} 项",
                    _topology.AllCoreMask == 0 ? "绑定已暂停" : (_config.AutoMonitorEnabled ? "后台监控中" : "监控已暂停"),
                    _config.Presets.Count);
            }
            if (_tray != null)
            {
                _tray.UpdateStatus(_config.AutoMonitorEnabled, bound, demoted);
                if (_tray.IsPopupVisible) _tray.RefreshVisiblePopup();
            }
        }

        // 保留行和事件处理器，巡检只改有变化的属性。名称快照也能识别原对象被重命名。
        private sealed class RuleRow<T> : Border
        {
            public string ProcessName;
            public string DisplayName;
            public T Item;
            public CheckBox EnabledBox;
            public Border Status;
            public Button BindNow;
            public Border Category;

            public void Update(T item, bool enabled, string text, string kind)
            {
                Item = item;
                if (EnabledBox.IsChecked != enabled) EnabledBox.IsChecked = enabled;
                WinUiControls.UpdateBadge(Status, string.IsNullOrEmpty(text) ? "未运行" : text,
                    kind == "normal" ? "accent" : kind);
            }
        }

        private static RuleRow<T> FindRow<T>(StackPanel panel, int index, string processName, string displayName)
        {
            if (index >= panel.Children.Count) return null;
            RuleRow<T> row = panel.Children[index] as RuleRow<T>;
            if (row != null && row.ProcessName == processName && row.DisplayName == displayName) return row;
            panel.Children.RemoveAt(index);
            return null;
        }

        private static void TrimRows(StackPanel panel, int count)
        {
            if (panel.Children.Count > count)
                panel.Children.RemoveRange(count, panel.Children.Count - count);
        }

        private void RefreshPresetsView()
        {
            if (_presetsPanel == null) return;
            if (_config.Presets.Count == 0)
            {
                if (_presetsPanel.Children.Count == 1 && !(_presetsPanel.Children[0] is RuleRow<PresetItem>)) return;
                _presetsPanel.Children.Clear();
                Border emptyBox = new Border();
                emptyBox.Background = WinUiControls.SubtleItemBg;
                emptyBox.CornerRadius = new CornerRadius(8);
                emptyBox.Padding = new Thickness(20, 32, 20, 32);
                emptyBox.Margin = new Thickness(0, 6, 0, 0);

                StackPanel esp = new StackPanel();
                esp.HorizontalAlignment = HorizontalAlignment.Center;
                TextBlock ic = new TextBlock();
                ic.Text = "\uE7FC";
                ic.FontFamily = WinUiControls.IconFont;
                ic.FontSize = 28;
                ic.Foreground = WinUiControls.TextTertiary;
                ic.HorizontalAlignment = HorizontalAlignment.Center;
                esp.Children.Add(ic);

                TextBlock et = new TextBlock();
                et.Text = "暂无预设游戏";
                et.FontSize = 14;
                et.FontWeight = FontWeights.SemiBold;
                et.Foreground = WinUiControls.TextSecondary;
                et.HorizontalAlignment = HorizontalAlignment.Center;
                et.Margin = new Thickness(0, 8, 0, 0);
                esp.Children.Add(et);

                TextBlock es = new TextBlock();
                es.Text = "点击右上角【选择 .exe 添加】或切换至【运行进程】一键加入预设，勾选后启动游戏自动绑大核";
                es.FontSize = 12;
                es.Foreground = WinUiControls.TextTertiary;
                es.TextWrapping = TextWrapping.Wrap;
                es.HorizontalAlignment = HorizontalAlignment.Center;
                es.Margin = new Thickness(0, 4, 0, 0);
                esp.Children.Add(es);

                emptyBox.Child = esp;
                _presetsPanel.Children.Add(emptyBox);
                return;
            }

            TrimRows(_presetsPanel, _config.Presets.Count);
            for (int i = 0; i < _config.Presets.Count; i++)
            {
                PresetItem item = _config.Presets[i];
                RuleRow<PresetItem> row = FindRow<PresetItem>(_presetsPanel, i, item.ProcessName, item.DisplayName);
                if (row == null)
                {
                    row = BuildPresetRow(item);
                    _presetsPanel.Children.Insert(i, row);
                }
                row.Update(item, item.Enabled, item.RuntimeStatusText, item.RuntimeStatusKind);
                bool canBind = _topology.AllCoreMask != 0 && item.RuntimeStatusKind != "shield" &&
                    !_guard.IsProtectedName(item.ProcessName);
                if (row.BindNow.IsEnabled != canBind) row.BindNow.IsEnabled = canBind;
            }
        }

        private static void FitRowText(TextBlock text)
        {
            // 文件名、别名与标题宽度由实际字形决定，不能按字符数截断。
            text.ToolTip = text.Text;
            text.Text = text.Text.Replace('\r', ' ').Replace('\n', ' ');
            text.TextTrimming = TextTrimming.CharacterEllipsis;
        }

        private RuleRow<PresetItem> BuildPresetRow(PresetItem item)
        {
            RuleRow<PresetItem> row = new RuleRow<PresetItem>
                { Item = item, ProcessName = item.ProcessName, DisplayName = item.DisplayName };
            row.Background = WinUiControls.SubtleItemBg;
            row.BorderBrush = WinUiControls.CardBorder;
            row.BorderThickness = new Thickness(1);
            row.CornerRadius = new CornerRadius(6);
            row.Padding = new Thickness(12, 9, 12, 9);
            row.Margin = new Thickness(0, 0, 0, 6);

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            CheckBox cb = WinUiControls.CreateFluentCheckBox(item.Enabled, delegate(bool v)
            {
                if (row.Item.Enabled == v) return;
                row.Item.Enabled = v;
                SaveConfig();
                if (!_isDemoMode) _monitor.ReconcileRules();
            });
            row.EnabledBox = cb;
            Grid.SetColumn(cb, 0);
            g.Children.Add(cb);

            StackPanel nameSp = new StackPanel();
            nameSp.VerticalAlignment = VerticalAlignment.Center;
            nameSp.Margin = new Thickness(0, 0, 10, 0);
            TextBlock display = new TextBlock();
            display.Text = string.IsNullOrEmpty(item.DisplayName) ? item.ProcessName : item.DisplayName;
            display.FontSize = 13.5;
            display.FontWeight = FontWeights.SemiBold;
            display.Foreground = WinUiControls.TextPrimary;
            FitRowText(display);
            nameSp.Children.Add(display);

            TextBlock exe = new TextBlock();
            exe.Text = AntiCheatGuard.EnsureExeSuffix(item.ProcessName);
            exe.FontFamily = WinUiControls.MonoFont;
            exe.FontSize = 11;
            exe.Foreground = WinUiControls.TextTertiary;
            exe.Margin = new Thickness(0, 1, 0, 0);
            FitRowText(exe);
            nameSp.Children.Add(exe);

            Grid.SetColumn(nameSp, 1);
            g.Children.Add(nameSp);

            Border badge = WinUiControls.CreateBadge("未运行", "idle");
            row.Status = badge;
            badge.Margin = new Thickness(0, 0, 12, 0);
            Grid.SetColumn(badge, 2);
            g.Children.Add(badge);

            StackPanel btns = new StackPanel();
            btns.Orientation = Orientation.Horizontal;
            btns.VerticalAlignment = VerticalAlignment.Center;

            Button bindNowBtn = WinUiControls.CreateSubtleButton("立即绑定", null, new Thickness(9, 4, 9, 4));
            row.BindNow = bindNowBtn;
            bindNowBtn.Margin = new Thickness(0, 0, 6, 0);
            bindNowBtn.Click += delegate
            {
                if (_isDemoMode) return;
                BindPresetImmediately(row.Item);
            };
            btns.Children.Add(bindNowBtn);

            Button delBtn = WinUiControls.CreateSubtleButton("移除", null, new Thickness(9, 4, 9, 4));
            delBtn.Click += delegate
            {
                _config.Presets.Remove(row.Item);
                SaveConfig();
                if (!_isDemoMode) _monitor.ReconcileRules();
                RefreshPresetsView();
                UpdateStatsAndTray();
            };
            btns.Children.Add(delBtn);

            Grid.SetColumn(btns, 3);
            g.Children.Add(btns);

            row.Child = g;
            return row;
        }

        private void RefreshRunningProcessesList()
        {
            if (_runningPanel == null || _isDemoMode || _forceExit || !IsVisible || _currentTab != 1) return;

            bool showAll = _showAllProcsCheck != null && _showAllProcsCheck.IsChecked == true;
            string keyword = _runningSearchBox != null ? _runningSearchBox.Text : string.Empty;
            PopulateRunningProcessRows(_monitor.EnumerateRunningProcesses(showAll, keyword));
        }

        public void PopulateRunningProcessRows(List<RunningProcessInfo> list)
        {
            if (_runningPanel == null || list == null) return;
            _runningPanel.Children.Clear();
            if (_runningCountTb != null)
            {
                _runningCountTb.Text = string.Format("共 {0} 项", list.Count);
            }

            int cap = Math.Min(list.Count, 120);
            for (int i = 0; i < cap; i++)
            {
                RunningProcessInfo info = list[i];
                if (info != null) _runningPanel.Children.Add(BuildRunningProcessRow(info));
            }

            if (list.Count > cap)
            {
                TextBlock more = new TextBlock();
                more.Text = string.Format("仅展示前 {0} 项，请输入关键词缩小筛选范围", cap);
                more.Foreground = WinUiControls.TextTertiary;
                more.FontSize = 11.5;
                more.HorizontalAlignment = HorizontalAlignment.Center;
                more.Margin = new Thickness(0, 8, 0, 4);
                _runningPanel.Children.Add(more);
            }
        }

        private Border BuildRunningProcessRow(RunningProcessInfo info)
        {
            Border row = new Border();
            row.Background = WinUiControls.SubtleItemBg;
            row.BorderBrush = WinUiControls.CardBorder;
            row.BorderThickness = new Thickness(1);
            row.CornerRadius = new CornerRadius(6);
            row.Padding = new Thickness(12, 8, 12, 8);
            row.Margin = new Thickness(0, 0, 0, 5);

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MinWidth = 56, SharedSizeGroup = "Pid" });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "Affinity" });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel nameSp = new StackPanel();
            nameSp.VerticalAlignment = VerticalAlignment.Center;
            nameSp.Margin = new Thickness(0, 0, 10, 0);
            Grid topLine = new Grid();
            topLine.HorizontalAlignment = HorizontalAlignment.Left;
            topLine.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topLine.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock exeTb = new TextBlock();
            exeTb.Text = info.ProcessName;
            exeTb.FontSize = 13;
            exeTb.FontWeight = FontWeights.SemiBold;
            exeTb.Foreground = WinUiControls.TextPrimary;
            FitRowText(exeTb);
            exeTb.TextWrapping = TextWrapping.Wrap;
            exeTb.LineHeight = 18;
            exeTb.MaxHeight = 36;
            topLine.Children.Add(exeTb);

            if (info.IsPreset)
            {
                Border pTag = WinUiControls.CreateBadge("已预设", "accent");
                pTag.Margin = new Thickness(8, 0, 0, 0);
                pTag.Padding = new Thickness(6, 1, 6, 1);
                Grid.SetColumn(pTag, 1);
                topLine.Children.Add(pTag);
            }
            nameSp.Children.Add(topLine);

            if (!string.IsNullOrEmpty(info.WindowTitle))
            {
                TextBlock titleTb = new TextBlock();
                titleTb.Text = info.WindowTitle;
                FitRowText(titleTb);
                titleTb.FontSize = 11;
                titleTb.Foreground = WinUiControls.TextTertiary;
                titleTb.Margin = new Thickness(0, 1, 0, 0);
                nameSp.Children.Add(titleTb);
            }
            Grid.SetColumn(nameSp, 0);
            g.Children.Add(nameSp);

            TextBlock pidTb = new TextBlock();
            pidTb.Text = info.Pid.ToString();
            pidTb.FontFamily = WinUiControls.MonoFont;
            pidTb.FontSize = 11.5;
            pidTb.Foreground = WinUiControls.TextTertiary;
            pidTb.VerticalAlignment = VerticalAlignment.Center;
            pidTb.HorizontalAlignment = HorizontalAlignment.Right;
            pidTb.Margin = new Thickness(0, 0, 12, 0);
            Grid.SetColumn(pidTb, 1);
            g.Children.Add(pidTb);

            string badgeKind = "idle";
            if (info.IsProtected || info.IsCircuitBroken) badgeKind = "shield";
            else if (info.Kind == AffinityKind.PCoreOnly || info.Kind == AffinityKind.PCorePrimary) badgeKind = "pcore";
            else if (info.Kind == AffinityKind.ECoreOnly) badgeKind = "ecore";
            else if (info.Kind == AffinityKind.Custom) badgeKind = "accent";

            Border badge = WinUiControls.CreateBadge(info.StatusText, badgeKind);
            badge.ToolTip = info.StatusText;
            badge.HorizontalAlignment = HorizontalAlignment.Center;
            badge.Margin = new Thickness(0, 0, 12, 0);
            badge.MinWidth = 72;
            badge.MaxWidth = 166;
            Grid.SetColumn(badge, 2);
            g.Children.Add(badge);

            StackPanel btns = new StackPanel();
            btns.Orientation = Orientation.Horizontal;
            btns.VerticalAlignment = VerticalAlignment.Center;

            Button bindBtn = WinUiControls.CreatePrimaryButton("绑大核", null, new Thickness(10, 4, 10, 4));
            bool canApply = !info.IsProtected && !info.IsCircuitBroken && _topology.AllCoreMask != 0 &&
                (_isDemoMode || !string.IsNullOrEmpty(info.InstanceKey));
            bindBtn.IsEnabled = canApply;
            bindBtn.Margin = new Thickness(0, 0, 6, 0);
            bindBtn.Click += delegate
            {
                if (_isDemoMode) return;
                _monitor.BindProcessToPCores(info.Pid, info.ProcessName, info.InstanceKey);
                RefreshRunningProcessesList();
            };
            btns.Children.Add(bindBtn);

            Button allBtn = WinUiControls.CreateSubtleButton("全核", null, new Thickness(8, 4, 8, 4));
            allBtn.IsEnabled = canApply;
            allBtn.Margin = new Thickness(0, 0, 6, 0);
            allBtn.Click += delegate
            {
                if (_isDemoMode) return;
                _monitor.RestoreProcessToAllCores(info.Pid, info.ProcessName, info.InstanceKey);
                RefreshRunningProcessesList();
            };
            btns.Children.Add(allBtn);

            Button presetBtn = WinUiControls.CreateSubtleButton(info.IsPreset ? "已添加" : "设为预设", null, new Thickness(8, 4, 8, 4));
            presetBtn.MinWidth = 72;
            presetBtn.IsEnabled = !info.IsProtected && !info.IsPreset;
            presetBtn.Click += delegate
            {
                AddPresetByName(info.ProcessName, string.IsNullOrEmpty(info.WindowTitle) ? info.BaseName : info.WindowTitle);
                RefreshRunningProcessesList();
            };
            btns.Children.Add(presetBtn);

            Grid.SetColumn(btns, 3);
            g.Children.Add(btns);

            row.Child = g;
            return row;
        }

        private void RefreshBackgroundRulesView()
        {
            if (_bgRulesPanel == null) return;
            TrimRows(_bgRulesPanel, _config.BackgroundRules.Count);

            for (int i = 0; i < _config.BackgroundRules.Count; i++)
            {
                BackgroundRuleItem rule = _config.BackgroundRules[i];
                RuleRow<BackgroundRuleItem> row = FindRow<BackgroundRuleItem>(_bgRulesPanel, i, rule.ProcessName, rule.DisplayName);
                if (row == null)
                {
                    row = BuildBackgroundRuleRow(rule);
                    _bgRulesPanel.Children.Insert(i, row);
                }
                row.Update(rule, rule.Enabled, rule.RuntimeStatusText, rule.RuntimeStatusKind);
                if (!object.Equals(row.Category.ToolTip, rule.Category))
                {
                    row.Category.ToolTip = rule.Category;
                    WinUiControls.UpdateBadge(row.Category, string.IsNullOrEmpty(rule.Category) ? "自定义" : rule.Category, "neutral");
                }
            }
        }

        private RuleRow<BackgroundRuleItem> BuildBackgroundRuleRow(BackgroundRuleItem rule)
        {
            RuleRow<BackgroundRuleItem> row = new RuleRow<BackgroundRuleItem>
                { Item = rule, ProcessName = rule.ProcessName, DisplayName = rule.DisplayName };
            row.Background = WinUiControls.SubtleItemBg;
            row.BorderBrush = WinUiControls.CardBorder;
            row.BorderThickness = new Thickness(1);
            row.CornerRadius = new CornerRadius(6);
            row.Padding = new Thickness(12, 8, 12, 8);
            row.Margin = new Thickness(0, 0, 0, 5);

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "Category" });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "Status" });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            CheckBox cb = WinUiControls.CreateFluentCheckBox(rule.Enabled, delegate(bool v)
            {
                if (row.Item.Enabled == v) return;
                row.Item.Enabled = v;
                SaveConfig();
                if (!_isDemoMode) _monitor.ReconcileRules();
            });
            row.EnabledBox = cb;
            Grid.SetColumn(cb, 0);
            g.Children.Add(cb);

            StackPanel nameSp = new StackPanel();
            nameSp.VerticalAlignment = VerticalAlignment.Center;
            nameSp.Margin = new Thickness(0, 0, 10, 0);
            TextBlock disp = new TextBlock();
            disp.Text = string.IsNullOrEmpty(rule.DisplayName) ? rule.ProcessName : rule.DisplayName;
            disp.FontSize = 13;
            disp.FontWeight = FontWeights.SemiBold;
            disp.Foreground = WinUiControls.TextPrimary;
            FitRowText(disp);
            nameSp.Children.Add(disp);

            TextBlock exe = new TextBlock();
            exe.Text = AntiCheatGuard.EnsureExeSuffix(rule.ProcessName);
            exe.FontFamily = WinUiControls.MonoFont;
            exe.FontSize = 11;
            exe.Foreground = WinUiControls.TextTertiary;
            FitRowText(exe);
            nameSp.Children.Add(exe);
            Grid.SetColumn(nameSp, 1);
            g.Children.Add(nameSp);

            Border catBadge = WinUiControls.CreateBadge(string.IsNullOrEmpty(rule.Category) ? "自定义" : rule.Category, "neutral");
            row.Category = catBadge;
            catBadge.Margin = new Thickness(0, 0, 10, 0);
            catBadge.MaxWidth = 110;
            catBadge.ToolTip = rule.Category;
            Grid.SetColumn(catBadge, 2);
            g.Children.Add(catBadge);

            Border stBadge = WinUiControls.CreateBadge("未运行", "idle");
            row.Status = stBadge;
            stBadge.Margin = new Thickness(0, 0, 10, 0);
            stBadge.MinWidth = 76;
            Grid.SetColumn(stBadge, 3);
            g.Children.Add(stBadge);

            Button delBtn = WinUiControls.CreateSubtleButton("移除", null, new Thickness(8, 3, 8, 3));
            delBtn.VerticalAlignment = VerticalAlignment.Center;
            delBtn.Click += delegate
            {
                _config.BackgroundRules.Remove(row.Item);
                SaveConfig();
                if (!_isDemoMode) _monitor.ReconcileRules();
                RefreshBackgroundRulesView();
            };
            Grid.SetColumn(delBtn, 4);
            g.Children.Add(delBtn);

            row.Child = g;
            return row;
        }

        private void RefreshLogsView()
        {
            if (_logPanel == null) return;
            _logPanel.Children.Clear();
            List<LogEntry> logs = _monitor.Logs;
            for (int i = 0; i < logs.Count; i++)
            {
                _logPanel.Children.Add(BuildLogLine(logs[i]));
            }
        }

        private UIElement BuildLogLine(LogEntry entry)
        {
            Grid sp = new Grid();
            sp.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sp.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sp.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            sp.Margin = new Thickness(0, 1.5, 0, 1.5);

            TextBlock timeTb = new TextBlock();
            timeTb.Text = "[" + entry.TimeText + "] ";
            timeTb.FontFamily = WinUiControls.MonoFont;
            timeTb.FontSize = 11;
            timeTb.Foreground = WinUiControls.TextTertiary;
            sp.Children.Add(timeTb);

            Brush fg = WinUiControls.TextSecondary;
            string prefix = "INFO";
            if (entry.Level == LogLevel.Success) { fg = WinUiControls.PCoreFg; prefix = "BIND"; }
            else if (entry.Level == LogLevel.Shield) { fg = WinUiControls.ShieldFg; prefix = "SAFE"; }
            else if (entry.Level == LogLevel.Warning) { fg = WinUiControls.ErrorFg; prefix = "WARN"; }

            TextBlock lvTb = new TextBlock();
            lvTb.Text = "[" + prefix + "] ";
            lvTb.FontFamily = WinUiControls.MonoFont;
            lvTb.FontSize = 11;
            lvTb.FontWeight = FontWeights.SemiBold;
            lvTb.Foreground = fg;
            Grid.SetColumn(lvTb, 1);
            sp.Children.Add(lvTb);

            TextBlock msgTb = new TextBlock();
            msgTb.Text = entry.Message;
            msgTb.FontFamily = WinUiControls.MainFont;
            msgTb.FontSize = 11.5;
            msgTb.Foreground = WinUiControls.TextPrimary;
            msgTb.TextWrapping = TextWrapping.Wrap;
            Grid.SetColumn(msgTb, 2);
            sp.Children.Add(msgTb);

            return sp;
        }

        // ==================== 交互操作 ====================
        private void BrowseAndAddPresetExe()
        {
            OpenFileDialog dlg = new OpenFileDialog();
            dlg.Title = "选择游戏主程序可执行文件 (.exe)";
            dlg.Filter = "可执行程序 (*.exe)|*.exe";
            if (dlg.ShowDialog(this) == true)
            {
                string fileName = Path.GetFileName(dlg.FileName);
                string display = Path.GetFileNameWithoutExtension(dlg.FileName);
                AddPresetByName(fileName, display);
            }
        }

        private void ShowAddPresetDialog()
        {
            Window dlg = new Window();
            dlg.Title = "手动添加游戏预设";
            dlg.Width = 400;
            dlg.SizeToContent = SizeToContent.Height;
            dlg.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            dlg.Owner = this;
            dlg.ResizeMode = ResizeMode.NoResize;
            dlg.Background = WinUiControls.BgFallback;
            dlg.Foreground = WinUiControls.TextPrimary;
            dlg.FontFamily = WinUiControls.MainFont;

            StackPanel sp = new StackPanel();
            sp.Margin = new Thickness(20);

            TextBlock l1 = new TextBlock();
            l1.Text = "进程文件名（如 cs2.exe 或 Cyberpunk2077.exe）";
            l1.FontSize = 12;
            l1.Foreground = WinUiControls.TextSecondary;
            l1.Margin = new Thickness(0, 0, 0, 6);
            sp.Children.Add(l1);

            TextBox exeBox = WinUiControls.CreateFluentTextBox("例如: cs2.exe");
            exeBox.Height = 32;
            sp.Children.Add(exeBox);

            TextBlock l2 = new TextBlock();
            l2.Text = "显示别名（可选）";
            l2.FontSize = 12;
            l2.Foreground = WinUiControls.TextSecondary;
            l2.Margin = new Thickness(0, 12, 0, 6);
            sp.Children.Add(l2);

            TextBox aliasBox = WinUiControls.CreateFluentTextBox("例如: 反恐精英 2");
            aliasBox.Height = 32;
            sp.Children.Add(aliasBox);

            StackPanel btns = new StackPanel();
            btns.Orientation = Orientation.Horizontal;
            btns.HorizontalAlignment = HorizontalAlignment.Right;
            btns.Margin = new Thickness(0, 18, 0, 0);

            Button cancelBtn = WinUiControls.CreateSubtleButton("取消", null, new Thickness(14, 5, 14, 5));
            cancelBtn.Margin = new Thickness(0, 0, 8, 0);
            cancelBtn.IsCancel = true;
            btns.Children.Add(cancelBtn);

            Button okBtn = WinUiControls.CreatePrimaryButton("添加并启用", null, new Thickness(14, 5, 14, 5));
            okBtn.IsDefault = true;
            okBtn.Click += delegate
            {
                if (AddPresetByName(exeBox.Text.Trim(), aliasBox.Text.Trim(), dlg))
                    dlg.DialogResult = true;
            };
            btns.Children.Add(okBtn);
            sp.Children.Add(btns);

            dlg.Content = sp;
            dlg.ShowDialog();
        }

        private static bool ValidateProcessInput(Window owner, string name)
        {
            if (AppConfig.ValidProcessName(name)) return true;
            MessageBox.Show(owner, "请填写进程文件名，例如 cs2.exe。请勿包含目录或通配符。", "无效进程名",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }

        private bool AddPresetByName(string exeName, string displayName, Window owner = null)
        {
            if (!ValidateProcessInput(owner ?? this, exeName)) return false;
            string norm = AntiCheatGuard.NormalizeProcessName(exeName);
            // 基名本身可能以 .exe 结尾，规范化后只补回最外层扩展名。
            string fileName = norm + ".exe";

            if (_guard.IsProtectedName(fileName))
            {
                _monitor.AddLog(LogLevel.Shield, string.Format("禁止添加受保护的系统/反作弊进程：{0}", fileName));
                MessageBox.Show(owner ?? this, "该进程属于反作弊组件或 Windows 系统核心进程，出于安全考虑已禁止加入绑定预设。", "安全拦截", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            for (int i = 0; i < _config.Presets.Count; i++)
            {
                if (string.Equals(AntiCheatGuard.NormalizeProcessName(_config.Presets[i].ProcessName), norm, StringComparison.OrdinalIgnoreCase))
                {
                    _config.Presets[i].Enabled = true;
                    SaveConfig();
                    if (!_isDemoMode) _monitor.ReconcileRules();
                    RefreshPresetsView();
                    return true;
                }
            }

            PresetItem item = new PresetItem();
            item.ProcessName = fileName;
            item.DisplayName = string.IsNullOrEmpty(displayName) ? norm : displayName;
            item.Enabled = true;
            _config.Presets.Add(item);
            SaveConfig();
            _monitor.AddLog(LogLevel.Info, string.Format("已添加游戏预设：{0} ({1})", item.DisplayName, item.ProcessName));
            if (!_isDemoMode) _monitor.ReconcileRules();
            RefreshPresetsView();
            UpdateStatsAndTray();
            return true;
        }

        private void BindPresetImmediately(PresetItem item)
        {
            string baseName = AntiCheatGuard.NormalizeProcessName(item.ProcessName);
            if (string.IsNullOrWhiteSpace(baseName) || _guard.IsProtectedName(item.ProcessName)) return;
            Process[] procs = null;
            try
            {
                procs = Process.GetProcessesByName(baseName);
                if (procs == null || procs.Length == 0)
                {
                    _monitor.AddLog(LogLevel.Warning, string.Format("{0} 当前未运行", item.ProcessName));
                    return;
                }
                for (int i = 0; i < procs.Length; i++)
                {
                    if (procs[i] != null) _monitor.BindProcessToPCores(procs[i].Id, item.ProcessName);
                }
            }
            catch (InvalidOperationException ex)
            {
                _monitor.AddLog(LogLevel.Warning, "进程查询失败，已跳过：" + ex.Message);
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                _monitor.AddLog(LogLevel.Warning, "进程查询失败，已跳过：" + ex.Message);
            }
            finally
            {
                ProcessMonitorService.DisposeProcessArray(procs);
            }
            _monitor.RunMonitorCycle();
        }

        private void AddCustomBackgroundRule()
        {
            if (_bgAddNameBox == null || !ValidateProcessInput(this, _bgAddNameBox.Text)) return;
            string norm = AntiCheatGuard.NormalizeProcessName(_bgAddNameBox.Text);
            string fileName = norm + ".exe";

            if (_guard.IsProtectedName(fileName))
            {
                _monitor.AddLog(LogLevel.Shield, string.Format("禁止压制受保护的系统/反作弊进程：{0}", fileName));
                MessageBox.Show(this, "该进程为系统关键链路或反作弊组件，压入小核可能导致卡顿爆音或异常，已自动拦截。", "安全豁免", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            for (int i = 0; i < _config.BackgroundRules.Count; i++)
            {
                if (string.Equals(AntiCheatGuard.NormalizeProcessName(_config.BackgroundRules[i].ProcessName), norm, StringComparison.OrdinalIgnoreCase))
                {
                    _bgAddNameBox.Text = string.Empty;
                    return;
                }
            }

            BackgroundRuleItem rule = new BackgroundRuleItem();
            rule.ProcessName = fileName;
            rule.DisplayName = norm;
            rule.Category = "自定义";
            rule.Enabled = true;
            _config.BackgroundRules.Add(rule);
            _bgAddNameBox.Text = string.Empty;
            SaveConfig();
            if (!_isDemoMode) _monitor.ReconcileRules();
            RefreshBackgroundRulesView();
            _monitor.AddLog(LogLevel.Info, string.Format("已新增后台压小核规则：{0}", rule.ProcessName));
        }

        private void StartForegroundBindCountdown()
        {
            if (_isDemoMode || _forceExit || _topology.AllCoreMask == 0) return;
            if (_fgCountdownTimer != null)
            {
                _fgCountdownTimer.Stop();
            }
            _fgCountdownLeft = 3;
            SetFgButtonText("请切回游戏 (" + _fgCountdownLeft + "s)");
            _fgCountdownTimer = new DispatcherTimer();
            _fgCountdownTimer.Interval = TimeSpan.FromSeconds(1);
            _fgCountdownTimer.Tick += delegate
            {
                _fgCountdownLeft--;
                if (_fgCountdownLeft <= 0)
                {
                    _fgCountdownTimer.Stop();
                    _fgCountdownTimer = null;
                    _monitor.BindForegroundWindowToPCores();
                    SetFgButtonText("3秒后绑前台窗口");
                    RefreshRunningProcessesList();
                }
                else
                {
                    SetFgButtonText("请切回游戏 (" + _fgCountdownLeft + "s)");
                }
            };
            _fgCountdownTimer.Start();
        }

        private void SetFgButtonText(string text)
        {
            if (_fgCountdownBtn == null) return;
            StackPanel sp = _fgCountdownBtn.Content as StackPanel;
            if (sp != null && sp.Children.Count > 1)
            {
                TextBlock tb = sp.Children[1] as TextBlock;
                if (tb != null) tb.Text = text;
            }
        }

        private void OnMonitorLogAdded(LogEntry entry)
        {
            // 同一轮巡检可能生成多条日志和状态事件。每批只重建一次当前视图。
            if (System.Threading.Interlocked.Exchange(ref _logRefreshPending, 1) != 0) return;
            PostToUi(delegate
            {
                System.Threading.Interlocked.Exchange(ref _logRefreshPending, 0);
                if (IsVisible && _currentTab == 3)
                {
                    RefreshLogsView();
                }
            });
        }

        private void OnMonitorStateUpdated()
        {
            if (System.Threading.Interlocked.Exchange(ref _stateRefreshPending, 1) != 0) return;
            PostToUi(delegate
            {
                System.Threading.Interlocked.Exchange(ref _stateRefreshPending, 0);
                if (IsVisible && _currentTab == 0) RefreshPresetsView();
                if (IsVisible && _currentTab == 2) RefreshBackgroundRulesView();
                UpdateStatsAndTray();
            });
        }

        private void OnMonitorNotify(string title, string message)
        {
            PostToUi(delegate
            {
                if (_tray != null) _tray.ShowBalloon(title, message);
            });
        }

        private void SaveConfig()
        {
            if (_monitorSummary != null) _monitorSummary.Text = MonitorSummaryText();
            if (_isDemoMode || string.IsNullOrEmpty(_configPath)) return;
            if (_config.LoadFailed)
            {
                // 启动时已记录日志。首次编辑再提示一次，避免每次勾选都弹窗。
                if (_loadFailureShown) return;
                _loadFailureShown = true;
                MessageBox.Show(this, _config.LoadWarning, "本次更改仅在当前会话生效", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!_config.Save(_configPath))
            {
                const string message = "无法保存 config.json，请检查程序目录的写入权限。本次更改仍在当前会话中生效。";
                _monitor.AddLog(LogLevel.Warning, message);
                MessageBox.Show(this, message, "配置保存失败", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private static string ShortenCpuName(string full)
        {
            if (string.IsNullOrEmpty(full)) return "CPU";
            int idx = full.IndexOf("Core(TM)", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                return "Intel " + full.Substring(idx + "Core(TM)".Length).Trim();
            }
            return full;
        }

        // ==================== 离屏渲染截图工具（用于审美验视与 README 预览图） ====================
        private void PrepareScreenshotLayout()
        {
            if (!IsVisible)
            {
                // 不创建桌面窗口，避免截图受当前鼠标位置和系统工作区大小影响。
                Size size = new Size(Width, Height);
                _rootFrame.Measure(size);
                _rootFrame.Arrange(new Rect(size));
            }
            _rootFrame.UpdateLayout();
            Dispatcher.Invoke(DispatcherPriority.Render, new Action(delegate { }));
        }

        public void CaptureTabScreenshot(int tabIndex, string outputPath)
        {
            SwitchTab(tabIndex);
            PrepareScreenshotLayout();

            int w = (int)Math.Max(1, Math.Round(_rootFrame.ActualWidth));
            int h = (int)Math.Max(1, Math.Round(_rootFrame.ActualHeight));
            DrawingVisual dv = new DrawingVisual();
            using (DrawingContext dc = dv.RenderOpen())
            {
                DrawScreenshotFrame(dc, w, h, 1);
            }
            SaveScreenshot(dv, w, h, outputPath);
        }

        public void CaptureCloseHoverPreview(string outputPath)
        {
            const int width = 560, height = 320;
            Style original = _closeCaptionBtn.Style;
            try
            {
                Style hover = new Style(typeof(Button), original);
                hover.Setters.Add(new Setter(Control.BackgroundProperty, WinUiControls.CloseHoverBg));
                hover.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White));
                _closeCaptionBtn.Style = hover;
                PrepareScreenshotLayout();

                double w = _rootFrame.ActualWidth;
                double h = _rootFrame.ActualHeight;
                DrawingVisual dv = new DrawingVisual();
                using (DrawingContext dc = dv.RenderOpen())
                {
                    dc.DrawRectangle(WinUiControls.BrushFromHex("#FFE6EAF0"), null, new Rect(0, 0, width, height));
                    // 直接以两倍比例绘制同一棵视觉树，保留矢量线条与 16 像素圆角。
                    dc.PushTransform(new TranslateTransform(width - 64 - 2 * w, 92));
                    dc.PushTransform(new ScaleTransform(2, 2));
                    DrawScreenshotFrame(dc, w, h, 0.5);
                    dc.Pop();
                    dc.Pop();
                }
                SaveScreenshot(dv, width, height, outputPath);
            }
            finally
            {
                _closeCaptionBtn.Style = original;
                UpdateLayout();
            }
        }

        private void DrawScreenshotFrame(DrawingContext dc, double w, double h, double stroke)
        {
            Rect bounds = new Rect(0, 0, w, h);
            dc.PushClip(new RectangleGeometry(bounds, 8, 8));
            LinearGradientBrush micaSim = new LinearGradientBrush(
                Color.FromRgb(240, 243, 249), Color.FromRgb(246, 247, 251),
                new Point(0, 0), new Point(1, 1));
            dc.DrawRectangle(micaSim, null, bounds);
            RadialGradientBrush glow = new RadialGradientBrush(
                Color.FromArgb(26, 0, 103, 192), Color.FromArgb(0, 0, 103, 192));
            dc.DrawEllipse(glow, null, new Point(w * 0.85, h * 0.08), w * 0.55, h * 0.5);

            VisualBrush vb = new VisualBrush { AutoLayoutContent = false, Visual = _rootFrame };
            vb.ViewboxUnits = BrushMappingMode.Absolute;
            vb.Viewbox = new Rect(0, 0, _rootFrame.ActualWidth, _rootFrame.ActualHeight);
            dc.DrawRectangle(vb, null, bounds);
            dc.Pop();

            // 描边居中于路径，内移半个笔宽使外缘与裁剪轮廓吻合。
            double inset = stroke / 2;
            dc.DrawRoundedRectangle(null, new Pen(WinUiControls.BrushFromHex("#22000000"), stroke),
                new Rect(inset, inset, w - stroke, h - stroke), 8 - inset, 8 - inset);
        }

        private static void SaveScreenshot(Visual visual, int w, int h, string outputPath)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath)));
            RenderTargetBitmap rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(visual);

            PngBitmapEncoder enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using (FileStream fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write))
            {
                enc.Save(fs);
            }
        }
    }
}
