using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.UI.ViewModels;

/// <summary>
/// Modal form ViewModel for registering a standalone manual store credit account
/// with field-level validation and reactive installment schedule preview.
/// </summary>
public partial class ManualStoreCreditFormViewModel : ValidatableViewModel
{
    private readonly IStoreCreditService _storeCreditService;
    private readonly string _currencyCode;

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
        string? currencyCode = null)
    {
        _storeCreditService = storeCreditService;
        _currencyCode = CurrencyFormatter.NormalizeCurrencyCode(currencyCode);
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
        if (!string.IsNullOrEmpty(AmountError))
            ValidateAmount();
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
                InstallmentFrequency: SelectedFrequency));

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
