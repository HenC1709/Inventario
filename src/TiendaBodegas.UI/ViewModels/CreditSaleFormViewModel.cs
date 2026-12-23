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
/// Read-only catalog product or pre-assembled combo option selectable in <see cref="CreditSaleFormViewModel"/>.
/// </summary>
public sealed record CreditSaleCatalogOption(
    int ProductId,
    string Name,
    string Sku,
    decimal SalePrice,
    int AvailableStock,
    bool IsCombo,
    string CurrencyCode)
{
    public string PriceFormatted => CurrencyFormatter.Format(SalePrice, CurrencyCode);
    public string DisplayLabel => IsCombo
        ? $"[Combo] {Name} ({Sku}) · {PriceFormatted} · Stock: {AvailableStock}"
        : $"{Name} ({Sku}) · {PriceFormatted} · Stock: {AvailableStock}";
}

/// <summary>
/// Read-only cart line item priced strictly from the catalog (never editable by the employee).
/// </summary>
public sealed class CreditSaleCartLineItem : ObservableObject
{
    private int _quantity;

    public int ProductId { get; }
    public string ProductName { get; }
    public string ProductSku { get; }
    public bool IsCombo { get; }
    public decimal UnitPrice { get; }
    public int AvailableStock { get; }
    public string CurrencyCode { get; }

    public int Quantity
    {
        get => _quantity;
        set
        {
            if (SetProperty(ref _quantity, value))
                OnPropertyChanged(nameof(LineSubtotalFormatted));
        }
    }

    public string TagLabel => IsCombo ? "Combo" : ProductSku;
    public string UnitPriceFormatted => CurrencyFormatter.Format(UnitPrice, CurrencyCode);
    public decimal LineSubtotal => UnitPrice * Quantity;
    public string LineSubtotalFormatted => CurrencyFormatter.Format(LineSubtotal, CurrencyCode);

    public CreditSaleCartLineItem(
        int productId,
        string productName,
        string productSku,
        bool isCombo,
        decimal unitPrice,
        int availableStock,
        int quantity,
        string currencyCode)
    {
        ProductId = productId;
        ProductName = productName;
        ProductSku = productSku;
        IsCombo = isCombo;
        UnitPrice = unitPrice;
        AvailableStock = availableStock;
        _quantity = quantity;
        CurrencyCode = currencyCode;
    }
}

/// <summary>
/// Modal ViewModel for authorized multi-product and combo store credit sales.
/// Pricing, owner financing rates, delinquency rules, and credit limits are strictly read-only and enforced by <see cref="ICustomerCreditService"/>.
/// </summary>
public partial class CreditSaleFormViewModel : ObservableObject
{
    private readonly ICustomerCreditService _customerCreditService;
    private readonly List<CreditSaleCatalogOption> _allCatalogOptions = new();
    private string _pendingOperationId = Guid.NewGuid().ToString("N");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DocumentMaxLength))]
    [NotifyPropertyChangedFor(nameof(DocumentPlaceholder))]
    private CustomerDocumentType _selectedDocumentType = CustomerDocumentType.Cc;

    [ObservableProperty]
    private string _documentNumberText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFoundCustomer))]
    [NotifyPropertyChangedFor(nameof(CustomerStatusTone))]
    [NotifyPropertyChangedFor(nameof(CanRequestAuthorization))]
    [NotifyPropertyChangedFor(nameof(RequestActionButtonLabel))]
    [NotifyPropertyChangedFor(nameof(ShowCustomerBlockNotice))]
    [NotifyPropertyChangedFor(nameof(CustomerBlockNoticeText))]
    [NotifyPropertyChangedFor(nameof(CanAddItems))]
    [NotifyPropertyChangedFor(nameof(CanConfirmSale))]
    private CustomerCreditProfileDto? _foundCustomer;

    [ObservableProperty]
    private bool _showNewCustomerForm;

    [ObservableProperty]
    private string _notFoundPromptText = string.Empty;

    [ObservableProperty]
    private string _newCustomerFullName = string.Empty;

    [ObservableProperty]
    private string _newCustomerPhone = string.Empty;

    [ObservableProperty]
    private bool _showRequestForm;

    [ObservableProperty]
    private string _requestedLimitText = string.Empty;

    [ObservableProperty]
    private string _requestJustification = string.Empty;

    [ObservableProperty]
    private string _productSearchText = string.Empty;

    [ObservableProperty]
    private CreditSaleCatalogOption? _selectedCatalogProduct;

    [ObservableProperty]
    private string _quantityToAddText = "1";

    [ObservableProperty]
    private InstallmentFrequency _selectedInstallmentFrequency = InstallmentFrequency.Monthly;

    [ObservableProperty]
    private int _selectedInstallmentCount = 1;

    [ObservableProperty]
    private string _notes = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SubtotalFormatted))]
    [NotifyPropertyChangedFor(nameof(FinancingLabel))]
    [NotifyPropertyChangedFor(nameof(FinancingAmountFormatted))]
    [NotifyPropertyChangedFor(nameof(TotalFinancedFormatted))]
    [NotifyPropertyChangedFor(nameof(InstallmentSummaryText))]
    [NotifyPropertyChangedFor(nameof(RemainingAfterSaleFormatted))]
    [NotifyPropertyChangedFor(nameof(ExceedsAvailableCredit))]
    [NotifyPropertyChangedFor(nameof(HasPreviewBlock))]
    [NotifyPropertyChangedFor(nameof(PreviewBlockReason))]
    [NotifyPropertyChangedFor(nameof(CanConfirmSale))]
    private CreditSalePreviewDto? _preview;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusMessage))]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private bool _isErrorMessage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanConfirmSale))]
    private bool _isSubmitting;

    /// <summary>Gets the active store currency code.</summary>
    public string CurrencyCode { get; }

    /// <summary>Gets the newly created credit account when confirmed.</summary>
    public StoreCreditAccountDto? CreatedAccount { get; private set; }

    /// <summary>Raised when the modal requests closure (<c>true</c> = sale confirmed, <c>false</c> = cancelled).</summary>
    public event Action<bool>? RequestClose;

    public string Title => "Nueva venta a crédito";
    public string Subtitle => "Consulte el cliente por documento, agregue productos del catálogo y confirme según su cupo autorizado.";

    public IReadOnlyList<CustomerDocumentTypeOption> DocumentTypes { get; } =
        CustomerDocumentPickerHelper.CreateOptions();

    public IReadOnlyList<InstallmentFrequencyOption> InstallmentFrequencies { get; } =
        InstallmentPickerHelper.CreateFrequencyOptions();

    public ObservableCollection<InstallmentCountOption> InstallmentCountOptions { get; } = new();
    public ObservableCollection<CreditSaleCatalogOption> AvailableCatalogProducts { get; } = new();
    public ObservableCollection<CreditSaleCartLineItem> CartItems { get; } = new();

    public int DocumentMaxLength => CustomerDocumentId.GetMaxDigits(SelectedDocumentType);
    public string DocumentPlaceholder => CustomerDocumentPickerHelper.GetPlaceholder(SelectedDocumentType);

    public bool HasFoundCustomer => FoundCustomer != null;
    public bool HasCartItems => CartItems.Count > 0;
    public bool HasNoCartItems => CartItems.Count == 0;
    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(StatusMessage);
    public bool CanAddItems => FoundCustomer?.CanPurchaseOnCredit == true;
    public bool CanRequestAuthorization => FoundCustomer != null && !FoundCustomer.HasPendingRequest && !FoundCustomer.IsDelinquent;

    public string RequestActionButtonLabel => FoundCustomer?.HasActiveLine == true
        ? "Solicitar aumento de cupo"
        : "Solicitar autorización";

    public string CustomerStatusTone => FoundCustomer switch
    {
        null => "Neutral",
        { IsDelinquent: true } => "Danger",
        { LineStatus: CreditLineStatus.Active } => "Success",
        { LineStatus: CreditLineStatus.Suspended } => "Danger",
        { LineStatus: CreditLineStatus.Rejected } => "Danger",
        { HasPendingRequest: true } => "Warning",
        _ => "Neutral"
    };

    public bool ShowCustomerBlockNotice => !string.IsNullOrEmpty(CustomerBlockNoticeText);

    public string CustomerBlockNoticeText
    {
        get
        {
            if (FoundCustomer == null)
                return string.Empty;

            if (FoundCustomer.IsDelinquent)
                return $"Cliente bloqueado por mora ({FoundCustomer.OverdueAccountsCount} crédito(s) vencido(s)). Debe regularizar los saldos vencidos para realizar nuevas compras a crédito.";

            if (FoundCustomer.LineStatus == CreditLineStatus.Suspended)
            {
                return string.IsNullOrWhiteSpace(FoundCustomer.SuspensionReason)
                    ? "Línea de crédito suspendida por el propietario. Solo se permiten abonos a créditos existentes."
                    : $"Línea suspendida por el propietario: {FoundCustomer.SuspensionReason}";
            }

            if (FoundCustomer.HasPendingRequest)
            {
                var req = FoundCustomer.PendingRequest!;
                return $"Solicitud {req.FolioCode} ({req.RequestKindLabel}) pendiente de aprobación del propietario por {req.RequestedLimitFormatted}.";
            }

            if (FoundCustomer.LineStatus == CreditLineStatus.Rejected)
                return "La solicitud anterior fue rechazada por el propietario. Puede enviar una nueva solicitud de autorización.";

            if (FoundCustomer.LineStatus == CreditLineStatus.NotAuthorized)
                return "El cliente aún no tiene línea de crédito autorizada por el propietario. Solicite autorización para habilitar compras a crédito.";

            if (FoundCustomer.AvailableCredit <= 0m)
                return "El cliente no dispone de cupo libre en este momento. Registre abonos o solicite un aumento de cupo al propietario.";

            return string.Empty;
        }
    }

    public string SubtotalFormatted => Preview != null
        ? CurrencyFormatter.Format(Preview.Subtotal, Preview.CurrencyCode)
        : CurrencyFormatter.Format(0m, CurrencyCode);

    public string FinancingLabel => Preview != null && Preview.AppliedFinancingPercent > 0m
        ? $"Financiación ({Preview.AppliedFinancingPercent:0.##}% aplicado · {Preview.EquivalentAnnualRatePercent:0.##}% E.A.)"
        : "Financiación (0% configurado por propietario)";

    public string FinancingAmountFormatted => Preview != null
        ? CurrencyFormatter.Format(Preview.FinancingAmount, Preview.CurrencyCode)
        : CurrencyFormatter.Format(0m, CurrencyCode);

    public string TotalFinancedFormatted => Preview != null
        ? CurrencyFormatter.Format(Preview.TotalFinanced, Preview.CurrencyCode)
        : CurrencyFormatter.Format(0m, CurrencyCode);

    public string InstallmentSummaryText => Preview != null && Preview.TotalFinanced > 0m
        ? InstallmentPickerHelper.BuildPreviewText(
            Preview.TotalFinanced,
            Preview.InstallmentCount,
            Preview.InstallmentFrequency,
            Preview.CurrencyCode)
        : "Agregue productos del catálogo para calcular cuotas";

    public string RemainingAfterSaleFormatted => Preview != null
        ? CurrencyFormatter.Format(Preview.RemainingCreditAfterSale, Preview.CurrencyCode)
        : (FoundCustomer != null ? FoundCustomer.AvailableCreditFormatted : CurrencyFormatter.Format(0m, CurrencyCode));

    public bool ExceedsAvailableCredit => Preview != null && Preview.RemainingCreditAfterSale < 0m;
    public bool HasPreviewBlock => !string.IsNullOrWhiteSpace(Preview?.BlockReason) && HasCartItems;
    public string PreviewBlockReason => Preview?.BlockReason ?? string.Empty;

    public bool CanConfirmSale => !IsSubmitting
        && FoundCustomer != null
        && HasCartItems
        && Preview?.CanConfirm == true;

    public CreditSaleFormViewModel(
        ICustomerCreditService customerCreditService,
        ICatalogService catalogService,
        IInventoryService inventoryService,
        string currencyCode = "COP",
        IReadOnlySet<int>? comboProductIds = null)
    {
        _customerCreditService = customerCreditService ?? throw new ArgumentNullException(nameof(customerCreditService));
        ArgumentNullException.ThrowIfNull(catalogService);
        ArgumentNullException.ThrowIfNull(inventoryService);

        CurrencyCode = CurrencyFormatter.NormalizeCurrencyCode(currencyCode);
        _selectedInstallmentCount = InstallmentPickerHelper.RefreshCountOptions(
            InstallmentCountOptions,
            _selectedInstallmentFrequency,
            _selectedInstallmentCount);

        var stockMap = inventoryService
            .GetProductStockSummary()
            .ToDictionary(s => s.ProductId, s => s.TotalStock);

        foreach (var product in catalogService.GetAllProducts().OrderBy(p => p.Name))
        {
            var stock = stockMap.GetValueOrDefault(product.Id, 0);
            var isCombo = comboProductIds?.Contains(product.Id) == true
                || string.Equals(product.Category, "Combos", StringComparison.OrdinalIgnoreCase);
            _allCatalogOptions.Add(new CreditSaleCatalogOption(
                product.Id,
                product.Name,
                product.SKU,
                product.SalePrice,
                stock,
                isCombo,
                CurrencyCode));
        }

        RefreshFilteredCatalog();
    }

    /// <summary>Looks up a customer credit profile by selected CC/PPT document number.</summary>
    [RelayCommand]
    public void LookupCustomer()
    {
        ClearStatus();
        if (!CustomerDocumentId.TryCreate(SelectedDocumentType, DocumentNumberText, out var parsed, out var error))
        {
            FoundCustomer = null;
            ShowNewCustomerForm = false;
            ShowRequestForm = false;
            Preview = null;
            SetErrorStatus(error);
            return;
        }

        var profile = _customerCreditService.LookupCustomerByDocument(parsed.Type, parsed.Number);
        if (profile == null)
        {
            FoundCustomer = null;
            Preview = null;
            ShowRequestForm = false;
            ShowNewCustomerForm = true;
            NotFoundPromptText = $"No existe un cliente registrado con {parsed.CanonicalValue}. Regístrelo para solicitar autorización al propietario.";
            return;
        }

        ShowNewCustomerForm = false;
        ShowRequestForm = false;
        FoundCustomer = profile;
        RefreshPreview();
    }

    /// <summary>Registers a new customer with the currently searched CC/PPT document and opens the authorization request option.</summary>
    [RelayCommand]
    public void RegisterNewCustomer()
    {
        ClearStatus();
        if (!CustomerDocumentId.TryCreate(SelectedDocumentType, DocumentNumberText, out var parsed, out var docError))
        {
            SetErrorStatus(docError);
            return;
        }

        if (string.IsNullOrWhiteSpace(NewCustomerFullName))
        {
            SetErrorStatus("Ingrese el nombre completo del cliente.");
            return;
        }

        try
        {
            var profile = _customerCreditService.RegisterOrUpdateCustomer(new RegisterCustomerRequest(
                NewCustomerFullName,
                parsed.Type,
                parsed.Number,
                NewCustomerPhone));

            NewCustomerFullName = string.Empty;
            NewCustomerPhone = string.Empty;
            ShowNewCustomerForm = false;
            FoundCustomer = profile;
            ShowRequestForm = true;
            RefreshPreview();
            SetSuccessStatus($"Cliente {profile.FullName} ({profile.CanonicalDocument}) registrado. Envíe la solicitud de autorización al propietario.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    /// <summary>Toggles the inline authorization or limit-increase request form for the selected customer.</summary>
    [RelayCommand]
    public void ToggleRequestForm()
    {
        ClearStatus();
        ShowRequestForm = !ShowRequestForm;
    }

    /// <summary>Submits a pending credit authorization or limit-increase request for owner approval.</summary>
    [RelayCommand]
    public void SubmitAuthorizationRequest()
    {
        ClearStatus();
        if (FoundCustomer == null)
            return;

        if (!MonetaryInputParser.TryParsePositive(RequestedLimitText, CurrencyCode, out var requestedLimit))
        {
            SetErrorStatus("Ingrese un cupo solicitado numérico mayor a cero.");
            return;
        }

        try
        {
            var req = _customerCreditService.SubmitAuthorizationRequest(new SubmitCreditAuthorizationRequest(
                FoundCustomer.CustomerId,
                requestedLimit,
                RequestJustification));

            RequestedLimitText = string.Empty;
            RequestJustification = string.Empty;
            ShowRequestForm = false;
            FoundCustomer = _customerCreditService.LookupCustomerByDocument(FoundCustomer.DocumentType, FoundCustomer.DocumentNumber);
            RefreshPreview();
            SetSuccessStatus($"Solicitud {req.FolioCode} enviada al propietario por {req.RequestedLimitFormatted}.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    /// <summary>Adds the selected catalog product or combo to the credit sale cart using real catalog pricing.</summary>
    [RelayCommand]
    public void AddItem()
    {
        ClearStatus();
        if (SelectedCatalogProduct == null)
        {
            SetErrorStatus("Seleccione un producto o combo del catálogo.");
            return;
        }

        if (!int.TryParse(QuantityToAddText?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var qty) || qty <= 0)
        {
            SetErrorStatus("Ingrese una cantidad entera mayor a cero.");
            return;
        }

        var existing = CartItems.FirstOrDefault(i => i.ProductId == SelectedCatalogProduct.ProductId);
        var desiredTotal = (existing?.Quantity ?? 0) + qty;
        if (desiredTotal > SelectedCatalogProduct.AvailableStock)
        {
            SetErrorStatus($"Stock insuficiente para {SelectedCatalogProduct.Name}. Disponible: {SelectedCatalogProduct.AvailableStock}.");
            return;
        }

        if (existing != null)
        {
            existing.Quantity = desiredTotal;
        }
        else
        {
            CartItems.Add(new CreditSaleCartLineItem(
                SelectedCatalogProduct.ProductId,
                SelectedCatalogProduct.Name,
                SelectedCatalogProduct.Sku,
                SelectedCatalogProduct.IsCombo,
                SelectedCatalogProduct.SalePrice,
                SelectedCatalogProduct.AvailableStock,
                qty,
                CurrencyCode));
        }

        QuantityToAddText = "1";
        OnCartChanged();
    }

    /// <summary>Increments a cart item's quantity within available catalog stock.</summary>
    [RelayCommand]
    public void IncrementItem(CreditSaleCartLineItem? item)
    {
        if (item == null)
            return;

        ClearStatus();
        if (item.Quantity + 1 > item.AvailableStock)
        {
            SetErrorStatus($"Stock máximo alcanzado para {item.ProductName} ({item.AvailableStock} u.).");
            return;
        }

        item.Quantity++;
        OnCartChanged();
    }

    /// <summary>Decrements a cart item's quantity or removes it when reaching zero.</summary>
    [RelayCommand]
    public void DecrementItem(CreditSaleCartLineItem? item)
    {
        if (item == null)
            return;

        ClearStatus();
        if (item.Quantity <= 1)
            CartItems.Remove(item);
        else
            item.Quantity--;

        OnCartChanged();
    }

    /// <summary>Removes a product or combo line from the credit sale cart.</summary>
    [RelayCommand]
    public void RemoveItem(CreditSaleCartLineItem? item)
    {
        if (item == null)
            return;

        ClearStatus();
        CartItems.Remove(item);
        OnCartChanged();
    }

    /// <summary>Atomically confirms the catalog-priced authorized credit sale through <see cref="ICustomerCreditService"/>.</summary>
    [RelayCommand]
    public void ConfirmSale()
    {
        ClearStatus();
        if (FoundCustomer == null || CartItems.Count == 0)
        {
            SetErrorStatus("Seleccione un cliente autorizado y al menos un producto del catálogo.");
            return;
        }

        IsSubmitting = true;
        try
        {
            var items = CartItems.Select(i => new CreditSaleItemRequest(i.ProductId, i.Quantity)).ToList();
            CreatedAccount = _customerCreditService.CreateAuthorizedCreditSale(new CreateAuthorizedCreditSaleRequest(
                CustomerId: FoundCustomer.CustomerId,
                Items: items,
                InstallmentCount: SelectedInstallmentCount,
                InstallmentFrequency: SelectedInstallmentFrequency,
                Notes: Notes,
                OperationId: _pendingOperationId));

            RequestClose?.Invoke(true);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException)
        {
            SetErrorStatus(ex.Message);
            FoundCustomer = _customerCreditService.LookupCustomerByDocument(FoundCustomer.DocumentType, FoundCustomer.DocumentNumber);
            RefreshPreview();
        }
        finally
        {
            IsSubmitting = false;
        }
    }

    /// <summary>Closes the modal without saving.</summary>
    [RelayCommand]
    public void Cancel() => RequestClose?.Invoke(false);

    partial void OnProductSearchTextChanged(string value) => RefreshFilteredCatalog();

    partial void OnSelectedInstallmentFrequencyChanged(InstallmentFrequency value)
    {
        SelectedInstallmentCount = InstallmentPickerHelper.RefreshCountOptions(
            InstallmentCountOptions,
            value,
            SelectedInstallmentCount);
        _pendingOperationId = Guid.NewGuid().ToString("N");
        RefreshPreview();
    }

    partial void OnSelectedInstallmentCountChanged(int value)
    {
        _pendingOperationId = Guid.NewGuid().ToString("N");
        RefreshPreview();
    }

    private void OnCartChanged()
    {
        _pendingOperationId = Guid.NewGuid().ToString("N");
        OnPropertyChanged(nameof(HasCartItems));
        OnPropertyChanged(nameof(HasNoCartItems));
        RefreshPreview();
    }

    private void RefreshFilteredCatalog()
    {
        var query = ProductSearchText?.Trim() ?? string.Empty;
        AvailableCatalogProducts.Clear();
        foreach (var opt in _allCatalogOptions)
        {
            if (opt.AvailableStock <= 0)
                continue;

            if (string.IsNullOrEmpty(query)
                || opt.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                || opt.Sku.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                AvailableCatalogProducts.Add(opt);
            }
        }

        if (SelectedCatalogProduct == null || !AvailableCatalogProducts.Contains(SelectedCatalogProduct))
            SelectedCatalogProduct = AvailableCatalogProducts.FirstOrDefault();
    }

    private void RefreshPreview()
    {
        if (FoundCustomer == null)
        {
            Preview = null;
            return;
        }

        try
        {
            var items = CartItems.Select(i => new CreditSaleItemRequest(i.ProductId, i.Quantity)).ToList();
            Preview = _customerCreditService.PreviewAuthorizedCreditSale(new CreditSalePreviewRequest(
                FoundCustomer.CustomerId,
                items,
                SelectedInstallmentCount,
                SelectedInstallmentFrequency));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            Preview = null;
            SetErrorStatus(ex.Message);
        }
    }

    private void ClearStatus()
    {
        StatusMessage = string.Empty;
        IsErrorMessage = false;
    }

    private void SetErrorStatus(string message)
    {
        StatusMessage = message;
        IsErrorMessage = true;
    }

    private void SetSuccessStatus(string message)
    {
        StatusMessage = message;
        IsErrorMessage = false;
    }
}
