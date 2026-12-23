using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.UI.ViewModels;

/// <summary>
/// Display option pairing a <see cref="MovementType"/> value with its localized Spanish label.
/// </summary>
public sealed record MovementTypeOption(MovementType Type, string Label);

/// <summary>
/// Modal form ViewModel for registering single-warehouse entries and exits with POS payment methods
/// (including Addi, Sistecrédito, and Crédito propio) and <see cref="System.ComponentModel.INotifyDataErrorInfo"/> validation.
/// </summary>
public partial class MovementFormViewModel : ValidatableViewModel
{
    private readonly IInventoryService _inventoryService;
    private readonly ISettingsService? _settingsService;
    private readonly string _currencyCode;

    [ObservableProperty]
    private MovementType _selectedMovementType;

    [ObservableProperty]
    private Product? _selectedProduct;

    [ObservableProperty]
    private string _quantityText = string.Empty;

    [ObservableProperty]
    private PaymentMethodType _selectedPaymentMethod = PaymentMethodType.Cash;

    [ObservableProperty]
    private string _paymentReference = string.Empty;

    [ObservableProperty]
    private string _customerName = string.Empty;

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
    private string _notes = string.Empty;

    [ObservableProperty]
    private string _productError = string.Empty;

    [ObservableProperty]
    private string _quantityError = string.Empty;

    [ObservableProperty]
    private string _paymentReferenceError = string.Empty;

    [ObservableProperty]
    private string _customerNameError = string.Empty;

    [ObservableProperty]
    private string _customerDocumentError = string.Empty;

    [ObservableProperty]
    private string _formError = string.Empty;

    /// <summary>
    /// Gets the selectable movement types shown in the modal form.
    /// </summary>
    public IReadOnlyList<MovementTypeOption> MovementTypes { get; } = new[]
    {
        new MovementTypeOption(MovementType.Entry, "Entrada"),
        new MovementTypeOption(MovementType.Exit, "Salida")
    };

    /// <summary>
    /// Gets the enabled store payment methods available when registering a sale/exit.
    /// </summary>
    public ObservableCollection<PaymentMethodOption> PaymentMethods { get; } = new();

    /// <summary>
    /// Gets the catalog of products available for selection.
    /// </summary>
    public ObservableCollection<Product> Products { get; } = new();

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

    /// <summary>Gets the live summary showing deferred installment value and automatic due date.</summary>
    public string CreditInstallmentPreviewText
    {
        get
        {
            var amount = SelectedProduct != null && TryParsePositiveQuantity(QuantityText, out var qty)
                ? SelectedProduct.SalePrice * qty
                : 0m;
            return InstallmentPickerHelper.BuildPreviewText(
                amount,
                SelectedCreditInstallmentCount,
                SelectedCreditFrequency,
                _currencyCode);
        }
    }

    /// <summary>
    /// Gets the dialog window title matching the currently selected movement type.
    /// </summary>
    public string Title => SelectedMovementType switch
    {
        MovementType.Entry => "Registrar Entrada",
        MovementType.Exit => "Registrar Salida",
        _ => "Registrar Movimiento"
    };

    /// <summary>
    /// Gets a concise contextual subtitle distinguishing stock entries from inventory exits.
    /// </summary>
    public string Subtitle => SelectedMovementType switch
    {
        MovementType.Entry => "Ingreso de unidades al inventario del almacén",
        MovementType.Exit => "Salida de unidades del inventario y medio de pago asociado",
        _ => "Registro de entrada o salida de inventario"
    };

    /// <summary>Gets whether the current movement is a sale/exit requiring payment method selection.</summary>
    public bool IsSaleExit => SelectedMovementType == MovementType.Exit;

    /// <summary>Gets whether a payment reference field should be displayed (Transfer, Card, Addi, Sistecrédito).</summary>
    public bool ShowPaymentReference => IsSaleExit && SelectedPaymentMethod is not (PaymentMethodType.Cash or PaymentMethodType.StoreCredit);

    /// <summary>Gets the contextual label for the payment reference field.</summary>
    public string PaymentReferenceLabel => PaymentMethodCatalog.RequiresApprovalReference(SelectedPaymentMethod)
        ? $"Código de aprobación {PaymentMethodCatalog.GetLabel(SelectedPaymentMethod)} *"
        : "Referencia o comprobante (opcional)";

    /// <summary>Gets whether store credit customer fields should be displayed.</summary>
    public bool ShowStoreCreditFields => IsSaleExit && SelectedPaymentMethod == PaymentMethodType.StoreCredit;

    /// <summary>Gets whether a commission/net payout summary banner should be shown for Addi or Sistecrédito.</summary>
    public bool ShowCommissionPreview => IsSaleExit
        && PaymentMethodCatalog.SupportsCommission(SelectedPaymentMethod)
        && SelectedProduct != null
        && TryParsePositiveQuantity(QuantityText, out _);

    /// <summary>Gets the live summary text showing gross total, provider commission, and net store payout.</summary>
    public string CommissionPreviewText
    {
        get
        {
            if (!ShowCommissionPreview || SelectedProduct == null || !TryParsePositiveQuantity(QuantityText, out var qty))
                return string.Empty;

            var baseAmount = SelectedProduct.SalePrice * qty;
            var settings = _settingsService?.GetSettings();
            var pct = settings?.GetCommissionPercent(SelectedPaymentMethod) ?? 0m;
            var feeMode = settings?.CreditFeeMode ?? CreditFeeMode.AddToCustomer;
            var breakdown = PaymentMethodCatalog.CalculateFeeBreakdown(baseAmount, pct, feeMode, _currencyCode);
            var methodLabel = PaymentMethodCatalog.GetLabel(SelectedPaymentMethod);

            if (pct <= 0m)
                return $"{methodLabel}: total cliente {CurrencyFormatter.Format(baseAmount, _currencyCode)} (sin porcentaje configurado en Ajustes)";

            return breakdown.AddedToCustomer
                ? $"{methodLabel} (+{pct:0.##}% al cliente): base {CurrencyFormatter.Format(breakdown.BaseAmount, _currencyCode)} + recargo {CurrencyFormatter.Format(breakdown.FeeAmount, _currencyCode)} = Total cliente {CurrencyFormatter.Format(breakdown.CustomerTotal, _currencyCode)}"
                : $"{methodLabel} (comisión tienda {pct:0.##}%): cliente paga {CurrencyFormatter.Format(breakdown.CustomerTotal, _currencyCode)} · comisión -{CurrencyFormatter.Format(breakdown.FeeAmount, _currencyCode)} · neto tienda {CurrencyFormatter.Format(breakdown.StoreNetAmount, _currencyCode)}";
        }
    }

    /// <summary>
    /// Gets a value indicating whether the current product stock indicator should be shown.
    /// </summary>
    public bool ShowAvailableStock => SelectedMovementType == MovementType.Exit && SelectedProduct != null;

    /// <summary>
    /// Gets the current global stock of the selected product.
    /// </summary>
    public int AvailableStock => ShowAvailableStock
        ? _inventoryService.GetTotalStockByProduct(SelectedProduct!.Id)
        : 0;

    /// <summary>
    /// Raised when the form requests closing with the dialog outcome (true = registered, false = cancelled).
    /// </summary>
    public event Action<bool>? RequestClose;

    /// <summary>
    /// Initializes a new instance of <see cref="MovementFormViewModel"/> preselected with the given movement type.
    /// </summary>
    public MovementFormViewModel(
        IInventoryService inventoryService,
        ICatalogService catalogService,
        MovementType initialMovementType = MovementType.Entry,
        ISettingsService? settingsService = null)
    {
        _inventoryService = inventoryService;
        _settingsService = settingsService;
        _selectedMovementType = initialMovementType;

        var settings = _settingsService?.GetSettings();
        _currencyCode = CurrencyFormatter.NormalizeCurrencyCode(settings?.CurrencyCode);
        var enabledMethods = settings?.GetEnabledPaymentMethods() ?? PaymentMethodCatalog.All;
        // Store credit accounts are created and managed exclusively from Cartera, not from direct entry/exit movements.
        foreach (var method in enabledMethods)
        {
            if (method == PaymentMethodType.StoreCredit)
                continue;

            PaymentMethods.Add(new PaymentMethodOption(method, PaymentMethodCatalog.GetLabel(method)));
        }

        if (PaymentMethods.Count == 0)
            PaymentMethods.Add(new PaymentMethodOption(PaymentMethodType.Cash, PaymentMethodCatalog.GetLabel(PaymentMethodType.Cash)));

        _selectedPaymentMethod = PaymentMethods[0].Method;

        foreach (var product in catalogService.GetAllProducts())
        {
            Products.Add(product);
        }

        _selectedCreditInstallmentCount = InstallmentPickerHelper.RefreshCountOptions(
            CreditInstallmentCountOptions,
            _selectedCreditFrequency,
            _selectedCreditInstallmentCount);
    }

    /// <summary>
    /// Updates dependent title and stock indicator when the movement type changes.
    /// </summary>
    partial void OnSelectedMovementTypeChanged(MovementType value)
    {
        FormError = string.Empty;
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Subtitle));
        OnPropertyChanged(nameof(IsSaleExit));
        OnPropertyChanged(nameof(ShowAvailableStock));
        OnPropertyChanged(nameof(AvailableStock));
        OnPropertyChanged(nameof(ShowPaymentReference));
        OnPropertyChanged(nameof(ShowStoreCreditFields));
        OnPropertyChanged(nameof(ShowCommissionPreview));
        OnPropertyChanged(nameof(CommissionPreviewText));
        OnPropertyChanged(nameof(CreditInstallmentPreviewText));
        ValidatePaymentFields();
    }

    /// <summary>
    /// Revalidates the selected product and refreshes the available stock indicator.
    /// </summary>
    partial void OnSelectedProductChanged(Product? value)
    {
        FormError = string.Empty;
        ValidateProduct();
        OnPropertyChanged(nameof(ShowAvailableStock));
        OnPropertyChanged(nameof(AvailableStock));
        OnPropertyChanged(nameof(ShowCommissionPreview));
        OnPropertyChanged(nameof(CommissionPreviewText));
        OnPropertyChanged(nameof(CreditInstallmentPreviewText));
    }

    /// <summary>
    /// Revalidates the quantity text whenever it changes.
    /// </summary>
    partial void OnQuantityTextChanged(string value)
    {
        FormError = string.Empty;
        ValidateQuantity();
        OnPropertyChanged(nameof(ShowCommissionPreview));
        OnPropertyChanged(nameof(CommissionPreviewText));
        OnPropertyChanged(nameof(CreditInstallmentPreviewText));
    }

    partial void OnSelectedPaymentMethodChanged(PaymentMethodType value)
    {
        FormError = string.Empty;
        OnPropertyChanged(nameof(ShowPaymentReference));
        OnPropertyChanged(nameof(PaymentReferenceLabel));
        OnPropertyChanged(nameof(ShowStoreCreditFields));
        OnPropertyChanged(nameof(ShowCommissionPreview));
        OnPropertyChanged(nameof(CommissionPreviewText));
        OnPropertyChanged(nameof(CreditInstallmentPreviewText));
        ValidatePaymentFields();
    }

    partial void OnPaymentReferenceChanged(string value)
    {
        FormError = string.Empty;
        ValidatePaymentReference();
    }

    partial void OnCustomerNameChanged(string value)
    {
        FormError = string.Empty;
        ValidateCustomerName();
    }

    partial void OnSelectedCustomerDocumentTypeChanged(CustomerDocumentType value)
    {
        FormError = string.Empty;
        if (ShowStoreCreditFields && !string.IsNullOrWhiteSpace(CustomerDocument))
            ValidateCustomerDocument();
    }

    partial void OnCustomerDocumentChanged(string value)
    {
        FormError = string.Empty;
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

    /// <summary>
    /// Validates all active fields and submits the movement through <see cref="IInventoryService"/>, keeping the modal open on errors.
    /// </summary>
    [RelayCommand]
    public void Save()
    {
        FormError = string.Empty;
        ValidateAll();

        if (HasErrors || SelectedProduct == null || !TryParsePositiveQuantity(QuantityText, out var quantity))
            return;

        if (ShowStoreCreditFields
            && string.Equals(_currencyCode, "COP", StringComparison.OrdinalIgnoreCase)
            && SelectedProduct.SalePrice * quantity < StoreCreditAccount.MinimumCopAmount)
        {
            FormError = "El monto mínimo para crédito propio es de $300.000 COP.";
            return;
        }

        var canonicalCreditDocument = string.Empty;
        if (ShowStoreCreditFields)
        {
            canonicalCreditDocument = CustomerDocumentId.Create(SelectedCustomerDocumentType, CustomerDocument).CanonicalValue;
        }

        var request = new StockMovementRequest(
            SelectedProduct.Id,
            SelectedMovementType,
            quantity,
            Notes?.Trim() ?? string.Empty,
            IsSaleExit ? SelectedPaymentMethod : PaymentMethodType.Cash,
            ShowPaymentReference ? (PaymentReference?.Trim() ?? string.Empty) : string.Empty,
            ShowStoreCreditFields ? (CustomerName?.Trim() ?? string.Empty) : string.Empty,
            canonicalCreditDocument,
            ShowStoreCreditFields ? (CustomerPhone?.Trim() ?? string.Empty) : string.Empty,
            null,
            ShowStoreCreditFields ? SelectedCreditInstallmentCount : 1,
            ShowStoreCreditFields ? SelectedCreditFrequency : InstallmentFrequency.Monthly);

        try
        {
            _inventoryService.RegisterMovement(request);
            RequestClose?.Invoke(true);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            FormError = ex.Message;
        }
    }

    /// <summary>
    /// Cancels registration and closes the dialog with a false result.
    /// </summary>
    [RelayCommand]
    public void Cancel()
    {
        RequestClose?.Invoke(false);
    }

    /// <summary>
    /// Runs validation across all fields in the movement form.
    /// </summary>
    private void ValidateAll()
    {
        ValidateProduct();
        ValidateQuantity();
        ValidatePaymentFields();
    }

    private void ValidatePaymentFields()
    {
        ValidatePaymentReference();
        ValidateCustomerName();
        ValidateCustomerDocument();
    }

    private void ValidatePaymentReference()
    {
        var error = IsSaleExit
            && PaymentMethodCatalog.RequiresApprovalReference(SelectedPaymentMethod)
            && string.IsNullOrWhiteSpace(PaymentReference)
            ? $"Ingrese el código de aprobación de {PaymentMethodCatalog.GetLabel(SelectedPaymentMethod)}."
            : string.Empty;

        PaymentReferenceError = error;
        SetPropertyError(nameof(PaymentReference), error);
    }

    private void ValidateCustomerName()
    {
        var error = ShowStoreCreditFields && string.IsNullOrWhiteSpace(CustomerName)
            ? "Ingrese el nombre del cliente para abrir el crédito propio."
            : string.Empty;

        CustomerNameError = error;
        SetPropertyError(nameof(CustomerName), error);
    }

    private void ValidateCustomerDocument()
    {
        var error = ShowStoreCreditFields && !CustomerDocumentId.TryCreate(SelectedCustomerDocumentType, CustomerDocument, out _, out var docError)
            ? docError
            : string.Empty;

        CustomerDocumentError = error;
        SetPropertyError(nameof(CustomerDocument), error);
    }

    /// <summary>
    /// Validates that a product has been selected.
    /// </summary>
    private void ValidateProduct()
    {
        var error = SelectedProduct == null
            ? "Debe seleccionar un producto."
            : string.Empty;

        ProductError = error;
        SetPropertyError(nameof(SelectedProduct), error);
    }

    /// <summary>
    /// Validates that the quantity parses as a strictly positive integer.
    /// </summary>
    private void ValidateQuantity()
    {
        var error = TryParsePositiveQuantity(QuantityText, out _)
            ? string.Empty
            : "Ingrese una cantidad entera mayor a 0.";

        QuantityError = error;
        SetPropertyError(nameof(QuantityText), error);
    }

    /// <summary>
    /// Parses a strictly positive integer quantity from text input.
    /// </summary>
    private static bool TryParsePositiveQuantity(string? text, out int quantity)
    {
        quantity = 0;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        return int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out quantity)
            && quantity > 0;
    }
}
