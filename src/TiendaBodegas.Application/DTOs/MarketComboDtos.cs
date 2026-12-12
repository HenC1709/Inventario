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
