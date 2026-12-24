using System.IO;
using System.Xml.Linq;
using AutoClicker.App.ViewModels;
using AutoClicker.Application.Localization;
using AutoClicker.Core.Enums;
using AutoClicker.Core.Navigation;
using Xunit;

namespace AutoClicker.App.Tests;

public sealed class AboutAndPlaceholderTests
{
    [Fact]
    public void AboutViewModel_exposes_release_metadata_and_refreshes_localization()
    {
        var localization = new LocalizationService();
        var vm = new AboutViewModel(localization, AppContext.BaseDirectory, _ => true);

        Assert.Equal("AutoClicker", vm.ProductName);
        Assert.Equal("1.1.12", vm.Version);
        Assert.Equal("Cao Thanh Dũng", vm.Developer);
        Assert.Equal("Copyright (c) 2026 Cao Thanh Dũng", vm.Copyright);
        Assert.Equal("MIT License", vm.LicenseValue);
        Assert.Equal("Windows 10/11 x64", vm.PlatformValue);
        Assert.Equal("About", vm.Title);

        localization.SetLanguage(AppLanguage.Vietnamese);
        vm.RefreshLocalization();

        Assert.Equal("Giới thiệu", vm.Title);
        Assert.Equal("Giấy phép MIT", vm.LicenseValue);
        Assert.Equal("Windows 10/11 x64", vm.PlatformValue);
        Assert.Contains("SQLitePCLRaw", vm.ThirdPartyBody);
    }

    [Fact]
    public void AboutViewModel_discovers_and_opens_local_release_documents_when_present()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "AutoClicker_AboutTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var license = Path.Combine(tempDir, "LICENSE");
            var changelog = Path.Combine(tempDir, "CHANGELOG.md");
            var notices = Path.Combine(tempDir, "THIRD_PARTY_NOTICES.md");
            File.WriteAllText(license, "MIT");
            File.WriteAllText(changelog, "# Changelog");
            File.WriteAllText(notices, "# Notices");

            var opened = new List<string>();
            var vm = new AboutViewModel(new LocalizationService(), tempDir, path =>
            {
                opened.Add(path);
                return true;
            });

            Assert.True(vm.CanOpenLicense);
            Assert.True(vm.CanOpenChangelog);
            Assert.True(vm.CanOpenThirdPartyNotices);
            Assert.False(vm.ShowDocumentsUnavailable);

            vm.OpenLicenseCommand.Execute(null);
            vm.OpenChangelogCommand.Execute(null);
            vm.OpenThirdPartyNoticesCommand.Execute(null);

            Assert.Equal([license, changelog, notices], opened);
            Assert.False(vm.HasStatusMessage);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void AboutViewModel_reports_missing_documents_safely()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "AutoClicker_AboutMissing_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var vm = new AboutViewModel(new LocalizationService(), tempDir, _ => false);

            Assert.False(vm.CanOpenLicense);
            Assert.False(vm.CanOpenChangelog);
            Assert.False(vm.CanOpenThirdPartyNotices);
            Assert.True(vm.ShowDocumentsUnavailable);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Profiles_and_Settings_placeholders_explain_1_0_0_status_in_EN_and_VI()
    {
        var localization = new LocalizationService();
        var profiles = new PageContentViewModel(PageCatalog.Get(ApplicationPage.Profiles), localization);
        var settings = new PageContentViewModel(PageCatalog.Get(ApplicationPage.Settings), localization);

        Assert.Contains("future release", profiles.Description, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("session-only", settings.Description, StringComparison.OrdinalIgnoreCase);

        localization.SetLanguage(AppLanguage.Vietnamese);
        profiles.RefreshLocalization();
        settings.RefreshLocalization();

        Assert.Contains("1.0.0", profiles.Description);
        Assert.Contains("phiên làm việc", settings.Description);
    }

    [Fact]
    public void Release_documents_are_copied_to_output_and_excluded_from_single_file_publish()
    {
        string[] expectedDocs = ["LICENSE", "README.md", "CHANGELOG.md", "THIRD_PARTY_NOTICES.md"];

        foreach (var doc in expectedDocs)
        {
            Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, doc)), $"Expected '{doc}' in output directory.");
        }

        var csprojPath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "AutoClicker.App", "AutoClicker.App.csproj"));
        var xml = XDocument.Load(csprojPath);
        var content = xml.Descendants("Content")
            .FirstOrDefault(e => (e.Attribute("Include")?.Value ?? string.Empty).Contains("THIRD_PARTY_NOTICES.md", StringComparison.Ordinal));

        Assert.NotNull(content);
        var include = content!.Attribute("Include")!.Value;
        foreach (var doc in expectedDocs)
        {
            Assert.Contains(doc, include, StringComparison.Ordinal);
        }

        Assert.Equal("PreserveNewest", content.Element("CopyToOutputDirectory")?.Value);
        Assert.Equal("PreserveNewest", content.Element("CopyToPublishDirectory")?.Value);
        Assert.Equal("true", content.Element("ExcludeFromSingleFile")?.Value);
    }

    [Fact]
    public void CreateOpenStartInfo_uses_notepad_with_ArgumentList_for_LICENSE_and_shell_for_markdown()
    {
        var licensePath = @"C:\Program Files\Auto Clicker\LICENSE";
        var changelogPath = @"C:\Program Files\Auto Clicker\CHANGELOG.md";

        var licenseInfo = AboutViewModel.CreateOpenStartInfo(licensePath);
        Assert.Equal("notepad.exe", licenseInfo.FileName);
        Assert.False(licenseInfo.UseShellExecute);
        Assert.Equal([licensePath], licenseInfo.ArgumentList);
        Assert.Equal(string.Empty, licenseInfo.Arguments);

        var markdownInfo = AboutViewModel.CreateOpenStartInfo(changelogPath);
        Assert.Equal(changelogPath, markdownInfo.FileName);
        Assert.True(markdownInfo.UseShellExecute);
    }

    [Fact]
    public void OpenDocument_handles_launch_failure_gracefully()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "AutoClicker_AboutFail_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "LICENSE"), "MIT");
            var vm = new AboutViewModel(new LocalizationService(), tempDir, _ => false);

            vm.OpenLicenseCommand.Execute(null);

            Assert.True(vm.HasStatusMessage);
            Assert.Contains("LICENSE", vm.StatusMessage, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
}
