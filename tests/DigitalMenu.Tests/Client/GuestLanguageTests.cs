using DigitalMenu.Tests.Support;

namespace DigitalMenu.Tests.Client;

/// <summary>Смяна на езика в менюто за гости.</summary>
[Parallelizable(ParallelScope.Self)]
public class GuestLanguageTests : SiteTest
{
    [TestCaseSource(typeof(TestData), nameof(TestData.GuestLanguages))]
    public async Task Menu_IsShownInChosenLanguage(string lang)
    {
        await OpenMenuAsync();
        await Page.Locator("#language-select").SelectOptionAsync(lang);
        await Expect(Page.Locator("html")).ToHaveAttributeAsync("lang", lang);
        await Expect(Page.Locator("#categories-nav button")).ToHaveTextAsync([$"Salads-{lang}", $"Drinks-{lang}"]);
        await Expect(Dish($"Dish1-{lang}")).ToContainTextAsync($"About1-{lang}");
    }

    [Test, Description("Връщането на BG показва оригиналните имена")]
    public async Task Menu_CanSwitchBackToBulgarian()
    {
        await OpenMenuAsync();
        await Page.Locator("#language-select").SelectOptionAsync("en");
        await Page.Locator("#language-select").SelectOptionAsync("bg");
        await Expect(Dish("Шопска салата")).ToBeVisibleAsync();
    }

    [Test, Description("В кухнята поръчката пристига с българските имена, дори гостът да е избрал друг език")]
    public async Task Order_InForeignLanguage_KeepsBulgarianNamesForStaff()
    {
        await OpenMenuAsync("?table=3");
        await Page.Locator("#language-select").SelectOptionAsync("tr");
        await Dish("Dish2-tr").GetByRole(Microsoft.Playwright.AriaRole.Button).ClickAsync();
        await Page.Locator("#cart-fab").ClickAsync();
        await Page.Locator("#submit-order-btn").ClickAsync();
        await Expect(Page.Locator("#order-success-modal")).ToBeVisibleAsync();
        Assert.That((string?)Db.WritesTo("orders").Single()![0]!["items"]![0]!["name"], Is.EqualTo("Айрян"));
    }
}
