using DigitalMenu.Tests.Support;
using Microsoft.Playwright;

namespace DigitalMenu.Tests.Staff;

/// <summary>Таблото „Поръчки на живо“ за кухнята и сервитьорите.</summary>
[Parallelizable(ParallelScope.Self)]
public class OrdersBoardTests : SiteTest
{
    private ILocator Ticket(string table) =>
        Page.Locator("[data-order-id]").Filter(new() { Has = Page.GetByText($"Маса {table}", new() { Exact = true }) });

    private async Task OpenBoardAsync()
    {
        await SignInAsync("orders.html");
        await Expect(Page.Locator("#orders-dashboard")).ToBeVisibleAsync();
    }

    [Test, Description("Активните поръчки се виждат с маса, ястия и сума")]
    public async Task Board_ShowsActiveOrders()
    {
        await OpenBoardAsync();
        await Expect(Page.Locator("#orders-count")).ToHaveTextAsync("2 активни");
        await Expect(Ticket("7")).ToContainTextAsync("2× Шопска салата");
        await Expect(Ticket("7")).ToContainTextAsync("12.00 €");
        await Expect(Ticket("7")).ToContainTextAsync("преди 3 мин");
    }

    [Test, Description("Поръчка, чакаща над 10 минути, е маркирана в червено")]
    public async Task Order_WaitingOverTenMinutes_IsUrgent()
    {
        await OpenBoardAsync();
        await Expect(Page.Locator("[data-order-id].border-red-300")).ToHaveCountAsync(1);
        await Expect(Ticket("2")).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("border-red-300"));
    }

    [Test, Description("„Готова“ маха поръчката от таблото и я записва като завършена")]
    public async Task Order_MarkedReady_LeavesBoard()
    {
        await OpenBoardAsync();
        await Ticket("7").GetByRole(AriaRole.Button, new() { Name = "Готова" }).ClickAsync();
        await Expect(Ticket("7")).ToHaveCountAsync(0);
        await Expect(Page.Locator("#orders-count")).ToHaveTextAsync("1 активни");
        Assert.That((string?)Db.WritesTo("orders", "PATCH").Single()!["status"], Is.EqualTo("done"));
    }

    [Test, Description("Ако базата не промени нищо (изтекъл вход, няма право), „Готова“ показва грешка и поръчката остава")]
    public async Task Order_ReadyIgnoredByDatabase_ShowsErrorAndStays()
    {
        await OpenBoardAsync();
        Db.IgnoreWritesTo = "orders";
        await Ticket("7").GetByRole(AriaRole.Button, new() { Name = "Готова" }).ClickAsync();
        await Expect(Page.Locator(".toast")).ToContainTextAsync("нищо не беше променено");
        await Expect(Ticket("7")).ToHaveCountAsync(1);
        await Expect(Page.Locator("#orders-count")).ToHaveTextAsync("2 активни");

        Db.IgnoreWritesTo = null;
        await Ticket("7").GetByRole(AriaRole.Button, new() { Name = "Готова" }).ClickAsync();
        await Expect(Ticket("7")).ToHaveCountAsync(0);
    }

    [Test, Description("При грешка от сървъра „Готова“ показва съобщение и поръчката остава")]
    public async Task Order_ReadyFails_ShowsErrorAndStays()
    {
        await OpenBoardAsync();
        Db.FailWritesTo = "orders";
        await Ticket("7").GetByRole(AriaRole.Button, new() { Name = "Готова" }).ClickAsync();
        await Expect(Page.Locator(".toast")).ToContainTextAsync("Сървърът не отговаря");
        await Expect(Ticket("7")).ToHaveCountAsync(1);
    }

    [Test, Description("Целият път: гостът поръчва, персоналът вижда поръчката")]
    public async Task GuestOrder_ReachesTheBoard()
    {
        await OpenMenuAsync("?table=9");
        await Dish("Домашна лимонада").GetByRole(AriaRole.Button).ClickAsync();
        await Page.Locator("#cart-fab").ClickAsync();
        await Page.Locator("#submit-order-btn").ClickAsync();
        await Expect(Page.Locator("#order-success-modal")).ToBeVisibleAsync();

        await OpenBoardAsync();
        await Expect(Ticket("9")).ToContainTextAsync("1× Домашна лимонада");
        await Expect(Ticket("9")).ToContainTextAsync("3.90 €");
    }

    [Test, Description("Сигурност: HTML код в поръчка се показва като текст и не се изпълнява")]
    public async Task Order_WithHtml_IsShownAsText()
    {
        const string attack = "<img src=x onerror=\"window.hacked=true\">";
        var order = Db.Table("orders")[0]!;
        order["table_number"] = attack;
        order["items"]![0]!["name"] = attack;
        await OpenBoardAsync();
        await Expect(Page.Locator("[data-order-id]")).ToHaveCountAsync(2);
        await Expect(Page.Locator("[data-order-id] img")).ToHaveCountAsync(0);
        Assert.That(await Page.EvaluateAsync<bool>("() => window.hacked === true"), Is.False);
    }
}
