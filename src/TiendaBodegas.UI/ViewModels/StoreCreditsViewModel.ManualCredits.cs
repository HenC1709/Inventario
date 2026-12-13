using CommunityToolkit.Mvvm.Input;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.UI.ViewModels;

public partial class StoreCreditsViewModel
{
    public int ManualDocumentMaxLength => CustomerDocumentId.GetMaxDigits(SelectedManualDocumentType);
    public string ManualDocumentPlaceholder => CustomerDocumentPickerHelper.GetPlaceholder(SelectedManualDocumentType);

    public string ManualAmountPlaceholder => string.Equals(CurrencyCode, "COP", StringComparison.OrdinalIgnoreCase)
        ? "Mín. 300.000"
        : "Ej. 300.000";

    public string ManualInstallmentPreviewText
    {
        get
        {
            var amount = MonetaryInputParser.TryParsePositive(ManualAmountText, CurrencyCode, out var parsed)
                ? parsed
                : 0m;
            return InstallmentPickerHelper.BuildPreviewText(
                amount,
                SelectedManualInstallmentCount,
                SelectedManualFrequency,
                CurrencyCode);
        }
    }

    public string ToggleManualFormButtonText => IsManualCreditFormOpen ? "Ocultar formulario" : "+ Registrar crédito manual";

    /// <summary>Opens the dedicated modal window for registering a standalone manual store credit.</summary>
    [RelayCommand]
    public void OpenManualCreditWindow()
    {
        ClearStatus();
        var catalogProducts = _catalogService?.GetAllProducts();
        var stockByProductId = _inventoryService?
            .GetProductStockSummary()
            .ToDictionary(s => s.ProductId, s => s.TotalStock);
        var formVm = new ManualStoreCreditFormViewModel(_storeCreditService, CurrencyCode, catalogProducts, stockByProductId);
        if (!_dialogService.ShowManualStoreCreditForm(formVm) || formVm.CreatedAccount == null)
            return;

        var created = formVm.CreatedAccount;
        LoadData();
        SelectedAccount = Accounts.FirstOrDefault(a => a.Id == created.Id) ?? SelectedAccount;
        CreditsChanged?.Invoke();
        SetSuccessStatus($"Crédito {created.FolioCode} registrado para {created.CustomerName} ({created.InstallmentPlanLabel}).");
    }

    /// <summary>Toggles visibility of the manual credit creation panel.</summary>
    [RelayCommand]
    public void ToggleManualCreditForm()
    {
        ClearStatus();
        IsManualCreditFormOpen = !IsManualCreditFormOpen;
    }

    /// <summary>Creates a standalone manual store credit account (for example, migrating existing balances).</summary>
    [RelayCommand]
    public void CreateManualCredit()
    {
        ClearStatus();
        if (string.IsNullOrWhiteSpace(ManualCustomerName))
        {
            SetErrorStatus("Indique el nombre del cliente para abrir el crédito propio.");
            return;
        }

        if (!CustomerDocumentId.TryCreate(SelectedManualDocumentType, ManualCustomerDocument, out var validatedDocument, out var docError))
        {
            SetErrorStatus(docError);
            return;
        }

        if (!MonetaryInputParser.TryParsePositive(ManualAmountText, CurrencyCode, out var amount))
        {
            SetErrorStatus("Ingrese un monto numérico mayor a 0.");
            return;
        }

        if (string.Equals(CurrencyCode, "COP", StringComparison.OrdinalIgnoreCase)
            && amount < StoreCreditAccount.MinimumCopAmount)
        {
            SetErrorStatus("El monto mínimo para crédito propio es de $300.000 COP.");
            return;
        }

        try
        {
            var created = _storeCreditService.CreateManualCredit(new CreateStoreCreditRequest(
                CustomerName: ManualCustomerName,
                OriginalAmount: amount,
                ProductSummary: ManualProductSummary,
                CustomerDocument: validatedDocument.CanonicalValue,
                CustomerPhone: ManualCustomerPhone,
                DueDate: null,
                Notes: ManualNotes,
                InstallmentCount: SelectedManualInstallmentCount,
                InstallmentFrequency: SelectedManualFrequency));

            ManualCustomerName = string.Empty;
            SelectedManualDocumentType = CustomerDocumentType.Cc;
            ManualCustomerDocument = string.Empty;
            ManualCustomerPhone = string.Empty;
            ManualAmountText = string.Empty;
            ManualProductSummary = string.Empty;
            SelectedManualFrequency = InstallmentFrequency.Monthly;
            SelectedManualInstallmentCount = 1;
            ManualNotes = string.Empty;
            IsManualCreditFormOpen = false;

            LoadData();
            SelectedAccount = Accounts.FirstOrDefault(a => a.Id == created.Id) ?? SelectedAccount;
            CreditsChanged?.Invoke();
            SetSuccessStatus($"Crédito {created.FolioCode} registrado para {created.CustomerName} ({created.InstallmentPlanLabel}).");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    partial void OnSelectedManualFrequencyChanged(InstallmentFrequency value)
    {
        SelectedManualInstallmentCount = InstallmentPickerHelper.RefreshCountOptions(
            ManualInstallmentCountOptions,
            value,
            SelectedManualInstallmentCount);
        OnPropertyChanged(nameof(ManualInstallmentPreviewText));
    }
}
