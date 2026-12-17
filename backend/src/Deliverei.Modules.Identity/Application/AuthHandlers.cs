using Deliverei.Infrastructure.Audit;
using Deliverei.Infrastructure.Persistence;
using Deliverei.Infrastructure.Persistence.Entities;
using Deliverei.Infrastructure.Security;
using Deliverei.Infrastructure.Tenancy;
using Deliverei.Modules.Billing.Contracts;
using Deliverei.Modules.Identity.Contracts;
using Deliverei.Modules.Identity.Domain;
using Deliverei.SharedKernel.Application;
using Deliverei.SharedKernel.Domain;
using Deliverei.SharedKernel.Errors;
using Deliverei.SharedKernel.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Deliverei.Modules.Identity.Application;

/// POST /auth/signup (ADR-0018): usuário (novo ou existente), estabelecimento, teste grátis e vínculo OWNER.
internal sealed class SignUpHandler(
    AppDbContext db,
    ITenantContext tenant,
    ITenantSession session,
    IPasswordHasher<User> passwords,
    IBillingPort billing,
    IAuditWriter audit,
    AuthSessionIssuer sessions,
    IEnumerable<ITenantCreatedListener> listeners,
    SignupCodes codes,
    IIdGenerator ids,
    TimeProvider time) : ICommandHandler<SignUpCommand, AuthResultDto>
{
    public async Task<AuthResultDto> HandleAsync(SignUpCommand command, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var user = command.ExistingAccount is { } existing
            ? await Credentials.VerifyAsync(db, passwords, existing.Login, existing.Password, now, cancellationToken)
                ?? throw new BusinessException(ErrorCodes.InvalidCredentials)
            : await CreateVerifiedUserAsync(command, now, cancellationToken);

        // O tenant nasce aqui: a sessão do banco passa a usá-lo antes de qualquer INSERT com RLS.
        var tenantId = ids.New();
        tenant.InitializeForTenant(tenantId, user.Id);
        await session.ApplyAsync(cancellationToken);

        // Comportamento e rótulos (ADR-0054 itens 3 e 9) entram com o tenant: o `Me` da resposta já os lê do banco.
        var input = command.Tenant with { DocumentNumber = BrazilianDocument.Normalize(command.Tenant.DocumentNumber) };
        var newTenant = Tenant.Create(
            tenantId, input.Name, input.DocumentType, input.DocumentNumber, input.City, input.State,
            input.TimeZone ?? "America/Sao_Paulo", command.AcceptedTermsVersion, user.Id,
            input.Behavior!.Value, input.Labels!, now);
        db.Add(newTenant);
        await db.SaveChangesAsync(cancellationToken); // usuário e tenant antes das tabelas que os referenciam

        db.Add(new TenantSyncCounter { TenantId = tenantId });
        db.Add(TenantSettings.CreateDefault(tenantId));
        var owner = TenantEmployee.Create(ids.New(), tenantId, user.Id, FirstName(user.FullName), [Role.Owner], now);
        db.Add(owner);

        await billing.StartTrialAsync(tenantId, ClaimSources(input, user), cancellationToken);
        foreach (var listener in listeners)
        {
            await listener.OnTenantCreatedAsync(new NewTenantInfo(tenantId, newTenant.Name, newTenant.City, now), cancellationToken);
        }

        audit.Add("TenantSignedUp", "TENANT", tenantId, after: new
        {
            tenantId,
            input.Name,
            termsVersion = command.AcceptedTermsVersion,
            behaviors = newTenant.EffectiveBehaviors.Select(ModuleNames.ToApiName).ToList(),
            labels = newTenant.EffectiveLabels.Select(EstablishmentLabels.ToApiName).ToList(),
        });
        return await sessions.IssueAsync(user, owner, command.InstallationId, null, null, cancellationToken);
    }

    /// ADR-0062: a conta nova só nasce com os contatos confirmados, e com os mesmos que foram confirmados.
    private async Task<User> CreateVerifiedUserAsync(SignUpCommand command, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var account = command.NewAccount!;
        var verification = command.VerificationId is { } id ? await codes.FindForUpdateAsync(id, cancellationToken) : null;
        var covered = verification?.Covers(account.Email!, account.PhoneNumber!, now) == true;
        if (!covered && (codes.EmailRequired || codes.PhoneRequired))
        {
            throw new BusinessException(ErrorCodes.SignupNotVerified);
        }

        var user = await Credentials.CreateUserAsync(db, passwords, ids, account, now, cancellationToken);
        if (covered)
        {
            user.ConfirmContacts(verification!.EmailConfirmedAt is not null, verification.PhoneConfirmedAt is not null);
            verification.Consume(now);
        }

        return user;
    }

    private static string[] ClaimSources(TenantInput tenantInput, User user) =>
        user.PhoneNumber is null
            ? [$"doc:{tenantInput.DocumentNumber}"]
            : [$"doc:{tenantInput.DocumentNumber}", $"phone:{user.PhoneNumber}"];

    private static string FirstName(string fullName) => fullName.Trim().Split(' ', 2)[0];
}

/// POST /auth/login. Falhas também gravam (contador de tentativas), por isso devolvem AuthOutcome.
internal sealed class LoginHandler(
    AppDbContext db,
    ITenantContext tenant,
    ITenantSession session,
    IPasswordHasher<User> passwords,
    AuthSessionIssuer sessions,
    TimeProvider time) : ICommandHandler<LoginCommand, AuthOutcome<AuthResultDto>>
{
    public async Task<AuthOutcome<AuthResultDto>> HandleAsync(LoginCommand command, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var user = await Credentials.FindByLoginAsync(db, command.Login, cancellationToken);
        if (user is null)
        {
            return AuthOutcome<AuthResultDto>.Failure(ErrorCodes.InvalidCredentials.Code);
        }

        if (user.IsLockedOut(now))
        {
            return Locked(user);
        }

        if (passwords.VerifyHashedPassword(user, user.PasswordHash, command.Password) == PasswordVerificationResult.Failed)
        {
            user.RegisterFailedLogin(now);
            return user.IsLockedOut(now) ? Locked(user) : AuthOutcome<AuthResultDto>.Failure(ErrorCodes.InvalidCredentials.Code);
        }

        user.RegisterSuccessfulLogin();

        tenant.InitializeUserOnly(user.Id);
        await session.ApplyAsync(cancellationToken);

        var memberships = await sessions.ListMembershipsAsync(user.Id, cancellationToken);
        if (memberships.Count == 0)
        {
            return AuthOutcome<AuthResultDto>.Failure(ErrorCodes.NoActiveMembership.Code);
        }

        var chosen = memberships.FirstOrDefault(m => m.TenantId == command.PreferredTenantId) ?? memberships[0];
        tenant.InitializeForTenant(chosen.TenantId, user.Id);
        await session.ApplyAsync(cancellationToken);

        var employee = (await sessions.FindActiveEmployeeAsync(user.Id, chosen.TenantId, cancellationToken))!;
        return AuthOutcome<AuthResultDto>.Success(
            await sessions.IssueAsync(user, employee, command.InstallationId, null, null, cancellationToken));
    }

    private static AuthOutcome<AuthResultDto> Locked(User user) =>
        AuthOutcome<AuthResultDto>.Failure(
            ErrorCodes.InvalidCredentials.Code,
            new Dictionary<string, object?> { ["lockedUntil"] = user.LockoutEnd });
}

/// POST /auth/refresh: rotação; reuso de token já trocado revoga a família inteira (ADR-0027).
internal sealed class RefreshTokenHandler(
    AppDbContext db,
    ITenantContext tenant,
    ITenantSession session,
    ISecretHasher hasher,
    AuthSessionIssuer sessions,
    TimeProvider time) : ICommandHandler<RefreshTokenCommand, AuthOutcome<TokensDto>>
{
    public async Task<AuthOutcome<TokensDto>> HandleAsync(RefreshTokenCommand command, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(command.RefreshToken))
        {
            return Invalid();
        }

        var now = time.GetUtcNow();
        var hash = hasher.Hash(command.RefreshToken);
        var current = await db.Set<RefreshToken>().SingleOrDefaultAsync(t => t.TokenHash == hash, cancellationToken);
        if (current is null)
        {
            return Invalid();
        }

        if (current.RevokedAt is not null)
        {
            await RevokeFamilyAsync(current.FamilyId, now, cancellationToken);
            return Invalid();
        }

        if (!current.IsUsable(now) || current.InstallationId != command.InstallationId)
        {
            return Invalid();
        }

        tenant.InitializeForTenant(current.TenantId, current.UserId);
        await session.ApplyAsync(cancellationToken);

        var user = await db.Set<User>().SingleAsync(u => u.Id == current.UserId, cancellationToken);
        var employee = await db.Set<TenantEmployee>().Include(e => e.Roles)
            .SingleOrDefaultAsync(e => e.Id == current.TenantEmployeeId, cancellationToken);
        if (employee is null || !employee.IsActive)
        {
            await RevokeFamilyAsync(current.FamilyId, now, cancellationToken);
            return Invalid();
        }

        var tokens = sessions.IssueTokens(user, employee, current.InstallationId, current.SharedDeviceId, current.FamilyId, out var next);
        current.Revoke(now, next.Id);
        return AuthOutcome<TokensDto>.Success(tokens);
    }

    private Task RevokeFamilyAsync(Guid familyId, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.Set<RefreshToken>()
            .Where(t => t.FamilyId == familyId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), cancellationToken);

    private static AuthOutcome<TokensDto> Invalid() => AuthOutcome<TokensDto>.Failure(ErrorCodes.InvalidRefreshToken.Code);
}

/// POST /auth/logout: revoga o refresh informado (idempotente). Fora do aparelho compartilhado, a instalação sai do
/// estabelecimento do refresh: o registro de push é apagado (ADR-0049 item 4). No aparelho compartilhado, o logout (que
/// também é o do tempo ocioso) mantém o registro: vale o último funcionário que entrou por PIN (item 5).
internal sealed class LogoutHandler(
    AppDbContext db,
    ITenantContext tenant,
    ITenantSession session,
    ISecretHasher hasher,
    IEnumerable<IDeviceAccessListener> listeners,
    TimeProvider time) : ICommandHandler<LogoutCommand, bool>
{
    public async Task<bool> HandleAsync(LogoutCommand command, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(command.RefreshToken))
        {
            return true; // web sem cookie: nada a revogar
        }

        var hash = hasher.Hash(command.RefreshToken);
        var token = await db.Set<RefreshToken>().SingleOrDefaultAsync(t => t.TokenHash == hash, cancellationToken);
        if (token is null)
        {
            return true;
        }

        token.Revoke(time.GetUtcNow());
        if (token.SharedDeviceId is not null)
        {
            return true;
        }

        // Rota anônima: sem access token válido, a sessão do banco passa a ser a do refresh (RLS do registro de push).
        if (tenant.TenantId is null)
        {
            tenant.InitializeForTenant(token.TenantId, token.UserId);
            await session.ApplyAsync(cancellationToken);
        }

        if (tenant.TenantId == token.TenantId)
        {
            foreach (var listener in listeners)
            {
                await listener.OnInstallationSignedOutAsync(token.InstallationId, cancellationToken);
            }
        }

        return true;
    }
}

/// POST /auth/switch-tenant: novos tokens para outro vínculo ativo do usuário. A sessão anterior desta instalação sai:
/// os refresh tokens do usuário nesta instalação são revogados antes de emitir o novo (o app guarda uma sessão por
/// instalação, e o refresh antigo ficaria válido 30 dias sem dono).
internal sealed class SwitchTenantHandler(
    AppDbContext db,
    ITenantContext tenant,
    ITenantSession session,
    AuthSessionIssuer sessions,
    IEnumerable<IDeviceAccessListener> listeners,
    TimeProvider time) : ICommandHandler<SwitchTenantCommand, AuthResultDto>
{
    public async Task<AuthResultDto> HandleAsync(SwitchTenantCommand command, CancellationToken cancellationToken)
    {
        var userId = tenant.UserId ?? throw new BusinessException(ErrorCodes.Unauthenticated);
        var installationId = tenant.InstallationId ?? throw new BusinessException(ErrorCodes.Unauthenticated);

        var employee = await sessions.FindActiveEmployeeAsync(userId, command.TenantId, cancellationToken)
            ?? throw new NotFoundException("Estabelecimento", command.TenantId);

        var now = time.GetUtcNow();
        await db.Set<RefreshToken>()
            .Where(t => t.UserId == userId && t.InstallationId == installationId && t.RevokedAt == null)
            .ExecuteUpdateAsync(u => u.SetProperty(t => t.RevokedAt, now), cancellationToken);

        // Ainda na sessão do estabelecimento anterior: o push dele para de chegar nesta instalação (ADR-0049 item 4).
        foreach (var listener in listeners)
        {
            await listener.OnInstallationSignedOutAsync(installationId, cancellationToken);
        }

        tenant.SwitchTenant(command.TenantId, employee.Id);
        await session.ApplyAsync(cancellationToken);

        var user = await db.Set<User>().SingleAsync(u => u.Id == userId, cancellationToken);
        return await sessions.IssueAsync(user, employee, installationId, null, null, cancellationToken);
    }
}

/// POST /auth/admin/login (ADR-0043): só administradores de plataforma; token sem tenant e sem refresh.
/// Não revela se o usuário existe ou se é admin: tudo é InvalidCredentials. Senha errada conta no bloqueio.
internal sealed class AdminLoginHandler(AppDbContext db, IPasswordHasher<User> passwords, IJwtTokenIssuer jwt, TimeProvider time)
    : ICommandHandler<AdminLoginCommand, AuthOutcome<AdminSessionDto>>
{
    public async Task<AuthOutcome<AdminSessionDto>> HandleAsync(AdminLoginCommand command, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var user = await Credentials.FindByLoginAsync(db, command.Login, cancellationToken);
        if (user is null)
        {
            return AuthOutcome<AdminSessionDto>.Failure(ErrorCodes.InvalidCredentials.Code);
        }

        if (user.IsLockedOut(now))
        {
            return Locked(user);
        }

        if (passwords.VerifyHashedPassword(user, user.PasswordHash, command.Password) == PasswordVerificationResult.Failed)
        {
            user.RegisterFailedLogin(now);
            return user.IsLockedOut(now) ? Locked(user) : AuthOutcome<AdminSessionDto>.Failure(ErrorCodes.InvalidCredentials.Code);
        }

        if (!user.IsPlatformAdmin)
        {
            return AuthOutcome<AdminSessionDto>.Failure(ErrorCodes.InvalidCredentials.Code);
        }

        user.RegisterSuccessfulLogin();
        var token = jwt.Issue(new AccessTokenRequest(user.Id, null, null, null, null, null, IsPlatformAdmin: true, UserSecurityStamp: user.SecurityStamp));
        return AuthOutcome<AdminSessionDto>.Success(new AdminSessionDto(token.Token, token.ExpiresAt, new AdminUserDto(user.Id, user.FullName, user.Email)));
    }

    private static AuthOutcome<AdminSessionDto> Locked(User user) =>
        AuthOutcome<AdminSessionDto>.Failure(ErrorCodes.InvalidCredentials.Code, new Dictionary<string, object?> { ["lockedUntil"] = user.LockoutEnd });
}

internal static class Credentials
{
    public static async Task<User> CreateUserAsync(
        AppDbContext db, IPasswordHasher<User> passwords, IIdGenerator ids, NewAccountInput account, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await EnsureContactsFreeAsync(db, account.Email, account.PhoneNumber, "newAccount.", cancellationToken);

        var user = User.Create(ids.New(), account.FullName, account.Email, account.PhoneNumber, now);
        user.SetPasswordHash(passwords.HashPassword(user, account.Password));
        db.Add(user);
        return user;
    }

    /// Confere os dois contatos antes de responder: `errors` traz um ou os dois, e o `errorCode` é o do e-mail se ambos
    /// já tiverem conta.
    public static async Task EnsureContactsFreeAsync(
        AppDbContext db, string? email, string? phoneNumber, string fieldPrefix, CancellationToken cancellationToken)
    {
        var normalizedEmail = User.NormalizeEmail(email);
        var emailTaken = normalizedEmail is not null && await db.Set<User>().AnyAsync(u => u.NormalizedEmail == normalizedEmail, cancellationToken);
        var phoneTaken = phoneNumber is not null && await db.Set<User>().AnyAsync(u => u.PhoneNumber == phoneNumber, cancellationToken);
        if (!emailTaken && !phoneTaken)
        {
            return;
        }

        var errors = new Dictionary<string, string[]>();
        if (emailTaken)
        {
            errors[$"{fieldPrefix}email"] = [ErrorCodes.EmailAlreadyRegistered.Title];
        }

        if (phoneTaken)
        {
            errors[$"{fieldPrefix}phoneNumber"] = [ErrorCodes.PhoneAlreadyRegistered.Title];
        }

        throw new BusinessException(
            emailTaken ? ErrorCodes.EmailAlreadyRegistered : ErrorCodes.PhoneAlreadyRegistered,
            extensions: new Dictionary<string, object?> { ["errors"] = errors });
    }

    public static Task<User?> FindByLoginAsync(AppDbContext db, string login, CancellationToken cancellationToken)
    {
        var trimmed = login.Trim();
        if (trimmed.Contains('@', StringComparison.Ordinal))
        {
            var normalized = User.NormalizeEmail(trimmed);
            return db.Set<User>().SingleOrDefaultAsync(u => u.NormalizedEmail == normalized, cancellationToken);
        }

        return db.Set<User>().SingleOrDefaultAsync(u => u.PhoneNumber == trimmed, cancellationToken);
    }

    public static async Task<User?> VerifyAsync(
        AppDbContext db, IPasswordHasher<User> passwords, string login, string password, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var user = await FindByLoginAsync(db, login, cancellationToken);
        if (user is null || user.IsLockedOut(now))
        {
            return null;
        }

        return passwords.VerifyHashedPassword(user, user.PasswordHash, password) == PasswordVerificationResult.Failed ? null : user;
    }
}
