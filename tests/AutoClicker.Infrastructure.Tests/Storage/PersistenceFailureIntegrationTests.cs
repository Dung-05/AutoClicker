using System.Text;
using AutoClicker.Core.Enums;
using AutoClicker.Core.Macros;
using AutoClicker.Core.Profiles;
using AutoClicker.Core.Settings;
using AutoClicker.Infrastructure.Storage;

namespace AutoClicker.Infrastructure.Tests.Storage;

public sealed class PersistenceFailureIntegrationTests : IDisposable
{
    private readonly string _tempDir;

    public PersistenceFailureIntegrationTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "AutoClickerStage72InfraTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void StoragePathResolver_PortableAndInstalledModes_IsolateAllThreeStores()
    {
        var portableBase = Path.Combine(_tempDir, "portable-app");
        var installedBase = Path.Combine(_tempDir, "installed-app");
        var installedRoot = Path.Combine(_tempDir, "localappdata-autoclicker");
        Directory.CreateDirectory(portableBase);
        Directory.CreateDirectory(installedBase);
        File.WriteAllText(Path.Combine(portableBase, "portable.flag"), string.Empty);

        var portableResolver = new StoragePathResolver(portableBase, installedRoot);
        var installedResolver = new StoragePathResolver(installedBase, installedRoot);

        Assert.True(portableResolver.IsPortable);
        Assert.False(installedResolver.IsPortable);
        Assert.Equal(Path.Combine(portableBase, "data"), portableResolver.DataDirectory);
        Assert.Equal(installedRoot, installedResolver.DataDirectory);

        var portableMacros = new SqliteMacroStore(portableResolver);
        var installedMacros = new SqliteMacroStore(installedResolver);
        portableMacros.Create(new MacroDocument { Name = "PortableOnly", Actions = [] });
        installedMacros.Create(new MacroDocument { Name = "InstalledOnly", Actions = [] });

        var portableProfiles = new JsonProfileStore(portableResolver);
        var installedProfiles = new JsonProfileStore(installedResolver);
        portableProfiles.SaveProfile(AutomationProfile.CreateDefault("PortableProf"));
        installedProfiles.SaveProfile(AutomationProfile.CreateDefault("InstalledProf"));

        var portableSettings = new JsonSettingsStore(portableResolver);
        var installedSettings = new JsonSettingsStore(installedResolver);
        portableSettings.Save(ApplicationSettings.CreateDefault() with { Theme = AppTheme.Dark });
        installedSettings.Save(ApplicationSettings.CreateDefault() with { Theme = AppTheme.Light });

        Assert.Equal("PortableOnly", Assert.Single(portableMacros.ListSummaries()).Name);
        Assert.Equal("InstalledOnly", Assert.Single(installedMacros.ListSummaries()).Name);
        Assert.Equal("PortableProf", Assert.Single(portableProfiles.ListProfiles()).Name);
        Assert.Equal("InstalledProf", Assert.Single(installedProfiles.ListProfiles()).Name);
        Assert.Equal(AppTheme.Dark, portableSettings.Load().Theme);
        Assert.Equal(AppTheme.Light, installedSettings.Load().Theme);
    }

    [Fact]
    public void AtomicWriteFailures_PreserveLastValidProfileSettingsAndSqliteTransaction()
    {
        var baseDir = Path.Combine(_tempDir, "failure-injection");
        var installedRoot = Path.Combine(_tempDir, "unused");
        Directory.CreateDirectory(baseDir);
        File.WriteAllText(Path.Combine(baseDir, "portable.flag"), string.Empty);
        var resolver = new StoragePathResolver(baseDir, installedRoot);

        // 1. Profile atomic commit failure preserves original profile and cleans .tmp
        var profileStore = new JsonProfileStore(resolver);
        var originalProfile = AutomationProfile.CreateDefault("Original");
        profileStore.SaveProfile(originalProfile);

        var failingProfileStore = new JsonProfileStore(
            resolver,
            (tmp, json) => File.WriteAllText(tmp, json, Encoding.UTF8),
            (_, _) => throw new IOException("Simulated profile replace failure."));
        Assert.Throws<IOException>(() => failingProfileStore.SaveProfile((originalProfile with { Name = "Corrupted" }).NormalizeAndValidate()));
        Assert.Empty(Directory.GetFiles(profileStore.ProfilesDirectory, "*.tmp"));
        Assert.Equal("Original", profileStore.LoadProfile(originalProfile.Id)!.Name);

        // 2. Settings atomic commit failure preserves original settings and cleans .tmp
        var settingsStore = new JsonSettingsStore(resolver);
        settingsStore.Save(ApplicationSettings.CreateDefault() with { Theme = AppTheme.Dark });
        var failingSettingsStore = new JsonSettingsStore(
            resolver,
            (tmp, json) => File.WriteAllText(tmp, json, Encoding.UTF8),
            (_, _) => throw new IOException("Simulated settings replace failure."));
        Assert.Throws<IOException>(() => failingSettingsStore.Save(ApplicationSettings.CreateDefault() with { Theme = AppTheme.Light }));
        Assert.Empty(Directory.GetFiles(resolver.DataDirectory, "*.tmp"));
        Assert.Equal(AppTheme.Dark, settingsStore.Load().Theme);

        // 3. SQLite mid-transaction failure rolls back and subsequent save recovers
        var macroStore = new SqliteMacroStore(resolver);
        var saved = macroStore.Create(new MacroDocument
        {
            Name = "BeforeFailure",
            Actions = [new MacroAction { Type = MacroActionType.Delay, DelayBefore = TimeSpan.FromMilliseconds(50) }]
        });
        macroStore.BeforeActionsWriteHook = () => throw new IOException("Simulated SQLite failure.");
        Assert.Throws<IOException>(() => macroStore.Save(saved with
        {
            Document = new MacroDocument { Name = "FailedUpdate", CreatedUtc = saved.Document.CreatedUtc, Actions = [] }
        }));
        macroStore.BeforeActionsWriteHook = null;

        Assert.Equal("BeforeFailure", macroStore.Load(saved.Id)!.Document.Name);
        macroStore.Save(saved with
        {
            Document = new MacroDocument { Name = "RecoveredUpdate", CreatedUtc = saved.Document.CreatedUtc, Actions = saved.Document.Actions }
        });
        Assert.Equal("RecoveredUpdate", macroStore.Load(saved.Id)!.Document.Name);
    }
}
