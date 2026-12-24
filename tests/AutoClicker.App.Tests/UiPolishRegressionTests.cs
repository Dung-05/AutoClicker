using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using AutoClicker.App.Services;
using AutoClicker.App.Views;
using AutoClicker.Application.Localization;
using AutoClicker.Application.Storage;
using AutoClicker.Core.Enums;
using AutoClicker.Core.Profiles;
using AutoClicker.Infrastructure.Storage;

namespace AutoClicker.App.Tests;

[Collection("WpfApplication")]
public sealed class UiPolishRegressionTests : IDisposable
{
    private readonly string _tempDir;

    public UiPolishRegressionTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "AutoClickerUiPolishTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private sealed class TestPathProvider(string dir) : IStoragePathProvider
    {
        public bool IsPortable => false;
        public string DataDirectory => dir;
        public string GetDatabasePath() => Path.Combine(dir, "autoclicker.db");
    }

    [Fact]
    public void DefaultProfile_HasRepeatUntilStoppedEnabled_AndSavedFalsePreferenceIsPreserved()
    {
        var freshProfile = AutomationProfile.CreateDefault();
        Assert.True(freshProfile.Basic.IsInfinite);
        Assert.Null(freshProfile.Basic.ToClickSettings().ClickCount);

        var store = new JsonProfileStore(new TestPathProvider(_tempDir));
        var savedFinite = freshProfile with
        {
            Basic = freshProfile.Basic with { IsInfinite = false, ClickCount = 25 }
        };
        store.SaveProfile(savedFinite);

        var reloaded = store.LoadProfile(savedFinite.Id);
        Assert.NotNull(reloaded);
        Assert.False(reloaded!.Basic.IsInfinite);
        Assert.Equal(25, reloaded.Basic.ClickCount);
        Assert.Equal(25, reloaded.Basic.ToClickSettings().ClickCount);
    }

    [Fact]
    public void NotificationBannerButtons_UseThemedSecondaryButtonStyle_WithReadableContrastInLightAndDarkThemes()
    {
        RunOnSta(() =>
        {
            var controls = new ResourceDictionary
            {
                Source = new Uri("/AutoClicker.App;component/Styles/Controls.xaml", UriKind.Relative)
            };
            var secondaryStyle = Assert.IsType<Style>(controls["SecondaryButtonStyle"]);

            var window = new MainWindow(null!);
            var expectedButtonIds = new[]
            {
                "EmergencyRetryButton",
                "EmergencyChooseKeyButton",
                "IndicatorStopButton",
                "NoticeDismissButton"
            };

            foreach (var themeUri in new[]
            {
                new Uri("/AutoClicker.App;component/Themes/Light.xaml", UriKind.Relative),
                new Uri("/AutoClicker.App;component/Themes/Dark.xaml", UriKind.Relative)
            })
            {
                var theme = new ResourceDictionary { Source = themeUri };
                var textPrimary = Assert.IsType<SolidColorBrush>(theme["Brush.TextPrimary"]).Color;
                var inputBg = Assert.IsType<SolidColorBrush>(theme["Brush.InputBackground"]).Color;
                var accentBg = Assert.IsType<SolidColorBrush>(theme["Brush.Accent"]).Color;
                var accentFg = Assert.IsType<SolidColorBrush>(theme["Brush.AccentForeground"]).Color;

                Assert.NotEqual(textPrimary, inputBg);
                Assert.True(ContrastRatio(textPrimary, inputBg) >= 7.0, $"Insufficient button contrast in {themeUri}");
                Assert.True(ContrastRatio(accentFg, accentBg) >= 4.5, $"Insufficient notice banner contrast in {themeUri}");
            }

            foreach (var automationId in expectedButtonIds)
            {
                var button = FindByAutomationId<Button>(window, automationId);
                Assert.NotNull(button);
                Assert.NotNull(button!.Style);
                Assert.Equal(secondaryStyle.TargetType, button.Style.TargetType);
                Assert.Equal(secondaryStyle.Setters.Count, button.Style.Setters.Count);
            }
        });
    }

    [Fact]
    public void AutoClickPageSubtitle_MatchesOtherPageSubtitlesTypography()
    {
        RunOnSta(() =>
        {
            var dashboard = new DashboardView();
            var subtitle = FindByAutomationId<TextBlock>(dashboard, "DashboardSubtitleText");

            Assert.NotNull(subtitle);
            Assert.Equal(15.0, subtitle!.FontSize);
            Assert.Equal(TextWrapping.Wrap, subtitle.TextWrapping);
        });
    }

    [Fact]
    public void SettingsSubtitle_AndMiniModeHint_AreAccurateAndLocalizedInEnglishAndVietnamese()
    {
        var loc = new LocalizationService();

        loc.SetLanguage(AppLanguage.English);
        var enSubtitle = loc.GetString("Settings.Page.Subtitle");
        var enMiniHint = loc.GetString("Settings.Overlay.MiniModeHint");
        Assert.DoesNotContain("hotkey", enSubtitle, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Overlay", enSubtitle, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Overlay", enMiniHint, StringComparison.OrdinalIgnoreCase);
        Assert.False(string.IsNullOrWhiteSpace(enMiniHint));

        loc.SetLanguage(AppLanguage.Vietnamese);
        var viSubtitle = loc.GetString("Settings.Page.Subtitle");
        var viMiniHint = loc.GetString("Settings.Overlay.MiniModeHint");
        Assert.DoesNotContain("phím tắt", viSubtitle, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Overlay", viSubtitle, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Overlay", viMiniHint, StringComparison.OrdinalIgnoreCase);
        Assert.False(string.IsNullOrWhiteSpace(viMiniHint));

        RunOnSta(() =>
        {
            var settingsView = new SettingsView();
            var hintText = FindByAutomationId<TextBlock>(settingsView, "SettingsOverlayMiniModeHintText");
            Assert.NotNull(hintText);
            Assert.Equal(TextWrapping.Wrap, hintText!.TextWrapping);
        });
    }

    [Fact]
    public void GlobalToolTipStyle_ResolvesThemeBrushes_WrapsLongStrings_SupportsComplexContent_AndUpdatesOnThemeSwitch()
    {
        RunOnSta(() =>
        {
            var app = System.Windows.Application.Current!;
            var toolTipDict = new ResourceDictionary
            {
                Source = new Uri("/AutoClicker.App;component/Styles/ToolTip.xaml", UriKind.Relative)
            };
            var lightTheme = new ResourceDictionary
            {
                Source = new Uri("/AutoClicker.App;component/Themes/Light.xaml", UriKind.Relative)
            };
            var darkTheme = new ResourceDictionary
            {
                Source = new Uri("/AutoClicker.App;component/Themes/Dark.xaml", UriKind.Relative)
            };

            var previousDictionaries = app.Resources.MergedDictionaries.ToList();
            try
            {
                app.Resources.MergedDictionaries.Clear();
                app.Resources.MergedDictionaries.Add(lightTheme);
                app.Resources.MergedDictionaries.Add(toolTipDict);

                var tip = new ToolTip
                {
                    Content = "Collapse the floating Overlay into a compact control strip showing live status and quick Start, Pause, and Stop controls while using less screen space."
                };
                tip.ApplyTemplate();

                Assert.Equal(new Thickness(10, 6, 10, 6), tip.Padding);
                Assert.Equal(new Thickness(1), tip.BorderThickness);
                Assert.Equal(340.0, tip.MaxWidth);

                // Light Mode brush resolution & contrast
                var lightBg = Assert.IsType<SolidColorBrush>(tip.Background).Color;
                var lightFg = Assert.IsType<SolidColorBrush>(tip.Foreground).Color;
                var lightBorder = Assert.IsType<SolidColorBrush>(tip.BorderBrush).Color;
                Assert.Equal(Assert.IsType<SolidColorBrush>(lightTheme["Brush.PopupBackground"]).Color, lightBg);
                Assert.Equal(Assert.IsType<SolidColorBrush>(lightTheme["Brush.TextPrimary"]).Color, lightFg);
                Assert.Equal(Assert.IsType<SolidColorBrush>(lightTheme["Brush.Border"]).Color, lightBorder);
                Assert.True(ContrastRatio(lightFg, lightBg) >= 7.0);

                // Long string wrapping check: must stay <= 340px wide and grow vertically past a single line
                tip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Assert.True(tip.DesiredSize.Width <= 340.0 + 0.5, $"Expected wrapped width <= 340, got {tip.DesiredSize.Width}");
                Assert.True(tip.DesiredSize.Height > 40.0, $"Expected multi-line wrapped height > 40, got {tip.DesiredSize.Height}");

                // Runtime switch to Dark Mode via ThemeService updates theme brushes for ToolTips
                var themeService = new ThemeService();
                themeService.SetTheme(AppTheme.Dark);

                var darkTip = new ToolTip
                {
                    Content = "Collapse the floating Overlay into a compact control strip showing live status and quick Start, Pause, and Stop controls while using less screen space."
                };
                darkTip.ApplyTemplate();

                var darkBg = Assert.IsType<SolidColorBrush>(darkTip.Background).Color;
                var darkFg = Assert.IsType<SolidColorBrush>(darkTip.Foreground).Color;
                var darkBorder = Assert.IsType<SolidColorBrush>(darkTip.BorderBrush).Color;
                Assert.Equal(Assert.IsType<SolidColorBrush>(darkTheme["Brush.PopupBackground"]).Color, darkBg);
                Assert.Equal(Assert.IsType<SolidColorBrush>(darkTheme["Brush.TextPrimary"]).Color, darkFg);
                Assert.Equal(Assert.IsType<SolidColorBrush>(darkTheme["Brush.Border"]).Color, darkBorder);
                Assert.NotEqual(lightBg, darkBg);
                Assert.True(ContrastRatio(darkFg, darkBg) >= 7.0);

                // Complex UIElement content compatibility
                var complexPanel = new StackPanel();
                complexPanel.Children.Add(new TextBlock { Text = "Header" });
                complexPanel.Children.Add(new TextBlock { Text = "Secondary detail line" });
                var complexTip = new ToolTip { Content = complexPanel };
                complexTip.ApplyTemplate();
                complexTip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Assert.Same(complexPanel, complexTip.Content);
                Assert.True(complexTip.DesiredSize.Width > 0 && complexTip.DesiredSize.Height > 0);

                // Switch back to Light Mode
                themeService.SetTheme(AppTheme.Light);
                var lightAgainTip = new ToolTip { Content = "Restored light tooltip" };
                lightAgainTip.ApplyTemplate();
                Assert.Equal(lightBg, Assert.IsType<SolidColorBrush>(lightAgainTip.Background).Color);
            }
            finally
            {
                app.Resources.MergedDictionaries.Clear();
                foreach (var dict in previousDictionaries)
                {
                    app.Resources.MergedDictionaries.Add(dict);
                }
            }
        });
    }

    private static T? FindByAutomationId<T>(DependencyObject root, string automationId) where T : DependencyObject
    {
        if (root is T typed && string.Equals(AutomationProperties.GetAutomationId(root), automationId, StringComparison.Ordinal))
        {
            return typed;
        }

        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is DependencyObject dep)
            {
                var found = FindByAutomationId<T>(dep, automationId);
                if (found is not null)
                {
                    return found;
                }
            }
        }

        return null;
    }

    private static double ContrastRatio(Color a, Color b)
    {
        var l1 = RelativeLuminance(a);
        var l2 = RelativeLuminance(b);
        var lighter = Math.Max(l1, l2);
        var darker = Math.Min(l1, l2);
        return (lighter + 0.05) / (darker + 0.05);
    }

    private static double RelativeLuminance(Color c)
    {
        static double Channel(byte v)
        {
            var s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    }

    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var app = System.Windows.Application.Current
                    ?? new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                if (app.Resources.MergedDictionaries.Count == 0)
                {
                    app.Resources.MergedDictionaries.Add(new ResourceDictionary
                    {
                        Source = new Uri("/AutoClicker.App;component/Themes/Light.xaml", UriKind.Relative)
                    });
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
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
