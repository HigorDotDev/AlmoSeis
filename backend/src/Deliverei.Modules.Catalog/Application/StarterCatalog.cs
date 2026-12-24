using Deliverei.Modules.Catalog.Contracts;
using Deliverei.Modules.Identity.Contracts;

namespace Deliverei.Modules.Catalog.Application;

/// `Photo`: nome do arquivo no banco de fotos, sem extensão. Só vira imagem quando está em `StarterCatalog.Photos`.
internal sealed record StarterItem(string Code, string Name, string Photo, IReadOnlyList<EstablishmentLabel>? Labels, string? ProductCategory = null);

/// Seção do banco. `Parent`: nome do grupo de adicionais ou do tipo de bebida; `SizeName`: tamanho da bebida;
/// `LinkTo`: categorias a que o grupo de adicionais é ligado, quando existem.
internal sealed record StarterSection(
    string Code,
    StarterTarget Target,
    StarterKind Kind,
    string Title,
    IReadOnlyList<StarterItem> Items,
    string? Parent = null,
    string? SizeName = null,
    IReadOnlyList<string>? LinkTo = null)
{
    public StarterPriceRule PriceRule => Kind switch
    {
        StarterKind.Category or StarterKind.SideDish => StarterPriceRule.None,
        StarterKind.MainDish => StarterPriceRule.Optional,
        _ => StarterPriceRule.Required,
    };

    public StarterPriceScope PriceScope => Kind == StarterKind.Beverage ? StarterPriceScope.Section : StarterPriceScope.Item;
}

/// Banco de itens prontos da plataforma (ADR-0064 itens 1 e 11), igual para todos e versionado aqui. O `Code` é contrato
/// com o app: não reaproveite nem renomeie. Mudar a lista não altera cardápio de ninguém: o item escolhido é uma cópia.
internal static class StarterCatalog
{
    /// Prefixo compartilhado no R2 (item 10): nunca é apagado pela troca de foto de um estabelecimento.
    public const string PhotoPrefix = "bank/";

    /// Fotos já publicadas em `bank/{nome}.webp`, próprias ou licenciadas. Vazio até as fotos ficarem prontas: o item entra
    /// com a moldura. Só acrescente aqui depois de enviar o arquivo e registrar a origem dele no repositório.
    private static readonly HashSet<string> Photos = [];

    private static readonly EstablishmentLabel[] Lanche = [EstablishmentLabel.BurgerJoint, EstablishmentLabel.SnackBar];
    private static readonly EstablishmentLabel[] Pastel = [EstablishmentLabel.PastelShop];
    private static readonly EstablishmentLabel[] Acai = [EstablishmentLabel.AcaiShop];

    public static string? PhotoKey(StarterItem item) => Photos.Contains(item.Photo) ? $"{PhotoPrefix}{item.Photo}.webp" : null;

    public static bool IsBankPhoto(string? storageKey) => storageKey?.StartsWith(PhotoPrefix, StringComparison.Ordinal) == true;

    private sealed record Size(string Code, string Name, string Suffix);

    private sealed record Drink(string Code, string Name, string Photo, string ProductName);

    private sealed record DrinkType(string Name, string ProductCategory, Size[] Sizes, Drink[] Drinks);

    /// Bebidas de todos os tipos de estabelecimento. Cada combinação de tamanho e sabor é um item.
    private static readonly DrinkType[] DrinkTypes =
    [
        new("Refrigerante", "Refrigerantes",
            [new("SODA_CAN_350", "Lata 350 ml", "lata 350 ml"), new("SODA_600", "600 ml", "600 ml"), new("SODA_2L", "2 L", "2 L")],
            [
                new("COCA_COLA", "Coca-Cola", "coca-cola", "Coca-Cola"),
                new("COCA_COLA_ZERO", "Coca-Cola Zero", "coca-cola-zero", "Coca-Cola Zero"),
                new("GUARANA", "Guaraná", "guarana", "Guaraná"),
                new("FANTA_LARANJA", "Fanta laranja", "fanta-laranja", "Fanta laranja"),
                new("SPRITE", "Sprite", "sprite", "Sprite"),
            ]),
        new("Água", "Águas",
            [new("WATER_500", "500 ml", "500 ml")],
            [new("SEM_GAS", "Sem gás", "agua-sem-gas", "Água sem gás"), new("COM_GAS", "Com gás", "agua-com-gas", "Água com gás")]),
        new("Suco", "Sucos",
            [new("JUICE_300", "300 ml", "300 ml"), new("JUICE_500", "500 ml", "500 ml")],
            [
                new("LARANJA", "Laranja", "suco-laranja", "Suco de laranja"),
                new("LIMAO", "Limão", "suco-limao", "Suco de limão"),
                new("MARACUJA", "Maracujá", "suco-maracuja", "Suco de maracujá"),
                new("ABACAXI", "Abacaxi", "suco-abacaxi", "Suco de abacaxi"),
                new("MORANGO", "Morango", "suco-morango", "Suco de morango"),
            ]),
    ];

    /// Depois dos campos acima, que ele usa: a inicialização estática segue a ordem do arquivo.
    public static IReadOnlyList<StarterSection> Sections { get; } = [.. FixedMenu(), .. Products()];

    private static IEnumerable<StarterSection> FixedMenu()
    {
        yield return new StarterSection("CATEGORIES", StarterTarget.FixedMenu, StarterKind.Category, "Categorias",
        [
            Category("LANCHES", "Lanches", Lanche),
            Category("PASTEIS_SALGADOS", "Pastéis salgados", Pastel),
            Category("PASTEIS_DOCES", "Pastéis doces", Pastel),
            Category("ACAI", "Açaí", Acai),
            Category("CREMES", "Cremes", Acai),
            Category("PORCOES", "Porções", [.. Lanche, .. Pastel]),
        ]);

        yield return Addons("BURGER_ADDONS", "Adicionais de lanche", Lanche, ["Lanches"],
            ("BACON", "Bacon"), ("CHEDDAR", "Queijo cheddar"), ("MUCARELA", "Queijo muçarela"), ("OVO", "Ovo"),
            ("HAMBURGUER", "Hambúrguer extra"), ("PRESUNTO", "Presunto"), ("SALSICHA", "Salsicha"), ("CALABRESA", "Calabresa"),
            ("FRANGO", "Frango desfiado"), ("CATUPIRY", "Catupiry"), ("CEBOLA", "Cebola caramelizada"), ("ALFACE", "Alface"),
            ("TOMATE", "Tomate"), ("MILHO", "Milho"), ("BATATA_PALHA", "Batata palha"), ("MAIONESE", "Maionese da casa"));
        yield return Addons("PASTEL_ADDONS", "Adicionais de pastel", Pastel, ["Pastéis salgados"],
            ("QUEIJO", "Queijo extra"), ("CATUPIRY", "Catupiry"), ("CHEDDAR", "Cheddar"), ("BACON", "Bacon"), ("MILHO", "Milho"),
            ("AZEITONA", "Azeitona"));
        yield return Addons("ACAI_ADDONS", "Complementos do açaí", Acai, ["Açaí", "Cremes"],
            ("GRANOLA", "Granola"), ("LEITE_PO", "Leite em pó"), ("LEITE_CONDENSADO", "Leite condensado"), ("PACOCA", "Paçoca"),
            ("BANANA", "Banana"), ("MORANGO", "Morango"), ("KIWI", "Kiwi"), ("CREME_AVELA", "Creme de avelã"),
            ("CONFETE", "Confete de chocolate"), ("GOTAS", "Gotas de chocolate"), ("MEL", "Mel"));

        foreach (var type in DrinkTypes)
        {
            foreach (var size in type.Sizes)
            {
                yield return new StarterSection(size.Code, StarterTarget.FixedMenu, StarterKind.Beverage, $"{type.Name} {size.Suffix}",
                    type.Drinks.Select(d => new StarterItem($"{size.Code}.{d.Code}", d.Name, DrinkPhoto(d, size), null)).ToList(),
                    Parent: type.Name, SizeName: size.Name);
            }
        }
    }

    private static IEnumerable<StarterSection> Products()
    {
        yield return Dishes("MAIN_DISHES", StarterKind.MainDish, "Pratos principais",
            ("FRANGO_GRELHADO", "Frango grelhado"), ("FRANGO_MILANESA", "Frango à milanesa"), ("BIFE_ACEBOLADO", "Bife acebolado"),
            ("CARNE_PANELA", "Carne de panela"), ("LINGUICA", "Linguiça"), ("PEIXE_FRITO", "Peixe frito"), ("OMELETE", "Omelete"));
        yield return Dishes("SIDE_DISHES", StarterKind.SideDish, "Acompanhamentos",
            ("ARROZ", "Arroz branco"), ("FEIJAO", "Feijão"), ("MACARRAO", "Macarrão"), ("FAROFA", "Farofa"), ("BATATA_FRITA", "Batata frita"),
            ("PURE", "Purê"), ("LEGUMES", "Legumes cozidos"), ("SALADA", "Salada verde"), ("VINAGRETE", "Vinagrete"));
        yield return Dishes("PRODUCT_ADDONS", StarterKind.Addon, "Adicionais",
            ("OVO_FRITO", "Ovo frito"), ("BIFE_EXTRA", "Bife extra"), ("FRANGO_EXTRA", "Frango extra"), ("BATATA_FRITA", "Batata frita"));

        foreach (var type in DrinkTypes)
        {
            foreach (var size in type.Sizes)
            {
                var code = $"PRODUCT_{size.Code}";
                yield return new StarterSection(code, StarterTarget.Products, StarterKind.Beverage, $"{type.Name} {size.Suffix}",
                    type.Drinks.Select(d => new StarterItem($"{code}.{d.Code}", $"{d.ProductName} {size.Suffix}", DrinkPhoto(d, size), null, type.ProductCategory)).ToList());
            }
        }
    }

    private static string DrinkPhoto(Drink drink, Size size) => $"{drink.Photo}-{size.Code.ToLowerInvariant().Replace('_', '-')}";

    private static StarterItem Category(string code, string name, EstablishmentLabel[] labels) => new($"CATEGORIES.{code}", name, string.Empty, labels);

    private static StarterSection Addons(string code, string group, EstablishmentLabel[] labels, string[] linkTo, params (string Code, string Name)[] items) =>
        new(code, StarterTarget.FixedMenu, StarterKind.Addon, group, Items(code, labels, items), Parent: group, LinkTo: linkTo);

    private static StarterSection Dishes(string code, StarterKind kind, string title, params (string Code, string Name)[] items) =>
        new(code, StarterTarget.Products, kind, title, Items(code, null, items));

    /// A foto é a do ingrediente: o mesmo bacon serve ao lanche e ao pastel.
    private static List<StarterItem> Items(string section, EstablishmentLabel[]? labels, (string Code, string Name)[] items) =>
        items.Select(i => new StarterItem($"{section}.{i.Code}", i.Name, i.Code.ToLowerInvariant().Replace('_', '-'), labels)).ToList();
}
