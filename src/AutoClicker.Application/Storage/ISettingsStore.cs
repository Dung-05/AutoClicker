using AutoClicker.Core.Settings;

namespace AutoClicker.Application.Storage;

/// <summary>
/// Loads and persists <see cref="ApplicationSettings"/> in the active application data directory.
/// </summary>
public interface ISettingsStore
{
    string SettingsPath { get; }

    ApplicationSettings Load();

    void Save(ApplicationSettings settings);
}
