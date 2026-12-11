using Playnite.SDK;
using Playnite.SDK.Plugins;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Playnite.FullscreenApp.Store
{
    /// <summary>
    /// Launcher account sign-in inside Nexus OS (no switch to Playnite desktop mode).
    /// Hosts the library plugin's own settings view (the one with "Connect account / Authenticate")
    /// in a console-style overlay. The plugin's login web view opens on top of it.
    /// </summary>
    public static class NexusConnect
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private static readonly Brush Panel = new SolidColorBrush(Color.FromRgb(0x1B, 0x1F, 0x27));
        private static readonly Brush Secondary = new SolidColorBrush(Color.FromRgb(0xA9, 0xAD, 0xB8));

        /// <summary>true = saved, false = cancelled, null = this launcher has no account settings.</summary>
        public static bool? Open(Window owner, LibraryPlugin plugin)
        {
            var settings = plugin.GetSettings(false);
            // plugin views resolve StaticResources at construction time, so desktop-mode keys must already
            // exist in the application resources (window resources are too late)
            EnsureAppResources();
            var view = plugin.GetSettingsView(false);
            if (settings == null || view == null)
            {
                return null;
            }

            var win = new Window
            {
                Owner = owner,
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false,
                Background = new SolidColorBrush(Color.FromArgb(0xEE, 0x04, 0x06, 0x0B)),
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = owner.Left,
                Top = owner.Top,
                Width = owner.ActualWidth,
                Height = owner.ActualHeight,
                Foreground = Brushes.White,
                FontFamily = TryFont("FontNoto") ?? new FontFamily("Segoe UI"),
                FontSize = 22
            };
            if (owner.WindowState == WindowState.Maximized)
            {
                win.WindowState = WindowState.Maximized;
            }

            AddResources(win.Resources);

            var saved = false;
            var errors = new TextBlock { Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x8A, 0x80)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed };

            void Save()
            {
                try
                {
                    if (!settings.VerifySettings(out var errs))
                    {
                        errors.Text = string.Join(Environment.NewLine, errs);
                        errors.Visibility = Visibility.Visible;
                        return;
                    }

                    settings.EndEdit();
                    saved = true;
                    win.DialogResult = true;
                }
                catch (Exception e)
                {
                    logger.Error(e, "Nexus OS: saving launcher settings failed.");
                    errors.Text = e.Message;
                    errors.Visibility = Visibility.Visible;
                }
            }

            var title = new TextBlock { Text = plugin.Name, FontSize = 46, FontFamily = TryFont("FontNotoSemiBold") ?? win.FontFamily };
            var hint = new TextBlock
            {
                Text = Nx.T(
                    "Включи «Подключить аккаунт» и нажми кнопку входа («Аутентификация» или «Войти») — окно магазина откроется поверх. Затем «Сохранить и обновить игры».",
                    "Turn on \"Connect account\" and press the sign-in button (\"Authenticate\" or \"Sign in\") — the store's window opens on top. Then \"Save and refresh games\"."),
                Foreground = Secondary,
                FontSize = 20,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 10, 0, 26)
            };

            view.DataContext = settings;
            view.Foreground = Brushes.White;
            var scroll = new ScrollViewer
            {
                Content = view,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Focusable = false
            };

            var saveBtn = Pill(Nx.T("Сохранить и обновить игры", "Save and refresh games"), true);
            saveBtn.Click += (_, __) => Save();
            var cancelBtn = Pill(Nx.T("Отмена", "Cancel"), false);
            cancelBtn.Click += (_, __) => win.DialogResult = false;
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 30, 0, 0) };
            buttons.Children.Add(saveBtn);
            buttons.Children.Add(cancelBtn);

            var layout = new DockPanel();
            var head = new StackPanel();
            head.Children.Add(title);
            head.Children.Add(hint);
            DockPanel.SetDock(head, Dock.Top);
            layout.Children.Add(head);
            var foot = new StackPanel();
            foot.Children.Add(errors);
            foot.Children.Add(buttons);
            DockPanel.SetDock(foot, Dock.Bottom);
            layout.Children.Add(foot);
            layout.Children.Add(scroll);

            win.Content = new Border
            {
                Width = 1180,
                MaxHeight = Math.Max(500, owner.ActualHeight * 0.86),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Background = Panel,
                CornerRadius = new CornerRadius(18),
                Padding = new Thickness(56, 48, 56, 44),
                Child = layout
            };

            win.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape || (e.Key == Key.Back && !(Keyboard.FocusedElement is TextBox)))
                {
                    win.DialogResult = false;
                    e.Handled = true;
                }
            };
            win.Loaded += (_, __) =>
            {
                // focus the first control of the plugin view, so a controller can start right away
                win.Dispatcher.BeginInvoke(new Action(() => view.MoveFocus(new TraversalRequest(FocusNavigationDirection.First))), System.Windows.Threading.DispatcherPriority.Input);
            };
            win.Closing += (_, __) =>
            {
                if (!saved)
                {
                    settings.CancelEdit();
                }
            };

            settings.BeginEdit();
            win.ShowDialog();
            return saved;
        }

        private static void EnsureAppResources()
        {
            var app = Application.Current?.Resources;
            if (app == null)
            {
                return;
            }

            void Add(string key, Func<object> value)
            {
                if (!app.Contains(key) && Application.Current.TryFindResource(key) == null)
                {
                    app[key] = value();
                }
            }

            Add("True", () => true);
            Add("False", () => false);
            Add("BaseTextBlockStyle", () =>
            {
                var tb = new Style(typeof(TextBlock));
                tb.Setters.Add(new Setter(TextBlock.ForegroundProperty, Brushes.White));
                tb.Setters.Add(new Setter(TextBlock.FontSizeProperty, 22.0));
                tb.Setters.Add(new Setter(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center));
                return tb;
            });
            Add("NormalBrush", () => Brushes.White);
            Add("WarningBrush", () => new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x6B)));
            Add("EnumConverter", () => new Playnite.Converters.EnumToBooleanConverter());
            Add("ObjectToStringConverter", () => new Playnite.Converters.ObjectToStringConverter());
            Add("NegateConverter", () => new Playnite.Converters.NegateConverter());
            Add("BooleanToVisibilityConverter", () => new Playnite.Converters.BooleanToVisibilityConverter());
            Add("InvertedBooleanToVisibilityConverter", () => new Playnite.Converters.InvertedBooleanToVisibilityConverter());
            Add("EnumToBooleanConverter", () => new Playnite.Converters.EnumToBooleanConverter());
        }

        private static FontFamily TryFont(string key)
        {
            return Application.Current?.TryFindResource(key) as FontFamily;
        }

        private static Button Pill(string text, bool primary)
        {
            var b = new Button
            {
                Content = text,
                Margin = new Thickness(0, 0, 20, 0),
                MinWidth = 280,
                Height = 60,
                Padding = new Thickness(34, 0, 34, 0),
                FontSize = 22,
                FontFamily = TryFont("FontNotoSemiBold") ?? new FontFamily("Segoe UI Semibold"),
                Foreground = primary ? Brushes.Black : Brushes.White,
                Background = primary ? Brushes.White : new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255)),
                Cursor = Cursors.Hand,
                Tag = "pill"
            };
            return b;
        }

        /// <summary>Keys the plugin views expect from Playnite desktop mode, styled for the console look.</summary>
        private static void AddResources(ResourceDictionary r)
        {
            r["True"] = true;
            r["False"] = false;

            var tb = new Style(typeof(TextBlock));
            tb.Setters.Add(new Setter(TextBlock.ForegroundProperty, Brushes.White));
            tb.Setters.Add(new Setter(TextBlock.FontSizeProperty, 22.0));
            tb.Setters.Add(new Setter(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center));
            r["BaseTextBlockStyle"] = tb;

            var cb = new Style(typeof(CheckBox));
            cb.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White));
            cb.Setters.Add(new Setter(Control.FontSizeProperty, 16.0));
            cb.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(0, 6, 0, 6)));
            cb.Setters.Add(new Setter(FrameworkElement.LayoutTransformProperty, new ScaleTransform(1.35, 1.35)));
            r[typeof(CheckBox)] = cb;

            // every button (plugin "Authenticate" etc. and ours) as a rounded console pill with a white focus ring
            var bt = new Style(typeof(Button));
            bt.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White));
            bt.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255))));
            bt.Setters.Add(new Setter(Control.FontSizeProperty, 20.0));
            bt.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(22, 10, 22, 12)));
            bt.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(0, 6, 12, 6)));
            bt.Setters.Add(new Setter(FrameworkElement.FocusVisualStyleProperty, null));
            var tpl = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border), "B");
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(30));
            border.SetValue(Border.BorderThicknessProperty, new Thickness(3));
            border.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
            border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            border.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(cp);
            tpl.VisualTree = border;
            var focus = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
            focus.Setters.Add(new Setter(Border.BorderBrushProperty, Brushes.White, "B"));
            tpl.Triggers.Add(focus);
            var over = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            over.Setters.Add(new Setter(Border.BorderBrushProperty, new SolidColorBrush(Color.FromArgb(0x99, 255, 255, 255)), "B"));
            tpl.Triggers.Add(over);
            bt.Setters.Add(new Setter(Control.TemplateProperty, tpl));
            r[typeof(Button)] = bt;

            // plugin settings are usually a TabControl: transparent body, dark pill tabs
            var tc = new Style(typeof(TabControl));
            tc.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            tc.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
            tc.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White));
            tc.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0, 18, 0, 0)));
            var tcTpl = new ControlTemplate(typeof(TabControl));
            var tcDock = new FrameworkElementFactory(typeof(DockPanel));
            var tcHead = new FrameworkElementFactory(typeof(WrapPanel));
            tcHead.SetValue(System.Windows.Controls.Panel.IsItemsHostProperty, true);
            tcHead.SetValue(DockPanel.DockProperty, Dock.Top);
            tcDock.AppendChild(tcHead);
            var tcBody = new FrameworkElementFactory(typeof(ContentPresenter));
            tcBody.SetValue(ContentPresenter.ContentSourceProperty, "SelectedContent");
            tcBody.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 18, 0, 0));
            tcDock.AppendChild(tcBody);
            tcTpl.VisualTree = tcDock;
            tc.Setters.Add(new Setter(Control.TemplateProperty, tcTpl));
            r[typeof(TabControl)] = tc;

            var ti = new Style(typeof(TabItem));
            ti.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White));
            ti.Setters.Add(new Setter(Control.FontSizeProperty, 20.0));
            ti.Setters.Add(new Setter(FrameworkElement.FocusVisualStyleProperty, null));
            var tiTpl = new ControlTemplate(typeof(TabItem));
            var tiB = new FrameworkElementFactory(typeof(Border), "B");
            tiB.SetValue(Border.CornerRadiusProperty, new CornerRadius(24));
            tiB.SetValue(Border.PaddingProperty, new Thickness(22, 8, 22, 10));
            tiB.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 10, 8));
            tiB.SetValue(Border.BorderThicknessProperty, new Thickness(3));
            tiB.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
            tiB.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(0x22, 255, 255, 255)));
            var tiCp = new FrameworkElementFactory(typeof(ContentPresenter), "C");
            tiCp.SetValue(ContentPresenter.ContentSourceProperty, "Header");
            tiB.AppendChild(tiCp);
            tiTpl.VisualTree = tiB;
            var tiSel = new Trigger { Property = TabItem.IsSelectedProperty, Value = true };
            tiSel.Setters.Add(new Setter(Border.BackgroundProperty, Brushes.White, "B"));
            tiSel.Setters.Add(new Setter(System.Windows.Documents.TextElement.ForegroundProperty, Brushes.Black, "C"));
            tiTpl.Triggers.Add(tiSel);
            var tiFocus = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
            tiFocus.Setters.Add(new Setter(Border.BorderBrushProperty, Brushes.White, "B"));
            tiTpl.Triggers.Add(tiFocus);
            ti.Setters.Add(new Setter(Control.TemplateProperty, tiTpl));
            r[typeof(TabItem)] = ti;

            var rb = new Style(typeof(RadioButton));
            rb.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White));
            rb.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(0, 6, 0, 6)));
            rb.Setters.Add(new Setter(FrameworkElement.LayoutTransformProperty, new ScaleTransform(1.2, 1.2)));
            r[typeof(RadioButton)] = rb;

            var hl = new Style(typeof(System.Windows.Documents.Hyperlink));
            hl.Setters.Add(new Setter(System.Windows.Documents.TextElement.ForegroundProperty, new SolidColorBrush(Color.FromRgb(0x8A, 0xB4, 0xFF))));
            r[typeof(System.Windows.Documents.Hyperlink)] = hl;

            var gb = new Style(typeof(GroupBox));
            gb.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White));
            gb.Setters.Add(new Setter(Control.BorderBrushProperty, new SolidColorBrush(Color.FromArgb(0x44, 255, 255, 255))));
            r[typeof(GroupBox)] = gb;

            var tx = new Style(typeof(TextBox));
            tx.Setters.Add(new Setter(Control.FontSizeProperty, 20.0));
            tx.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8, 6, 8, 6)));
            r[typeof(TextBox)] = tx;
        }
    }
}
