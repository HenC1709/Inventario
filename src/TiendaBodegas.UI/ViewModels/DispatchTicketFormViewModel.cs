using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.UI.Services;

namespace TiendaBodegas.UI.ViewModels;

/// <summary>
/// Modal ViewModel for creating a pending dispatch order with distance/time fee calculation,
/// origin channel tagging, and reactive modality fields (contra entrega vs. pago previo).
/// </summary>
public partial class DispatchTicketFormViewModel : ValidatableViewModel
{
    private const string UnspecifiedChannelOption = "Sin especificar";
    private const string ProofFileFilter = ProofFileValidator.ProofFileDialogFilter;

    private readonly IInventoryService _inventoryService;
    private readonly IDispatchService? _dispatchService;
    private readonly IPrinterService? _printerService;
    private readonly ISettingsService? _settingsService;
    private readonly IDialogService? _dialogService;
    private bool _isUpdatingCalculatedFee;
    private bool _hasManualFeeOverride;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProductId))]
    [NotifyPropertyChangedFor(nameof(ProductSku))]
    [NotifyPropertyChangedFor(nameof(ProductName))]
    [NotifyPropertyChangedFor(nameof(AvailableStock))]
    [NotifyPropertyChangedFor(nameof(UnitPrice))]
    [NotifyPropertyChangedFor(nameof(EstimatedTotalText))]
    [NotifyPropertyChangedFor(nameof(GrandTotalText))]
    [NotifyPropertyChangedFor(nameof(CollectionSummaryLabel))]
    [NotifyPropertyChangedFor(nameof(CollectionSummaryValue))]
    [NotifyPropertyChangedFor(nameof(CollectionSummaryFootnote))]
    [NotifyPropertyChangedFor(nameof(HasCollectionFootnote))]
    private ProductStockSummaryDto _selectedProduct;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EstimatedTotalText))]
    [NotifyPropertyChangedFor(nameof(GrandTotalText))]
    [NotifyPropertyChangedFor(nameof(CollectionSummaryValue))]
    [NotifyPropertyChangedFor(nameof(CollectionSummaryFootnote))]
    private string _quantityText = "1";

    [ObservableProperty]
    private string _recipientName = string.Empty;

    [ObservableProperty]
    private string _destinationAddress = string.Empty;

    [ObservableProperty]
    private string _selectedOriginChannel = UnspecifiedChannelOption;

    [ObservableProperty]
    private string _distanceKmText = "0";

    [ObservableProperty]
    private string _estimatedMinutesText = "0";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GrandTotalText))]
    [NotifyPropertyChangedFor(nameof(CollectionSummaryValue))]
    [NotifyPropertyChangedFor(nameof(CollectionSummaryFootnote))]
    [NotifyPropertyChangedFor(nameof(HasCollectionFootnote))]
    private string _shippingFeeText = "0";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPrepaid))]
    [NotifyPropertyChangedFor(nameof(CollectionSummaryLabel))]
    [NotifyPropertyChangedFor(nameof(CollectionSummaryValue))]
    [NotifyPropertyChangedFor(nameof(CollectionSummaryFootnote))]
    [NotifyPropertyChangedFor(nameof(HasCollectionFootnote))]
    private bool _isCashOnDelivery = true;

    [ObservableProperty]
    private string _paymentPlatform = "Nequi";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPrepaidTransfer))]
    [NotifyPropertyChangedFor(nameof(IsPrepaidStoreCredit))]
    [NotifyPropertyChangedFor(nameof(IsPrepaidReferenceRequired))]
    [NotifyPropertyChangedFor(nameof(PrepaidReferenceLabel))]
    [NotifyPropertyChangedFor(nameof(ShowPrepaidCommissionPreview))]
    [NotifyPropertyChangedFor(nameof(PrepaidCommissionPreviewText))]
    [NotifyPropertyChangedFor(nameof(PrepaidHelperNotice))]
    [NotifyPropertyChangedFor(nameof(GrandTotalText))]
    [NotifyPropertyChangedFor(nameof(CollectionSummaryValue))]
    private PaymentMethodType _selectedPrepaidMethod = PaymentMethodType.Transfer;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CustomerDocumentMaxLength))]
    [NotifyPropertyChangedFor(nameof(CustomerDocumentPlaceholder))]
    private CustomerDocumentType _selectedCustomerDocumentType = CustomerDocumentType.Cc;

    [ObservableProperty]
    private string _customerDocument = string.Empty;

    [ObservableProperty]
    private string _customerPhone = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CreditInstallmentPreviewText))]
    private InstallmentFrequency _selectedCreditFrequency = InstallmentFrequency.Monthly;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CreditInstallmentPreviewText))]
    private int _selectedCreditInstallmentCount = 1;

    [ObservableProperty]
    private string _referenceCode = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProofFile))]
    [NotifyPropertyChangedFor(nameof(ProofFileName))]
    private string _proofFilePath = string.Empty;

    [ObservableProperty]
    private string _courierName = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShippingIncludedInTotal))]
    [NotifyPropertyChangedFor(nameof(CollectionSummaryLabel))]
    [NotifyPropertyChangedFor(nameof(CollectionSummaryValue))]
    [NotifyPropertyChangedFor(nameof(CollectionSummaryFootnote))]
    [NotifyPropertyChangedFor(nameof(HasCollectionFootnote))]
    private bool _shippingPaidByCustomerOnDelivery;

    [ObservableProperty]
    private string _notes = string.Empty;

    [ObservableProperty]
    private bool _printImmediately = true;

    [ObservableProperty]
    private string _quantityError = string.Empty;

    [ObservableProperty]
    private string _recipientError = string.Empty;

    [ObservableProperty]
    private string _destinationError = string.Empty;

    [ObservableProperty]
    private string _routeError = string.Empty;

    [ObservableProperty]
    private string _referenceError = string.Empty;

    [ObservableProperty]
    private string _customerDocumentError = string.Empty;

    [ObservableProperty]
    private string _formError = string.Empty;

    /// <summary>Gets selectable in-stock products when opened from the Envíos tab.</summary>
    public ObservableCollection<ProductStockSummaryDto> AvailableProducts { get; } = new();

    /// <summary>Gets optional chat/store origin channel choices for cross-checking orders.</summary>
    public IReadOnlyList<string> OriginChannelOptions { get; } =
    [
        UnspecifiedChannelOption,
        "WhatsApp",
        "Instagram",
        "Tienda",
        "Otro"
    ];

    /// <summary>Gets common payment platforms for prepaid transfer verification.</summary>
    public IReadOnlyList<string> PaymentPlatformOptions { get; } =
    [
        "Nequi",
        "Bancolombia",
        "Pago Móvil",
        "Zelle",
        "Daviplata",
        "Transferencia bancaria",
        "Otro"
    ];

    /// <summary>Gets enabled non-COD store payment methods available under Pago previo / Crédito.</summary>
    public ObservableCollection<PaymentMethodOption> PrepaidPaymentMethods { get; } = new();

    /// <summary>Gets selectable customer identity document types (CC and PPT).</summary>
    public IReadOnlyList<CustomerDocumentTypeOption> CustomerDocumentTypes { get; } =
        CustomerDocumentPickerHelper.CreateOptions();

    /// <summary>Gets the maximum allowed digit length for <see cref="SelectedCustomerDocumentType"/>.</summary>
    public int CustomerDocumentMaxLength => CustomerDocumentId.GetMaxDigits(SelectedCustomerDocumentType);

    /// <summary>Gets the digit range hint matching <see cref="SelectedCustomerDocumentType"/>.</summary>
    public string CustomerDocumentPlaceholder => CustomerDocumentPickerHelper.GetPlaceholder(SelectedCustomerDocumentType);

    /// <summary>Gets selectable installment frequencies (Mensual up to 12, Quincenal up to 24).</summary>
    public IReadOnlyList<InstallmentFrequencyOption> CreditInstallmentFrequencies { get; } =
        InstallmentPickerHelper.CreateFrequencyOptions();

    /// <summary>Gets selectable deferred installment counts matching <see cref="SelectedCreditFrequency"/>.</summary>
    public ObservableCollection<InstallmentCountOption> CreditInstallmentCountOptions { get; } = new();

    /// <summary>Gets a live summary of the store credit deferred installment plan and automatic due date.</summary>
    public string CreditInstallmentPreviewText =>
        InstallmentPickerHelper.BuildPreviewText(
            CalculateSubtotal() + CalculateParsedShippingFee(),
            SelectedCreditInstallmentCount,
            SelectedCreditFrequency,
            CurrencyCode);

    /// <summary>Gets whether the selected prepaid/credit method is bank transfer (showing Nequi/Bancolombia selector).</summary>
    public bool IsPrepaidTransfer => SelectedPrepaidMethod == PaymentMethodType.Transfer;

    /// <summary>Gets whether the selected prepaid/credit method is internal store credit.</summary>
    public bool IsPrepaidStoreCredit => SelectedPrepaidMethod == PaymentMethodType.StoreCredit;

    /// <summary>Gets whether the selected prepaid/credit method requires a reference or approval code.</summary>
    public bool IsPrepaidReferenceRequired => IsPrepaid && SelectedPrepaidMethod != PaymentMethodType.StoreCredit;

    /// <summary>Gets the contextual label for the prepaid reference or approval code input.</summary>
    public string PrepaidReferenceLabel => SelectedPrepaidMethod switch
    {
        PaymentMethodType.Addi => "Código de aprobación Addi *",
        PaymentMethodType.Sistecredito => "Código de aprobación Sistecrédito *",
        PaymentMethodType.StoreCredit => "Referencia interna (opcional)",
        PaymentMethodType.Card => "N° de aprobación / comprobante *",
        _ => "N° de referencia / comprobante *"
    };

    /// <summary>Gets whether an Addi or Sistecrédito commission summary should be shown.</summary>
    public bool ShowPrepaidCommissionPreview => IsPrepaid && PaymentMethodCatalog.SupportsCommission(SelectedPrepaidMethod);

    /// <summary>Gets the live surcharge/commission preview for Addi or Sistecrédito dispatches.</summary>
    public string PrepaidCommissionPreviewText
    {
        get
        {
            if (!ShowPrepaidCommissionPreview)
                return string.Empty;

            var baseTotal = CalculateSubtotal() + CalculateParsedShippingFee();
            var settings = _settingsService?.GetSettings();
            var pct = settings?.GetCommissionPercent(SelectedPrepaidMethod) ?? 0m;
            var feeMode = settings?.CreditFeeMode ?? CreditFeeMode.AddToCustomer;
            var breakdown = PaymentMethodCatalog.CalculateFeeBreakdown(baseTotal, pct, feeMode, CurrencyCode);
            var label = PaymentMethodCatalog.GetLabel(SelectedPrepaidMethod);

            if (pct <= 0m)
                return $"{label}: total financiado {CurrencyFormatter.Format(baseTotal, CurrencyCode)} (sin porcentaje configurado en Ajustes)";

            return breakdown.AddedToCustomer
                ? $"{label} (+{pct:0.##}% al cliente): base {CurrencyFormatter.Format(breakdown.BaseAmount, CurrencyCode)} + recargo {CurrencyFormatter.Format(breakdown.FeeAmount, CurrencyCode)} = Total cliente {CurrencyFormatter.Format(breakdown.CustomerTotal, CurrencyCode)}"
                : $"{label} (comisión tienda {pct:0.##}%): cliente paga {CurrencyFormatter.Format(breakdown.CustomerTotal, CurrencyCode)} · comisión -{CurrencyFormatter.Format(breakdown.FeeAmount, CurrencyCode)} · neto tienda {CurrencyFormatter.Format(breakdown.StoreNetAmount, CurrencyCode)}";
        }
    }

    /// <summary>Gets contextual verification guidance matching the chosen prepaid/credit payment method.</summary>
    public string PrepaidHelperNotice => SelectedPrepaidMethod switch
    {
        PaymentMethodType.Addi => "Addi: el producto se despacha tras verificar el código de aprobación. El ticket 80 mm se habilita cuando el administrador aprueba el envío.",
        PaymentMethodType.Sistecredito => "Sistecrédito: el producto se despacha tras verificar la aprobación del crédito. El ticket 80 mm se habilita al aprobar el envío.",
        PaymentMethodType.StoreCredit => "Crédito propio: se creará automáticamente una cuenta por cobrar en Cartera a nombre del destinatario. Si el envío se detiene o devuelve, el crédito se anula automáticamente.",
        _ => "Transferencia / pago previo: el producto se entrega una vez el administrador verifique el comprobante e ingreso en banco. El ticket 80 mm se habilita al aprobar."
    };

    /// <summary>Gets whether the product selector dropdown should be shown.</summary>
    public bool CanSelectProduct => AvailableProducts.Count > 1;

    /// <summary>Gets the dispatched product identifier.</summary>
    public int ProductId => SelectedProduct.ProductId;

    /// <summary>Gets the dispatched product SKU.</summary>
    public string ProductSku => SelectedProduct.ProductSku;

    /// <summary>Gets the dispatched product name.</summary>
    public string ProductName => SelectedProduct.ProductName;

    /// <summary>Gets the available stock before dispatch.</summary>
    public int AvailableStock => SelectedProduct.TotalStock;

    /// <summary>Gets the unit sale price used to value the dispatch.</summary>
    public decimal UnitPrice => SelectedProduct.SalePrice;

    /// <summary>Gets the active currency code.</summary>
    public string CurrencyCode { get; }

    /// <summary>Gets whether this modal uses the managed E2.5 pending-review workflow.</summary>
    public bool IsManagedDispatchFlow => _dispatchService != null;

    /// <summary>Gets whether legacy immediate printing checkbox is shown.</summary>
    public bool ShowLegacyPrintOption => _dispatchService == null;

    /// <summary>Gets whether Prepaid (transferencia) payment modality is selected.</summary>
    public bool IsPrepaid => !IsCashOnDelivery;

    /// <summary>Gets whether shipping cost is included in the single total to collect for COD.</summary>
    public bool IsShippingIncludedInTotal => !ShippingPaidByCustomerOnDelivery;

    /// <summary>Gets whether an image or PDF proof file has been attached.</summary>
    public bool HasProofFile => !string.IsNullOrWhiteSpace(ProofFilePath);

    /// <summary>Gets the short display filename for the attached payment proof.</summary>
    public string ProofFileName => string.IsNullOrWhiteSpace(ProofFilePath)
        ? string.Empty
        : Path.GetFileName(ProofFilePath);

    /// <summary>Gets whether attaching a local proof file is supported by the active dialog service.</summary>
    public bool CanAttachProof => _dialogService != null;

    /// <summary>Gets the modal title.</summary>
    public string Title => IsManagedDispatchFlow ? "Registrar envío (pendiente revisión)" : "Ticket de envío";

    /// <summary>Gets the submit button caption.</summary>
    public string SubmitButtonText => IsManagedDispatchFlow ? "Crear envío pendiente" : "Registrar envío";

    /// <summary>Gets whether thermal printing is available in legacy direct-print mode.</summary>
    public bool CanPrintTicket => _printerService != null;

    /// <summary>Gets the formatted product subtotal for the currently entered dispatch quantity.</summary>
    public string EstimatedTotalText => CurrencyFormatter.Format(CalculateSubtotal(), CurrencyCode);

    /// <summary>Gets the formatted grand total (product subtotal + shipping fee + customer credit surcharge when active).</summary>
    public string GrandTotalText
    {
        get
        {
            var baseTotal = CalculateSubtotal() + CalculateParsedShippingFee();
            if (!IsPrepaid || !PaymentMethodCatalog.SupportsCommission(SelectedPrepaidMethod))
                return CurrencyFormatter.Format(baseTotal, CurrencyCode);

            var settings = _settingsService?.GetSettings();
            var pct = settings?.GetCommissionPercent(SelectedPrepaidMethod) ?? 0m;
            var feeMode = settings?.CreditFeeMode ?? CreditFeeMode.AddToCustomer;
            var breakdown = PaymentMethodCatalog.CalculateFeeBreakdown(baseTotal, pct, feeMode, CurrencyCode);
            return CurrencyFormatter.Format(breakdown.CustomerTotal, CurrencyCode);
        }
    }

    /// <summary>Gets the contextual total label adapting to COD vs. Prepaid and shipping collection mode.</summary>
    public string CollectionSummaryLabel
    {
        get
        {
            if (IsPrepaid)
                return "Total a verificar: ";

            return ShippingPaidByCustomerOnDelivery
                ? "Cobrar productos: "
                : "Cobrar al entregar: ";
        }
    }

    /// <summary>Gets the contextual formatted amount matching <see cref="CollectionSummaryLabel"/>.</summary>
    public string CollectionSummaryValue => IsCashOnDelivery && ShippingPaidByCustomerOnDelivery
        ? EstimatedTotalText
        : GrandTotalText;

    /// <summary>Gets a clarifying note when the customer pays shipping directly to the courier.</summary>
    public string CollectionSummaryFootnote
    {
        get
        {
            if (!IsCashOnDelivery || !ShippingPaidByCustomerOnDelivery)
                return string.Empty;

            var fee = CalculateParsedShippingFee();
            return fee > 0m
                ? $"+ envío {CurrencyFormatter.Format(fee, CurrencyCode)} directo al repartidor"
                : "+ envío directo al repartidor";
        }
    }

    /// <summary>Gets whether <see cref="CollectionSummaryFootnote"/> should be displayed.</summary>
    public bool HasCollectionFootnote => !string.IsNullOrWhiteSpace(CollectionSummaryFootnote);

    /// <summary>Gets the created managed dispatch order when using the E2.5 workflow.</summary>
    public DispatchOrderDto? CreatedOrder { get; private set; }

    /// <summary>Gets the created dispatch ticket projection when using legacy direct mode.</summary>
    public DispatchTicketDto? CreatedTicket { get; private set; }

    /// <summary>Gets whether the 80 mm thermal shipping ticket was sent to print directly.</summary>
    public bool TicketPrinted { get; private set; }

    /// <summary>Raised when the dialog requests closing with its outcome.</summary>
    public event Action<bool>? RequestClose;

    /// <summary>Raised when the user switches between COD and Prepaid so the view can animate the transition.</summary>
    public event Action<bool>? PaymentModeChanged;

    /// <summary>Raised when form submission fails validation so the view can provide motion feedback.</summary>
    public event Action? ValidationFailed;

    /// <summary>
    /// Initializes a new instance of <see cref="DispatchTicketFormViewModel"/>.
    /// </summary>
    public DispatchTicketFormViewModel(
        IInventoryService inventoryService,
        ProductStockSummaryDto item,
        IPrinterService? printerService = null,
        ISettingsService? settingsService = null,
        string? currencyCode = null,
        IDispatchService? dispatchService = null,
        IEnumerable<ProductStockSummaryDto>? availableProducts = null,
        IDialogService? dialogService = null)
    {
        ArgumentNullException.ThrowIfNull(inventoryService);
        ArgumentNullException.ThrowIfNull(item);

        _inventoryService = inventoryService;
        _dispatchService = dispatchService;
        _printerService = printerService;
        _settingsService = settingsService;
        _dialogService = dialogService;
        _selectedProduct = item;
        CurrencyCode = CurrencyFormatter.NormalizeCurrencyCode(currencyCode ?? settingsService?.GetSettings().CurrencyCode);

        if (availableProducts != null)
        {
            foreach (var prod in availableProducts)
                AvailableProducts.Add(prod);
        }
        else
        {
            AvailableProducts.Add(item);
        }

        var enabledMethods = settingsService?.GetSettings().GetEnabledPaymentMethods() ?? PaymentMethodCatalog.All;
        foreach (var method in enabledMethods.Where(m => m != PaymentMethodType.Cash))
            PrepaidPaymentMethods.Add(new PaymentMethodOption(method, PaymentMethodCatalog.GetLabel(method)));

        if (PrepaidPaymentMethods.Count == 0)
            PrepaidPaymentMethods.Add(new PaymentMethodOption(PaymentMethodType.Transfer, PaymentMethodCatalog.GetLabel(PaymentMethodType.Transfer)));

        _selectedPrepaidMethod = PrepaidPaymentMethods[0].Method;
        _selectedCreditInstallmentCount = InstallmentPickerHelper.RefreshCountOptions(
            CreditInstallmentCountOptions,
            _selectedCreditFrequency,
            _selectedCreditInstallmentCount);

        RecalculateSuggestedShippingFee();
    }

    partial void OnSelectedProductChanged(ProductStockSummaryDto value)
    {
        ValidateQuantity();
        OnPropertyChanged(nameof(PrepaidCommissionPreviewText));
        OnPropertyChanged(nameof(CreditInstallmentPreviewText));
    }

    partial void OnQuantityTextChanged(string value)
    {
        ValidateQuantity();
        OnPropertyChanged(nameof(PrepaidCommissionPreviewText));
        OnPropertyChanged(nameof(CreditInstallmentPreviewText));
    }

    partial void OnRecipientNameChanged(string value) => ValidateRecipient();
    partial void OnDestinationAddressChanged(string value) => ValidateDestination();

    partial void OnSelectedCustomerDocumentTypeChanged(CustomerDocumentType value)
    {
        FormError = string.Empty;
        if (IsPrepaid && IsPrepaidStoreCredit && !string.IsNullOrWhiteSpace(CustomerDocument))
            ValidateCustomerDocument();
    }

    partial void OnCustomerDocumentChanged(string value)
    {
        FormError = string.Empty;
        if (IsPrepaid && IsPrepaidStoreCredit)
            ValidateCustomerDocument();
    }

    partial void OnSelectedCreditFrequencyChanged(InstallmentFrequency value)
    {
        SelectedCreditInstallmentCount = InstallmentPickerHelper.RefreshCountOptions(
            CreditInstallmentCountOptions,
            value,
            SelectedCreditInstallmentCount);
        OnPropertyChanged(nameof(CreditInstallmentPreviewText));
    }

    partial void OnSelectedPrepaidMethodChanged(PaymentMethodType value)
    {
        FormError = string.Empty;
        if (value == PaymentMethodType.StoreCredit)
        {
            ReferenceError = string.Empty;
            SetPropertyError(nameof(ReferenceCode), string.Empty);
        }
        else
        {
            CustomerDocumentError = string.Empty;
            SetPropertyError(nameof(CustomerDocument), string.Empty);
            if (!string.IsNullOrWhiteSpace(ReferenceError))
                ValidateReferenceCode();
        }

        OnPropertyChanged(nameof(CreditInstallmentPreviewText));
    }

    partial void OnIsCashOnDeliveryChanged(bool value)
    {
        FormError = string.Empty;
        if (value)
        {
            ReferenceError = string.Empty;
            SetPropertyError(nameof(ReferenceCode), string.Empty);
            CustomerDocumentError = string.Empty;
            SetPropertyError(nameof(CustomerDocument), string.Empty);
        }
        else if (!string.IsNullOrWhiteSpace(ReferenceError))
        {
            ValidateReferenceCode();
        }

        OnPropertyChanged(nameof(IsPrepaidReferenceRequired));
        OnPropertyChanged(nameof(ShowPrepaidCommissionPreview));
        OnPropertyChanged(nameof(PrepaidCommissionPreviewText));
        OnPropertyChanged(nameof(CreditInstallmentPreviewText));
        PaymentModeChanged?.Invoke(value);
    }

    partial void OnReferenceCodeChanged(string value)
    {
        if (IsPrepaid)
            ValidateReferenceCode();
    }

    partial void OnDistanceKmTextChanged(string value)
    {
        _hasManualFeeOverride = false;
        ValidateRouteAndFee();
        RecalculateSuggestedShippingFee();
    }

    partial void OnEstimatedMinutesTextChanged(string value)
    {
        _hasManualFeeOverride = false;
        ValidateRouteAndFee();
        RecalculateSuggestedShippingFee();
    }

    partial void OnShippingFeeTextChanged(string value)
    {
        if (!_isUpdatingCalculatedFee)
            _hasManualFeeOverride = true;

        ValidateRouteAndFee();
        OnPropertyChanged(nameof(PrepaidCommissionPreviewText));
        OnPropertyChanged(nameof(CreditInstallmentPreviewText));
    }

    /// <summary>Selects cash-on-delivery (contra entrega) modality.</summary>
    [RelayCommand]
    public void SelectCashOnDelivery() => IsCashOnDelivery = true;

    /// <summary>Selects prepaid transfer/deposit modality requiring bank verification.</summary>
    [RelayCommand]
    public void SelectPrepaid() => IsCashOnDelivery = false;

    /// <summary>Sets COD shipping cost as included in the total collected upon delivery.</summary>
    [RelayCommand]
    public void SelectShippingIncluded() => ShippingPaidByCustomerOnDelivery = false;

    /// <summary>Sets COD shipping cost to be paid separately by the customer directly to the courier.</summary>
    [RelayCommand]
    public void SelectShippingPaidByCustomer() => ShippingPaidByCustomerOnDelivery = true;

    /// <summary>Opens a file picker to attach a transfer receipt screenshot or PDF.</summary>
    [RelayCommand]
    public void AttachProof()
    {
        FormError = string.Empty;
        var selectedPath = _dialogService?.ShowOpenFileDialog(ProofFileFilter);
        if (string.IsNullOrWhiteSpace(selectedPath))
            return;

        if (!ProofFileValidator.TryValidateProofFile(selectedPath, out var normalizedPath, out var error))
        {
            FormError = error;
            return;
        }

        ProofFilePath = normalizedPath;
    }

    /// <summary>Clears any attached payment proof file.</summary>
    [RelayCommand]
    public void ClearProof() => ProofFilePath = string.Empty;

    /// <summary>
    /// Validates all dispatch fields and creates either a managed pending dispatch (E2.5)
    /// or a direct dispatch exit (legacy fallback when no <see cref="IDispatchService"/> is injected).
    /// </summary>
    [RelayCommand]
    public void Save()
    {
        FormError = string.Empty;
        ValidateQuantity();
        ValidateRecipient();
        ValidateDestination();
        ValidateRouteAndFee();
        ValidateReferenceCode();
        ValidateCustomerDocument();

        if (HasErrors
            || !TryParsePositiveInt(QuantityText, out var quantity)
            || !TryParseNonNegativeDecimal(DistanceKmText, out var distanceKm)
            || !TryParseNonNegativeInt(EstimatedMinutesText, out var estimatedMinutes)
            || !TryParseShippingFee(ShippingFeeText, CurrencyCode, out var shippingFee))
        {
            ValidationFailed?.Invoke();
            return;
        }

        if (IsManagedDispatchFlow
            && IsPrepaid
            && IsPrepaidStoreCredit
            && string.Equals(CurrencyCode, "COP", StringComparison.OrdinalIgnoreCase)
            && (UnitPrice * quantity) + shippingFee < StoreCreditAccount.MinimumCopAmount)
        {
            FormError = "El monto mínimo para crédito propio es de $300.000 COP.";
            ValidationFailed?.Invoke();
            return;
        }

        try
        {
            if (_dispatchService != null)
            {
                var paymentMethod = IsCashOnDelivery
                    ? DispatchPaymentMethod.CashOnDelivery
                    : DispatchPaymentMethod.Prepaid;

                var normalizedChannel = string.Equals(SelectedOriginChannel, UnspecifiedChannelOption, StringComparison.OrdinalIgnoreCase)
                    ? string.Empty
                    : (SelectedOriginChannel ?? string.Empty).Trim();

                var resolvedPlatform = IsPrepaid
                    ? (SelectedPrepaidMethod == PaymentMethodType.Transfer
                        ? PaymentPlatform
                        : PaymentMethodCatalog.GetLabel(SelectedPrepaidMethod))
                    : string.Empty;

                CreatedOrder = _dispatchService.CreatePendingDispatch(new CreateDispatchRequest(
                    ProductId,
                    quantity,
                    RecipientName,
                    DestinationAddress,
                    paymentMethod,
                    distanceKm,
                    estimatedMinutes,
                    _hasManualFeeOverride ? shippingFee : null,
                    IsPrepaid ? ReferenceCode : string.Empty,
                    Notes,
                    normalizedChannel,
                    resolvedPlatform,
                    IsPrepaid ? ProofFilePath : string.Empty,
                    IsCashOnDelivery ? CourierName : string.Empty,
                    IsCashOnDelivery && ShippingPaidByCustomerOnDelivery,
                    IsCashOnDelivery ? PaymentMethodType.Cash : SelectedPrepaidMethod,
                    IsPrepaid && IsPrepaidStoreCredit
                        ? CustomerDocumentId.Create(SelectedCustomerDocumentType, CustomerDocument).CanonicalValue
                        : string.Empty,
                    IsPrepaid && IsPrepaidStoreCredit ? CustomerPhone : string.Empty,
                    null,
                    IsPrepaid && IsPrepaidStoreCredit ? SelectedCreditInstallmentCount : 1,
                    IsPrepaid && IsPrepaidStoreCredit ? SelectedCreditFrequency : InstallmentFrequency.Monthly));

                RequestClose?.Invoke(true);
                return;
            }

            var ticket = _inventoryService.RegisterDispatch(
                ProductId,
                quantity,
                RecipientName,
                DestinationAddress,
                ReferenceCode,
                Notes);

            CreatedTicket = ticket;

            if (PrintImmediately && _printerService != null)
            {
                var settings = _settingsService?.GetSettings();
                TicketPrinted = _printerService.PrintDispatchTicket(ticket, settings?.BusinessName, CurrencyCode);
            }

            RequestClose?.Invoke(true);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            FormError = ex.Message;
            ValidationFailed?.Invoke();
        }
    }

    /// <summary>Cancels the dispatch dialog.</summary>
    [RelayCommand]
    public void Cancel() => RequestClose?.Invoke(false);

    private decimal CalculateSubtotal()
    {
        var qty = TryParsePositiveInt(QuantityText, out var parsed) ? parsed : 0;
        return UnitPrice * qty;
    }

    private decimal CalculateParsedShippingFee()
    {
        return TryParseShippingFee(ShippingFeeText, CurrencyCode, out var parsedFee) ? parsedFee : 0m;
    }

    private void RecalculateSuggestedShippingFee()
    {
        if (_dispatchService == null || _hasManualFeeOverride)
            return;

        if (!TryParseNonNegativeDecimal(DistanceKmText, out var distanceKm)
            || !TryParseNonNegativeInt(EstimatedMinutesText, out var estimatedMinutes))
        {
            return;
        }

        var suggested = _dispatchService.CalculateShippingFee(distanceKm, estimatedMinutes);
        _isUpdatingCalculatedFee = true;
        try
        {
            ShippingFeeText = suggested.ToString("0.##", CultureInfo.InvariantCulture);
        }
        finally
        {
            _isUpdatingCalculatedFee = false;
        }
    }

    private void ValidateQuantity()
    {
        string error;
        if (!TryParsePositiveInt(QuantityText, out var qty))
            error = "Ingrese una cantidad entera mayor a 0.";
        else if (qty > AvailableStock)
            error = $"Stock insuficiente para envío. Disponible: {AvailableStock}.";
        else
            error = string.Empty;

        QuantityError = error;
        SetPropertyError(nameof(QuantityText), error);
    }

    private void ValidateRecipient()
    {
        var error = string.IsNullOrWhiteSpace(RecipientName)
            ? "El destinatario es obligatorio."
            : string.Empty;

        RecipientError = error;
        SetPropertyError(nameof(RecipientName), error);
    }

    private void ValidateDestination()
    {
        var error = string.IsNullOrWhiteSpace(DestinationAddress)
            ? "La dirección o destino es obligatorio."
            : string.Empty;

        DestinationError = error;
        SetPropertyError(nameof(DestinationAddress), error);
    }

    private void ValidateRouteAndFee()
    {
        var valid = TryParseNonNegativeDecimal(DistanceKmText, out _)
            && TryParseNonNegativeInt(EstimatedMinutesText, out _)
            && TryParseShippingFee(ShippingFeeText, CurrencyCode, out _);

        var error = valid ? string.Empty : "Distancia, tiempo (min) y costo de envío deben ser valores válidos mayores o iguales a 0.";
        RouteError = error;
        SetPropertyError(nameof(DistanceKmText), error);
    }

    private void ValidateReferenceCode()
    {
        var error = IsManagedDispatchFlow && IsPrepaidReferenceRequired && string.IsNullOrWhiteSpace(ReferenceCode)
            ? (PaymentMethodCatalog.RequiresApprovalReference(SelectedPrepaidMethod)
                ? $"El código de aprobación de {PaymentMethodCatalog.GetLabel(SelectedPrepaidMethod)} es obligatorio."
                : "El número de referencia o comprobante es obligatorio en pago previo.")
            : string.Empty;

        ReferenceError = error;
        SetPropertyError(nameof(ReferenceCode), error);
    }

    private void ValidateCustomerDocument()
    {
        var error = IsManagedDispatchFlow && IsPrepaid && IsPrepaidStoreCredit
            && !CustomerDocumentId.TryCreate(SelectedCustomerDocumentType, CustomerDocument, out _, out var docError)
            ? docError
            : string.Empty;

        CustomerDocumentError = error;
        SetPropertyError(nameof(CustomerDocument), error);
    }

    private static bool TryParsePositiveInt(string? text, out int value)
    {
        value = 0;
        return !string.IsNullOrWhiteSpace(text)
            && int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value)
            && value > 0;
    }

    private static bool TryParseNonNegativeInt(string? text, out int value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text))
            return true;

        return int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value)
            && value >= 0;
    }

    private static bool TryParseShippingFee(string? text, string currencyCode, out decimal value)
    {
        value = 0m;
        if (string.IsNullOrWhiteSpace(text))
            return true;

        return MonetaryInputParser.TryParseNonNegative(text, currencyCode, out value);
    }

    private static bool TryParseNonNegativeDecimal(string? text, out decimal value)
    {
        value = 0m;
        if (string.IsNullOrWhiteSpace(text))
            return true;

        var normalized = text.Trim().Replace(',', '.');
        return decimal.TryParse(normalized, NumberStyles.Number, CultureInfo.InvariantCulture, out value)
            && value >= 0m;
    }
}
