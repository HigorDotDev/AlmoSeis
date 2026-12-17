using Deliverei.Api.Infrastructure;
using Deliverei.Modules.Ordering.Contracts;
using Deliverei.SharedKernel.Application;
using Deliverei.SharedKernel.Security;
using Microsoft.AspNetCore.Mvc;

namespace Deliverei.Api.Controllers;

/// Clientes e fiado (06 §6.8).
[ApiController]
[Route("api/v1/customers")]
public sealed class CustomersController : ControllerBase
{
    [HttpGet]
    [HasPermission(Permissions.Orders.View)]
    public async Task<ActionResult<PageDto<CustomerDto>>> Search(
        [FromQuery] string? search, [FromQuery] string? cursor,
        [FromServices] IQueryHandler<SearchCustomersQuery, PageDto<CustomerDto>> handler,
        CancellationToken cancellationToken, [FromQuery] int limit = 20) =>
        Ok(await handler.HandleAsync(new SearchCustomersQuery(search, limit, cursor), cancellationToken));

    /// Telefone digitado no pedido (ADR-0059 item 14): preenche o nome e oferece o endereço do último pedido. É uma
    /// leitura, mas o telefone vai no corpo para não aparecer na URL (logs de acesso, ADR-0024), e o corpo não é logado.
    /// Só quem cria pedido (`orders.create`): a cozinha não consulta cliente por telefone.
    [HttpPost("lookup")]
    [HasPermission(Permissions.Orders.Create)]
    public async Task<ActionResult<CustomerPhoneLookupDto>> Lookup(
        [FromBody] LookupCustomerByPhoneQuery query,
        [FromServices] IQueryHandler<LookupCustomerByPhoneQuery, CustomerPhoneLookupDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(query, cancellationToken));

    [HttpGet("{id:guid}")]
    [HasPermission(Permissions.Orders.View)]
    public async Task<ActionResult<CustomerDto>> Get(
        Guid id, [FromServices] IQueryHandler<GetCustomerQuery, CustomerDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new GetCustomerQuery(id), cancellationToken));

    [HttpPost]
    [HasPermission(Permissions.CustomersManage)]
    public async Task<ActionResult<CustomerDto>> Create(
        [FromBody] CreateCustomerCommand command,
        [FromServices] ICommandHandler<CreateCustomerCommand, CustomerDto> handler, CancellationToken cancellationToken)
    {
        var customer = await handler.HandleAsync(command, cancellationToken);
        return Created($"/api/v1/customers/{customer.Id}", customer);
    }

    [HttpPatch("{id:guid}")]
    [HasPermission(Permissions.CustomersManage)]
    [RequiresIfMatch]
    public async Task<ActionResult<CustomerDto>> Update(
        Guid id, [FromBody] UpdateCustomerRequest request,
        [FromServices] ICommandHandler<UpdateCustomerCommand, CustomerDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new UpdateCustomerCommand(id, request), cancellationToken));

    [HttpPost("{id:guid}/addresses")]
    [HasPermission(Permissions.CustomersManage)]
    [RequiresIfMatch]
    public async Task<ActionResult<CustomerDto>> AddAddress(
        Guid id, [FromBody] CustomerAddressInput address,
        [FromServices] ICommandHandler<AddCustomerAddressCommand, CustomerDto> handler, CancellationToken cancellationToken)
    {
        var customer = await handler.HandleAsync(new AddCustomerAddressCommand(id, address), cancellationToken);
        return Created($"/api/v1/customers/{customer.Id}", customer);
    }

    [HttpPatch("{id:guid}/addresses/{addressId:guid}")]
    [HasPermission(Permissions.CustomersManage)]
    [RequiresIfMatch]
    public async Task<ActionResult<CustomerDto>> UpdateAddress(
        Guid id, Guid addressId, [FromBody] UpdateCustomerAddressRequest request,
        [FromServices] ICommandHandler<UpdateCustomerAddressCommand, CustomerDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new UpdateCustomerAddressCommand(id, addressId, request), cancellationToken));

    [HttpDelete("{id:guid}/addresses/{addressId:guid}")]
    [HasPermission(Permissions.CustomersManage)]
    [RequiresIfMatch]
    public async Task<ActionResult<CustomerDto>> RemoveAddress(
        Guid id, Guid addressId,
        [FromServices] ICommandHandler<RemoveCustomerAddressCommand, CustomerDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new RemoveCustomerAddressCommand(id, addressId), cancellationToken));

    [HttpPost("{id:guid}/anonymize")]
    [HasPermission(Permissions.SettingsManage)]
    [RequiresIfMatch]
    public async Task<ActionResult<CustomerDto>> Anonymize(
        Guid id, [FromBody] AnonymizeCustomerRequest request,
        [FromServices] ICommandHandler<AnonymizeCustomerCommand, CustomerDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new AnonymizeCustomerCommand(id, request), cancellationToken));

    [HttpGet("{id:guid}/pending-orders")]
    [HasPermission(Permissions.Orders.View)]
    public async Task<ActionResult<CustomerPendingOrdersDto>> PendingOrders(
        Guid id, [FromServices] IQueryHandler<GetCustomerPendingOrdersQuery, CustomerPendingOrdersDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new GetCustomerPendingOrdersQuery(id), cancellationToken));
}
