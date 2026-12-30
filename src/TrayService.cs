using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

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

    public class TrayService : IDisposable
    {
        private NotifyIcon _notifyIcon;
        private ToolStripMenuItem _autoMonitorItem;
        private Icon _icon;
        private WinUiLightMenuRenderer _renderer;
        private readonly Font _normalFont = new Font("Microsoft YaHei UI", 9.25f, FontStyle.Regular);
        private readonly Font _boldFont = new Font("Microsoft YaHei UI", 9.25f, FontStyle.Bold);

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
            _notifyIcon = new NotifyIcon();
            _icon = LoadAppIcon();
            _notifyIcon.Icon = _icon;
            _notifyIcon.Text = "PCoreBinder - 游戏大核助手";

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
            _notifyIcon.DoubleClick += delegate
            {
                if (ShowRequested != null) ShowRequested();
            };
            _notifyIcon.Visible = true;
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
            string status = string.Format("PCoreBinder | {0} | 游戏:{1} 后台:{2}",
                autoMonitorEnabled ? "监控中" : "已暂停",
                boundGames,
                demotedBg);
            if (status.Length > 63)
            {
                status = status.Substring(0, 63);
            }
            _notifyIcon.Text = status;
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
            if (_notifyIcon != null)
            {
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
