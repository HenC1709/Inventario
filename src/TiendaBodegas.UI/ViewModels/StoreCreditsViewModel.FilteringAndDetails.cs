using CommunityToolkit.Mvvm.Input;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.UI.ViewModels;

public partial class StoreCreditsViewModel
{
    public bool IsActivePortfolioFilter => SelectedStatusFilter?.ActiveOnly == true;
    public bool IsPartiallyPaidFilter => SelectedStatusFilter?.PartiallyPaidOnly == true;
    public bool IsOverdueFilter => SelectedStatusFilter?.OverdueOnly == true;
    public bool IsSettledHistoryFilter => SelectedStatusFilter?.Status == StoreCreditStatus.Paid;
    public bool IsCancelledFilter => SelectedStatusFilter?.Status == StoreCreditStatus.Cancelled;
    public bool IsFullHistoryFilter => SelectedStatusFilter is { Status: null, ActiveOnly: false, OverdueOnly: false, PartiallyPaidOnly: false };

    public bool HasNoAccounts => Accounts.Count == 0;
    public bool HasSelectedAccount => SelectedAccount != null;
    public bool HasNoSelectedAccount => SelectedAccount == null;
    public bool HasNoSelectedPayments => SelectedPayments.Count == 0;
    public bool HasSelectedAuditEntries => SelectedAuditEntries.Count > 0;
    public bool HasAvailableTargetCreditsForBalance => AvailableTargetCreditsForBalance.Count > 0;

    public string EmptyListTitle => IsActivePortfolioFilter
        ? "No hay créditos activos con saldo pendiente."
        : "No hay cuentas de crédito propio con estos filtros.";

    public string EmptyListSubtitle => IsActivePortfolioFilter
        ? "Los créditos liquidados pasan automáticamente a Liquidados e Historial completo."
        : "Cuando registres una venta, envío o saldo manual a Crédito propio, aparecerá aquí.";

    public string SelectedOriginalFormatted => SelectedAccount == null
        ? "-"
        : CurrencyFormatter.Format(SelectedAccount.OriginalAmount, CurrencyCode);

    public string SelectedPaidFormatted => SelectedAccount == null
        ? "-"
        : CurrencyFormatter.Format(SelectedAccount.PaidAmount, CurrencyCode);

    public string SelectedRemainingFormatted => SelectedAccount == null
        ? "-"
        : CurrencyFormatter.Format(SelectedAccount.RemainingBalance, CurrencyCode);

    public string SelectedCustomerCreditBalanceFormatted => SelectedAccount == null
        ? "-"
        : CurrencyFormatter.Format(SelectedAccount.CustomerCreditBalance, CurrencyCode);

    [RelayCommand]
    public void ShowActivePortfolio()
    {
        SelectedSectionIndex = 0;
        SelectedStatusFilter = StatusFilters[0];
    }

    [RelayCommand]
    public void ShowPartiallyPaid()
    {
        SelectedSectionIndex = 0;
        SelectedStatusFilter = StatusFilters[1];
    }

    [RelayCommand]
    public void ShowOverdueCredits()
    {
        SelectedSectionIndex = 0;
        SelectedStatusFilter = StatusFilters[2];
    }

    [RelayCommand]
    public void ShowSettledHistory()
    {
        SelectedSectionIndex = 0;
        SelectedStatusFilter = StatusFilters[3];
    }

    [RelayCommand]
    public void ShowCancelledHistory()
    {
        SelectedSectionIndex = 0;
        SelectedStatusFilter = StatusFilters[4];
    }

    [RelayCommand]
    public void ShowFullHistory()
    {
        SelectedSectionIndex = 0;
        SelectedStatusFilter = StatusFilters[5];
    }

    /// <summary>Resets search text and returns to the active portfolio view.</summary>
    [RelayCommand]
    public void ResetFilters()
    {
        ClearStatus();
        _isUpdatingFilters = true;
        try
        {
            SearchText = string.Empty;
            SelectedStatusFilter = StatusFilters[0];
        }
        finally
        {
            _isUpdatingFilters = false;
        }

        ApplyFilters();
    }

    partial void OnSearchTextChanged(string value)
    {
        if (!_isUpdatingFilters)
            ApplyFilters();
    }

    partial void OnSelectedStatusFilterChanged(StoreCreditStatusFilterOption? value)
    {
        if (!_isUpdatingFilters)
            ApplyFilters();
    }

    partial void OnSelectedAccountChanged(StoreCreditAccountDto? value)
    {
        PaymentAmountText = string.Empty;
        PaymentReferenceText = string.Empty;
        PaymentNotesText = string.Empty;
        SelectedOverpaymentMode = OverpaymentHandlingMode.Reject;
        SelectedCreditBalanceRefundMethod = InstallmentPaymentMethods.Count > 0
            ? InstallmentPaymentMethods[0].Method
            : PaymentMethodType.Cash;
        CreditBalanceRefundReferenceText = string.Empty;
        ReversalReasonText = string.Empty;
        CancelReasonText = string.Empty;
        LoadSelectedAccountDetails();
    }

    private void ApplyFilters()
    {
        IEnumerable<StoreCreditAccountDto> query = _allAccounts;

        if (SelectedStatusFilter?.OverdueOnly == true)
            query = query.Where(a => a.IsOverdue);
        else if (SelectedStatusFilter?.PartiallyPaidOnly == true)
            query = query.Where(a => a.Status == StoreCreditStatus.Open && a.PaidAmount > 0m && a.RemainingBalance > 0m);
        else if (SelectedStatusFilter?.ActiveOnly == true)
            query = query.Where(a => a.Status == StoreCreditStatus.Open);
        else if (SelectedStatusFilter?.Status.HasValue == true)
            query = query.Where(a => a.Status == SelectedStatusFilter.Status.Value);

        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            var term = SearchText.Trim();
            query = query.Where(a =>
                a.CustomerName.Contains(term, StringComparison.OrdinalIgnoreCase)
                || a.CustomerDocument.Contains(term, StringComparison.OrdinalIgnoreCase)
                || a.CustomerPhone.Contains(term, StringComparison.OrdinalIgnoreCase)
                || a.ProductSummary.Contains(term, StringComparison.OrdinalIgnoreCase)
                || a.Notes.Contains(term, StringComparison.OrdinalIgnoreCase)
                || a.FolioCode.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        var previousId = SelectedAccount?.Id;
        Accounts.Clear();
        foreach (var account in query)
            Accounts.Add(account);

        SelectedAccount = previousId.HasValue
            ? Accounts.FirstOrDefault(a => a.Id == previousId.Value) ?? Accounts.FirstOrDefault()
            : Accounts.FirstOrDefault();

        LoadSelectedAccountDetails();
        OnPropertyChanged(nameof(HasNoAccounts));
    }

    private void LoadSelectedAccountDetails()
    {
        SelectedPayments.Clear();
        SelectedAuditEntries.Clear();
        AvailableTargetCreditsForBalance.Clear();
        SelectedTargetCreditForBalance = null;
        SelectedSettlementReceipt = null;

        if (SelectedAccount != null)
        {
            foreach (var item in _storeCreditService.GetPayments(SelectedAccount.Id))
                SelectedPayments.Add(item);

            foreach (var audit in _storeCreditService.GetAuditHistory(SelectedAccount.Id))
                SelectedAuditEntries.Add(audit);

            if (SelectedAccount.IsSettled)
                SelectedSettlementReceipt = _storeCreditService.GetSettlementReceipt(SelectedAccount.Id);

            if (SelectedAccount.HasCustomerCreditBalance
                && CustomerDocumentId.TryParse(SelectedAccount.CustomerDocument, out var selectedDoc, out _))
            {
                var selectedCurrency = string.IsNullOrWhiteSpace(SelectedAccount.CurrencyCode)
                    ? CurrencyCode
                    : SelectedAccount.CurrencyCode;

                var openCandidates = _allAccounts
                    .Where(a => a.Status == StoreCreditStatus.Open
                        && a.Id != SelectedAccount.Id
                        && CustomerDocumentId.TryParse(a.CustomerDocument, out var candidateDoc, out _)
                        && string.Equals(candidateDoc.CanonicalValue, selectedDoc.CanonicalValue, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(
                            string.IsNullOrWhiteSpace(a.CurrencyCode) ? CurrencyCode : a.CurrencyCode,
                            selectedCurrency,
                            StringComparison.OrdinalIgnoreCase))
                    .ToList();

                foreach (var candidate in openCandidates)
                    AvailableTargetCreditsForBalance.Add(candidate);

                SelectedTargetCreditForBalance = AvailableTargetCreditsForBalance.FirstOrDefault();
            }
        }

        OnPropertyChanged(nameof(HasNoSelectedPayments));
        OnPropertyChanged(nameof(HasSelectedAuditEntries));
        OnPropertyChanged(nameof(HasAvailableTargetCreditsForBalance));
    }
}
