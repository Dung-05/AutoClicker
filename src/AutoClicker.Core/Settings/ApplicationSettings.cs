using AutoClicker.Core.Enums;
using AutoClicker.Core.Hotkeys;

namespace AutoClicker.Core.Settings;

/// <summary>Represents a single persisted hotkey configuration entry.</summary>
public sealed record HotkeySetting(HotkeyBinding? Binding, bool Enabled = true);

/// <summary>Persisted presentation preferences for the compact floating Overlay window.</summary>
public sealed record OverlaySettings
{
    public const double MinOpacity = 0.35;
    public const double MaxOpacity = 1.0;

    public bool Enabled { get; init; } = true;

    public bool StartHidden { get; init; } = false;

    public bool AlwaysOnTop { get; init; } = true;

    public double Opacity { get; init; } = 0.92;

    public bool MiniMode { get; init; } = false;

    public bool RememberPosition { get; init; } = true;

    public double? Left { get; init; }

    public double? Top { get; init; }

    public OverlaySettings NormalizeAndValidate()
    {
        if (double.IsNaN(Opacity) || double.IsInfinity(Opacity))
        {
            throw new SettingsFormatException("Overlay opacity must be a finite number.");
        }

        if (Left is { } left && (double.IsNaN(left) || double.IsInfinity(left)))
        {
            throw new SettingsFormatException("Overlay Left coordinate must be a finite number.");
        }

        if (Top is { } top && (double.IsNaN(top) || double.IsInfinity(top)))
        {
            throw new SettingsFormatException("Overlay Top coordinate must be a finite number.");
        }

        var clampedOpacity = Math.Clamp(Opacity, MinOpacity, MaxOpacity);
        return clampedOpacity.Equals(Opacity) ? this : this with { Opacity = clampedOpacity };
    }
}

/// <summary>Canonical application settings model for theme, language, and global hotkeys.</summary>
public sealed record ApplicationSettings
{
    public const int CurrentVersion = 1;

    public int Version { get; init; } = CurrentVersion;

    public AppTheme Theme { get; init; } = AppTheme.Light;

    public AppLanguage Language { get; init; } = AppLanguage.English;

    public IReadOnlyDictionary<HotkeyAction, HotkeySetting> Hotkeys { get; init; } = CreateDefaultHotkeys();

    public OverlaySettings Overlay { get; init; } = new();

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

        var explicitBindings = new HashSet<HotkeyBinding>();
        foreach (var setting in normalizedHotkeys.Values)
        {
            if (setting.Binding is { } explicitBinding)
            {
                explicitBindings.Add(explicitBinding);
            }
        }

        foreach (var action in Enum.GetValues<HotkeyAction>())
        {
            if (!normalizedHotkeys.ContainsKey(action))
            {
                var defaultBinding = HotkeyDefaults.For(action);
                if (defaultBinding is { } binding && HotkeyDefaults.CanBeDisabled(action) && explicitBindings.Contains(binding))
                {
                    // Preserve existing user bindings when a newly introduced action's default collides with one.
                    defaultBinding = null;
                }

                normalizedHotkeys[action] = new HotkeySetting(defaultBinding, Enabled: true);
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

        var normalizedOverlay = (Overlay ?? new OverlaySettings()).NormalizeAndValidate();

        return this with { Hotkeys = normalizedHotkeys, Overlay = normalizedOverlay };
    }
}
