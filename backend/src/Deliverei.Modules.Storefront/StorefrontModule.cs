using Deliverei.Infrastructure.Persistence;
using Deliverei.Modules.Identity.Contracts;
using Deliverei.Modules.Storefront.Application;
using Deliverei.Modules.Storefront.Contracts;
using Deliverei.Modules.Storefront.Infrastructure;
using Deliverei.Modules.Storefront.Infrastructure.Maps;
using Deliverei.Modules.Storefront.Jobs;
using Deliverei.SharedKernel.Application;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Deliverei.Modules.Storefront;

/// Página de pedidos: perfil público, slug, estado e cardápio da página (ADR-0044, ADR-0045) e a taxa de entrega por
/// distância (ADR-0048). Fica entre o Closing e o Ordering (07 §7.1): lê catálogo, cardápio, expediente e assinatura; o
/// Ordering o usa para o envio, a cotação e o acompanhamento.
public static class StorefrontModule
{
    public static IServiceCollection AddStorefrontModule(this IServiceCollection services)
    {
        services.AddSingleton<IModuleModelConfiguration, StorefrontModelConfiguration>();
        services.AddScoped<SlugWriter>();
        services.AddScoped<StorefrontStatusCalculator>();
        services.AddScoped<PublicMenuBuilder>();
        services.AddScoped<PublicFixedMenuBuilder>();
        services.AddScoped<StorefrontActivation>();
        services.AddScoped<IStorefrontGate, StorefrontGate>();
        services.AddScoped<IDeliveryCodePolicy, DeliveryCodePolicy>();
        services.AddScoped<IStoreSlugResolver, StoreSlugResolver>();
        services.AddScoped<ITenantCreatedListener, StorefrontProvisioner>();

        AddMaps(services);
        AddZipCodes(services);
        services.AddScoped<DeliveryQuoteCalculator>();
        services.AddScoped<GeocodeCacheWriter>();
        services.AddSingleton<DetachedTenantWork>();
        services.AddScoped<IDeliveryQuoteRedeemer, DeliveryQuoteRedeemer>();
        services.AddScoped<Deliverei.Infrastructure.Retention.ITenantEraser, StorefrontEraser>();
        services.AddSingleton<DeliveryQuoteRetentionJob>();
        services.AddHostedService(sp => sp.GetRequiredService<DeliveryQuoteRetentionJob>());

        services.Scan(scan => scan
            .FromAssemblyOf<SlugWriter>()
            .AddClasses(c => c.AssignableTo(typeof(ICommandHandler<,>)), publicOnly: false).AsImplementedInterfaces().WithScopedLifetime()
            .AddClasses(c => c.AssignableTo(typeof(IQueryHandler<,>)), publicOnly: false).AsImplementedInterfaces().WithScopedLifetime()
            .AddClasses(c => c.AssignableTo<ICurrentResourceReader>(), publicOnly: false).As<ICurrentResourceReader>().WithScopedLifetime());

        services.AddValidatorsFromAssemblyContaining<SlugWriter>(includeInternalTypes: true);
        return services;
    }

    /// CEP → endereço (ADR-0066). Sem log de requisição, como nos mapas.
    private static void AddZipCodes(IServiceCollection services)
    {
        services.AddOptions<ZipCodeOptions>().BindConfiguration(ZipCodeOptions.Section);
        services.AddMemoryCache();
        services.AddHttpClient<ViaCepProvider>().RemoveAllLoggers();
        services.AddHttpClient<BrasilApiProvider>().RemoveAllLoggers();
        services.AddScoped<IEnumerable<IZipCodeProvider>>(sp =>
            sp.GetRequiredService<IOptions<ZipCodeOptions>>().Value.Provider == ZipCodeProvider.Fake
                ? [new FakeZipCodes()]
                : [sp.GetRequiredService<ViaCepProvider>(), sp.GetRequiredService<BrasilApiProvider>()]);
        services.AddScoped<ZipCodeDirectory>();
    }

    /// `Maps:Provider` escolhe o par geocodificador + rota (ADR-0048 item 15). Os clientes HTTP não registram log de
    /// requisição: a URL leva o endereço do cliente e, no Geocoding do Google, a chave.
    private static void AddMaps(IServiceCollection services)
    {
        services.AddOptions<MapsOptions>().BindConfiguration(MapsOptions.Section).ValidateOnStart();
        services.AddSingleton<IValidateOptions<MapsOptions>, MapsOptionsValidator>();
        services.AddSingleton<IMapsAvailability, MapsAvailability>();
        services.AddSingleton<DeliveryAddressHashKey>();
        services.AddSingleton<NominatimThrottle>();
        services.AddSingleton<FakeMaps>();
        services.AddSingleton<NoMaps>();
        services.AddHttpClient<GoogleGeocoder>().RemoveAllLoggers();
        services.AddHttpClient<GoogleRouteDistance>().RemoveAllLoggers();
        services.AddHttpClient<NominatimGeocoder>().RemoveAllLoggers();
        services.AddHttpClient<OsrmRouteDistance>().RemoveAllLoggers();

        services.AddTransient<IGeocoder>(sp => sp.GetRequiredService<IOptions<MapsOptions>>().Value.Provider switch
        {
            MapsProvider.Google => sp.GetRequiredService<GoogleGeocoder>(),
            MapsProvider.Osm => sp.GetRequiredService<NominatimGeocoder>(),
            MapsProvider.Fake => sp.GetRequiredService<FakeMaps>(),
            _ => sp.GetRequiredService<NoMaps>(),
        });
        services.AddTransient<IRouteDistanceProvider>(sp => sp.GetRequiredService<IOptions<MapsOptions>>().Value.Provider switch
        {
            MapsProvider.Google => sp.GetRequiredService<GoogleRouteDistance>(),
            MapsProvider.Osm => sp.GetRequiredService<OsrmRouteDistance>(),
            MapsProvider.Fake => sp.GetRequiredService<FakeMaps>(),
            _ => sp.GetRequiredService<NoMaps>(),
        });
    }
}
