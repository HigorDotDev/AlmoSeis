using System.Text.Json;
using Deliverei.Infrastructure.Storage;
using Deliverei.Modules.Catalog.Application;
using Deliverei.Modules.Catalog.Contracts;
using Deliverei.Modules.Catalog.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace Deliverei.UnitTests.Modules;

/// Conteúdo do banco de itens prontos (ADR-0064): códigos únicos e nomes dentro dos limites do cadastro.
public sealed class StarterCatalogTests
{
    [Fact]
    public void Codes_are_unique_and_names_fit_the_catalog()
    {
        var items = StarterCatalog.Sections.SelectMany(s => s.Items.Select(i => (Section: s, Item: i))).ToList();
        items.Select(x => x.Item.Code).ShouldBeUnique();
        StarterCatalog.Sections.Select(s => s.Code).ShouldBeUnique();
        foreach (var (section, item) in items)
        {
            item.Code.Length.ShouldBeLessThanOrEqualTo(80);
            var max = (section.Target, section.Kind) is (StarterTarget.FixedMenu, StarterKind.Category or StarterKind.Beverage) ? 40 : 80;
            item.Name.Length.ShouldBeLessThanOrEqualTo(max, item.Code);
        }

        foreach (var section in StarterCatalog.Sections)
        {
            section.Items.Select(i => i.Name.ToLowerInvariant()).ShouldBeUnique(section.Code);
        }
    }

    [Fact]
    public void Addon_groups_link_to_categories_of_the_bank()
    {
        var categories = StarterCatalog.Sections.Single(s => s.Kind == StarterKind.Category).Items.Select(i => i.Name).ToList();
        StarterCatalog.Sections.Where(s => s.LinkTo is not null).SelectMany(s => s.LinkTo!).ShouldBeSubsetOf(categories);
    }

    [Fact]
    public async Task Bank_photos_are_never_deleted()
    {
        var id = Guid.NewGuid();
        var storage = new NoDeleteStorage();
        var envelope = JsonSerializer.SerializeToElement(new
        {
            entityId = id, entityType = "BEVERAGE_TYPE", data = new { storageKey = "bank/coca-cola-soda-can-350.webp", itemType = "BEVERAGE_FLAVOR", itemId = id },
        });
        await new ProductImageCleanup(storage, NullLogger<ProductImageCleanup>.Instance).HandleAsync(Guid.NewGuid(), envelope, CancellationToken.None);
        await new FixedMenuImageCleanup(storage, NullLogger<FixedMenuImageCleanup>.Instance).HandleAsync(Guid.NewGuid(), envelope, CancellationToken.None);
    }

    [Fact]
    public async Task Own_photo_of_a_flavor_is_deleted_by_the_flavor_prefix()
    {
        var (tenant, root, flavor) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var key = $"t/{tenant}/bf/{flavor}-20261224-ab12cd.jpg";
        var envelope = JsonSerializer.SerializeToElement(new
        {
            entityId = root, entityType = "BEVERAGE_TYPE", data = new { storageKey = key, itemType = "BEVERAGE_FLAVOR", itemId = flavor },
        });
        var error = await Should.ThrowAsync<InvalidOperationException>(() =>
            new FixedMenuImageCleanup(new NoDeleteStorage(), NullLogger<FixedMenuImageCleanup>.Instance).HandleAsync(tenant, envelope, CancellationToken.None));
        error.Message.ShouldBe(key, "o armazenamento de teste lança a chave que seria apagada");
    }

    private sealed class NoDeleteStorage : IObjectStorage
    {
        public bool IsConfigured => true;

        public string? PublicUrl(string? storageKey) => storageKey;

        public UploadUrl CreateUploadUrl(string storageKey, string contentType) => throw new NotSupportedException();

        public Task<StoredObject?> GetAsync(string storageKey, CancellationToken cancellationToken) => Task.FromResult<StoredObject?>(null);

        public Task DeleteAsync(string storageKey, CancellationToken cancellationToken) => throw new InvalidOperationException(storageKey);
    }
}
