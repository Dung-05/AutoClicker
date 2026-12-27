using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using AutoClicker.App.Services;
using AutoClicker.App.Views;
using AutoClicker.Core.Enums;

namespace AutoClicker.App.Tests;

[Collection("WpfApplication")]
public sealed class DesignSystemFoundationTests
{
    private static readonly string[] ExpectedSemanticBrushKeys =
    [
        "Brush.WindowBackground",
        "Brush.Surface",
        "Brush.SurfaceAlt",
        "Brush.PopupBackground",
        "Brush.TextPrimary",
        "Brush.TextSecondary",
        "Brush.TextDisabled",
        "Brush.Accent",
        "Brush.AccentHover",
        "Brush.AccentPressed",
        "Brush.AccentForeground",
        "Brush.FocusRing",
        "Brush.Border",
        "Brush.InputBackground",
        "Brush.InputBorder",
        "Brush.DisabledBackground",
        "Brush.ItemHover",
        "Brush.ItemSelected",
        "Brush.ItemSelectedText",
        "Brush.Error",
        "Brush.Warning",
        "Brush.Success",
        "Brush.Recording",
        "Brush.RecordingForeground",
        "Brush.Banner.EmergencyBg",
        "Brush.Banner.RecordingBg",
        "Brush.Banner.Foreground",
        "Brush.OverlayScrim"
    ];

    [Fact]
    public void AllThemeDictionaries_DefineCompleteSemanticBrushParity_AndNoDuplicateControlStyles()
    {
        RunOnSta(() =>
        {
            var uris = new[]
            {
                new Uri("/AutoClicker.App;component/Themes/Light.xaml", UriKind.Relative),
                new Uri("/AutoClicker.App;component/Themes/Dark.xaml", UriKind.Relative),
                new Uri("/AutoClicker.App;component/Themes/HighContrast.xaml", UriKind.Relative)
            };

            foreach (var uri in uris)
            {
                var dict = new ResourceDictionary { Source = uri };
                Assert.Equal(ExpectedSemanticBrushKeys.Length, dict.Count);

                foreach (var key in ExpectedSemanticBrushKeys)
                {
                    Assert.True(dict.Contains(key), $"{uri} is missing semantic token '{key}'.");
                    Assert.IsType<SolidColorBrush>(dict[key]);
                }

                // Consolidated styles must live in Styles/Controls.xaml, not duplicated in Themes/*.xaml
                Assert.False(dict.Contains("NavButtonStyle"), $"{uri} should not duplicate NavButtonStyle.");
                Assert.False(dict.Contains(typeof(TextBlock)), $"{uri} should not duplicate implicit TextBlock style.");
            }
        });
    }

    [Fact]
    public void HighContrastTheme_MapsItemHoverToControl_AndSelectionToHighlightSystemColors()
    {
        RunOnSta(() =>
        {
            var app = System.Windows.Application.Current!;
            var previousDictionaries = app.Resources.MergedDictionaries.ToList();

            try
            {
                app.Resources.MergedDictionaries.Clear();
                var hcDict = new ResourceDictionary
                {
                    Source = new Uri("/AutoClicker.App;component/Themes/HighContrast.xaml", UriKind.Relative)
                };
                app.Resources.MergedDictionaries.Add(hcDict);

                // Verify direct resolution against current SystemColors
                Assert.Equal(SystemColors.ControlColor, GetColor(hcDict, "Brush.ItemHover"));
                Assert.Equal(SystemColors.HighlightColor, GetColor(hcDict, "Brush.ItemSelected"));
                Assert.Equal(SystemColors.HighlightTextColor, GetColor(hcDict, "Brush.ItemSelectedText"));

                // Verify dynamic resolution under representative Windows High Contrast dark scheme values
                // (WindowText=#FFFFFF, Control=#000000, Highlight=#1AEBFF, HighlightText=#000000)
                var simulatedHost = new Border();
                simulatedHost.Resources[SystemColors.ControlColorKey] = Color.FromRgb(0x00, 0x00, 0x00);
                simulatedHost.Resources[SystemColors.WindowTextColorKey] = Color.FromRgb(0xFF, 0xFF, 0xFF);
                simulatedHost.Resources[SystemColors.HighlightColorKey] = Color.FromRgb(0x1A, 0xEB, 0xFF);
                simulatedHost.Resources[SystemColors.HighlightTextColorKey] = Color.FromRgb(0x00, 0x00, 0x00);
                simulatedHost.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("/AutoClicker.App;component/Themes/HighContrast.xaml", UriKind.Relative)
                });

                var hoverBg = Assert.IsType<SolidColorBrush>(simulatedHost.FindResource("Brush.ItemHover")).Color;
                var textFg = Assert.IsType<SolidColorBrush>(simulatedHost.FindResource("Brush.TextPrimary")).Color;
                var selectedBg = Assert.IsType<SolidColorBrush>(simulatedHost.FindResource("Brush.ItemSelected")).Color;
                var selectedFg = Assert.IsType<SolidColorBrush>(simulatedHost.FindResource("Brush.ItemSelectedText")).Color;

                Assert.Equal(Color.FromRgb(0x00, 0x00, 0x00), hoverBg);
                Assert.Equal(Color.FromRgb(0x1A, 0xEB, 0xFF), selectedBg);
                Assert.Equal(Color.FromRgb(0x00, 0x00, 0x00), selectedFg);
                Assert.True(ContrastRatio(textFg, hoverBg) >= 4.5, "Hover background must remain legible behind TextPrimary in representative High Contrast dark scheme.");
                Assert.True(ContrastRatio(selectedFg, selectedBg) >= 4.5, "Selected text must remain legible on Highlight in representative High Contrast dark scheme.");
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

    [Fact]
    public void LightAndDarkThemes_MeetVerifiedWcagContrastTargets_AndSeparateRecordingFromError()
    {
        RunOnSta(() =>
        {
            var light = new ResourceDictionary { Source = new Uri("/AutoClicker.App;component/Themes/Light.xaml", UriKind.Relative) };
            var dark = new ResourceDictionary { Source = new Uri("/AutoClicker.App;component/Themes/Dark.xaml", UriKind.Relative) };

            foreach (var (name, theme) in new[] { ("Light", light), ("Dark", dark) })
            {
                var surface = GetColor(theme, "Brush.Surface");
                var surfaceAlt = GetColor(theme, "Brush.SurfaceAlt");
                var windowBg = GetColor(theme, "Brush.WindowBackground");
                var textPrimary = GetColor(theme, "Brush.TextPrimary");
                var textSecondary = GetColor(theme, "Brush.TextSecondary");
                var accent = GetColor(theme, "Brush.Accent");
                var accentFg = GetColor(theme, "Brush.AccentForeground");
                var inputBg = GetColor(theme, "Brush.InputBackground");
                var inputBorder = GetColor(theme, "Brush.InputBorder");
                var focusRing = GetColor(theme, "Brush.FocusRing");
                var itemSelected = GetColor(theme, "Brush.ItemSelected");
                var itemSelectedText = GetColor(theme, "Brush.ItemSelectedText");
                var error = GetColor(theme, "Brush.Error");
                var warning = GetColor(theme, "Brush.Warning");
                var success = GetColor(theme, "Brush.Success");
                var recording = GetColor(theme, "Brush.Recording");
                var recordingFg = GetColor(theme, "Brush.RecordingForeground");
                var bannerRecBg = GetColor(theme, "Brush.Banner.RecordingBg");
                var bannerEmgBg = GetColor(theme, "Brush.Banner.EmergencyBg");
                var bannerFg = GetColor(theme, "Brush.Banner.Foreground");

                Assert.True(ContrastRatio(textPrimary, surface) >= 4.5, $"{name} TextPrimary/Surface");
                Assert.True(ContrastRatio(textPrimary, surfaceAlt) >= 4.5, $"{name} TextPrimary/SurfaceAlt");
                Assert.True(ContrastRatio(textPrimary, windowBg) >= 4.5, $"{name} TextPrimary/WindowBackground");
                Assert.True(ContrastRatio(textSecondary, surface) >= 4.5, $"{name} TextSecondary/Surface");
                Assert.True(ContrastRatio(textSecondary, surfaceAlt) >= 4.5, $"{name} TextSecondary/SurfaceAlt");
                Assert.True(ContrastRatio(accentFg, accent) >= 4.5, $"{name} AccentForeground/Accent");
                Assert.True(ContrastRatio(inputBorder, inputBg) >= 3.0, $"{name} InputBorder/InputBackground");
                Assert.True(ContrastRatio(focusRing, surface) >= 3.0, $"{name} FocusRing/Surface");
                Assert.True(ContrastRatio(focusRing, surfaceAlt) >= 3.0, $"{name} FocusRing/SurfaceAlt");
                Assert.True(ContrastRatio(itemSelectedText, itemSelected) >= 4.5, $"{name} ItemSelectedText/ItemSelected");
                Assert.True(ContrastRatio(error, surface) >= 4.5, $"{name} Error/Surface");
                Assert.True(ContrastRatio(warning, surfaceAlt) >= 4.5, $"{name} Warning/SurfaceAlt");
                Assert.True(ContrastRatio(success, surface) >= 4.5, $"{name} Success/Surface");
                Assert.True(ContrastRatio(recording, surface) >= 4.5, $"{name} Recording/Surface");
                Assert.True(ContrastRatio(recordingFg, recording) >= 4.5, $"{name} RecordingForeground/Recording");
                Assert.True(ContrastRatio(bannerFg, bannerRecBg) >= 4.5, $"{name} Banner.Foreground/Banner.RecordingBg");
                Assert.True(ContrastRatio(bannerFg, bannerEmgBg) >= 4.5, $"{name} Banner.Foreground/Banner.EmergencyBg");

                // Recording must be semantically and visually distinct from Error
                Assert.NotEqual(error, recording);
                Assert.NotEqual(bannerEmgBg, bannerRecBg);
            }
        });
    }

    [Fact]
    public void ThemeService_SupportsRuntimeLightDarkAndHighContrastActivationDeactivation_WhilePreservingCurrentTheme()
    {
        RunOnSta(() =>
        {
            var app = System.Windows.Application.Current!;
            var previousDictionaries = app.Resources.MergedDictionaries.ToList();
            var isHighContrast = false;

            try
            {
                app.Resources.MergedDictionaries.Clear();
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/AutoClicker.App;component/Themes/Light.xaml", UriKind.Relative) });
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/AutoClicker.App;component/Styles/Controls.xaml", UriKind.Relative) });

                using var themeService = new ThemeService(() => isHighContrast);
                themeService.Initialize();

                Assert.Equal(AppTheme.Light, themeService.CurrentTheme);
                Assert.False(themeService.IsHighContrastActive);
                Assert.Equal("Themes/Light.xaml", themeService.ActiveThemePath);
                AssertActiveThemeEndsWith(app, "Themes/Light.xaml");

                // Switch to Dark at runtime
                var themeChangedCount = 0;
                var hcChangedCount = 0;
                themeService.ThemeChanged += (_, _) => themeChangedCount++;
                themeService.HighContrastChanged += (_, _) => hcChangedCount++;

                themeService.SetTheme(AppTheme.Dark);
                Assert.Equal(AppTheme.Dark, themeService.CurrentTheme);
                Assert.Equal(1, themeChangedCount);
                AssertActiveThemeEndsWith(app, "Themes/Dark.xaml");

                // Activate Windows High Contrast at runtime: CurrentTheme must stay Dark
                isHighContrast = true;
                themeService.RefreshHighContrastState();
                Assert.True(themeService.IsHighContrastActive);
                Assert.Equal(AppTheme.Dark, themeService.CurrentTheme);
                Assert.Equal(1, hcChangedCount);
                Assert.Equal(1, themeChangedCount);
                AssertActiveThemeEndsWith(app, "Themes/HighContrast.xaml");

                // Changing user preference to Light while High Contrast is active persists preference but keeps HighContrast active
                themeService.SetTheme(AppTheme.Light);
                Assert.Equal(AppTheme.Light, themeService.CurrentTheme);
                Assert.Equal(2, themeChangedCount);
                AssertActiveThemeEndsWith(app, "Themes/HighContrast.xaml");

                // Deactivate Windows High Contrast at runtime: restores Light theme
                isHighContrast = false;
                themeService.RefreshHighContrastState();
                Assert.False(themeService.IsHighContrastActive);
                Assert.Equal(2, hcChangedCount);
                Assert.Equal(AppTheme.Light, themeService.CurrentTheme);
                AssertActiveThemeEndsWith(app, "Themes/Light.xaml");

                // Ensure theme dictionary stayed at index 0 (ahead of Styles/Controls.xaml)
                Assert.Contains("Themes/Light.xaml", app.Resources.MergedDictionaries[0].Source!.OriginalString, StringComparison.OrdinalIgnoreCase);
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

    [Fact]
    public void SharedControlStyles_ResolveCleanly_AndApplyTemplatesWithoutMissingResources()
    {
        RunOnSta(() =>
        {
            var app = System.Windows.Application.Current!;
            var previousDictionaries = app.Resources.MergedDictionaries.ToList();

            try
            {
                app.Resources.MergedDictionaries.Clear();
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/AutoClicker.App;component/Themes/Light.xaml", UriKind.Relative) });
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/AutoClicker.App;component/Styles/Controls.xaml", UriKind.Relative) });
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/AutoClicker.App;component/Styles/ComboBox.xaml", UriKind.Relative) });
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/AutoClicker.App;component/Styles/ToolTip.xaml", UriKind.Relative) });

                var controls = app.Resources.MergedDictionaries[1];
                foreach (var key in new[]
                {
                    "PageTitleStyle",
                    "PageSubtitleStyle",
                    "GroupHeaderStyle",
                    "SectionTitleStyle",
                    "KpiValueStyle",
                    "FieldLabelStyle",
                    "CardStyle",
                    "InsetPanelStyle",
                    "NavButtonStyle",
                    "InputTextBoxStyle",
                    "PrimaryButtonStyle",
                    "SecondaryButtonStyle",
                    "ThemedToggleButtonStyle",
                    "ThemedRadioButtonStyle",
                    "ThemedCheckBoxStyle",
                    "ThemedListBoxStyle",
                    "ThemedListBoxItemStyle",
                    "StaticListBoxItemStyle",
                    "ThemedSliderStyle",
                    "ThemedProgressBarStyle"
                })
                {
                    Assert.True(controls.Contains(key), $"Controls.xaml missing '{key}'.");
                    Assert.IsType<Style>(controls[key]);
                }

                // Verify Slider & ProgressBar template parts instantiate cleanly
                var slider = new Slider { Style = (Style)controls["ThemedSliderStyle"], Minimum = 0.35, Maximum = 1.0, Value = 0.85 };
                slider.ApplyTemplate();
                Assert.NotNull(slider.Template.FindName("PART_Track", slider));

                var progress = new ProgressBar { Style = (Style)controls["ThemedProgressBarStyle"], Minimum = 0, Maximum = 100, Value = 40 };
                progress.ApplyTemplate();
                Assert.NotNull(progress.Template.FindName("PART_Track", progress));
                Assert.NotNull(progress.Template.FindName("PART_Indicator", progress));

                // Verify MainWindow instantiates cleanly with consolidated NavButtonStyle from Controls.xaml
                var mainWindow = new MainWindow(null!);
                Assert.NotNull(mainWindow);
                Assert.True(mainWindow.Resources.Contains("NavButtonStyle") || controls.Contains("NavButtonStyle"));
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

    private static void AssertActiveThemeEndsWith(System.Windows.Application app, string expectedSuffix)
    {
        var themeDicts = app.Resources.MergedDictionaries
            .Where(d => d.Source?.OriginalString.Contains("Themes/", StringComparison.OrdinalIgnoreCase) == true)
            .ToList();

        Assert.Single(themeDicts);
        Assert.EndsWith(expectedSuffix, themeDicts[0].Source!.OriginalString, StringComparison.OrdinalIgnoreCase);
    }

    private static Color GetColor(ResourceDictionary dict, string key)
        => Assert.IsType<SolidColorBrush>(dict[key]).Color;

    private static double ContrastRatio(Color a, Color b)
    {
        var l1 = RelativeLuminance(a);
        var l2 = RelativeLuminance(b);
        return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
    }

    private static double RelativeLuminance(Color c)
    {
        static double Linearize(byte channel)
        {
            var s = channel / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Linearize(c.R) + 0.7152 * Linearize(c.G) + 0.0722 * Linearize(c.B);
    }

    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                _ = System.Windows.Application.Current ?? new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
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
