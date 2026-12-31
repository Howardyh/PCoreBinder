using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace PCoreBinder
{
    public enum CaptionButtonKind { Minimize, Maximize, Restore, Close }

    public static class WinUiControls
    {
        // 主字体与图标字体
        public static readonly FontFamily MainFont = new FontFamily("Segoe UI Variable Display, Segoe UI, Microsoft YaHei UI");
        public static readonly FontFamily IconFont = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        public static readonly FontFamily MonoFont = new FontFamily("Cascadia Mono, Consolas");

        // WinUI 3 Light Fluent 色彩 Token（Windows 11 官方浅色云母规范）
        public static readonly SolidColorBrush BgFallback = BrushFromHex("#FFF3F3F3");
        public static readonly SolidColorBrush NavPaneBg = BrushFromHex("#78F3F3F3");
        public static readonly SolidColorBrush ContentWellBg = BrushFromHex("#D8F9FAFC");
        public static readonly SolidColorBrush CardSurface = BrushFromHex("#F2FFFFFF");
        public static readonly SolidColorBrush CardSurfaceHover = BrushFromHex("#FFFFFFFF");
        public static readonly SolidColorBrush CardBorder = BrushFromHex("#16000000");
        public static readonly SolidColorBrush SubtleItemBg = BrushFromHex("#FFF5F7FA");
        public static readonly SolidColorBrush SubtleItemHover = BrushFromHex("#FFECEFF4");
        public static readonly SolidColorBrush DividerBrush = BrushFromHex("#14000000");

        public static readonly SolidColorBrush TextPrimary = BrushFromHex("#E4000000");
        public static readonly SolidColorBrush TextSecondary = BrushFromHex("#9E000000");
        public static readonly SolidColorBrush TextTertiary = BrushFromHex("#72000000");

        public static readonly SolidColorBrush Accent = BrushFromHex("#FF0067C0");
        public static readonly SolidColorBrush AccentHover = BrushFromHex("#FF1874C4");
        public static readonly SolidColorBrush AccentPressed = BrushFromHex("#FF0057A3");
        // 浅色主题下主强调按钮/开启开关圆点/勾选对勾使用纯白文字与图元（保留字段名兼容调用方）
        public static readonly SolidColorBrush AccentDarkText = BrushFromHex("#FFFFFFFF");
        public static readonly SolidColorBrush AccentSoftBg = BrushFromHex("#140067C0");
        public static readonly SolidColorBrush AccentSoftBorder = BrushFromHex("#330067C0");

        // 浅色高对比度语义状态色
        public static readonly SolidColorBrush PCoreFg = BrushFromHex("#FF0F7B0F");
        public static readonly SolidColorBrush PCoreBg = BrushFromHex("#FFE6F5E6");
        public static readonly SolidColorBrush PCoreBorder = BrushFromHex("#FF9ED89E");

        public static readonly SolidColorBrush ECoreFg = BrushFromHex("#FF5B3CC4");
        public static readonly SolidColorBrush ECoreBg = BrushFromHex("#FFF1EEFC");
        public static readonly SolidColorBrush ECoreBorder = BrushFromHex("#FFC8BAF5");

        public static readonly SolidColorBrush ShieldFg = BrushFromHex("#FF9A5B00");
        public static readonly SolidColorBrush ShieldBg = BrushFromHex("#FFFFF4CE");
        public static readonly SolidColorBrush ShieldBorder = BrushFromHex("#FFF1CF7A");

        public static readonly SolidColorBrush NeutralFg = BrushFromHex("#FF525760");
        public static readonly SolidColorBrush NeutralBg = BrushFromHex("#FFEEF0F4");
        public static readonly SolidColorBrush NeutralBorder = BrushFromHex("#FFD6DBE3");

        public static readonly SolidColorBrush ErrorFg = BrushFromHex("#FFC42B1C");
        public static readonly SolidColorBrush ErrorBg = BrushFromHex("#FFFDE7E9");
        public static readonly SolidColorBrush CloseHoverBg = BrushFromHex("#FFC42B1C");

        public static readonly SolidColorBrush SubtleButtonBg = BrushFromHex("#FFFDFDFE");
        public static readonly SolidColorBrush SubtleButtonHover = BrushFromHex("#FFF2F4F8");
        public static readonly SolidColorBrush SubtleButtonPressed = BrushFromHex("#FFE6E9EF");
        public static readonly SolidColorBrush SubtleButtonBorder = BrushFromHex("#24000000");

        public static SolidColorBrush BrushFromHex(string hex)
        {
            Color c = (Color)ColorConverter.ConvertFromString(hex);
            SolidColorBrush b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        public static Border CreateCard(UIElement child, Thickness padding, Thickness margin)
        {
            Border b = new Border();
            b.Background = CardSurface;
            b.BorderBrush = CardBorder;
            b.BorderThickness = new Thickness(1);
            b.CornerRadius = new CornerRadius(8);
            b.Padding = padding;
            b.Margin = margin;
            b.Child = child;
            return b;
        }

        public static Border CreateSettingsCard(string iconGlyph, string title, string subtitle, UIElement rightElement, Brush iconColor)
        {
            TextBlock subtitleBlock;
            return CreateSettingsCard(iconGlyph, title, subtitle, rightElement, iconColor, out subtitleBlock);
        }

        public static Border CreateSettingsCard(string iconGlyph, string title, string subtitle, UIElement rightElement, Brush iconColor, out TextBlock subtitleBlock)
        {
            Grid grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Border iconBox = new Border();
            iconBox.Width = 28;
            iconBox.Height = 28;
            iconBox.CornerRadius = new CornerRadius(6);
            iconBox.Background = BrushFromHex("#0C000000");
            iconBox.HorizontalAlignment = HorizontalAlignment.Left;
            iconBox.VerticalAlignment = VerticalAlignment.Center;
            TextBlock icon = new TextBlock();
            icon.Text = iconGlyph;
            icon.FontFamily = IconFont;
            icon.FontSize = 14;
            icon.Foreground = iconColor != null ? iconColor : Accent;
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            icon.VerticalAlignment = VerticalAlignment.Center;
            iconBox.Child = icon;
            Grid.SetColumn(iconBox, 0);
            grid.Children.Add(iconBox);

            StackPanel textStack = new StackPanel();
            textStack.VerticalAlignment = VerticalAlignment.Center;
            textStack.Margin = new Thickness(4, 0, 14, 0);

            TextBlock titleTb = new TextBlock();
            titleTb.Text = title;
            titleTb.FontFamily = MainFont;
            titleTb.FontSize = 13.5;
            titleTb.FontWeight = FontWeights.SemiBold;
            titleTb.Foreground = TextPrimary;
            titleTb.TextWrapping = TextWrapping.Wrap;
            textStack.Children.Add(titleTb);

            subtitleBlock = null;
            if (!string.IsNullOrEmpty(subtitle))
            {
                TextBlock subTb = new TextBlock();
                subtitleBlock = subTb;
                subTb.Text = subtitle;
                subTb.FontFamily = MainFont;
                subTb.FontSize = 11.5;
                subTb.Foreground = TextSecondary;
                subTb.TextWrapping = TextWrapping.Wrap;
                subTb.Margin = new Thickness(0, 2, 0, 0);
                textStack.Children.Add(subTb);
            }

            Grid.SetColumn(textStack, 1);
            grid.Children.Add(textStack);

            if (rightElement != null)
            {
                FrameworkElement fe = rightElement as FrameworkElement;
                if (fe != null)
                {
                    fe.VerticalAlignment = VerticalAlignment.Center;
                }
                Grid.SetColumn(rightElement, 2);
                grid.Children.Add(rightElement);
            }

            return CreateCard(grid, new Thickness(16, 10, 16, 10), new Thickness(0, 0, 0, 8));
        }

        public static Border CreateBadge(string text, string kind)
        {
            Border badge = new Border();
            badge.BorderThickness = new Thickness(1);
            badge.CornerRadius = new CornerRadius(10);
            badge.Padding = new Thickness(8, 2.5, 8, 2.5);
            badge.VerticalAlignment = VerticalAlignment.Center;

            TextBlock tb = new TextBlock();
            tb.FontFamily = MainFont;
            tb.FontSize = 11;
            tb.FontWeight = FontWeights.Medium;
            tb.TextTrimming = TextTrimming.CharacterEllipsis;
            tb.HorizontalAlignment = HorizontalAlignment.Center;
            tb.VerticalAlignment = VerticalAlignment.Center;
            badge.Child = tb;
            UpdateBadge(badge, text, kind);
            return badge;
        }

        internal static void UpdateBadge(Border badge, string text, string kind)
        {
            Brush fg = NeutralFg;
            Brush bg = NeutralBg;
            Brush bd = NeutralBorder;

            if (kind == "pcore")
            {
                fg = PCoreFg; bg = PCoreBg; bd = PCoreBorder;
            }
            else if (kind == "ecore")
            {
                fg = ECoreFg; bg = ECoreBg; bd = ECoreBorder;
            }
            else if (kind == "shield" || kind == "waiting")
            {
                fg = ShieldFg; bg = ShieldBg; bd = ShieldBorder;
            }
            else if (kind == "accent")
            {
                fg = Accent; bg = AccentSoftBg; bd = AccentSoftBorder;
            }
            else if (kind == "error")
            {
                fg = ErrorFg; bg = ErrorBg; bd = ErrorFg;
            }

            TextBlock tb = (TextBlock)badge.Child;
            if (tb.Text != text) tb.Text = text;
            if (tb.Foreground != fg) tb.Foreground = fg;
            if (badge.Background != bg) badge.Background = bg;
            if (badge.BorderBrush != bd) badge.BorderBrush = bd;
        }

        public static Button CreatePrimaryButton(string text, string iconGlyph, Thickness padding)
        {
            Button btn = new Button();
            btn.Content = BuildButtonContent(iconGlyph, text);
            btn.Style = BuildFluentButtonStyle(Accent, AccentHover, AccentPressed, AccentDarkText, Accent, new CornerRadius(5), padding);
            btn.Cursor = Cursors.Hand;
            return btn;
        }

        public static Button CreateSubtleButton(string text, string iconGlyph, Thickness padding)
        {
            Button btn = new Button();
            btn.Content = BuildButtonContent(iconGlyph, text);
            btn.Style = BuildFluentButtonStyle(
                SubtleButtonBg,
                SubtleButtonHover,
                SubtleButtonPressed,
                TextPrimary,
                SubtleButtonBorder,
                new CornerRadius(5),
                padding);
            btn.Cursor = Cursors.Hand;
            return btn;
        }

        public static Button CreateECoreButton(string text, string iconGlyph, Thickness padding)
        {
            Button btn = new Button();
            btn.Content = BuildButtonContent(iconGlyph, text);
            btn.Style = BuildFluentButtonStyle(
                BrushFromHex("#FF6344F5"),
                BrushFromHex("#FF7357F7"),
                BrushFromHex("#FF5134DB"),
                BrushFromHex("#FFFFFFFF"),
                BrushFromHex("#FF6344F5"),
                new CornerRadius(5),
                padding);
            btn.Cursor = Cursors.Hand;
            return btn;
        }

        private static readonly Style CaptionActive = BuildCaptionStyle(false, true);
        private static readonly Style CaptionInactive = BuildCaptionStyle(false, false);
        private static readonly Style CloseActive = BuildCaptionStyle(true, true);
        private static readonly Style CloseInactive = BuildCaptionStyle(true, false);

        private static Style BuildCaptionStyle(bool close, bool active)
        {
            // 常态颜色只设在 Style 上，按下触发器排在悬停之后，二者同时生效时按下优先。
            Style style = new Style(typeof(Button));
            style.Setters.Add(new Setter(Control.ForegroundProperty, active ? TextPrimary : BrushFromHex("#60000000")));
            style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));

            Trigger hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Control.BackgroundProperty, close ? CloseHoverBg : BrushFromHex("#0F000000")));
            hover.Setters.Add(new Setter(Control.ForegroundProperty, close ? Brushes.White : TextPrimary));
            style.Triggers.Add(hover);

            Trigger pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            pressed.Setters.Add(new Setter(Control.BackgroundProperty, BrushFromHex(close ? "#FFB2271A" : "#19000000")));
            pressed.Setters.Add(new Setter(Control.ForegroundProperty, close ? Brushes.White : TextSecondary));
            style.Triggers.Add(pressed);
            return style;
        }

        public static Button CreateCaptionButton(CaptionButtonKind kind, CornerRadius cornerRadius)
        {
            Button button = new Button
            {
                Width = 46, Height = 36, Margin = new Thickness(0), Padding = new Thickness(0),
                BorderThickness = new Thickness(0), Focusable = false,
                UseLayoutRounding = true, SnapsToDevicePixels = true
            };
            FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border), "RootBorder");
            border.SetValue(FrameworkElement.WidthProperty, 46.0);
            border.SetValue(FrameworkElement.HeightProperty, 36.0);
            border.SetValue(Border.BorderThicknessProperty, new Thickness(0));
            border.SetValue(FrameworkElement.UseLayoutRoundingProperty, true);
            border.SetValue(UIElement.SnapsToDevicePixelsProperty, true);
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.CornerRadiusProperty, new TemplateBindingExtension(Border.CornerRadiusProperty));
            FrameworkElementFactory presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            // 只对按钮和底色取整，保留图标的半 DIP 描边和几何中心。
            presenter.SetValue(FrameworkElement.UseLayoutRoundingProperty, false);
            presenter.SetValue(UIElement.SnapsToDevicePixelsProperty, false);
            presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(presenter);
            button.Template = new ControlTemplate(typeof(Button)) { VisualTree = border };
            UpdateCaptionButtonVisual(button, kind, cornerRadius, true);
            return button;
        }

        public static void UpdateCaptionButtonVisual(Button button, CaptionButtonKind kind,
            CornerRadius cornerRadius, bool isWindowActive)
        {
            button.Style = kind == CaptionButtonKind.Close
                ? (isWindowActive ? CloseActive : CloseInactive)
                : (isWindowActive ? CaptionActive : CaptionInactive);
            button.SetValue(Border.CornerRadiusProperty, cornerRadius);

            Canvas current = button.Content as Canvas;
            if (current != null && object.Equals(current.Tag, kind)) return;
            Canvas canvas = new Canvas
            {
                Width = 10, Height = 10, Tag = kind, IsHitTestVisible = false,
                UseLayoutRounding = false, SnapsToDevicePixels = false
            };
            System.Windows.Shapes.Path path = new System.Windows.Shapes.Path { StrokeThickness = 1.0 };
            path.SetBinding(Shape.StrokeProperty, new Binding("Foreground") { Source = button });
            switch (kind)
            {
                case CaptionButtonKind.Minimize:
                    button.ToolTip = "最小化";
                    path.Data = Geometry.Parse("M 0,5 L 10,5");
                    RenderOptions.SetEdgeMode(path, EdgeMode.Aliased);
                    break;
                case CaptionButtonKind.Maximize:
                    button.ToolTip = "最大化";
                    path.Data = new RectangleGeometry(new Rect(0.5, 0.5, 9, 9), 0.75, 0.75);
                    break;
                case CaptionButtonKind.Restore:
                    button.ToolTip = "向下还原";
                    GeometryGroup restore = new GeometryGroup();
                    restore.Children.Add(new RectangleGeometry(new Rect(0.5, 2.5, 7.5, 7.0)));
                    restore.Children.Add(Geometry.Parse("M 2.5,2.5 L 2.5,0.5 L 9.5,0.5 L 9.5,7.5 L 8.0,7.5"));
                    path.Data = restore;
                    break;
                case CaptionButtonKind.Close:
                    button.ToolTip = "关闭";
                    path.StrokeThickness = 1.15;
                    path.StrokeStartLineCap = PenLineCap.Round;
                    path.StrokeEndLineCap = PenLineCap.Round;
                    path.Data = Geometry.Parse("M 0.5,0.5 L 9.5,9.5 M 9.5,0.5 L 0.5,9.5");
                    break;
                default:
                    throw new ArgumentOutOfRangeException("kind");
            }
            canvas.Children.Add(path);
            button.Content = canvas;
        }

        // 文字和图标继承按钮样式的 Foreground，切换选中样式时同时更新。
        private static UIElement BuildButtonContent(string iconGlyph, string text)
        {
            StackPanel sp = new StackPanel();
            sp.Orientation = Orientation.Horizontal;
            sp.HorizontalAlignment = HorizontalAlignment.Center;
            sp.VerticalAlignment = VerticalAlignment.Center;

            if (!string.IsNullOrEmpty(iconGlyph))
            {
                TextBlock ic = new TextBlock();
                ic.Text = iconGlyph;
                ic.FontFamily = IconFont;
                ic.FontSize = 13;
                ic.VerticalAlignment = VerticalAlignment.Center;
                ic.Margin = new Thickness(0, 0, string.IsNullOrEmpty(text) ? 0 : 6, 0);
                sp.Children.Add(ic);
            }

            if (!string.IsNullOrEmpty(text))
            {
                TextBlock tb = new TextBlock();
                tb.Text = text;
                tb.FontFamily = MainFont;
                tb.FontSize = 12.5;
                tb.FontWeight = FontWeights.SemiBold;
                tb.VerticalAlignment = VerticalAlignment.Center;
                sp.Children.Add(tb);
            }

            return sp;
        }

        public static Style BuildFluentButtonStyle(Brush normalBg, Brush hoverBg, Brush pressBg, Brush fg, Brush borderBg, CornerRadius radius, Thickness padding)
        {
            Style style = new Style(typeof(Button));
            style.Setters.Add(new Setter(Control.BackgroundProperty, normalBg));
            style.Setters.Add(new Setter(Control.ForegroundProperty, fg));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, borderBg));
            style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
            style.Setters.Add(new Setter(Control.PaddingProperty, padding));
            style.Setters.Add(new Setter(Control.FontFamilyProperty, MainFont));
            style.Setters.Add(new Setter(FrameworkElement.FocusVisualStyleProperty, null));

            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border));
            border.Name = "bd";
            border.SetValue(Border.CornerRadiusProperty, radius);
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));

            FrameworkElementFactory presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(presenter);
            tpl.VisualTree = border;

            Trigger hover = new Trigger();
            hover.Property = UIElement.IsMouseOverProperty;
            hover.Value = true;
            hover.Setters.Add(new Setter(Border.BackgroundProperty, hoverBg, "bd"));
            tpl.Triggers.Add(hover);

            Trigger pressed = new Trigger();
            pressed.Property = ButtonBase.IsPressedProperty;
            pressed.Value = true;
            pressed.Setters.Add(new Setter(Border.BackgroundProperty, pressBg, "bd"));
            tpl.Triggers.Add(pressed);

            Trigger disabled = new Trigger();
            disabled.Property = UIElement.IsEnabledProperty;
            disabled.Value = false;
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.42, "bd"));
            tpl.Triggers.Add(disabled);

            style.Setters.Add(new Setter(Control.TemplateProperty, tpl));
            return style;
        }

        public static CheckBox CreateToggleSwitch(bool initialValue, Action<bool> onChanged)
        {
            CheckBox cb = new CheckBox();
            cb.IsChecked = initialValue;
            cb.Cursor = Cursors.Hand;
            cb.FocusVisualStyle = null;

            ControlTemplate tpl = new ControlTemplate(typeof(CheckBox));
            FrameworkElementFactory root = new FrameworkElementFactory(typeof(Grid));
            root.SetValue(FrameworkElement.WidthProperty, 44.0);
            root.SetValue(FrameworkElement.HeightProperty, 22.0);

            FrameworkElementFactory track = new FrameworkElementFactory(typeof(Border));
            track.Name = "track";
            track.SetValue(Border.CornerRadiusProperty, new CornerRadius(11));
            track.SetValue(Border.BackgroundProperty, BrushFromHex("#FFF5F6F8"));
            track.SetValue(Border.BorderBrushProperty, BrushFromHex("#6E000000"));
            track.SetValue(Border.BorderThicknessProperty, new Thickness(1));

            FrameworkElementFactory thumb = new FrameworkElementFactory(typeof(Ellipse));
            thumb.Name = "thumb";
            thumb.SetValue(FrameworkElement.WidthProperty, 12.0);
            thumb.SetValue(FrameworkElement.HeightProperty, 12.0);
            thumb.SetValue(Shape.FillProperty, BrushFromHex("#8C000000"));
            thumb.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            thumb.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            thumb.SetValue(FrameworkElement.MarginProperty, new Thickness(4, 0, 0, 0));

            track.AppendChild(thumb);
            root.AppendChild(track);
            tpl.VisualTree = root;

            Trigger checkedTrig = new Trigger();
            checkedTrig.Property = ToggleButton.IsCheckedProperty;
            checkedTrig.Value = true;
            checkedTrig.Setters.Add(new Setter(Border.BackgroundProperty, Accent, "track"));
            checkedTrig.Setters.Add(new Setter(Border.BorderBrushProperty, Accent, "track"));
            checkedTrig.Setters.Add(new Setter(Shape.FillProperty, AccentDarkText, "thumb"));
            // 两端圆心 (11, 11) 与 (33, 11)，扣除 1px 边框及 6px 半径。
            checkedTrig.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(26, 0, 0, 0), "thumb"));
            tpl.Triggers.Add(checkedTrig);

            Trigger hoverTrig = new Trigger();
            hoverTrig.Property = UIElement.IsMouseOverProperty;
            hoverTrig.Value = true;
            hoverTrig.Setters.Add(new Setter(UIElement.OpacityProperty, 0.9, "track"));
            tpl.Triggers.Add(hoverTrig);

            cb.Template = tpl;
            cb.Checked += AnimateToggleThumb;
            cb.Unchecked += AnimateToggleThumb;
            if (onChanged != null)
            {
                cb.Checked += delegate { onChanged(true); };
                cb.Unchecked += delegate { onChanged(false); };
            }
            return cb;
        }

        private static void AnimateToggleThumb(object sender, RoutedEventArgs args)
        {
            CheckBox cb = (CheckBox)sender;
            if (!cb.IsVisible || !SystemParameters.ClientAreaAnimation || cb.Template == null) return;
            Ellipse thumb = cb.Template.FindName("thumb", cb) as Ellipse;
            if (thumb == null) return;

            // 触发器已将布局切换到终点。仅平移动画，不逐帧重新测量整张卡片。
            TranslateTransform offset = thumb.RenderTransform as TranslateTransform;
            double previous = offset == null ? 0 : offset.X;
            offset = new TranslateTransform();
            thumb.RenderTransform = offset;
            DoubleAnimation slide = new DoubleAnimation(previous + (cb.IsChecked == true ? -22 : 22),
                0, TimeSpan.FromMilliseconds(140));
            slide.EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut };
            slide.FillBehavior = FillBehavior.Stop;
            offset.BeginAnimation(TranslateTransform.XProperty, slide);
        }

        public static CheckBox CreateFluentCheckBox(bool initialValue, Action<bool> onChanged)
        {
            CheckBox cb = new CheckBox();
            cb.IsChecked = initialValue;
            cb.Cursor = Cursors.Hand;
            cb.FocusVisualStyle = null;
            cb.VerticalAlignment = VerticalAlignment.Center;

            ControlTemplate tpl = new ControlTemplate(typeof(CheckBox));
            FrameworkElementFactory box = new FrameworkElementFactory(typeof(Border));
            box.Name = "box";
            box.SetValue(FrameworkElement.WidthProperty, 18.0);
            box.SetValue(FrameworkElement.HeightProperty, 18.0);
            box.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
            box.SetValue(Border.BackgroundProperty, BrushFromHex("#FFFFFFFF"));
            box.SetValue(Border.BorderBrushProperty, BrushFromHex("#6E000000"));
            box.SetValue(Border.BorderThicknessProperty, new Thickness(1));

            FrameworkElementFactory check = new FrameworkElementFactory(typeof(TextBlock));
            check.Name = "chk";
            check.SetValue(TextBlock.TextProperty, "\uE73E");
            check.SetValue(TextBlock.FontFamilyProperty, IconFont);
            check.SetValue(TextBlock.FontSizeProperty, 11.0);
            check.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
            check.SetValue(TextBlock.ForegroundProperty, AccentDarkText);
            check.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            check.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            check.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);

            box.AppendChild(check);
            tpl.VisualTree = box;

            Trigger trChecked = new Trigger();
            trChecked.Property = ToggleButton.IsCheckedProperty;
            trChecked.Value = true;
            trChecked.Setters.Add(new Setter(Border.BackgroundProperty, Accent, "box"));
            trChecked.Setters.Add(new Setter(Border.BorderBrushProperty, Accent, "box"));
            trChecked.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "chk"));
            tpl.Triggers.Add(trChecked);

            cb.Template = tpl;
            if (onChanged != null)
            {
                cb.Checked += delegate { onChanged(true); };
                cb.Unchecked += delegate { onChanged(false); };
            }
            return cb;
        }

        public static TextBox CreateFluentTextBox(string placeholder)
        {
            TextBox tb = new TextBox();
            tb.FontFamily = MainFont;
            tb.FontSize = 12.5;
            tb.Foreground = TextPrimary;
            tb.CaretBrush = Accent;
            tb.Background = BrushFromHex("#FFFFFFFF");
            tb.BorderBrush = BrushFromHex("#2A000000");
            tb.BorderThickness = new Thickness(1);
            tb.Padding = new Thickness(10, 6, 10, 6);
            tb.Tag = placeholder;
            tb.VerticalContentAlignment = VerticalAlignment.Center;

            ControlTemplate tpl = new ControlTemplate(typeof(TextBox));
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.Name = "bd";
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            bd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));

            FrameworkElementFactory grid = new FrameworkElementFactory(typeof(Grid));
            FrameworkElementFactory sv = new FrameworkElementFactory(typeof(ScrollViewer));
            sv.Name = "PART_ContentHost";
            sv.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            grid.AppendChild(sv);

            FrameworkElementFactory hint = new FrameworkElementFactory(typeof(TextBlock));
            hint.Name = "hint";
            hint.SetValue(TextBlock.TextProperty, new TemplateBindingExtension(FrameworkElement.TagProperty));
            hint.SetValue(TextBlock.ForegroundProperty, TextTertiary);
            hint.SetValue(TextBlock.FontFamilyProperty, MainFont);
            hint.SetValue(TextBlock.FontSizeProperty, 12.5);
            hint.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            hint.SetValue(FrameworkElement.MarginProperty, new Thickness(10, 0, 8, 0));
            hint.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            hint.SetValue(UIElement.IsHitTestVisibleProperty, false);
            hint.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
            grid.AppendChild(hint);

            bd.AppendChild(grid);
            tpl.VisualTree = bd;

            Trigger empty = new Trigger();
            empty.Property = TextBox.TextProperty;
            empty.Value = "";
            empty.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "hint"));
            tpl.Triggers.Add(empty);

            Trigger focused = new Trigger();
            focused.Property = UIElement.IsKeyboardFocusedProperty;
            focused.Value = true;
            focused.Setters.Add(new Setter(Border.BorderBrushProperty, Accent, "bd"));
            focused.Setters.Add(new Setter(Border.BackgroundProperty, BrushFromHex("#FFFFFFFF"), "bd"));
            tpl.Triggers.Add(focused);

            tb.Template = tpl;
            return tb;
        }

        public static Style CreateSlimScrollBarStyle()
        {
            string xaml =
                "<Style xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" " +
                "xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" TargetType=\"ScrollBar\">" +
                "<Setter Property=\"Width\" Value=\"6\"/>" +
                "<Setter Property=\"MinWidth\" Value=\"6\"/>" +
                "<Setter Property=\"Background\" Value=\"Transparent\"/>" +
                "<Setter Property=\"Template\">" +
                "<Setter.Value>" +
                "<ControlTemplate TargetType=\"ScrollBar\">" +
                "<Grid Background=\"Transparent\">" +
                "<Track x:Name=\"PART_Track\" Orientation=\"Vertical\" IsDirectionReversed=\"true\">" +
                "<Track.DecreaseRepeatButton><RepeatButton Command=\"ScrollBar.PageUpCommand\" Opacity=\"0\" Focusable=\"false\"/></Track.DecreaseRepeatButton>" +
                "<Track.IncreaseRepeatButton><RepeatButton Command=\"ScrollBar.PageDownCommand\" Opacity=\"0\" Focusable=\"false\"/></Track.IncreaseRepeatButton>" +
                "<Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType=\"Thumb\">" +
                "<Border CornerRadius=\"3\" Background=\"#3D000000\" Margin=\"0,2,0,2\"/>" +
                "</ControlTemplate></Thumb.Template></Thumb></Track.Thumb>" +
                "</Track>" +
                "</Grid>" +
                "</ControlTemplate>" +
                "</Setter.Value>" +
                "</Setter>" +
                "</Style>";
            return (Style)System.Windows.Markup.XamlReader.Parse(xaml);
        }

        public static Border CreateNavItem(string iconGlyph, string label, bool selected, Action onClick)
        {
            Border container = new Border();
            container.Height = 38;
            container.Margin = new Thickness(8, 2, 8, 2);
            container.CornerRadius = new CornerRadius(6);
            container.Cursor = Cursors.Hand;
            container.Background = selected ? BrushFromHex("#FFE8EEF6") : Brushes.Transparent;

            Grid grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Border indicator = new Border();
            indicator.Name = "indicator";
            indicator.Width = 3;
            indicator.Height = 16;
            indicator.CornerRadius = new CornerRadius(1.5);
            indicator.Background = selected ? Accent : Brushes.Transparent;
            indicator.HorizontalAlignment = HorizontalAlignment.Left;
            indicator.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(indicator, 0);
            grid.Children.Add(indicator);

            TextBlock icon = new TextBlock();
            icon.Text = iconGlyph;
            icon.FontFamily = IconFont;
            icon.FontSize = 15;
            icon.Foreground = selected ? Accent : TextSecondary;
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            icon.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(icon, 1);
            grid.Children.Add(icon);

            TextBlock text = new TextBlock();
            text.Text = label;
            text.FontFamily = MainFont;
            text.FontSize = 13;
            text.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
            text.Foreground = selected ? TextPrimary : TextSecondary;
            text.VerticalAlignment = VerticalAlignment.Center;
            text.Margin = new Thickness(4, 0, 8, 0);
            Grid.SetColumn(text, 2);
            grid.Children.Add(text);

            container.Child = grid;
            container.Tag = new object[] { indicator, icon, text };

            container.MouseEnter += delegate
            {
                if (indicator.Background == Brushes.Transparent)
                {
                    container.Background = BrushFromHex("#0B000000");
                }
            };
            container.MouseLeave += delegate
            {
                if (indicator.Background == Brushes.Transparent)
                {
                    container.Background = Brushes.Transparent;
                }
            };
            container.MouseLeftButtonUp += delegate
            {
                if (onClick != null)
                {
                    onClick();
                }
            };

            return container;
        }

        public static void SetNavItemSelected(Border container, bool selected)
        {
            object[] parts = container.Tag as object[];
            if (parts == null || parts.Length < 3)
            {
                return;
            }
            Border indicator = (Border)parts[0];
            TextBlock icon = (TextBlock)parts[1];
            TextBlock text = (TextBlock)parts[2];

            container.Background = selected ? BrushFromHex("#FFE8EEF6") : Brushes.Transparent;
            indicator.Background = selected ? Accent : Brushes.Transparent;
            icon.Foreground = selected ? Accent : TextSecondary;
            text.Foreground = selected ? TextPrimary : TextSecondary;
            text.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
        }

        public static FrameworkElement CreateCpuTile(CoreInfo core)
        {
            Border tile = new Border();
            tile.Height = 32;
            tile.Margin = new Thickness(2);
            tile.CornerRadius = new CornerRadius(5);
            if (core.IsPCore)
            {
                tile.Background = PCoreBg;
                tile.BorderBrush = PCoreBorder;
            }
            else
            {
                tile.Background = ECoreBg;
                tile.BorderBrush = ECoreBorder;
            }
            tile.BorderThickness = new Thickness(1);

            StackPanel sp = new StackPanel();
            sp.HorizontalAlignment = HorizontalAlignment.Center;
            sp.VerticalAlignment = VerticalAlignment.Center;

            TextBlock num = new TextBlock();
            num.Text = core.LogicalIndex.ToString();
            num.FontFamily = MonoFont;
            num.FontSize = 11;
            num.FontWeight = FontWeights.SemiBold;
            num.Foreground = core.IsPCore ? PCoreFg : ECoreFg;
            num.HorizontalAlignment = HorizontalAlignment.Center;
            sp.Children.Add(num);

            TextBlock tag = new TextBlock();
            tag.Text = core.IsPCore ? "P" : "E";
            tag.FontFamily = MainFont;
            tag.FontSize = 8.5;
            tag.Foreground = num.Foreground;
            tag.HorizontalAlignment = HorizontalAlignment.Center;
            tag.Margin = new Thickness(0);
            sp.Children.Add(tag);

            tile.Child = sp;
            tile.ToolTip = string.Format("逻辑核心 CPU {0} ({1})\n物理核心索引: {2} · EfficiencyClass: {3} · CpuSetId: 0x{4:X}",
                core.LogicalIndex,
                core.IsPCore ? "性能大核 P-Core" : "能效小核 E-Core",
                core.CoreIndex,
                core.EfficiencyClass,
                core.CpuSetId);
            return tile;
        }

        public static UIElement CreateLogoImage(double size)
        {
            try
            {
                using (Stream stream = typeof(WinUiControls).Assembly.GetManifestResourceStream("PCoreBinder.logo.png"))
                {
                    if (stream != null)
                    {
                        BitmapFrame bmp = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                        bmp.Freeze();
                        Image img = new Image { Source = bmp, Width = size, Height = size };
                        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                        return img;
                    }
                }
            }
            catch (FileFormatException) { }

            // 兜底纯矢量 Logo
            Border b = new Border();
            b.Width = size;
            b.Height = size;
            b.CornerRadius = new CornerRadius(size * 0.22);
            b.Background = BrushFromHex("#FFF0F6FF");
            b.BorderBrush = Accent;
            b.BorderThickness = new Thickness(1.5);
            TextBlock tb = new TextBlock();
            tb.Text = "P";
            tb.FontFamily = MainFont;
            tb.FontWeight = FontWeights.Bold;
            tb.FontSize = size * 0.58;
            tb.Foreground = Accent;
            tb.HorizontalAlignment = HorizontalAlignment.Center;
            tb.VerticalAlignment = VerticalAlignment.Center;
            b.Child = tb;
            return b;
        }
    }
}
