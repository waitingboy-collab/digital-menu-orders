using System.Collections.Concurrent;
using Microsoft.Playwright;
using Microsoft.Playwright.NUnit;
using NUnit.Framework.Interfaces;

namespace DigitalMenu.Tests.Support;

/// <summary>
/// Основа за всички тестове. Отваря сайта направо от файловете в репото
/// (без сървър) и подменя Supabase с <see cref="FakeSupabase"/>.
/// При провал записва снимка и Playwright trace в TestResults.
/// </summary>
public abstract class SiteTest : PageTest
{
    protected const string Site = "https://menu.test/";
    private static readonly string Root = FindRepoRoot();
    private readonly ConcurrentQueue<string> _pageErrors = new();

    protected FakeSupabase Db { get; private set; } = null!;

    public override BrowserNewContextOptions ContextOptions() => new()
    {
        Locale = "bg-BG",
        TimezoneId = "Europe/Sofia",
        ViewportSize = new() { Width = 1280, Height = 900 },
        ReducedMotion = ReducedMotion.Reduce, // без анимации — тестовете са по-бързи и стабилни
    };

    [SetUp]
    public async Task OpenFakeWorld()
    {
        Db = new FakeSupabase();
        _pageErrors.Clear();
        Context.SetDefaultTimeout(10_000);
        Context.WebError += (_, e) => _pageErrors.Enqueue(e.Error);

        await Context.RouteAsync(Site + "**", ServeFileAsync);
        await Context.RouteAsync("https://*.supabase.co/**", Db.HandleAsync);
        await Context.RouteWebSocketAsync("wss://*.supabase.co/**", _ => { }); // Realtime: свързано, но мълчи
        await Context.RouteAsync("https://fonts.googleapis.com/**", r => r.AbortAsync());
        await Context.Tracing.StartAsync(new() { Screenshots = true, Snapshots = true });
    }

    [TearDown]
    public async Task CollectEvidence()
    {
        var result = TestContext.CurrentContext.Result;
        if (result.Outcome.Status == TestStatus.Failed)
        {
            var dir = Path.Combine(TestContext.CurrentContext.WorkDirectory, "TestResults", "failures");
            Directory.CreateDirectory(dir);
            var name = string.Concat(TestContext.CurrentContext.Test.Name.Split(Path.GetInvalidFileNameChars().Append('"').ToArray()));
            var shot = Path.Combine(dir, name + ".png");
            await Page.ScreenshotAsync(new() { Path = shot, FullPage = true });
            await Context.Tracing.StopAsync(new() { Path = Path.Combine(dir, name + ".zip") });
            TestContext.AddTestAttachment(shot);
            foreach (var error in _pageErrors.Concat(Db.Errors)) TestContext.Out.WriteLine("Грешка по време на теста: " + error);
            return;
        }
        await Context.Tracing.StopAsync();
        Assert.That(Db.Errors, Is.Empty, "Фалшивата база не разпозна заявка.");
        Assert.That(_pageErrors, Is.Empty, "Страницата хвърли JavaScript грешка.");
    }

    protected Task OpenMenuAsync(string query = "") => Page.GotoAsync(Site + "index.html" + query);

    /// <summary>Влиза в admin.html или orders.html през истинската форма за вход.</summary>
    protected async Task SignInAsync(string page, string password = FakeSupabase.Password)
    {
        await Page.GotoAsync(Site + page);
        await Page.Locator("#login-email").FillAsync(FakeSupabase.Email);
        await Page.Locator("#login-password").FillAsync(password);
        await Page.Locator("#login-btn").ClickAsync();
    }

    protected ILocator Dish(string name) =>
        Page.Locator("article.dish").Filter(new() { Has = Page.GetByRole(AriaRole.Heading, new() { Name = name, Exact = true }) });

    private static async Task ServeFileAsync(IRoute route)
    {
        var path = new Uri(route.Request.Url).AbsolutePath.TrimStart('/');
        var file = Path.Combine(Root, path);
        if (path.Contains("..") || !File.Exists(file)) { await route.FulfillAsync(new() { Status = 404 }); return; }
        await route.FulfillAsync(new() { Path = file });
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "admin.html")) && File.Exists(Path.Combine(dir.FullName, "app.js")))
                return dir.FullName;
        throw new DirectoryNotFoundException("Не намирам admin.html и app.js над " + AppContext.BaseDirectory);
    }
}
