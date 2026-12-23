using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.UI.Services;

namespace TiendaBodegas.UI.ViewModels;

/// <summary>
/// ViewModel powering the E6.4 barcode scanner modal: USB/Bluetooth HID fast capture,
/// live plain-Spanish feedback while typing by hand, image decoding (PNG/JPG/BMP),
/// and on-the-fly sales registration, stock adjustments, and Inventory location.
/// </summary>
public partial class BarcodeScannerViewModel : ObservableObject
{
    private readonly IBarcodeScannerService _barcodeScannerService;
    private readonly IInventoryService _inventoryService;
    private readonly IDialogService _dialogService;
    private readonly IBarcodeImageReader? _barcodeImageReader;
    private readonly ISettingsService? _settingsService;
    private readonly bool _allowLocateProduct;
    private readonly string _currencyCode;

    [ObservableProperty]
    private string _windowTitle = "Leer código de barras";

    [ObservableProperty]
    private string _windowSubtitle = "Pase el lector de barras, cargue una foto o escriba el código a mano con ayuda en vivo";

    [ObservableProperty]
    private string _scannedInputText = string.Empty;

    [ObservableProperty]
    private ManualBarcodeFeedbackTone _manualFeedbackTone = ManualBarcodeFeedbackTone.Neutral;

    [ObservableProperty]
    private string _manualFeedbackHeadline = "Listo para escanear o escribir a mano";

    [ObservableProperty]
    private string _manualFeedbackHelper = "Pase el lector por las barras del producto o escriba el código (por ejemplo SKU-10482 o los 13 números del empaque).";

    [ObservableProperty]
    private int _actionQuantity = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowQuickPaymentReference))]
    [NotifyPropertyChangedFor(nameof(QuickPaymentReferenceLabel))]
    [NotifyPropertyChangedFor(nameof(ShowQuickCustomerName))]
    [NotifyPropertyChangedFor(nameof(SaleButtonLabel))]
    private PaymentMethodType _selectedPaymentMethod = PaymentMethodType.Cash;

    [ObservableProperty]
    private string _quickPaymentReference = string.Empty;

    [ObservableProperty]
    private string _quickCustomerName = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(QuickDocumentMaxLength))]
    [NotifyPropertyChangedFor(nameof(QuickDocumentPlaceholder))]
    private CustomerDocumentType _selectedQuickDocumentType = CustomerDocumentType.Cc;

    [ObservableProperty]
    private string _quickCustomerDocument = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(QuickCreditInstallmentPreviewText))]
    private InstallmentFrequency _selectedQuickCreditFrequency = InstallmentFrequency.Monthly;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(QuickCreditInstallmentPreviewText))]
    private int _selectedQuickCreditInstallmentCount = 1;

    [ObservableProperty]
    private string _actionNotes = string.Empty;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private bool _isErrorMessage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResult))]
    [NotifyPropertyChangedFor(nameof(HasNoResult))]
    [NotifyPropertyChangedFor(nameof(IsFoundResult))]
    [NotifyPropertyChangedFor(nameof(IsAlertResult))]
    [NotifyPropertyChangedFor(nameof(ResultBadge))]
    [NotifyPropertyChangedFor(nameof(ResultTitle))]
    [NotifyPropertyChangedFor(nameof(ResultSummary))]
    [NotifyPropertyChangedFor(nameof(ResultExplanation))]
    [NotifyPropertyChangedFor(nameof(MatchedByLabel))]
    [NotifyPropertyChangedFor(nameof(FoundProductSku))]
    [NotifyPropertyChangedFor(nameof(FoundProductCategory))]
    [NotifyPropertyChangedFor(nameof(FoundProductPrice))]
    [NotifyPropertyChangedFor(nameof(FoundProductStockText))]
    [NotifyPropertyChangedFor(nameof(CanOperateOnProduct))]
    [NotifyPropertyChangedFor(nameof(CanRegisterSale))]
    [NotifyPropertyChangedFor(nameof(CanDecreaseStock))]
    [NotifyPropertyChangedFor(nameof(CanLocateProduct))]
    [NotifyPropertyChangedFor(nameof(HasSuggestions))]
    [NotifyPropertyChangedFor(nameof(SaleButtonLabel))]
    [NotifyPropertyChangedFor(nameof(QuickCreditInstallmentPreviewText))]
    private BarcodeScanResolutionDto? _currentResult;

    /// <summary>Raised when the modal requests closure.</summary>
    public event Action? RequestClose;

    /// <summary>Raised when the scan input box should regain keyboard focus for the next scan.</summary>
    public event Action? RequestInputFocus;

    /// <summary>
    /// Raised whenever a barcode lookup completes or updates.
    /// The boolean argument is <c>true</c> when the result is an alert (not found or invalid).
    /// </summary>
    public event Action<bool>? ScanResultRevealed;

    /// <summary>Gets clickable near-match product suggestions when manual input did not match exactly.</summary>
    public ObservableCollection<ProductStockSummaryDto> Suggestions { get; } = new();

    /// <summary>Gets the enabled store payment methods available for quick barcode sales.</summary>
    public ObservableCollection<PaymentMethodOption> PaymentMethods { get; } = new();

    /// <summary>Gets selectable customer identity document types (CC and PPT).</summary>
    public IReadOnlyList<CustomerDocumentTypeOption> QuickDocumentTypes { get; } =
        CustomerDocumentPickerHelper.CreateOptions();

    /// <summary>Gets the maximum allowed digit length for <see cref="SelectedQuickDocumentType"/>.</summary>
    public int QuickDocumentMaxLength => CustomerDocumentId.GetMaxDigits(SelectedQuickDocumentType);

    /// <summary>Gets the digit range hint matching <see cref="SelectedQuickDocumentType"/>.</summary>
    public string QuickDocumentPlaceholder => CustomerDocumentPickerHelper.GetPlaceholder(SelectedQuickDocumentType);

    /// <summary>Gets selectable installment frequencies (Mensual up to 12, Quincenal up to 24).</summary>
    public IReadOnlyList<InstallmentFrequencyOption> QuickCreditInstallmentFrequencies { get; } =
        InstallmentPickerHelper.CreateFrequencyOptions();

    /// <summary>Gets selectable deferred installment counts matching <see cref="SelectedQuickCreditFrequency"/>.</summary>
    public ObservableCollection<InstallmentCountOption> QuickCreditInstallmentCountOptions { get; } = new();

    /// <summary>Gets the live installment summary for a quick Crédito propio sale.</summary>
    public string QuickCreditInstallmentPreviewText
    {
        get
        {
            var amount = CurrentResult?.Product != null ? CurrentResult.Product.SalePrice * ActionQuantity : 0m;
            return InstallmentPickerHelper.BuildPreviewText(
                amount,
                SelectedQuickCreditInstallmentCount,
                SelectedQuickCreditFrequency,
                _currencyCode);
        }
    }

    /// <summary>Gets whether a payment reference input should be shown for the chosen quick-sale payment method.</summary>
    public bool ShowQuickPaymentReference => SelectedPaymentMethod is not (PaymentMethodType.Cash or PaymentMethodType.StoreCredit);

    /// <summary>Gets the contextual label for the quick-sale payment reference input.</summary>
    public string QuickPaymentReferenceLabel => PaymentMethodCatalog.RequiresApprovalReference(SelectedPaymentMethod)
        ? $"Código aprobación {PaymentMethodCatalog.GetLabel(SelectedPaymentMethod)} *"
        : "Referencia / comprobante (opcional)";

    /// <summary>Gets whether the customer name field should be shown for a quick Crédito propio sale.</summary>
    public bool ShowQuickCustomerName => SelectedPaymentMethod == PaymentMethodType.StoreCredit;

    /// <summary>Gets whether decoding 1D barcodes from image files is configured.</summary>
    public bool HasImageReader => _barcodeImageReader != null;

    /// <summary>Gets whether a scan result is currently displayed.</summary>
    public bool HasResult => CurrentResult != null;

    /// <summary>Gets whether no scan has been executed yet.</summary>
    public bool HasNoResult => CurrentResult == null;

    /// <summary>Gets whether the last lookup matched a real product in inventory.</summary>
    public bool IsFoundResult => CurrentResult?.IsFound == true && CurrentResult.Product != null;

    /// <summary>Gets whether the last lookup did not find a product or detected a typo.</summary>
    public bool IsAlertResult => CurrentResult?.IsAlertResult == true;

    /// <summary>Gets whether the manual-input helper tone is Ready (green).</summary>
    public bool IsFeedbackReady => ManualFeedbackTone == ManualBarcodeFeedbackTone.Ready;

    /// <summary>Gets whether the manual-input helper tone is Warning (amber/red).</summary>
    public bool IsFeedbackWarning => ManualFeedbackTone == ManualBarcodeFeedbackTone.Warning;

    /// <summary>Gets whether the manual-input helper tone is Info (blue).</summary>
    public bool IsFeedbackInfo => ManualFeedbackTone == ManualBarcodeFeedbackTone.Info;

    /// <summary>Gets the short badge label for the current scan result.</summary>
    public string ResultBadge => CurrentResult?.StatusBadge ?? string.Empty;

    /// <summary>Gets the headline for the current scan result.</summary>
    public string ResultTitle => CurrentResult?.Title ?? string.Empty;

    /// <summary>Gets the concise summary line for the current scan result.</summary>
    public string ResultSummary => CurrentResult?.Summary ?? string.Empty;

    /// <summary>Gets the plain-Spanish guidance explaining what the user can do next.</summary>
    public string ResultExplanation => CurrentResult?.ExplanationMessage ?? string.Empty;

    /// <summary>Gets how the barcode matched (Code 128 SKU, commercial EAN-13, internal EAN-13, or QR).</summary>
    public string MatchedByLabel => CurrentResult?.MatchedByLabel ?? string.Empty;

    /// <summary>Gets the matched product SKU.</summary>
    public string FoundProductSku => CurrentResult?.Product?.ProductSku ?? string.Empty;

    /// <summary>Gets the matched product category.</summary>
    public string FoundProductCategory => CurrentResult?.Product?.Category ?? string.Empty;

    /// <summary>Gets the matched product sale price formatted in the active store currency.</summary>
    public string FoundProductPrice => CurrentResult?.Product != null
        ? CurrencyFormatter.Format(CurrentResult.Product.SalePrice, _currencyCode)
        : string.Empty;

    /// <summary>Gets the matched product stock text including status label.</summary>
    public string FoundProductStockText => CurrentResult?.Product != null
        ? $"{CurrentResult.Product.TotalStock} u. ({CurrentResult.Product.StockStatusLabel})"
        : string.Empty;

    /// <summary>Gets whether stock adjustments can be applied to the matched product.</summary>
    public bool CanOperateOnProduct => IsFoundResult;

    /// <summary>Gets whether at least <see cref="ActionQuantity"/> units are available to register a sale.</summary>
    public bool CanRegisterSale => IsFoundResult && CurrentResult!.Product!.TotalStock >= ActionQuantity && ActionQuantity > 0;

    /// <summary>Gets whether subtracting 1 unit from stock is currently possible.</summary>
    public bool CanDecreaseStock => IsFoundResult && CurrentResult!.Product!.TotalStock > 0;

    /// <summary>Gets whether the user can jump directly to this product inside the Inventory table.</summary>
    public bool CanLocateProduct => _allowLocateProduct && IsFoundResult && !string.IsNullOrWhiteSpace(FoundProductSku);

    /// <summary>Gets whether near-match clickable suggestions are displayed.</summary>
    public bool HasSuggestions => Suggestions.Count > 0;

    /// <summary>Gets the dynamic sale CTA label showing exact quantity and customer total (including credit surcharge when active).</summary>
    public string SaleButtonLabel
    {
        get
        {
            if (CurrentResult?.Product == null)
                return "Registrar venta";

            var baseAmount = CurrentResult.Product.SalePrice * ActionQuantity;
            var settings = _settingsService?.GetSettings();
            var pct = settings?.GetCommissionPercent(SelectedPaymentMethod) ?? 0m;
            var feeMode = settings?.CreditFeeMode ?? CreditFeeMode.AddToCustomer;
            var breakdown = PaymentMethodCatalog.CalculateFeeBreakdown(baseAmount, pct, feeMode, _currencyCode);
            var formattedTotal = CurrencyFormatter.Format(breakdown.CustomerTotal, _currencyCode);

            return breakdown.AddedToCustomer
                ? $"Registrar venta ({ActionQuantity} u. · {formattedTotal}, +{pct:0.##}%)"
                : $"Registrar venta ({ActionQuantity} u. · {formattedTotal})";
        }
    }

    /// <summary>Gets the SKU chosen via <see cref="LocateProductCommand"/>, if any.</summary>
    public string? LocatedProductSku { get; private set; }

    /// <summary>Gets whether any sale or stock adjustment was recorded while this dialog was open.</summary>
    public bool DidModifyInventory { get; private set; }

    /// <summary>Gets the plain-Spanish heading for the step-by-step usage guide.</summary>
    public string GuideHeading => "¿Cómo leer un código de barras aquí?";

    /// <summary>Gets jargon-free numbered steps suitable for non-technical and older store staff.</summary>
    public IReadOnlyList<string> GuideSteps { get; } = new[]
    {
        "1. Con lector de barras USB o Bluetooth: haga clic en el cuadro blanco de arriba, apunte a las rayas del producto y dispare. El producto se abrirá solo.",
        "2. Si toca escribirlo a mano: escriba el código del producto o los 13 números de abajo de las barras. El aviso bajo el cuadro le irá confirmando si el número está bien o si encontró el producto.",
        "3. Cuando aparezca el producto, puede registrar la venta rápida, sumar o restar unidades al instante o pulsar 'Ubicar en Inventario'."
    };

    /// <summary>
    /// Initializes a new instance of <see cref="BarcodeScannerViewModel"/>.
    /// </summary>
    public BarcodeScannerViewModel(
        IBarcodeScannerService barcodeScannerService,
        IInventoryService inventoryService,
        IDialogService dialogService,
        IBarcodeImageReader? barcodeImageReader = null,
        ISettingsService? settingsService = null,
        bool allowLocateProduct = false,
        string? windowTitle = null)
    {
        _barcodeScannerService = barcodeScannerService;
        _inventoryService = inventoryService;
        _dialogService = dialogService;
        _barcodeImageReader = barcodeImageReader;
        _settingsService = settingsService;
        _allowLocateProduct = allowLocateProduct;
        _currencyCode = CurrencyFormatter.NormalizeCurrencyCode(_settingsService?.GetSettings().CurrencyCode);

        var enabledMethods = _settingsService?.GetSettings().GetEnabledPaymentMethods() ?? PaymentMethodCatalog.All;
        foreach (var method in enabledMethods)
        {
            // Store credit sales require owner-authorized credit line verification from Cartera.
            if (method == PaymentMethodType.StoreCredit)
                continue;

            PaymentMethods.Add(new PaymentMethodOption(method, PaymentMethodCatalog.GetLabel(method)));
        }

        if (PaymentMethods.Count == 0)
            PaymentMethods.Add(new PaymentMethodOption(PaymentMethodType.Cash, PaymentMethodCatalog.GetLabel(PaymentMethodType.Cash)));

        if (PaymentMethods.Count > 0)
            _selectedPaymentMethod = PaymentMethods[0].Method;

        _selectedQuickCreditInstallmentCount = InstallmentPickerHelper.RefreshCountOptions(
            QuickCreditInstallmentCountOptions,
            _selectedQuickCreditFrequency,
            _selectedQuickCreditInstallmentCount);

        if (!string.IsNullOrWhiteSpace(windowTitle))
            WindowTitle = windowTitle.Trim();

        RefreshManualFeedback(string.Empty);
    }

    partial void OnScannedInputTextChanged(string value)
    {
        RefreshManualFeedback(value);
    }

    partial void OnManualFeedbackToneChanged(ManualBarcodeFeedbackTone value)
    {
        OnPropertyChanged(nameof(IsFeedbackReady));
        OnPropertyChanged(nameof(IsFeedbackWarning));
        OnPropertyChanged(nameof(IsFeedbackInfo));
    }

    partial void OnActionQuantityChanged(int value)
    {
        if (value < 1)
        {
            ActionQuantity = 1;
            return;
        }

        OnPropertyChanged(nameof(CanRegisterSale));
        OnPropertyChanged(nameof(SaleButtonLabel));
        OnPropertyChanged(nameof(QuickCreditInstallmentPreviewText));
    }

    partial void OnSelectedQuickCreditFrequencyChanged(InstallmentFrequency value)
    {
        SelectedQuickCreditInstallmentCount = InstallmentPickerHelper.RefreshCountOptions(
            QuickCreditInstallmentCountOptions,
            value,
            SelectedQuickCreditInstallmentCount);
        OnPropertyChanged(nameof(QuickCreditInstallmentPreviewText));
    }

    /// <summary>Resolves the current scanned or manually typed code against live inventory.</summary>
    [RelayCommand]
    public void ScanCode()
    {
        ClearStatus();
        var resolution = _barcodeScannerService.ResolveScannedCode(ScannedInputText);
        ApplyResolution(resolution);

        if (resolution.IsFound)
        {
            ActionQuantity = 1;
            SetSuccessStatus($"Producto encontrado: {resolution.Title}.");
        }
        else
        {
            SetErrorStatus(resolution.Title);
        }

        ScanResultRevealed?.Invoke(resolution.IsAlertResult);
    }

    /// <summary>Opens an image file (PNG/JPG/BMP), decodes its 1D barcode, and resolves the product.</summary>
    [RelayCommand]
    public void ScanImageFile()
    {
        ClearStatus();
        if (_barcodeImageReader == null)
        {
            SetErrorStatus("La lectura de códigos de barras desde foto no está disponible.");
            return;
        }

        var path = _dialogService.ShowOpenFileDialog(
            "Imágenes con código de barras (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp|Todos los archivos (*.*)|*.*");
        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            var decoded = _barcodeImageReader.DecodeBarcodeFromImageFile(path);
            if (string.IsNullOrWhiteSpace(decoded))
            {
                SetErrorStatus("No se detectó ningún código de barras legible en esa foto. Intente con una imagen más nítida y recta.");
                ScanResultRevealed?.Invoke(true);
                return;
            }

            ScannedInputText = decoded;
            ScanCode();
        }
        catch (Exception ex) when (ex is IOException or FormatException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException)
        {
            SetErrorStatus($"No se pudo leer la imagen seleccionada: {ex.Message}");
        }
    }

    /// <summary>Selects one of the suggested near-match products without requiring the user to retype.</summary>
    [RelayCommand]
    public void SelectSuggestion(ProductStockSummaryDto? product)
    {
        if (product == null)
            return;

        ScannedInputText = product.ProductSku;
        ScanCode();
    }

    /// <summary>Increments the quick sale/stock action quantity.</summary>
    [RelayCommand]
    public void IncreaseQuantity()
    {
        if (ActionQuantity < 999)
            ActionQuantity++;
    }

    /// <summary>Decrements the quick sale/stock action quantity down to 1.</summary>
    [RelayCommand]
    public void DecreaseQuantity()
    {
        if (ActionQuantity > 1)
            ActionQuantity--;
    }

    /// <summary>Registers an immediate sale/exit movement for the scanned product and refreshes its stock.</summary>
    [RelayCommand]
    public void RegisterSale()
    {
        if (!IsFoundResult || CurrentResult?.Product == null)
            return;

        ClearStatus();
        var product = CurrentResult.Product;
        var notes = string.IsNullOrWhiteSpace(ActionNotes)
            ? $"Venta rápida por código de barras ({product.ProductSku})"
            : ActionNotes.Trim();

        try
        {
            var canonicalQuickDoc = ShowQuickCustomerName
                ? CustomerDocumentId.Create(SelectedQuickDocumentType, QuickCustomerDocument).CanonicalValue
                : string.Empty;

            _inventoryService.RegisterMovement(new StockMovementRequest(
                product.ProductId,
                MovementType.Exit,
                ActionQuantity,
                notes,
                SelectedPaymentMethod,
                ShowQuickPaymentReference ? (QuickPaymentReference?.Trim() ?? string.Empty) : string.Empty,
                ShowQuickCustomerName ? (QuickCustomerName?.Trim() ?? string.Empty) : string.Empty,
                canonicalQuickDoc,
                string.Empty,
                null,
                ShowQuickCustomerName ? SelectedQuickCreditInstallmentCount : 1,
                ShowQuickCustomerName ? SelectedQuickCreditFrequency : InstallmentFrequency.Monthly));

            DidModifyInventory = true;
            var soldQty = ActionQuantity;
            var methodLabel = PaymentMethodCatalog.GetLabel(SelectedPaymentMethod);
            ActionNotes = string.Empty;
            QuickPaymentReference = string.Empty;
            QuickCustomerName = string.Empty;
            SelectedQuickDocumentType = CustomerDocumentType.Cc;
            QuickCustomerDocument = string.Empty;
            SelectedQuickCreditFrequency = InstallmentFrequency.Monthly;
            SelectedQuickCreditInstallmentCount = 1;
            ActionQuantity = 1;

            ReloadCurrentProduct(product.ProductSku);
            SetSuccessStatus($"Venta registrada ({methodLabel}): {soldQty} u. de \"{product.ProductName}\". Nuevo stock: {CurrentResult?.Product?.TotalStock ?? 0} u.");
            ScanResultRevealed?.Invoke(false);
            RequestInputFocus?.Invoke();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            SetErrorStatus(ex.Message);
            ScanResultRevealed?.Invoke(true);
        }
    }

    /// <summary>Adds 1 unit directly to the scanned product stock.</summary>
    [RelayCommand]
    public void QuickAddStock() => AdjustCurrentProductStock(1);

    /// <summary>Subtracts 1 unit directly from the scanned product stock.</summary>
    [RelayCommand]
    public void QuickRemoveStock() => AdjustCurrentProductStock(-1);

    /// <summary>Adds <see cref="ActionQuantity"/> units directly to the scanned product stock.</summary>
    [RelayCommand]
    public void AddQuantityToStock() => AdjustCurrentProductStock(ActionQuantity);

    /// <summary>Records the matched SKU so Inventory filters straight to it and closes the modal.</summary>
    [RelayCommand]
    public void LocateProduct()
    {
        if (!CanLocateProduct)
            return;

        LocatedProductSku = FoundProductSku;
        RequestClose?.Invoke();
    }

    /// <summary>Clears the current scan to prepare immediately for the next product.</summary>
    [RelayCommand]
    public void ClearScan()
    {
        ScannedInputText = string.Empty;
        ActionQuantity = 1;
        ActionNotes = string.Empty;
        QuickPaymentReference = string.Empty;
        QuickCustomerName = string.Empty;
        SelectedQuickDocumentType = CustomerDocumentType.Cc;
        QuickCustomerDocument = string.Empty;
        SelectedQuickCreditFrequency = InstallmentFrequency.Monthly;
        SelectedQuickCreditInstallmentCount = 1;
        CurrentResult = null;
        Suggestions.Clear();
        ClearStatus();
        RefreshManualFeedback(string.Empty);
        RequestInputFocus?.Invoke();
    }

    /// <summary>Closes the barcode scanner modal.</summary>
    [RelayCommand]
    public void Close() => RequestClose?.Invoke();

    private void AdjustCurrentProductStock(int delta)
    {
        if (!IsFoundResult || CurrentResult?.Product == null)
            return;

        ClearStatus();
        var product = CurrentResult.Product;
        var notes = string.IsNullOrWhiteSpace(ActionNotes)
            ? $"Ajuste rápido por lector de barras ({product.ProductSku})"
            : ActionNotes.Trim();

        try
        {
            var modification = _inventoryService.AdjustStockQuick(product.ProductId, delta, notes);
            DidModifyInventory = true;
            ActionNotes = string.Empty;

            ReloadCurrentProduct(product.ProductSku);
            SetSuccessStatus($"Stock de \"{product.ProductName}\" actualizado ({modification.SignedDeltaText}) a {modification.NewStock} u.");
            ScanResultRevealed?.Invoke(false);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            SetErrorStatus(ex.Message);
            ScanResultRevealed?.Invoke(true);
        }
    }

    private void ReloadCurrentProduct(string sku)
    {
        var refreshed = _barcodeScannerService.ResolveScannedCode(sku);
        ApplyResolution(refreshed);
        RefreshManualFeedback(ScannedInputText);
    }

    private void RefreshManualFeedback(string? text)
    {
        var feedback = _barcodeScannerService.EvaluateManualInput(text);
        ManualFeedbackTone = feedback.Tone;
        ManualFeedbackHeadline = feedback.Headline;
        ManualFeedbackHelper = feedback.HelperText;
    }

    private void ApplyResolution(BarcodeScanResolutionDto resolution)
    {
        Suggestions.Clear();
        if (resolution.Suggestions != null)
        {
            foreach (var item in resolution.Suggestions)
                Suggestions.Add(item);
        }

        CurrentResult = resolution;
        OnPropertyChanged(nameof(HasSuggestions));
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
