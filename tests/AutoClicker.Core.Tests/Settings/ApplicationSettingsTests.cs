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
}
