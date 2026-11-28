using System.Collections.ObjectModel;
using System.Globalization;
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
/// Modal ViewModel for creating a pending dispatch order with distance/time fee calculation,
/// origin channel tagging, and reactive modality fields (contra entrega vs. pago previo).
/// </summary>
public partial class DispatchTicketFormViewModel : ValidatableViewModel
{
    private const string UnspecifiedChannelOption = "Sin especificar";
    private const string ProofFileFilter = "Comprobantes (*.png;*.jpg;*.jpeg;*.webp;*.pdf)|*.png;*.jpg;*.jpeg;*.webp;*.pdf|Todos los archivos (*.*)|*.*";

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

    /// <summary>Gets the formatted grand total (product subtotal + shipping fee).</summary>
    public string GrandTotalText => CurrencyFormatter.Format(CalculateSubtotal() + CalculateParsedShippingFee(), CurrencyCode);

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

        RecalculateSuggestedShippingFee();
    }

    partial void OnSelectedProductChanged(ProductStockSummaryDto value) => ValidateQuantity();
    partial void OnQuantityTextChanged(string value) => ValidateQuantity();
    partial void OnRecipientNameChanged(string value) => ValidateRecipient();
    partial void OnDestinationAddressChanged(string value) => ValidateDestination();

    partial void OnIsCashOnDeliveryChanged(bool value)
    {
        FormError = string.Empty;
        if (value)
        {
            ReferenceError = string.Empty;
            SetPropertyError(nameof(ReferenceCode), string.Empty);
        }
        else if (!string.IsNullOrWhiteSpace(ReferenceError))
        {
            ValidateReferenceCode();
        }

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
        var selectedPath = _dialogService?.ShowOpenFileDialog(ProofFileFilter);
        if (!string.IsNullOrWhiteSpace(selectedPath))
            ProofFilePath = selectedPath;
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

        if (HasErrors
            || !TryParsePositiveInt(QuantityText, out var quantity)
            || !TryParseNonNegativeDecimal(DistanceKmText, out var distanceKm)
            || !TryParseNonNegativeInt(EstimatedMinutesText, out var estimatedMinutes)
            || !TryParseNonNegativeDecimal(ShippingFeeText, out var shippingFee))
        {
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
                    IsPrepaid ? PaymentPlatform : string.Empty,
                    IsPrepaid ? ProofFilePath : string.Empty,
                    IsCashOnDelivery ? CourierName : string.Empty,
                    IsCashOnDelivery && ShippingPaidByCustomerOnDelivery));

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
        return TryParseNonNegativeDecimal(ShippingFeeText, out var parsedFee) ? parsedFee : 0m;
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
            && TryParseNonNegativeDecimal(ShippingFeeText, out _);

        var error = valid ? string.Empty : "Distancia, tiempo (min) y costo de envío deben ser valores válidos mayores o iguales a 0.";
        RouteError = error;
        SetPropertyError(nameof(DistanceKmText), error);
    }

    private void ValidateReferenceCode()
    {
        var error = IsManagedDispatchFlow && IsPrepaid && string.IsNullOrWhiteSpace(ReferenceCode)
            ? "El número de referencia o comprobante es obligatorio en pago previo."
            : string.Empty;

        ReferenceError = error;
        SetPropertyError(nameof(ReferenceCode), error);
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
