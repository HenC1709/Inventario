using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;

namespace TiendaBodegas.UI.ViewModels;

/// <summary>
/// Modal ViewModel for quickly adding or subtracting product stock directly from an inventory row
/// without opening the full product catalog editor.
/// </summary>
public partial class StockAdjustmentFormViewModel : ValidatableViewModel
{
    private readonly IInventoryService _inventoryService;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReduction))]
    [NotifyPropertyChangedFor(nameof(ConfirmButtonText))]
    [NotifyPropertyChangedFor(nameof(ProjectedStockText))]
    private bool _isAddition;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProjectedStockText))]
    private string _quantityText = "1";

    [ObservableProperty]
    private string _notes = string.Empty;

    [ObservableProperty]
    private string _quantityError = string.Empty;

    [ObservableProperty]
    private string _formError = string.Empty;

    /// <summary>Gets the target product identifier.</summary>
    public int ProductId { get; }

    /// <summary>Gets the target product SKU.</summary>
    public string ProductSku { get; }

    /// <summary>Gets the target product name.</summary>
    public string ProductName { get; }

    /// <summary>Gets the product's current stock before adjustment.</summary>
    public int CurrentStock { get; }

    /// <summary>Gets the modal title.</summary>
    public string Title => "Ajuste rápido de stock";

    /// <summary>Gets whether reduction mode is active.</summary>
    public bool IsReduction => !IsAddition;

    /// <summary>Gets the context-specific primary action caption.</summary>
    public string ConfirmButtonText => IsAddition ? "Sumar unidades" : "Reducir unidades";

    /// <summary>Gets a live preview of the resulting stock level.</summary>
    public string ProjectedStockText
    {
        get
        {
            if (!TryParsePositiveInt(QuantityText, out var qty))
                return $"{CurrentStock} u.";

            var projected = IsAddition ? CurrentStock + qty : Math.Max(0, CurrentStock - qty);
            var delta = IsAddition ? $"+{qty}" : $"-{qty}";
            return $"{CurrentStock} -> {projected} u. ({delta})";
        }
    }

    /// <summary>Gets the persisted modification entry produced when the user confirms.</summary>
    public ProductModificationDto? AppliedModification { get; private set; }

    /// <summary>Raised when the dialog requests closing with its outcome.</summary>
    public event Action<bool>? RequestClose;

    /// <summary>
    /// Initializes a new instance of <see cref="StockAdjustmentFormViewModel"/> for the specified product row.
    /// </summary>
    public StockAdjustmentFormViewModel(
        IInventoryService inventoryService,
        ProductStockSummaryDto item,
        bool startAsAddition = true)
    {
        ArgumentNullException.ThrowIfNull(inventoryService);
        ArgumentNullException.ThrowIfNull(item);

        _inventoryService = inventoryService;
        ProductId = item.ProductId;
        ProductSku = item.ProductSku;
        ProductName = item.ProductName;
        CurrentStock = item.TotalStock;
        _isAddition = startAsAddition;
    }

    partial void OnQuantityTextChanged(string value) => ValidateQuantity();
    partial void OnIsAdditionChanged(bool value) => ValidateQuantity();

    /// <summary>Switches the adjustment direction to add stock.</summary>
    [RelayCommand]
    public void SelectAddition() => IsAddition = true;

    /// <summary>Switches the adjustment direction to reduce stock.</summary>
    [RelayCommand]
    public void SelectReduction() => IsAddition = false;

    /// <summary>
    /// Validates the quantity and applies the signed quick stock adjustment through <see cref="IInventoryService"/>.
    /// </summary>
    [RelayCommand]
    public void Save()
    {
        FormError = string.Empty;
        ValidateQuantity();
        if (HasErrors || !TryParsePositiveInt(QuantityText, out var quantity))
            return;

        try
        {
            var signedDelta = IsAddition ? quantity : -quantity;
            AppliedModification = _inventoryService.AdjustStockQuick(ProductId, signedDelta, Notes);
            RequestClose?.Invoke(true);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            FormError = ex.Message;
        }
    }

    /// <summary>Cancels the adjustment dialog.</summary>
    [RelayCommand]
    public void Cancel() => RequestClose?.Invoke(false);

    private void ValidateQuantity()
    {
        string error;
        if (!TryParsePositiveInt(QuantityText, out var qty))
        {
            error = "Ingrese una cantidad entera mayor a 0.";
        }
        else if (!IsAddition && qty > CurrentStock)
        {
            error = $"Stock insuficiente. Disponible: {CurrentStock}.";
        }
        else
        {
            error = string.Empty;
        }

        QuantityError = error;
        SetPropertyError(nameof(QuantityText), error);
    }

    private static bool TryParsePositiveInt(string? text, out int value)
    {
        value = 0;
        return !string.IsNullOrWhiteSpace(text)
            && int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value)
            && value > 0;
    }
}
