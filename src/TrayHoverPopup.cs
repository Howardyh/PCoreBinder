using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using PixelRect = System.Drawing.Rectangle;
using Screen = System.Windows.Forms.Screen;

namespace PCoreBinder
{
    public sealed class TrayHoverPopup : Window
    {
        private readonly HoverCard _card = new HoverCard();
        private NativeMethods.POINT _anchor;
        private IntPtr _overflow;
        private int _animationVersion;
        private bool _stylesApplied;

        internal bool IsShowing { get; private set; }

        public TrayHoverPopup()
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            ShowActivated = false;
            ShowInTaskbar = false;
            Topmost = true;
            IsHitTestVisible = false;
            Focusable = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Opacity = 0;
            Content = _card;
            SizeChanged += delegate { if (IsShowing && IsVisible) PositionNearTray(); };
            DpiChanged += delegate
            {
                // 跨屏后等 WPF 更新设备变换，再按新屏幕的像素尺寸贴边。
                Dispatcher.BeginInvoke(new Action(delegate { if (IsShowing && IsVisible) PositionNearTray(); }));
            };
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            const int flags = NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE |
                NativeMethods.WS_EX_TRANSPARENT;
            long style = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
            NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(style | flags));
            _stylesApplied = (NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64() & flags) == flags;
        }

        public void UpdateContent(bool autoMonitorEnabled, PowerPlanInfo plan, IList<string> activeProcesses)
        {
            _card.UpdateContent(autoMonitorEnabled, plan, activeProcesses, MaxHeight);
        }

        public void ShowNearTray(NativeMethods.POINT anchorPt)
        {
            _anchor = anchorPt;
            new WindowInteropHelper(this).EnsureHandle();
            if (!_stylesApplied) return;
            bool animate = !IsShowing;
            IsShowing = true;
            ++_animationVersion;
            if (!IsVisible) Show();
            UpdateLayout();
            PositionNearTray();
            if (animate)
            {
                DoubleAnimation fade = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(120));
                fade.EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut };
                BeginAnimation(OpacityProperty, fade);
            }
        }

        private PixelRect OverflowBounds(IntPtr hwnd)
        {
            NativeMethods.RECT bounds;
            if (hwnd == IntPtr.Zero || !NativeMethods.IsWindowVisible(hwnd) ||
                !NativeMethods.GetWindowRect(hwnd, out bounds)) return PixelRect.Empty;
            PixelRect rect = PixelRect.FromLTRB(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
            return rect.Contains(_anchor.X, _anchor.Y) ? rect : PixelRect.Empty;
        }

        internal bool IsAnchorVisible
        {
            get { return _overflow == IntPtr.Zero || !OverflowBounds(_overflow).IsEmpty; }
        }

        private void PositionNearTray()
        {
            HwndSource source = PresentationSource.FromVisual(this) as HwndSource;
            if (source == null || source.CompositionTarget == null) return;
            Matrix toDevice = source.CompositionTarget.TransformToDevice;
            PixelRect work = Screen.FromPoint(new System.Drawing.Point(_anchor.X, _anchor.Y)).WorkingArea;
            double workDipHeight = work.Height / toDevice.M22;
            if (MaxHeight != workDipHeight)
            {
                MaxHeight = workDipHeight;
                _card.FitToHeight(workDipHeight);
                UpdateLayout();
            }
            int width = (int)Math.Ceiling(ActualWidth * toDevice.M11);
            int height = (int)Math.Ceiling(ActualHeight * toDevice.M22);
            _overflow = NativeMethods.FindWindow("NotifyIconOverflowWindow", null);
            PixelRect panel = OverflowBounds(_overflow);
            if (panel.IsEmpty)
            {
                _overflow = NativeMethods.FindWindow("TopLevelWindowForOverflowXamlIsland", null);
                panel = OverflowBounds(_overflow);
                if (panel.IsEmpty) _overflow = IntPtr.Zero;
            }
            Point pixel = CalculatePosition(_anchor, width, height, work, panel);
            Point dip = source.CompositionTarget.TransformFromDevice.Transform(pixel);
            Left = dip.X;
            Top = dip.Y;
        }

        internal static Point CalculatePosition(NativeMethods.POINT anchor, int width, int height,
            PixelRect work, PixelRect panel)
        {
            int x = anchor.X - width / 2;
            int y = Math.Min(work.Bottom, anchor.Y) - height;
            // 窗口本身已留出 12 DIP 投影间距。上方不足时优先避开溢出面板。
            if (!panel.IsEmpty)
            {
                y = panel.Top - height;
                if (y < work.Top)
                {
                    if (panel.Bottom + height <= work.Bottom) y = panel.Bottom;
                    else x = panel.Left - work.Left >= work.Right - panel.Right ? panel.Left - width : panel.Right;
                }
            }
            else if (y < work.Top)
                y = Math.Max(work.Top, anchor.Y);

            x = Math.Max(work.Left, Math.Min(x, work.Right - width));
            y = Math.Max(work.Top, Math.Min(y, work.Bottom - height));
            return new Point(x, y);
        }

        public void HideSmoothly()
        {
            if (!IsShowing) return;
            IsShowing = false;
            int version = ++_animationVersion;
            DoubleAnimation fade = new DoubleAnimation(Opacity, 0.0, TimeSpan.FromMilliseconds(90));
            fade.Completed += delegate
            {
                if (version == _animationVersion && !IsShowing) HideImmediately();
            };
            BeginAnimation(OpacityProperty, fade);
        }

        public void HideImmediately()
        {
            IsShowing = false;
            ++_animationVersion;
            BeginAnimation(OpacityProperty, null);
            Opacity = 0;
            if (IsVisible) Hide();
        }

        private static TextBlock Text(string value, double size, Brush color, FontWeight weight)
        {
            return new TextBlock
            {
                Text = value, FontFamily = WinUiControls.MainFont, FontSize = size, FontWeight = weight,
                Foreground = color, VerticalAlignment = VerticalAlignment.Center
            };
        }

        private static TextBlock IconGlyph(string glyph, double size, Brush color)
        {
            TextBlock icon = Text(glyph, size, color, FontWeights.Normal);
            icon.FontFamily = WinUiControls.IconFont;
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            return icon;
        }

        // 最后一列只分配剩余宽度，使徽章和进程名能按实际可用空间省略。
        private static DockPanel Row(params UIElement[] elements)
        {
            DockPanel row = new DockPanel();
            foreach (UIElement element in elements) row.Children.Add(element);
            return row;
        }

        public static void CaptureDemoScreenshot(string outputPath, bool autoMonitorEnabled,
            PowerPlanInfo plan, IList<string> activeProcesses)
        {
            const int width = 440, height = 340;
            Grid desktop = new Grid
            {
                Width = width, Height = height, ClipToBounds = true,
                Background = new LinearGradientBrush(Color.FromRgb(238, 246, 255), Color.FromRgb(179, 208, 250), 55)
            };
            // 桌面与任务栏均离屏绘制，不截取宿主桌面或通知。
            desktop.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M0,225 C85,132 118,210 262,79 C337,10 376,40 440,0 L440,340 L0,340 Z"),
                Fill = new LinearGradientBrush(Color.FromRgb(210, 233, 255), Color.FromRgb(104, 163, 244), 75)
            });
            desktop.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M0,275 C94,155 141,296 326,146 Q395,84 440,106 L440,340 L0,340 Z"),
                Fill = new LinearGradientBrush(Color.FromRgb(182, 216, 255), Color.FromRgb(80, 133, 238), 40)
            });

            HoverCard card = new HoverCard();
            card.UpdateContent(autoMonitorEnabled, plan, activeProcesses);
            desktop.Children.Add(new Viewbox
            {
                Child = card, StretchDirection = StretchDirection.DownOnly,
                VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 48)
            });

            StackPanel tray = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            tray.Children.Add(IconGlyph("\uE70E", 12, WinUiControls.TextPrimary));
            tray.Children.Add(new Border
            {
                Width = 32, Height = 36, CornerRadius = new CornerRadius(5), Margin = new Thickness(10, 0, 12, 0),
                Background = WinUiControls.BrushFromHex("#ABFFFFFF"), Child = WinUiControls.CreateLogoImage(18)
            });
            tray.Children.Add(Text("中", 13, WinUiControls.TextPrimary, FontWeights.Normal));
            foreach (string glyph in new string[] { "\uE701", "\uE767", "\uE83F" })
            {
                TextBlock icon = IconGlyph(glyph, 15, WinUiControls.TextPrimary);
                icon.Margin = new Thickness(10, 0, 0, 0);
                tray.Children.Add(icon);
            }
            TextBlock clock = Text(DateTime.Now.ToString("HH:mm\nyyyy/M/d"), 12, WinUiControls.TextPrimary, FontWeights.Normal);
            clock.TextAlignment = TextAlignment.Right;
            clock.Margin = new Thickness(15, 0, 18, 0);
            tray.Children.Add(clock);
            desktop.Children.Add(new Border
            {
                Height = 48, VerticalAlignment = VerticalAlignment.Bottom,
                Background = WinUiControls.BrushFromHex("#E8F4F8FF"), BorderBrush = Brushes.White,
                BorderThickness = new Thickness(0, 1, 0, 0), Child = tray
            });

            desktop.Measure(new Size(width, height));
            desktop.Arrange(new Rect(0, 0, width, height));
            desktop.UpdateLayout();
            RenderTargetBitmap bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(desktop);
            PngBitmapEncoder encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (FileStream stream = File.Create(outputPath)) encoder.Save(stream);
        }

        internal sealed class HoverCard : Border
        {
            private readonly Border _monitor = WinUiControls.CreateBadge("监控中", "pcore");
            private readonly Border _plan = WinUiControls.CreateBadge(string.Empty, "accent");
            private readonly TextBlock _count = Text(string.Empty, 11, WinUiControls.TextTertiary, FontWeights.Normal);
            private readonly StackPanel _processes = new StackPanel();
            private List<string> _lastProcesses;

            internal HoverCard()
            {
                Width = 284;
                Margin = new Thickness(12);
                Padding = new Thickness(14, 12, 14, 12);
                CornerRadius = new CornerRadius(10);
                Background = WinUiControls.BrushFromHex("#FCFAFBFD");
                BorderBrush = WinUiControls.BrushFromHex("#1F000000");
                BorderThickness = new Thickness(1);
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black, BlurRadius = 18, ShadowDepth = 4, Direction = 270, Opacity = 0.16
                };

                StackPanel body = new StackPanel();
                TextBlock title = Text("PCoreBinder", 13, WinUiControls.TextPrimary, FontWeights.SemiBold);
                title.Margin = new Thickness(7, 0, 0, 0);
                _monitor.HorizontalAlignment = HorizontalAlignment.Right;
                body.Children.Add(Row(WinUiControls.CreateLogoImage(18), title, _monitor));
                body.Children.Add(new Border
                {
                    Height = 1, Background = WinUiControls.DividerBrush, Margin = new Thickness(0, 9, 0, 9)
                });
                body.Children.Add(PowerRow());
                _count.HorizontalAlignment = HorizontalAlignment.Right;
                DockPanel heading = Row(Text("大核绑定已生效", 11.5, WinUiControls.TextSecondary, FontWeights.SemiBold), _count);
                heading.Margin = new Thickness(0, 10, 0, 6);
                body.Children.Add(heading);
                body.Children.Add(_processes);
                Child = body;
            }

            private Border PowerRow()
            {
                Border icon = new Border
                {
                    Width = 24, Height = 24, CornerRadius = new CornerRadius(6), Background = WinUiControls.AccentSoftBg,
                    Child = IconGlyph("\uE945", 12.5, WinUiControls.Accent)
                };
                TextBlock label = Text("当前电源计划", 12, WinUiControls.TextSecondary, FontWeights.Normal);
                label.Margin = new Thickness(8, 0, 8, 0);
                _plan.MaxWidth = 136;
                _plan.HorizontalAlignment = HorizontalAlignment.Right;
                ((TextBlock)_plan.Child).TextTrimming = TextTrimming.CharacterEllipsis;
                return new Border
                {
                    CornerRadius = new CornerRadius(7), Background = WinUiControls.SubtleItemBg,
                    BorderBrush = WinUiControls.BrushFromHex("#0F000000"), BorderThickness = new Thickness(1),
                    Padding = new Thickness(10, 7, 10, 7), Child = Row(icon, label, _plan)
                };
            }

            private static Border ProcessRow(string name, bool last)
            {
                Ellipse dot = new Ellipse
                {
                    Width = 6, Height = 6, Fill = WinUiControls.PCoreFg, VerticalAlignment = VerticalAlignment.Center
                };
                TextBlock label = Text(name, 12.5, WinUiControls.TextPrimary, FontWeights.Medium);
                label.TextTrimming = TextTrimming.CharacterEllipsis;
                label.Margin = new Thickness(8, 0, 0, 0);
                return new Border
                {
                    CornerRadius = new CornerRadius(6), Background = WinUiControls.BrushFromHex("#78E6F5E6"),
                    BorderBrush = WinUiControls.BrushFromHex("#669ED89E"), BorderThickness = new Thickness(1),
                    Padding = new Thickness(9, 6, 9, 6), Margin = new Thickness(0, 0, 0, last ? 0 : 4),
                    Child = Row(dot, label)
                };
            }

            internal void UpdateContent(bool enabled, PowerPlanInfo plan, IList<string> processes, double height = double.PositiveInfinity)
            {
                WinUiControls.UpdateBadge(_monitor, enabled ? "监控中" : "已暂停", enabled ? "pcore" : "neutral");
                WinUiControls.UpdateBadge(_plan, plan.FriendlyName, plan.BadgeKind);
                if (_lastProcesses != null && _lastProcesses.SequenceEqual(processes)) return;
                _lastProcesses = new List<string>(processes);
                _count.Text = processes.Count + " 项";
                FitToHeight(height);
            }

            internal int FitToHeight(double height)
            {
                if (_lastProcesses == null) return 0;
                for (int shown = Math.Min(_lastProcesses.Count, 5); ; shown--)
                {
                    RenderProcesses(_lastProcesses, shown);
                    Child.InvalidateMeasure();
                    InvalidateMeasure();
                    Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    if (DesiredSize.Height <= height || shown == 0) return shown;
                }
            }

            private void RenderProcesses(IList<string> processes, int shown)
            {
                _processes.Children.Clear();
                if (processes.Count == 0)
                {
                    TextBlock empty = Text("当前暂无大核绑定生效的进程", 12, WinUiControls.TextTertiary, FontWeights.Normal);
                    empty.Margin = new Thickness(6, 0, 0, 0);
                    _processes.Children.Add(new Border
                    {
                        CornerRadius = new CornerRadius(6), Background = WinUiControls.SubtleItemBg,
                        Padding = new Thickness(10, 8, 10, 8),
                        Child = Row(IconGlyph("\uE946", 12, WinUiControls.TextTertiary), empty)
                    });
                    return;
                }
                for (int i = 0; i < shown; i++)
                    _processes.Children.Add(ProcessRow(processes[i], i == shown - 1));
                if (processes.Count > shown)
                {
                    TextBlock more = Text(string.Format("及其他 {0} 个已生效进程…", processes.Count - shown),
                        11.5, WinUiControls.TextSecondary, FontWeights.Normal);
                    more.Margin = new Thickness(0, 4, 0, 0);
                    _processes.Children.Add(more);
                }
            }
        }
    }
}
