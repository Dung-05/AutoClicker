using AutoClicker.Core.Enums;
using AutoClicker.Core.Hotkeys;
using AutoClicker.Core.Settings;

namespace AutoClicker.Core.Tests.Settings;

public sealed class ApplicationSettingsTests
{
    private static readonly HotkeyBinding CtrlF5 = new(HotkeyModifiers.Control, 0x74);
    private static readonly HotkeyBinding CtrlAltF6 = new(HotkeyModifiers.Control | HotkeyModifiers.Alt, 0x75);
    private static readonly HotkeyBinding F9 = new(HotkeyModifiers.None, HotkeyDefaults.VkF9);
    private static readonly HotkeyBinding F12 = new(HotkeyModifiers.None, HotkeyDefaults.VkF12);

    [Fact]
    public void CreateDefault_AssignsExpectedThemeLanguageAndF9EmergencyStop()
    {
        var settings = ApplicationSettings.CreateDefault();

        Assert.Equal(ApplicationSettings.CurrentVersion, settings.Version);
        Assert.Equal(AppTheme.Light, settings.Theme);
        Assert.Equal(AppLanguage.English, settings.Language);
        Assert.Equal(new HotkeySetting(new HotkeyBinding(HotkeyModifiers.None, HotkeyDefaults.VkOemPlus), true), settings.Hotkeys[HotkeyAction.StartStop]);
        Assert.Equal(new HotkeySetting(null, true), settings.Hotkeys[HotkeyAction.PauseResume]);
        Assert.Equal(new HotkeySetting(F9, true), settings.Hotkeys[HotkeyAction.EmergencyStop]);
        Assert.NotEqual(F12, settings.Hotkeys[HotkeyAction.EmergencyStop].Binding);
    }

    [Fact]
    public void SerializeAndDeserialize_RoundTripsThemeLanguageAndCustomHotkeys()
    {
        var original = new ApplicationSettings
        {
            Theme = AppTheme.Dark,
            Language = AppLanguage.Vietnamese,
            Hotkeys = new Dictionary<HotkeyAction, HotkeySetting>
            {
                [HotkeyAction.StartStop] = new(CtrlF5, Enabled: false),
                [HotkeyAction.PauseResume] = new(CtrlAltF6, Enabled: true),
                [HotkeyAction.EmergencyStop] = new(F12, Enabled: true)
            }
        };

        var json = SettingsSerializer.Serialize(original);
        var restored = SettingsSerializer.Deserialize(json);

        Assert.Equal(original.Version, restored.Version);
        Assert.Equal(AppTheme.Dark, restored.Theme);
        Assert.Equal(AppLanguage.Vietnamese, restored.Language);
        Assert.Equal(original.Hotkeys[HotkeyAction.StartStop], restored.Hotkeys[HotkeyAction.StartStop]);
        Assert.Equal(original.Hotkeys[HotkeyAction.PauseResume], restored.Hotkeys[HotkeyAction.PauseResume]);
        Assert.Equal(original.Hotkeys[HotkeyAction.EmergencyStop], restored.Hotkeys[HotkeyAction.EmergencyStop]);
    }

    [Fact]
    public void Deserialize_EmptyJsonObject_FallsBackToDefaultsIncludingF9()
    {
        var restored = SettingsSerializer.Deserialize("{}");

        Assert.Equal(ApplicationSettings.CurrentVersion, restored.Version);
        Assert.Equal(AppTheme.Light, restored.Theme);
        Assert.Equal(AppLanguage.English, restored.Language);
        Assert.Equal(F9, restored.Hotkeys[HotkeyAction.EmergencyStop].Binding);
        Assert.True(restored.Hotkeys[HotkeyAction.EmergencyStop].Enabled);
        Assert.Equal(new HotkeyBinding(HotkeyModifiers.None, HotkeyDefaults.VkOemPlus), restored.Hotkeys[HotkeyAction.StartStop].Binding);
        Assert.Null(restored.Hotkeys[HotkeyAction.PauseResume].Binding);
    }

    [Fact]
    public void Deserialize_PartialSettings_PreservesCustomHotkeyAndFillsMissingDefaults()
    {
        const string json = """
        {
          "Theme": "Dark",
          "Hotkeys": {
            "StartStop": {
              "Binding": {
                "Modifiers": "Control",
                "VirtualKey": 116
              },
              "Enabled": false
            }
          }
        }
        """;

        var restored = SettingsSerializer.Deserialize(json);

        Assert.Equal(AppTheme.Dark, restored.Theme);
        Assert.Equal(AppLanguage.English, restored.Language);
        Assert.Equal(new HotkeySetting(CtrlF5, Enabled: false), restored.Hotkeys[HotkeyAction.StartStop]);
        Assert.Equal(new HotkeySetting(null, Enabled: true), restored.Hotkeys[HotkeyAction.PauseResume]);
        Assert.Equal(new HotkeySetting(F9, Enabled: true), restored.Hotkeys[HotkeyAction.EmergencyStop]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-json")]
    [InlineData("null")]
    [InlineData("""{"Version": 99}""")]
    [InlineData("""{"Theme": "Neon"}""")]
    [InlineData("""{"Theme": 999}""")]
    [InlineData("""{"Language": 999}""")]
    [InlineData("""{"Hotkeys": {"StartStop": {"Binding": {"Modifiers": "None", "VirtualKey": 0}, "Enabled": true}}}""")]
    [InlineData("""{"Hotkeys": {"StartStop": {"Binding": {"Modifiers": "None", "VirtualKey": 120}, "Enabled": true}}}""")]
    public void Deserialize_InvalidOrUnsupportedSettings_ThrowsSettingsFormatException(string json)
    {
        Assert.Throws<SettingsFormatException>(() => SettingsSerializer.Deserialize(json));
    }

    [Theory]
    [InlineData("""{"Hotkeys": {"EmergencyStop": {"Binding": {"Modifiers": "None", "VirtualKey": 120}, "Enabled": false}}}""")]
    [InlineData("""{"Hotkeys": {"EmergencyStop": {"Binding": null, "Enabled": true}}}""")]
    public void Deserialize_DisabledOrClearedEmergencyStop_ThrowsSettingsFormatException(string json)
    {
        Assert.Throws<SettingsFormatException>(() => SettingsSerializer.Deserialize(json));
    }

    [Fact]
    public void Serialize_DisabledEmergencyStop_ThrowsSettingsFormatException()
    {
        var unsafeSettings = new ApplicationSettings
        {
            Hotkeys = new Dictionary<HotkeyAction, HotkeySetting>
            {
                [HotkeyAction.StartStop] = new(CtrlF5, Enabled: true),
                [HotkeyAction.PauseResume] = new(null, Enabled: true),
                [HotkeyAction.EmergencyStop] = new(F9, Enabled: false)
            }
        };

        Assert.Throws<SettingsFormatException>(() => SettingsSerializer.Serialize(unsafeSettings));
    }

    [Fact]
    public void Deserialize_LegacySettingsWithConflictingUserBinding_PreservesUserBindingAndUnbindsNewDefault()
    {
        const string json = """
        {
          "Theme": "Dark",
          "Hotkeys": {
            "StartStop": {
              "Binding": {
                "Modifiers": "Control, Alt",
                "VirtualKey": 80
              },
              "Enabled": true
            }
          }
        }
        """;

        var restored = SettingsSerializer.Deserialize(json);

        var expectedUserBinding = new HotkeyBinding(HotkeyModifiers.Control | HotkeyModifiers.Alt, HotkeyDefaults.VkP);
        Assert.Equal(expectedUserBinding, restored.Hotkeys[HotkeyAction.StartStop].Binding);
        Assert.Null(restored.Hotkeys[HotkeyAction.MacroPlaybackStartStop].Binding);
        Assert.Equal(HotkeyDefaults.For(HotkeyAction.MacroRecordingToggle), restored.Hotkeys[HotkeyAction.MacroRecordingToggle].Binding);
        Assert.Equal(F9, restored.Hotkeys[HotkeyAction.EmergencyStop].Binding);
    }

    [Fact]
    public void Deserialize_ExplicitDuplicateBindings_ThrowsSettingsFormatException()
    {
        const string json = """
        {
          "Hotkeys": {
            "StartStop": {
              "Binding": { "Modifiers": "Control", "VirtualKey": 116 },
              "Enabled": true
            },
            "MacroRecordingToggle": {
              "Binding": { "Modifiers": "Control", "VirtualKey": 116 },
              "Enabled": true
            }
          }
        }
        """;

        Assert.Throws<SettingsFormatException>(() => SettingsSerializer.Deserialize(json));
    }

    [Fact]
    public void CreateDefault_IncludesExpectedOverlayDefaults()
    {
        var settings = ApplicationSettings.CreateDefault();

        Assert.True(settings.Overlay.Enabled);
        Assert.False(settings.Overlay.StartHidden);
        Assert.True(settings.Overlay.AlwaysOnTop);
        Assert.Equal(0.92, settings.Overlay.Opacity, 3);
        Assert.False(settings.Overlay.MiniMode);
        Assert.True(settings.Overlay.RememberPosition);
        Assert.Null(settings.Overlay.Left);
        Assert.Null(settings.Overlay.Top);
    }

    [Fact]
    public void Deserialize_NullOverlay_RecoversWithDefaults()
    {
        const string json = """{ "Theme": "Dark", "Overlay": null }""";

        var restored = SettingsSerializer.Deserialize(json);

        Assert.Equal(AppTheme.Dark, restored.Theme);
        Assert.NotNull(restored.Overlay);
        Assert.True(restored.Overlay.Enabled);
        Assert.True(restored.Overlay.AlwaysOnTop);
    }

    [Fact]
    public void NormalizeAndValidate_ClampsOutOfRangeOpacity_AndPreservesNegativeCoordinates()
    {
        var settings = new ApplicationSettings
        {
            Overlay = new OverlaySettings
            {
                Opacity = 0.05,
                Left = -1200,
                Top = -200
            }
        }.NormalizeAndValidate();

        Assert.Equal(OverlaySettings.MinOpacity, settings.Overlay.Opacity);
        Assert.Equal(-1200, settings.Overlay.Left);
        Assert.Equal(-200, settings.Overlay.Top);

        var highOpacity = (settings with { Overlay = settings.Overlay with { Opacity = 2.5 } }).NormalizeAndValidate();
        Assert.Equal(OverlaySettings.MaxOpacity, highOpacity.Overlay.Opacity);
    }

    [Fact]
    public void Deserialize_NonFiniteOverlayOpacity_ThrowsSettingsFormatException()
    {
        var invalid = new ApplicationSettings
        {
            Overlay = new OverlaySettings { Opacity = double.NaN }
        };

        Assert.Throws<SettingsFormatException>(() => invalid.NormalizeAndValidate());
    }
}
