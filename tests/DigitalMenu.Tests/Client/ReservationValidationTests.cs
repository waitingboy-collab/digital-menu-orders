using DigitalMenu.Tests.Support;
using Microsoft.Playwright;

namespace DigitalMenu.Tests.Client;

/// <summary>Проверките във формата за резервация: при грешка се показва съобщение, нищо не се изпраща и полетата остават.</summary>
[Parallelizable(ParallelScope.Self)]
public class ReservationValidationTests : SiteTest
{
    private const string Today = "2030-05-20", Yesterday = "2030-05-19";
    private const string BadPhone = "Телефонът може да съдържа само цифри, интервали и „+“ и трябва да има поне 6 цифри.";
    private const string PastDate = "Датата не може да е по-рано от днес.";
    private const string BadParty = "Броят хора трябва да е цяло число от 1 до 50.";

    private ILocator Phone => Page.Locator("#reservation-phone");
    private ILocator Date => Page.Locator("#reservation-date");
    private ILocator Party => Page.Locator("#reservation-party-size");
    private ILocator Error => Page.Locator("#reservation-error");
    private ILocator Submit => Page.Locator("#submit-reservation-btn");

    /// <summary>Отваря формата с верни данни. В София е 00:30 на 20 май, а по UTC още е 19 май.</summary>
    private async Task OpenFormAsync(string lang = "bg")
    {
        await Page.Clock.SetFixedTimeAsync(new DateTimeOffset(2030, 5, 20, 0, 30, 0, TimeSpan.FromHours(3)).UtcDateTime);
        await OpenMenuAsync();
        await Expect(Dish("Айрян")).ToBeVisibleAsync();
        if (lang != "bg") await Page.Locator("#language-select").SelectOptionAsync(lang);
        await Page.Locator("#reservation-fab").ClickAsync();
        await Page.Locator("#reservation-name").FillAsync("Петър");
        await Phone.FillAsync("0888 111 222");
        await Date.FillAsync("2030-05-25");
        await Page.Locator("#reservation-time").FillAsync("19:30");
        await Page.Locator("#reservation-notes").FillAsync("до прозореца");
    }

    private async Task AssertRejectedAsync(string message, string phone, string date, string party)
    {
        await Submit.ClickAsync();
        await Expect(Error).ToBeVisibleAsync();
        await Expect(Error).ToHaveTextAsync(message);
        await Expect(Page.Locator("#reservation-success-modal")).ToBeHiddenAsync();
        await Expect(Page.Locator("#reservation-name")).ToHaveValueAsync("Петър");
        await Expect(Phone).ToHaveValueAsync(phone);
        await Expect(Date).ToHaveValueAsync(date);
        await Expect(Page.Locator("#reservation-time")).ToHaveValueAsync("19:30");
        await Expect(Party).ToHaveValueAsync(party);
        await Expect(Page.Locator("#reservation-notes")).ToHaveValueAsync("до прозореца");
        Assert.That(Db.WritesTo("reservations"), Is.Empty);
    }

    [TestCase("0")]
    [TestCase("-1")]
    [TestCase("51")]
    [TestCase("2.5")]
    [TestCase("1e1")]
    [TestCase("")]
    public async Task Party_OutsideOneToFifty_IsRejected(string party)
    {
        await OpenFormAsync();
        await Party.FillAsync(party);
        await AssertRejectedAsync(BadParty, "0888 111 222", "2030-05-25", party);
    }

    [TestCase("12345")]
    [TestCase("+ 12 345")]
    [TestCase("0888-111-222")]
    [TestCase("0888111222a")]
    [TestCase("телефон")]
    public async Task Phone_Invalid_IsRejected(string phone)
    {
        await OpenFormAsync();
        await Phone.FillAsync(phone);
        await AssertRejectedAsync(BadPhone, phone, "2030-05-25", "2");
    }

    [Test, Description("Вчерашна дата не се приема; „днес“ е по местно време, а не по UTC")]
    public async Task Date_BeforeToday_IsRejected()
    {
        await OpenFormAsync();
        await Date.FillAsync(Yesterday);
        await AssertRejectedAsync(PastDate, "0888 111 222", Yesterday, "2");
    }

    [TestCase("1", "123456")]
    [TestCase("50", "+359 888 111 222")]
    public async Task BoundaryValues_AreSent(string party, string phone)
    {
        await OpenFormAsync();
        await Party.FillAsync(party);
        await Phone.FillAsync(phone);
        await Date.FillAsync(Today);
        await Submit.ClickAsync();
        await Expect(Page.Locator("#reservation-success-modal")).ToBeVisibleAsync();

        var saved = Db.WritesTo("reservations").Single()![0]!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That((int)saved["party_size"]!, Is.EqualTo(int.Parse(party)));
            Assert.That((string?)saved["phone"], Is.EqualTo(phone));
            Assert.That((string?)saved["reservation_date"], Is.EqualTo(Today));
        }
    }

    [Test, Description("След поправка на грешката съобщението изчезва и резервацията се изпраща")]
    public async Task AfterCorrection_IsSent()
    {
        await OpenFormAsync();
        await Party.FillAsync("0");
        await AssertRejectedAsync(BadParty, "0888 111 222", "2030-05-25", "0");
        await Party.FillAsync("4");
        await Submit.ClickAsync();
        await Expect(Page.Locator("#reservation-success-modal")).ToBeVisibleAsync();
        await Expect(Error).ToBeHiddenAsync();
        Assert.That((int)Db.WritesTo("reservations").Single()![0]!["party_size"]!, Is.EqualTo(4));
    }

    [TestCase("en", "The phone number can", "The date can't be", "The number of guests", "Please fill in")]
    [TestCase("de", "Die Telefonnummer darf", "Das Datum darf", "Die Personenzahl", "Bitte gib")]
    [TestCase("ru", "Телефон может", "Дата не может", "Количество гостей", "Пожалуйста, укажите")]
    [TestCase("el", "Το τηλέφωνο μπορεί", "Η ημερομηνία δεν", "Ο αριθμός ατόμων", "Συμπλήρωσε")]
    [TestCase("ro", "Telefonul poate", "Data nu poate", "Numărul de persoane", "Te rugăm")]
    [TestCase("tr", "Telefon yalnızca", "Tarih bugünden", "Kişi sayısı", "Lütfen ad")]
    [TestCase("fr", "Le téléphone ne peut", "La date ne peut", "Le nombre de personnes", "Merci d'indiquer")]
    [TestCase("it", "Il telefono può", "La data non può", "Il numero di persone", "Inserisci nome")]
    public async Task Messages_AreTranslated(string lang, string phone, string date, string party, string fill)
    {
        await OpenFormAsync(lang);
        await Party.FillAsync("0");
        await Submit.ClickAsync();
        await Expect(Error).ToContainTextAsync(party);
        await Date.FillAsync(Yesterday);
        await Submit.ClickAsync();
        await Expect(Error).ToContainTextAsync(date);
        await Phone.FillAsync("123");
        await Submit.ClickAsync();
        await Expect(Error).ToContainTextAsync(phone);
        await Phone.FillAsync("");
        await Submit.ClickAsync();
        await Expect(Error).ToContainTextAsync(fill);
        Assert.That(Db.WritesTo("reservations"), Is.Empty);
    }
}
