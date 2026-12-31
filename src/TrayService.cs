using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Windows.Threading;

namespace PCoreBinder
{
    internal class TrayMenuIconMeta
    {
        public string Glyph { get; set; }
        public string CheckedGlyph { get; set; }
        public Color IconColor { get; set; }
        public Color UncheckedColor { get; set; }
        public bool IsDanger { get; set; }
    }

    public class WinUiLightColorTable : ProfessionalColorTable
    {
        private static readonly Color Surface = Color.FromArgb(250, 251, 253);
        private static readonly Color Border = Color.FromArgb(216, 220, 228);

        public override Color MenuBorder { get { return Border; } }
        public override Color MenuItemBorder { get { return Color.Transparent; } }
        public override Color MenuItemSelected { get { return Color.FromArgb(235, 240, 248); } }
        public override Color MenuStripGradientBegin { get { return Surface; } }
        public override Color MenuStripGradientEnd { get { return Surface; } }
        public override Color ToolStripDropDownBackground { get { return Surface; } }
        public override Color ImageMarginGradientBegin { get { return Surface; } }
        public override Color ImageMarginGradientMiddle { get { return Surface; } }
        public override Color ImageMarginGradientEnd { get { return Surface; } }
        public override Color SeparatorDark { get { return Color.FromArgb(229, 232, 238); } }
        public override Color SeparatorLight { get { return Surface; } }
        public override Color CheckBackground { get { return Color.Transparent; } }
        public override Color CheckSelectedBackground { get { return Color.Transparent; } }
    }

    public class WinUiLightMenuRenderer : ToolStripProfessionalRenderer
    {
        private static readonly Color SurfaceColor = Color.FromArgb(250, 251, 253);
        private static readonly Color OuterBorderColor = Color.FromArgb(216, 220, 228);
        private static readonly Color HoverFill = Color.FromArgb(235, 240, 248);
        private static readonly Color DangerHoverFill = Color.FromArgb(253, 236, 238);
        private static readonly Color AccentBlue = Color.FromArgb(0, 103, 192);
        private static readonly Color DangerText = Color.FromArgb(178, 36, 24);
        private static readonly Color NormalText = Color.FromArgb(26, 26, 30);
        private static readonly Color SeparatorColor = Color.FromArgb(229, 232, 238);

        private readonly Font _glyphFont;

        public WinUiLightMenuRenderer()
            : base(new WinUiLightColorTable())
        {
            RoundedEdges = false;
            _glyphFont = CreateFluentIconFont();
        }

        private static Font CreateFluentIconFont()
        {
            try
            {
                using (FontFamily ff = new FontFamily("Segoe Fluent Icons"))
                {
                    return new Font(ff, 10.5f, FontStyle.Regular);
                }
            }
            catch
            {
            }
            try
            {
                using (FontFamily ff = new FontFamily("Segoe MDL2 Assets"))
                {
                    return new Font(ff, 10.5f, FontStyle.Regular);
                }
            }
            catch
            {
            }
            return new Font("Segoe UI Symbol", 10f, FontStyle.Regular);
        }

        private static GraphicsPath CreateRoundedRect(Rectangle rect, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            int d = radius * 2;
            if (d > rect.Width) d = rect.Width;
            if (d > rect.Height) d = rect.Height;
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using (SolidBrush br = new SolidBrush(SurfaceColor))
            {
                e.Graphics.FillRectangle(br, e.AffectedBounds);
            }
        }

        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
        {
            using (SolidBrush br = new SolidBrush(SurfaceColor))
            {
                e.Graphics.FillRectangle(br, e.AffectedBounds);
            }
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            Rectangle r = new Rectangle(0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
            using (Pen pen = new Pen(OuterBorderColor, 1f))
            {
                e.Graphics.DrawRectangle(pen, r);
            }
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            ToolStripMenuItem mi = e.Item as ToolStripMenuItem;
            TrayMenuIconMeta meta = mi != null ? (mi.Tag as TrayMenuIconMeta) : null;
            bool isDanger = meta != null && meta.IsDanger;
            bool isChecked = mi != null && mi.Checked;

            if (e.Item.Selected && e.Item.Enabled)
            {
                Rectangle pill = new Rectangle(2, 1, e.Item.Width - 4, e.Item.Height - 2);
                using (GraphicsPath path = CreateRoundedRect(pill, 6))
                using (SolidBrush fill = new SolidBrush(isDanger ? DangerHoverFill : HoverFill))
                {
                    g.FillPath(fill, path);
                }
            }

            if (isChecked)
            {
                int barH = 14;
                int barY = (e.Item.Height - barH) / 2;
                Rectangle barRect = new Rectangle(4, barY, 3, barH);
                using (GraphicsPath barPath = CreateRoundedRect(barRect, 2))
                using (SolidBrush barBrush = new SolidBrush(AccentBlue))
                {
                    g.FillPath(barBrush, barPath);
                }
            }
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            // 勾选状态由左侧蓝色竖条与自定义 Fluent 图标呈现，避免默认传统对勾重影
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            Graphics g = e.Graphics;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            ToolStripMenuItem mi = e.Item as ToolStripMenuItem;
            TrayMenuIconMeta meta = mi != null ? (mi.Tag as TrayMenuIconMeta) : null;

            if (meta != null)
            {
                string glyph = (mi.Checked && !string.IsNullOrEmpty(meta.CheckedGlyph)) ? meta.CheckedGlyph : meta.Glyph;
                Color icColor = (mi.Checked || meta.UncheckedColor.IsEmpty) ? meta.IconColor : meta.UncheckedColor;
                Rectangle iconRect = new Rectangle(11, 0, 22, e.Item.Height);
                TextRenderer.DrawText(
                    g,
                    glyph,
                    _glyphFont,
                    iconRect,
                    icColor,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }

            Rectangle textRect = new Rectangle(36, 0, Math.Max(0, e.Item.Width - 48), e.Item.Height);
            Color textColor = NormalText;
            if (meta != null && meta.IsDanger && e.Item.Selected)
            {
                textColor = DangerText;
            }
            TextRenderer.DrawText(
                g,
                e.Text,
                e.TextFont,
                textRect,
                textColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using (Pen pen = new Pen(SeparatorColor, 1f))
            {
                e.Graphics.DrawLine(pen, 12, y, e.Item.Width - 12, y);
            }
        }

        public void DisposeResources()
        {
            if (_glyphFont != null)
            {
                _glyphFont.Dispose();
            }
        }
    }

    public sealed class TrayHoverSnapshot
    {
        public bool AutoMonitorEnabled { get; set; }
        public PowerPlanInfo PowerPlan { get; set; }
        public IList<string> ActivePCoreProcesses { get; set; }
    }

    public class TrayService : IDisposable
    {
        private static readonly FieldInfo IconWindowField = NotifyIconField("window");
        private static readonly FieldInfo IconIdField = NotifyIconField("id");
        private NotifyIcon _notifyIcon;
        private ToolStripMenuItem _autoMonitorItem;
        private Icon _icon;
        private WinUiLightMenuRenderer _renderer;
        private readonly Font _normalFont = new Font("Microsoft YaHei UI", 9.25f, FontStyle.Regular);
        private readonly Font _boldFont = new Font("Microsoft YaHei UI", 9.25f, FontStyle.Bold);
        private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
        private readonly DispatcherTimer _hoverDelay;
        private readonly DispatcherTimer _leaveTimer;
        private TrayHoverPopup _hoverPopup;
        private NativeMethods.POINT _pendingAnchor;
        private NativeMethods.POINT _lastIconPoint;
        private NativeMethods.RECT _lastIconRect;
        private bool _hasLastIconRect;
        private int _lastIconMove;
        private bool _disposed;

        public Func<TrayHoverSnapshot> HoverSnapshotProvider { get; set; }
        public bool IsPopupVisible
        {
            get { return !_disposed && _hoverPopup != null && _hoverPopup.IsShowing && _hoverPopup.IsVisible; }
        }

        public event Action ShowRequested;
        public event Action ToggleAutoMonitorRequested;
        public event Action BindForegroundRequested;
        public event Action DemoteBackgroundRequested;
        public event Action RestoreAllRequested;
        public event Action ExitRequested;

        public ContextMenuStrip Menu
        {
            get
            {
                return _notifyIcon != null ? _notifyIcon.ContextMenuStrip : null;
            }
        }

        public TrayService(bool initialAutoMonitor)
        {
            // NotifyIcon 的消息窗口和两个定时器都由 MainWindow 所在的 STA 线程创建和驱动。
            _hoverDelay = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher);
            _hoverDelay.Interval = TimeSpan.FromMilliseconds(120);
            _hoverDelay.Tick += ConfirmHover;
            _leaveTimer = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher);
            _leaveTimer.Interval = TimeSpan.FromMilliseconds(80);
            _leaveTimer.Tick += CheckPointer;
            _notifyIcon = new NotifyIcon();
            _icon = LoadAppIcon();
            _notifyIcon.Icon = _icon;
            _notifyIcon.Text = string.Empty;

            _renderer = new WinUiLightMenuRenderer();
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Renderer = _renderer;
            menu.ForeColor = Color.FromArgb(26, 26, 30);
            menu.BackColor = Color.FromArgb(250, 251, 253);
            menu.ShowImageMargin = true;
            menu.ShowCheckMargin = false;
            menu.Padding = new Padding(4, 6, 4, 6);
            menu.DropShadowEnabled = true;

            menu.HandleCreated += delegate
            {
                try
                {
                    int dark = 0;
                    NativeMethods.DwmSetWindowAttribute(menu.Handle, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
                    int round = NativeMethods.DWMWCP_ROUND;
                    NativeMethods.DwmSetWindowAttribute(menu.Handle, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
                }
                catch
                {
                }
            };

            ToolStripMenuItem openItem = CreateItem(
                "打开 PCoreBinder 主界面",
                true,
                new TrayMenuIconMeta { Glyph = "\uE8A7", IconColor = Color.FromArgb(0, 103, 192) },
                delegate { if (ShowRequested != null) ShowRequested(); });
            menu.Items.Add(openItem);
            menu.Items.Add(CreateSeparator());

            _autoMonitorItem = CreateItem(
                "后台自动监控预设游戏",
                false,
                new TrayMenuIconMeta
                {
                    Glyph = "\uE769",
                    CheckedGlyph = "\uE73E",
                    IconColor = Color.FromArgb(0, 103, 192),
                    UncheckedColor = Color.FromArgb(107, 114, 128)
                },
                delegate { if (ToggleAutoMonitorRequested != null) ToggleAutoMonitorRequested(); });
            _autoMonitorItem.Checked = initialAutoMonitor;
            menu.Items.Add(_autoMonitorItem);

            menu.Items.Add(CreateItem(
                "3 秒后绑定前台窗口到大核",
                false,
                new TrayMenuIconMeta { Glyph = "\uE945", IconColor = Color.FromArgb(15, 123, 15) },
                delegate { if (BindForegroundRequested != null) BindForegroundRequested(); }));

            menu.Items.Add(CreateItem(
                "一键压制常见后台到小核",
                false,
                new TrayMenuIconMeta { Glyph = "\uEC0A", IconColor = Color.FromArgb(91, 60, 196) },
                delegate { if (DemoteBackgroundRequested != null) DemoteBackgroundRequested(); }));

            menu.Items.Add(CreateItem(
                "按快照恢复全部托管进程",
                false,
                new TrayMenuIconMeta { Glyph = "\uE7A7", IconColor = Color.FromArgb(75, 85, 99) },
                delegate { if (RestoreAllRequested != null) RestoreAllRequested(); }));

            menu.Items.Add(CreateSeparator());

            menu.Items.Add(CreateItem(
                "彻底退出 PCoreBinder",
                false,
                new TrayMenuIconMeta { Glyph = "\uE7E8", IconColor = Color.FromArgb(196, 43, 28), IsDanger = true },
                delegate { if (ExitRequested != null) ExitRequested(); }));

            _notifyIcon.ContextMenuStrip = menu;
            menu.Opening += delegate { HidePopupImmediately(); };
            _notifyIcon.MouseMove += OnIconMouseMove;
            _notifyIcon.MouseDown += delegate { HidePopupImmediately(); };
            _notifyIcon.DoubleClick += delegate
            {
                HidePopupImmediately();
                if (!_disposed && ShowRequested != null) ShowRequested();
            };
            _notifyIcon.Visible = true;
        }

        private static bool Within(NativeMethods.POINT a, NativeMethods.POINT b, int radius)
        {
            long dx = (long)a.X - b.X, dy = (long)a.Y - b.Y;
            return dx * dx + dy * dy <= radius * radius;
        }

        private static FieldInfo NotifyIconField(string name)
        {
            try { return typeof(NotifyIcon).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic); }
            catch (System.Security.SecurityException) { return null; }
        }

        private bool IsIconVisible()
        {
            return !_disposed && !_dispatcher.HasShutdownStarted && _notifyIcon != null &&
                _notifyIcon.Visible && _notifyIcon.Icon != null;
        }

        private bool TryGetNotifyIconRect(out NativeMethods.RECT rect)
        {
            rect = new NativeMethods.RECT();
            if (!IsIconVisible() || IconWindowField == null || IconIdField == null) return false;
            try
            {
                NativeWindow window = IconWindowField.GetValue(_notifyIcon) as NativeWindow;
                object id = IconIdField.GetValue(_notifyIcon);
                if (window == null || window.Handle == IntPtr.Zero || !(id is int)) return false;
                NativeMethods.NOTIFYICONIDENTIFIER identifier = new NativeMethods.NOTIFYICONIDENTIFIER
                {
                    cbSize = (uint)Marshal.SizeOf(typeof(NativeMethods.NOTIFYICONIDENTIFIER)),
                    hWnd = window.Handle, uID = unchecked((uint)(int)id), guidItem = Guid.Empty
                };
                return NativeMethods.Shell_NotifyIconGetRect(ref identifier, out rect) == 0 &&
                    rect.Right > rect.Left && rect.Bottom > rect.Top;
            }
            catch (Exception)
            {
                // WinForms 私有实现或 Shell 不可用时，保留距离和时间判定。
                return false;
            }
        }

        internal static bool IsPointInRect(NativeMethods.POINT pt, NativeMethods.RECT rect)
        {
            return pt.X >= rect.Left && pt.X < rect.Right && pt.Y >= rect.Top && pt.Y < rect.Bottom;
        }

        internal static bool ShouldHideWithoutRect(NativeMethods.POINT cursor, NativeMethods.POINT last, uint elapsed)
        {
            return !Within(cursor, last, 16) || elapsed > 5000;
        }

        private bool RefreshIconRect()
        {
            NativeMethods.RECT rect;
            if (!TryGetNotifyIconRect(out rect)) return false;
            _lastIconRect = rect;
            _hasLastIconRect = true;
            return true;
        }

        private void OnIconMouseMove(object sender, MouseEventArgs e)
        {
            if (!IsIconVisible()) { HidePopupImmediately(); return; }
            if (Menu.Visible || Control.MouseButtons != MouseButtons.None || HoverSnapshotProvider == null) return;
            NativeMethods.POINT cursor;
            if (!NativeMethods.GetCursorPos(out cursor)) return;
            bool hasRect = RefreshIconRect();
            if (!hasRect && !IsPointInRect(cursor, _lastIconRect)) _hasLastIconRect = false;
            if (hasRect && !IsPointInRect(cursor, _lastIconRect))
            {
                HidePopupSmoothly();
                return;
            }
            _lastIconPoint = cursor;
            _lastIconMove = Environment.TickCount;
            if (IsPopupVisible || (_hoverDelay.IsEnabled && (hasRect || Within(cursor, _pendingAnchor, 28)))) return;
            _pendingAnchor = cursor;
            _hoverDelay.Stop();
            _hoverDelay.Start();
        }

        private void ConfirmHover(object sender, EventArgs e)
        {
            _hoverDelay.Stop();
            NativeMethods.POINT cursor;
            if (!IsIconVisible() || Menu.Visible || HoverSnapshotProvider == null ||
                !NativeMethods.GetCursorPos(out cursor)) return;
            RefreshIconRect();
            if (_hasLastIconRect ? !IsPointInRect(cursor, _lastIconRect) :
                !Within(cursor, _pendingAnchor, 28)) return;
            TrayHoverSnapshot snapshot = HoverSnapshotProvider();
            if (_disposed || snapshot == null) return;
            if (_hoverPopup == null)
            {
                _hoverPopup = new TrayHoverPopup();
                _hoverPopup.Closed += delegate { _hoverPopup = null; };
            }
            _hoverPopup.UpdateContent(snapshot.AutoMonitorEnabled, snapshot.PowerPlan, snapshot.ActivePCoreProcesses);
            _hoverPopup.ShowNearTray(cursor);
            if (IsPopupVisible) _leaveTimer.Start();
        }

        private void CheckPointer(object sender, EventArgs e)
        {
            NativeMethods.POINT cursor;
            if (!IsIconVisible() || !IsPopupVisible || !NativeMethods.GetCursorPos(out cursor))
            {
                HidePopupImmediately();
                return;
            }
            RefreshIconRect();
            bool left = _hasLastIconRect ? !IsPointInRect(cursor, _lastIconRect) :
                ShouldHideWithoutRect(cursor, _lastIconPoint, unchecked((uint)(Environment.TickCount - _lastIconMove)));
            if (left || !_hoverPopup.IsAnchorVisible) HidePopupSmoothly();
        }

        private void HidePopupSmoothly()
        {
            _hoverDelay.Stop();
            _leaveTimer.Stop();
            if (_hoverPopup != null) _hoverPopup.HideSmoothly();
        }

        private void HidePopupImmediately()
        {
            _hoverDelay.Stop();
            _leaveTimer.Stop();
            if (_hoverPopup != null) _hoverPopup.HideImmediately();
        }

        public void RefreshVisiblePopup()
        {
            if (!_dispatcher.CheckAccess())
            {
                if (!_dispatcher.HasShutdownStarted) _dispatcher.BeginInvoke(new Action(RefreshVisiblePopup));
                return;
            }
            if (!IsPopupVisible || HoverSnapshotProvider == null) return;
            TrayHoverSnapshot snapshot = HoverSnapshotProvider();
            if (snapshot != null && IsPopupVisible)
                _hoverPopup.UpdateContent(snapshot.AutoMonitorEnabled, snapshot.PowerPlan, snapshot.ActivePCoreProcesses);
        }

        private static ToolStripSeparator CreateSeparator()
        {
            ToolStripSeparator sep = new ToolStripSeparator();
            sep.AutoSize = false;
            sep.Height = 9;
            return sep;
        }

        private ToolStripMenuItem CreateItem(string text, bool bold, TrayMenuIconMeta meta, EventHandler onClick)
        {
            ToolStripMenuItem item = new ToolStripMenuItem(text);
            item.AutoSize = false;
            item.Width = 258;
            item.Height = 34;
            item.ForeColor = Color.FromArgb(26, 26, 30);
            item.Font = bold ? _boldFont : _normalFont;
            item.Tag = meta;
            item.Click += onClick;
            return item;
        }

        private Icon LoadAppIcon()
        {
            try
            {
                Icon icon = Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location);
                if (icon != null) return icon;
            }
            catch (ArgumentException) { }
            catch (System.ComponentModel.Win32Exception) { }
            return (Icon)SystemIcons.Application.Clone();
        }

        public void UpdateStatus(bool autoMonitorEnabled, int boundGames, int demotedBg)
        {
            if (_notifyIcon == null) return;
            if (_autoMonitorItem != null)
            {
                _autoMonitorItem.Checked = autoMonitorEnabled;
            }
            _notifyIcon.Text = string.Empty;
        }

        public void ShowBalloon(string title, string message)
        {
            try
            {
                if (_notifyIcon != null) _notifyIcon.ShowBalloonTip(2500, title, message, ToolTipIcon.Info);
            }
            catch
            {
            }
        }

        public void Dispose()
        {
            _dispatcher.VerifyAccess();
            if (_disposed) return;
            _disposed = true;
            HoverSnapshotProvider = null;
            HidePopupImmediately();
            _hoverDelay.Tick -= ConfirmHover;
            _leaveTimer.Tick -= CheckPointer;
            if (_hoverPopup != null) _hoverPopup.Close();
            if (_notifyIcon != null)
            {
                _notifyIcon.MouseMove -= OnIconMouseMove;
                ContextMenuStrip menu = _notifyIcon.ContextMenuStrip;
                // 即使菜单刚被隐藏也要结束 WinForms 菜单模式，再停止 WPF 消息循环。
                if (menu != null) menu.Close();
                _notifyIcon.Visible = false;
                _notifyIcon.ContextMenuStrip = null;
                _notifyIcon.Dispose();
                _notifyIcon = null;
                if (menu != null) menu.Dispose();
                _autoMonitorItem = null;
                _normalFont.Dispose();
                _boldFont.Dispose();
            }
            if (_renderer != null)
            {
                _renderer.DisposeResources();
                _renderer = null;
            }
            if (_icon != null)
            {
                _icon.Dispose();
                _icon = null;
            }
        }
    }
}
