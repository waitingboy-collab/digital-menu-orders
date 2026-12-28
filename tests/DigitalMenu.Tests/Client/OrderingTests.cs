using DigitalMenu.Tests.Support;
using Microsoft.Playwright;

namespace DigitalMenu.Tests.Client;

/// <summary>Менюто, което гостът вижда от QR кода: разглеждане, количка и поръчка.</summary>
[Parallelizable(ParallelScope.Self)]
public class OrderingTests : SiteTest
{
    private ILocator CartButton => Page.Locator("#cart-fab");
    private ILocator Cart => Page.Locator("#cart-modal");
    private ILocator TableInput => Page.Locator("#table-number-input");
    private ILocator Send => Page.Locator("#submit-order-btn");
    private ILocator OrderError => Page.Locator("#order-error");
    private ILocator TableError => Page.Locator("#table-number-error");
    private const string BadTable = "Номерът на маса трябва да е цяло число от 1 до 999.";

    private async Task AddAsync(string dish) => await Dish(dish).GetByRole(AriaRole.Button).ClickAsync();

    [Test, Description("Менюто се зарежда с името, категориите и цените")]
    public async Task Menu_Loads()
    {
        await OpenMenuAsync();
        await Expect(Page.Locator("#restaurant-title")).ToHaveTextAsync("Тестово бистро");
        await Expect(Page.Locator("#categories-nav button")).ToHaveTextAsync(["Напитки", "Салати"]);
        await Expect(Dish("Шопска салата").Locator(".price")).ToHaveTextAsync("4.80 €");
    }

    [Test, Description("Категориите са в реда на заведението, новите и артикулите без категория са накрая, а артикулите са по номер")]
    public async Task Menu_IsSortedByCategoryAndId()
    {
        Db.Table("menu_items").Clear();
        foreach (var dish in TestData.ShuffledMenu()) Db.Table("menu_items").Add(dish!.DeepClone());
        await OpenMenuAsync();
        await Expect(Page.Locator("#categories-nav button")).ToHaveTextAsync([.. TestData.CategoryOrder, "Десерти", "Супи", "Други"]);
        await Expect(Page.Locator("article.dish h3")).ToHaveTextAsync(TestData.SortedMenuNames());
    }

    [Test, Description("Скритите и свършилите ястия не се показват на гостите")]
    public async Task Menu_HidesUnavailableDishes()
    {
        await OpenMenuAsync();
        await Expect(Page.Locator("article.dish")).ToHaveCountAsync(4);
        await Expect(Dish("Скрито ястие")).ToHaveCountAsync(0);
        await Expect(Dish("Свършило ястие")).ToHaveCountAsync(0);
    }

    [TestCase("bg", "1 артикул", "3 артикула")]
    [TestCase("en", "1 item", "3 items")]
    public async Task CategoryCount_IsNeutral_ForFoodAndDrinks(string lang, string salads, string drinks)
    {
        await OpenMenuAsync();
        if (lang != "bg") await Page.Locator("#language-select").SelectOptionAsync(lang);
        await Expect(Page.Locator(".sec-head .cnt")).ToHaveTextAsync([drinks, salads]);
    }

    [Test, Description("Клик върху ястие отваря детайлите му")]
    public async Task Dish_Click_OpensDetails()
    {
        await OpenMenuAsync();
        await Dish("Шопска салата").Locator("h3").ClickAsync();
        await Expect(Page.Locator("#item-modal")).ToBeVisibleAsync();
        await Expect(Page.Locator("#item-modal-name")).ToHaveTextAsync("Шопска салата");
        await Expect(Page.Locator("#item-modal-price")).ToHaveTextAsync("4.80 €");
    }

    [Test, Description("При отваряне на менюто количката е празна")]
    public async Task Cart_IsEmptyOnLoad()
    {
        await OpenMenuAsync();
        await Expect(Dish("Айрян")).ToBeVisibleAsync();
        await Expect(CartButton).ToBeHiddenAsync();
    }

    [Test, Description("Добавянето обновява броя и сумата")]
    public async Task AddToOrder_UpdatesCountAndTotal()
    {
        await OpenMenuAsync();
        await AddAsync("Шопска салата");
        await AddAsync("Айрян");
        await Expect(Page.Locator("#cart-fab-count")).ToHaveTextAsync("2");
        await Expect(Page.Locator("#cart-fab-total")).ToHaveTextAsync("7.20 €");
    }

    [Test, Description("Количката се отваря и показва избраното")]
    public async Task CartPanel_ShowsSelectedDishes()
    {
        await OpenMenuAsync();
        await AddAsync("Айрян");
        await CartButton.ClickAsync();
        await Expect(Cart).ToBeVisibleAsync();
        await Expect(Cart.Locator(".cl-name")).ToHaveTextAsync("Айрян");
        await Expect(Page.Locator("#cart-total")).ToHaveTextAsync("2.40 €");
    }

    [Test, Description("Не може да се поръча повече от наличното")]
    public async Task AddToOrder_StopsAtAvailableStock()
    {
        await OpenMenuAsync();
        await AddAsync("Домашна лимонада"); // налични: 3
        var more = Dish("Домашна лимонада").GetByRole(AriaRole.Button, new() { Name = "+1" });
        await more.ClickAsync();
        await more.ClickAsync();
        await Expect(more).ToBeDisabledAsync();
        await Expect(Page.Locator("#cart-fab-count")).ToHaveTextAsync("3");
    }

    [Test, Description("Поръчката се изпраща с точните данни и гостът вижда потвърждение")]
    public async Task Order_IsSent_WithConfirmation()
    {
        await OpenMenuAsync();
        await AddAsync("Шопска салата");
        await Dish("Шопска салата").GetByRole(AriaRole.Button, new() { Name = "+1" }).ClickAsync();
        await AddAsync("Айрян");
        await CartButton.ClickAsync();
        await Expect(Page.Locator("#cart-total")).ToHaveTextAsync("12.00 €"); // 2 × 4.80 + 2.40
        await TableInput.FillAsync("7");
        await Send.ClickAsync();

        await Expect(Page.Locator("#order-success-modal")).ToBeVisibleAsync();
        await Expect(CartButton).ToBeHiddenAsync();

        var order = Db.WritesTo("orders").Single()![0]!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That((string?)order["table_number"], Is.EqualTo("7"));
            Assert.That((string?)order["status"], Is.EqualTo("new"));
            Assert.That((double)order["total"]!, Is.EqualTo(12.00).Within(0.001));
            Assert.That(order["items"]!.AsArray().Select(i => $"{i!["qty"]} × {i["name"]}"), Is.EqualTo(new[] { "2 × Шопска салата", "1 × Айрян" }));
        }
    }

    [TestCase("", TestName = "Order_WithoutTableNumber_IsNotSent")]
    [TestCase("   ", TestName = "Order_WithBlankTableNumber_IsNotSent")]
    public async Task Order_NeedsTableNumber(string table)
    {
        await OpenMenuAsync();
        await AddAsync("Айрян");
        await CartButton.ClickAsync();
        await TableInput.FillAsync(table);
        await Send.ClickAsync();
        await Expect(TableError).ToHaveTextAsync("Моля, въведи номер на маса.");
        await Expect(OrderError).ToBeHiddenAsync();
        Assert.That(Db.WritesTo("orders"), Is.Empty);
    }

    [Test, Description("Номер извън 1–999: съобщение до полето, въведеното и количката остават, нищо не се изпраща")]
    public async Task Order_BadTableNumber_ShowsErrorAndKeepsCart()
    {
        await OpenMenuAsync();
        await AddAsync("Айрян");
        await CartButton.ClickAsync();
        foreach (var table in new[] { "0", "-1", "1000", "007", "2.5", "1e2", "абв", "7а" })
        {
            await TableInput.FillAsync(table);
            await Expect(TableError, $"преди „{table}“").ToBeHiddenAsync(); // поправката маха старата грешка
            await Send.ClickAsync();
            await Expect(TableError, $"„{table}“").ToHaveTextAsync(BadTable);
            await Expect(TableInput).ToHaveAttributeAsync("aria-invalid", "true");
            await Expect(TableInput).ToBeFocusedAsync();
            await Expect(TableInput).ToHaveValueAsync(table);
            await Expect(Cart.Locator(".cl-name")).ToHaveTextAsync("Айрян");
            Assert.That(Db.WritesTo("orders"), Is.Empty, table);
        }

        // След поправка същата поръчка се изпраща
        await TableInput.FillAsync("8");
        await Expect(TableError).ToBeHiddenAsync();
        await Expect(TableInput).Not.ToHaveAttributeAsync("aria-invalid", "true");
        await Send.ClickAsync();
        await Expect(Page.Locator("#order-success-modal")).ToBeVisibleAsync();
        Assert.That((string?)Db.WritesTo("orders").Single()![0]!["table_number"], Is.EqualTo("8"));
    }

    [TestCase("1", "1")]
    [TestCase("999", "999")]
    [TestCase(" 42 ", "42")]
    public async Task Order_TableFrom1To999_IsSent(string typed, string sent)
    {
        await OpenMenuAsync();
        await AddAsync("Айрян");
        await CartButton.ClickAsync();
        await TableInput.FillAsync(typed);
        await Send.ClickAsync();
        await Expect(Page.Locator("#order-success-modal")).ToBeVisibleAsync();
        Assert.That((string?)Db.WritesTo("orders").Single()![0]!["table_number"], Is.EqualTo(sent));
    }

    [Test, Description("Двете съобщения за маса са на избрания език и се сменят заедно с него")]
    public async Task TableErrors_AreTranslated()
    {
        (string Lang, string Empty, string Bad)[] messages =
        [
            ("en", "Please enter your table number", "from 1 to 999"),
            ("de", "Tischnummer ein", "von 1 bis 999"),
            ("ru", "укажите номер стола", "от 1 до 999"),
            ("el", "Συμπλήρωσε τον αριθμό", "από 1 έως 999"),
            ("ro", "introduci numărul mesei", "de la 1 la 999"),
            ("tr", "masa numarasını girin", "1 ile 999 arasında"),
            ("fr", "indiquer le numéro de table", "de 1 à 999"),
            ("it", "Inserisci il numero del tavolo", "da 1 a 999"),
        ];
        // Прозорецът с поръчката покрива избора на език, затова езикът се сменя с програмно събитие
        async Task CheckAsync(Func<(string Lang, string Empty, string Bad), string> expected)
        {
            foreach (var m in messages)
            {
                await Page.Locator("#language-select").SelectOptionAsync(m.Lang, new() { Force = true });
                await Expect(TableError, m.Lang).ToContainTextAsync(expected(m));
            }
        }

        await OpenMenuAsync();
        await AddAsync("Айрян");
        await CartButton.ClickAsync();
        await Send.ClickAsync();
        await CheckAsync(m => m.Empty);
        await TableInput.FillAsync("1000");
        await Send.ClickAsync();
        await CheckAsync(m => m.Bad);
        Assert.That(Db.WritesTo("orders"), Is.Empty);
    }

    [Test, Description("Грешен номер в QR кода: полето се показва и остава, докато гостът го поправи")]
    public async Task BadTableFromQrCode_CanBeCorrected()
    {
        await OpenMenuAsync("?table=1000");
        await AddAsync("Айрян");
        await CartButton.ClickAsync();
        await Send.ClickAsync();
        await Expect(TableError).ToHaveTextAsync(BadTable);
        await Cart.GetByRole(AriaRole.Button, new() { Name = "+1" }).ClickAsync();
        await Expect(TableError).ToBeVisibleAsync();
        await TableInput.FillAsync("10");
        await Send.ClickAsync();
        await Expect(Page.Locator("#order-success-modal")).ToBeVisibleAsync();
        Assert.That((string?)Db.WritesTo("orders").Single()![0]!["table_number"], Is.EqualTo("10"));
    }

    [Test, Description("Базата намалява наличността, а менюто веднага показва новата (без decrement_menu_stock от сайта)")]
    public async Task Order_ReducesStockOnce_AndMenuShowsIt()
    {
        await OpenMenuAsync("?table=5"); // лимонадата е 3 броя
        await AddAsync("Домашна лимонада");
        await CartButton.ClickAsync();
        await Send.ClickAsync();
        await Expect(Page.Locator("#order-success-modal")).ToBeVisibleAsync();
        await Expect(Dish("Домашна лимонада").Locator(".low")).ToContainTextAsync("2");
        Assert.That((int)Db.Table("menu_items").Single(i => (string?)i!["name"] == "Домашна лимонада")!["quantity"]!, Is.EqualTo(2));
    }

    [Test, Description("Полето за маса приема най-много 6 знака")]
    public async Task TableNumber_IsLimitedToSixCharacters()
    {
        await OpenMenuAsync();
        await AddAsync("Айрян");
        await CartButton.ClickAsync();
        await TableInput.PressSequentiallyAsync("123456789");
        await Expect(TableInput).ToHaveValueAsync("123456");
    }

    [Test, Description("Масата от QR кода (?table=12) отива направо в поръчката")]
    public async Task TableFromQrCode_IsUsedInOrder()
    {
        await OpenMenuAsync("?table=12");
        await Expect(Page.Locator("#table-chip-num")).ToHaveTextAsync("12");
        await AddAsync("Айрян");
        await CartButton.ClickAsync();
        await Send.ClickAsync();
        await Expect(Page.Locator("#order-success-modal")).ToBeVisibleAsync();
        Assert.That((string?)Db.WritesTo("orders").Single()![0]!["table_number"], Is.EqualTo("12"));
    }

    [Test, Description("При грешка от сървъра гостът вижда съобщение и не губи количката")]
    public async Task Order_ServerError_KeepsCart()
    {
        Db.FailWritesTo = "orders";
        await OpenMenuAsync("?table=5");
        await AddAsync("Айрян");
        await CartButton.ClickAsync();
        await Send.ClickAsync();
        await Expect(OrderError).ToContainTextAsync("Поръчката не беше изпратена");
        await Expect(Page.Locator("#order-success-modal")).ToBeHiddenAsync();
        await Expect(Cart.Locator(".cl-name")).ToHaveTextAsync("Айрян");
    }

    [Test, Description("Търсенето филтрира ястията")]
    public async Task Search_FiltersDishes()
    {
        await OpenMenuAsync();
        await Page.Locator("#search-input").FillAsync("лимонада");
        await Expect(Page.Locator("article.dish h3")).ToHaveTextAsync("Домашна лимонада");
        await Page.Locator("#search-input").FillAsync("няма такова");
        await Expect(Page.Locator("#menu-container")).ToContainTextAsync("Нищо не съвпада");
    }

    [Test, Description("Резервацията се изпраща като чакаща")]
    public async Task Reservation_IsSent()
    {
        await OpenMenuAsync();
        await Page.Locator("#reservation-fab").ClickAsync();
        await Page.Locator("#reservation-name").FillAsync("Петър");
        await Page.Locator("#reservation-phone").FillAsync("0888111222");
        await Page.Locator("#reservation-date").FillAsync("2030-05-20");
        await Page.Locator("#reservation-time").FillAsync("19:30");
        await Page.Locator("#submit-reservation-btn").ClickAsync();
        await Expect(Page.Locator("#reservation-success-modal")).ToBeVisibleAsync();

        var saved = Db.WritesTo("reservations").Single()![0]!;
        Assert.That((string?)saved["customer_name"], Is.EqualTo("Петър"));
        Assert.That((string?)saved["status"], Is.EqualTo("pending"));
    }

    [Test, Description("Непопълнена резервация не се изпраща")]
    public async Task Reservation_MissingData_IsNotSent()
    {
        await OpenMenuAsync();
        await Page.Locator("#reservation-fab").ClickAsync();
        await Page.Locator("#reservation-name").FillAsync("Петър");
        await Page.Locator("#submit-reservation-btn").ClickAsync();
        await Expect(Page.Locator("#reservation-error")).ToHaveTextAsync("Моля, попълни име, телефон, дата и час.");
        Assert.That(Db.WritesTo("reservations"), Is.Empty);
    }

    [TestCase("#reservation-party-size", "0", "Броят хора трябва да е цяло число от 1 до 50.", TestName = "Reservation_ZeroGuests_IsNotSent")]
    [TestCase("#reservation-party-size", "51", "Броят хора трябва да е цяло число от 1 до 50.", TestName = "Reservation_FiftyOneGuests_IsNotSent")]
    [TestCase("#reservation-party-size", "60", "Броят хора трябва да е цяло число от 1 до 50.", TestName = "Reservation_SixtyGuests_IsNotSent")]
    [TestCase("#reservation-phone", "abc", "Телефонът трябва да започва с 08 и да има точно 10 цифри.", TestName = "Reservation_PhoneWithLetters_IsNotSent")]
    [TestCase("#reservation-phone", "+359 888 111 222", "Телефонът трябва да започва с 08 и да има точно 10 цифри.", TestName = "Reservation_PhoneWithPlus_IsNotSent")]
    [TestCase("#reservation-date", "2020-01-01", "Датата не може да е по-рано от днес.", TestName = "Reservation_PastDate_IsNotSent")]
    public async Task Reservation_InvalidData_IsNotSent(string field, string value, string message)
    {
        await OpenMenuAsync();
        await Page.Locator("#reservation-fab").ClickAsync();
        await Page.Locator("#reservation-name").FillAsync("Петър");
        await Page.Locator("#reservation-phone").FillAsync("0888111222");
        await Page.Locator("#reservation-date").FillAsync("2030-05-20");
        await Page.Locator("#reservation-time").FillAsync("19:30");
        await Page.Locator(field).FillAsync(value);
        await Page.Locator("#submit-reservation-btn").ClickAsync();
        await Expect(Page.Locator(field + "-error")).ToHaveTextAsync(message);
        await Expect(Page.Locator(field)).ToHaveValueAsync(value);
        Assert.That(Db.WritesTo("reservations"), Is.Empty);
    }

    [TestCase("1", TestName = "Reservation_OneGuest_IsSent")]
    [TestCase("2", TestName = "Reservation_TwoGuests_IsSent")]
    [TestCase("4", TestName = "Reservation_FourGuests_IsSent")]
    [TestCase("49", TestName = "Reservation_FortyNineGuests_IsSent")]
    [TestCase("50", TestName = "Reservation_FiftyGuests_IsSent")]
    public async Task Reservation_ValidPartySize_IsSent(string guests)
    {
        await SendReservationAsync("0888111222", guests);
        await Expect(Page.Locator("#reservation-success-modal")).ToBeVisibleAsync();
        Assert.That(Db.WritesTo("reservations").Single()![0]!["party_size"]!.ToString(), Is.EqualTo(guests));
    }

    [Test, Description("Телефон с интервали се приема и се записва без тях")]
    public async Task Reservation_PhoneWithSpaces_IsSent()
    {
        await SendReservationAsync("0888 111 222", "2");
        await Expect(Page.Locator("#reservation-success-modal")).ToBeVisibleAsync();
        Assert.That((string?)Db.WritesTo("reservations").Single()![0]!["phone"], Is.EqualTo("0888111222"));
    }

    private async Task SendReservationAsync(string phone, string guests)
    {
        await OpenMenuAsync();
        await Page.Locator("#reservation-fab").ClickAsync();
        await Page.Locator("#reservation-name").FillAsync("Петър");
        await Page.Locator("#reservation-phone").FillAsync(phone);
        await Page.Locator("#reservation-date").FillAsync("2030-05-20");
        await Page.Locator("#reservation-time").FillAsync("19:30");
        await Page.Locator("#reservation-party-size").FillAsync(guests);
        await Page.Locator("#submit-reservation-btn").ClickAsync();
    }
}
