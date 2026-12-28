using System.Text.Json.Nodes;
using DigitalMenu.Tests.Support;
using Microsoft.Playwright;

namespace DigitalMenu.Tests.Staff;

/// <summary>Админ панелът: вход, артикули, резервации, модули и превод.</summary>
[Parallelizable(ParallelScope.Self)]
public class AdminTests : SiteTest
{
    private ILocator Dashboard => Page.Locator("#admin-dashboard");
    private ILocator Row(string text) => Page.Locator("#admin-items-table tr").Filter(new() { HasText = text });
    private ILocator Toast => Page.Locator(".toast");

    private async Task OpenAdminAsync(string view = "menu")
    {
        await SignInAsync("admin.html");
        await Expect(Dashboard).ToBeVisibleAsync();
        await Expect(Row("Шопска салата")).ToHaveCountAsync(1);
        if (view != "menu") await Page.Locator($"#nav [data-go={view}]").ClickAsync();
    }

    [Test, Description("Грешна парола не пуска в панела")]
    public async Task SignIn_WrongPassword_IsRejected()
    {
        await SignInAsync("admin.html", password: "грешна");
        await Expect(Toast).ToContainTextAsync("Грешка при вход");
        await Expect(Dashboard).ToBeHiddenAsync();
    }

    [Test, Description("Вярна парола отваря панела с всички артикули")]
    public async Task SignIn_ShowsAllItems()
    {
        await OpenAdminAsync();
        await Expect(Page.Locator("#items-count")).ToHaveTextAsync("6 позиции");
        await Expect(Page.Locator("#venue-name")).ToHaveTextAsync("Тестово бистро");
    }

    [Test, Description("Артикулите са в реда на категориите от менюто, а вътре в категорията — по номер")]
    public async Task Items_AreSortedByCategoryAndId()
    {
        Db.Table("menu_items").Clear();
        foreach (var dish in TestData.ShuffledMenu()) Db.Table("menu_items").Add(dish!.DeepClone());
        await SignInAsync("admin.html");
        await Expect(Page.Locator("#admin-items-table tr td:nth-child(2)")).ToHaveTextAsync(TestData.SortedMenuNames());
        await Expect(Page.Locator("#admin-items-cards p.truncate")).ToHaveTextAsync(TestData.SortedMenuNames());
    }

    [Test, Description("Нов артикул се записва и се появява в списъка")]
    public async Task Item_CanBeAdded()
    {
        await OpenAdminAsync();
        await Page.Locator("#new-item-btn").ClickAsync();
        await Page.Locator("#item-name").FillAsync("Таратор");
        await Page.Locator("#item-category").FillAsync("Супи");
        await Page.Locator("#item-price").FillAsync("3.50");
        await Page.Locator("#submit-form-btn").ClickAsync();
        await Expect(Toast).ToContainTextAsync("Артикулът е запазен.");
        await Expect(Row("Таратор")).ToContainTextAsync("€3.5");
    }

    [Test, Description("Закъснелият фокус на „Име“ не мести курсора, ако вече се пише в друго поле")]
    public async Task NewItem_DoesNotStealFocus()
    {
        await OpenAdminAsync();
        var focused = await Page.EvaluateAsync<string>("""
            async () => {
              document.getElementById('new-item-btn').click();
              document.getElementById('item-price').focus();
              await new Promise(r => setTimeout(r, 600));
              return document.activeElement.id;
            }
            """);
        Assert.That(focused, Is.EqualTo("item-price"));
    }

    [Test, Description("При отваряне на формата курсорът отива в „Име“")]
    public async Task NewItem_FocusesName()
    {
        await OpenAdminAsync();
        await Page.Locator("#new-item-btn").ClickAsync();
        await Expect(Page.Locator("#item-name")).ToBeFocusedAsync();
    }

    [TestCase("Шопска салата", TestName = "Item_CanBeEdited")]
    [TestCase("Шот \"Текила Сънрайз\"", TestName = "Item_WithQuotesInName_CanBeEdited")]
    public async Task Item_Edit(string name)
    {
        await OpenAdminAsync();
        await Row(name).GetByRole(AriaRole.Button, new() { Name = "Редактирай" }).ClickAsync();
        await Expect(Page.Locator("#item-name")).ToHaveValueAsync(name);
        await Page.Locator("#item-price").FillAsync("5.55");
        await Page.Locator("#submit-form-btn").ClickAsync();
        await Expect(Row(name)).ToContainTextAsync("€5.55");
        Assert.That(Db.WritesTo("menu_items", "PATCH").Count(), Is.EqualTo(1));
    }

    [Test, Description("Ако базата не промени нищо (изтекъл вход, няма право), панелът не казва „запазен“ и пази въведеното")]
    public async Task Item_EditIgnoredByDatabase_ShowsErrorAndKeepsForm()
    {
        const string name = "Шопска салата";
        await OpenAdminAsync();
        Db.IgnoreWritesTo = "menu_items";
        await Row(name).GetByRole(AriaRole.Button, new() { Name = "Редактирай" }).ClickAsync();
        await Page.Locator("#item-price").FillAsync("5.55");
        await Page.Locator("#submit-form-btn").ClickAsync();
        await Expect(Toast).ToContainTextAsync("нищо не беше променено");
        await Expect(Page.Locator("#submit-form-btn")).ToHaveTextAsync("Запази промените");
        await Expect(Page.Locator("#item-price")).ToBeVisibleAsync();
        await Expect(Page.Locator("#item-price")).ToHaveValueAsync("5.55");
        await Expect(Row(name)).ToContainTextAsync("€4.8");

        Db.IgnoreWritesTo = null;
        await Page.Locator("#submit-form-btn").ClickAsync();
        await Expect(Toast.Filter(new() { HasText = "Артикулът е запазен." })).ToBeVisibleAsync();
        await Expect(Row(name)).ToContainTextAsync("€5.55");
    }

    [Test, Description("При грешка от сървъра новият артикул не се губи")]
    public async Task Item_AddFails_ShowsErrorAndKeepsForm()
    {
        await OpenAdminAsync();
        Db.FailWritesTo = "menu_items";
        await Page.Locator("#new-item-btn").ClickAsync();
        await Page.Locator("#item-name").FillAsync("Таратор");
        await Page.Locator("#item-category").FillAsync("Супи");
        await Page.Locator("#item-price").FillAsync("3.50");
        await Page.Locator("#submit-form-btn").ClickAsync();
        await Expect(Toast).ToContainTextAsync("Сървърът не отговаря");
        await Expect(Page.Locator("#item-name")).ToBeVisibleAsync();
        await Expect(Page.Locator("#item-name")).ToHaveValueAsync("Таратор");
        await Expect(Page.Locator("#submit-form-btn")).ToBeEnabledAsync();
    }

    [TestCase("Изтрий", TestName = "Item_DeleteIgnoredByDatabase_ShowsError")]
    [TestCase("Наличен", TestName = "Item_AvailabilityIgnoredByDatabase_ShowsError")]
    public async Task Item_ActionIgnoredByDatabase(string button)
    {
        await OpenAdminAsync();
        Db.IgnoreWritesTo = "menu_items";
        Page.Dialog += async (_, d) => await d.AcceptAsync();
        await Row("Айрян").GetByRole(AriaRole.Button, new() { Name = button }).ClickAsync();
        await Expect(Toast).ToContainTextAsync("нищо не беше променено");
        await Expect(Row("Айрян")).ToHaveCountAsync(1);
    }

    [Test, Description("Изтриването става само след потвърждение")]
    public async Task Item_IsDeletedOnlyAfterConfirmation()
    {
        await OpenAdminAsync();
        var delete = Row("Айрян").GetByRole(AriaRole.Button, new() { Name = "Изтрий" });

        Page.Dialog += Dismiss;
        await delete.ClickAsync();
        await Expect(Row("Айрян")).ToHaveCountAsync(1);
        Assert.That(Db.WritesTo("menu_items", "DELETE"), Is.Empty);
        Page.Dialog -= Dismiss;

        Page.Dialog += async (_, d) => await d.AcceptAsync();
        await delete.ClickAsync();
        await Expect(Row("Айрян")).ToHaveCountAsync(0);

        static async void Dismiss(object? _, IDialog d) => await d.DismissAsync();
    }

    [Test, Description("Спряно от персонала ястие изчезва от менюто на гостите")]
    public async Task Item_MarkedSoldOut_DisappearsFromGuestMenu()
    {
        await OpenAdminAsync();
        await Row("Айрян").GetByRole(AriaRole.Button, new() { Name = "Наличен" }).ClickAsync();
        await Expect(Row("Айрян")).ToContainTextAsync("Изчерпан");
        await OpenMenuAsync();
        await Expect(Dish("Шопска салата")).ToBeVisibleAsync();
        await Expect(Dish("Айрян")).ToHaveCountAsync(0);
    }

    [Test, Description("Чакаща резервация може да се потвърди")]
    public async Task Reservation_CanBeConfirmed()
    {
        await OpenAdminAsync("reservations");
        await Expect(Page.Locator("#reservations-count")).ToHaveTextAsync("1 чакащи");
        await Page.Locator("#reservations-table").GetByRole(AriaRole.Button, new() { Name = "Потвърди" }).ClickAsync();
        await Expect(Page.Locator("#reservations-table")).ToContainTextAsync("Потвърдена");
        await Expect(Page.Locator("#reservations-count")).ToHaveTextAsync("0 чакащи");
    }

    [Test, Description("Отказана резервация изчезва от списъка")]
    public async Task Reservation_CanBeRejected()
    {
        await OpenAdminAsync("reservations");
        Page.Dialog += async (_, d) => await d.AcceptAsync();
        await Page.Locator("#reservations-table").GetByRole(AriaRole.Button, new() { Name = "Откажи" }).ClickAsync();
        await Expect(Page.Locator("#reservations-table tr")).ToHaveCountAsync(0);
        Assert.That((string?)Db.WritesTo("reservations", "PATCH").Single()!["status"], Is.EqualTo("cancelled"));
    }

    /// <summary>Изтекъл вход или липсващо право: базата не връща грешка, но не променя нищо.</summary>
    [TestCase("Потвърди", TestName = "Reservation_ConfirmIgnoredByDatabase_ShowsError")]
    [TestCase("Откажи", TestName = "Reservation_RejectIgnoredByDatabase_ShowsError")]
    public async Task Reservation_ActionIgnoredByDatabase(string button)
    {
        await OpenAdminAsync("reservations");
        Db.IgnoreWritesTo = "reservations";
        Page.Dialog += async (_, d) => await d.AcceptAsync();
        await Page.Locator("#reservations-table").GetByRole(AriaRole.Button, new() { Name = button }).ClickAsync();
        await Expect(Toast).ToContainTextAsync("нищо не беше променено");
        await Expect(Page.Locator("#reservations-table tr")).ToHaveCountAsync(1);
        await Expect(Page.Locator("#reservations-count")).ToHaveTextAsync("1 чакащи");
    }

    [Test, Description("Сигурност: HTML код в резервация се показва като текст и не се изпълнява")]
    public async Task Reservation_WithHtml_IsShownAsText()
    {
        const string attack = "<img src=x onerror=\"window.hacked=true\">";
        var r = Db.Table("reservations")[0]!;
        r["customer_name"] = attack;
        r["phone"] = attack;
        r["notes"] = attack;
        await OpenAdminAsync("reservations");
        await Expect(Page.Locator("#reservations-table tr")).ToHaveCountAsync(1);
        await Expect(Page.Locator("#reservations-table img")).ToHaveCountAsync(0);
        Assert.That(await Page.EvaluateAsync<bool>("() => window.hacked === true"), Is.False);
    }

    [Test, Description("Изключен модул изчезва от навигацията")]
    public async Task Module_CanBeSwitchedOff()
    {
        await OpenAdminAsync("settings");
        await Page.Locator(".module-toggle-checkbox[data-key=inventory]").UncheckAsync();
        await Page.Locator("#save-modules-btn").ClickAsync();
        await Expect(Toast).ToContainTextAsync("Настройките на модулите са запазени!");
        await Expect(Page.Locator("#nav [data-go=inventory]")).ToBeHiddenAsync();
        await Expect(Page.Locator("#nav [data-go=reservations]")).ToBeVisibleAsync();
    }

    [Test, Description("„Преведи менюто“ записва превода и гостът го вижда (DeepL е подменен)")]
    public async Task TranslateMenu_IsVisibleToGuests()
    {
        Db.Table("restaurant_settings").Single(s => (string?)s!["key"] == "enabled_languages")!["value"] = "en";
        var api = await TranslateApi.StartAsync(Context, Site);

        await OpenAdminAsync("languages");
        await Expect(Page.Locator(".language-checkbox[value=en]")).ToBeCheckedAsync();
        await Page.Locator("#translate-menu-btn").ClickAsync();
        await Expect(Page.Locator("#translate-status")).ToContainTextAsync("Готово!");
        Assert.That(api.Sent, Has.Count.EqualTo(3), "имена, описания и категории");

        await OpenMenuAsync();
        await Page.Locator("#language-select").SelectOptionAsync("en");
        await Expect(Dish("EN:Айрян")).ToBeVisibleAsync();
        await Expect(Page.Locator("#categories-nav")).ToContainTextAsync("EN:Салати");
    }

    [Test, Description("Меню с повече от 50 артикула се превежда на части")]
    public async Task TranslateMenu_BigMenu_IsSentInParts()
    {
        Db.Table("restaurant_settings").Single(s => (string?)s!["key"] == "enabled_languages")!["value"] = "en";
        for (var i = 0; i < 60; i++)
            Db.Table("menu_items").Add(new JsonObject { ["id"] = 500 + i, ["name"] = $"Ястие {i}", ["category"] = "Салати", ["price"] = 1, ["description"] = "", ["is_available"] = true });
        var api = await TranslateApi.StartAsync(Context, Site);

        await OpenAdminAsync("languages");
        await Expect(Page.Locator(".language-checkbox[value=en]")).ToBeCheckedAsync();
        await Page.Locator("#translate-menu-btn").ClickAsync();
        await Expect(Page.Locator("#translate-status")).ToContainTextAsync("Готово!");

        Assert.That(api.Sent.Select(s => s["text"]!.AsArray().Count), Is.EqualTo(new[] { 50, 16, 50, 16, 2 }));
        Assert.That((string?)Db.Table("menu_items").Last()!["translations"]!["en"]!["name"], Is.EqualTo("EN:Ястие 59"));
    }

    [Test, Description("Влязъл потребител, който не е администратор, не може да превежда")]
    public async Task TranslateMenu_NotAdmin_ShowsError()
    {
        Db.Table("restaurant_settings").Single(s => (string?)s!["key"] == "enabled_languages")!["value"] = "en";
        Db.IsAdmin = false;
        var api = await TranslateApi.StartAsync(Context, Site);

        await OpenAdminAsync("languages");
        await Expect(Page.Locator(".language-checkbox[value=en]")).ToBeCheckedAsync();
        await Page.Locator("#translate-menu-btn").ClickAsync();
        await Expect(Page.Locator("#translate-error")).ToContainTextAsync("Само влязъл администратор може да превежда.");
        await Expect(Page.Locator("#translate-menu-btn")).ToBeEnabledAsync();
        Assert.That(api.Sent, Is.Empty);
        Assert.That(Db.WritesTo("menu_items", "PATCH"), Is.Empty);
    }
}
