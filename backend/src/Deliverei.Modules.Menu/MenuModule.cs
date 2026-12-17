using Deliverei.Infrastructure.Persistence;
using Deliverei.Modules.Catalog.Contracts;
using Deliverei.Modules.Menu.Application;
using Deliverei.Modules.Menu.Contracts;
using Deliverei.Modules.Menu.Infrastructure;
using Deliverei.SharedKernel.Application;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace Deliverei.Modules.Menu;

public static class MenuModule
{
    public static IServiceCollection AddMenuModule(this IServiceCollection services)
    {
        services.AddSingleton<IModuleModelConfiguration, MenuModelConfiguration>();
        services.AddScoped<MenuDtoBuilder>();
        services.AddScoped<IProductUsageCheck, MenuProductUsageCheck>();
        services.AddScoped<IMenuMaterializer, MenuMaterializer>();
        services.AddScoped<IMenuReader, MenuReader>();

        services.Scan(scan => scan
            .FromAssemblyOf<MenuDtoBuilder>()
            .AddClasses(c => c.AssignableTo(typeof(ICommandHandler<,>)), publicOnly: false).AsImplementedInterfaces().WithScopedLifetime()
            .AddClasses(c => c.AssignableTo(typeof(IQueryHandler<,>)), publicOnly: false).AsImplementedInterfaces().WithScopedLifetime()
            .AddClasses(c => c.AssignableTo<IIntegrationEventMapper>(), publicOnly: false).As<IIntegrationEventMapper>().WithScopedLifetime()
            .AddClasses(c => c.AssignableTo<ICurrentResourceReader>(), publicOnly: false).As<ICurrentResourceReader>().WithScopedLifetime());

        services.AddValidatorsFromAssemblyContaining<MenuDtoBuilder>(includeInternalTypes: true);
        return services;
    }
}
