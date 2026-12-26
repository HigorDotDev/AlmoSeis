using System.Text.Json.Nodes;
using Deliverei.Api.Infrastructure;
using Shouldly;

namespace Deliverei.UnitTests.Modules;

public sealed class RealtimeGroupsTests
{
    private static readonly Guid Tenant = Guid.NewGuid();

    [Theory]
    [InlineData("OrderCreated", "PF", "orders,production")]
    [InlineData("OrderCreated", "KILO", "orders")]
    [InlineData("OrderPaymentRegistered", null, "orders,closing")]
    [InlineData("OrderPaymentConfirmed", null, "orders,production,closing")]
    [InlineData("OrderAwaitingAcceptance", null, "orders")]
    [InlineData("OrderAccepted", null, "orders")]
    [InlineData("OrderRejected", null, "orders")]
    [InlineData("OrderFulfillmentChanged", null, "orders,production,deliveries")]
    [InlineData("OrderCanceled", null, "orders,production,deliveries")]
    [InlineData("OrderAlertCreated", null, "orders,production")]
    [InlineData("MenuUpdated", null, "catalog")]
    [InlineData("BusinessDayOpened", null, "tenant")]
    [InlineData("Unknown", null, "")]
    public void Events_go_to_the_groups_of_06(string eventType, string? orderType, string expected)
    {
        var envelope = new JsonObject { ["data"] = new JsonObject { ["orderType"] = orderType } };

        var groups = RealtimeGroups.ForEvent(Tenant, eventType, envelope)
            .Select(g => g == $"tenant:{Tenant}" ? "tenant" : g.Split(':')[^1]);

        string.Join(',', groups).ShouldBe(expected);
    }

    /// ADR-0067: o entregador é avisado quando uma entrega fica pronta, não quando sai um prato do salão.
    [Theory]
    [InlineData("DELIVERY", true)]
    [InlineData("DINE_IN", false)]
    [InlineData("PICKUP", false)]
    public void Couriers_hear_only_deliveries(string fulfillmentType, bool heard)
    {
        var envelope = new JsonObject { ["data"] = new JsonObject { ["fulfillmentType"] = fulfillmentType } };
        RealtimeGroups.ForEvent(Tenant, "OrderStatusChanged", envelope).Contains(RealtimeGroups.Deliveries(Tenant)).ShouldBe(heard);

        var employee = Guid.NewGuid();
        RealtimeGroups.ForConnection(Tenant, employee, new HashSet<string> { "deliveries.complete" }).ShouldContain(RealtimeGroups.Deliveries(Tenant));
        RealtimeGroups.ForConnection(Tenant, employee, new HashSet<string> { "deliveries.complete", "orders.view" }).ShouldNotContain(RealtimeGroups.Deliveries(Tenant));
    }
}
