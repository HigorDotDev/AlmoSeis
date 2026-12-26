using Deliverei.Api.Infrastructure;
using Deliverei.Modules.Identity.Contracts;
using Deliverei.Modules.Ordering.Contracts;
using Deliverei.SharedKernel.Application;
using Deliverei.SharedKernel.Security;
using Microsoft.AspNetCore.Mvc;

namespace Deliverei.Api.Controllers;

/// Entregas do entregador (06 §6.9, ADR-0067).
[ApiController]
[Route("api/v1/deliveries")]
public sealed class DeliveriesController : ControllerBase
{
    [HttpGet]
    [HasPermission(Permissions.Deliveries.Complete)]
    public async Task<ActionResult<ItemsDto<DeliveryDto>>> List(
        [FromServices] IQueryHandler<ListDeliveriesQuery, ItemsDto<DeliveryDto>> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new ListDeliveriesQuery(), cancellationToken));

    [HttpPost("{orderId:guid}/complete")]
    [HasPermission(Permissions.Deliveries.Complete)]
    [RequiresIfMatch]
    public async Task<IActionResult> Complete(
        Guid orderId, [FromBody] CompleteDeliveryRequest request,
        [FromServices] ICommandHandler<CompleteDeliveryCommand, AuthOutcome<DeliveryCompletedDto>> handler, CancellationToken cancellationToken)
    {
        (await handler.HandleAsync(new CompleteDeliveryCommand(orderId, request), cancellationToken)).Unwrap();
        return NoContent();
    }
}
