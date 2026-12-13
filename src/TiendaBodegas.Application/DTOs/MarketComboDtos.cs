namespace TiendaBodegas.Application.DTOs;

/// <summary>
/// Component product and per-combo quantity required to assemble a retail market combo.
/// </summary>
public sealed record MarketComboComponentRequest(int ProductId, int QuantityPerCombo);

/// <summary>
/// Request payload to assemble one or more independent market combo units while atomically
/// deducting component stock from inventory.
/// </summary>
public sealed record AssembleMarketComboRequest(
    string Name,
    string Sku,
    string Category,
    decimal SalePrice,
    int ComboQuantity,
    IReadOnlyList<MarketComboComponentRequest> Components,
    int MinStock = 2);

/// <summary>
/// Per-component stock deduction applied during market combo assembly.
/// </summary>
public sealed record MarketComboDeductionDto(
    int ProductId,
    string ProductSku,
    string ProductName,
    int DeductedQuantity,
    int PreviousStock,
    int RemainingStock);

/// <summary>
/// Result returned after atomically creating an independent market combo product and deducting its component stocks.
/// </summary>
public sealed record AssembleMarketComboResultDto(
    int ComboProductId,
    string ComboSku,
    string ComboName,
    decimal PurchasePrice,
    decimal SalePrice,
    int AssembledQuantity,
    IReadOnlyList<MarketComboDeductionDto> Deductions);

/// <summary>
/// Persisted component detail paired with its current live stock balance.
/// </summary>
public sealed record MarketComboComponentDetailDto(
    int ProductId,
    string ProductSku,
    string ProductName,
    int QuantityPerCombo,
    decimal PurchasePrice,
    decimal SalePrice,
    int CurrentComponentStock);

/// <summary>
/// Complete detail projection for inspecting or editing an existing market combo product.
/// </summary>
public sealed record MarketComboDetailDto(
    int ComboProductId,
    string Name,
    string Sku,
    string Category,
    decimal PurchasePrice,
    decimal SalePrice,
    int MinStock,
    int CurrentComboStock,
    int MaxAdditionalAssemblable,
    IReadOnlyList<MarketComboComponentDetailDto> Components);

/// <summary>
/// Request payload to modify an existing market combo's metadata, component recipe, and assembled stock level.
/// </summary>
public sealed record UpdateMarketComboRequest(
    int ComboProductId,
    string Name,
    string Sku,
    string Category,
    decimal SalePrice,
    int TargetComboStock,
    IReadOnlyList<MarketComboComponentRequest> Components,
    int MinStock = 2);

/// <summary>
/// Result returned after atomically updating a market combo and applying net component stock deltas.
/// </summary>
public sealed record UpdateMarketComboResultDto(
    int ComboProductId,
    string ComboSku,
    string ComboName,
    decimal PurchasePrice,
    decimal SalePrice,
    int PreviousStock,
    int NewStock,
    IReadOnlyList<MarketComboDeductionDto> ComponentChanges);
