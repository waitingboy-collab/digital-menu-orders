using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Web;
using Microsoft.Playwright;

namespace DigitalMenu.Tests.Support;

/// <summary>
/// Supabase в паметта. Прихваща всички заявки към *.supabase.co, така че
/// тестовете никога не стигат до истинската база на заведението.
/// Поддържа само това, което сайтът ползва: четене, филтри, запис, вход.
/// </summary>
public sealed class FakeSupabase
{
    public const string Email = "test@zavedenie.bg";
    public const string Password = "test-password";

    private readonly Dictionary<string, JsonArray> _tables = TestData.Create();
    private readonly Lock _lock = new();
    private int _nextId = 1000;

    /// <summary>Всеки запис, който сайтът е направил: "POST orders", "PATCH menu_items"…</summary>
    public ConcurrentQueue<(string Method, string Table, JsonNode? Body)> Writes { get; } = new();

    /// <summary>Заявки, които фалшивата база не е могла да обработи — значи тестът трябва да се допълни.</summary>
    public ConcurrentQueue<string> Errors { get; } = new();

    /// <summary>Таблица, при чийто запис сървърът връща грешка (за негативни тестове).</summary>
    public string? FailWritesTo { get; set; }

    /// <summary>Отговорът при <see cref="FailWritesTo"/>, когато базата отказва записа (напр. от тригер), вместо обща грешка 500.</summary>
    public JsonObject? Rejection { get; set; }

    /// <summary>Таблица без право на промяна: както при RLS, UPDATE и DELETE минават без грешка, но засягат 0 реда.</summary>
    public string? IgnoreWritesTo { get; set; }

    /// <summary>Дали влезлият потребител е в private.admins (отговорът на rpc is_admin).</summary>
    public bool IsAdmin { get; set; } = true;

    /// <summary>Токенът от последния вход. Всеки друг токен е невалиден.</summary>
    public string? AccessToken { get; private set; }

    public JsonArray Table(string name) => _tables.TryGetValue(name, out var t) ? t : _tables[name] = [];

    public IEnumerable<JsonNode?> WritesTo(string table, string method = "POST") =>
        Writes.Where(w => w.Table == table && w.Method == method).Select(w => w.Body);

    public async Task HandleAsync(IRoute route)
    {
        var uri = new Uri(route.Request.Url);
        int status;
        JsonNode? body;
        try
        {
            (status, body) = Respond(route.Request, uri);
        }
        catch (Exception e)
        {
            Errors.Enqueue($"{route.Request.Method} {uri.PathAndQuery}: {e.Message}");
            (status, body) = (500, new JsonObject { ["message"] = e.Message });
        }
        await route.FulfillAsync(new()
        {
            Status = status,
            ContentType = "application/json",
            Headers = new Dictionary<string, string>
            {
                ["access-control-allow-origin"] = "*",
                ["access-control-allow-headers"] = "*",
                ["access-control-allow-methods"] = "*",
            },
            Body = body?.ToJsonString() ?? "",
        });
    }

    private (int Status, JsonNode? Body) Respond(IRequest request, Uri uri)
    {
        lock (_lock)
        {
            var path = uri.AbsolutePath;
            var body = string.IsNullOrEmpty(request.PostData) ? null : JsonNode.Parse(request.PostData);

            if (path == "/auth/v1/token") return SignIn(body);
            if (path.StartsWith("/auth/v1/")) return (200, new JsonObject());
            if (path.StartsWith("/rest/v1/rpc/")) return Rpc(path["/rest/v1/rpc/".Length..], request.Headers.GetValueOrDefault("authorization"));
            if (path.StartsWith("/rest/v1/")) return Rest(request, uri, path["/rest/v1/".Length..], body);
            return (404, new JsonObject { ["message"] = "Непозната заявка: " + path });
        }
    }

    private (int, JsonNode?) SignIn(JsonNode? body)
    {
        if ((string?)body?["email"] != Email || (string?)body?["password"] != Password)
            return (400, new JsonObject { ["error_code"] = "invalid_credentials", ["msg"] = "Invalid login credentials" });

        static string Part(string json) => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(json)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var expires = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds();
        var jwt = $"{Part("""{"alg":"HS256","typ":"JWT"}""")}.{Part($$"""{"sub":"u1","role":"authenticated","exp":{{expires}}}""")}.{Part("test")}";
        AccessToken = jwt;
        return (200, new JsonObject
        {
            ["access_token"] = jwt, ["token_type"] = "bearer", ["expires_in"] = 3600, ["expires_at"] = expires,
            ["refresh_token"] = "test-refresh",
            ["user"] = new JsonObject { ["id"] = "u1", ["aud"] = "authenticated", ["role"] = "authenticated", ["email"] = Email },
        });
    }

    /// <summary>Само функциите, които сайтът има право да вика. Всяка друга (напр. старата decrement_menu_stock) проваля теста.</summary>
    private (int, JsonNode?) Rpc(string name, string? authorization) => name switch
    {
        "get_top_selling_items" => (200, new JsonArray()),
        "is_admin" => AccessToken is not null && authorization == "Bearer " + AccessToken
            ? (200, JsonValue.Create(IsAdmin))
            : (401, new JsonObject { ["message"] = "JWT invalid" }),
        _ => throw new NotSupportedException($"Сайтът не бива да вика функцията {name}."),
    };

    /// <summary>
    /// Тригерът check_order от 002_proverki_porachki.sql: маса от 1 до 999, артикули от менюто с достатъчна наличност,
    /// а цените и сумата са от базата. Връща съобщението при отказ.
    /// </summary>
    private string? CheckOrder(JsonObject order)
    {
        var table = order["table_number"]?.ToString().Trim() ?? "";
        if (!Regex.IsMatch(table, "^[1-9][0-9]{0,2}$", RegexOptions.ECMAScript)) return "Номерът на маса трябва да е от 1 до 999.";
        order["table_number"] = table;
        if (order["items"] is not JsonArray { Count: >= 1 and <= 100 } lines) return "Поръчката трябва да има от 1 до 100 артикула.";

        var items = new JsonArray();
        var total = 0.0;
        foreach (var line in lines)
        {
            if (!Regex.IsMatch(line!["qty"]?.ToString() ?? "", "^[1-9][0-9]?$", RegexOptions.ECMAScript)) return "Невалиден артикул или количество.";
            var qty = (int)Number(line["qty"]!);
            var item = MenuItem(line);
            if (item?["is_available"]?.GetValue<bool>() != true) return "Артикул от поръчката вече не се предлага.";
            if (item["quantity"] is { } left && Number(left) < qty) return $"Няма достатъчна наличност от „{item["name"]}“.";
            items.Add(new JsonObject { ["id"] = item["id"]!.DeepClone(), ["name"] = item["name"]!.DeepClone(), ["price"] = item["price"]!.DeepClone(), ["qty"] = qty });
            total += Number(item["price"]!) * qty;
        }
        (order["items"], order["total"], order["status"]) = (items, Math.Round(total, 2), "new");
        return null;
    }

    /// <summary>Тригерът apply_menu_stock: приетата поръчка намалява наличността.</summary>
    private void ApplyMenuStock(JsonObject order)
    {
        foreach (var line in order["items"]!.AsArray())
            if (MenuItem(line!) is { } item && item["quantity"] is { } left)
                item["quantity"] = (int)Math.Max(0, Number(left) - Number(line!["qty"]!));
    }

    private JsonNode? MenuItem(JsonNode line) => Table("menu_items").FirstOrDefault(i => i!["id"]!.ToString() == line["id"]?.ToString());

    private (int, JsonNode?) Rest(IRequest request, Uri uri, string table, JsonNode? body)
    {
        var rows = Table(table);
        var query = HttpUtility.ParseQueryString(uri.Query);
        var matching = rows.Where(r => Matches(r!, query)).ToList();
        var wantsSingle = request.Headers.GetValueOrDefault("accept", "").Contains("vnd.pgrst.object");
        var prefer = request.Headers.GetValueOrDefault("prefer", "");

        if (request.Method == "GET") return (200, Result(Sorted(matching, query["order"]), wantsSingle));

        Writes.Enqueue((request.Method, table, body?.DeepClone()));
        if (FailWritesTo == table && Rejection is not null) return (400, Rejection.DeepClone());
        if (FailWritesTo == table) return (500, new JsonObject { ["message"] = "Сървърът не отговаря" });

        if (IgnoreWritesTo == table) matching.Clear();
        var wantsRows = prefer.Contains("return=representation");

        switch (request.Method)
        {
            case "POST":
                var added = new List<JsonNode?>();
                foreach (var source in body is JsonArray many ? many.ToList() : [body])
                {
                    var row = source!.DeepClone().AsObject();
                    if (table == "orders" && CheckOrder(row) is { } refusal)
                        return (400, new JsonObject { ["code"] = "23514", ["message"] = refusal });
                    var key = query["on_conflict"];
                    if (prefer.Contains("merge-duplicates") && key is not null)
                        foreach (var old in rows.Where(r => r![key]?.ToString() == row[key]?.ToString()).ToList()) rows.Remove(old);
                    row.TryAdd("id", ++_nextId);
                    row.TryAdd("created_at", DateTime.UtcNow.ToString("o"));
                    if (table is "staff_members" or "inventory_items") row.TryAdd("is_active", true);
                    if (table == "cash_shifts") row.TryAdd("opened_at", DateTime.UtcNow.ToString("o"));
                    rows.Add(row);
                    if (table == "orders") ApplyMenuStock(row);
                    added.Add(row);
                }
                return (201, wantsRows ? Result(added, wantsSingle) : null);

            case "PATCH":
                foreach (var row in matching)
                    foreach (var (name, value) in body!.AsObject()) row![name] = value?.DeepClone();
                return (200, wantsRows ? Result(matching, wantsSingle) : null);

            case "DELETE":
                foreach (var row in matching) rows.Remove(row);
                return (200, wantsRows ? Result(matching, wantsSingle) : null);
        }
        return (405, null);
    }

    /// <summary>Подредбата на PostgREST: ?order=reservation_date.asc,id.desc. Без нея редът е този на записване.</summary>
    private static List<JsonNode?> Sorted(List<JsonNode?> rows, string? order)
    {
        if (string.IsNullOrEmpty(order)) return rows;
        var compare = Comparer<JsonNode?>.Create((a, b) =>
            a is null || b is null ? (a is null).CompareTo(b is null)
            : a.GetValueKind() == JsonValueKind.Number && b.GetValueKind() == JsonValueKind.Number ? Number(a).CompareTo(Number(b))
            : string.CompareOrdinal(a.ToString(), b.ToString()));
        foreach (var part in order.Split(',').Reverse())
        {
            var column = part.Split('.')[0];
            rows = part.Contains(".desc") ? [.. rows.OrderByDescending(r => r![column], compare)] : [.. rows.OrderBy(r => r![column], compare)];
        }
        return rows;
    }

    private static JsonNode? Result(List<JsonNode?> rows, bool single) =>
        single ? rows.FirstOrDefault()?.DeepClone() : new JsonArray(rows.Select(r => r?.DeepClone()).ToArray());

    /// <summary>Филтрите на PostgREST: ?status=eq.new&amp;is_active=eq.true&amp;or=(…)</summary>
    private static bool Matches(JsonNode row, System.Collections.Specialized.NameValueCollection query)
    {
        foreach (var column in query.AllKeys)
        {
            if (column is null or "select" or "order" or "limit" or "columns" or "on_conflict") continue;
            foreach (var filter in query.GetValues(column)!)
            {
                var ok = column == "or"
                    ? filter.Trim('(', ')').Split(',').Any(part => part.Split('.', 2) is [var c, var f] && Test(row[c], f))
                    : Test(row[column], filter);
                if (!ok) return false;
            }
        }
        return true;
    }

    private static double Number(JsonNode value) => double.Parse(value.ToString(), CultureInfo.InvariantCulture);

    private static bool Test(JsonNode? value, string filter)
    {
        var m = Regex.Match(filter, @"^(\w+)\.(.*)$", RegexOptions.Singleline);
        var (op, expected) = (m.Groups[1].Value, m.Groups[2].Value);
        var actual = value?.ToString();
        if (value?.GetValueKind() is JsonValueKind.True or JsonValueKind.False) actual = actual!.ToLowerInvariant();
        return op switch
        {
            "eq" => actual == expected,
            "neq" => actual != expected,
            "is" => (actual ?? "null") == expected,
            "in" => expected.Trim('(', ')').Split(',').Select(x => x.Trim('"')).Contains(actual),
            "gt" => value is not null && Number(value) > double.Parse(expected, CultureInfo.InvariantCulture),
            "gte" => value is not null && string.CompareOrdinal(actual, expected) >= 0,
            _ => throw new NotSupportedException($"Филтърът '{filter}' не се поддържа от фалшивата база."),
        };
    }
}
