using Deliverei.Infrastructure.Persistence;
using Deliverei.Modules.Catalog.Contracts;
using Deliverei.Modules.Catalog.Infrastructure;
using Deliverei.SharedKernel.Application;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace Deliverei.Modules.Catalog;

public static class CatalogModule
{
    public static IServiceCollection AddCatalogModule(this IServiceCollection services)
    {
        services.AddSingleton<IModuleModelConfiguration, CatalogModelConfiguration>();
        services.AddScoped<ICatalogReader, CatalogReader>();
        services.AddSingleton<Deliverei.Infrastructure.Realtime.IOutboxConsumer, ProductImageCleanup>();

        // Cardápio fixo (ADR-0056): carregamento único, porta de leitura para o pedido (fatia 3) e limpeza das imagens.
        services.AddScoped<Deliverei.Modules.Catalog.Application.FixedMenuLoader>();
        services.AddScoped<IFixedMenuReader, Deliverei.Modules.Catalog.Application.FixedMenuReader>();
        services.AddSingleton<Deliverei.Infrastructure.Realtime.IOutboxConsumer, FixedMenuImageCleanup>();

        services.Scan(scan => scan
            .FromAssemblyOf<CatalogReader>()
            .AddClasses(c => c.AssignableTo(typeof(ICommandHandler<,>)), publicOnly: false).AsImplementedInterfaces().WithScopedLifetime()
            .AddClasses(c => c.AssignableTo(typeof(IQueryHandler<,>)), publicOnly: false).AsImplementedInterfaces().WithScopedLifetime()
            .AddClasses(c => c.AssignableTo<IIntegrationEventMapper>(), publicOnly: false).As<IIntegrationEventMapper>().WithScopedLifetime()
            .AddClasses(c => c.AssignableTo<ICurrentResourceReader>(), publicOnly: false).As<ICurrentResourceReader>().WithScopedLifetime());

        services.AddValidatorsFromAssemblyContaining<CatalogReader>(includeInternalTypes: true);
        return services;
    }
}
