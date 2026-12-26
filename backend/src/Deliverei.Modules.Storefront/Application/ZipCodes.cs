using Deliverei.Modules.Storefront.Contracts;
using Deliverei.SharedKernel.Application;
using Deliverei.SharedKernel.Domain;
using Deliverei.SharedKernel.Errors;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace Deliverei.Modules.Storefront.Application;

/// CEP → endereço num serviço externo (ADR-0066). Nulo = o serviço diz que não existe. Falha ou demora →
/// `MapsUnavailableException`. Vai só o CEP: nem nome, nem número da casa, nem o IP de quem digitou.
internal interface IZipCodeProvider
{
    string Name { get; }

    Task<ZipCodeAddressDto?> FindAsync(string zipCode, CancellationToken cancellationToken);
}

/// Vale a resposta do primeiro provedor que responder, inclusive "não existe": a BrasilAPI devolve endereço para CEP que
/// não existe (99999999), então só entra com o ViaCEP fora do ar. O achado fica 1 dia em memória e o "não
/// existe", 10 minutos: CEP é dado público, igual para todos os estabelecimentos.
internal sealed class ZipCodeDirectory(IEnumerable<IZipCodeProvider> providers, IMemoryCache cache, ILogger<ZipCodeDirectory> logger)
{
    private static readonly TimeSpan FoundFor = TimeSpan.FromDays(1);
    private static readonly TimeSpan MissingFor = TimeSpan.FromMinutes(10);

    public async Task<ZipCodeAddressDto> FindAsync(string zipCode, CancellationToken cancellationToken)
    {
        var key = "zip-code:" + zipCode;
        if (!cache.TryGetValue(key, out ZipCodeAddressDto? address))
        {
            address = await AskAsync(zipCode, cancellationToken);
            cache.Set(key, address, address is null ? MissingFor : FoundFor);
        }

        return address ?? throw new BusinessException(ErrorCodes.ZipCodeNotFound);
    }

    private async Task<ZipCodeAddressDto?> AskAsync(string zipCode, CancellationToken cancellationToken)
    {
        foreach (var provider in providers)
        {
            try
            {
                return await provider.FindAsync(zipCode, cancellationToken);
            }
            catch (MapsUnavailableException ex)
            {
                logger.LogWarning("Consulta de CEP em {Provider} falhou: {Reason}", ex.Provider, ex.Reason);
            }
        }

        throw new BusinessException(ErrorCodes.ZipCodeUnavailable);
    }
}

/// GET /zip-codes/{cep} (app) e GET /public/stores/{slug}/zip-codes/{cep} (página).
internal sealed class GetZipCodeHandler(ZipCodeDirectory directory) : IQueryHandler<GetZipCodeQuery, ZipCodeAddressDto>, IPublicHandler
{
    public Task<ZipCodeAddressDto> HandleAsync(GetZipCodeQuery query, CancellationToken cancellationToken) =>
        ZipCode.IsValid(query.ZipCode)
            ? directory.FindAsync(ZipCode.Normalize(query.ZipCode)!, cancellationToken)
            : throw BusinessException.Validation("zipCode", ZipCode.RequiredMessage);
}
