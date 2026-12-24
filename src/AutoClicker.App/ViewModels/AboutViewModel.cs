using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Input;
using AutoClicker.Application.Localization;
using AutoClicker.Core.Navigation;

namespace AutoClicker.App.ViewModels;

public sealed class AboutViewModel : ObservableObject
{
    private readonly ILocalizationService _localization;
    private readonly Func<string, bool> _openFile;
    private readonly string? _licensePath;
    private readonly string? _changelogPath;
    private readonly string? _noticesPath;
    private string? _statusMessage;

    public AboutViewModel(
        ILocalizationService localization,
        string? searchBaseDirectory = null,
        Func<string, bool>? openFile = null)
    {
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
        _openFile = openFile ?? DefaultOpenFile;

        var assembly = typeof(AboutViewModel).Assembly;
        ProductName = assembly.GetCustomAttribute<AssemblyProductAttribute>()?.Product ?? "AutoClicker";
        Version = ResolveVersion(assembly);
        Copyright = assembly.GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright
            ?? "Copyright (c) 2026 Cao Thanh Dũng";
        Developer = "Cao Thanh Dũng";

        var baseDir = searchBaseDirectory ?? AppContext.BaseDirectory;
        _licensePath = FindDocument(baseDir, "LICENSE");
        _changelogPath = FindDocument(baseDir, "CHANGELOG.md");
        _noticesPath = FindDocument(baseDir, "THIRD_PARTY_NOTICES.md");

        OpenLicenseCommand = new RelayCommand(() => OpenDocument(_licensePath, "LICENSE"), () => CanOpenLicense);
        OpenChangelogCommand = new RelayCommand(() => OpenDocument(_changelogPath, "CHANGELOG.md"), () => CanOpenChangelog);
        OpenThirdPartyNoticesCommand = new RelayCommand(() => OpenDocument(_noticesPath, "THIRD_PARTY_NOTICES.md"), () => CanOpenThirdPartyNotices);
    }

    public string Title => _localization.GetString("Nav.About");

    public string Description => _localization.GetString("Page.About.Description");

    public string ProductLabel => _localization.GetString("About.ProductLabel");

    public string ProductName { get; }

    public string VersionLabel => _localization.GetString("About.VersionLabel");

    public string Version { get; }

    public string DeveloperLabel => _localization.GetString("About.DeveloperLabel");

    public string Developer { get; }

    public string CopyrightLabel => _localization.GetString("About.CopyrightLabel");

    public string Copyright { get; }

    public string LicenseLabel => _localization.GetString("About.LicenseLabel");

    public string LicenseValue => _localization.GetString("About.LicenseValue");

    public string PlatformLabel => _localization.GetString("About.PlatformLabel");

    public string PlatformValue => _localization.GetString("About.PlatformValue");

    public string StatusLabel => _localization.GetString("About.StatusLabel");

    public string StatusValue => _localization.GetString("About.StatusValue");

    public string ThirdPartyTitle => _localization.GetString("About.ThirdPartyTitle");

    public string ThirdPartyBody => _localization.GetString("About.ThirdPartyBody");

    public string DocumentsTitle => _localization.GetString("About.DocumentsTitle");

    public string OpenLicenseText => _localization.GetString("About.OpenLicense");

    public string OpenChangelogText => _localization.GetString("About.OpenChangelog");

    public string OpenThirdPartyNoticesText => _localization.GetString("About.OpenThirdPartyNotices");

    public bool CanOpenLicense => _licensePath is not null;

    public bool CanOpenChangelog => _changelogPath is not null;

    public bool CanOpenThirdPartyNotices => _noticesPath is not null;

    public bool ShowDocumentsUnavailable => !CanOpenLicense || !CanOpenChangelog || !CanOpenThirdPartyNotices;

    public string DocumentsUnavailableText => _localization.GetString("About.DocumentsUnavailable");

    public string? StatusMessage
    {
        get => _statusMessage;
        private set
        {
            if (SetProperty(ref _statusMessage, value))
            {
                OnPropertyChanged(nameof(HasStatusMessage));
            }
        }
    }

    public bool HasStatusMessage => !string.IsNullOrEmpty(StatusMessage);

    public ICommand OpenLicenseCommand { get; }

    public ICommand OpenChangelogCommand { get; }

    public ICommand OpenThirdPartyNoticesCommand { get; }

    public void RefreshLocalization()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(ProductLabel));
        OnPropertyChanged(nameof(VersionLabel));
        OnPropertyChanged(nameof(DeveloperLabel));
        OnPropertyChanged(nameof(CopyrightLabel));
        OnPropertyChanged(nameof(LicenseLabel));
        OnPropertyChanged(nameof(LicenseValue));
        OnPropertyChanged(nameof(PlatformLabel));
        OnPropertyChanged(nameof(PlatformValue));
        OnPropertyChanged(nameof(StatusLabel));
        OnPropertyChanged(nameof(StatusValue));
        OnPropertyChanged(nameof(ThirdPartyTitle));
        OnPropertyChanged(nameof(ThirdPartyBody));
        OnPropertyChanged(nameof(DocumentsTitle));
        OnPropertyChanged(nameof(OpenLicenseText));
        OnPropertyChanged(nameof(OpenChangelogText));
        OnPropertyChanged(nameof(OpenThirdPartyNoticesText));
        OnPropertyChanged(nameof(DocumentsUnavailableText));
    }

    private void OpenDocument(string? path, string displayName)
    {
        if (string.IsNullOrEmpty(path) || !_openFile(path))
        {
            StatusMessage = string.Format(_localization.GetString("About.OpenFailed"), displayName);
            return;
        }

        StatusMessage = null;
    }

    private static string ResolveVersion(Assembly assembly)
    {
        var info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            var plusIndex = info.IndexOf('+');
            return plusIndex > 0 ? info[..plusIndex] : info;
        }

        return assembly.GetName().Version?.ToString(3) ?? "1.1.12";
    }

    private static string? FindDocument(string baseDirectory, string fileName)
    {
        var current = new DirectoryInfo(baseDirectory);
        for (var depth = 0; current is not null && depth < 6; depth++, current = current.Parent)
        {
            var candidate = Path.Combine(current.FullName, fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    internal static ProcessStartInfo CreateOpenStartInfo(string path)
    {
        if (string.IsNullOrEmpty(Path.GetExtension(path)))
        {
            var notepadInfo = new ProcessStartInfo("notepad.exe")
            {
                UseShellExecute = false
            };
            notepadInfo.ArgumentList.Add(path);
            return notepadInfo;
        }

        return new ProcessStartInfo(path)
        {
            UseShellExecute = true
        };
    }

    private static bool DefaultOpenFile(string path)
    {
        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            Process.Start(CreateOpenStartInfo(path));
            return true;
        }
        catch
        {
            return false;
        }
    }
}
