using System.Text.Json.Nodes;
using Microsoft.Playwright;

namespace DigitalMenu.Tests.Support;

/// <summary>
/// Истинският код на api/translate.js, пуснат в отделен раздел на браузъра вместо във Vercel.
/// Заявките му към Supabase отиват в <see cref="FakeSupabase"/>, а DeepL е подменен: „Айрян“ → „EN:Айрян“.
/// </summary>
public sealed class TranslateApi
{
    private const string Handler = """
        async ({ url, method, authorization, json, key }) => {
          globalThis.process = { env: key ? { DEEPL_API_KEY: key } : {} };
          const { default: handler } = await import(url);
          return await new Promise((resolve, reject) => {
            const res = { code: 200, status(c) { this.code = c; return this; }, json(o) { resolve(JSON.stringify({ status: this.code, body: o })); } };
            Promise.resolve(handler({ method, headers: authorization ? { authorization } : {}, body: json ? JSON.parse(json) : undefined }, res)).catch(reject);
          });
        }
        """;

    private readonly IPage _page;
    private readonly string _site;

    private TranslateApi(IPage page, string site) => (_page, _site) = (page, site);

    /// <summary>Какво е стигнало до DeepL (всяка заявка харчи от безплатните знаци).</summary>
    public List<JsonNode> Sent { get; } = [];

    /// <summary>Подменя DeepL и отговаря на /api/translate в целия контекст.</summary>
    public static async Task<TranslateApi> StartAsync(IBrowserContext context, string site)
    {
        var page = await context.NewPageAsync();
        await page.RouteAsync(site + "blank.html", r => r.FulfillAsync(new() { ContentType = "text/html", Body = "<title>api</title>" }));
        await page.GotoAsync(site + "blank.html");
        var api = new TranslateApi(page, site);

        await context.RouteAsync("https://api-free.deepl.com/**", async route =>
        {
            var body = JsonNode.Parse(route.Request.PostData!)!;
            lock (api.Sent) api.Sent.Add(body);
            var translated = body["text"]!.AsArray().Select(x => (JsonNode)new JsonObject { ["text"] = $"{body["target_lang"]}:{x}" }).ToArray();
            await route.FulfillAsync(new()
            {
                ContentType = "application/json",
                Headers = new Dictionary<string, string> { ["access-control-allow-origin"] = "*" },
                Body = new JsonObject { ["translations"] = new JsonArray(translated) }.ToJsonString(),
            });
        });
        await context.RouteAsync(site + "api/translate", async route =>
        {
            var (status, body) = await api.CallAsync(route.Request.PostData, route.Request.Headers.GetValueOrDefault("authorization"), route.Request.Method);
            await route.FulfillAsync(new() { Status = status, ContentType = "application/json", Body = body.ToJsonString() });
        });
        return api;
    }

    /// <summary>Вика функцията направо, както би направил всеки отвън.</summary>
    public async Task<(int Status, JsonNode Body)> CallAsync(string? json, string? authorization, string method = "POST", string? key = "test:fx")
    {
        var answer = JsonNode.Parse(await _page.EvaluateAsync<string>(Handler, new { url = _site + "api/translate.js", method, authorization, json, key }))!;
        return ((int)answer["status"]!, answer["body"]!);
    }
}
