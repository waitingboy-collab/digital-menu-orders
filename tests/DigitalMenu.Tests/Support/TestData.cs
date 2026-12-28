using System.Text.Json.Nodes;

namespace DigitalMenu.Tests.Support;

/// <summary>Началното съдържание на фалшивата база. Всеки тест получава свое копие.</summary>
public static class TestData
{
    public static readonly string[] GuestLanguages = ["en", "de", "ru", "el", "ro", "tr", "fr", "it"];

    public static Dictionary<string, JsonArray> Create() => new()
    {
        ["restaurant_settings"] =
        [
            Setting("name", "Тестово бистро"),
            Setting("enabled_languages", string.Join(",", GuestLanguages)),
            Setting("category_translations", new JsonObject
            {
                ["Салати"] = PerLanguage(l => $"Salads-{l}"),
                ["Напитки"] = PerLanguage(l => $"Drinks-{l}"),
            }.ToJsonString()),
        ],
        ["menu_items"] =
        [
            Dish(1, "Шопска салата", "Салати", 4.80, "Домати, краставици и сирене"),
            Dish(2, "Айрян", "Напитки", 2.40, "300 мл"),
            Dish(3, "Домашна лимонада", "Напитки", 3.90, "500 мл", quantity: 3),
            Dish(4, "Шот \"Текила Сънрайз\"", "Напитки", 4.00, "С текила и портокал"),
            Dish(5, "Скрито ястие", "Салати", 9.99, "", available: false),
            Dish(6, "Свършило ястие", "Салати", 9.99, "", quantity: 0),
        ],
        ["orders"] =
        [
            Order(101, table: "7", minutesAgo: 3, ("Шопска салата", 4.80, 2), ("Айрян", 2.40, 1)),
            Order(102, table: "2", minutesAgo: 15, ("Айрян", 2.40, 1)),
        ],
        ["reservations"] =
        [
            new JsonObject
            {
                ["id"] = 201, ["customer_name"] = "Мария Тестова", ["phone"] = "0888000000",
                ["reservation_date"] = "2030-01-15", ["reservation_time"] = "20:00:00",
                ["party_size"] = 4, ["notes"] = null, ["status"] = "pending",
            },
        ],
        ["inventory_items"] =
        [
            new JsonObject
            {
                ["id"] = 301, ["name"] = "Кафе на зърна", ["unit"] = "кг", ["current_stock"] = 2,
                ["min_stock_alert"] = 4, ["usage_per_sale"] = 0.008, ["menu_item_id"] = 1,
                ["last_purchase_price"] = 12, ["is_active"] = true,
            },
        ],
        ["staff_members"] = [new JsonObject { ["id"] = 401, ["name"] = "Иван", ["role"] = null, ["is_active"] = true }],
        ["staff_shifts"] = [],
        ["suppliers"] = [],
        ["cash_shifts"] = [],
    };

    /// <summary>Редът на категориите, който е избрало заведението.</summary>
    public static readonly string[] CategoryOrder =
        ["Коктейли", "Студени напитки", "Напитки", "Топли напитки", "Бира", "Алкохол", "Шотове", "Храна", "Салати"];

    /// <summary>
    /// Артикули в разбъркан ред: по два от всяка категория („Бира 1“ е с по-малък номер от „Бира 2“), две нови категории и един без категория.
    /// </summary>
    public static JsonArray ShuffledMenu()
    {
        string[] categories = ["", "Десерти", .. CategoryOrder.Reverse(), "Супи"];
        var dishes = categories.SelectMany((c, i) => new[]
        {
            Dish(100 + i, $"{NameOf(c)} 2", c, 1, ""),
            Dish(9 + i, $"{NameOf(c)} 1", c, 1, ""),
        });
        return new JsonArray([.. dishes]);
    }

    /// <summary>Имената от <see cref="ShuffledMenu"/> в реда, в който трябва да се виждат.</summary>
    public static string[] SortedMenuNames() =>
        [.. CategoryOrder.Append("Десерти").Append("Супи").Append("").SelectMany(c => new[] { $"{NameOf(c)} 1", $"{NameOf(c)} 2" })];

    private static string NameOf(string category) => category.Length > 0 ? category : "Без категория";

    private static JsonObject Setting(string key, string value) => new() { ["key"] = key, ["value"] = value };

    private static JsonObject PerLanguage(Func<string, JsonNode> value)
    {
        var o = new JsonObject();
        foreach (var l in GuestLanguages) o[l] = value(l);
        return o;
    }

    private static JsonObject Dish(int id, string name, string category, double price, string description,
        int? quantity = null, bool available = true) => new()
    {
        ["id"] = id, ["name"] = name, ["category"] = category, ["price"] = price, ["description"] = description,
        ["quantity"] = quantity, ["is_available"] = available, ["image_url"] = null,
        ["translations"] = PerLanguage(l => new JsonObject { ["name"] = $"Dish{id}-{l}", ["description"] = $"About{id}-{l}" }),
    };

    private static JsonObject Order(int id, string table, int minutesAgo, params (string Name, double Price, int Qty)[] items) => new()
    {
        ["id"] = id, ["table_number"] = table, ["status"] = "new",
        ["created_at"] = DateTime.UtcNow.AddMinutes(-minutesAgo).ToString("o"),
        ["total"] = Math.Round(items.Sum(i => i.Price * i.Qty), 2),
        ["items"] = new JsonArray(items.Select(i => (JsonNode)new JsonObject { ["name"] = i.Name, ["price"] = i.Price, ["qty"] = i.Qty }).ToArray()),
    };
}
