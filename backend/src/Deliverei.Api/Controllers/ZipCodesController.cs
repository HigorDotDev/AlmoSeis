using Deliverei.Modules.Storefront.Contracts;
using Deliverei.SharedKernel.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Deliverei.Api.Controllers;

/// CEP → endereço para o app (06 §6.8, ADR-0066). Qualquer funcionário: é dado público.
[ApiController]
[Authorize]
[Route("api/v1/zip-codes")]
public sealed class ZipCodesController : ControllerBase
{
    [HttpGet("{zipCode}")]
    public async Task<ActionResult<ZipCodeAddressDto>> Get(
        string zipCode, [FromServices] IQueryHandler<GetZipCodeQuery, ZipCodeAddressDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new GetZipCodeQuery(zipCode), cancellationToken));
}
