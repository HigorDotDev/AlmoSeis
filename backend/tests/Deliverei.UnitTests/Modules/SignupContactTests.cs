using System.Net;
using System.Text.Json;
using Deliverei.Infrastructure.Email;
using Deliverei.Infrastructure.WhatsApp;
using Deliverei.Modules.Identity.Application;
using Deliverei.SharedKernel.Domain;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NSubstitute;
using Shouldly;

namespace Deliverei.UnitTests.Modules;

/// Contatos do autocadastro (ADR-0062).
public sealed class SignupContactTests
{
    [Theory]
    [InlineData("+5534999991234")]
    [InlineData("+5511912345678")]
    [InlineData("+5599981112222")]
    public void Real_mobiles_pass(string phone) => BrazilianMobile.IsValid(phone).ShouldBeTrue();

    [Theory]
    [InlineData("+5500000000000")] // o exemplo do usuário
    [InlineData("+5500999991234")]
    [InlineData("+5520999991234")] // DDD que não existe
    [InlineData("+5534999999999")] // tudo igual
    [InlineData("+553432221111")] // fixo
    [InlineData("+5534899991234")]
    [InlineData("+14155550100")]
    [InlineData("34999991234")]
    [InlineData("+55349999912a4")]
    [InlineData("")]
    [InlineData(null)]
    public void Fake_numbers_are_refused(string? phone) => BrazilianMobile.IsValid(phone).ShouldBeFalse();

    [Theory]
    [InlineData("ana@example.com", true)]
    [InlineData("ana.souza+loja@mail.example.com.br", true)]
    [InlineData("ana@example", false)]
    [InlineData("ana@@example.com", false)]
    [InlineData("ana@example..com", false)]
    [InlineData("ana souza@example.com", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Email_needs_a_real_domain(string? email, bool valid) => IdentityRules.IsEmail(email).ShouldBe(valid);

    [Theory]
    [InlineData("Production", EmailProvider.Smtp, true, true)]
    [InlineData("Production", EmailProvider.Smtp, false, false)]
    [InlineData("Staging", EmailProvider.None, true, false)]
    [InlineData("Staging", EmailProvider.None, false, true)]
    [InlineData("Staging", EmailProvider.Smtp, true, true)]
    [InlineData("Development", EmailProvider.None, true, true)]
    public void Environment_cannot_require_a_code_nobody_receives(string environment, EmailProvider provider, bool enabled, bool ok)
    {
        var host = Substitute.For<IHostEnvironment>();
        host.EnvironmentName.Returns(environment);
        new SignupVerificationOptionsValidator(host, Options.Create(new EmailOptions { Provider = provider }))
            .Validate(null, new SignupVerificationOptions { EmailEnabled = enabled }).Succeeded.ShouldBe(ok);
    }

    [Fact]
    public async Task Cloud_sender_posts_the_authentication_template()
    {
        var handler = new Capture(HttpStatusCode.OK);
        await Sender(handler).SendCodeAsync("+5534999991234", "012345", TestContext.Current.CancellationToken);

        handler.Url.ShouldBe("https://graph.facebook.com/v24.0/998877/messages");
        handler.Authorization.ShouldBe("Bearer token-de-teste");
        var body = JsonDocument.Parse(handler.Body!).RootElement;
        body.GetProperty("to").GetString().ShouldBe("5534999991234");
        var template = body.GetProperty("template");
        template.GetProperty("name").GetString().ShouldBe("codigo_cadastro");
        template.GetProperty("language").GetProperty("code").GetString().ShouldBe("pt_BR");
        template.GetProperty("components").EnumerateArray()
            .ShouldAllBe(c => c.GetProperty("parameters")[0].GetProperty("text").GetString() == "012345");
    }

    [Fact]
    public async Task Cloud_sender_failure_does_not_leak_the_phone()
    {
        var error = await Should.ThrowAsync<WhatsAppDeliveryException>(() =>
            Sender(new Capture(HttpStatusCode.BadRequest)).SendCodeAsync("+5534999991234", "012345", TestContext.Current.CancellationToken));
        error.Message.ShouldContain("400");
        error.ToString().ShouldNotContain("99999");
        error.ToString().ShouldNotContain("012345");
    }

    private static CloudWhatsAppCodeSender Sender(HttpMessageHandler handler) => new(new HttpClient(handler), Options.Create(new WhatsAppOptions
    {
        Provider = WhatsAppProvider.Cloud,
        Cloud = new WhatsAppCloudOptions { PhoneNumberId = "998877", AccessToken = "token-de-teste", TemplateName = "codigo_cadastro" },
    }));

    private sealed class Capture(HttpStatusCode status) : HttpMessageHandler
    {
        public string? Url { get; private set; }

        public string? Authorization { get; private set; }

        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Url = request.RequestUri!.ToString();
            Authorization = request.Headers.Authorization!.ToString();
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(status) { Content = new StringContent("{\"error\":{\"message\":\"5534999991234\"}}") };
        }
    }
}
