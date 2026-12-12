using System.Xml.Linq;

namespace AutoClicker.Application.Tests.Localization;

public sealed class ResourceParityTests
{
    private static HashSet<string> Keys(string file)
    {
        var path = Path.Combine(AppContext.BaseDirectory, file);
        return XDocument.Load(path).Root!.Elements("data").Select(e => (string)e.Attribute("name")!).ToHashSet();
    }

    [Fact]
    public void EnglishAndVietnameseDefineTheSameKeys()
    {
        var root = FindSourceDirectory();
        var english = Keys(Path.Combine(root, "Strings.resx"));
        var vietnamese = Keys(Path.Combine(root, "Strings.vi.resx"));

        Assert.Empty(english.Except(vietnamese));
        Assert.Empty(vietnamese.Except(english));
    }

    private static string FindSourceDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "src", "AutoClicker.Application", "Localization");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Localization resources were not found.");
    }
}
