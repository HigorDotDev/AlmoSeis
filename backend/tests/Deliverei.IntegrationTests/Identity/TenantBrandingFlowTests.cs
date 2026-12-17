using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Deliverei.Infrastructure.Storage;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Shouldly;

namespace Deliverei.IntegrationTests.Identity;

/// Banner, foto de perfil e logo do estabelecimento (ADR-0063, 06 §6.4).
[Collection(nameof(PostgresCollection))]
public sealed class TenantBrandingFlowTests(PostgresFixture db) : IDisposable
{
    private readonly FakeStorage _storage = new();
    private ApiFactory? _api;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiFactory Api => _api ??= new ApiFactory(db, s => s.AddSingleton<IObjectStorage>(_storage));

    public void Dispose() => _api?.Dispose();

    [Fact]
    public async Task Images_reach_the_app_and_the_public_page()
    {
        var owner = await Api.SignUpAsync();
        var client = Api.Authenticated(owner.AccessToken());
        owner.GetProperty("me").GetProperty("tenant").GetProperty("logoUrl").ValueKind.ShouldBe(JsonValueKind.Null);

        var (banner, profile, logo) = (await UploadAsync(client, "BANNER"), await UploadAsync(client, "PROFILE"), await UploadAsync(client, "LOGO"));
        banner.ShouldStartWith($"t/{owner.TenantId()}/b/banner-");
        var tenant = await (await Patch(client, new { bannerImageKey = banner, profileImageKey = profile, logoImageKey = logo }, 1)).ExpectAsync(HttpStatusCode.OK, Api);
        tenant.GetProperty("version").GetInt32().ShouldBe(2);
        tenant.GetProperty("bannerUrl").GetString().ShouldBe($"https://img.teste/{banner}");

        var me = await (await client.GetAsync("/api/v1/auth/me", Ct)).ExpectAsync(HttpStatusCode.OK, Api);
        me.GetProperty("tenant").GetProperty("profileImageUrl").GetString().ShouldBe($"https://img.teste/{profile}");
        me.GetProperty("tenant").GetProperty("logoUrl").GetString().ShouldBe($"https://img.teste/{logo}");

        // Página desativada não mostra nada; ativa, mostra banner e perfil (a logo é só do app).
        var slug = await ScalarAsync("SELECT slug FROM store_slugs WHERE tenant_id = @t AND is_current", owner.TenantId());
        var off = await (await Api.CreateClient().GetAsync($"/api/v1/public/stores/{slug}", Ct)).ExpectAsync(HttpStatusCode.OK, Api);
        off.GetProperty("bannerUrl").ValueKind.ShouldBe(JsonValueKind.Null);
        await ScalarAsync("UPDATE storefront_settings SET is_page_active = true, address_street = 'Rua A', address_number = '1', address_neighborhood = 'Centro', address_city = 'Uberlândia', address_state = 'MG' WHERE tenant_id = @t RETURNING 'ok'", owner.TenantId());
        var page = await (await Api.CreateClient().GetAsync($"/api/v1/public/stores/{slug}", Ct)).ExpectAsync(HttpStatusCode.OK, Api);
        page.GetProperty("bannerUrl").GetString().ShouldBe($"https://img.teste/{banner}");
        page.GetProperty("profileImageUrl").GetString().ShouldBe($"https://img.teste/{profile}");
        page.TryGetProperty("logoUrl", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task Replacing_and_removing_delete_the_old_file()
    {
        var owner = await Api.SignUpAsync();
        var client = Api.Authenticated(owner.AccessToken());
        var (first, second) = (await UploadAsync(client, "PROFILE"), await UploadAsync(client, "PROFILE"));

        await (await Patch(client, new { profileImageKey = first }, 1)).ExpectAsync(HttpStatusCode.OK, Api);
        await (await Patch(client, new { profileImageKey = second }, 2)).ExpectAsync(HttpStatusCode.OK, Api);
        await WaitDeletedAsync(first);

        // Mudar só o nome não mexe nas imagens.
        (await (await Patch(client, new { name = "Outro nome" }, 3)).ExpectAsync(HttpStatusCode.OK, Api)).GetProperty("profileImageUrl").GetString().ShouldEndWith(second);
        (await (await Patch(client, new { profileImageKey = (string?)null }, 4)).ExpectAsync(HttpStatusCode.OK, Api))
            .GetProperty("profileImageUrl").ValueKind.ShouldBe(JsonValueKind.Null);
        await WaitDeletedAsync(second);
        _storage.Deleted.ShouldBe([first, second]);
    }

    [Fact]
    public async Task Foreign_missing_and_wrong_kind_keys_are_refused()
    {
        var (a, b) = (await Api.SignUpAsync(), await Api.SignUpAsync());
        var (clientA, clientB) = (Api.Authenticated(a.AccessToken()), Api.Authenticated(b.AccessToken()));
        var keyB = await UploadAsync(clientB, "BANNER");
        var logoA = await UploadAsync(clientA, "LOGO");

        await Refused(clientA, new { bannerImageKey = keyB }, "bannerImageKey");
        await Refused(clientA, new { bannerImageKey = logoA }, "bannerImageKey");
        await Refused(clientA, new { logoImageKey = $"t/{a.TenantId()}/b/logo-nunca-enviada.png" }, "logoImageKey");

        _storage.Objects[logoA] = new StoredObject(3 * 1024 * 1024, "image/png");
        await Refused(clientA, new { logoImageKey = logoA }, "logoImageKey");

        var upload = new { kind = "LOGO", contentType = "image/gif", sizeBytes = 10 };
        await (await clientA.PostAsJsonAsync("/api/v1/tenant/images/upload", upload, Ct)).ExpectAsync(HttpStatusCode.UnprocessableEntity, Api);
        var attendant = Api.Authenticated(await Api.EmployeeTokenAsync(db, a, "ATTENDANT"));
        await (await attendant.PostAsJsonAsync("/api/v1/tenant/images/upload", new { kind = "LOGO", contentType = "image/png", sizeBytes = 10 }, Ct))
            .ExpectAsync(HttpStatusCode.Forbidden, Api);
    }

    private async Task Refused(HttpClient client, object body, string field) =>
        (await (await Patch(client, body, 1)).ExpectAsync(HttpStatusCode.UnprocessableEntity, Api)).GetProperty("errors").TryGetProperty(field, out _).ShouldBeTrue();

    private static Task<HttpResponseMessage> Patch(HttpClient client, object body, int version) =>
        client.SendJsonAsync(HttpMethod.Patch, "/api/v1/tenant", body, version);

    private async Task<string> UploadAsync(HttpClient client, string kind)
    {
        var key = (await (await client.PostAsJsonAsync("/api/v1/tenant/images/upload", new { kind, contentType = "image/png", sizeBytes = 5000 }, Ct))
            .ExpectAsync(HttpStatusCode.Created, Api)).GetProperty("storageKey").GetString()!;
        _storage.Objects[key] = new StoredObject(5000, "image/png");
        return key;
    }

    private async Task WaitDeletedAsync(string key)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!_storage.Deleted.Contains(key))
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"{key} não foi apagada.");
            }

            await Task.Delay(100, Ct);
        }
    }

    private async Task<string> ScalarAsync(string sql, string tenantId)
    {
        await using var connection = new NpgsqlConnection(db.SuperuserConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("t", Guid.Parse(tenantId));
        return (string)(await command.ExecuteScalarAsync(Ct))!;
    }

    private sealed class FakeStorage : IObjectStorage
    {
        public ConcurrentDictionary<string, StoredObject> Objects { get; } = new();

        public ConcurrentQueue<string> Deleted { get; } = new();

        public bool IsConfigured => true;

        public string? PublicUrl(string? storageKey) => storageKey is null ? null : $"https://img.teste/{storageKey}";

        public UploadUrl CreateUploadUrl(string storageKey, string contentType) =>
            new($"https://r2.teste/{storageKey}", "PUT", new Dictionary<string, string> { ["Content-Type"] = contentType }, DateTimeOffset.UtcNow.AddMinutes(15));

        public Task<StoredObject?> GetAsync(string storageKey, CancellationToken cancellationToken) =>
            Task.FromResult(Objects.TryGetValue(storageKey, out var o) ? o : null);

        public Task DeleteAsync(string storageKey, CancellationToken cancellationToken)
        {
            Deleted.Enqueue(storageKey);
            Objects.TryRemove(storageKey, out _);
            return Task.CompletedTask;
        }
    }
}
