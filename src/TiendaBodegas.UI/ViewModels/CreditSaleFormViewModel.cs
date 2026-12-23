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
/// Read-only catalog product or pre-assembled combo option searchable by name, SKU, or 1D barcode (EAN-13).
/// </summary>
public sealed record CreditSaleCatalogOption(
    int ProductId,
    string Name,
    string Sku,
    string InternalEan13,
    decimal SalePrice,
    int AvailableStock,
    bool IsCombo,
    string CurrencyCode)
{
    public string PriceFormatted => CurrencyFormatter.Format(SalePrice, CurrencyCode);
    public string KindLabel => IsCombo ? "Combo" : "Producto";
    public string StockLabel => $"Stock: {AvailableStock}";
    public string DisplayLabel => IsCombo
        ? $"[Combo] {Name} ({Sku}) · {PriceFormatted} · {StockLabel}"
        : $"{Name} ({Sku}) · {PriceFormatted} · {StockLabel}";
}

/// <summary>
/// Read-only cart line item priced strictly from the real catalog (never editable by the employee).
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
/// Compact commercial modal ViewModel for authorized multi-product and combo store credit sales.
/// Consumes all financial figures, schedules, and eligibility blocks exclusively from <see cref="ICustomerCreditService"/>.
/// </summary>
public partial class CreditSaleFormViewModel : ObservableObject
{
    private readonly ICustomerCreditService _customerCreditService;
    private readonly List<CreditSaleCatalogOption> _allCatalogOptions = new();
    private readonly bool _isOwner;
    private string _pendingOperationId = Guid.NewGuid().ToString("N");
    private CustomerDocumentType? _queriedDocumentType;
    private string? _queriedDocumentDigits;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DocumentMaxLength))]
    [NotifyPropertyChangedFor(nameof(DocumentPlaceholder))]
    private CustomerDocumentType _selectedDocumentType = CustomerDocumentType.Cc;

    [ObservableProperty]
    private string _documentNumberText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDocumentError))]
    private string _documentError = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDocumentStaleNotice))]
    private string _documentStaleNotice = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFoundCustomer))]
    [NotifyPropertyChangedFor(nameof(CustomerStatusTone))]
    [NotifyPropertyChangedFor(nameof(CanRequestAuthorization))]
    [NotifyPropertyChangedFor(nameof(RequestActionButtonLabel))]
    [NotifyPropertyChangedFor(nameof(ShowCustomerBlockNotice))]
    [NotifyPropertyChangedFor(nameof(CustomerBlockNoticeText))]
    [NotifyPropertyChangedFor(nameof(CanAddItems))]
    [NotifyPropertyChangedFor(nameof(ShowCatalogSuggestions))]
    [NotifyPropertyChangedFor(nameof(CurrentAvailableCreditFormatted))]
    [NotifyPropertyChangedFor(nameof(RemainingAfterSaleFormatted))]
    [NotifyPropertyChangedFor(nameof(RemainingLimitTone))]
    [NotifyPropertyChangedFor(nameof(EffectiveBlockReason))]
    [NotifyPropertyChangedFor(nameof(HasEffectiveBlock))]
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
    [NotifyPropertyChangedFor(nameof(ShowCatalogSuggestions))]
    [NotifyPropertyChangedFor(nameof(ShowEmptyCatalogSearch))]
    private string _productSearchText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCatalogSuggestions))]
    [NotifyPropertyChangedFor(nameof(BrowseCatalogButtonLabel))]
    private bool _isCatalogBrowseOpen;

    [ObservableProperty]
    private CreditSaleCatalogOption? _selectedCatalogProduct;

    [ObservableProperty]
    private string _quantityToAddText = "1";

    [ObservableProperty]
    private InstallmentFrequency _selectedInstallmentFrequency = InstallmentFrequency.Monthly;

    [ObservableProperty]
    private int _selectedInstallmentCount = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToggleScheduleButtonText))]
    private bool _showInstallmentSchedule;

    [ObservableProperty]
    private string _notes = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SubtotalFormatted))]
    [NotifyPropertyChangedFor(nameof(FinancingLabel))]
    [NotifyPropertyChangedFor(nameof(FinancingRateDetailText))]
    [NotifyPropertyChangedFor(nameof(FinancingAmountFormatted))]
    [NotifyPropertyChangedFor(nameof(TotalFinancedFormatted))]
    [NotifyPropertyChangedFor(nameof(HasPositiveTotalFinanced))]
    [NotifyPropertyChangedFor(nameof(EstimatedInstallmentFormatted))]
    [NotifyPropertyChangedFor(nameof(FirstDueDateLabel))]
    [NotifyPropertyChangedFor(nameof(FinalDueDateLabel))]
    [NotifyPropertyChangedFor(nameof(InstallmentSummaryText))]
    [NotifyPropertyChangedFor(nameof(InstallmentSchedule))]
    [NotifyPropertyChangedFor(nameof(HasInstallmentSchedule))]
    [NotifyPropertyChangedFor(nameof(ToggleScheduleButtonText))]
    [NotifyPropertyChangedFor(nameof(RemainingAfterSaleFormatted))]
    [NotifyPropertyChangedFor(nameof(ExceedsAvailableCredit))]
    [NotifyPropertyChangedFor(nameof(RemainingLimitTone))]
    [NotifyPropertyChangedFor(nameof(HasPreviewBlock))]
    [NotifyPropertyChangedFor(nameof(PreviewBlockReason))]
    [NotifyPropertyChangedFor(nameof(EffectiveBlockReason))]
    [NotifyPropertyChangedFor(nameof(HasEffectiveBlock))]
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

    /// <summary>Raised after adding a product so keyboard focus returns smoothly to the product/barcode search box.</summary>
    public event Action? RequestProductSearchFocus;

    public string Title => "Nueva venta a crédito";
    public string Subtitle => "Valide al cliente por documento, agregue productos o combos del catálogo y revise las condiciones antes de confirmar.";

    public IReadOnlyList<CustomerDocumentTypeOption> DocumentTypes { get; } =
        CustomerDocumentPickerHelper.CreateOptions();

    public IReadOnlyList<InstallmentFrequencyOption> InstallmentFrequencies { get; } =
        InstallmentPickerHelper.CreateFrequencyOptions();

    public ObservableCollection<InstallmentCountOption> InstallmentCountOptions { get; } = new();
    public ObservableCollection<CreditSaleCatalogOption> AvailableCatalogProducts { get; } = new();
    public ObservableCollection<CreditSaleCartLineItem> CartItems { get; } = new();

    public int DocumentMaxLength => CustomerDocumentId.GetMaxDigits(SelectedDocumentType);
    public string DocumentPlaceholder => CustomerDocumentPickerHelper.GetPlaceholder(SelectedDocumentType);
    public bool HasDocumentError => !string.IsNullOrWhiteSpace(DocumentError);
    public bool HasDocumentStaleNotice => !string.IsNullOrWhiteSpace(DocumentStaleNotice);

    public bool HasFoundCustomer => FoundCustomer != null;
    public bool HasCartItems => CartItems.Count > 0;
    public bool HasNoCartItems => CartItems.Count == 0;
    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(StatusMessage);
    public bool CanAddItems => FoundCustomer?.CanPurchaseOnCredit == true;
    public bool CanRequestAuthorization => !_isOwner && FoundCustomer != null && !FoundCustomer.HasPendingRequest && !FoundCustomer.IsDelinquent;

    public bool ShowCatalogSuggestions => CanAddItems
        && (!string.IsNullOrWhiteSpace(ProductSearchText) || IsCatalogBrowseOpen)
        && AvailableCatalogProducts.Count > 0;

    public bool ShowEmptyCatalogSearch => CanAddItems
        && !string.IsNullOrWhiteSpace(ProductSearchText)
        && AvailableCatalogProducts.Count == 0;

    public string BrowseCatalogButtonLabel => IsCatalogBrowseOpen ? "Ocultar catálogo" : "Ver catálogo";

    public string RequestActionButtonLabel => FoundCustomer?.HasActiveLine == true
        ? "Solicitar aumento de cupo"
        : "Solicitar autorización";

    public string CustomerStatusTone => FoundCustomer?.LineStatusTone ?? "Neutral";

    public bool ShowCustomerBlockNotice => !string.IsNullOrEmpty(CustomerBlockNoticeText);

    public string CustomerBlockNoticeText
    {
        get
        {
            if (FoundCustomer == null)
                return string.Empty;

            if (FoundCustomer.IsDelinquent)
                return $"Cliente bloqueado por mora ({FoundCustomer.OverdueAccountsCount} crédito(s) vencido(s)). Debe regularizar los saldos vencidos antes de realizar nuevas ventas a crédito.";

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
                return "El cliente aún no tiene línea de crédito autorizada por el propietario.";

            if (FoundCustomer.AvailableCredit <= 0m)
                return "El cliente no dispone de cupo libre en este momento. Registre abonos o solicite un aumento de cupo.";

            return string.Empty;
        }
    }

    public bool ShowMinimumCommercialNotice => Preview?.HasMinimumSubtotalRequired == true;

    public string MinimumCommercialNoticeText => ShowMinimumCommercialNotice && Preview?.MinimumSubtotalRequired is decimal minSubtotal
        ? $"Mínimo comercial vigente: {CurrencyFormatter.Format(minSubtotal, CurrencyCode)} sobre subtotal."
        : string.Empty;

    public string SubtotalFormatted => Preview?.SubtotalFormatted ?? CurrencyFormatter.Format(0m, CurrencyCode);

    public string FinancingLabel => Preview != null && Preview.AppliedFinancingPercent > 0m
        ? $"Financiación ({Preview.AppliedFinancingPercent:0.##}%)"
        : "Financiación (0%)";

    public string FinancingRateDetailText => Preview != null && Preview.MonthlyRatePercent > 0m
        ? $"Tasa vigente: {Preview.MonthlyRatePercent:0.##}% mensual · {Preview.EquivalentAnnualRatePercent:0.##}% E.A."
        : "Tasa vigente: 0% (configurada por propietario)";

    public string FinancingAmountFormatted => Preview?.FinancingAmountFormatted ?? CurrencyFormatter.Format(0m, CurrencyCode);
    public string TotalFinancedFormatted => Preview?.TotalFinancedFormatted ?? CurrencyFormatter.Format(0m, CurrencyCode);
    public bool HasPositiveTotalFinanced => Preview != null && Preview.TotalFinanced > 0m;

    public string EstimatedInstallmentFormatted => Preview?.EstimatedInstallmentFormatted ?? CurrencyFormatter.Format(0m, CurrencyCode);
    public string FirstDueDateLabel => Preview?.FirstDueDateLabel ?? "-";
    public string FinalDueDateLabel => Preview?.FinalDueDateLabel ?? "-";

    public IReadOnlyList<CreditSaleInstallmentDto> InstallmentSchedule =>
        Preview?.InstallmentSchedule ?? Array.Empty<CreditSaleInstallmentDto>();

    public bool HasInstallmentSchedule => InstallmentSchedule.Count > 0 && HasPositiveTotalFinanced;

    public string ToggleScheduleButtonText => ShowInstallmentSchedule
        ? "Ocultar calendario"
        : $"Ver calendario ({SelectedInstallmentCount})";

    public string InstallmentSummaryText => Preview != null && Preview.TotalFinanced > 0m
        ? $"{InstallmentScheduleCatalog.FormatPlan(Preview.InstallmentCount, Preview.InstallmentFrequency)} de {Preview.EstimatedInstallmentFormatted}"
        : "Agregue productos para proyectar cuotas";

    public string CurrentAvailableCreditFormatted => FoundCustomer != null
        ? FoundCustomer.AvailableCreditFormatted
        : CurrencyFormatter.Format(0m, CurrencyCode);

    public string RemainingAfterSaleFormatted => Preview != null
        ? Preview.RemainingCreditSignedFormatted
        : CurrentAvailableCreditFormatted;

    public bool ExceedsAvailableCredit => Preview != null && Preview.RemainingCreditAfterSale < 0m;

    public string RemainingLimitTone
    {
        get
        {
            if (FoundCustomer == null || !FoundCustomer.CanPurchaseOnCredit)
                return "Neutral";

            if (Preview != null && Preview.RemainingCreditAfterSale < 0m)
                return "Danger";

            if (Preview != null && Preview.CanConfirm && Preview.RemainingCreditAfterSale >= 0m)
                return "Success";

            return "Neutral";
        }
    }

    public bool HasPreviewBlock => !string.IsNullOrWhiteSpace(Preview?.BlockReason) && HasCartItems;
    public string PreviewBlockReason => Preview?.BlockReason ?? string.Empty;

    public string EffectiveBlockReason
    {
        get
        {
            if (HasPreviewBlock)
                return PreviewBlockReason;

            if (FoundCustomer != null && !FoundCustomer.CanPurchaseOnCredit)
                return CustomerBlockNoticeText;

            return string.Empty;
        }
    }

    public bool HasEffectiveBlock => !string.IsNullOrWhiteSpace(EffectiveBlockReason);

    public bool CanConfirmSale => !IsSubmitting
        && FoundCustomer != null
        && HasCartItems
        && Preview?.CanConfirm == true;

    public CreditSaleFormViewModel(
        ICustomerCreditService customerCreditService,
        ICatalogService catalogService,
        IInventoryService inventoryService,
        string currencyCode = "COP",
        IReadOnlySet<int>? comboProductIds = null,
        bool isOwner = false)
    {
        _customerCreditService = customerCreditService ?? throw new ArgumentNullException(nameof(customerCreditService));
        ArgumentNullException.ThrowIfNull(catalogService);
        ArgumentNullException.ThrowIfNull(inventoryService);

        _isOwner = isOwner;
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
            var internalEan13 = BarcodeValueHelper.DeriveInternalEan13(product.Id, product.SKU);
            _allCatalogOptions.Add(new CreditSaleCatalogOption(
                product.Id,
                product.Name,
                product.SKU,
                internalEan13,
                product.SalePrice,
                stock,
                isCombo,
                CurrencyCode));
        }

        // Never auto-select the first catalog product on load.
        RefreshFilteredCatalog();
    }

    /// <summary>Looks up a customer credit profile by selected CC/PPT document number.</summary>
    [RelayCommand]
    public void LookupCustomer()
    {
        ClearStatus();
        DocumentError = string.Empty;
        DocumentStaleNotice = string.Empty;

        if (!CustomerDocumentId.TryCreate(SelectedDocumentType, DocumentNumberText, out var parsed, out var error))
        {
            FoundCustomer = null;
            ShowNewCustomerForm = false;
            ShowRequestForm = false;
            Preview = null;
            _queriedDocumentType = null;
            _queriedDocumentDigits = null;
            DocumentError = error;
            return;
        }

        _queriedDocumentType = parsed.Type;
        _queriedDocumentDigits = parsed.Number;

        var profile = _customerCreditService.LookupCustomerByDocument(parsed.Type, parsed.Number);
        if (profile == null)
        {
            FoundCustomer = null;
            Preview = null;
            ShowRequestForm = false;
            ShowNewCustomerForm = true;
            NotFoundPromptText = $"No existe un cliente registrado con {parsed.CanonicalValue}. Puede registrarlo ahora para gestionar su solicitud.";
            return;
        }

        ShowNewCustomerForm = false;
        ShowRequestForm = false;
        FoundCustomer = profile;
        RefreshPreview();
    }

    /// <summary>Registers a new customer with the currently searched CC/PPT document without auto-granting credit.</summary>
    [RelayCommand]
    public void RegisterNewCustomer()
    {
        ClearStatus();
        if (!CustomerDocumentId.TryCreate(SelectedDocumentType, DocumentNumberText, out var parsed, out var docError))
        {
            DocumentError = docError;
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
                NewCustomerFullName.Trim(),
                parsed.Type,
                parsed.Number,
                NewCustomerPhone?.Trim() ?? string.Empty));

            _queriedDocumentType = parsed.Type;
            _queriedDocumentDigits = parsed.Number;
            NewCustomerFullName = string.Empty;
            NewCustomerPhone = string.Empty;
            ShowNewCustomerForm = false;
            FoundCustomer = profile;
            ShowRequestForm = !_isOwner;
            RefreshPreview();
            SetSuccessStatus($"Cliente {profile.FullName} ({profile.CanonicalDocument}) registrado sin línea de crédito activa.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    /// <summary>Toggles the inline authorization or limit-increase request form for non-owner sessions.</summary>
    [RelayCommand]
    public void ToggleRequestForm()
    {
        ClearStatus();
        if (!CanRequestAuthorization)
            return;

        ShowRequestForm = !ShowRequestForm;
    }

    /// <summary>Submits a pending credit authorization or limit-increase request for owner approval.</summary>
    [RelayCommand]
    public void SubmitAuthorizationRequest()
    {
        ClearStatus();
        if (FoundCustomer == null || _isOwner)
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

    /// <summary>Toggles browsing the available catalog products and combos without pre-selecting any item.</summary>
    [RelayCommand]
    public void ToggleCatalogBrowse()
    {
        if (!CanAddItems)
            return;

        IsCatalogBrowseOpen = !IsCatalogBrowseOpen;
    }

    /// <summary>Toggles the compact installment payment calendar panel.</summary>
    [RelayCommand]
    public void ToggleInstallmentSchedule()
    {
        if (!HasInstallmentSchedule)
            return;

        ShowInstallmentSchedule = !ShowInstallmentSchedule;
    }

    /// <summary>
    /// Handles Enter key submission in the product/SKU/barcode search input:
    /// adds immediately on exact SKU/EAN-13 match or single unambiguous match.
    /// </summary>
    [RelayCommand]
    public void SubmitProductSearch()
    {
        ClearStatus();
        if (!CanAddItems)
            return;

        if (SelectedCatalogProduct != null)
        {
            AddCatalogOption(SelectedCatalogProduct);
            return;
        }

        var query = ProductSearchText?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(query))
        {
            IsCatalogBrowseOpen = true;
            return;
        }

        var exact = FindExactBarcodeOrSkuMatch(query);
        if (exact != null)
        {
            AddCatalogOption(exact);
            return;
        }

        if (AvailableCatalogProducts.Count == 1)
        {
            AddCatalogOption(AvailableCatalogProducts[0]);
            return;
        }

        if (AvailableCatalogProducts.Count > 1)
        {
            IsCatalogBrowseOpen = true;
            SetErrorStatus($"Hay {AvailableCatalogProducts.Count} coincidencias. Seleccione el producto o combo deseado de la lista.");
            return;
        }

        SetErrorStatus($"No se encontró ningún producto o combo con stock para «{query}».");
    }

    /// <summary>Adds the explicitly selected catalog product or combo to the credit sale cart.</summary>
    [RelayCommand]
    public void AddItem()
    {
        if (SelectedCatalogProduct != null)
            AddCatalogOption(SelectedCatalogProduct);
        else
            SubmitProductSearch();
    }

    /// <summary>Selects and immediately adds a clicked suggestion row from the search results list.</summary>
    [RelayCommand]
    public void SelectAndAddCatalogOption(CreditSaleCatalogOption? option)
    {
        if (option == null)
            return;

        AddCatalogOption(option);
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
            SetErrorStatus("Consulte un cliente autorizado y agregue al menos un producto del catálogo.");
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
            // Keep cart items and notes intact so the employee can correct and retry safely.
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

    partial void OnSelectedDocumentTypeChanged(CustomerDocumentType value)
    {
        DocumentError = string.Empty;
        InvalidateCustomerIfDocumentChanged();
    }

    partial void OnDocumentNumberTextChanged(string value)
    {
        DocumentError = string.Empty;
        InvalidateCustomerIfDocumentChanged();
    }

    partial void OnProductSearchTextChanged(string value)
    {
        SelectedCatalogProduct = null;
        RefreshFilteredCatalog();
    }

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
        OnPropertyChanged(nameof(ToggleScheduleButtonText));
        RefreshPreview();
    }

    private void InvalidateCustomerIfDocumentChanged()
    {
        if (FoundCustomer == null && !ShowNewCustomerForm)
            return;

        var normalizedDigits = new string((DocumentNumberText ?? string.Empty).Where(char.IsDigit).ToArray());
        var unchanged = _queriedDocumentType == SelectedDocumentType
            && string.Equals(_queriedDocumentDigits, normalizedDigits, StringComparison.Ordinal);
        if (unchanged)
            return;

        FoundCustomer = null;
        Preview = null;
        ShowNewCustomerForm = false;
        ShowRequestForm = false;
        ShowInstallmentSchedule = false;
        IsCatalogBrowseOpen = false;
        _pendingOperationId = Guid.NewGuid().ToString("N");
        DocumentStaleNotice = "El documento cambió. Presione Enter o «Consultar» para validar el cliente.";
    }

    private void AddCatalogOption(CreditSaleCatalogOption option)
    {
        ClearStatus();
        if (!CanAddItems)
        {
            SetErrorStatus("El cliente debe tener una línea de crédito activa y habilitada para agregar productos.");
            return;
        }

        if (!int.TryParse(QuantityToAddText?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var qty) || qty <= 0)
        {
            SetErrorStatus("Ingrese una cantidad entera mayor a cero.");
            return;
        }

        var existing = CartItems.FirstOrDefault(i => i.ProductId == option.ProductId);
        var desiredTotal = (existing?.Quantity ?? 0) + qty;
        if (desiredTotal > option.AvailableStock)
        {
            SetErrorStatus($"Stock insuficiente para {option.Name}. Disponible: {option.AvailableStock}.");
            return;
        }

        if (existing != null)
        {
            existing.Quantity = desiredTotal;
        }
        else
        {
            CartItems.Add(new CreditSaleCartLineItem(
                option.ProductId,
                option.Name,
                option.Sku,
                option.IsCombo,
                option.SalePrice,
                option.AvailableStock,
                qty,
                CurrencyCode));
        }

        QuantityToAddText = "1";
        SelectedCatalogProduct = null;
        ProductSearchText = string.Empty;
        IsCatalogBrowseOpen = false;
        OnCartChanged();
        RequestProductSearchFocus?.Invoke();
    }

    private CreditSaleCatalogOption? FindExactBarcodeOrSkuMatch(string rawQuery)
    {
        var query = rawQuery.Trim();
        var compact = query.Replace("-", string.Empty).Replace(" ", string.Empty);

        // 1. Exact SKU match (in stock).
        var bySku = _allCatalogOptions.FirstOrDefault(o =>
            o.AvailableStock > 0
            && string.Equals(o.Sku, query, StringComparison.OrdinalIgnoreCase));
        if (bySku != null)
            return bySku;

        // 2. Commercial or internal StockFlow EAN-13 barcode match (12 or 13 digits).
        if (compact.Length is 12 or 13 && compact.All(char.IsAsciiDigit)
            && BarcodeValueHelper.TryNormalizeEan13(compact, out var normalizedEan13, out _))
        {
            return _allCatalogOptions.FirstOrDefault(o =>
                o.AvailableStock > 0
                && (string.Equals(o.Sku, normalizedEan13, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(o.InternalEan13, normalizedEan13, StringComparison.Ordinal)));
        }

        return null;
    }

    private void OnCartChanged()
    {
        _pendingOperationId = Guid.NewGuid().ToString("N");
        OnPropertyChanged(nameof(HasCartItems));
        OnPropertyChanged(nameof(HasNoCartItems));
        if (CartItems.Count == 0)
            ShowInstallmentSchedule = false;
        RefreshPreview();
    }

    private void RefreshFilteredCatalog()
    {
        var query = ProductSearchText?.Trim() ?? string.Empty;
        var compact = query.Replace("-", string.Empty).Replace(" ", string.Empty);
        string? normalizedEan = null;
        if (compact.Length is 12 or 13 && compact.All(char.IsAsciiDigit)
            && BarcodeValueHelper.TryNormalizeEan13(compact, out var parsedEan, out _))
        {
            normalizedEan = parsedEan;
        }

        AvailableCatalogProducts.Clear();
        foreach (var opt in _allCatalogOptions)
        {
            if (opt.AvailableStock <= 0)
                continue;

            var matches = string.IsNullOrEmpty(query)
                || opt.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                || opt.Sku.Contains(query, StringComparison.OrdinalIgnoreCase)
                || opt.InternalEan13.Contains(compact, StringComparison.Ordinal)
                || (normalizedEan != null && string.Equals(opt.InternalEan13, normalizedEan, StringComparison.Ordinal));

            if (matches)
                AvailableCatalogProducts.Add(opt);
        }

        if (SelectedCatalogProduct != null && !AvailableCatalogProducts.Contains(SelectedCatalogProduct))
            SelectedCatalogProduct = null;

        OnPropertyChanged(nameof(ShowCatalogSuggestions));
        OnPropertyChanged(nameof(ShowEmptyCatalogSearch));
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
