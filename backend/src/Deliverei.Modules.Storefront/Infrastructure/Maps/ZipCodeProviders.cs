using System.Net;
using System.Text.Json;
using Deliverei.Modules.Storefront.Application;
using Deliverei.Modules.Storefront.Contracts;
using Microsoft.Extensions.Options;

namespace Deliverei.Modules.Storefront.Infrastructure.Maps;

public enum ZipCodeProvider
{
    /// ViaCEP e, com ele fora do ar, BrasilAPI. Os dois são gratuitos e sem chave.
    ViaCep,

    /// Sem rede, para testes.
    Fake,
}

/// Seção `ZipCodes` (ADR-0066).
public sealed class ZipCodeOptions
{
    public const string Section = "ZipCodes";

    public ZipCodeProvider Provider { get; set; } = ZipCodeProvider.ViaCep;

    public int TimeoutSeconds { get; set; } = 3;

    public string ViaCepUrl { get; set; } = "https://viacep.com.br";

    public string BrasilApiUrl { get; set; } = "https://brasilapi.com.br";

    public TimeSpan Timeout => TimeSpan.FromSeconds(Math.Clamp(TimeoutSeconds, 1, 10));
}

internal static class ZipCodeAddress
{
    /// Nos limites do endereço (05 §5.9). Sem cidade ou UF, a resposta não serve.
    public static ZipCodeAddressDto? Create(string zipCode, string? street, string? neighborhood, string? city, string? state) =>
        Clean(city, 80) is { } c && Clean(state, 2) is { } s
            ? new ZipCodeAddressDto(zipCode, Clean(street, 120), Clean(neighborhood, 60), c, s.ToUpperInvariant())
            : null;

    private static string? Clean(string? text, int max) =>
        string.IsNullOrWhiteSpace(text) ? null : text.Trim() is var t && t.Length > max ? t[..max].TrimEnd() : t;
}

/// `GET /ws/{cep}/json/`. CEP que não existe volta `200 {"erro": "true"}`.
internal sealed class ViaCepProvider(HttpClient http, IOptions<ZipCodeOptions> options) : IZipCodeProvider
{
    public string Name => "ViaCEP";

    public async Task<ZipCodeAddressDto?> FindAsync(string zipCode, CancellationToken cancellationToken)
    {
        var url = $"{options.Value.ViaCepUrl.TrimEnd('/')}/ws/{zipCode}/json/";
        var json = await MapsHttp.SendAsync(http, Name, () => new HttpRequestMessage(HttpMethod.Get, url), options.Value.Timeout, cancellationToken);
        return json.ValueKind == JsonValueKind.Object && json.TryGetProperty("erro", out _)
            ? null
            : ZipCodeAddress.Create(
                zipCode, MapsHttp.Text(json, "logradouro"), MapsHttp.Text(json, "bairro"), MapsHttp.Text(json, "localidade"), MapsHttp.Text(json, "uf"));
    }
}

/// `GET /api/cep/v2/{cep}`. CEP que não existe volta `404`.
internal sealed class BrasilApiProvider(HttpClient http, IOptions<ZipCodeOptions> options) : IZipCodeProvider
{
    public string Name => "BrasilAPI";

    public async Task<ZipCodeAddressDto?> FindAsync(string zipCode, CancellationToken cancellationToken)
    {
        var url = $"{options.Value.BrasilApiUrl.TrimEnd('/')}/api/cep/v2/{zipCode}";
        JsonElement json;
        try
        {
            json = await MapsHttp.SendAsync(http, Name, () => new HttpRequestMessage(HttpMethod.Get, url), options.Value.Timeout, cancellationToken);
        }
        catch (MapsUnavailableException ex) when (ex.Status == HttpStatusCode.NotFound)
        {
            return null;
        }

        return ZipCodeAddress.Create(
            zipCode, MapsHttp.Text(json, "street"), MapsHttp.Text(json, "neighborhood"), MapsHttp.Text(json, "city"), MapsHttp.Text(json, "state"));
    }
}

/// `ZipCodes:Provider = Fake`: final 000 = CEP único da cidade (só cidade e UF); 99999999 = não existe; 00000000 = fora
/// do ar; o resto = Rua das Flores, Centro, Uberlândia/MG.
internal sealed class FakeZipCodes : IZipCodeProvider
{
    public string Name => "Fake";

    public Task<ZipCodeAddressDto?> FindAsync(string zipCode, CancellationToken cancellationToken) => zipCode switch
    {
        "99999999" => Task.FromResult<ZipCodeAddressDto?>(null),
        "00000000" => throw new MapsUnavailableException(Name, "fora do ar"),
        _ when zipCode.EndsWith("000", StringComparison.Ordinal) =>
            Task.FromResult<ZipCodeAddressDto?>(new ZipCodeAddressDto(zipCode, null, null, "João Pinheiro", "MG")),
        _ => Task.FromResult<ZipCodeAddressDto?>(new ZipCodeAddressDto(zipCode, "Rua das Flores", "Centro", "Uberlândia", "MG")),
    };
}
