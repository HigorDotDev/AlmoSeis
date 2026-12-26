using Deliverei.Modules.Catalog.Contracts;
using Deliverei.SharedKernel.Application;
using Deliverei.SharedKernel.Domain;

namespace Deliverei.Modules.Ordering.Contracts;

public enum OrderType
{
    Marmita,
    Pf,
    Kilo,

    /// Cardápio fixo (EP-003, ADR-0058): comanda no salão, entrega ou retirada. Só itens do cardápio fixo.
    ALaCarte,
}

public enum OrderOrigin
{
    App,

    /// Página de pedidos (EP-002, ADR-0044). Sem funcionário autor.
    Web,
}

/// Entrada do pedido (ADR-0046 item 1). Todo pedido do app nasce `ACCEPTED`. `REJECTED`, `EXPIRED` e `WITHDRAWN` são finais.
public enum AcceptanceStatus
{
    /// Fase 2 (ADR-0050): nenhum caminho produz este valor ainda.
    AwaitingPayment,
    AwaitingAcceptance,
    Accepted,
    Rejected,
    Expired,
    Withdrawn,
}

/// Atendimento (ADR-0046 item 2): só `DELIVERY` e `PICKUP`, e só depois do aceite. "Pronto para retirar" é derivado.
public enum FulfillmentStatus
{
    Pending,
    OutForDelivery,
    Delivered,
    PickedUp,
}

/// Motivo da recusa (ADR-0046 item 12). `BUSINESS_DAY_CLOSED` só pelo sistema, no fechamento (item 13).
public enum RejectionReason
{
    ItemUnavailable,
    OutOfDeliveryArea,
    TooBusy,
    ClosingSoon,
    SuspectedPrank,
    Other,
    BusinessDayClosed,
}

public enum FulfillmentType
{
    Delivery,
    Pickup,
    DineIn,
}

/// Origem da taxa de entrega (ADR-0048 item 20). Nula fora de entrega e nas entregas gravadas antes da 0005.
public enum DeliveryFeeSource
{
    /// A taxa padrão do estabelecimento (ADR-0021).
    FixedDefault,

    /// Calculada pela distância na página (ADR-0048), com o snapshot de metros, preço por km e mínimo.
    Distance,

    /// Digitada ou editada no app (`orders.delivery-fee.edit`).
    Manual,
}

public enum ProductionStatus
{
    Open,
    InProgress,
    Completed,
}

public enum CancellationStatus
{
    Active,
    Canceled,
}

public enum OrderItemKind
{
    Marmita,
    Pf,
    Beverage,
    Addon,

    // Cardápio fixo (EP-003, ADR-0058 item 8): só em pedido `A_LA_CARTE`.

    /// Prato avulso, com o tamanho quando o prato tem tamanho.
    FixedDish,

    /// Bebida avulsa: tamanho + acréscimo do sabor. Nunca vai à cozinha.
    FixedBeverage,

    /// O combo: preço fechado; não aparece na cozinha.
    Combo,

    /// Componente do combo, filho do `COMBO`: `0.00`, salvo o acréscimo do sabor.
    ComboPart,

    /// Opção de grupo de adicionais, filha de `FIXED_DISH` ou de uma parte de prato do combo.
    GroupAddon,
}

public enum ComponentRole
{
    MainDish,
    SideDish,
}

public enum LineStatus
{
    Active,
    Removed,
}

public enum OrderChangeKind
{
    ItemAdded,
    ItemRemoved,
    QuantityChanged,
    ItemNotesChanged,
    OrderNotesChanged,
    WeighingAdded,
    WeighingRemoved,
    FulfillmentChanged,
    OrderCanceled,
}

// ---------- DTOs (06 §6.8 e §6.9) ----------

/// Endereço de entrega: snapshot no pedido e entrada de `deliveryAddress`.
/// CEP obrigatório na entrada desde 2026-12-26 (ADR-0066); nulo nos pedidos anteriores.
public sealed record DeliveryAddressDto(
    string Street, string? Number, string? Complement, string? Neighborhood, string? Reference,
    string? ZipCode = null, string? City = null, string? State = null)
{
    public string? ZipCode { get; init; } = SharedKernel.Domain.ZipCode.Normalize(ZipCode);
}

/// `id` nulo: nome avulso sem cadastro (ex.: "Mesa 3" num pedido por quilo).
public sealed record OrderCustomerDto(Guid? Id, string Name, string? PhoneNumber);

public sealed record OrderItemComponentDto(Guid ProductId, ComponentRole Role, string Name);

/// `ADDON` (marmita/PF) traz `productId`; `GROUP_ADDON` (cardápio fixo) traz `addonOptionId`.
public sealed record OrderAddonDto(
    Guid Id,
    OrderItemKind ItemKind,
    Guid? ProductId,
    Guid? AddonOptionId,
    string Name,
    int Quantity,
    Money UnitPrice,
    Money LineTotal,
    bool RequiresPreparation,
    string? Notes,
    DateTimeOffset CreatedAt,
    AuthorDto? CreatedBy);

/// `name`: o nome de exibição montado do snapshot (nome base + tamanho + " · " + sabor, ADR-0020); `sizeName` e
/// `flavorName` são os snapshots do tamanho e do sabor (só nos tipos do cardápio fixo). `parts`: só no `COMBO`, com o
/// mesmo formato (cada parte traz os seus `addons` e `parts: []`).
public sealed record OrderItemDto(
    Guid Id,
    OrderItemKind ItemKind,
    Guid? MarmitaSizeId,
    Guid? ProductId,
    Guid? DishId,
    Guid? DishSizeId,
    Guid? BeverageSizeId,
    Guid? BeverageFlavorId,
    Guid? ComboId,
    string Name,
    string? SizeName,
    string? FlavorName,
    string? Composition,
    IReadOnlyList<OrderItemComponentDto> Components,
    int Quantity,
    Money UnitPrice,
    Money LineTotal,
    bool RequiresPreparation,
    string? Notes,
    IReadOnlyList<OrderAddonDto> Addons,
    IReadOnlyList<OrderItemDto> Parts,
    DateTimeOffset CreatedAt,
    AuthorDto? CreatedBy);

public sealed record WeighingDto(Guid Id, int WeightGrams, Money PricePerKg, Money Amount, DateTimeOffset CreatedAt, AuthorDto CreatedBy);

/// Pagamento resumido dentro do pedido. Vem do módulo Payments pela porta IOrderPaymentsReader.
public sealed record OrderPaymentDto(
    Guid Id, Money Amount, string PaymentMethod, string? Label, string Status, DateTimeOffset PaidAt, DateOnly BusinessDate);

public sealed record CancellationDto(DateTimeOffset CanceledAt, AuthorDto CanceledBy, string Reason);

/// Recusa (ADR-0046 item 12): `rejectedBy` nulo na recusa do sistema (`BUSINESS_DAY_CLOSED`).
public sealed record RejectionDto(RejectionReason ReasonCode, string? Message, DateTimeOffset RejectedAt, AuthorDto? RejectedBy);

public sealed record OrderDto(
    Guid Id,
    int Version,
    int? OrderNumber,
    Guid BusinessDayId,
    DateOnly BusinessDate,
    OrderType OrderType,
    OrderOrigin Origin,
    PriceList PriceList,
    FulfillmentType FulfillmentType,
    OrderCustomerDto? Customer,
    DeliveryAddressDto? DeliveryAddress,
    string? TableLabel,
    string? TabNumber,
    string? Notes,
    ExpectedPaymentMethod? ExpectedPaymentMethod,
    Money? ChangeFor,
    bool ChangeForBelowTotal,
    WebOrderRiskFlag? RiskFlag,
    Money DeliveryFee,
    DeliveryFeeSource? DeliveryFeeSource,
    string? DeliveryDistanceKm,
    Money ItemsTotal,
    Money WeighingsTotal,
    Money TotalAmount,
    Money PaidAmount,
    Money Balance,
    bool IsPaid,
    ProductionStatus? ProductionStatus,
    DateTimeOffset? ProductionStatusChangedAt,
    CancellationStatus CancellationStatus,
    CancellationDto? Cancellation,
    AcceptanceStatus AcceptanceStatus,
    DateTimeOffset? AcceptanceDeadline,
    DateTimeOffset? AcceptedAt,
    AuthorDto? AcceptedBy,
    int? EstimatedReadyMinutes,
    RejectionDto? Rejection,
    DateTimeOffset? ExpiredAt,
    DateTimeOffset? WithdrawnAt,
    FulfillmentStatus? FulfillmentStatus,
    DateTimeOffset? FulfillmentStatusChangedAt,
    DateTimeOffset? OutForDeliveryAt,
    DateTimeOffset? DeliveredAt,
    DateTimeOffset? PickedUpAt,
    bool IsReadyForPickup,
    bool RequiresDeliveryCode,
    IReadOnlyList<OrderItemDto> Items,
    IReadOnlyList<WeighingDto> Weighings,
    IReadOnlyList<OrderPaymentDto> Payments,
    int PendingAlertCount,
    DateTimeOffset CreatedAt,
    AuthorDto? CreatedBy,
    DateTimeOffset UpdatedAt) : IVersionedDto, IHasResourceId
{
    Guid IHasResourceId.ResourceId => Id;
}

public sealed record OrderSummaryDto(
    Guid Id,
    int Version,
    int? OrderNumber,
    DateOnly BusinessDate,
    OrderType OrderType,
    OrderOrigin Origin,
    FulfillmentType FulfillmentType,
    string? CustomerName,
    string? TableLabel,
    string? TabNumber,
    Money TotalAmount,
    Money PaidAmount,
    Money Balance,
    bool IsPaid,
    ProductionStatus? ProductionStatus,
    CancellationStatus CancellationStatus,
    AcceptanceStatus AcceptanceStatus,
    DateTimeOffset? AcceptanceDeadline,
    FulfillmentStatus? FulfillmentStatus,
    bool IsReadyForPickup,
    ExpectedPaymentMethod? ExpectedPaymentMethod,
    Money? ChangeFor,
    bool ChangeForBelowTotal,
    bool RequiresDeliveryCode,
    int ItemCount,
    int PendingAlertCount,
    DateTimeOffset CreatedAt) : IVersionedDto;

// ---------- Pedidos: comandos e consultas ----------

public sealed record AddonInput(Guid ProductId, int Quantity, string? Notes);

/// Adicional de grupo do cardápio fixo (ADR-0056 item 17): uma opção, de 1 a 10.
public sealed record GroupAddonInput(Guid AddonOptionId, int Quantity);

/// Escolhas de um componente do combo (ADR-0058 itens 9 e 10): no prato, adicionais e observação; na bebida, o sabor.
public sealed record ComboPartInput(Guid ComboComponentId, Guid? BeverageFlavorId, string? Notes, IReadOnlyList<GroupAddonInput>? GroupAddons);

/// Item de `POST /orders` e de `POST /orders/{id}/items`. Preço e nomes nunca vêm do corpo (07 §7.8). Os campos do
/// cardápio fixo (EP-003, ADR-0058) ficam no fim e são opcionais: `FIXED_DISH` (`dishId`, `dishSizeId`,
/// `groupAddons`), `FIXED_BEVERAGE` (`beverageSizeId`, `beverageFlavorId`), `COMBO` (`comboId`, `parts`) e, só em
/// `POST /orders/{id}/items`, `GROUP_ADDON` (`parentOrderItemId`, `addonOptionId`).
public sealed record OrderItemInput(
    OrderItemKind ItemKind,
    Guid? ParentOrderItemId,
    Guid? MarmitaSizeId,
    Guid? ProductId,
    int Quantity,
    IReadOnlyList<Guid>? MainDishProductIds,
    IReadOnlyList<Guid>? SideDishProductIds,
    string? Notes,
    IReadOnlyList<AddonInput>? Addons,
    Guid? DishId = null,
    Guid? DishSizeId = null,
    Guid? BeverageSizeId = null,
    Guid? BeverageFlavorId = null,
    Guid? ComboId = null,
    Guid? AddonOptionId = null,
    IReadOnlyList<GroupAddonInput>? GroupAddons = null,
    IReadOnlyList<ComboPartInput>? Parts = null);

public sealed record WeighingInput(int WeightGrams);

public sealed record CreateOrderCommand(
    OrderType OrderType,
    FulfillmentType FulfillmentType,
    Guid? CustomerId,
    string? CustomerName,
    string? CustomerPhone,
    bool SaveCustomer,
    Guid? CustomerAddressId,
    DeliveryAddressDto? DeliveryAddress,
    Money? DeliveryFee,
    string? TableLabel,
    string? TabNumber,
    string? Notes,
    IReadOnlyList<OrderItemInput> Items,
    IReadOnlyList<WeighingInput>? Weighings,
    ExpectedPaymentMethod? ExpectedPaymentMethod = null,
    Money? ChangeFor = null);

public sealed record UpdateOrderRequest(
    Optional<string?> CustomerName,
    Optional<string?> CustomerPhone,
    Optional<FulfillmentType> FulfillmentType,
    Optional<DeliveryAddressDto?> DeliveryAddress,
    Optional<Money> DeliveryFee,
    Optional<string?> TableLabel,
    Optional<string?> TabNumber,
    Optional<string?> Notes,
    Optional<ExpectedPaymentMethod?> ExpectedPaymentMethod = default,
    Optional<Money?> ChangeFor = default);

public sealed record UpdateOrderCommand(Guid OrderId, UpdateOrderRequest Changes);

public sealed record AddOrderItemsRequest(IReadOnlyList<OrderItemInput> Items);

public sealed record AddOrderItemsCommand(Guid OrderId, AddOrderItemsRequest Request);

public sealed record UpdateOrderItemRequest(Optional<int> Quantity, Optional<string?> Notes);

public sealed record UpdateOrderItemCommand(Guid OrderId, Guid ItemId, UpdateOrderItemRequest Changes);

public sealed record RemoveOrderItemCommand(Guid OrderId, Guid ItemId);

public sealed record AddWeighingsRequest(IReadOnlyList<WeighingInput> Weighings);

public sealed record AddWeighingsCommand(Guid OrderId, AddWeighingsRequest Request);

public sealed record RemoveWeighingCommand(Guid OrderId, Guid WeighingId);

public sealed record ChangeProductionStatusRequest(ProductionStatus ProductionStatus);

public sealed record ChangeProductionStatusCommand(Guid OrderId, ChangeProductionStatusRequest Request);

public sealed record CancelOrderRequest(string Reason);

public sealed record CancelOrderCommand(Guid OrderId, CancelOrderRequest Request);

public sealed record GetOrderQuery(Guid OrderId);

// ---------- Aceite, recusa e atendimento (ADR-0046) ----------

/// `estimatedReadyMinutes`: 15, 30, 45 ou 60, ou nulo.
public sealed record AcceptOrderRequest(int? EstimatedReadyMinutes);

public sealed record AcceptOrderCommand(Guid OrderId, AcceptOrderRequest Request);

/// `message`: 5 a 200 caracteres; obrigatória em `OTHER`. O cliente vê a mensagem (exceto em `SUSPECTED_PRANK`).
public sealed record RejectOrderRequest(RejectionReason ReasonCode, string? Message);

public sealed record RejectOrderCommand(Guid OrderId, RejectOrderRequest Request);

/// `completeProduction: true` conclui a produção na mesma operação ("Concluir e marcar"), e exige `production.update`.
/// `deliveryCode`: o código que o cliente informa, exigido no `DELIVERED` quando `requiresDeliveryCode` (ADR-0067).
/// `skipCodeReason`: concluir sem ele, com `deliveries.skip-code`.
public sealed record ChangeFulfillmentRequest(
    FulfillmentStatus FulfillmentStatus, bool CompleteProduction, string? DeliveryCode = null, string? SkipCodeReason = null);

public sealed record ChangeFulfillmentCommand(Guid OrderId, ChangeFulfillmentRequest Request);

// ---------- Entregas: a visão do entregador (ADR-0067, 06 §6.9) ----------

public sealed record DeliveryItemDto(int Quantity, string Name);

/// Só o que a entrega precisa: quem, onde, o que e quanto cobrar. `amountDue` "0.00" = nada a receber.
public sealed record DeliveryDto(
    Guid OrderId,
    int Version,
    int OrderNumber,
    FulfillmentStatus FulfillmentStatus,
    DateTimeOffset? OutForDeliveryAt,
    string CustomerName,
    string? CustomerPhone,
    DeliveryAddressDto Address,
    string? Notes,
    IReadOnlyList<DeliveryItemDto> Items,
    Money TotalAmount,
    Money AmountDue,
    ExpectedPaymentMethod? ExpectedPaymentMethod,
    Money? ChangeFor,
    bool RequiresCode);

/// Entregas do expediente aberto: as que saíram e as prontas esperando sair.
public sealed record ListDeliveriesQuery;

public sealed record CompleteDeliveryRequest(string? DeliveryCode = null);

public sealed record CompleteDeliveryCommand(Guid OrderId, CompleteDeliveryRequest Request);

/// O pedido concluído só para o controller saber que deu certo: o entregador não o recebe.
public sealed record DeliveryCompletedDto(Guid OrderId);

public sealed record ListOrdersQuery(
    Guid? BusinessDayId,
    bool AllDays,
    AcceptanceStatus AcceptanceStatus,
    OrderType? OrderType,
    bool? IsPaid,
    CancellationStatus? CancellationStatus,
    ProductionStatus? ProductionStatus,
    Guid? CustomerId,
    string? Search,
    int Limit,
    string? Cursor,
    IReadOnlyList<FulfillmentType>? FulfillmentTypes = null,
    FulfillmentStatus? FulfillmentStatus = null);

// ---------- Alertas, produção e histórico ----------

public sealed record OrderAlertDto(
    Guid EventId,
    OrderChangeKind ChangeKind,
    bool AffectsProduction,
    int OrderVersion,
    DateTimeOffset OccurredAt,
    AuthorDto Actor,
    string Summary,
    System.Text.Json.JsonElement Details);

public sealed record GetOrderAlertsQuery(Guid OrderId);

public sealed record AcknowledgeAlertsRequest(IReadOnlyList<Guid> EventIds);

public sealed record AcknowledgeAlertsCommand(Guid OrderId, AcknowledgeAlertsRequest Request);

public sealed record ProductionAddonDto(Guid Id, string Name, int Quantity, string? Notes);

public sealed record ProductionItemDto(
    Guid Id, string Name, string? Composition, int Quantity, string? Notes, bool RequiresPreparation, IReadOnlyList<ProductionAddonDto> Addons);

public sealed record ProductionOrderDto(
    Guid Id,
    int Version,
    int OrderNumber,
    OrderType OrderType,
    OrderOrigin Origin,
    FulfillmentType FulfillmentType,
    FulfillmentStatus? FulfillmentStatus,
    string? Label,
    string? Notes,
    bool IsPaid,
    DateTimeOffset CreatedAt,
    DateTimeOffset AcceptedAt,
    bool RequiresDeliveryCode,
    IReadOnlyList<ProductionItemDto> Items,
    int PendingAlertCount);

/// `groups` sempre com as três chaves OPEN, IN_PROGRESS e COMPLETED (06 §6.9).
public sealed record ProductionBoardDto(Guid BusinessDayId, IReadOnlyDictionary<string, IReadOnlyList<ProductionOrderDto>> Groups);

public sealed record GetProductionBoardQuery;

public sealed record OrderHistoryEntryDto(
    DateTimeOffset OccurredAt,
    string OperationType,
    string Origin,
    AuthorDto? Actor,
    System.Text.Json.JsonElement? Before,
    System.Text.Json.JsonElement? After);

public sealed record GetOrderHistoryQuery(Guid OrderId, int Limit, string? Cursor);

// ---------- Clientes ----------

public sealed record CustomerAddressDto(
    Guid Id, string? Label, string Street, string? Number, string? Complement, string? Neighborhood, string? Reference, bool IsDefault,
    string? ZipCode, string? City, string? State);

public sealed record CustomerDto(
    Guid Id,
    int Version,
    string Name,
    string? PhoneNumber,
    string? Notes,
    IReadOnlyList<CustomerAddressDto> Addresses,
    Money PendingAmount,
    int PendingOrderCount,
    DateTimeOffset? AnonymizedAt,
    DateTimeOffset CreatedAt) : IVersionedDto;

public sealed record CustomerAddressInput(
    string? Label, string Street, string? Number, string? Complement, string? Neighborhood, string? Reference, bool IsDefault,
    string? ZipCode = null, string? City = null, string? State = null);

public sealed record CreateCustomerCommand(string Name, string? PhoneNumber, string? Notes, IReadOnlyList<CustomerAddressInput>? Addresses);

public sealed record UpdateCustomerRequest(Optional<string> Name, Optional<string?> PhoneNumber, Optional<string?> Notes);

public sealed record UpdateCustomerCommand(Guid CustomerId, UpdateCustomerRequest Changes);

public sealed record AddCustomerAddressCommand(Guid CustomerId, CustomerAddressInput Address);

public sealed record UpdateCustomerAddressRequest(
    Optional<string?> Label,
    Optional<string> Street,
    Optional<string?> Number,
    Optional<string?> Complement,
    Optional<string?> Neighborhood,
    Optional<string?> Reference,
    Optional<bool> IsDefault,
    Optional<string> ZipCode,
    Optional<string?> City,
    Optional<string?> State);

public sealed record UpdateCustomerAddressCommand(Guid CustomerId, Guid AddressId, UpdateCustomerAddressRequest Changes);

public sealed record RemoveCustomerAddressCommand(Guid CustomerId, Guid AddressId);

public sealed record AnonymizeCustomerRequest(string Reason);

public sealed record AnonymizeCustomerCommand(Guid CustomerId, AnonymizeCustomerRequest Request);

public sealed record GetCustomerQuery(Guid CustomerId);

public sealed record SearchCustomersQuery(string? Search, int Limit, string? Cursor);

/// GET /customers/by-phone (ADR-0059 item 14, Q-313): o cliente do telefone, para preencher o nome (e, na marmita, os
/// endereços salvos), e o endereço de entrega do último pedido dele. `customer` nulo: telefone sem cadastro.
public sealed record LookupCustomerByPhoneQuery(string? PhoneNumber);

public sealed record CustomerPhoneLookupDto(CustomerDto? Customer, DeliveryAddressDto? LastDeliveryAddress);

public sealed record CustomerRefDto(Guid Id, string Name);

public sealed record PendingOrderDto(
    Guid Id, int OrderNumber, DateOnly BusinessDate, OrderType OrderType, Money TotalAmount, Money PaidAmount, Money Balance, int Version);

public sealed record CustomerPendingOrdersDto(CustomerRefDto Customer, Money TotalPending, IReadOnlyList<PendingOrderDto> Orders);

public sealed record GetCustomerPendingOrdersQuery(Guid CustomerId);

// ---------- Portas ----------

/// Pagamentos do pedido para o DTO. Implementada pelo Payments; até lá, lista vazia.
public interface IOrderPaymentsReader
{
    Task<IReadOnlyList<OrderPaymentDto>> ListAsync(Guid orderId, CancellationToken cancellationToken);
}

/// O `order` resumido das respostas de pagamento e estorno (06 §6.10).
public sealed record OrderBalanceDto(Guid Id, int Version, Money TotalAmount, Money PaidAmount, Money Balance, bool IsPaid);

/// Pedido como o Payments precisa para validar um pagamento. Só pedido aceito recebe pagamento (ADR-0046 item 4).
public sealed record OrderPaymentSnapshot(Guid Id, int Version, int OrderNumber, Money TotalAmount, Money PaidAmount, Money Balance, bool IsCanceled);

/// Para o Payments (07 §7.8). Trabalha no mesmo AppDbContext e transação: o pedido carregado aqui é o mesmo
/// agregado rastreado que `Apply`/`Undo` alteram, e o token de versão protege contra edição concorrente.
public interface IOrderPaymentPort
{
    /// NotFound, `VersionConflict` (If-Match = versão do pedido), `OrderNotAccepted` e `OrderCanceled`.
    Task<OrderPaymentSnapshot> LoadForPaymentAsync(Guid orderId, int expectedVersion, CancellationToken cancellationToken);

    /// `PaymentExceedsBalance` (com `balance`).
    Task<OrderBalanceDto> ApplyPaymentAsync(Guid orderId, Money amount, CancellationToken cancellationToken);

    Task<OrderBalanceDto> UndoPaymentAsync(Guid orderId, Money amount, CancellationToken cancellationToken);

    /// O pedido existe no tenant da sessão? `GET /orders/{id}/payments` de pedido inexistente ou de outro tenant → `404`.
    Task<bool> ExistsAsync(Guid orderId, CancellationToken cancellationToken);
}
