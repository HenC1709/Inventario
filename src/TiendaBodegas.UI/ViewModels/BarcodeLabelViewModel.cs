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
/// Modal ViewModel for generating, previewing, exporting (PNG and A4 PDF shelf sheets),
/// and printing (80 mm thermal shelf labels) Code 128 and EAN-13 product barcodes.
/// </summary>
public partial class BarcodeLabelViewModel : ObservableObject
{
    private readonly IBarcodeService _barcodeService;
    private readonly IDialogService _dialogService;
    private readonly IPdfExportService? _pdfExportService;
    private readonly IPrinterService? _printerService;
    private readonly ISettingsService? _settingsService;
    private readonly ProductStockSummaryDto? _fixedProduct;
    private readonly IReadOnlyList<ProductStockSummaryDto> _batchProducts;
    private readonly string _currencyCode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasArtifact))]
    [NotifyPropertyChangedFor(nameof(HasNoArtifact))]
    [NotifyPropertyChangedFor(nameof(BarcodePngBytes))]
    [NotifyPropertyChangedFor(nameof(LabelTitle))]
    [NotifyPropertyChangedFor(nameof(LabelSubtitle))]
    [NotifyPropertyChangedFor(nameof(FormattedPrice))]
    [NotifyPropertyChangedFor(nameof(HasPrice))]
    [NotifyPropertyChangedFor(nameof(HumanReadableCode))]
    [NotifyPropertyChangedFor(nameof(EncodedValue))]
    [NotifyPropertyChangedFor(nameof(SymbologyLabel))]
    [NotifyPropertyChangedFor(nameof(ShowDerivedEan13Notice))]
    [NotifyPropertyChangedFor(nameof(CanExportPdf))]
    [NotifyPropertyChangedFor(nameof(CanPrintLabel))]
    private BarcodeArtifactDto? _currentArtifact;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCode128Selected))]
    [NotifyPropertyChangedFor(nameof(IsEan13Selected))]
    [NotifyPropertyChangedFor(nameof(CodeInputHint))]
    [NotifyPropertyChangedFor(nameof(BatchPdfButtonLabel))]
    [NotifyPropertyChangedFor(nameof(GuideHeading))]
    [NotifyPropertyChangedFor(nameof(GuideDescription))]
    private BarcodeSymbology _selectedSymbology = BarcodeSymbology.Code128;

    [ObservableProperty]
    private string _windowTitle = "Etiqueta de Código de Barras";

    [ObservableProperty]
    private string _windowSubtitle = "Vista previa de estantería en Code 128 y EAN-13";

    [ObservableProperty]
    private string _businessName = "Almacén Central";

    [ObservableProperty]
    private bool _isCustomMode;

    [ObservableProperty]
    private string _customTitle = string.Empty;

    [ObservableProperty]
    private string _customCodeInput = string.Empty;

    [ObservableProperty]
    private string _customPriceText = string.Empty;

    [ObservableProperty]
    private int _copies = 1;

    [ObservableProperty]
    private ProductStockSummaryDto? _selectedStudioProduct;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private bool _isErrorMessage;

    /// <summary>Raised when the modal requests closure.</summary>
    public event Action? RequestClose;

    /// <summary>Gets the selectable inventory products available in studio mode.</summary>
    public ObservableCollection<ProductStockSummaryDto> StudioProducts { get; } = new();

    /// <summary>Gets whether a generated barcode artifact is ready for preview, export, or printing.</summary>
    public bool HasArtifact => CurrentArtifact != null && CurrentArtifact.PngBytes.Length > 0;

    /// <summary>Gets whether no barcode artifact has been generated yet.</summary>
    public bool HasNoArtifact => !HasArtifact;

    /// <summary>Gets whether Code 128 is the active symbology.</summary>
    public bool IsCode128Selected => SelectedSymbology == BarcodeSymbology.Code128;

    /// <summary>Gets whether EAN-13 is the active symbology.</summary>
    public bool IsEan13Selected => SelectedSymbology == BarcodeSymbology.Ean13;

    /// <summary>Gets whether the modal was opened for a specific product row rather than custom/batch mode.</summary>
    public bool IsProductMode => _fixedProduct != null;

    /// <summary>Gets whether visible inventory products are available for batch A4 PDF shelf-label export.</summary>
    public bool HasBatchProducts => _batchProducts.Count > 0 && _pdfExportService != null;

    /// <summary>Gets the label for the batch PDF export button reflecting the active count and symbology.</summary>
    public string BatchPdfButtonLabel =>
        $"Hoja PDF ({_batchProducts.Count} productos · {BarcodeValueHelper.GetSymbologyLabel(SelectedSymbology)})";

    /// <summary>Gets the PNG bytes rendered by the crisp barcode preview image.</summary>
    public byte[]? BarcodePngBytes => CurrentArtifact?.PngBytes;

    /// <summary>Gets the product or custom label title displayed on the shelf card.</summary>
    public string LabelTitle => CurrentArtifact?.Title ?? "Sin etiqueta generada";

    /// <summary>Gets the secondary metadata line displayed below the title.</summary>
    public string LabelSubtitle => CurrentArtifact?.Subtitle ?? string.Empty;

    /// <summary>Gets the formatted sale price shown on the shelf card when present.</summary>
    public string FormattedPrice => CurrentArtifact?.FormattedPrice ?? string.Empty;

    /// <summary>Gets whether the active shelf label includes a formatted price.</summary>
    public bool HasPrice => CurrentArtifact?.HasPrice == true;

    /// <summary>Gets the human-readable digits/SKU printed beneath the bars.</summary>
    public string HumanReadableCode => CurrentArtifact?.HumanReadableCode ?? string.Empty;

    /// <summary>Gets the raw encoded value inside the bars.</summary>
    public string EncodedValue => CurrentArtifact?.EncodedValue ?? string.Empty;

    /// <summary>Gets the display name of the active symbology (Code 128 or EAN-13).</summary>
    public string SymbologyLabel => CurrentArtifact?.SymbologyLabel ?? BarcodeValueHelper.GetSymbologyLabel(SelectedSymbology);

    /// <summary>Gets whether the current EAN-13 was automatically derived as a valid GS1 internal code (prefix 20).</summary>
    public bool ShowDerivedEan13Notice => CurrentArtifact?.IsAutoDerivedEan13 == true;

    /// <summary>Gets context-aware placeholder/guidance for the code input field.</summary>
    public string CodeInputHint => SelectedSymbology == BarcodeSymbology.Ean13
        ? "Ej. 7702004001235 (los 12 o 13 números del empaque)"
        : "Ej. SKU-10482 (letras sin tilde y números)";

    /// <summary>Gets whether A4 PDF shelf-label export is available.</summary>
    public bool CanExportPdf => HasArtifact && _pdfExportService != null;

    /// <summary>Gets whether 80 mm thermal shelf-label printing is available.</summary>
    public bool CanPrintLabel => HasArtifact && _printerService != null;

    /// <summary>Gets a plain-Spanish heading introducing the barcode usage guide.</summary>
    public string GuideHeading => SelectedSymbology == BarcodeSymbology.Ean13
        ? "¿Cuándo usar el código de 13 números (EAN-13)?"
        : "¿Para qué sirve esta etiqueta de código de barras?";

    /// <summary>Gets a jargon-free Spanish explanation tailored to everyday store operators.</summary>
    public string GuideDescription => SelectedSymbology == BarcodeSymbology.Ean13
        ? "Es el código de 13 números que traen de fábrica casi todos los productos en la caja o bolsa (como arroz, café o bebidas). Si el producto ya trae ese número impreso, escríbalo arriba; si no lo tiene, puede usar el número que creamos automáticamente para su tienda."
        : "Estas rayas negras y blancas funcionan como las etiquetas de precio del supermercado. Si las imprime y las pega en el estante o en el producto, después solo tiene que pasar el lector de barras para encontrarlo y venderlo más rápido, sin escribir nada a mano.";

    /// <summary>Gets concise step-by-step instructions written in clear everyday Spanish.</summary>
    public IReadOnlyList<string> GuideSteps { get; } = new[]
    {
        "1. Deje 'Code 128' para usar el código normal de su tienda (letras y números), o elija 'EAN-13' si prefiere un código de solo 13 números.",
        "2. En 'Copias' escoja cuántas etiquetas iguales necesita (por ejemplo 3, 6 o 12 para varios productos del mismo estante).",
        "3. Pulse 'Imprimir 80 mm' si tiene impresora de tirilla, 'Exportar PDF' para imprimir varias etiquetas en una hoja y recortarlas, o 'Guardar PNG' para guardarla como foto."
    };

    /// <summary>
    /// Initializes a new instance of <see cref="BarcodeLabelViewModel"/>.
    /// Pass <paramref name="product"/> for a single-product shelf label, or <c>null</c> with optional <paramref name="batchProducts"/> for studio/batch mode.
    /// </summary>
    public BarcodeLabelViewModel(
        IBarcodeService barcodeService,
        IDialogService dialogService,
        ProductStockSummaryDto? product = null,
        IPdfExportService? pdfExportService = null,
        IPrinterService? printerService = null,
        ISettingsService? settingsService = null,
        string? currencyCode = null,
        IEnumerable<ProductStockSummaryDto>? batchProducts = null)
    {
        _barcodeService = barcodeService;
        _dialogService = dialogService;
        _pdfExportService = pdfExportService;
        _printerService = printerService;
        _settingsService = settingsService;
        _fixedProduct = product;
        _batchProducts = batchProducts?.ToList() ?? new List<ProductStockSummaryDto>();

        var settings = _settingsService?.GetSettings();
        _businessName = string.IsNullOrWhiteSpace(settings?.BusinessName)
            ? "Almacén Central"
            : settings.BusinessName.Trim();
        _currencyCode = CurrencyFormatter.NormalizeCurrencyCode(currencyCode ?? settings?.CurrencyCode);

        foreach (var item in _batchProducts)
            StudioProducts.Add(item);

        if (_fixedProduct != null)
        {
            _isCustomMode = false;
            _windowTitle = "Código de Barras del Producto";
            _windowSubtitle = $"{_fixedProduct.ProductName} · SKU {_fixedProduct.ProductSku}";
            RegenerateForFixedProduct();
        }
        else
        {
            _isCustomMode = true;
            _windowTitle = "Generador de Códigos de Barras";
            _windowSubtitle = _batchProducts.Count > 0
                ? $"Cree etiquetas Code 128 / EAN-13 o exporte las {_batchProducts.Count} etiquetas visibles en PDF"
                : "Cree etiquetas de estantería en formato Code 128 o EAN-13";

            if (StudioProducts.Count > 0)
            {
                SelectedStudioProduct = StudioProducts[0];
            }
        }
    }

    partial void OnSelectedStudioProductChanged(ProductStockSummaryDto? value)
    {
        if (!IsCustomMode || value == null)
            return;

        ClearStatus();
        CustomTitle = value.ProductName;
        CustomCodeInput = SelectedSymbology == BarcodeSymbology.Ean13
            ? (BarcodeValueHelper.TryNormalizeEan13(value.ProductSku, out var normalized, out _)
                ? normalized
                : BarcodeValueHelper.DeriveInternalEan13(value.ProductId, value.ProductSku))
            : value.ProductSku;
        CustomPriceText = CurrencyFormatter.Format(value.SalePrice, _currencyCode);
        CurrentArtifact = _barcodeService.CreateProductBarcode(value, SelectedSymbology, _currencyCode);
    }

    /// <summary>Switches active symbology to Code 128 and regenerates the preview.</summary>
    [RelayCommand]
    public void SelectCode128()
    {
        if (SelectedSymbology == BarcodeSymbology.Code128)
            return;

        SelectedSymbology = BarcodeSymbology.Code128;
        RefreshForSymbologyChange();
    }

    /// <summary>Switches active symbology to EAN-13 and regenerates the preview.</summary>
    [RelayCommand]
    public void SelectEan13()
    {
        if (SelectedSymbology == BarcodeSymbology.Ean13)
            return;

        SelectedSymbology = BarcodeSymbology.Ean13;
        RefreshForSymbologyChange();
    }

    /// <summary>Increments label copy count up to 30.</summary>
    [RelayCommand]
    public void IncreaseCopies()
    {
        if (Copies < 30)
            Copies++;
    }

    /// <summary>Decrements label copy count down to 1.</summary>
    [RelayCommand]
    public void DecreaseCopies()
    {
        if (Copies > 1)
            Copies--;
    }

    /// <summary>Sets a quick preset copy count (such as 1, 3, 6, or 12).</summary>
    [RelayCommand]
    public void SetCopiesPreset(string? value)
    {
        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            Copies = Math.Clamp(parsed, 1, 30);
    }

    /// <summary>
    /// Generates or refreshes the barcode preview from the current product or manual input fields.
    /// </summary>
    [RelayCommand]
    public void GenerateBarcode()
    {
        ClearStatus();
        try
        {
            if (_fixedProduct != null)
            {
                var overrideCode = string.IsNullOrWhiteSpace(CustomCodeInput) ? null : CustomCodeInput.Trim();
                CurrentArtifact = _barcodeService.CreateProductBarcode(
                    _fixedProduct,
                    SelectedSymbology,
                    _currencyCode,
                    overrideCode);
                SetSuccessStatus($"Código {CurrentArtifact.SymbologyLabel} generado: {CurrentArtifact.HumanReadableCode}.");
                return;
            }

            CurrentArtifact = _barcodeService.CreateCustomBarcode(
                CustomTitle,
                CustomCodeInput,
                SelectedSymbology,
                subtitle: SelectedStudioProduct != null ? $"SKU: {SelectedStudioProduct.ProductSku}" : null,
                formattedPrice: CustomPriceText);
            SetSuccessStatus($"Etiqueta {CurrentArtifact.SymbologyLabel} generada correctamente.");
        }
        catch (ArgumentException ex)
        {
            SetErrorStatus(ex.Message);
        }
    }

    /// <summary>Saves the active barcode PNG image to a user-selected file path.</summary>
    [RelayCommand]
    public void SavePng()
    {
        ClearStatus();
        if (CurrentArtifact == null)
        {
            SetErrorStatus("Primero genere un código de barras para guardar la imagen.");
            return;
        }

        var path = _dialogService.ShowSaveFileDialog(
            CurrentArtifact.SuggestedFileName,
            "Imagen PNG (*.png)|*.png");
        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            File.WriteAllBytes(path, CurrentArtifact.PngBytes);
            SetSuccessStatus("Imagen PNG del código de barras guardada correctamente.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetErrorStatus($"No se pudo guardar el archivo PNG: {ex.Message}");
        }
    }

    /// <summary>Exports an A4 PDF shelf-label sheet containing <see cref="Copies"/> copies of the current barcode.</summary>
    [RelayCommand]
    public void ExportPdf()
    {
        ClearStatus();
        if (CurrentArtifact == null)
        {
            SetErrorStatus("Primero genere un código de barras para exportar a PDF.");
            return;
        }

        if (_pdfExportService == null)
        {
            SetErrorStatus("El servicio de exportación PDF no está disponible.");
            return;
        }

        var suggestedPdf = Path.ChangeExtension(CurrentArtifact.SuggestedFileName, ".pdf");
        var path = _dialogService.ShowSaveFileDialog(suggestedPdf, "Documento PDF (*.pdf)|*.pdf");
        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            var pdfBytes = _pdfExportService.GenerateBarcodeLabelsPdf([CurrentArtifact], BusinessName, Copies);
            File.WriteAllBytes(path, pdfBytes);
            SetSuccessStatus($"Hoja PDF exportada con {Copies} etiqueta(s) {CurrentArtifact.SymbologyLabel}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            SetErrorStatus($"No se pudo exportar el PDF de etiquetas: {ex.Message}");
        }
    }

    /// <summary>Exports a batch A4 PDF shelf-label sheet for all visible inventory products in the active symbology.</summary>
    [RelayCommand]
    public void ExportBatchPdf()
    {
        ClearStatus();
        if (_batchProducts.Count == 0 || _pdfExportService == null)
        {
            SetErrorStatus("No hay productos visibles para exportar en lote.");
            return;
        }

        var symbologyTag = SelectedSymbology == BarcodeSymbology.Ean13 ? "ean13" : "code128";
        var path = _dialogService.ShowSaveFileDialog(
            $"etiquetas_inventario_{symbologyTag}_{DateTime.Now:yyyyMMdd}.pdf",
            "Documento PDF (*.pdf)|*.pdf");
        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            var artifacts = _batchProducts
                .Select(p => _barcodeService.CreateProductBarcode(p, SelectedSymbology, _currencyCode))
                .ToList();
            var pdfBytes = _pdfExportService.GenerateBarcodeLabelsPdf(artifacts, BusinessName, Copies);
            File.WriteAllBytes(path, pdfBytes);
            SetSuccessStatus($"Hoja PDF exportada con {artifacts.Count * Copies} etiquetas ({artifacts.Count} productos).");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            SetErrorStatus($"No se pudo exportar la hoja PDF de etiquetas: {ex.Message}");
        }
    }

    /// <summary>Sends <see cref="Copies"/> thermal shelf labels to the 80 mm printer.</summary>
    [RelayCommand]
    public void PrintLabel()
    {
        ClearStatus();
        if (CurrentArtifact == null)
        {
            SetErrorStatus("Primero genere un código de barras para imprimir.");
            return;
        }

        if (_printerService == null)
        {
            SetErrorStatus("El servicio de impresión no está disponible.");
            return;
        }

        try
        {
            if (_printerService.PrintBarcodeLabel(CurrentArtifact, BusinessName, Copies))
                SetSuccessStatus($"Se enviaron {Copies} etiqueta(s) {CurrentArtifact.SymbologyLabel} a impresión 80 mm.");
        }
        catch (Exception ex)
        {
            SetErrorStatus($"No se pudo imprimir la etiqueta: {ex.Message}");
        }
    }

    /// <summary>Copies the active encoded barcode value to the system clipboard.</summary>
    [RelayCommand]
    public void CopyCode()
    {
        if (CurrentArtifact == null)
            return;

        _dialogService.CopyTextToClipboard(CurrentArtifact.EncodedValue);
        SetSuccessStatus($"Código {CurrentArtifact.EncodedValue} copiado al portapapeles.");
    }

    /// <summary>Closes the barcode label modal dialog.</summary>
    [RelayCommand]
    public void Close() => RequestClose?.Invoke();

    private void RefreshForSymbologyChange()
    {
        ClearStatus();
        if (_fixedProduct != null)
        {
            CustomCodeInput = string.Empty;
            RegenerateForFixedProduct();
            return;
        }

        if (SelectedStudioProduct != null)
        {
            OnSelectedStudioProductChanged(SelectedStudioProduct);
            return;
        }

        if (!string.IsNullOrWhiteSpace(CustomCodeInput))
            GenerateBarcode();
    }

    private void RegenerateForFixedProduct()
    {
        if (_fixedProduct == null)
            return;

        try
        {
            CurrentArtifact = _barcodeService.CreateProductBarcode(_fixedProduct, SelectedSymbology, _currencyCode);
        }
        catch (ArgumentException ex)
        {
            CurrentArtifact = null;
            SetErrorStatus(ex.Message);
        }
    }

    private void ClearStatus()
    {
        StatusMessage = string.Empty;
        IsErrorMessage = false;
    }

    private void SetSuccessStatus(string message)
    {
        IsErrorMessage = false;
        StatusMessage = message;
    }

    private void SetErrorStatus(string message)
    {
        IsErrorMessage = true;
        StatusMessage = message;
    }
}
