using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Deliverei.IntegrationTests.Ordering;
using Deliverei.Modules.Identity.Jobs;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Deliverei.IntegrationTests.Identity;

/// ADR-0024 item 4: 90 dias depois de `CANCELED`, os dados pessoais somem e os valores ficam; nada muda nos outros.
[Collection(nameof(PostgresCollection))]
public sealed class TenantRetentionFlowTests(PostgresFixture db) : IDisposable
{
    private readonly ApiFactory _api = new(db);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _api.Dispose();

    /// O que `SeedAsync` grava de pessoal, em qualquer coluna.
    private static readonly string[] PersonalData =
    [
        "João Silva", "+5534999991234", "Acácias", "Santa Mônica", "Entregar até", "Sem cebola", "Bruno", "Tablet do Bruno",
        "Parte da Carla", "Cliente João desistiu", "Rua das Flores",
    ];

    [Fact]
    public async Task Canceled_for_90_days_is_anonymized_and_the_others_are_untouched()
    {
        var a = await SeedAsync();
        var b = await SeedAsync();
        await CancelAsync(a, days: 91);
        await CancelAsync(b, days: 89);
        await LinkBrunoToAsync(a, b);
        var totals = await TotalsAsync(a);
        var snapshotB = await DumpAsync(b);
        foreach (var text in PersonalData)
        {
            (await DumpAsync(a)).ShouldContain(text, customMessage: "o cenário precisa gravar o dado que o job tem de apagar");
        }

        var job = _api.Services.GetRequiredService<TenantRetentionJob>();
        (await job.RunOnceAsync(Ct)).TenantsAnonymized.ShouldBeGreaterThanOrEqualTo(1);

        var after = await DumpAsync(a);
        foreach (var text in PersonalData)
        {
            after.ShouldNotContain(text);
        }

        (await TotalsAsync(a)).ShouldBe(totals, "valores, itens e pagamentos ficam");
        (await a.ScalarAsync<long>("SELECT count(*) FROM audit_logs WHERE tenant_id = @t AND operation_type = 'TenantAnonymized' AND origin = 'SYSTEM'")).ShouldBe(1);
        (await a.ScalarAsync<bool>("SELECT bool_and(blocked_until > now() + interval '11 months') FROM store_slugs WHERE tenant_id = @t")).ShouldBeTrue();
        (await a.ScalarAsync<long>("SELECT count(*) FROM refresh_tokens WHERE tenant_id = @t")).ShouldBe(0);

        // B (89 dias) fica igual, e o Bruno, que também trabalha em B, continua com a conta.
        (await DumpAsync(b)).ShouldBe(snapshotB);
        (await a.ScalarAsync<string>("SELECT full_name FROM users WHERE id = (SELECT user_id FROM tenant_employees WHERE tenant_id = @t ORDER BY joined_at DESC LIMIT 1)"))
            .ShouldBe("Bruno Lima");
        // O dono só tinha A: a conta é anonimizada, e o contato fica livre para outro cadastro.
        (await a.ScalarAsync<string>(
            "SELECT u.full_name || '|' || u.email || '|' || coalesce(u.phone_number, '-') FROM users u JOIN tenant_employees e ON e.user_id = u.id JOIN tenant_employee_roles r ON r.tenant_employee_id = e.id WHERE e.tenant_id = @t AND r.role = 'OWNER'"))
            .ShouldMatch(@"^Funcionário anonimizado\|anonimizado\+[0-9a-f-]{36}@anonimizado\.invalid\|-$");

        // De novo: não há mais nada a fazer em A.
        var anonymizedAt = await a.ScalarAsync<DateTime>("SELECT anonymized_at FROM tenants WHERE id = @t");
        await job.RunOnceAsync(Ct);
        (await a.ScalarAsync<DateTime>("SELECT anonymized_at FROM tenants WHERE id = @t")).ShouldBe(anonymizedAt);
    }

    [Fact]
    public async Task Expired_sessions_are_deleted_by_family()
    {
        var s = await OrderingScenario.CreateAsync(_api, db, openDay: false);
        await s.SqlAsync("UPDATE refresh_tokens SET created_at = now() - interval '60 days', expires_at = now() - interval '8 days' WHERE tenant_id = @t");
        var valid = await OrderingScenario.CreateAsync(_api, db, openDay: false);

        (await _api.Services.GetRequiredService<TenantRetentionJob>().RunOnceAsync(Ct)).SessionsDeleted.ShouldBeGreaterThanOrEqualTo(1);

        (await s.ScalarAsync<long>("SELECT count(*) FROM refresh_tokens WHERE tenant_id = @t")).ShouldBe(0);
        (await valid.ScalarAsync<long>("SELECT count(*) FROM refresh_tokens WHERE tenant_id = @t")).ShouldBeGreaterThan(0);
    }

    // ---------- Apoio ----------

    /// Página ativa, cliente salvo, entrega paga em parte com rótulo, pedido cancelado, funcionário e aparelho.
    private async Task<OrderingScenario> SeedAsync()
    {
        var s = await OrderingScenario.CreateAsync(_api, db);
        var order = await (await s.Client.PostIdempotentAsync("/api/v1/orders", s.MarmitaDelivery(saveCustomer: true), Guid.NewGuid()))
            .ExpectAsync(HttpStatusCode.Created, _api);
        await (await s.Client.SendWithKeyAsync(HttpMethod.Post, $"/api/v1/orders/{order.Id()}/payments",
                new { amount = "10.00", paymentMethod = "PIX", cashReceived = (string?)null, label = "Parte da Carla" }, order.Version()))
            .ExpectAsync(HttpStatusCode.Created, _api);

        var canceled = await (await s.Client.PostIdempotentAsync("/api/v1/orders", s.MarmitaDelivery(), Guid.NewGuid())).ExpectAsync(HttpStatusCode.Created, _api);
        await (await s.Client.SendWithKeyAsync(HttpMethod.Post, $"/api/v1/orders/{canceled.Id()}/cancel", new { reason = "Cliente João desistiu" }, canceled.Version()))
            .ExpectAsync(HttpStatusCode.OK, _api);

        var invitation = await (await s.Client.PostAsJsonAsync("/api/v1/employees/invitations", new { roles = new[] { "ATTENDANT" } }, Ct))
            .ExpectAsync(HttpStatusCode.Created, _api);
        await (await _api.CreateClient().PostAsJsonAsync($"/api/v1/invitations/{invitation.GetProperty("code").GetString()}/accept", new
        {
            newAccount = new { fullName = "Bruno Lima", email = (string?)null, phoneNumber = ApiScenarios.RandomMobile(), password = "Br-s3nha-123" },
            existingAccount = (object?)null,
            displayName = "Bruno",
            installationId = "inst_bruno",
        }, Ct)).ExpectAsync(HttpStatusCode.Created, _api);

        await s.SqlAsync(
            """
            INSERT INTO shared_devices (id, tenant_id, installation_id, name, platform, secret_hash, registered_by_employee_id, registered_at)
            SELECT gen_random_uuid(), @t, 'inst_tablet', 'Tablet do Bruno', 'ANDROID', repeat('a', 64), id, now() FROM tenant_employees WHERE tenant_id = @t LIMIT 1;
            UPDATE storefront_settings SET contact_phone = '+5534999990000', address_street = 'Rua das Flores', address_number = '123' WHERE tenant_id = @t;
            """);
        return s;
    }

    /// Na vida real, 90 dias depois, a idempotência, o outbox e o feed já saíram pelo `SyncRetentionJob`.
    private static Task CancelAsync(OrderingScenario s, int days) => s.SqlAsync(
        """
        UPDATE subscriptions SET status = 'CANCELED', canceled_at = now() - make_interval(days => @d) WHERE tenant_id = @t;
        DELETE FROM idempotency_records WHERE tenant_id = @t;
        DELETE FROM outbox_messages WHERE tenant_id = @t;
        """, ("d", days));

    private static Task LinkBrunoToAsync(OrderingScenario from, OrderingScenario to) => from.SqlAsync(
        """
        INSERT INTO tenant_employees (id, tenant_id, user_id, display_name, status, security_stamp, joined_at)
        SELECT gen_random_uuid(), @b, user_id, 'Bruno', 'ACTIVE', gen_random_uuid(), now() FROM tenant_employees WHERE tenant_id = @t AND display_name = 'Bruno'
        """, ("b", to.TenantId));

    private static Task<string> TotalsAsync(OrderingScenario s) => s.ScalarAsync<string>(
        """
        SELECT concat_ws('|',
          (SELECT count(*) || '/' || sum(total_amount) || '/' || sum(paid_amount) FROM orders WHERE tenant_id = @t),
          (SELECT count(*) || '/' || sum(line_total) FROM order_items WHERE tenant_id = @t),
          (SELECT count(*) || '/' || sum(amount) FROM payments WHERE tenant_id = @t),
          (SELECT count(*) FROM audit_logs WHERE tenant_id = @t AND operation_type <> 'TenantAnonymized'))
        """);

    /// Todas as linhas do tenant, de todas as tabelas com `tenant_id`: tabela nova com dado pessoal cai aqui.
    private static async Task<string> DumpAsync(OrderingScenario s)
    {
        var tables = await s.ScalarAsync<string[]>(
            "SELECT array_agg(table_name::text ORDER BY table_name) FROM information_schema.columns WHERE table_schema = 'public' AND column_name = 'tenant_id' AND table_name <> 'subscriptions' AND @t IS NOT NULL");
        var sql = string.Join(" UNION ALL ", tables.Select(t => $"SELECT '{t}' AS tb, to_jsonb(x)::text AS doc FROM {t} x WHERE x.tenant_id = @t"));
        return await s.ScalarAsync<string>($"SELECT string_agg(tb || ' ' || doc, E'\\n' ORDER BY tb, doc) FROM ({sql}) d");
    }
}
