using Deliverei.Infrastructure.Persistence;
using Deliverei.Modules.Ordering.Contracts;
using Deliverei.Modules.Payments.Application;
using Deliverei.Modules.Payments.Infrastructure;
using Deliverei.Modules.Payments.Jobs;
using Deliverei.SharedKernel.Application;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace Deliverei.Modules.Payments;

public static class PaymentsModule
{
    /// Registrar depois do Ordering: substitui o `IOrderPaymentsReader` vazio de lá.
    public static IServiceCollection AddPaymentsModule(this IServiceCollection services)
    {
        services.AddSingleton<IModuleModelConfiguration, PaymentsModelConfiguration>();
        services.AddScoped<PaymentDtoBuilder>();
        services.AddScoped<IOrderPaymentsReader, OrderPaymentsReader>();
        services.AddScoped<Deliverei.Infrastructure.Retention.ITenantEraser, PaymentsEraser>();

        services.Scan(scan => scan
            .FromAssemblyOf<PaymentDtoBuilder>()
            .AddClasses(c => c.AssignableTo(typeof(ICommandHandler<,>)), publicOnly: false).AsImplementedInterfaces().WithScopedLifetime()
            .AddClasses(c => c.AssignableTo(typeof(IQueryHandler<,>)), publicOnly: false).AsImplementedInterfaces().WithScopedLifetime());

        services.AddValidatorsFromAssemblyContaining<PaymentDtoBuilder>(includeInternalTypes: true);
        return services;
    }
}
