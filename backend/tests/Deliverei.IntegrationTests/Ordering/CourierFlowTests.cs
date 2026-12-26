using System.Net;
using System.Text.Json;
using Shouldly;

namespace Deliverei.IntegrationTests.Ordering;

/// Entregador e atendente que recebe (ADR-0067; 06 §6.2 e §6.9) contra a API real.
[Collection(nameof(PostgresCollection))]
public sealed class CourierFlowTests(PostgresFixture db) : IDisposable
{
    private readonly ApiFactory _api = new(db);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _api.Dispose();

    /// O entregador vê a entrega quando ela fica pronta, marca "Entregue" só depois que saiu e não lê nem muda mais nada.
    [Fact]
    public async Task Courier_sees_only_deliveries_and_only_marks_delivered()
    {
        var s = await OrderingScenario.CreateAsync(_api, db);
        var courier = _api.Authenticated(await _api.EmployeeTokenAsync(db, s.Owner, "COURIER"));
        await s.CreateOrderAsync(s.Pf());
        var order = await s.CreateOrderAsync(s.MarmitaDelivery(expectedPaymentMethod: "CASH"));
        var id = order.Id();

        (await Deliveries(courier)).GetArrayLength().ShouldBe(0); // a cozinha ainda não concluiu
        await Expect(s.Client, $"/api/v1/orders/{id}/status", HttpMethod.Patch, new { productionStatus = "COMPLETED" }, 1, HttpStatusCode.OK);
        (await Deliveries(courier)).EnumerateArray().Single().GetProperty("fulfillmentStatus").GetString().ShouldBe("PENDING");
        await Expect(courier, $"/api/v1/deliveries/{id}/complete", HttpMethod.Post, new { }, 2, HttpStatusCode.UnprocessableEntity);

        await Expect(s.Client, $"/api/v1/orders/{id}/fulfillment", HttpMethod.Patch, new { fulfillmentStatus = "OUT_FOR_DELIVERY", completeProduction = false }, 2, HttpStatusCode.OK);
        var delivery = (await Deliveries(courier)).EnumerateArray().Single();
        delivery.GetProperty("orderId").GetGuid().ShouldBe(id);
        delivery.GetProperty("version").GetInt32().ShouldBe(3);
        delivery.GetProperty("customerName").GetString().ShouldBe("João Silva");
        delivery.GetProperty("address").GetProperty("street").GetString().ShouldBe("Rua das Acácias");
        delivery.GetProperty("amountDue").GetString().ShouldBe("55.00");
        delivery.GetProperty("items").GetArrayLength().ShouldBeGreaterThan(0);

        // Nada além das entregas: pedidos, pagamento, "saiu", caixa e clientes são recusados.
        foreach (var path in new[] { "/api/v1/orders", $"/api/v1/orders/{id}", "/api/v1/production/orders", "/api/v1/customers", "/api/v1/closing/current" })
        {
            (await courier.GetAsync(path, Ct)).StatusCode.ShouldBeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
        }

        await Expect(courier, $"/api/v1/orders/{id}/fulfillment", HttpMethod.Patch, new { fulfillmentStatus = "PENDING", completeProduction = false }, 3, HttpStatusCode.Forbidden);
        (await courier.SendWithKeyAsync(HttpMethod.Post, $"/api/v1/orders/{id}/payments", new { amount = "55.00", paymentMethod = "CASH" }, 3)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        // Versão antiga: conflito sem o pedido no corpo, porque ele não pode lê-lo.
        var conflict = await Expect(courier, $"/api/v1/deliveries/{id}/complete", HttpMethod.Post, new { }, 2, HttpStatusCode.Conflict);
        conflict.GetProperty("current").ValueKind.ShouldBe(JsonValueKind.Null);

        (await courier.SendJsonAsync(HttpMethod.Post, $"/api/v1/deliveries/{id}/complete", new { }, 3)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await Deliveries(courier)).GetArrayLength().ShouldBe(0);
        var after = await s.GetOrderAsync(id);
        after.GetProperty("fulfillmentStatus").GetString().ShouldBe("DELIVERED");
        after.GetProperty("isPaid").GetBoolean().ShouldBeFalse(); // quem recebe é o caixa
    }

    /// Atendente que recebe: cria o pedido e registra o pagamento na mesa, sem mexer no caixa nem estornar.
    [Fact]
    public async Task Attendant_cashier_takes_the_order_and_the_payment()
    {
        var s = await OrderingScenario.CreateAsync(_api, db);
        var waiter = _api.Authenticated(await _api.EmployeeTokenAsync(db, s.Owner, "ATTENDANT_CASHIER"));
        var order = await s.CreateOrderAsync(s.Pf(), waiter);

        var paid = await (await waiter.SendWithKeyAsync(HttpMethod.Post, $"/api/v1/orders/{order.Id()}/payments", new { amount = "10.00", paymentMethod = "PIX" }, 1))
            .ExpectAsync(HttpStatusCode.Created, _api);
        (await waiter.SendWithKeyAsync(HttpMethod.Post, $"/api/v1/payments/{paid.GetProperty("payment").Id()}/reverse", new { reason = "Engano" }, 2))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await waiter.GetAsync("/api/v1/closing/current", Ct)).StatusCode.ShouldBeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
    }

    private async Task<JsonElement> Deliveries(HttpClient client) =>
        (await (await client.GetAsync("/api/v1/deliveries", Ct)).ExpectAsync(HttpStatusCode.OK, _api)).GetProperty("items");

    private async Task<JsonElement> Expect(HttpClient client, string path, HttpMethod method, object body, int version, HttpStatusCode status) =>
        await (await client.SendJsonAsync(method, path, body, version)).ExpectAsync(status, _api);
}
