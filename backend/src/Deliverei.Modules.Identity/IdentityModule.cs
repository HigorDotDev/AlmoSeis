using Deliverei.Infrastructure.Persistence;
using Deliverei.Modules.Identity.Application;
using Deliverei.Modules.Identity.Contracts;
using Deliverei.Modules.Identity.Domain;
using Deliverei.Modules.Identity.Infrastructure;
using Deliverei.Modules.Identity.Jobs;
using Deliverei.SharedKernel.Application;
using Deliverei.SharedKernel.Security;
using FluentValidation;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Deliverei.Modules.Identity;

public static class IdentityModule
{
    public static IServiceCollection AddIdentityModule(this IServiceCollection services)
    {
        services.AddSingleton<IModuleModelConfiguration, IdentityModelConfiguration>();
        services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();
        services.AddScoped<AuthSessionIssuer>();
        services.AddScoped<IEmployeeAccessReader, EmployeeAccessReader>();
        services.AddScoped<IEmployeeDirectory, EmployeeDirectory>();
        services.AddScoped<ITenantCalendar, TenantCalendar>();
        services.AddScoped<IPlatformAdminCheck, PlatformAdminCheck>();
        services.AddScoped<ITenantSettingsReader, TenantSettingsReader>();
        services.AddScoped<ITenantModules, TenantModules>();
        services.AddScoped<ITenantBrandingReader, TenantBrandingReader>();
        services.AddScoped<ITenantLabelsReader, TenantLabelsReader>();
        services.AddSingleton<Deliverei.Infrastructure.Realtime.IOutboxConsumer, TenantImageCleanup>();
        services.AddOptions<InvitationOptions>().BindConfiguration(InvitationOptions.Section);
        services.AddScoped<InvitationLookup>();
        services.AddScoped<InvitationWriter>();
        services.AddScoped<ManagementDtos>();
        services.AddScoped<EmployeeAccessRevoker>();
        services.AddOptions<PasswordResetOptions>().BindConfiguration(PasswordResetOptions.Section);
        services.AddDataProtection();
        services.AddScoped<EmailResetTokens>();
        services.AddOptions<SignupVerificationOptions>().BindConfiguration(SignupVerificationOptions.Section).ValidateOnStart();
        services.AddSingleton<IValidateOptions<SignupVerificationOptions>, SignupVerificationOptionsValidator>();
        services.AddScoped<SignupCodes>();
        services.AddOptions<TenantRetentionOptions>().BindConfiguration(TenantRetentionOptions.Section);
        services.AddScoped<Deliverei.Infrastructure.Retention.ITenantEraser, IdentityEraser>();
        services.AddSingleton<TenantRetentionJob>();
        services.AddHostedService(sp => sp.GetRequiredService<TenantRetentionJob>());

        services.Scan(scan => scan
            .FromAssemblyOf<AuthSessionIssuer>()
            .AddClasses(c => c.AssignableTo(typeof(ICommandHandler<,>)), publicOnly: false).AsImplementedInterfaces().WithScopedLifetime()
            .AddClasses(c => c.AssignableTo(typeof(IQueryHandler<,>)), publicOnly: false).AsImplementedInterfaces().WithScopedLifetime()
            .AddClasses(c => c.AssignableTo<IIntegrationEventMapper>(), publicOnly: false).As<IIntegrationEventMapper>().WithScopedLifetime()
            .AddClasses(c => c.AssignableTo<ICurrentResourceReader>(), publicOnly: false).As<ICurrentResourceReader>().WithScopedLifetime());

        services.AddValidatorsFromAssemblyContaining<AuthSessionIssuer>(includeInternalTypes: true);
        return services;
    }
}
