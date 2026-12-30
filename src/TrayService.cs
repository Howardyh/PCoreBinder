using System;
using System.Drawing;
using System.Windows.Forms;

namespace PCoreBinder
{
    public class DarkColorTable : ProfessionalColorTable
    {
        public override Color MenuBorder { get { return Color.FromArgb(62, 62, 66); } }
        public override Color MenuItemBorder { get { return Color.FromArgb(76, 194, 255); } }
        public override Color MenuItemSelected { get { return Color.FromArgb(52, 52, 58); } }
        public override Color MenuStripGradientBegin { get { return Color.FromArgb(38, 38, 42); } }
        public override Color MenuStripGradientEnd { get { return Color.FromArgb(38, 38, 42); } }
        public override Color ToolStripDropDownBackground { get { return Color.FromArgb(38, 38, 42); } }
        public override Color ImageMarginGradientBegin { get { return Color.FromArgb(38, 38, 42); } }
        public override Color ImageMarginGradientMiddle { get { return Color.FromArgb(38, 38, 42); } }
        public override Color ImageMarginGradientEnd { get { return Color.FromArgb(38, 38, 42); } }
        public override Color SeparatorDark { get { return Color.FromArgb(66, 66, 72); } }
        public override Color SeparatorLight { get { return Color.FromArgb(38, 38, 42); } }
        public override Color CheckBackground { get { return Color.FromArgb(40, 76, 194, 255); } }
        public override Color CheckSelectedBackground { get { return Color.FromArgb(70, 76, 194, 255); } }
    }

    public class TrayService : IDisposable
    {
        private NotifyIcon _notifyIcon;
        private ToolStripMenuItem _autoMonitorItem;
        private Icon _icon;
        private readonly Font _normalFont = new Font("Microsoft YaHei UI", 9f);
        private readonly Font _boldFont = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);

        public event Action ShowRequested;
        public event Action ToggleAutoMonitorRequested;
        public event Action BindForegroundRequested;
        public event Action DemoteBackgroundRequested;
        public event Action RestoreAllRequested;
        public event Action ExitRequested;

        public TrayService(bool initialAutoMonitor)
        {
            _notifyIcon = new NotifyIcon();
            _icon = LoadAppIcon();
            _notifyIcon.Icon = _icon;
            _notifyIcon.Text = "PCoreBinder - 游戏大核助手";

            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Renderer = new ToolStripProfessionalRenderer(new DarkColorTable());
            menu.ForeColor = Color.White;
            menu.BackColor = Color.FromArgb(38, 38, 42);

            ToolStripMenuItem openItem = CreateItem("打开 PCoreBinder 主界面", true, delegate
            {
                if (ShowRequested != null) ShowRequested();
            });
            menu.Items.Add(openItem);
            menu.Items.Add(new ToolStripSeparator());

            _autoMonitorItem = CreateItem("后台自动监控预设游戏", false, delegate
            {
                if (ToggleAutoMonitorRequested != null) ToggleAutoMonitorRequested();
            });
            _autoMonitorItem.Checked = initialAutoMonitor;
            menu.Items.Add(_autoMonitorItem);

            menu.Items.Add(CreateItem("3 秒后绑定前台窗口到大核", false, delegate
            {
                if (BindForegroundRequested != null) BindForegroundRequested();
            }));

            menu.Items.Add(CreateItem("一键压制常见后台到小核", false, delegate
            {
                if (DemoteBackgroundRequested != null) DemoteBackgroundRequested();
            }));

            menu.Items.Add(CreateItem("按快照恢复全部托管进程", false, delegate
            {
                if (RestoreAllRequested != null) RestoreAllRequested();
            }));

            menu.Items.Add(new ToolStripSeparator());

            menu.Items.Add(CreateItem("彻底退出 PCoreBinder", false, delegate
            {
                if (ExitRequested != null) ExitRequested();
            }));

            _notifyIcon.ContextMenuStrip = menu;
            _notifyIcon.DoubleClick += delegate
            {
                if (ShowRequested != null) ShowRequested();
            };
            _notifyIcon.Visible = true;
        }

        private ToolStripMenuItem CreateItem(string text, bool bold, EventHandler onClick)
        {
            ToolStripMenuItem item = new ToolStripMenuItem(text);
            item.ForeColor = Color.White;
            item.Font = bold ? _boldFont : _normalFont;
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
            if (_icon != null)
            {
                _icon.Dispose();
                _icon = null;
            }
        }
    }
}
