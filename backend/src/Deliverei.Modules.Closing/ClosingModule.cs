using Deliverei.Infrastructure.Persistence;
using Deliverei.Modules.Closing.Application;
using Deliverei.Modules.Closing.Contracts;
using Deliverei.Modules.Closing.Infrastructure;
using Deliverei.Modules.Menu.Contracts;
using Deliverei.SharedKernel.Application;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace Deliverei.Modules.Closing;

public static class ClosingModule
{
    public static IServiceCollection AddClosingModule(this IServiceCollection services)
    {
        services.AddSingleton<IModuleModelConfiguration, ClosingModelConfiguration>();
        services.AddScoped<BusinessDayDtoBuilder>();
        services.AddScoped<ClosingDtoBuilder>();
        services.AddScoped<ClosingInputsQuery>();
        services.AddScoped<IBusinessDayReader, BusinessDayReader>();
        services.AddScoped<IOpenBusinessDate, OpenBusinessDate>();

        services.Scan(scan => scan
            .FromAssemblyOf<BusinessDayDtoBuilder>()
            .AddClasses(c => c.AssignableTo(typeof(ICommandHandler<,>)), publicOnly: false).AsImplementedInterfaces().WithScopedLifetime()
            .AddClasses(c => c.AssignableTo(typeof(IQueryHandler<,>)), publicOnly: false).AsImplementedInterfaces().WithScopedLifetime()
            .AddClasses(c => c.AssignableTo<IIntegrationEventMapper>(), publicOnly: false).As<IIntegrationEventMapper>().WithScopedLifetime()
            .AddClasses(c => c.AssignableTo<ICurrentResourceReader>(), publicOnly: false).As<ICurrentResourceReader>().WithScopedLifetime());

        services.AddValidatorsFromAssemblyContaining<BusinessDayDtoBuilder>(includeInternalTypes: true);
        return services;
    }
}
