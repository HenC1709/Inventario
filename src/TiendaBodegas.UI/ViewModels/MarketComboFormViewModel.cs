using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.UI.Services;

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
/// stock deduction preview, shortage blocking, atomic persistence, and integrated Code 128 / EAN-13 barcode preview and export.
/// </summary>
public partial class MarketComboFormViewModel : ObservableObject
{
    private readonly IInventoryService _inventoryService;
    private readonly IBarcodeService? _barcodeService;
    private readonly IDialogService? _dialogService;
    private readonly IPdfExportService? _pdfExportService;
    private readonly IPrinterService? _printerService;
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
    [NotifyPropertyChangedFor(nameof(IsCode128Selected))]
    [NotifyPropertyChangedFor(nameof(IsEan13Selected))]
    [NotifyPropertyChangedFor(nameof(SkuPlaceholder))]
    private BarcodeSymbology _selectedSymbology = BarcodeSymbology.Code128;

    [ObservableProperty]
    private int _labelCopies = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBarcodePreview))]
    [NotifyPropertyChangedFor(nameof(BarcodePngBytes))]
    [NotifyPropertyChangedFor(nameof(BarcodeLabelTitle))]
    [NotifyPropertyChangedFor(nameof(BarcodeLabelSubtitle))]
    [NotifyPropertyChangedFor(nameof(BarcodeFormattedPrice))]
    [NotifyPropertyChangedFor(nameof(BarcodeHasPrice))]
    [NotifyPropertyChangedFor(nameof(BarcodeHumanReadableCode))]
    [NotifyPropertyChangedFor(nameof(BarcodeEncodedValue))]
    [NotifyPropertyChangedFor(nameof(BarcodeSymbologyLabel))]
    [NotifyPropertyChangedFor(nameof(CanExportBarcodePdf))]
    [NotifyPropertyChangedFor(nameof(CanPrintBarcodeLabel))]
    [NotifyPropertyChangedFor(nameof(CanSaveBarcodePng))]
    private BarcodeArtifactDto? _previewBarcodeArtifact;

    [ObservableProperty]
    private bool _openBarcodeAfterSave;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFormError))]
    private string _formError = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasInfoMessage))]
    private string _infoMessage = string.Empty;

    /// <summary>Raised when the dialog requests closure with save outcome (true = saved, false = cancelled).</summary>
    public event Action<bool>? RequestClose;

    /// <summary>Gets available inventory products ordered with in-stock products first.</summary>
    public ObservableCollection<MarketComboProductOption> AvailableProducts { get; } = new();

    /// <summary>Gets the component rows showing exact stock deductions for the combo.</summary>
    public ObservableCollection<MarketComboComponentLine> Components { get; } = new();

    /// <summary>Gets the persisted assembly result after a successful save.</summary>
    public AssembleMarketComboResultDto? CreatedResult { get; private set; }

    /// <summary>Gets the business name displayed on the live barcode label card.</summary>
    public string BusinessName { get; }

    /// <summary>Gets the dialog window title.</summary>
    public string Title => "Crear Combo de Mercado";

    /// <summary>Gets whether integrated barcode preview/export is available.</summary>
    public bool HasBarcodeService => _barcodeService != null;

    /// <summary>Gets whether Code 128 is selected for the combo barcode.</summary>
    public bool IsCode128Selected => SelectedSymbology == BarcodeSymbology.Code128;

    /// <summary>Gets whether EAN-13 is selected for the combo barcode.</summary>
    public bool IsEan13Selected => SelectedSymbology == BarcodeSymbology.Ean13;

    /// <summary>Gets the SKU placeholder reflecting the active barcode symbology.</summary>
    public string SkuPlaceholder => SelectedSymbology == BarcodeSymbology.Ean13
        ? "Auto EAN-13 (21...)"
        : "Auto CMB-...";

    /// <summary>Gets the sale price label with active currency code.</summary>
    public string SalePriceLabel => $"PRECIO DEL COMBO ({_currencyCode})";

    /// <summary>Gets a currency-appropriate placeholder for the sale price field.</summary>
    public string PricePlaceholder => string.Equals(_currencyCode, "COP", StringComparison.OrdinalIgnoreCase)
        ? "Ej. 45.000"
        : "Ej. 15.00";

    /// <summary>Gets whether an error message is currently shown.</summary>
    public bool HasFormError => !string.IsNullOrWhiteSpace(FormError);

    /// <summary>Gets whether an informational feedback message (such as PNG/PDF saved) is shown.</summary>
    public bool HasInfoMessage => !string.IsNullOrWhiteSpace(InfoMessage);

    /// <summary>Gets whether at least one component product has been added.</summary>
    public bool HasComponents => Components.Count > 0;

    /// <summary>Gets whether no components have been added yet.</summary>
    public bool HasNoComponents => Components.Count == 0;

    /// <summary>Gets whether a live barcode preview artifact is ready.</summary>
    public bool HasBarcodePreview => PreviewBarcodeArtifact != null && PreviewBarcodeArtifact.PngBytes.Length > 0;

    /// <summary>Gets the PNG bytes of the live combo barcode preview.</summary>
    public byte[]? BarcodePngBytes => PreviewBarcodeArtifact?.PngBytes;

    /// <summary>Gets the title displayed on the live barcode label card.</summary>
    public string BarcodeLabelTitle => PreviewBarcodeArtifact?.Title ?? string.Empty;

    /// <summary>Gets the component summary subtitle displayed beneath the barcode.</summary>
    public string BarcodeLabelSubtitle => PreviewBarcodeArtifact?.Subtitle ?? string.Empty;

    /// <summary>Gets the formatted sale price shown on the barcode label card.</summary>
    public string BarcodeFormattedPrice => PreviewBarcodeArtifact?.FormattedPrice ?? string.Empty;

    /// <summary>Gets whether the barcode label card displays a formatted price.</summary>
    public bool BarcodeHasPrice => PreviewBarcodeArtifact?.HasPrice == true;

    /// <summary>Gets the human-readable barcode digits or SKU.</summary>
    public string BarcodeHumanReadableCode => PreviewBarcodeArtifact?.HumanReadableCode ?? string.Empty;

    /// <summary>Gets the exact encoded value inside the bars.</summary>
    public string BarcodeEncodedValue => PreviewBarcodeArtifact?.EncodedValue ?? string.Empty;

    /// <summary>Gets the display label of the active symbology (Code 128 or EAN-13).</summary>
    public string BarcodeSymbologyLabel => PreviewBarcodeArtifact?.SymbologyLabel ?? BarcodeValueHelper.GetSymbologyLabel(SelectedSymbology);

    /// <summary>Gets whether saving the barcode PNG is available.</summary>
    public bool CanSaveBarcodePng => HasBarcodePreview && _dialogService != null;

    /// <summary>Gets whether exporting the barcode sheet to PDF is available.</summary>
    public bool CanExportBarcodePdf => HasBarcodePreview && _dialogService != null && _pdfExportService != null;

    /// <summary>Gets whether printing the 80 mm barcode label is available.</summary>
    public bool CanPrintBarcodeLabel => HasBarcodePreview && _printerService != null;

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
                return string.Empty;

            if (HasAnyStockShortage)
                return $"Stock insuficiente para {ParsedComboQuantity} combo(s). Máximo armable con stock actual: {MaxAssemblableCombos} combo(s).";

            return $"Stock suficiente · Máximo armable: {MaxAssemblableCombos} combo(s) · Total a descontar: {TotalUnitsToDeduct} u.";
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
    /// Initializes a new instance of <see cref="MarketComboFormViewModel"/> loaded with live inventory stock summaries
    /// and optional barcode preview/export services.
    /// </summary>
    public MarketComboFormViewModel(
        IInventoryService inventoryService,
        string currencyCode = "USD",
        int defaultMinStock = 2,
        IBarcodeService? barcodeService = null,
        IDialogService? dialogService = null,
        IPdfExportService? pdfExportService = null,
        IPrinterService? printerService = null,
        string? businessName = null)
    {
        _inventoryService = inventoryService ?? throw new ArgumentNullException(nameof(inventoryService));
        _barcodeService = barcodeService;
        _dialogService = dialogService;
        _pdfExportService = pdfExportService;
        _printerService = printerService;
        _currencyCode = CurrencyFormatter.NormalizeCurrencyCode(currencyCode);
        _defaultMinStock = Math.Max(0, defaultMinStock);
        BusinessName = string.IsNullOrWhiteSpace(businessName) ? "Almacén Central" : businessName.Trim();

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
        if (ParsedComboQuantity is >= 1 and <= 30)
            LabelCopies = ParsedComboQuantity;
    }

    partial void OnComboNameChanged(string value) => RefreshBarcodePreview();

    partial void OnComboSkuChanged(string value) => RefreshBarcodePreview();

    partial void OnSalePriceTextChanged(string value) => RefreshBarcodePreview();

    /// <summary>Switches the combo barcode preview and derived SKU to Code 128.</summary>
    [RelayCommand]
    public void SelectCode128()
    {
        if (SelectedSymbology == BarcodeSymbology.Code128)
            return;

        SelectedSymbology = BarcodeSymbology.Code128;
        RefreshBarcodePreview();
    }

    /// <summary>Switches the combo barcode preview and derived SKU to EAN-13 (13 digits, prefix 21).</summary>
    [RelayCommand]
    public void SelectEan13()
    {
        if (SelectedSymbology == BarcodeSymbology.Ean13)
            return;

        SelectedSymbology = BarcodeSymbology.Ean13;
        RefreshBarcodePreview();
    }

    /// <summary>Increases label copies count up to 30.</summary>
    [RelayCommand]
    public void IncreaseLabelCopies()
    {
        if (LabelCopies < 30)
            LabelCopies++;
    }

    /// <summary>Decreases label copies count down to 1.</summary>
    [RelayCommand]
    public void DecreaseLabelCopies()
    {
        if (LabelCopies > 1)
            LabelCopies--;
    }

    /// <summary>Adds the selected product and per-combo quantity after validating available stock.</summary>
    [RelayCommand]
    public void AddComponent()
    {
        ClearFeedback();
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
        RefreshBarcodePreview();
    }

    /// <summary>Removes a component product from the combo composition.</summary>
    [RelayCommand]
    public void RemoveComponent(MarketComboComponentLine? line)
    {
        if (line == null || !Components.Remove(line))
            return;

        ClearFeedback();
        SyncSuggestedPrice();
        NotifyCalculatedProperties();
        RefreshBarcodePreview();
    }

    /// <summary>Applies a percentage discount preset (0%, 5%, 10%, 15%) over the sum of individual component prices.</summary>
    [RelayCommand]
    public void ApplyDiscount(string? percentText)
    {
        ClearFeedback();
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
        RefreshBarcodePreview();
    }

    /// <summary>Saves the live combo barcode image as a PNG file.</summary>
    [RelayCommand]
    public void SaveBarcodePng()
    {
        ClearFeedback();
        if (PreviewBarcodeArtifact == null || _dialogService == null)
            return;

        var path = _dialogService.ShowSaveFileDialog(
            PreviewBarcodeArtifact.SuggestedFileName,
            "Imagen PNG (*.png)|*.png");
        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            File.WriteAllBytes(path, PreviewBarcodeArtifact.PngBytes);
            InfoMessage = "Imagen PNG del código de barras del combo guardada correctamente.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            FormError = $"No se pudo guardar el archivo PNG: {ex.Message}";
        }
    }

    /// <summary>Exports an A4 PDF label sheet for the live combo barcode.</summary>
    [RelayCommand]
    public void ExportBarcodePdf()
    {
        ClearFeedback();
        if (PreviewBarcodeArtifact == null || _dialogService == null || _pdfExportService == null)
            return;

        var suggestedPdf = Path.ChangeExtension(PreviewBarcodeArtifact.SuggestedFileName, ".pdf");
        var path = _dialogService.ShowSaveFileDialog(suggestedPdf, "Documento PDF (*.pdf)|*.pdf");
        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            var pdfBytes = _pdfExportService.GenerateBarcodeLabelsPdf([PreviewBarcodeArtifact], BusinessName, LabelCopies);
            File.WriteAllBytes(path, pdfBytes);
            InfoMessage = $"Hoja PDF exportada con {LabelCopies} etiqueta(s) {PreviewBarcodeArtifact.SymbologyLabel}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            FormError = $"No se pudo exportar el PDF de etiquetas: {ex.Message}";
        }
    }

    /// <summary>Prints the live combo barcode label on an 80 mm thermal printer.</summary>
    [RelayCommand]
    public void PrintBarcodeLabel()
    {
        ClearFeedback();
        if (PreviewBarcodeArtifact == null || _printerService == null)
            return;

        try
        {
            if (_printerService.PrintBarcodeLabel(PreviewBarcodeArtifact, BusinessName, LabelCopies))
                InfoMessage = $"Se enviaron {LabelCopies} etiqueta(s) {PreviewBarcodeArtifact.SymbologyLabel} a impresión 80 mm.";
        }
        catch (Exception ex)
        {
            FormError = $"No se pudo imprimir la etiqueta: {ex.Message}";
        }
    }

    /// <summary>Copies the live combo barcode value to the clipboard.</summary>
    [RelayCommand]
    public void CopyBarcodeCode()
    {
        ClearFeedback();
        if (PreviewBarcodeArtifact == null || _dialogService == null)
            return;

        try
        {
            _dialogService.CopyTextToClipboard(PreviewBarcodeArtifact.EncodedValue);
            InfoMessage = $"Código {PreviewBarcodeArtifact.EncodedValue} copiado al portapapeles.";
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.ExternalException)
        {
            FormError = ex.Message;
        }
    }

    /// <summary>Validates stock and fields, creates the independent combo product, and deducts component stocks atomically.</summary>
    [RelayCommand]
    public void Save()
    {
        ClearFeedback();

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

        // Persist the exact barcode shown in the live preview (Code 128 CMB-... or EAN-13 21...) as the product SKU.
        var resolvedSku = ResolveEffectiveBarcodeValue(resolvedName);

        var request = new AssembleMarketComboRequest(
            Name: resolvedName,
            Sku: resolvedSku,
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

    private void RefreshBarcodePreview()
    {
        if (_barcodeService == null || Components.Count == 0)
        {
            PreviewBarcodeArtifact = null;
            return;
        }

        var resolvedName = string.IsNullOrWhiteSpace(ComboName)
            ? BuildDefaultComboName()
            : ComboName.Trim();

        var resolvedCode = ResolveEffectiveBarcodeValue(resolvedName);
        var formattedPrice = MonetaryInputParser.TryParsePositive(SalePriceText, _currencyCode, out var parsedPrice)
            ? CurrencyFormatter.Format(parsedPrice, _currencyCode, includeCodePrefix: false)
            : CurrencyFormatter.Format(RegularComboTotal, _currencyCode, includeCodePrefix: false);

        var parts = Components.Take(3).Select(i => $"{i.QuantityPerCombo}x {i.ProductName}").ToList();
        if (Components.Count > 3)
            parts.Add($"+{Components.Count - 3} más");
        var subtitle = $"Combo ({UnitsPerCombo} u.): {string.Join(" + ", parts)}";

        try
        {
            PreviewBarcodeArtifact = _barcodeService.CreateCustomBarcode(
                resolvedName,
                resolvedCode,
                SelectedSymbology,
                subtitle: subtitle,
                formattedPrice: formattedPrice);
        }
        catch (ArgumentException ex)
        {
            PreviewBarcodeArtifact = null;
            FormError = ex.Message;
        }
    }

    private string ResolveEffectiveBarcodeValue(string resolvedName)
    {
        if (!string.IsNullOrWhiteSpace(ComboSku))
            return ComboSku.Trim();

        var comboItems = Components
            .Select(c => new MarketComboItemDto(
                c.ProductId,
                c.ProductName,
                c.ProductSku,
                c.QuantityPerCombo,
                c.UnitPrice,
                c.CurrencyCode))
            .ToList();

        return BarcodeLabelViewModel.DeriveComboBarcodeValue(SelectedSymbology, resolvedName, comboItems);
    }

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

    private void ClearFeedback()
    {
        FormError = string.Empty;
        InfoMessage = string.Empty;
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
