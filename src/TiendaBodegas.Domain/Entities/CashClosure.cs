namespace TiendaBodegas.Domain.Entities;

/// <summary>
/// Immutable financial snapshot representing an employee's shift cash closure
/// reconciling physical cash, digital payment methods, store credit collections, and refunds.
/// </summary>
public class CashClosure
{
    public int Id { get; private set; }
    public Guid EmployeeGuid { get; private set; }
    public string EmployeeName { get; private set; } = string.Empty;
    public DateTime PeriodStart { get; private set; }
    public DateTime PeriodEnd { get; private set; }
    public DateTime ClosedAt { get; private set; }
    public string CurrencyCode { get; private set; } = "USD";

    public decimal OpeningFloat { get; private set; }
    public decimal CashSalesAmount { get; private set; }
    public decimal CashCreditPaymentsAmount { get; private set; }
    public decimal CashRefundsAmount { get; private set; }
    public decimal ExpectedCash { get; private set; }
    public decimal CountedCash { get; private set; }
    public decimal CashDifference { get; private set; }

    public decimal TransferAmount { get; private set; }
    public decimal CardAmount { get; private set; }
    public decimal AddiAmount { get; private set; }
    public decimal SistecreditoAmount { get; private set; }
    public decimal StoreCreditSalesAmount { get; private set; }

    public int SalesCount { get; private set; }
    public int CreditPaymentsCount { get; private set; }
    public string Notes { get; private set; } = string.Empty;
    public Guid? ClosedByGuid { get; private set; }
    public string ClosedByName { get; private set; } = "Sistema";

    /// <summary>Gets the formatted folio identifier (e.g. <c>#CJ-0001</c>).</summary>
    public string FolioCode => Id > 0 ? $"#CJ-{Id:0000}" : "#CJ-TEMP";

    /// <summary>Gets the 8-character uppercase prefix of <see cref="EmployeeGuid"/>.</summary>
    public string ShortEmployeeGuid => EmployeeGuid != Guid.Empty
        ? EmployeeGuid.ToString("N")[..8].ToUpperInvariant()
        : "-";

    /// <summary>Gets the net sum of all non-cash digital payment methods in this shift.</summary>
    public decimal TotalDigitalAmount => TransferAmount + CardAmount + AddiAmount + SistecreditoAmount;

    /// <summary>Gets the net operating collections excluding the opening cash float and informational store-credit sales.</summary>
    public decimal TotalCollectedAmount => (CashSalesAmount + CashCreditPaymentsAmount - CashRefundsAmount) + TotalDigitalAmount;

    /// <summary>Parameterless constructor for hydration.</summary>
    public CashClosure() { }

    /// <summary>
    /// Creates a validated cash closure snapshot for an employee shift.
    /// </summary>
    public CashClosure(
        Guid employeeGuid,
        string employeeName,
        DateTime periodStart,
        DateTime periodEnd,
        string currencyCode,
        decimal openingFloat,
        decimal cashSalesAmount,
        decimal cashCreditPaymentsAmount,
        decimal cashRefundsAmount,
        decimal countedCash,
        decimal transferAmount,
        decimal cardAmount,
        decimal addiAmount,
        decimal sistecreditoAmount,
        decimal storeCreditSalesAmount,
        int salesCount,
        int creditPaymentsCount,
        string notes = "",
        Guid? closedByGuid = null,
        string closedByName = "Sistema",
        DateTime? closedAt = null)
    {
        if (employeeGuid == Guid.Empty)
            throw new ArgumentException("El identificador GUID del empleado es obligatorio para el cierre de caja.", nameof(employeeGuid));

        if (periodEnd < periodStart)
            throw new ArgumentException("La fecha de fin del turno no puede ser anterior al inicio.", nameof(periodEnd));

        if (openingFloat < 0m)
            throw new ArgumentOutOfRangeException(nameof(openingFloat), "La base inicial de caja no puede ser negativa.");

        if (countedCash < 0m)
            throw new ArgumentOutOfRangeException(nameof(countedCash), "El efectivo contado no puede ser negativo.");

        if (cashSalesAmount < 0m || cashCreditPaymentsAmount < 0m || cashRefundsAmount < 0m || storeCreditSalesAmount < 0m)
            throw new ArgumentOutOfRangeException(nameof(cashSalesAmount), "Los montos base del cierre no pueden ser negativos.");

        if (salesCount < 0 || creditPaymentsCount < 0)
            throw new ArgumentOutOfRangeException(nameof(salesCount), "Los contadores de operaciones no pueden ser negativos.");

        EmployeeGuid = employeeGuid;
        EmployeeName = string.IsNullOrWhiteSpace(employeeName) ? "Empleado" : employeeName.Trim();
        PeriodStart = periodStart;
        PeriodEnd = periodEnd;
        ClosedAt = closedAt ?? DateTime.Now;
        CurrencyCode = string.IsNullOrWhiteSpace(currencyCode) ? "USD" : currencyCode.Trim().ToUpperInvariant();

        OpeningFloat = openingFloat;
        CashSalesAmount = cashSalesAmount;
        CashCreditPaymentsAmount = cashCreditPaymentsAmount;
        CashRefundsAmount = cashRefundsAmount;
        ExpectedCash = openingFloat + cashSalesAmount + cashCreditPaymentsAmount - cashRefundsAmount;
        CountedCash = countedCash;
        CashDifference = countedCash - ExpectedCash;

        TransferAmount = transferAmount;
        CardAmount = cardAmount;
        AddiAmount = addiAmount;
        SistecreditoAmount = sistecreditoAmount;
        StoreCreditSalesAmount = storeCreditSalesAmount;

        SalesCount = salesCount;
        CreditPaymentsCount = creditPaymentsCount;
        Notes = (notes ?? string.Empty).Trim();
        ClosedByGuid = closedByGuid.HasValue && closedByGuid.Value != Guid.Empty ? closedByGuid : null;
        ClosedByName = string.IsNullOrWhiteSpace(closedByName) ? "Sistema" : closedByName.Trim();
    }

    /// <summary>Hydrates a persisted cash closure record from storage.</summary>
    public static CashClosure Hydrate(
        int id,
        Guid employeeGuid,
        string employeeName,
        DateTime periodStart,
        DateTime periodEnd,
        DateTime closedAt,
        string currencyCode,
        decimal openingFloat,
        decimal cashSalesAmount,
        decimal cashCreditPaymentsAmount,
        decimal cashRefundsAmount,
        decimal expectedCash,
        decimal countedCash,
        decimal cashDifference,
        decimal transferAmount,
        decimal cardAmount,
        decimal addiAmount,
        decimal sistecreditoAmount,
        decimal storeCreditSalesAmount,
        int salesCount,
        int creditPaymentsCount,
        string notes,
        Guid? closedByGuid,
        string closedByName)
    {
        return new CashClosure
        {
            Id = id,
            EmployeeGuid = employeeGuid,
            EmployeeName = string.IsNullOrWhiteSpace(employeeName) ? "Empleado" : employeeName.Trim(),
            PeriodStart = periodStart,
            PeriodEnd = periodEnd,
            ClosedAt = closedAt,
            CurrencyCode = string.IsNullOrWhiteSpace(currencyCode) ? "USD" : currencyCode.Trim().ToUpperInvariant(),
            OpeningFloat = openingFloat,
            CashSalesAmount = cashSalesAmount,
            CashCreditPaymentsAmount = cashCreditPaymentsAmount,
            CashRefundsAmount = cashRefundsAmount,
            ExpectedCash = expectedCash,
            CountedCash = countedCash,
            CashDifference = cashDifference,
            TransferAmount = transferAmount,
            CardAmount = cardAmount,
            AddiAmount = addiAmount,
            SistecreditoAmount = sistecreditoAmount,
            StoreCreditSalesAmount = storeCreditSalesAmount,
            SalesCount = salesCount,
            CreditPaymentsCount = creditPaymentsCount,
            Notes = notes ?? string.Empty,
            ClosedByGuid = closedByGuid.HasValue && closedByGuid.Value != Guid.Empty ? closedByGuid : null,
            ClosedByName = string.IsNullOrWhiteSpace(closedByName) ? "Sistema" : closedByName.Trim()
        };
    }

    /// <summary>Assigns the persisted identifier after insertion.</summary>
    public void AssignId(int id)
    {
        if (id <= 0)
            throw new ArgumentOutOfRangeException(nameof(id), "Id must be greater than zero.");

        if (Id == 0)
            Id = id;
    }
}
