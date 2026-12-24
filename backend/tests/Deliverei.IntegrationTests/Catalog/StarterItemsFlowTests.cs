using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Deliverei.Infrastructure.Storage;
using Deliverei.IntegrationTests.Ordering;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Deliverei.IntegrationTests.Catalog;

/// Banco de itens prontos e fotos de bebida e adicional (ADR-0064; 06 §6.5 "Itens prontos") contra a API real.
[Collection(nameof(PostgresCollection))]
public sealed class StarterItemsFlowTests(PostgresFixture db) : IDisposable
{
    private const string Bank = "/api/v1/starter-items";
    private const string FixedMenu = "/api/v1/fixed-menu";

    private readonly ApiFactory _api = new(db);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _api.Dispose();

    [Fact]
    public async Task Burger_joint_imports_categories_addons_and_beverages()
    {
        var client = await OwnerAsync("SNACK_BAR", "BURGER_JOINT");
        var bank = await BankAsync(client);
        bank.EnumerateArray().ShouldAllBe(s => s.GetProperty("target").GetString() == "FIXED_MENU");
        Item(bank, "CATEGORIES.LANCHES").GetProperty("isSuggested").GetBoolean().ShouldBeTrue();
        Item(bank, "ACAI_ADDONS.GRANOLA").GetProperty("isSuggested").GetBoolean().ShouldBeFalse("o rótulo só sugere; o item continua disponível");
        Item(bank, "SODA_2L.GUARANA").GetProperty("isSuggested").GetBoolean().ShouldBeTrue("bebida é de todos");

        var result = await Import(client, HttpStatusCode.OK,
            ("CATEGORIES.LANCHES", null), ("BURGER_ADDONS.BACON", "4.00"), ("BURGER_ADDONS.CHEDDAR", "3.50"), ("ACAI_ADDONS.GRANOLA", "2.00"),
            ("SODA_CAN_350.COCA_COLA", "6.00"), ("SODA_CAN_350.GUARANA", "6.00"), ("SODA_2L.GUARANA", "14.00"));
        result.GetProperty("created").GetInt32().ShouldBe(7);
        result.GetProperty("skipped").GetInt32().ShouldBe(0);
        result.GetProperty("unlinkedAddonGroups").EnumerateArray().Select(x => x.GetString()).ShouldBe(["Complementos do açaí"]);

        var menu = await MenuAsync(client);
        var lanches = menu.GetProperty("categories").EnumerateArray().ShouldHaveSingleItem();
        var groups = menu.GetProperty("addonGroups").EnumerateArray().ToList();
        var burger = groups.Single(g => Name(g) == "Adicionais de lanche");
        burger.GetProperty("dishCategoryIds").EnumerateArray().Select(x => x.GetGuid()).ShouldBe([lanches.Id()]);
        burger.GetProperty("options").EnumerateArray().Select(o => (Name(o), o.GetProperty("price").GetString()))
            .ShouldBe([("Bacon", "4.00"), ("Queijo cheddar", "3.50")]);
        var refri = menu.GetProperty("beverageTypes").EnumerateArray().ShouldHaveSingleItem();
        Name(refri).ShouldBe("Refrigerante");
        refri.GetProperty("sizes").EnumerateArray().Select(s => (Name(s), s.GetProperty("price").GetString(), s.GetProperty("sellsOnSite").GetBoolean()))
            .ShouldBe([("Lata 350 ml", "6.00", false), ("2 L", "14.00", false)]);
        refri.GetProperty("sizes")[0].GetProperty("flavors").EnumerateArray().Select(Name).ShouldBe(["Coca-Cola", "Guaraná"]);

        bank = await BankAsync(client);
        Item(bank, "SODA_CAN_350.COCA_COLA").GetProperty("isAdded").GetBoolean().ShouldBeTrue();
        Item(bank, "SODA_600.COCA_COLA").GetProperty("isAdded").GetBoolean().ShouldBeFalse();
        Section(bank, "SODA_CAN_350").GetProperty("currentPrice").GetString().ShouldBe("6.00");
        Section(bank, "SODA_600").GetProperty("currentPrice").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task Second_import_completes_what_exists_without_touching_it()
    {
        var client = await OwnerAsync("SNACK_BAR", "ACAI_SHOP");
        await Import(client, HttpStatusCode.OK, ("ACAI_ADDONS.GRANOLA", "2.00"), ("SODA_CAN_350.COCA_COLA", "6.00"));
        var before = await MenuAsync(client);
        var typeId = before.GetProperty("beverageTypes")[0].Id();
        var flavorId = before.GetProperty("beverageTypes")[0].GetProperty("sizes")[0].GetProperty("flavors")[0].Id();
        var optionId = before.GetProperty("addonGroups")[0].GetProperty("options")[0].Id();

        // A lata já tem preço: o sabor novo entra sem preço, e o preço do tamanho não muda. O grupo sem vínculo ganha a categoria.
        var result = await Import(client, HttpStatusCode.OK,
            ("CATEGORIES.ACAI", null), ("ACAI_ADDONS.GRANOLA", "9.99"), ("ACAI_ADDONS.PACOCA", "1.50"), ("SODA_CAN_350.SPRITE", null),
            ("SODA_600.COCA_COLA", "8.00"));
        result.GetProperty("created").GetInt32().ShouldBe(4);
        result.GetProperty("skipped").GetInt32().ShouldBe(1);
        result.GetProperty("unlinkedAddonGroups").GetArrayLength().ShouldBe(0);

        var menu = await MenuAsync(client);
        var type = menu.GetProperty("beverageTypes").EnumerateArray().ShouldHaveSingleItem();
        type.Id().ShouldBe(typeId);
        type.Version().ShouldBe(2);
        var lata = type.GetProperty("sizes")[0];
        lata.GetProperty("price").GetString().ShouldBe("6.00");
        lata.GetProperty("flavors")[0].Id().ShouldBe(flavorId);
        lata.GetProperty("flavors").EnumerateArray().Select(Name).ShouldBe(["Coca-Cola", "Sprite"]);
        type.GetProperty("sizes").EnumerateArray().Select(Name).ShouldBe(["Lata 350 ml", "600 ml"]);
        var group = menu.GetProperty("addonGroups").EnumerateArray().ShouldHaveSingleItem();
        group.GetProperty("options")[0].Id().ShouldBe(optionId);
        group.GetProperty("options")[0].GetProperty("price").GetString().ShouldBe("2.00", "o que já existe não muda");
        group.GetProperty("dishCategoryIds").EnumerateArray().Select(x => x.GetGuid()).ShouldBe([menu.GetProperty("categories")[0].Id()]);

        // Repetir tudo: nada é criado e a versão não sobe.
        (await Import(client, HttpStatusCode.OK, ("CATEGORIES.ACAI", null), ("SODA_CAN_350.SPRITE", "7.00"))).GetProperty("created").GetInt32().ShouldBe(0);
        (await MenuAsync(client)).GetProperty("beverageTypes")[0].Version().ShouldBe(2);
    }

    [Fact]
    public async Task Restaurant_imports_products()
    {
        var client = await OwnerAsync("RESTAURANT", "MARMITARIA");
        var bank = await BankAsync(client);
        bank.EnumerateArray().ShouldAllBe(s => s.GetProperty("target").GetString() == "PRODUCTS");

        await Import(client, HttpStatusCode.OK,
            ("MAIN_DISHES.FRANGO_GRELHADO", null), ("MAIN_DISHES.OMELETE", "18.00"), ("SIDE_DISHES.ARROZ", null), ("PRODUCT_ADDONS.OVO_FRITO", "3.00"),
            ("PRODUCT_SODA_CAN_350.COCA_COLA", "6.00"));

        var items = (await (await client.GetAsync("/api/v1/products", Ct)).ExpectAsync(HttpStatusCode.OK, _api)).GetProperty("items").EnumerateArray()
            .ToDictionary(p => Name(p)!, p => (p.GetProperty("kind").GetString(), p.GetProperty("defaultPrice").GetString()));
        items["Frango grelhado"].ShouldBe(("MAIN_DISH", null));
        items["Omelete"].ShouldBe(("MAIN_DISH", "18.00"));
        items["Arroz branco"].ShouldBe(("SIDE_DISH", null));
        items["Ovo frito"].ShouldBe(("ADDON", "3.00"));
        items["Coca-Cola lata 350 ml"].ShouldBe(("BEVERAGE", "6.00"));
        Item(await BankAsync(client), "PRODUCT_SODA_CAN_350.COCA_COLA").GetProperty("isAdded").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task Import_is_all_or_nothing_idempotent_and_restricted()
    {
        var owner = await _api.SignUpAsync(ApiScenarios.SignUpBody(behavior: "SNACK_BAR", labels: ["SNACK_BAR"]));
        var client = _api.Authenticated(owner.AccessToken());

        await Refused(client, "items[1].price", ("CATEGORIES.LANCHES", null), ("BURGER_ADDONS.BACON", null));
        await Refused(client, "items[1].price", ("SODA_2L.SPRITE", "14.00"), ("SODA_2L.GUARANA", "13.00"));
        await Refused(client, "items[0].price", ("SODA_2L.SPRITE", "0.00"));
        await Refused(client, "items[0].price", ("CATEGORIES.LANCHES", "1.00"));
        await Refused(client, "items[0].code", ("MAIN_DISHES.OMELETE", "18.00"));
        await Refused(client, "items[1].code", ("CATEGORIES.LANCHES", null), ("CATEGORIES.LANCHES", null));
        await Refused(client, "items");
        (await MenuAsync(client)).GetProperty("categories").GetArrayLength().ShouldBe(0);

        var key = Guid.NewGuid();
        var body = Body(("CATEGORIES.LANCHES", null));
        await (await client.PostIdempotentAsync($"{Bank}/import", body, key)).ExpectAsync(HttpStatusCode.OK, _api);
        (await (await client.PostIdempotentAsync($"{Bank}/import", body, key)).ExpectAsync(HttpStatusCode.OK, _api)).GetProperty("created").GetInt32().ShouldBe(1);
        (await MenuAsync(client)).GetProperty("categories").GetArrayLength().ShouldBe(1);

        var attendant = _api.Authenticated(await _api.EmployeeTokenAsync(db, owner, "ATTENDANT"));
        await (await attendant.GetAsync(Bank, Ct)).ExpectAsync(HttpStatusCode.Forbidden, _api);
        await (await attendant.PostIdempotentAsync($"{Bank}/import", body, Guid.NewGuid())).ExpectAsync(HttpStatusCode.Forbidden, _api);
    }

    [Fact]
    public async Task Beverages_can_start_selling_on_the_site_at_the_counter_price()
    {
        var client = await OwnerAsync("SNACK_BAR", "PASTEL_SHOP");
        await (await client.PostIdempotentAsync(
            $"{Bank}/import", new { items = new[] { new { code = "WATER_500.SEM_GAS", price = "4.00" } }, sellBeveragesOnSite = true }, Guid.NewGuid()))
            .ExpectAsync(HttpStatusCode.OK, _api);
        var size = (await MenuAsync(client)).GetProperty("beverageTypes")[0].GetProperty("sizes")[0];
        size.GetProperty("sellsOnSite").GetBoolean().ShouldBeTrue();
        size.GetProperty("sitePrice").GetString().ShouldBe("4.00");
    }

    [Fact]
    public async Task Type_flavor_and_option_photos_survive_an_edit_that_does_not_send_them()
    {
        var storage = new ProductImageFlowTests.FakeStorage();
        using var api = new ApiFactory(db, s => s.AddSingleton<IObjectStorage>(storage));
        var owner = await api.SignUpAsync(ApiScenarios.SignUpBody(behavior: "SNACK_BAR", labels: ["BURGER_JOINT"]));
        var client = api.Authenticated(owner.AccessToken());
        await (await client.PostIdempotentAsync($"{Bank}/import", Body(("BURGER_ADDONS.BACON", "4.00"), ("SODA_CAN_350.COCA_COLA", "6.00")), Guid.NewGuid()))
            .ExpectAsync(HttpStatusCode.OK, api);
        var menu = await (await client.GetAsync(FixedMenu, Ct)).ExpectAsync(HttpStatusCode.OK, api);
        var type = menu.GetProperty("beverageTypes")[0];
        var size = type.GetProperty("sizes")[0];
        var flavor = size.GetProperty("flavors")[0];
        var group = menu.GetProperty("addonGroups")[0];
        var option = group.GetProperty("options")[0];

        async Task<string> Upload(string route, Guid id, string folder)
        {
            var key = (await (await client.PostAsJsonAsync($"{FixedMenu}/{route}/{id}/image-upload", new { contentType = "image/png", sizeBytes = 5000 }, Ct))
                .ExpectAsync(HttpStatusCode.Created, api)).GetProperty("storageKey").GetString()!;
            key.ShouldStartWith($"t/{owner.TenantId()}/{folder}/{id}-");
            return key;
        }

        var typeKey = await Upload("beverage-types", type.Id(), "bt");
        var flavorKey = await Upload("beverage-flavors", flavor.Id(), "bf");
        var optionKey = await Upload("addon-options", option.Id(), "ao");

        // Ainda não enviada, e chave de outro item.
        (await (await client.SendJsonAsync(HttpMethod.Patch, $"{FixedMenu}/beverage-types/{type.Id()}",
            new { flavorImages = new[] { new { id = flavor.Id(), imageStorageKey = flavorKey } } }, 1)).ExpectAsync(HttpStatusCode.UnprocessableEntity, api))
            .GetProperty("errors").TryGetProperty("flavorImages[0].imageStorageKey", out _).ShouldBeTrue();
        (await (await client.SendJsonAsync(HttpMethod.Patch, $"{FixedMenu}/beverage-types/{type.Id()}", new { imageStorageKey = "bank/coca-cola.webp" }, 1))
            .ExpectAsync(HttpStatusCode.UnprocessableEntity, api)).GetProperty("errors").TryGetProperty("imageStorageKey", out _).ShouldBeTrue();

        foreach (var key in new[] { typeKey, flavorKey, optionKey })
        {
            storage.Objects[key] = new StoredObject(5000, "image/png");
        }

        var patched = await (await client.SendJsonAsync(HttpMethod.Patch, $"{FixedMenu}/beverage-types/{type.Id()}",
            new { imageStorageKey = typeKey, flavorImages = new[] { new { id = flavor.Id(), imageStorageKey = flavorKey } } }, 1)).ExpectAsync(HttpStatusCode.OK, api);
        patched.Version().ShouldBe(2);
        patched.GetProperty("imageUrl").GetString()!.ShouldEndWith(typeKey);
        patched.GetProperty("sizes")[0].GetProperty("flavors")[0].GetProperty("imageUrl").GetString()!.ShouldEndWith(flavorKey);
        (await (await client.SendJsonAsync(HttpMethod.Patch, $"{FixedMenu}/addon-groups/{group.Id()}",
            new { optionImages = new[] { new { id = option.Id(), imageStorageKey = optionKey } } }, 1)).ExpectAsync(HttpStatusCode.OK, api))
            .GetProperty("options")[0].GetProperty("imageUrl").GetString()!.ShouldEndWith(optionKey);

        // App que não conhece a foto salva a lista de tamanhos: a foto fica.
        var edited = await (await client.SendJsonAsync(HttpMethod.Patch, $"{FixedMenu}/beverage-types/{type.Id()}", new
        {
            sizes = new[]
            {
                new
                {
                    id = size.Id(), name = "Lata 350 ml", price = "7.00", sellsOnSite = false, sitePrice = (string?)null, sortOrder = 1,
                    flavors = new[] { new { id = flavor.Id(), name = "Coca-Cola", extraPrice = "0.00", sortOrder = 1 } },
                },
            },
        }, 2)).ExpectAsync(HttpStatusCode.OK, api);
        edited.GetProperty("imageUrl").GetString()!.ShouldEndWith(typeKey);
        edited.GetProperty("sizes")[0].GetProperty("flavors")[0].GetProperty("imageUrl").GetString()!.ShouldEndWith(flavorKey);

        // Remover.
        (await (await client.SendJsonAsync(HttpMethod.Patch, $"{FixedMenu}/beverage-types/{type.Id()}",
            new { flavorImages = new[] { new { id = flavor.Id(), imageStorageKey = (string?)null } } }, 3)).ExpectAsync(HttpStatusCode.OK, api))
            .GetProperty("sizes")[0].GetProperty("flavors")[0].GetProperty("imageUrl").ValueKind.ShouldBe(JsonValueKind.Null);
        await ProductImageFlowTests.WaitDeletedAsync(storage, flavorKey);
        storage.Deleted.ShouldBe([flavorKey]);
    }

    private async Task<HttpClient> OwnerAsync(string behavior, string label) =>
        _api.Authenticated((await _api.SignUpAsync(ApiScenarios.SignUpBody(behavior: behavior, labels: [label]))).AccessToken());

    private async Task<JsonElement> BankAsync(HttpClient client) =>
        (await (await client.GetAsync(Bank, Ct)).ExpectAsync(HttpStatusCode.OK, _api)).GetProperty("sections");

    private async Task<JsonElement> MenuAsync(HttpClient client) => await (await client.GetAsync(FixedMenu, Ct)).ExpectAsync(HttpStatusCode.OK, _api);

    private static object Body(params (string Code, string? Price)[] items) => new { items = items.Select(i => new { code = i.Code, price = i.Price }).ToArray() };

    private async Task<JsonElement> Import(HttpClient client, HttpStatusCode status, params (string Code, string? Price)[] items) =>
        await (await client.PostIdempotentAsync($"{Bank}/import", Body(items), Guid.NewGuid())).ExpectAsync(status, _api);

    private async Task Refused(HttpClient client, string field, params (string Code, string? Price)[] items) =>
        (await Import(client, HttpStatusCode.UnprocessableEntity, items)).GetProperty("errors").TryGetProperty(field, out _).ShouldBeTrue(field);

    private static JsonElement Section(JsonElement bank, string code) => bank.EnumerateArray().Single(s => s.GetProperty("code").GetString() == code);

    private static JsonElement Item(JsonElement bank, string code) =>
        bank.EnumerateArray().SelectMany(s => s.GetProperty("items").EnumerateArray()).Single(i => i.GetProperty("code").GetString() == code);

    private static string? Name(JsonElement e) => e.GetProperty("name").GetString();
}
