using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Deliverei.Infrastructure.Email;
using Deliverei.Infrastructure.Persistence;
using Deliverei.Infrastructure.WhatsApp;
using Deliverei.Modules.Identity.Contracts;
using Deliverei.Modules.Identity.Domain;
using Deliverei.SharedKernel.Application;
using Deliverei.SharedKernel.Domain;
using Deliverei.SharedKernel.Errors;
using FluentValidation;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Deliverei.Modules.Identity.Application;

/// Seção `SignupVerification` (07 §7.11, ADR-0062).
public sealed class SignupVerificationOptions
{
    public const string Section = "SignupVerification";

    /// Código por e-mail no autocadastro. `false` só fora de Production, enquanto o ambiente não tem provedor de e-mail.
    public bool EmailEnabled { get; set; } = true;
}

internal sealed class SignupVerificationOptionsValidator(IHostEnvironment environment, IOptions<EmailOptions> email)
    : IValidateOptions<SignupVerificationOptions>
{
    public ValidateOptionsResult Validate(string? name, SignupVerificationOptions options)
    {
        if (environment.IsProduction() && !options.EmailEnabled)
        {
            return ValidateOptionsResult.Fail("SignupVerification:EmailEnabled false não é permitido em produção.");
        }

        return environment.IsStaging() && options.EmailEnabled && email.Value.Provider is EmailProvider.None or EmailProvider.Fake
            ? ValidateOptionsResult.Fail(
                "SignupVerification:EmailEnabled true com Email:Provider None/Fake: ninguém receberia o código do cadastro. Configure Smtp/Acs ou use false.")
            : ValidateOptionsResult.Success;
    }
}

/// Emite, guarda protegido, confere e envia os códigos do autocadastro.
internal sealed class SignupCodes(
    AppDbContext db,
    IDataProtectionProvider protection,
    IEmailSender email,
    IWhatsAppCodeSender whatsApp,
    IOptions<EmailOptions> emailOptions,
    IOptions<WhatsAppOptions> whatsAppOptions,
    IOptions<SignupVerificationOptions> options,
    IHostEnvironment environment,
    TimeProvider time,
    ILogger<SignupCodes> logger)
{
    public bool EmailRequired => options.Value.EmailEnabled;

    public bool PhoneRequired => whatsAppOptions.Value.Provider != WhatsAppProvider.None;

    private IDataProtector Protector => protection.CreateProtector("Deliverei.SignupCode.v1");

    /// Com trava de linha: tentativas simultâneas não burlam o limite.
    public Task<SignupVerification?> FindForUpdateAsync(Guid id, CancellationToken cancellationToken) =>
        db.Set<SignupVerification>()
            .FromSql($"SELECT * FROM signup_verifications WHERE id = {id} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);

    public bool Matches(SignupVerification verification, string protectedCode, string typed)
    {
        try
        {
            return CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(Protector.Unprotect(protectedCode)), Encoding.UTF8.GetBytes(Payload(verification, typed)));
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    /// Manda o código do próximo canal, se faltar algum. Falha do provedor não derruba o passo: volta `Delivered = false`.
    public async Task<SignupVerificationDto> SendNextAsync(SignupVerification verification, CancellationToken cancellationToken)
    {
        if (verification.NextChannel is not { } channel)
        {
            return Dto(verification, true);
        }

        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
        verification.IssueCode(Protector.Protect(Payload(verification, code)), time.GetUtcNow());
        try
        {
            if (channel == VerificationChannel.Email)
            {
                await email.SendAsync(verification.Email, $"{code} é o seu código do Deliverei",
                    $"Olá!\n\nPara confirmar seu e-mail e criar a conta no Deliverei, digite este código:\n\n{code}\n\nEle vale por 15 minutos. Não passe o código para ninguém.\n\nSe não foi você, ignore este e-mail.",
                    cancellationToken);
            }
            else
            {
                await whatsApp.SendCodeAsync(verification.PhoneNumber, code, cancellationToken);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Falha ao enviar o código do cadastro ({Channel}).", channel);
            return Dto(verification, false);
        }

        // Só em Development e só sem envio real: é o único jeito de concluir o cadastro sem provedor.
        var simulated = channel == VerificationChannel.Email
            ? emailOptions.Value.Provider is EmailProvider.None or EmailProvider.Fake
            : whatsAppOptions.Value.Provider == WhatsAppProvider.Fake;
        if (simulated && environment.IsDevelopment())
        {
            logger.LogWarning("Código do cadastro ({Channel}), só em desenvolvimento: {Code}", channel, code);
        }

        return Dto(verification, true);
    }

    private static SignupVerificationDto Dto(SignupVerification v, bool delivered) =>
        new(v.Id, v.NextChannel, v.NextChannel switch
        {
            VerificationChannel.Email => MaskEmail(v.Email),
            VerificationChannel.Whatsapp => $"({v.PhoneNumber[3..5]}) 9****-{v.PhoneNumber[^4..]}",
            _ => null,
        }, delivered, v.CodeExpiresAt, v.ResendAvailableAt, v.ExpiresAt);

    internal static string MaskEmail(string address)
    {
        var at = address.LastIndexOf('@');
        return $"{address[..Math.Min(2, at)]}***{address[at..]}";
    }

    /// O código fica preso à verificação e ao canal: um valor protegido não serve em outra linha.
    private static string Payload(SignupVerification v, string code) => $"{v.Id:N}|{v.NextChannel}|{code}";
}

internal sealed class StartSignupVerificationValidator : AbstractValidator<StartSignupVerificationCommand>
{
    public StartSignupVerificationValidator()
    {
        RuleFor(x => x.Email).Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Informe o e-mail.")
            .Must(IdentityRules.IsEmail).WithMessage("E-mail inválido.");
        RuleFor(x => x.PhoneNumber).Must(BrazilianMobile.IsValid).WithMessage(BrazilianMobile.Message);
    }
}

internal sealed class StartSignupVerificationHandler(AppDbContext db, SignupCodes codes, TimeProvider time)
    : ICommandHandler<StartSignupVerificationCommand, SignupVerificationDto>
{
    private const int MaxPerContactPerHour = 5;

    public async Task<SignupVerificationDto> HandleAsync(StartSignupVerificationCommand command, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var (email, phone) = (command.Email!, command.PhoneNumber!); // conferidos pelo validator
        await Credentials.EnsureContactsFreeAsync(db, email, phone, string.Empty, cancellationToken);

        // Contatos de cadastros abandonados não ficam guardados (ADR-0024).
        var old = now.AddDays(-1);
        await db.Set<SignupVerification>().Where(v => v.ExpiresAt < old).ExecuteDeleteAsync(cancellationToken);

        var normalized = User.NormalizeEmail(email);
        var since = now.AddHours(-1);
        if (await db.Set<SignupVerification>().CountAsync(
                v => v.CreatedAt > since && (v.NormalizedEmail == normalized || v.PhoneNumber == phone), cancellationToken) >= MaxPerContactPerHour)
        {
            throw new BusinessException(ErrorCodes.VerificationLimitReached);
        }

        var verification = SignupVerification.Start(email, phone, codes.EmailRequired, codes.PhoneRequired, now);
        db.Add(verification);
        return await codes.SendNextAsync(verification, cancellationToken);
    }
}

internal sealed class ConfirmSignupCodeValidator : AbstractValidator<ConfirmSignupCodeRequest>
{
    public ConfirmSignupCodeValidator() =>
        RuleFor(x => x.Code).Must(c => c is { Length: 6 } && c.All(char.IsAsciiDigit)).WithMessage("O código tem 6 números.");
}

/// A tentativa errada também grava (contador), por isso devolve AuthOutcome.
internal sealed class ConfirmSignupCodeHandler(SignupCodes codes, TimeProvider time)
    : ICommandHandler<ConfirmSignupCodeCommand, AuthOutcome<SignupVerificationDto>>
{
    public async Task<AuthOutcome<SignupVerificationDto>> HandleAsync(ConfirmSignupCodeCommand command, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var verification = await codes.FindForUpdateAsync(command.VerificationId, cancellationToken);
        if (verification is null || !verification.IsOpen(now) || verification.NextChannel is null)
        {
            return AuthOutcome<SignupVerificationDto>.Failure(ErrorCodes.SignupNotVerified.Code);
        }

        switch (verification.Check(stored => codes.Matches(verification, stored, command.Code), now))
        {
            case CodeCheck.Expired:
                return AuthOutcome<SignupVerificationDto>.Failure(ErrorCodes.VerificationCodeExpired.Code);
            case CodeCheck.Wrong:
                return AuthOutcome<SignupVerificationDto>.Failure(
                    ErrorCodes.VerificationCodeInvalid.Code,
                    new Dictionary<string, object?> { ["attemptsLeft"] = SignupVerification.MaxAttempts - verification.CodeAttempts });
            default:
                return AuthOutcome<SignupVerificationDto>.Success(await codes.SendNextAsync(verification, cancellationToken));
        }
    }
}

internal sealed class ResendSignupCodeHandler(SignupCodes codes, TimeProvider time) : ICommandHandler<ResendSignupCodeCommand, SignupVerificationDto>
{
    public async Task<SignupVerificationDto> HandleAsync(ResendSignupCodeCommand command, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var verification = await codes.FindForUpdateAsync(command.VerificationId, cancellationToken);
        if (verification is null || !verification.IsOpen(now) || verification.NextChannel is null)
        {
            throw new BusinessException(ErrorCodes.SignupNotVerified);
        }

        return verification.CanSend(now)
            ? await codes.SendNextAsync(verification, cancellationToken)
            : throw new BusinessException(ErrorCodes.VerificationLimitReached);
    }
}
