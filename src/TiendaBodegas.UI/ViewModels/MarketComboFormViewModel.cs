using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;

namespace TiendaBodegas.UI.ViewModels;

/// <summary>
/// Selectable inventory product option displaying SKU and live stock count inside the combo builder dropdown.
/// </summary>
public sealed record MarketComboProductOption(ProductStockSummaryDto Summary)
{
    public int ProductId => Summary.ProductId;
    public string ProductName => Summary.ProductName;
    public string ProductSku => Summary.ProductSku;
    public int AvailableStock => Summary.TotalStock;
    public decimal SalePrice => Summary.SalePrice;
    public decimal PurchasePrice => Summary.PurchasePrice;
    public string DisplayLabel => $"{Summary.ProductName} ({Summary.ProductSku}) · Stock: {Summary.TotalStock} u.";
}

/// <summary>
/// Component row inside <see cref="MarketComboFormViewModel"/> exposing live stock deduction and shortage feedback.
/// </summary>
public sealed record MarketComboComponentLine(
    int ProductId,
    string ProductName,
    string ProductSku,
    int QuantityPerCombo,
    decimal UnitPrice,
    decimal PurchasePrice,
    int AvailableStock,
    int ComboQuantity,
    string CurrencyCode)
{
    public int TotalToDeduct => QuantityPerCombo * Math.Max(1, ComboQuantity);
    public int RemainingStock => AvailableStock - TotalToDeduct;
    public bool HasInsufficientStock => RemainingStock < 0;
    public decimal LineTotal => UnitPrice * QuantityPerCombo;
    public string QuantityPerComboLabel => $"{QuantityPerCombo} u.";
    public string DeductionLabel => $"-{TotalToDeduct} u.";
    public string AvailableStockLabel => $"{AvailableStock} u.";
    public string RemainingStockLabel => HasInsufficientStock
        ? $"Faltan {-RemainingStock} u."
        : $"{RemainingStock} u.";
    public string LineTotalFormatted => CurrencyFormatter.Format(LineTotal, CurrencyCode);
}

/// <summary>
/// Modal ViewModel for creating an independent market combo product in inventory with live per-component
/// stock deduction preview, shortage blocking, and atomic persistence.
/// </summary>
public partial class MarketComboFormViewModel : ObservableObject
{
    private readonly IInventoryService _inventoryService;
    private readonly string _currencyCode;
    private readonly int _defaultMinStock;

    [ObservableProperty]
    private MarketComboProductOption? _selectedProduct;

    [ObservableProperty]
    private string _quantityPerComboText = "1";

    [ObservableProperty]
    private string _comboName = string.Empty;

    [ObservableProperty]
    private string _comboSku = string.Empty;

    [ObservableProperty]
    private string _comboCategory = "Combos";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ParsedComboQuantity))]
    [NotifyPropertyChangedFor(nameof(HasAnyStockShortage))]
    [NotifyPropertyChangedFor(nameof(MaxAssemblableSummaryText))]
    [NotifyPropertyChangedFor(nameof(SaveButtonLabel))]
    [NotifyPropertyChangedFor(nameof(CanSave))]
    private string _comboQuantityText = "1";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SavingsSummaryText))]
    [NotifyPropertyChangedFor(nameof(HasSavingsSummary))]
    private string _salePriceText = string.Empty;

    [ObservableProperty]
    private bool _openBarcodeAfterSave = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFormError))]
    private string _formError = string.Empty;

    /// <summary>Raised when the dialog requests closure with save outcome (true = saved, false = cancelled).</summary>
    public event Action<bool>? RequestClose;

    /// <summary>Gets available inventory products ordered with in-stock products first.</summary>
    public ObservableCollection<MarketComboProductOption> AvailableProducts { get; } = new();

    /// <summary>Gets the component rows showing exact stock deductions for the combo.</summary>
    public ObservableCollection<MarketComboComponentLine> Components { get; } = new();

    /// <summary>Gets the persisted assembly result after a successful save.</summary>
    public AssembleMarketComboResultDto? CreatedResult { get; private set; }

    /// <summary>Gets the dialog window title.</summary>
    public string Title => "Crear Combo de Mercado";

    /// <summary>Gets the sale price label with active currency code.</summary>
    public string SalePriceLabel => $"PRECIO DEL COMBO ({_currencyCode})";

    /// <summary>Gets a currency-appropriate placeholder for the sale price field.</summary>
    public string PricePlaceholder => string.Equals(_currencyCode, "COP", StringComparison.OrdinalIgnoreCase)
        ? "Ej. 45.000"
        : "Ej. 15.00";

    /// <summary>Gets whether an error message is currently shown.</summary>
    public bool HasFormError => !string.IsNullOrWhiteSpace(FormError);

    /// <summary>Gets whether at least one component product has been added.</summary>
    public bool HasComponents => Components.Count > 0;

    /// <summary>Gets whether no components have been added yet.</summary>
    public bool HasNoComponents => Components.Count == 0;

    /// <summary>Gets the parsed positive combo count to assemble, or 0 when invalid.</summary>
    public int ParsedComboQuantity =>
        int.TryParse(ComboQuantityText?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var qty) && qty > 0
            ? qty
            : 0;

    /// <summary>Gets the total units per single combo across all component products.</summary>
    public int UnitsPerCombo => Components.Sum(c => c.QuantityPerCombo);

    /// <summary>Gets the total component units that will be deducted across all assembled combos.</summary>
    public int TotalUnitsToDeduct => Components.Sum(c => c.TotalToDeduct);

    /// <summary>Gets the undiscounted sum of individual sale prices for one combo.</summary>
    public decimal RegularComboTotal => Components.Sum(c => c.LineTotal);

    /// <summary>Gets the formatted regular individual price sum.</summary>
    public string RegularComboTotalFormatted => CurrencyFormatter.Format(RegularComboTotal, _currencyCode);

    /// <summary>Gets the maximum number of combos that can be assembled from current live stock.</summary>
    public int MaxAssemblableCombos => Components.Count == 0
        ? 0
        : Components.Min(c => c.QuantityPerCombo > 0 ? c.AvailableStock / c.QuantityPerCombo : 0);

    /// <summary>Gets whether any component row lacks sufficient stock for the requested combo quantity.</summary>
    public bool HasAnyStockShortage => Components.Any(c => c.HasInsufficientStock);

    /// <summary>Gets whether the combo can currently be saved and assembled.</summary>
    public bool CanSave => Components.Count > 0 && ParsedComboQuantity > 0 && !HasAnyStockShortage;

    /// <summary>Gets a plain-Spanish summary showing the maximum assemblable combos from live stock.</summary>
    public string MaxAssemblableSummaryText
    {
        get
        {
            if (Components.Count == 0)
                return "Agregue los productos que conforman el combo para ver el descuento exacto de inventario.";

            if (HasAnyStockShortage)
                return $"Stock insuficiente para {ParsedComboQuantity} combo(s). Máximo armable con stock actual: {MaxAssemblableCombos} combo(s).";

            return $"Stock suficiente. Máximo armable actual: {MaxAssemblableCombos} combo(s). Se descontarán {TotalUnitsToDeduct} u. en total.";
        }
    }

    /// <summary>Gets a live savings summary comparing combo sale price against individual component sum.</summary>
    public string SavingsSummaryText
    {
        get
        {
            if (Components.Count == 0 || RegularComboTotal <= 0m)
                return string.Empty;

            if (!MonetaryInputParser.TryParsePositive(SalePriceText, _currencyCode, out var comboPrice))
                return $"Suma individual ({UnitsPerCombo} u. por combo): {RegularComboTotalFormatted}";

            var savings = RegularComboTotal - comboPrice;
            if (savings > 0m)
            {
                var pct = Math.Round((savings / RegularComboTotal) * 100m, 1, MidpointRounding.AwayFromZero);
                return $"Suma individual: {RegularComboTotalFormatted} · Ahorro: {CurrencyFormatter.Format(savings, _currencyCode)} ({pct:0.#}%)";
            }

            return $"Suma individual ({UnitsPerCombo} u. por combo): {RegularComboTotalFormatted}";
        }
    }

    /// <summary>Gets whether the savings summary line should be shown.</summary>
    public bool HasSavingsSummary => !string.IsNullOrWhiteSpace(SavingsSummaryText);

    /// <summary>Gets the action button caption reflecting the number of combos to create.</summary>
    public string SaveButtonLabel => ParsedComboQuantity > 1
        ? $"Crear {ParsedComboQuantity} combos y descontar stock"
        : "Crear combo y descontar stock";

    /// <summary>
    /// Initializes a new instance of <see cref="MarketComboFormViewModel"/> loaded with live inventory stock summaries.
    /// </summary>
    public MarketComboFormViewModel(
        IInventoryService inventoryService,
        string currencyCode = "USD",
        int defaultMinStock = 2)
    {
        _inventoryService = inventoryService ?? throw new ArgumentNullException(nameof(inventoryService));
        _currencyCode = CurrencyFormatter.NormalizeCurrencyCode(currencyCode);
        _defaultMinStock = Math.Max(0, defaultMinStock);

        var products = _inventoryService.GetProductStockSummary()
            .OrderByDescending(p => p.TotalStock > 0)
            .ThenBy(p => p.ProductName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var product in products)
            AvailableProducts.Add(new MarketComboProductOption(product));

        SelectedProduct = AvailableProducts.FirstOrDefault(p => p.AvailableStock > 0)
            ?? AvailableProducts.FirstOrDefault();
    }

    partial void OnComboQuantityTextChanged(string value)
    {
        RefreshComponentDeductions();
    }

    /// <summary>Adds the selected product and per-combo quantity after validating available stock.</summary>
    [RelayCommand]
    public void AddComponent()
    {
        FormError = string.Empty;
        if (SelectedProduct == null)
        {
            FormError = "Seleccione un producto del inventario para agregarlo al combo.";
            return;
        }

        if (!int.TryParse(QuantityPerComboText?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var qty)
            || qty <= 0
            || qty > 999)
        {
            FormError = "Ingrese una cantidad válida entre 1 y 999 unidades por combo.";
            return;
        }

        if (SelectedProduct.AvailableStock <= 0)
        {
            FormError = $"\"{SelectedProduct.ProductName}\" no tiene stock disponible (0 u.).";
            return;
        }

        var comboQty = Math.Max(1, ParsedComboQuantity);
        var existingIndex = -1;
        for (var i = 0; i < Components.Count; i++)
        {
            if (Components[i].ProductId == SelectedProduct.ProductId)
            {
                existingIndex = i;
                break;
            }
        }

        var updatedPerCombo = existingIndex >= 0
            ? Components[existingIndex].QuantityPerCombo + qty
            : qty;

        if (updatedPerCombo > SelectedProduct.AvailableStock)
        {
            FormError = $"Stock insuficiente para \"{SelectedProduct.ProductName}\". Disponible: {SelectedProduct.AvailableStock} u., solicitado por combo: {updatedPerCombo} u.";
            return;
        }

        var line = new MarketComboComponentLine(
            SelectedProduct.ProductId,
            SelectedProduct.ProductName,
            SelectedProduct.ProductSku,
            updatedPerCombo,
            SelectedProduct.SalePrice,
            SelectedProduct.PurchasePrice,
            SelectedProduct.AvailableStock,
            comboQty,
            _currencyCode);

        if (existingIndex >= 0)
            Components[existingIndex] = line;
        else
            Components.Add(line);

        QuantityPerComboText = "1";
        SyncSuggestedPrice();
        NotifyCalculatedProperties();
    }

    /// <summary>Removes a component product from the combo composition.</summary>
    [RelayCommand]
    public void RemoveComponent(MarketComboComponentLine? line)
    {
        if (line == null || !Components.Remove(line))
            return;

        FormError = string.Empty;
        SyncSuggestedPrice();
        NotifyCalculatedProperties();
    }

    /// <summary>Applies a percentage discount preset (0%, 5%, 10%, 15%) over the sum of individual component prices.</summary>
    [RelayCommand]
    public void ApplyDiscount(string? percentText)
    {
        FormError = string.Empty;
        if (Components.Count == 0)
        {
            FormError = "Agregue al menos un producto antes de aplicar un descuento.";
            return;
        }

        if (!decimal.TryParse(percentText, NumberStyles.Number, CultureInfo.InvariantCulture, out var pct) || pct < 0m || pct > 90m)
            return;

        var decimals = string.Equals(_currencyCode, "COP", StringComparison.OrdinalIgnoreCase) ? 0 : 2;
        var discounted = Math.Round(RegularComboTotal * (1m - (pct / 100m)), decimals, MidpointRounding.AwayFromZero);
        SalePriceText = discounted.ToString(decimals == 0 ? "0" : "0.##", CultureInfo.InvariantCulture);
        OnPropertyChanged(nameof(SavingsSummaryText));
        OnPropertyChanged(nameof(HasSavingsSummary));
    }

    /// <summary>Validates stock and fields, creates the independent combo product, and deducts component stocks atomically.</summary>
    [RelayCommand]
    public void Save()
    {
        FormError = string.Empty;

        if (Components.Count == 0)
        {
            FormError = "Agregue al menos un producto componente para crear el combo.";
            return;
        }

        var comboQty = ParsedComboQuantity;
        if (comboQty <= 0)
        {
            FormError = "Ingrese una cantidad entera mayor a cero de combos a armar.";
            return;
        }

        RefreshComponentDeductions();
        if (HasAnyStockShortage)
        {
            FormError = $"No hay stock suficiente para armar {comboQty} combo(s). Máximo armable con el stock actual: {MaxAssemblableCombos}.";
            return;
        }

        var resolvedName = string.IsNullOrWhiteSpace(ComboName)
            ? BuildDefaultComboName()
            : ComboName.Trim();

        if (!MonetaryInputParser.TryParsePositive(SalePriceText, _currencyCode, out var salePrice))
        {
            FormError = "Ingrese un precio de venta válido mayor a cero para el combo.";
            return;
        }

        var request = new AssembleMarketComboRequest(
            Name: resolvedName,
            Sku: (ComboSku ?? string.Empty).Trim(),
            Category: string.IsNullOrWhiteSpace(ComboCategory) ? "Combos" : ComboCategory.Trim(),
            SalePrice: salePrice,
            ComboQuantity: comboQty,
            Components: Components
                .Select(c => new MarketComboComponentRequest(c.ProductId, c.QuantityPerCombo))
                .ToList(),
            MinStock: _defaultMinStock);

        try
        {
            CreatedResult = _inventoryService.AssembleMarketCombo(request);
            RequestClose?.Invoke(true);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            FormError = ex.Message;
        }
    }

    /// <summary>Cancels and closes the market combo dialog without modifying inventory.</summary>
    [RelayCommand]
    public void Cancel() => RequestClose?.Invoke(false);

    private void RefreshComponentDeductions()
    {
        var comboQty = Math.Max(1, ParsedComboQuantity);
        for (var i = 0; i < Components.Count; i++)
        {
            if (Components[i].ComboQuantity != comboQty)
                Components[i] = Components[i] with { ComboQuantity = comboQty };
        }

        NotifyCalculatedProperties();
    }

    private void SyncSuggestedPrice()
    {
        if (Components.Count == 0)
        {
            SalePriceText = string.Empty;
            return;
        }

        var decimals = string.Equals(_currencyCode, "COP", StringComparison.OrdinalIgnoreCase) ? 0 : 2;
        var suggested = Math.Round(RegularComboTotal, decimals, MidpointRounding.AwayFromZero);
        SalePriceText = suggested.ToString(decimals == 0 ? "0" : "0.##", CultureInfo.InvariantCulture);
    }

    private string BuildDefaultComboName()
    {
        if (Components.Count == 1)
            return $"Combo {Components[0].QuantityPerCombo}x {Components[0].ProductName}";

        return $"Combo Mercado ({Components.Count} productos)";
    }

    private void NotifyCalculatedProperties()
    {
        OnPropertyChanged(nameof(HasComponents));
        OnPropertyChanged(nameof(HasNoComponents));
        OnPropertyChanged(nameof(UnitsPerCombo));
        OnPropertyChanged(nameof(TotalUnitsToDeduct));
        OnPropertyChanged(nameof(RegularComboTotal));
        OnPropertyChanged(nameof(RegularComboTotalFormatted));
        OnPropertyChanged(nameof(MaxAssemblableCombos));
        OnPropertyChanged(nameof(HasAnyStockShortage));
        OnPropertyChanged(nameof(MaxAssemblableSummaryText));
        OnPropertyChanged(nameof(SavingsSummaryText));
        OnPropertyChanged(nameof(HasSavingsSummary));
        OnPropertyChanged(nameof(SaveButtonLabel));
        OnPropertyChanged(nameof(CanSave));
    }
}
