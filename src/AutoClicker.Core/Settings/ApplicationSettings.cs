using AutoClicker.Core.Enums;
using AutoClicker.Core.Hotkeys;

namespace AutoClicker.Core.Settings;

/// <summary>Represents a single persisted hotkey configuration entry.</summary>
public sealed record HotkeySetting(HotkeyBinding? Binding, bool Enabled = true);

/// <summary>Canonical application settings model for theme, language, and global hotkeys.</summary>
public sealed record ApplicationSettings
{
    public const int CurrentVersion = 1;

    public int Version { get; init; } = CurrentVersion;

    public AppTheme Theme { get; init; } = AppTheme.Light;

    public AppLanguage Language { get; init; } = AppLanguage.English;

    public IReadOnlyDictionary<HotkeyAction, HotkeySetting> Hotkeys { get; init; } = CreateDefaultHotkeys();

    public static ApplicationSettings CreateDefault() => new();

    public static IReadOnlyDictionary<HotkeyAction, HotkeySetting> CreateDefaultHotkeys()
    {
        var defaults = new Dictionary<HotkeyAction, HotkeySetting>();
        foreach (var action in Enum.GetValues<HotkeyAction>())
        {
            defaults[action] = new HotkeySetting(HotkeyDefaults.For(action), Enabled: true);
        }

        return defaults;
    }

    /// <summary>Validates settings invariants and fills missing optional hotkey entries with defaults.</summary>
    public ApplicationSettings NormalizeAndValidate()
    {
        if (Version != CurrentVersion)
        {
            throw new SettingsFormatException($"Unsupported settings version {Version}.");
        }

        if (!Enum.IsDefined(Theme))
        {
            throw new SettingsFormatException($"Unsupported application theme '{Theme}'.");
        }

        if (!Enum.IsDefined(Language))
        {
            throw new SettingsFormatException($"Unsupported application language '{Language}'.");
        }

        var normalizedHotkeys = new Dictionary<HotkeyAction, HotkeySetting>();
        if (Hotkeys is not null)
        {
            foreach (var (action, setting) in Hotkeys)
            {
                if (!Enum.IsDefined(action))
                {
                    throw new SettingsFormatException($"Unsupported hotkey action '{action}'.");
                }

                if (setting is null)
                {
                    throw new SettingsFormatException($"Hotkey setting for '{action}' cannot be null.");
                }

                normalizedHotkeys[action] = setting;
            }
        }

        foreach (var action in Enum.GetValues<HotkeyAction>())
        {
            if (!normalizedHotkeys.ContainsKey(action))
            {
                normalizedHotkeys[action] = new HotkeySetting(HotkeyDefaults.For(action), Enabled: true);
            }
        }

        var seenBindings = new HashSet<HotkeyBinding>();
        foreach (var (action, setting) in normalizedHotkeys)
        {
            if (!HotkeyDefaults.CanBeDisabled(action))
            {
                if (!setting.Enabled)
                {
                    throw new SettingsFormatException($"Hotkey action '{action}' cannot be disabled.");
                }

                if (setting.Binding is null)
                {
                    throw new SettingsFormatException($"Hotkey action '{action}' must have a binding.");
                }
            }

            if (setting.Binding is { } binding)
            {
                var issue = HotkeyKeys.Validate(binding);
                if (issue != HotkeyValidationIssue.None)
                {
                    throw new SettingsFormatException($"Hotkey binding for '{action}' is invalid ({issue}).");
                }

                if (!seenBindings.Add(binding))
                {
                    throw new SettingsFormatException($"Duplicate hotkey binding '{HotkeyKeys.Format(binding)}' for '{action}'.");
                }
            }
        }

        return this with { Hotkeys = normalizedHotkeys };
    }
}
