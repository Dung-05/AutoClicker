using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using AutoClicker.App.Views;

namespace AutoClicker.App.Tests;

[Collection("WpfApplication")]
public sealed class MainShellRedesignTests
{
    [Fact]
    public void MainWindow_NotificationBanners_UseSemanticStyles_AndPreserveAutomationIds()
    {
        RunOnSta(() =>
        {
            var window = new MainWindow(null!);

            var emergencyBanner = FindByAutomationId<Border>(window, "EmergencyWarningBanner");
            var recordingBanner = FindByAutomationId<Border>(window, "RecordingIndicator");
            var noticeBanner = FindByAutomationId<Border>(window, "NoticeBanner");

            Assert.NotNull(emergencyBanner);
            Assert.NotNull(recordingBanner);
            Assert.NotNull(noticeBanner);

            Assert.NotNull(FindByAutomationId<Button>(window, "EmergencyRetryButton"));
            Assert.NotNull(FindByAutomationId<Button>(window, "EmergencyChooseKeyButton"));
            Assert.NotNull(FindByAutomationId<Button>(window, "IndicatorStopButton"));
            Assert.NotNull(FindByAutomationId<Button>(window, "NoticeDismissButton"));
            Assert.NotNull(FindByAutomationId<TextBlock>(window, "RecordingIndicatorText"));
            Assert.NotNull(FindByAutomationId<TextBlock>(window, "NoticeText"));
            Assert.NotNull(FindByAutomationId<ComboBox>(window, "SidebarProfileComboBox"));

            // Verify semantic banner styles are wired (not hardcoded hex backgrounds)
            Assert.Same(window.Resources["EmergencyBannerStyle"], emergencyBanner!.Style);
            Assert.Same(window.Resources["RecordingBannerStyle"], recordingBanner!.Style);
            Assert.NotNull(noticeBanner!.Style);
        });
    }

    [Fact]
    public void AllSevenPages_HaveNoNestedRootScrollViewer_AndShareConsistentMaxWidthAndHeaderStyles()
    {
        RunOnSta(() =>
        {
            var views = new UserControl[]
            {
                new DashboardView(),
                new AdvancedView(),
                new MacroRecorderView(),
                new HotkeysView(),
                new ProfilesView(),
                new SettingsView(),
                new AboutView()
            };

            foreach (var view in views)
            {
                Assert.IsNotType<ScrollViewer>(view.Content);
                var rootPanel = Assert.IsType<StackPanel>(view.Content);
                Assert.Equal(840.0, rootPanel.MaxWidth);

                var titleStyle = Assert.IsType<Style>(view.Resources["PageTitleStyle"]);
                var subtitleStyle = Assert.IsType<Style>(view.Resources["PageSubtitleStyle"]);

                var textBlocks = FindVisualChildren<TextBlock>(rootPanel).ToList();
                Assert.Contains(textBlocks, tb => ReferenceEquals(tb.Style, titleStyle));
                Assert.Contains(textBlocks, tb => ReferenceEquals(tb.Style, subtitleStyle));
            }
        });
    }

    [Fact]
    public void NavButtonStyle_UsesConcentricSeparatedOuterFocusRing_WithHighContrastInLightAndDark()
    {
        RunOnSta(() =>
        {
            var app = System.Windows.Application.Current!;
            var controls = new ResourceDictionary
            {
                Source = new Uri("/AutoClicker.App;component/Styles/Controls.xaml", UriKind.Relative)
            };
            var navStyle = Assert.IsType<Style>(controls["NavButtonStyle"]);

            var navButton = new Button
            {
                Style = navStyle,
                Content = "Auto Click",
                Padding = new Thickness(12, 9, 12, 9)
            };
            navButton.ApplyTemplate();

            // Verify concentric outer ring + 2-DIP transparent gap separation from inner Root pill
            var focusOuter = Assert.IsType<Border>(navButton.Template.FindName("FocusOuter", navButton));
            var rootBorder = Assert.IsType<Border>(navButton.Template.FindName("Root", navButton));

            Assert.Equal(new Thickness(2), focusOuter.BorderThickness);
            Assert.Equal(new Thickness(2), focusOuter.Padding);
            Assert.Equal(new CornerRadius(10), focusOuter.CornerRadius);
            Assert.Equal(new CornerRadius(8), rootBorder.CornerRadius);
            Assert.Equal(Brushes.Transparent, focusOuter.Background);

            // Verify IsKeyboardFocused targets FocusOuter (not Root) while IsSelected targets Root
            var template = navButton.Template;
            var focusTrigger = template.Triggers.OfType<Trigger>().Single(t => t.Property == UIElement.IsKeyboardFocusedProperty);
            var focusSetter = Assert.Single(focusTrigger.Setters.OfType<Setter>());
            Assert.Equal("FocusOuter", focusSetter.TargetName);
            Assert.Equal(Border.BorderBrushProperty, focusSetter.Property);

            var selectedTrigger = template.Triggers.OfType<DataTrigger>().Single();
            Assert.Contains(selectedTrigger.Setters.OfType<Setter>(), s => s.TargetName == "Root" && s.Property == Border.BackgroundProperty);

            // Verify ring-to-gap (Brush.FocusRing vs Brush.Surface) and pill-to-gap (Brush.Accent vs Brush.Surface) contrast >= 3:1 in Light & Dark
            foreach (var themePath in new[]
            {
                "/AutoClicker.App;component/Themes/Light.xaml",
                "/AutoClicker.App;component/Themes/Dark.xaml"
            })
            {
                var theme = new ResourceDictionary { Source = new Uri(themePath, UriKind.Relative) };
                var surface = Assert.IsType<SolidColorBrush>(theme["Brush.Surface"]).Color;
                var focusRing = Assert.IsType<SolidColorBrush>(theme["Brush.FocusRing"]).Color;
                var accent = Assert.IsType<SolidColorBrush>(theme["Brush.Accent"]).Color;

                Assert.True(ContrastRatio(focusRing, surface) >= 3.0, $"{themePath} FocusRing vs Surface gap contrast < 3:1");
                Assert.True(ContrastRatio(accent, surface) >= 3.0, $"{themePath} Accent pill vs Surface gap contrast < 3:1");
            }
        });
    }

    [Fact]
    public void PrimaryButtonsWithNestedTextBlocks_ResolveAccentForeground_AndMeetContrastInLightAndDark()
    {
        RunOnSta(() =>
        {
            var app = System.Windows.Application.Current!;
            var previousDictionaries = app.Resources.MergedDictionaries.ToList();
            var previousImplicitTextBlock = app.Resources.Contains(typeof(TextBlock)) ? app.Resources[typeof(TextBlock)] : null;

            try
            {
                app.Resources.MergedDictionaries.Clear();
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/AutoClicker.App;component/Themes/Light.xaml", UriKind.Relative) });
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/AutoClicker.App;component/Styles/Controls.xaml", UriKind.Relative) });
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/AutoClicker.App;component/Styles/ComboBox.xaml", UriKind.Relative) });
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/AutoClicker.App;component/Styles/ToolTip.xaml", UriKind.Relative) });

                var appImplicitTextBlock = new Style(typeof(TextBlock));
                appImplicitTextBlock.Setters.Add(new Setter(TextBlock.ForegroundProperty, new DynamicResourceExtension("Brush.TextPrimary")));
                app.Resources[typeof(TextBlock)] = appImplicitTextBlock;

                using var themeService = new AutoClicker.App.Services.ThemeService(() => false);
                var dashboard = new DashboardView();
                var macroView = new MacroRecorderView();
                var host = new Window { Width = 900, Height = 700, Left = -3000, Top = 0, ShowInTaskbar = false };
                var stack = new StackPanel();
                var normalTextBlock = new TextBlock { Text = "Normal body text" };
                var plainPrimary = new Button { Content = "Plain Primary", Style = (Style)app.Resources["PrimaryButtonStyle"] };
                stack.Children.Add(normalTextBlock);
                stack.Children.Add(plainPrimary);
                stack.Children.Add(dashboard);
                stack.Children.Add(macroView);
                host.Content = stack;
                host.Show();
                host.UpdateLayout();

                try
                {
                    foreach (var (theme, expectedAccentFg, expectedAccentBg, expectedTextPrimary) in new[]
                    {
                        (AutoClicker.Core.Enums.AppTheme.Light, Color.FromRgb(0xFF, 0xFF, 0xFF), Color.FromRgb(0x4B, 0x60, 0xD1), Color.FromRgb(0x1A, 0x22, 0x33)),
                        (AutoClicker.Core.Enums.AppTheme.Dark,  Color.FromRgb(0x0F, 0x13, 0x20), Color.FromRgb(0x7E, 0x90, 0xFF), Color.FromRgb(0xF0, 0xF2, 0xF7))
                    })
                    {
                        themeService.SetTheme(theme);
                        host.UpdateLayout();

                        // Normal TextBlock still resolves Brush.TextPrimary
                        Assert.Equal(expectedTextPrimary, Assert.IsType<SolidColorBrush>(normalTextBlock.Foreground).Color);

                        // Plain string-content PrimaryButtonStyle button still resolves Brush.AccentForeground
                        Assert.Equal(expectedAccentFg, Assert.IsType<SolidColorBrush>(plainPrimary.Foreground).Color);

                        // All 3 affected nested-TextBlock Primary buttons resolve Brush.AccentForeground with >= 4.5:1 contrast
                        var targets = new (string Name, Button Button)[]
                        {
                            ("DashboardView.StartButton", FindByAutomationId<Button>(dashboard, "StartButton")!),
                            ("MacroRecorderView.StartRecordingButton", FindByAutomationId<Button>(macroView, "StartRecordingButton")!),
                            ("MacroRecorderView.PlayMacroButton", FindByAutomationId<Button>(macroView, "PlayMacroButton")!)
                        };

                        foreach (var (name, button) in targets)
                        {
                            Assert.NotNull(button);
                            var nestedTextBlocks = FindVisualChildren<TextBlock>(button).ToList();
                            Assert.NotEmpty(nestedTextBlocks);
                            foreach (var tb in nestedTextBlocks)
                            {
                                var actualFg = Assert.IsType<SolidColorBrush>(tb.Foreground).Color;
                                Assert.Equal(expectedAccentFg, actualFg);
                                Assert.True(ContrastRatio(actualFg, expectedAccentBg) >= 4.5, $"{theme} {name} contrast < 4.5:1");
                            }
                        }
                    }
                }
                finally
                {
                    host.Close();
                }
            }
            finally
            {
                app.Resources.MergedDictionaries.Clear();
                foreach (var dict in previousDictionaries)
                {
                    app.Resources.MergedDictionaries.Add(dict);
                }

                if (previousImplicitTextBlock is not null)
                {
                    app.Resources[typeof(TextBlock)] = previousImplicitTextBlock;
                }
                else
                {
                    app.Resources.Remove(typeof(TextBlock));
                }
            }
        });
    }

    private static double ContrastRatio(Color a, Color b)
    {
        static double Lum(Color c)
        {
            static double Lin(byte ch)
            {
                var s = ch / 255.0;
                return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
            }

            return 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
        }

        var l1 = Lum(a);
        var l2 = Lum(b);
        return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
    }

    private static T? FindByAutomationId<T>(DependencyObject root, string automationId) where T : DependencyObject
    {
        if (root is T match && AutomationProperties.GetAutomationId(root) == automationId)
        {
            return match;
        }

        if (root is Visual or System.Windows.Media.Media3D.Visual3D)
        {
            var count = VisualTreeHelper.GetChildrenCount(root);
            for (var i = 0; i < count; i++)
            {
                var found = FindByAutomationId<T>(VisualTreeHelper.GetChild(root, i), automationId);
                if (found is not null)
                {
                    return found;
                }
            }
        }

        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            var found = FindByAutomationId<T>(child, automationId);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T typed)
            {
                yield return typed;
            }

            foreach (var nested in FindVisualChildren<T>(child))
            {
                yield return nested;
            }
        }
    }

    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var app = System.Windows.Application.Current ?? new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                if (app.Resources.MergedDictionaries.Count == 0)
                {
                    app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/AutoClicker.App;component/Themes/Light.xaml", UriKind.Relative) });
                    app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/AutoClicker.App;component/Styles/Controls.xaml", UriKind.Relative) });
                    app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/AutoClicker.App;component/Styles/ComboBox.xaml", UriKind.Relative) });
                    app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/AutoClicker.App;component/Styles/ToolTip.xaml", UriKind.Relative) });
                }

                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (failure is not null)
        {
            throw new AggregateException(failure);
        }
    }
}
