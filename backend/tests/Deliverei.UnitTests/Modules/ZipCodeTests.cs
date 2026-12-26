using System.Net;
using System.Text;
using Deliverei.Modules.Storefront.Application;
using Deliverei.Modules.Storefront.Contracts;
using Deliverei.Modules.Storefront.Infrastructure.Maps;
using Deliverei.SharedKernel.Domain;
using Deliverei.SharedKernel.Errors;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace Deliverei.UnitTests.Modules;

/// ADR-0066: respostas do ViaCEP e da BrasilAPI, reserva entre os dois e cache.
public sealed class ZipCodeTests
{
    private const string ViaCepFound =
        """{"cep":"38400-100","logradouro":"Avenida Afonso Pena","complemento":"de 1 a 999","bairro":"Centro","localidade":"Uberlândia","uf":"MG"}""";

    private static readonly IOptions<ZipCodeOptions> Settings = Options.Create(new ZipCodeOptions());

    private int _calls;

    [Theory]
    [InlineData("38400-100", true)]
    [InlineData("38400100", true)]
    [InlineData("3840010", false)]
    [InlineData("38.400-100", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Formato(string? value, bool valid) => ZipCode.IsValid(value).ShouldBe(valid);

    [Fact]
    public async Task ViaCep_preenche_o_endereco_e_a_segunda_consulta_sai_do_cache()
    {
        var directory = Directory(viaCep: (HttpStatusCode.OK, ViaCepFound), brasilApi: null);
        var address = await directory.FindAsync("38400100", TestContext.Current.CancellationToken);
        address.ShouldBe(new ZipCodeAddressDto("38400100", "Avenida Afonso Pena", "Centro", "Uberlândia", "MG"));
        await directory.FindAsync("38400100", TestContext.Current.CancellationToken);
        _calls.ShouldBe(1);
    }

    [Fact]
    public async Task Cep_unico_da_cidade_vem_sem_rua_nem_bairro()
    {
        const string body = """{"cep":"38770-000","logradouro":"","bairro":"","localidade":"João Pinheiro","uf":"MG"}""";
        (await Directory((HttpStatusCode.OK, body), null).FindAsync("38770000", TestContext.Current.CancellationToken))
            .ShouldBe(new ZipCodeAddressDto("38770000", null, null, "João Pinheiro", "MG"));
    }

    [Fact]
    public async Task Com_o_ViaCep_fora_do_ar_a_BrasilApi_responde()
    {
        const string body = """{"cep":"38400100","state":"MG","city":"Uberlândia","neighborhood":"Centro","street":"Avenida Afonso Pena"}""";
        (await Directory((HttpStatusCode.BadGateway, ""), (HttpStatusCode.OK, body)).FindAsync("38400100", TestContext.Current.CancellationToken))
            .Street.ShouldBe("Avenida Afonso Pena");
    }

    [Fact]
    public async Task Nao_existe_no_ViaCep_encerra_a_busca_e_sem_resposta_nenhuma_fica_indisponivel()
    {
        const string missing = """{"erro":"true"}""";
        // A BrasilAPI responde 200 com um endereço qualquer para 99999999: não é consultada.
        const string bogus = """{"cep":"99999999","state":"PR","city":"Sarandi","neighborhood":"x","street":"y"}""";
        (await Error((HttpStatusCode.OK, missing), (HttpStatusCode.OK, bogus))).ShouldBe(ErrorCodes.ZipCodeNotFound);
        (await Error(null, (HttpStatusCode.NotFound, "{}"))).ShouldBe(ErrorCodes.ZipCodeNotFound);
        (await Error(null, null)).ShouldBe(ErrorCodes.ZipCodeUnavailable);
    }

    private async Task<ErrorCode> Error((HttpStatusCode, string)? viaCep, (HttpStatusCode, string)? brasilApi) =>
        (await Should.ThrowAsync<BusinessException>(() => Directory(viaCep, brasilApi).FindAsync("99999999", TestContext.Current.CancellationToken))).ErrorCode;

    /// Resposta nula = sem conexão.
    private ZipCodeDirectory Directory((HttpStatusCode Status, string Body)? viaCep, (HttpStatusCode Status, string Body)? brasilApi)
    {
        var http = new HttpClient(new StubHandler(uri =>
        {
            _calls++;
            var reply = uri.Host == "viacep.com.br" ? viaCep : brasilApi;
            return reply is { } r
                ? new HttpResponseMessage(r.Status) { Content = new StringContent(r.Body, Encoding.UTF8, "application/json") }
                : throw new HttpRequestException("sem conexão");
        }));
        return new ZipCodeDirectory(
            [new ViaCepProvider(http, Settings), new BrasilApiProvider(http, Settings)], new MemoryCache(new MemoryCacheOptions()),
            NullLogger<ZipCodeDirectory>.Instance);
    }

    private sealed class StubHandler(Func<Uri, HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(reply(request.RequestUri!));
    }
}
