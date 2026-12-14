using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.UI.ViewModels;

/// <summary>
/// Lightweight catalog product option shown inside the manual credit concept typeahead dropdown.
/// </summary>
public sealed record ManualStoreCreditProductSuggestion(
    int ProductId,
    string Sku,
    string Name,
    string CompactName,
    decimal SalePrice,
    string FormattedPrice,
    int? AvailableStock = null)
{
    public string MetaLabel => AvailableStock.HasValue
        ? (AvailableStock.Value > 0 ? $"{Sku} · Stock: {AvailableStock.Value}" : $"{Sku} · Agotado")
        : Sku;
}

/// <summary>
/// Modal form ViewModel for registering a standalone manual store credit account
/// with field-level validation and reactive installment schedule preview.
/// </summary>
public partial class ManualStoreCreditFormViewModel : ValidatableViewModel
{
    private readonly IStoreCreditService _storeCreditService;
    private readonly string _currencyCode;
    private readonly IReadOnlyList<ManualStoreCreditProductSuggestion> _allProducts;
    private readonly Dictionary<string, int> _pickedProductIdsByLabel = new(StringComparer.OrdinalIgnoreCase);
    private bool _isApplyingSuggestion;
    private bool _isBrowsingCatalog;
    private bool _isUpdatingAmountFromProducts;
    private bool _isAmountManuallyOverridden;

    [ObservableProperty]
    private string _customerName = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DocumentMaxLength))]
    [NotifyPropertyChangedFor(nameof(DocumentPlaceholder))]
    private CustomerDocumentType _selectedDocumentType = CustomerDocumentType.Cc;

    [ObservableProperty]
    private string _customerDocument = string.Empty;

    [ObservableProperty]
    private string _customerPhone = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InstallmentPreviewText))]
    private string _amountText = string.Empty;

    [ObservableProperty]
    private string _productSummary = string.Empty;

    [ObservableProperty]
    private bool _isProductDropdownOpen;

    [ObservableProperty]
    private ManualStoreCreditProductSuggestion? _selectedProductSuggestion;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InstallmentPreviewText))]
    private InstallmentFrequency _selectedFrequency = InstallmentFrequency.Monthly;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InstallmentPreviewText))]
    private int _selectedInstallmentCount = 1;

    [ObservableProperty]
    private string _notes = string.Empty;

    [ObservableProperty]
    private string _customerNameError = string.Empty;

    [ObservableProperty]
    private string _customerDocumentError = string.Empty;

    [ObservableProperty]
    private string _amountError = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGeneralError))]
    private string _generalError = string.Empty;

    /// <summary>Raised when the modal requests closure with true (saved) or false (cancelled).</summary>
    public event Action<bool>? RequestClose;

    /// <summary>Raised when validation fails so the window can animate feedback.</summary>
    public event Action? ValidationFailed;

    /// <summary>Raised when the installment schedule frequency or count changes.</summary>
    public event Action? PlanChanged;

    /// <summary>Gets the newly created credit account when submission succeeds.</summary>
    public StoreCreditAccountDto? CreatedAccount { get; private set; }

    public string Title => "Registrar Crédito Propio Manual";

    public string Subtitle => "Abre una cuenta por cobrar con plan de cuotas y seguimiento en cartera";

    public IReadOnlyList<CustomerDocumentTypeOption> DocumentTypes { get; } =
        CustomerDocumentPickerHelper.CreateOptions();

    public IReadOnlyList<InstallmentFrequencyOption> InstallmentFrequencies { get; } =
        InstallmentPickerHelper.CreateFrequencyOptions();

    public ObservableCollection<InstallmentCountOption> InstallmentCountOptions { get; } = new();

    public ObservableCollection<ManualStoreCreditProductSuggestion> FilteredProductSuggestions { get; } = new();

    public bool HasCatalogProducts => _allProducts.Count > 0;

    public int DocumentMaxLength => CustomerDocumentId.GetMaxDigits(SelectedDocumentType);

    public string DocumentPlaceholder => CustomerDocumentPickerHelper.GetPlaceholder(SelectedDocumentType);

    public string AmountPlaceholder => string.Equals(_currencyCode, "COP", StringComparison.OrdinalIgnoreCase)
        ? "Mín. 300.000"
        : "Ej. 300.000";

    public bool HasGeneralError => !string.IsNullOrWhiteSpace(GeneralError);

    public string InstallmentPreviewText
    {
        get
        {
            var amount = MonetaryInputParser.TryParsePositive(AmountText, _currencyCode, out var parsed)
                ? parsed
                : 0m;
            return InstallmentPickerHelper.BuildPreviewText(
                amount,
                SelectedInstallmentCount,
                SelectedFrequency,
                _currencyCode);
        }
    }

    public ManualStoreCreditFormViewModel(
        IStoreCreditService storeCreditService,
        string? currencyCode = null,
        IEnumerable<Product>? catalogProducts = null,
        IReadOnlyDictionary<int, int>? stockByProductId = null)
    {
        _storeCreditService = storeCreditService;
        _currencyCode = CurrencyFormatter.NormalizeCurrencyCode(currencyCode);
        _allProducts = BuildSuggestions(catalogProducts, _currencyCode, stockByProductId);
        SelectedInstallmentCount = InstallmentPickerHelper.RefreshCountOptions(
            InstallmentCountOptions,
            SelectedFrequency,
            SelectedInstallmentCount);
    }

    partial void OnCustomerNameChanged(string value)
    {
        if (!string.IsNullOrEmpty(CustomerNameError))
            ValidateCustomerName();
    }

    partial void OnCustomerDocumentChanged(string value)
    {
        if (!string.IsNullOrEmpty(CustomerDocumentError))
            ValidateCustomerDocument();
    }

    partial void OnSelectedDocumentTypeChanged(CustomerDocumentType value)
    {
        if (!string.IsNullOrEmpty(CustomerDocumentError))
            ValidateCustomerDocument();
    }

    partial void OnAmountTextChanged(string value)
    {
        if (!_isUpdatingAmountFromProducts)
            _isAmountManuallyOverridden = !string.IsNullOrWhiteSpace(value);

        if (!string.IsNullOrEmpty(AmountError))
            ValidateAmount();
    }

    partial void OnProductSummaryChanged(string value)
    {
        if (_isApplyingSuggestion || _allProducts.Count == 0)
            return;

        SyncAmountFromCatalogSummary(value);

        _isBrowsingCatalog = false;
        var token = ExtractActiveQueryToken(value);
        if (string.IsNullOrWhiteSpace(token))
        {
            FilteredProductSuggestions.Clear();
            SelectedProductSuggestion = null;
            IsProductDropdownOpen = false;
            return;
        }

        RefreshSuggestions(token);
        IsProductDropdownOpen = FilteredProductSuggestions.Count > 0;
        SelectedProductSuggestion = FilteredProductSuggestions.FirstOrDefault();
    }

    /// <summary>Toggles the catalog product suggestion dropdown for browsing and picking one or more products without restricting free text.</summary>
    [RelayCommand]
    public void ToggleProductDropdown()
    {
        if (_allProducts.Count == 0)
            return;

        if (IsProductDropdownOpen)
        {
            IsProductDropdownOpen = false;
            _isBrowsingCatalog = false;
            return;
        }

        _isBrowsingCatalog = true;
        RefreshSuggestions(string.Empty);
        SelectedProductSuggestion = null;
        IsProductDropdownOpen = FilteredProductSuggestions.Count > 0;
    }

    /// <summary>Adds or completes the active concept segment with the chosen catalog product and adds its sale price to the credit amount.</summary>
    public void SelectProductSuggestion(ManualStoreCreditProductSuggestion? suggestion)
    {
        if (suggestion == null)
            return;

        var isReplacingPartialToken = !_isBrowsingCatalog && !ShouldAppendToExistingConcept(ProductSummary);

        if (suggestion.AvailableStock.HasValue)
        {
            var currentQty = GetRequestedQuantityForProduct(suggestion.ProductId, excludeTrailingToken: isReplacingPartialToken);
            if (currentQty + 1 > suggestion.AvailableStock.Value)
            {
                GeneralError = suggestion.AvailableStock.Value <= 0
                    ? $"\"{suggestion.Name}\" está agotado (stock: 0)."
                    : $"Stock insuficiente para \"{suggestion.Name}\". Disponible: {suggestion.AvailableStock.Value}.";
                ValidationFailed?.Invoke();
                return;
            }
        }

        GeneralError = string.Empty;
        _pickedProductIdsByLabel[suggestion.CompactName] = suggestion.ProductId;

        _isApplyingSuggestion = true;
        try
        {
            ProductSummary = UpsertCompactProductSegment(ProductSummary, suggestion.CompactName, isReplacingPartialToken);

            if (!_isAmountManuallyOverridden
                && TryCalculateCatalogTotal(ProductSummary, out var catalogTotal)
                && catalogTotal > 0m)
            {
                SetAmountFromCatalog(MonetaryInputParser.FormatEditableAmount(catalogTotal, _currencyCode));
            }
            else if (suggestion.SalePrice > 0m)
            {
                var currentAmount = MonetaryInputParser.TryParsePositive(AmountText, _currencyCode, out var parsed)
                    ? parsed
                    : 0m;
                SetAmountFromCatalog(MonetaryInputParser.FormatEditableAmount(currentAmount + suggestion.SalePrice, _currencyCode));
            }

            if (_isBrowsingCatalog)
            {
                SelectedProductSuggestion = null;
            }
            else
            {
                IsProductDropdownOpen = false;
                SelectedProductSuggestion = null;
            }
        }
        finally
        {
            _isApplyingSuggestion = false;
        }
    }

    public void MoveProductSuggestionSelection(int delta)
    {
        if (FilteredProductSuggestions.Count == 0)
            return;

        var currentIndex = SelectedProductSuggestion == null
            ? -1
            : FilteredProductSuggestions.IndexOf(SelectedProductSuggestion);
        var nextIndex = currentIndex < 0
            ? (delta >= 0 ? 0 : FilteredProductSuggestions.Count - 1)
            : (currentIndex + delta + FilteredProductSuggestions.Count) % FilteredProductSuggestions.Count;
        SelectedProductSuggestion = FilteredProductSuggestions[nextIndex];
    }

    private void SyncAmountFromCatalogSummary(string? summary)
    {
        if (_isAmountManuallyOverridden)
            return;

        if (TryCalculateCatalogTotal(summary, out var catalogTotal) && catalogTotal > 0m)
        {
            SetAmountFromCatalog(MonetaryInputParser.FormatEditableAmount(catalogTotal, _currencyCode));
        }
        else if (string.IsNullOrWhiteSpace(summary))
        {
            SetAmountFromCatalog(string.Empty);
        }
    }

    private bool TryCalculateCatalogTotal(string? summary, out decimal total)
    {
        total = 0m;
        if (_allProducts.Count == 0 || string.IsNullOrWhiteSpace(summary))
            return false;

        var matchedAny = false;
        foreach (var segment in SplitConceptSegments(summary))
        {
            var (label, qty, isValidQty) = ParseCountedSegmentStrict(segment);
            if (!isValidQty || qty <= 0)
                continue;

            var matched = ResolveSuggestionByLabel(label);
            if (matched == null)
                continue;

            matchedAny = true;
            if (matched.SalePrice <= 0m)
                continue;

            try
            {
                total = checked(total + (matched.SalePrice * qty));
            }
            catch (OverflowException)
            {
                total = 0m;
                return false;
            }
        }

        return matchedAny;
    }

    private void SetAmountFromCatalog(string formattedAmount)
    {
        _isUpdatingAmountFromProducts = true;
        try
        {
            AmountText = formattedAmount;
        }
        finally
        {
            _isUpdatingAmountFromProducts = false;
        }
    }

    private void RefreshSuggestions(string queryToken)
    {
        var compareInfo = CultureInfo.InvariantCulture.CompareInfo;
        IEnumerable<ManualStoreCreditProductSuggestion> matches = string.IsNullOrWhiteSpace(queryToken)
            ? _allProducts
            : _allProducts.Where(p =>
                compareInfo.IndexOf(p.Name, queryToken, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0
                || compareInfo.IndexOf(p.Sku, queryToken, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0);

        FilteredProductSuggestions.Clear();
        foreach (var item in matches)
            FilteredProductSuggestions.Add(item);
    }

    private bool ShouldAppendToExistingConcept(string? existing)
    {
        if (string.IsNullOrWhiteSpace(existing))
            return true;

        var activeToken = ExtractActiveQueryToken(existing);
        if (string.IsNullOrWhiteSpace(activeToken))
            return true;

        var (baseLabel, _) = ParseCountedSegment(activeToken);
        return _allProducts.Any(p =>
            string.Equals(p.Name, baseLabel, StringComparison.OrdinalIgnoreCase)
            || string.Equals(p.CompactName, baseLabel, StringComparison.OrdinalIgnoreCase));
    }

    private static List<ManualStoreCreditProductSuggestion> BuildSuggestions(
        IEnumerable<Product>? catalogProducts,
        string currencyCode,
        IReadOnlyDictionary<int, int>? stockByProductId)
    {
        var ordered = (catalogProducts ?? Enumerable.Empty<Product>())
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var baseLabels = ordered.Select(p => BuildCompactProductLabel(p.Name)).ToList();
        var baseCounts = baseLabels
            .GroupBy(label => label, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        var disambiguated = new string[ordered.Count];
        for (var i = 0; i < ordered.Count; i++)
        {
            disambiguated[i] = baseCounts[baseLabels[i]] > 1
                ? BuildDisambiguatedCompactLabel(ordered[i].Name)
                : baseLabels[i];
        }

        var disambiguatedCounts = disambiguated
            .GroupBy(label => label, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        var result = new List<ManualStoreCreditProductSuggestion>(ordered.Count);
        for (var i = 0; i < ordered.Count; i++)
        {
            var product = ordered[i];
            var compactLabel = disambiguatedCounts[disambiguated[i]] > 1
                ? product.Name.Trim()
                : disambiguated[i];
            int? availableStock = stockByProductId != null
                ? stockByProductId.GetValueOrDefault(product.Id, 0)
                : null;

            result.Add(new ManualStoreCreditProductSuggestion(
                product.Id,
                product.SKU,
                product.Name,
                compactLabel,
                product.SalePrice,
                CurrencyFormatter.Format(product.SalePrice, currencyCode, includeCodePrefix: false),
                availableStock));
        }

        return result;
    }

    private static string BuildDisambiguatedCompactLabel(string? fullName)
    {
        var trimmed = (fullName ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
            return string.Empty;

        var tokens = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length <= 3)
            return string.Join(" ", tokens);

        var lastToken = tokens[^1];
        if (lastToken.Any(char.IsDigit))
        {
            var unitStartIndex = tokens.Length >= 3
                && tokens[^2].TrimStart('(').Equals("Pack", StringComparison.OrdinalIgnoreCase)
                ? tokens.Length - 2
                : tokens.Length - 1;
            var unitSuffix = string.Join(" ", tokens[unitStartIndex..]);

            var leadIndex = tokens[0].Equals("Paquete", StringComparison.OrdinalIgnoreCase)
                && tokens.Length >= 4
                && tokens[1].Equals("de", StringComparison.OrdinalIgnoreCase)
                ? 2
                : 0;

            var qualifier = tokens
                .Skip(leadIndex + 1)
                .Take(Math.Max(0, unitStartIndex - (leadIndex + 1)))
                .FirstOrDefault(t => !IsConnectorWord(t));

            return string.IsNullOrWhiteSpace(qualifier)
                ? $"{tokens[leadIndex]} {unitSuffix}"
                : $"{tokens[leadIndex]} {qualifier} {unitSuffix}";
        }

        return string.Join(" ", tokens.Take(3));
    }

    private int GetRequestedQuantityForProduct(int productId, bool excludeTrailingToken)
    {
        var segments = SplitConceptSegments(ProductSummary);
        if (excludeTrailingToken && segments.Count > 0)
            segments.RemoveAt(segments.Count - 1);

        var total = 0;
        foreach (var segment in segments)
        {
            var (label, qty, isValidQty) = ParseCountedSegmentStrict(segment);
            if (!isValidQty)
                continue;

            var matched = ResolveSuggestionByLabel(label);
            if (matched != null && matched.ProductId == productId)
                total += qty;
        }

        return total;
    }

    private bool TryResolveRequestedProductItems(
        out List<StoreCreditProductItem> items,
        out string error)
    {
        items = new List<StoreCreditProductItem>();
        error = string.Empty;

        if (_allProducts.Count == 0 || string.IsNullOrWhiteSpace(ProductSummary))
            return true;

        var requestedByProductId = new Dictionary<int, int>();
        var suggestionById = _allProducts.ToDictionary(p => p.ProductId);

        foreach (var segment in SplitConceptSegments(ProductSummary))
        {
            var (label, qty, isValidQty) = ParseCountedSegmentStrict(segment);
            var matched = ResolveSuggestionByLabel(label);
            if (matched == null)
                continue;

            if (!isValidQty || qty <= 0)
            {
                error = $"La cantidad indicada para \"{matched.Name}\" debe ser mayor a cero.";
                return false;
            }

            try
            {
                requestedByProductId[matched.ProductId] = checked(requestedByProductId.GetValueOrDefault(matched.ProductId) + qty);
            }
            catch (OverflowException)
            {
                error = $"La cantidad indicada para \"{matched.Name}\" excede el límite permitido.";
                return false;
            }
        }

        foreach (var (productId, qty) in requestedByProductId)
        {
            var suggestion = suggestionById[productId];
            if (suggestion.AvailableStock.HasValue && qty > suggestion.AvailableStock.Value)
            {
                error = $"Stock insuficiente para \"{suggestion.Name}\". Disponible: {suggestion.AvailableStock.Value}, solicitado: {qty}.";
                return false;
            }

            items.Add(new StoreCreditProductItem(productId, qty));
        }

        return true;
    }

    private ManualStoreCreditProductSuggestion? ResolveSuggestionByLabel(string label)
    {
        if (string.IsNullOrWhiteSpace(label))
            return null;

        if (_pickedProductIdsByLabel.TryGetValue(label, out var pickedId))
        {
            var picked = _allProducts.FirstOrDefault(p => p.ProductId == pickedId);
            if (picked != null)
                return picked;
        }

        var compareInfo = CultureInfo.InvariantCulture.CompareInfo;
        const CompareOptions options = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;

        return _allProducts.FirstOrDefault(p => compareInfo.Compare(p.CompactName, label, options) == 0)
            ?? _allProducts.FirstOrDefault(p => compareInfo.Compare(p.Name, label, options) == 0)
            ?? _allProducts.FirstOrDefault(p => compareInfo.Compare(p.Sku, label, options) == 0);
    }

    private static List<string> SplitConceptSegments(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return new List<string>();

        return text.Split(['+', ','], StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim())
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .ToList();
    }

    private static (string Label, int Count, bool IsValidQuantity) ParseCountedSegmentStrict(string segment)
    {
        var match = CountSuffixRegex().Match(segment.Trim());
        if (match.Success)
        {
            var parsed = int.TryParse(match.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var qty);
            return (match.Groups[1].Value.Trim(), parsed ? qty : 0, parsed && qty > 0);
        }

        return (segment.Trim(), 1, true);
    }

    internal static string BuildCompactProductLabel(string? fullName)
    {
        var trimmed = (fullName ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
            return string.Empty;

        var tokens = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length <= 2)
            return string.Join(" ", tokens);

        var lastToken = tokens[^1];
        var hasTrailingUnit = lastToken.Any(char.IsDigit);
        if (hasTrailingUnit)
        {
            var unitSuffix = tokens.Length >= 3
                && tokens[^2].TrimStart('(').Equals("Pack", StringComparison.OrdinalIgnoreCase)
                ? $"{tokens[^2]} {lastToken}"
                : lastToken;

            var leadWord = tokens[0].Equals("Paquete", StringComparison.OrdinalIgnoreCase)
                && tokens.Length >= 4
                && tokens[1].Equals("de", StringComparison.OrdinalIgnoreCase)
                ? tokens[2]
                : tokens[0];

            return $"{leadWord} {unitSuffix}";
        }

        if (tokens.Length >= 3 && IsConnectorWord(tokens[1]))
            return $"{tokens[0]} {tokens[1]} {tokens[2]}";

        return $"{tokens[0]} {tokens[1]}";
    }

    private static bool IsConnectorWord(string word) =>
        word.Equals("de", StringComparison.OrdinalIgnoreCase)
        || word.Equals("del", StringComparison.OrdinalIgnoreCase)
        || word.Equals("con", StringComparison.OrdinalIgnoreCase)
        || word.Equals("en", StringComparison.OrdinalIgnoreCase)
        || word.Equals("para", StringComparison.OrdinalIgnoreCase)
        || word.Equals("sin", StringComparison.OrdinalIgnoreCase);

    private static string UpsertCompactProductSegment(string? existing, string compactName, bool replaceTrailingToken)
    {
        var segments = string.IsNullOrWhiteSpace(existing)
            ? new List<string>()
            : existing.Split(['+', ','], StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim())
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .ToList();

        if (replaceTrailingToken && segments.Count > 0)
            segments.RemoveAt(segments.Count - 1);

        for (var i = 0; i < segments.Count; i++)
        {
            var (label, count) = ParseCountedSegment(segments[i]);
            if (string.Equals(label, compactName, StringComparison.OrdinalIgnoreCase))
            {
                segments[i] = $"{label} (x{count + 1})";
                return string.Join(" + ", segments);
            }
        }

        segments.Add($"{compactName} (x1)");
        return string.Join(" + ", segments);
    }

    private static (string Label, int Count) ParseCountedSegment(string segment)
    {
        var match = CountSuffixRegex().Match(segment.Trim());
        if (match.Success && int.TryParse(match.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var qty) && qty > 0)
            return (match.Groups[1].Value.Trim(), qty);

        return (segment.Trim(), 1);
    }

    [GeneratedRegex(@"^(.+?)\s*\(x(\d+)\)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CountSuffixRegex();

    private static string ExtractActiveQueryToken(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return string.Empty;

        var lastSeparator = input.LastIndexOfAny(['+', ',']);
        return (lastSeparator >= 0 ? input[(lastSeparator + 1)..] : input).Trim();
    }

    partial void OnSelectedFrequencyChanged(InstallmentFrequency value)
    {
        SelectedInstallmentCount = InstallmentPickerHelper.RefreshCountOptions(
            InstallmentCountOptions,
            value,
            SelectedInstallmentCount);
        OnPropertyChanged(nameof(InstallmentPreviewText));
        PlanChanged?.Invoke();
    }

    partial void OnSelectedInstallmentCountChanged(int value)
    {
        PlanChanged?.Invoke();
    }

    /// <summary>Validates all inputs and registers the manual credit account.</summary>
    [RelayCommand]
    public void Save()
    {
        GeneralError = string.Empty;

        var validName = ValidateCustomerName();
        var validDoc = ValidateCustomerDocument(out var validatedDocument);
        var validAmount = ValidateAmount(out var amount);

        if (!validName || !validDoc || !validAmount)
        {
            ValidationFailed?.Invoke();
            return;
        }

        if (!TryResolveRequestedProductItems(out var requestedItems, out var stockError))
        {
            GeneralError = stockError;
            ValidationFailed?.Invoke();
            return;
        }

        try
        {
            CreatedAccount = _storeCreditService.CreateManualCredit(new CreateStoreCreditRequest(
                CustomerName: CustomerName.Trim(),
                OriginalAmount: amount,
                ProductSummary: ProductSummary.Trim(),
                CustomerDocument: validatedDocument.CanonicalValue,
                CustomerPhone: CustomerPhone.Trim(),
                DueDate: null,
                Notes: Notes.Trim(),
                InstallmentCount: SelectedInstallmentCount,
                InstallmentFrequency: SelectedFrequency,
                Items: requestedItems.Count > 0 ? requestedItems : null));

            RequestClose?.Invoke(true);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException)
        {
            GeneralError = ex.Message;
            ValidationFailed?.Invoke();
        }
    }

    /// <summary>Cancels and closes the modal without saving.</summary>
    [RelayCommand]
    public void Cancel() => RequestClose?.Invoke(false);

    private bool ValidateCustomerName()
    {
        var error = string.IsNullOrWhiteSpace(CustomerName)
            ? "Indique el nombre del cliente para abrir el crédito propio."
            : string.Empty;
        CustomerNameError = error;
        SetPropertyError(nameof(CustomerName), error);
        return string.IsNullOrEmpty(error);
    }

    private bool ValidateCustomerDocument() => ValidateCustomerDocument(out _);

    private bool ValidateCustomerDocument(out CustomerDocumentId validatedDocument)
    {
        var valid = CustomerDocumentId.TryCreate(SelectedDocumentType, CustomerDocument, out validatedDocument, out var docError);
        var error = valid ? string.Empty : docError;
        CustomerDocumentError = error;
        SetPropertyError(nameof(CustomerDocument), error);
        return valid;
    }

    private bool ValidateAmount() => ValidateAmount(out _);

    private bool ValidateAmount(out decimal amount)
    {
        string error;
        if (!MonetaryInputParser.TryParsePositive(AmountText, _currencyCode, out amount))
        {
            error = "Ingrese un monto numérico mayor a 0.";
        }
        else if (string.Equals(_currencyCode, "COP", StringComparison.OrdinalIgnoreCase)
                 && amount < StoreCreditAccount.MinimumCopAmount)
        {
            error = "El monto mínimo para crédito propio es de $300.000 COP.";
        }
        else
        {
            error = string.Empty;
        }

        AmountError = error;
        SetPropertyError(nameof(AmountText), error);
        return string.IsNullOrEmpty(error);
    }
}
