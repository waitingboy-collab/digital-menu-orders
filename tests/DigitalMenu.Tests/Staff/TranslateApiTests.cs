using System.Text.Json.Nodes;
using DigitalMenu.Tests.Support;

namespace DigitalMenu.Tests.Staff;

/// <summary>api/translate.js, извикана направо: само за влязъл администратор и с ограничен обем.</summary>
[Parallelizable(ParallelScope.Self)]
public class TranslateApiTests : SiteTest
{
    private TranslateApi _api = null!;

    [SetUp]
    public async Task StartApi() => _api = await TranslateApi.StartAsync(Context, Site);

    private async Task<string> AdminAsync()
    {
        await SignInAsync("admin.html");
        await Expect(Page.Locator("#admin-dashboard")).ToBeVisibleAsync();
        return "Bearer " + Db.AccessToken;
    }

    private static string Request(IEnumerable<string> texts, string lang = "en") =>
        new JsonObject { ["texts"] = new JsonArray(texts.Select(x => (JsonNode)x).ToArray()), ["targetLang"] = lang }.ToJsonString();

    [TestCase(null, TestName = "Translate_WithoutToken_Is401")]
    [TestCase("Bearer izmislen-token", TestName = "Translate_WithFakeToken_Is401")]
    [TestCase("Basic YTpi", TestName = "Translate_WithBasicAuth_Is401")]
    public async Task NoValidToken_IsRejected(string? authorization)
    {
        var (status, body) = await _api.CallAsync(Request(["Айрян"]), authorization);
        Assert.That((status, (string?)body["error"]), Is.EqualTo((401, "Влез отново в админ панела")));
        Assert.That(_api.Sent, Is.Empty);
    }

    [Test]
    public async Task SignedInButNotAdmin_Is403()
    {
        var token = await AdminAsync();
        Db.IsAdmin = false;
        Assert.That((await _api.CallAsync(Request(["Айрян"]), token)).Status, Is.EqualTo(403));
        Assert.That(_api.Sent, Is.Empty);
    }

    [Test, Description("Ако входът не може да се провери (напр. 003_is_admin.sql не е пуснат), не се превежда")]
    public async Task CheckNotPossible_Is503()
    {
        var token = await AdminAsync();
        await Context.RouteAsync("https://*.supabase.co/rest/v1/rpc/is_admin", r => r.FulfillAsync(new()
        {
            Status = 404, Body = "{}", Headers = new Dictionary<string, string> { ["access-control-allow-origin"] = "*" },
        }));
        Assert.That((await _api.CallAsync(Request(["Айрян"]), token)).Status, Is.EqualTo(503));
        Assert.That(_api.Sent, Is.Empty);
    }

    [Test, Description("На границата: 50 текста по 1000 знака минават, а с един повече — не")]
    public async Task Limits_AreEnforced()
    {
        var token = await AdminAsync();
        var full = Enumerable.Repeat(new string('а', 1000), 50).ToList();

        var (ok, translated) = await _api.CallAsync(Request(full), token);
        Assert.That((ok, translated["translations"]!.AsArray().Count, _api.Sent.Count), Is.EqualTo((200, 50, 1)));

        var (many, manyError) = await _api.CallAsync(Request([.. full, "б"]), token);
        var (longer, longError) = await _api.CallAsync(Request(["Айрян", new string('а', 1001)]), token);
        using (Assert.EnterMultipleScope())
        {
            Assert.That((many, (string?)manyError["error"]), Is.EqualTo((400, "Най-много 50 текста наведнъж")));
            Assert.That((longer, (string?)longError["error"]), Is.EqualTo((400, $"Текстът „{new string('а', 40)}…“ е по-дълъг от 1000 знака")));
            Assert.That(_api.Sent, Has.Count.EqualTo(1), "отказаните заявки не стигат до DeepL");
        }
    }

    [TestCase("""{"texts":[],"targetLang":"en"}""")]
    [TestCase("""{"texts":"Айрян","targetLang":"en"}""")]
    [TestCase("""{"texts":["Айрян",5],"targetLang":"en"}""")]
    [TestCase("""{"texts":["Айрян"],"targetLang":"xx"}""")]
    [TestCase("""{"texts":["Айрян"],"targetLang":{"a":1}}""")]
    [TestCase("""{"texts":["Айрян"]}""")]
    [TestCase(null)]
    public async Task BadInput_Is400(string? json)
    {
        var token = await AdminAsync();
        Assert.That((await _api.CallAsync(json, token)).Status, Is.EqualTo(400));
        Assert.That(_api.Sent, Is.Empty);
    }

    [Test]
    public async Task OtherMethods_Are405() => Assert.That((await _api.CallAsync(null, null, method: "GET")).Status, Is.EqualTo(405));
}
