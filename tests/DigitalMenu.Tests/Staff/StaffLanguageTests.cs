using DigitalMenu.Tests.Support;
using Microsoft.Playwright;

namespace DigitalMenu.Tests.Staff;

/// <summary>Смяна на езика в админ панела и таблото за поръчки.</summary>
[Parallelizable(ParallelScope.Self)]
public class StaffLanguageTests : SiteTest
{
    private static readonly string[] Views = ["menu", "stats", "reservations", "inventory", "shifts", "languages", "settings"];

    private ILocator LanguageMenu => Page.Locator(".lang:visible");

    // Видим текст на кирилица, без данните на заведението (имена на ястия, хора, категории)
    private const string CyrillicOutsideData = """
        () => {
          const data = ['Тестово бистро','Шопска салата','Айрян','Домашна лимонада','Шот "Текила Сънрайз"','Скрито ястие','Свършило ястие',
                        'Салати','Напитки','Мария Тестова','Кафе на зърна','Иван','Русский','М'];
          const found = new Set();
          const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
          while (walker.nextNode()) {
            const node = walker.currentNode, text = node.nodeValue.trim();
            if (['SCRIPT','STYLE'].includes(node.parentElement.tagName)) continue;
            if (/[а-я]/i.test(text) && !data.includes(text.replace(/^\d+× /, ''))) found.add(text);
          }
          document.querySelectorAll('[placeholder]').forEach(e => { if (/[а-я]/i.test(e.placeholder)) found.add(e.placeholder); });
          return [...found];
        }
        """;

    [Test, Description("Всеки текст е преведен на всички езици и пази местата за числа {n}")]
    public async Task Translations_AreComplete()
    {
        await Page.GotoAsync(Site + "admin.html");
        var problems = await Page.EvaluateAsync<string[]>("""
            () => {
              const holes = s => (s.match(/\{\w+\}/g) || []).sort().join();
              return STAFF_LANGS.flatMap(l => Object.keys(I18N.bg).flatMap(k =>
                !I18N[l]?.[k] ? [`${l}.${k}: липсва`] : holes(I18N[l][k]) !== holes(I18N.bg[k]) ? [`${l}.${k}: различни {…}`] : []));
            }
            """);
        Assert.That(problems, Is.Empty);
    }

    [TestCase("en")]
    [TestCase("de")]
    [TestCase("el")]
    [TestCase("ro")]
    [TestCase("tr")]
    [TestCase("fr")]
    [TestCase("it")]
    public async Task AdminAndOrders_HaveNoBulgarianLeft(string lang)
    {
        await SignInAsync("admin.html");
        await Expect(Page.Locator("#admin-items-table tr")).ToHaveCountAsync(6);
        await LanguageMenu.SelectOptionAsync(lang);
        await Expect(Page.Locator("html")).ToHaveAttributeAsync("lang", lang);
        foreach (var view in Views)
        {
            await Page.Locator($"#nav [data-go={view}]").ClickAsync();
            Assert.That(await Page.EvaluateAsync<string[]>(CyrillicOutsideData), Is.Empty, $"admin.html, изглед „{view}“");
        }

        await Page.GotoAsync(Site + "orders.html");
        await Expect(Page.Locator("[data-order-id]")).ToHaveCountAsync(2);
        Assert.That(await Page.EvaluateAsync<string[]>(CyrillicOutsideData), Is.Empty, "orders.html");
    }

    [Test, Description("Избраният език се помни след презареждане и важи и за поръчките")]
    public async Task Language_IsRememberedAndShared()
    {
        await Page.GotoAsync(Site + "admin.html");
        await LanguageMenu.SelectOptionAsync("en");
        await Page.ReloadAsync();
        await Expect(LanguageMenu).ToHaveValueAsync("en");
        await Expect(Page.Locator("#login-btn")).ToHaveTextAsync("Open the dashboard");
        await Page.GotoAsync(Site + "orders.html");
        await Expect(LanguageMenu).ToHaveValueAsync("en");
    }

    [Test, Description("Смяната на езика не изтрива въведеното във формата")]
    public async Task Language_ChangeKeepsTypedText()
    {
        await Page.GotoAsync(Site + "admin.html");
        await Page.Locator("#login-email").FillAsync("rado@test.bg");
        await LanguageMenu.SelectOptionAsync("fr");
        await Expect(Page.Locator("#login-email")).ToHaveValueAsync("rado@test.bg");
    }
}
