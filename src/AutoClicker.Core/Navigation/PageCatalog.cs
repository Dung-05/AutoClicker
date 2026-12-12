namespace AutoClicker.Core.Navigation;

public static class PageCatalog
{
    private static readonly IReadOnlyList<PageDefinition> Definitions = Array.AsReadOnly<PageDefinition>(
    [
        new(ApplicationPage.Dashboard, 2, "Nav.Dashboard", "Page.Dashboard.Description"),
        new(ApplicationPage.Advanced, 3, "Nav.Advanced", "Page.Advanced.Description"),
        new(ApplicationPage.MacroRecorder, 5, "Nav.MacroRecorder", "Page.MacroRecorder.Description"),
        new(ApplicationPage.Hotkeys, 4, "Nav.Hotkeys", "Page.Hotkeys.Description"),
        new(ApplicationPage.Profiles, 7, "Nav.Profiles", "Page.Profiles.Description"),
        new(ApplicationPage.Settings, 7, "Nav.Settings", "Page.Settings.Description"),
        new(ApplicationPage.About, 9, "Nav.About", "Page.About.Description")
    ]);

    public static IReadOnlyList<PageDefinition> All => Definitions;

    public static PageDefinition Get(ApplicationPage page)
    {
        foreach (var definition in Definitions)
        {
            if (definition.Id == page)
            {
                return definition;
            }
        }

        throw new ArgumentOutOfRangeException(nameof(page), page, "The page is not part of the application navigation.");
    }
}
