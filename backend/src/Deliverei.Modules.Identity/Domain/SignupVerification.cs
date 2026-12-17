using Deliverei.Modules.Identity.Contracts;

namespace Deliverei.Modules.Identity.Domain;

internal enum CodeCheck
{
    Confirmed,
    Wrong,
    Expired,
}

/// Contatos em confirmação antes do autocadastro (ADR-0062). Sem tenant: ele ainda não existe. Um código por vez, primeiro o
/// do e-mail e depois o do celular (a mensagem paga só sai para quem já confirmou o e-mail).
internal sealed class SignupVerification
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(1);
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan ResendInterval = TimeSpan.FromSeconds(60);
    public const int MaxAttempts = 5;
    public const int MaxSends = 5;

    private SignupVerification()
    {
    }

    public Guid Id { get; private set; }
    public string Email { get; private set; } = null!;
    public string NormalizedEmail { get; private set; } = null!;
    public string PhoneNumber { get; private set; } = null!;
    public bool EmailRequired { get; private set; }
    public bool PhoneRequired { get; private set; }
    public DateTimeOffset? EmailConfirmedAt { get; private set; }
    public DateTimeOffset? PhoneConfirmedAt { get; private set; }

    /// Código em vigor, protegido pelo Data Protection (nunca em claro no banco).
    public string? ProtectedCode { get; private set; }
    public DateTimeOffset? CodeExpiresAt { get; private set; }
    public int CodeAttempts { get; private set; }
    public int CodeSends { get; private set; }
    public DateTimeOffset? LastSentAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset? ConsumedAt { get; private set; }

    /// Contato que falta confirmar; `null` = pode criar a conta.
    public VerificationChannel? NextChannel =>
        EmailRequired && EmailConfirmedAt is null ? VerificationChannel.Email
        : PhoneRequired && PhoneConfirmedAt is null ? VerificationChannel.Whatsapp
        : null;

    public DateTimeOffset? ResendAvailableAt => CodeSends >= MaxSends ? null : LastSentAt + ResendInterval;

    /// O id é o segredo que liga os passos: aleatório, e não o UUIDv7 (previsível) das outras tabelas.
    public static SignupVerification Start(string email, string phoneNumber, bool emailRequired, bool phoneRequired, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        Email = email.Trim(),
        NormalizedEmail = User.NormalizeEmail(email)!,
        PhoneNumber = phoneNumber,
        EmailRequired = emailRequired,
        PhoneRequired = phoneRequired,
        CreatedAt = now,
        ExpiresAt = now + Lifetime,
    };

    public bool IsOpen(DateTimeOffset now) => ConsumedAt is null && ExpiresAt > now;

    public bool CanSend(DateTimeOffset now) => CodeSends < MaxSends && (LastSentAt is null || LastSentAt + ResendInterval <= now);

    /// Código novo substitui o anterior e zera as tentativas.
    public void IssueCode(string protectedCode, DateTimeOffset now)
    {
        ProtectedCode = protectedCode;
        CodeExpiresAt = now + CodeLifetime;
        CodeAttempts = 0;
        CodeSends++;
        LastSentAt = now;
    }

    public CodeCheck Check(Func<string, bool> matches, DateTimeOffset now)
    {
        if (ProtectedCode is null || CodeExpiresAt <= now || CodeAttempts >= MaxAttempts)
        {
            return CodeCheck.Expired;
        }

        if (!matches(ProtectedCode))
        {
            CodeAttempts++;
            return CodeCheck.Wrong;
        }

        if (NextChannel == VerificationChannel.Email)
        {
            EmailConfirmedAt = now;
        }
        else
        {
            PhoneConfirmedAt = now;
        }

        // O próximo canal começa do zero, sem esperar o intervalo de reenvio.
        ProtectedCode = null;
        CodeExpiresAt = null;
        CodeAttempts = 0;
        CodeSends = 0;
        LastSentAt = null;
        return CodeCheck.Confirmed;
    }

    /// Serve a esta conta: aberta, tudo confirmado e com os mesmos contatos que foram confirmados.
    public bool Covers(string email, string phoneNumber, DateTimeOffset now) =>
        IsOpen(now) && NextChannel is null && NormalizedEmail == User.NormalizeEmail(email) && PhoneNumber == phoneNumber;

    public void Consume(DateTimeOffset now) => ConsumedAt = now;
}
