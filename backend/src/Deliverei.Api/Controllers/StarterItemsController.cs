using Deliverei.Api.Infrastructure;
using Deliverei.Modules.Catalog.Contracts;
using Deliverei.SharedKernel.Application;
using Deliverei.SharedKernel.Security;
using Microsoft.AspNetCore.Mvc;

namespace Deliverei.Api.Controllers;

/// Banco de itens prontos (06 §6.5 "Itens prontos", ADR-0064). As seções saem dos módulos do estabelecimento.
[ApiController]
[Route("api/v1/starter-items")]
public sealed class StarterItemsController : ControllerBase
{
    [HttpGet]
    [HasPermission(Permissions.CatalogManage)]
    public async Task<ActionResult<StarterItemsDto>> Get(
        [FromServices] IQueryHandler<GetStarterItemsQuery, StarterItemsDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new GetStarterItemsQuery(), cancellationToken));

    [HttpPost("import")]
    [HasPermission(Permissions.CatalogManage)]
    [Idempotent]
    public async Task<ActionResult<StarterImportDto>> Import(
        [FromBody] ImportStarterItemsCommand command,
        [FromServices] ICommandHandler<ImportStarterItemsCommand, StarterImportDto> handler,
        CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(command, cancellationToken));
}
