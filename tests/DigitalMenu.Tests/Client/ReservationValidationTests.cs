using DigitalMenu.Tests.Support;
using Microsoft.Playwright;

namespace DigitalMenu.Tests.Client;

/// <summary>Проверките във формата за резервация: при грешка съобщението е до полето, нищо не се изпраща и въведеното остава.</summary>
public abstract class ReservationFormTest : SiteTest
{
    // В София е 00:30 на 20 май, а по UTC още е 19 май
    protected const string Today = "2030-05-20", Yesterday = "2030-05-19", Later = "2030-05-25";
    protected const string BadPhone = "Телефонът трябва да започва с 08 и да има точно 10 цифри.";
    protected const string PastDate = "Датата не може да е по-рано от днес.";
    protected const string PastTime = "Този час вече е минал. Избери по-късен.";
    protected const string BadParty = "Броят хора трябва да е цяло число от 1 до 50.";
    protected const string Required = "Попълни това поле.";
    protected static readonly string[] Fields = ["name", "phone", "date", "time", "party-size"];

    protected ILocator Field(string field) => Page.Locator($"#reservation-{field}");
    protected ILocator FieldError(string field) => Page.Locator($"#reservation-{field}-error");
    protected ILocator FormError => Page.Locator("#reservation-error");
    protected ILocator Submit => Page.Locator("#submit-reservation-btn");
    protected ILocator Success => Page.Locator("#reservation-success-modal");

    /// <summary>Отваря формата с верни данни.</summary>
    protected async Task OpenFormAsync(string lang = "bg")
    {
        await Page.Clock.SetFixedTimeAsync(new DateTimeOffset(2030, 5, 20, 0, 30, 0, TimeSpan.FromHours(3)).UtcDateTime);
        await OpenMenuAsync();
        await Expect(Dish("Айрян")).ToBeVisibleAsync();
        if (lang != "bg") await Page.Locator("#language-select").SelectOptionAsync(lang);
        await Page.Locator("#reservation-fab").ClickAsync();
        await Field("name").FillAsync("Петър");
        await Field("phone").FillAsync("0888 111 222");
        await Field("date").FillAsync(Later);
        await Field("time").FillAsync("19:30");
        await Field("notes").FillAsync("до прозореца");
    }

    /// <summary>Изпраща и проверява, че грешка има само при това поле и че въведеното е непокътнато.</summary>
    protected async Task AssertRejectedAsync(string field, string message)
    {
        string[] all = [.. Fields, "notes"];
        var before = new List<string>();
        foreach (var f in all) before.Add(await Field(f).InputValueAsync());

        await Submit.ClickAsync();
        await AssertOnlyErrorAsync(field, message);
        for (var i = 0; i < all.Length; i++) await Expect(Field(all[i])).ToHaveValueAsync(before[i]);
    }

    protected async Task AssertOnlyErrorAsync(string field, string message)
    {
        await Expect(FieldError(field)).ToHaveTextAsync(message);
        await Expect(FieldError(field)).ToBeVisibleAsync();
        await Expect(Field(field)).ToHaveAttributeAsync("aria-invalid", "true");
        await Expect(Field(field)).ToHaveAttributeAsync("aria-describedby", $"reservation-{field}-error");
        await Expect(Field(field)).ToBeFocusedAsync();
        foreach (var other in Fields.Where(f => f != field)) await Expect(FieldError(other)).ToBeHiddenAsync();
        await Expect(Success).ToBeHiddenAsync();
    }
}

[Parallelizable(ParallelScope.Self)]
public class ReservationValidationTests : ReservationFormTest
{
    [TestCase("0")]
    [TestCase("-1")]
    [TestCase("51")]
    [TestCase("2.5")]
    [TestCase("1e1")]
    [TestCase("")]
    public async Task Party_OutsideOneToFifty_IsRejected(string party)
    {
        await OpenFormAsync();
        await Field("party-size").FillAsync(party);
        await AssertRejectedAsync("party-size", BadParty);
        Assert.That(Db.WritesTo("reservations"), Is.Empty);
    }

    [TestCase("088811122", Description = "9 цифри")]
    [TestCase("08881112223", Description = "11 цифри")]
    [TestCase("0788111222", Description = "не започва с 08")]
    [TestCase("+359 888 111 222")]
    [TestCase("0888-111-222")]
    [TestCase("0888111 22a")]
    [TestCase("телефон")]
    public async Task Phone_Invalid_IsRejected(string phone)
    {
        await OpenFormAsync();
        await Field("phone").FillAsync(phone);
        await AssertRejectedAsync("phone", BadPhone);
        Assert.That(Db.WritesTo("reservations"), Is.Empty);
    }

    [TestCase("1", "0888111222")]
    [TestCase("50", " 08 88 11 12 22 ")]
    public async Task BoundaryValues_AreSent_WithPhoneWithoutSpaces(string party, string phone)
    {
        await OpenFormAsync();
        await Field("party-size").FillAsync(party);
        await Field("phone").FillAsync(phone);
        await Submit.ClickAsync();
        await Expect(Success).ToBeVisibleAsync();

        var saved = Db.WritesTo("reservations").Single()![0]!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That((int)saved["party_size"]!, Is.EqualTo(int.Parse(party)));
            Assert.That((string?)saved["phone"], Is.EqualTo("0888111222"));
        }
    }

    [Test, Description("Съобщението изчезва при поправка и резервацията се изпраща")]
    public async Task AfterCorrection_IsSent()
    {
        await OpenFormAsync();
        await Field("party-size").FillAsync("0");
        await AssertRejectedAsync("party-size", BadParty);
        await Page.Locator("[data-party='1']").ClickAsync();
        await Expect(FieldError("party-size")).ToBeHiddenAsync();
        await Expect(Field("party-size")).Not.ToHaveAttributeAsync("aria-invalid", "true");
        await Submit.ClickAsync();
        await Expect(Success).ToBeVisibleAsync();
        Assert.That(Db.WritesTo("reservations").Count(), Is.EqualTo(1));
    }

    [Test, Description("При няколко грешки всяка е до своето поле, а фокусът е на първата")]
    public async Task SeveralErrors_AreShownTogether()
    {
        await OpenFormAsync();
        await Field("name").FillAsync("  ");
        await Field("phone").FillAsync("123");
        await Field("time").FillAsync("");
        await Submit.ClickAsync();
        await Expect(FieldError("name")).ToHaveTextAsync(Required);
        await Expect(FieldError("phone")).ToHaveTextAsync(BadPhone);
        await Expect(FieldError("time")).ToHaveTextAsync(Required);
        await Expect(FieldError("date")).ToBeHiddenAsync();
        await Expect(FormError).ToHaveTextAsync("Моля, попълни име, телефон, дата и час.");
        await Expect(Field("name")).ToBeFocusedAsync();
        await Expect(Field("phone")).ToHaveValueAsync("123");
        Assert.That(Db.WritesTo("reservations"), Is.Empty);
    }

    [Test, Description("Отказ от базата също излиза до полето и въведеното остава")]
    public async Task ServerRejection_IsShownAtField()
    {
        Db.FailWritesTo = "reservations";
        Db.Rejection = new() { ["code"] = "23514", ["message"] = "Този час вече е минал.", ["hint"] = "time:rPastTime", ["details"] = null };
        await OpenFormAsync();
        await AssertRejectedAsync("time", PastTime);
        await Expect(FormError).ToBeHiddenAsync();
        await Expect(Submit).ToBeEnabledAsync();
    }

    [Test, Description("Друга грешка от сървъра е под формата, а въведеното остава")]
    public async Task ServerFailure_KeepsInput()
    {
        Db.FailWritesTo = "reservations";
        await OpenFormAsync();
        await Submit.ClickAsync();
        await Expect(FormError).ToContainTextAsync("Сървърът не отговаря");
        await Expect(Field("phone")).ToHaveValueAsync("0888 111 222");
        await Expect(Field("notes")).ToHaveValueAsync("до прозореца");
        await Expect(Success).ToBeHiddenAsync();
    }
}

/// <summary>„Сега“ е по София и когато телефонът е в друга часова зона (в Ню Йорк още е 19 май).</summary>
[TestFixture("Europe/Sofia")]
[TestFixture("America/New_York")]
[Parallelizable(ParallelScope.Self)]
public class ReservationTimeTests(string timeZone) : ReservationFormTest
{
    public override BrowserNewContextOptions ContextOptions()
    {
        var options = base.ContextOptions();
        options.TimezoneId = timeZone;
        return options;
    }

    [Test]
    public async Task Date_BeforeToday_IsRejected()
    {
        await OpenFormAsync();
        await Expect(Field("date")).ToHaveAttributeAsync("min", Today);
        await Field("date").FillAsync(Yesterday);
        await AssertRejectedAsync("date", PastDate);
        Assert.That(Db.WritesTo("reservations"), Is.Empty);
    }

    [Test, Description("Минал час днес се отказва; същият час утре се приема")]
    public async Task Time_PastToday_IsRejected_ButTomorrowIsSent()
    {
        await OpenFormAsync();
        await Page.Locator("[data-day='0']").ClickAsync();
        await Expect(Field("date")).ToHaveValueAsync(Today);
        await Field("time").FillAsync("00:29");
        await AssertRejectedAsync("time", PastTime);
        Assert.That(Db.WritesTo("reservations"), Is.Empty);

        await Page.Locator("[data-day='1']").ClickAsync();
        await Expect(FieldError("time")).ToBeHiddenAsync();
        await Submit.ClickAsync();
        await Expect(Success).ToBeVisibleAsync();
        var saved = Db.WritesTo("reservations").Single()![0]!;
        Assert.That((string?)saved["reservation_date"], Is.EqualTo("2030-05-21"));
        Assert.That((string?)saved["reservation_time"], Is.EqualTo("00:29"));
    }

    [Test]
    public async Task Time_CurrentMinuteToday_IsSent()
    {
        await OpenFormAsync();
        await Field("date").FillAsync(Today);
        await Field("time").FillAsync("00:30");
        await Submit.ClickAsync();
        await Expect(Success).ToBeVisibleAsync();
        Assert.That((string?)Db.WritesTo("reservations").Single()![0]!["reservation_date"], Is.EqualTo(Today));
    }
}

[Parallelizable(ParallelScope.Self)]
public class ReservationMessagesTests : ReservationFormTest
{
    [TestCase("en", "must start with 08", "The date can't be", "already passed", "The number of guests", "fill in this field", "Please fill in name")]
    [TestCase("de", "mit 08 beginnen", "Das Datum darf", "schon vorbei", "Die Personenzahl", "dieses Feld", "Bitte gib")]
    [TestCase("ru", "начинаться с 08", "Дата не может", "уже прошло", "Количество гостей", "Заполните это поле", "Пожалуйста, укажите")]
    [TestCase("el", "αρχίζει με 08", "Η ημερομηνία δεν", "έχει ήδη περάσει", "Ο αριθμός ατόμων", "αυτό το πεδίο", "Συμπλήρωσε όνομα")]
    [TestCase("ro", "înceapă cu 08", "Data nu poate", "a trecut deja", "Numărul de persoane", "acest câmp", "Te rugăm")]
    [TestCase("tr", "08 ile başlamalı", "Tarih bugünden", "Bu saat geçti", "Kişi sayısı", "bu alanı", "Lütfen ad")]
    [TestCase("fr", "commencer par 08", "La date ne peut", "déjà passée", "Le nombre de personnes", "ce champ", "Merci d'indiquer")]
    [TestCase("it", "iniziare con 08", "La data non può", "già passata", "Il numero di persone", "questo campo", "Inserisci nome")]
    public async Task Messages_AreTranslated(string lang, string phone, string date, string time, string party, string required, string fill)
    {
        await OpenFormAsync(lang);
        await Field("name").FillAsync("");
        await Field("phone").FillAsync("123");
        await Field("date").FillAsync(Yesterday);
        await Field("party-size").FillAsync("0");
        await Submit.ClickAsync();
        await Expect(FieldError("name")).ToContainTextAsync(required);
        await Expect(FieldError("phone")).ToContainTextAsync(phone);
        await Expect(FieldError("date")).ToContainTextAsync(date);
        await Expect(FieldError("party-size")).ToContainTextAsync(party);
        await Expect(FormError).ToContainTextAsync(fill);

        await Field("date").FillAsync(Today);
        await Field("time").FillAsync("00:00");
        await Submit.ClickAsync();
        await Expect(FieldError("time")).ToContainTextAsync(time);
        Assert.That(Db.WritesTo("reservations"), Is.Empty);
    }
}
