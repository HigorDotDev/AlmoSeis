namespace Deliverei.Modules.Identity.Contracts;

public enum VerificationChannel
{
    Email,
    Whatsapp,
}

/// POST /auth/signup/verifications (06 §6.3, ADR-0062): valida os contatos, recusa repetidos e manda o primeiro código.
/// Campos ausentes chegam nulos só para o validator responder `422` no campo.
public sealed record StartSignupVerificationCommand(string? Email, string? PhoneNumber);

public sealed record ConfirmSignupCodeRequest(string? Code);

public sealed record ConfirmSignupCodeCommand(Guid VerificationId, string Code);

public sealed record ResendSignupCodeCommand(Guid VerificationId);

/// `NextStep` nulo: contatos prontos, o app segue para o estabelecimento. `Delivered` falso: o código não saiu (provedor fora
/// do ar) e o app oferece o reenvio. `ResendAvailableAt` nulo com `NextStep`: acabaram os reenvios.
public sealed record SignupVerificationDto(
    Guid VerificationId,
    VerificationChannel? NextStep,
    string? Destination,
    bool Delivered,
    DateTimeOffset? CodeExpiresAt,
    DateTimeOffset? ResendAvailableAt,
    DateTimeOffset ExpiresAt);
