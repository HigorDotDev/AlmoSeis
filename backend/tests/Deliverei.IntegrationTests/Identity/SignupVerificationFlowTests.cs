using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Deliverei.Infrastructure.Email;
using Deliverei.Infrastructure.WhatsApp;
using Deliverei.Modules.Identity.Application;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Shouldly;

namespace Deliverei.IntegrationTests.Identity;

/// Confirmação de e-mail e celular antes do autocadastro (ADR-0062, 06 §6.3).
[Collection(nameof(PostgresCollection))]
public sealed class SignupVerificationFlowTests(PostgresFixture db) : IDisposable
{
    private const string Url = "/api/v1/auth/signup/verifications";

    private readonly Outbox _outbox = new();
    private readonly List<ApiFactory> _factories = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ApiFactory Api(bool whatsApp = false)
    {
        var api = new ApiFactory(db, s =>
        {
            s.Configure<SignupVerificationOptions>(o => o.EmailEnabled = true);
            s.AddSingleton<IEmailSender>(_outbox);
            if (whatsApp)
            {
                s.Configure<WhatsAppOptions>(o => o.Provider = WhatsAppProvider.Fake);
                s.AddSingleton<IWhatsAppCodeSender>(_outbox);
            }
        });
        _factories.Add(api);
        return api;
    }

    [Fact]
    public async Task Email_code_is_required_and_marks_the_email_as_confirmed()
    {
        var api = Api();
        var client = api.CreateClient();
        var (email, phone) = NewContacts();

        // Sem verificação, a conta não nasce.
        (await Error(await SignUp(client, email, phone, null), HttpStatusCode.Conflict, api)).ShouldBe("SignupNotVerified");

        var started = await (await Start(client, email, phone)).ExpectAsync(HttpStatusCode.Created, api);
        started.GetProperty("nextStep").GetString().ShouldBe("EMAIL");
        started.GetProperty("delivered").GetBoolean().ShouldBeTrue();
        started.GetProperty("destination").GetString().ShouldBe($"{email[..2]}***@example.com");
        var id = started.GetProperty("verificationId").GetString()!;

        // Com o código ainda não digitado, também não.
        (await Error(await SignUp(client, email, phone, id), HttpStatusCode.Conflict, api)).ShouldBe("SignupNotVerified");

        var confirmed = await (await Confirm(client, id, _outbox.Emails[email])).ExpectAsync(HttpStatusCode.OK, api);
        confirmed.GetProperty("nextStep").ValueKind.ShouldBe(JsonValueKind.Null);

        // Só vale para os contatos confirmados.
        (await Error(await SignUp(client, "outro." + email, phone, id), HttpStatusCode.Conflict, api)).ShouldBe("SignupNotVerified");
        (await Error(await SignUp(client, email, ApiScenarios.RandomMobile(), id), HttpStatusCode.Conflict, api)).ShouldBe("SignupNotVerified");

        await (await SignUp(client, email, phone, id)).ExpectAsync(HttpStatusCode.Created, api);
        (await ScalarAsync("SELECT email_confirmed::text || phone_number_confirmed::text FROM users WHERE email = @p", email)).ShouldBe("truefalse");
    }

    [Fact]
    public async Task Whatsapp_code_goes_out_only_after_the_email_is_confirmed()
    {
        var api = Api(whatsApp: true);
        var client = api.CreateClient();
        var (email, phone) = NewContacts();
        var id = (await (await Start(client, email, phone)).ExpectAsync(HttpStatusCode.Created, api)).GetProperty("verificationId").GetString()!;
        _outbox.Phones.ShouldBeEmpty();

        var next = await (await Confirm(client, id, _outbox.Emails[email])).ExpectAsync(HttpStatusCode.OK, api);
        next.GetProperty("nextStep").GetString().ShouldBe("WHATSAPP");
        next.GetProperty("destination").GetString().ShouldBe($"(34) 9****-{phone[^4..]}");
        (await Error(await SignUp(client, email, phone, id), HttpStatusCode.Conflict, api)).ShouldBe("SignupNotVerified");

        await (await Confirm(client, id, _outbox.Phones[phone])).ExpectAsync(HttpStatusCode.OK, api);
        await (await SignUp(client, email, phone, id)).ExpectAsync(HttpStatusCode.Created, api);
        (await ScalarAsync("SELECT email_confirmed::text || phone_number_confirmed::text FROM users WHERE email = @p", email)).ShouldBe("truetrue");
    }

    [Fact]
    public async Task Taken_email_and_phone_are_both_reported_on_the_first_step()
    {
        var api = Api();
        var client = api.CreateClient();
        var (email, phone) = NewContacts();
        var id = (await (await Start(client, email, phone)).ExpectAsync(HttpStatusCode.Created, api)).GetProperty("verificationId").GetString()!;
        await (await Confirm(client, id, _outbox.Emails[email])).ExpectAsync(HttpStatusCode.OK, api);
        await (await SignUp(client, email, phone, id)).ExpectAsync(HttpStatusCode.Created, api);

        var both = await (await Start(client, email.ToUpperInvariant(), phone)).ExpectAsync(HttpStatusCode.Conflict, api);
        both.GetProperty("errorCode").GetString().ShouldBe("EmailAlreadyRegistered");
        both.GetProperty("errors").TryGetProperty("email", out _).ShouldBeTrue();
        both.GetProperty("errors").TryGetProperty("phoneNumber", out _).ShouldBeTrue();

        var onlyPhone = await (await Start(client, NewContacts().Email, phone)).ExpectAsync(HttpStatusCode.Conflict, api);
        onlyPhone.GetProperty("errorCode").GetString().ShouldBe("PhoneAlreadyRegistered");
        onlyPhone.GetProperty("errors").TryGetProperty("email", out _).ShouldBeFalse();
    }

    [Theory]
    [InlineData("", "+5534999991234", "email")]
    [InlineData("ana@", "+5534999991234", "email")]
    [InlineData("ana@example", "+5534999991234", "email")]
    [InlineData("ana@example.com", "+5500000000000", "phoneNumber")]
    [InlineData("ana@example.com", "", "phoneNumber")]
    [InlineData("ana@example.com", null, "phoneNumber")]
    public async Task Invalid_contacts_are_refused(string email, string? phone, string field)
    {
        var api = Api();
        var problem = await (await Start(api.CreateClient(), email, phone)).ExpectAsync(HttpStatusCode.UnprocessableEntity, api);
        problem.GetProperty("errors").TryGetProperty(field, out _).ShouldBeTrue(problem.ToString());
    }

    [Fact]
    public async Task Wrong_codes_run_out_and_a_new_code_replaces_the_old_one()
    {
        var api = Api();
        var client = api.CreateClient();
        var (email, phone) = NewContacts();
        var id = (await (await Start(client, email, phone)).ExpectAsync(HttpStatusCode.Created, api)).GetProperty("verificationId").GetString()!;
        var first = _outbox.Emails[email];
        var wrong = first == "000000" ? "111111" : "000000";

        for (var left = 4; left >= 0; left--)
        {
            var problem = await (await Confirm(client, id, wrong)).ExpectAsync(HttpStatusCode.UnprocessableEntity, api);
            problem.GetProperty("errorCode").GetString().ShouldBe("VerificationCodeInvalid");
            problem.GetProperty("attemptsLeft").GetInt32().ShouldBe(left);
        }

        // Esgotou: nem o certo vale.
        (await Error(await Confirm(client, id, first), HttpStatusCode.Gone, api)).ShouldBe("VerificationCodeExpired");

        // Reenvio só depois do intervalo.
        (await Error(await Resend(client, id), HttpStatusCode.TooManyRequests, api)).ShouldBe("VerificationLimitReached");
        await ExecuteAsync("UPDATE signup_verifications SET last_sent_at = now() - interval '2 minutes' WHERE id = @p::uuid", id);
        await (await Resend(client, id)).ExpectAsync(HttpStatusCode.OK, api);
        await (await Confirm(client, id, _outbox.Emails[email])).ExpectAsync(HttpStatusCode.OK, api);
    }

    [Fact]
    public async Task Expired_code_and_expired_verification_are_refused()
    {
        var api = Api();
        var client = api.CreateClient();
        var (email, phone) = NewContacts();
        var id = (await (await Start(client, email, phone)).ExpectAsync(HttpStatusCode.Created, api)).GetProperty("verificationId").GetString()!;

        await ExecuteAsync("UPDATE signup_verifications SET code_expires_at = now() - interval '1 minute' WHERE id = @p::uuid", id);
        (await Error(await Confirm(client, id, _outbox.Emails[email]), HttpStatusCode.Gone, api)).ShouldBe("VerificationCodeExpired");

        await ExecuteAsync("UPDATE signup_verifications SET expires_at = now() - interval '1 minute' WHERE id = @p::uuid", id);
        (await Error(await Confirm(client, id, _outbox.Emails[email]), HttpStatusCode.Conflict, api)).ShouldBe("SignupNotVerified");
        (await Error(await Resend(client, Guid.NewGuid().ToString()), HttpStatusCode.Conflict, api)).ShouldBe("SignupNotVerified");
    }

    [Fact]
    public async Task Same_contact_has_an_hourly_limit_and_the_code_is_never_stored_in_clear()
    {
        var api = Api();
        var client = api.CreateClient();
        var (email, phone) = NewContacts();
        for (var i = 0; i < 5; i++)
        {
            await (await Start(client, email, phone)).ExpectAsync(HttpStatusCode.Created, api);
        }

        (await Error(await Start(client, email, phone), HttpStatusCode.TooManyRequests, api)).ShouldBe("VerificationLimitReached");
        (await ScalarAsync("SELECT string_agg(protected_code, ' ') FROM signup_verifications WHERE email = @p", email))
            .ShouldNotContain(_outbox.Emails[email]);
    }

    [Fact]
    public async Task Provider_failure_keeps_the_step_open_for_a_resend()
    {
        var api = Api();
        var client = api.CreateClient();
        var (email, phone) = NewContacts();
        _outbox.Failing = true;
        var started = await (await Start(client, email, phone)).ExpectAsync(HttpStatusCode.Created, api);
        started.GetProperty("delivered").GetBoolean().ShouldBeFalse();
        started.GetProperty("nextStep").GetString().ShouldBe("EMAIL");
    }

    private static (string Email, string Phone) NewContacts() => ($"dono.{Guid.NewGuid():N}@example.com", ApiScenarios.RandomMobile());

    private static Task<HttpResponseMessage> Start(HttpClient client, string email, string? phone) =>
        client.PostAsJsonAsync(Url, new { email, phoneNumber = phone }, Ct);

    private static Task<HttpResponseMessage> Confirm(HttpClient client, string id, string code) =>
        client.PostAsJsonAsync($"{Url}/{id}/confirm", new { code }, Ct);

    private static Task<HttpResponseMessage> Resend(HttpClient client, string id) => client.PostAsync($"{Url}/{id}/resend", null, Ct);

    private static Task<HttpResponseMessage> SignUp(HttpClient client, string email, string phone, string? verificationId)
    {
        var body = JsonSerializer.SerializeToNode(ApiScenarios.SignUpBody(email: email, phone: phone), ApiFactory.Json)!.AsObject();
        body["verificationId"] = verificationId;
        return client.PostAsJsonAsync("/api/v1/auth/signup", body, Ct);
    }

    private static async Task<string> Error(HttpResponseMessage response, HttpStatusCode status, ApiFactory api) =>
        (await response.ExpectAsync(status, api)).GetProperty("errorCode").GetString()!;

    private async Task<string> ScalarAsync(string sql, string p)
    {
        await using var connection = new NpgsqlConnection(db.SuperuserConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("p", p);
        return (string)(await command.ExecuteScalarAsync(Ct))!;
    }

    private async Task ExecuteAsync(string sql, string p)
    {
        await using var connection = new NpgsqlConnection(db.SuperuserConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("p", p);
        (await command.ExecuteNonQueryAsync(Ct)).ShouldBe(1);
    }

    public void Dispose() => _factories.ForEach(f => f.Dispose());

    private sealed class Outbox : IEmailSender, IWhatsAppCodeSender
    {
        public bool Failing { get; set; }

        public ConcurrentDictionary<string, string> Emails { get; } = new();

        public ConcurrentDictionary<string, string> Phones { get; } = new();

        public Task SendAsync(string to, string subject, string body, CancellationToken cancellationToken)
        {
            if (Failing)
            {
                throw new EmailDeliveryException("fora do ar");
            }

            Emails[to] = Regex.Match(body, "[0-9]{6}").Value;
            return Task.CompletedTask;
        }

        public Task SendCodeAsync(string phoneNumber, string code, CancellationToken cancellationToken)
        {
            Phones[phoneNumber] = code;
            return Task.CompletedTask;
        }
    }
}
