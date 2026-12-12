using AutoClicker.Core.Navigation;

namespace AutoClicker.Core.Tests.Navigation;

public sealed class PageCatalogTests
{
    [Fact]
    public void All_ContainsEveryPageOnceInNavigationOrder()
    {
        var pages = PageCatalog.All;

        Assert.Equal(Enum.GetValues<ApplicationPage>(), pages.Select(page => page.Id));
        Assert.Equal(pages.Count, pages.Select(page => page.Id).Distinct().Count());
        Assert.All(pages, page => Assert.InRange(page.PlannedPhase, 1, 10));
        Assert.All(pages, page => Assert.False(string.IsNullOrWhiteSpace(page.TitleResourceKey)));
        Assert.All(pages, page => Assert.False(string.IsNullOrWhiteSpace(page.DescriptionResourceKey)));
    }

    [Fact]
    public void Get_UnknownPage_ThrowsArgumentOutOfRangeException()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PageCatalog.Get((ApplicationPage)int.MaxValue));
    }
}
