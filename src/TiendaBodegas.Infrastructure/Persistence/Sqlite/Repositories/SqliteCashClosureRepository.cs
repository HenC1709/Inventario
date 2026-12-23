using System.Globalization;
using Microsoft.Data.Sqlite;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Interfaces;

namespace TiendaBodegas.Infrastructure.Persistence.Sqlite.Repositories;

/// <summary>
/// SQLite-backed repository for employee shift <see cref="CashClosure"/> records.
/// </summary>
public sealed class SqliteCashClosureRepository : ICashClosureRepository
{
    private const string SelectColumns = """
        Id, EmployeeGuid, EmployeeName, PeriodStart, PeriodEnd, ClosedAt, CurrencyCode,
        OpeningFloat, CashSalesAmount, CashCreditPaymentsAmount, CashRefundsAmount,
        ExpectedCash, CountedCash, CashDifference, TransferAmount, CardAmount,
        AddiAmount, SistecreditoAmount, StoreCreditSalesAmount,
        SalesCount, CreditPaymentsCount, Notes, ClosedByGuid, ClosedByName
        """;

    private readonly SqliteDataContext _context;

    /// <summary>Initializes a new instance of <see cref="SqliteCashClosureRepository"/>.</summary>
    public SqliteCashClosureRepository(SqliteDataContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    /// <inheritdoc />
    public IEnumerable<CashClosure> GetAll(Guid? employeeGuid = null, DateTime? fromDate = null, DateTime? toDate = null)
    {
        var items = new List<CashClosure>();
        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();

        var clauses = new List<string>();
        if (employeeGuid.HasValue && employeeGuid.Value != Guid.Empty)
        {
            clauses.Add("EmployeeGuid = @EmployeeGuid COLLATE NOCASE");
            command.Parameters.AddWithValue("@EmployeeGuid", employeeGuid.Value.ToString("D"));
        }

        if (fromDate.HasValue)
        {
            clauses.Add("ClosedAt >= @FromDate");
            command.Parameters.AddWithValue("@FromDate", fromDate.Value.ToString("O", CultureInfo.InvariantCulture));
        }

        if (toDate.HasValue)
        {
            var upper = toDate.Value;
            if (upper.TimeOfDay == TimeSpan.Zero)
            {
                clauses.Add("ClosedAt < @ToDate");
                command.Parameters.AddWithValue("@ToDate", upper.Date.AddDays(1).ToString("O", CultureInfo.InvariantCulture));
            }
            else
            {
                clauses.Add("ClosedAt <= @ToDate");
                command.Parameters.AddWithValue("@ToDate", upper.ToString("O", CultureInfo.InvariantCulture));
            }
        }

        var whereSql = clauses.Count > 0 ? $"WHERE {string.Join(" AND ", clauses)}" : string.Empty;
        command.CommandText = $"""
            SELECT {SelectColumns}
            FROM CashClosures
            {whereSql}
            ORDER BY ClosedAt DESC, Id DESC;
            """;

        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            items.Add(MapClosure(reader));
        }

        return items;
    }

    /// <inheritdoc />
    public CashClosure? GetById(int id)
    {
        if (id <= 0)
            return null;

        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = $"""
            SELECT {SelectColumns}
            FROM CashClosures
            WHERE Id = @Id;
            """;
        command.Parameters.AddWithValue("@Id", id);

        using var reader = command.ExecuteReader();
        return reader.Read() ? MapClosure(reader) : null;
    }

    /// <inheritdoc />
    public CashClosure? GetLatestByEmployee(Guid employeeGuid)
    {
        if (employeeGuid == Guid.Empty)
            return null;

        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = $"""
            SELECT {SelectColumns}
            FROM CashClosures
            WHERE EmployeeGuid = @EmployeeGuid COLLATE NOCASE
            ORDER BY PeriodEnd DESC, Id DESC
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("@EmployeeGuid", employeeGuid.ToString("D"));

        using var reader = command.ExecuteReader();
        return reader.Read() ? MapClosure(reader) : null;
    }

    /// <inheritdoc />
    public bool HasOverlappingPeriod(Guid employeeGuid, DateTime periodStart, DateTime periodEnd)
    {
        if (employeeGuid == Guid.Empty)
            return false;

        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = """
            SELECT 1
            FROM CashClosures
            WHERE EmployeeGuid = @EmployeeGuid COLLATE NOCASE
              AND PeriodStart <= @PeriodEnd
              AND PeriodEnd >= @PeriodStart
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("@EmployeeGuid", employeeGuid.ToString("D"));
        command.Parameters.AddWithValue("@PeriodStart", periodStart.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@PeriodEnd", periodEnd.ToString("O", CultureInfo.InvariantCulture));

        return command.ExecuteScalar() is not null;
    }

    /// <inheritdoc />
    public void Add(CashClosure closure)
    {
        ArgumentNullException.ThrowIfNull(closure);

        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = """
            INSERT INTO CashClosures (
                EmployeeGuid, EmployeeName, PeriodStart, PeriodEnd, ClosedAt, CurrencyCode,
                OpeningFloat, CashSalesAmount, CashCreditPaymentsAmount, CashRefundsAmount,
                ExpectedCash, CountedCash, CashDifference, TransferAmount, CardAmount,
                AddiAmount, SistecreditoAmount, StoreCreditSalesAmount,
                SalesCount, CreditPaymentsCount, Notes, ClosedByGuid, ClosedByName
            )
            VALUES (
                @EmployeeGuid, @EmployeeName, @PeriodStart, @PeriodEnd, @ClosedAt, @CurrencyCode,
                @OpeningFloat, @CashSalesAmount, @CashCreditPaymentsAmount, @CashRefundsAmount,
                @ExpectedCash, @CountedCash, @CashDifference, @TransferAmount, @CardAmount,
                @AddiAmount, @SistecreditoAmount, @StoreCreditSalesAmount,
                @SalesCount, @CreditPaymentsCount, @Notes, @ClosedByGuid, @ClosedByName
            );
            SELECT last_insert_rowid();
            """;

        command.Parameters.AddWithValue("@EmployeeGuid", closure.EmployeeGuid.ToString("D"));
        command.Parameters.AddWithValue("@EmployeeName", closure.EmployeeName);
        command.Parameters.AddWithValue("@PeriodStart", closure.PeriodStart.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@PeriodEnd", closure.PeriodEnd.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@ClosedAt", closure.ClosedAt.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@CurrencyCode", closure.CurrencyCode);
        command.Parameters.AddWithValue("@OpeningFloat", closure.OpeningFloat.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@CashSalesAmount", closure.CashSalesAmount.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@CashCreditPaymentsAmount", closure.CashCreditPaymentsAmount.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@CashRefundsAmount", closure.CashRefundsAmount.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@ExpectedCash", closure.ExpectedCash.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@CountedCash", closure.CountedCash.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@CashDifference", closure.CashDifference.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@TransferAmount", closure.TransferAmount.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@CardAmount", closure.CardAmount.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@AddiAmount", closure.AddiAmount.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@SistecreditoAmount", closure.SistecreditoAmount.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@StoreCreditSalesAmount", closure.StoreCreditSalesAmount.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@SalesCount", closure.SalesCount);
        command.Parameters.AddWithValue("@CreditPaymentsCount", closure.CreditPaymentsCount);
        command.Parameters.AddWithValue("@Notes", closure.Notes);
        command.Parameters.AddWithValue("@ClosedByGuid", closure.ClosedByGuid?.ToString("D") ?? string.Empty);
        command.Parameters.AddWithValue("@ClosedByName", closure.ClosedByName);

        var newId = Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
        closure.AssignId(newId);
    }

    private static CashClosure MapClosure(SqliteDataReader reader)
    {
        var employeeGuid = Guid.Parse(reader.GetString(1));
        var closedByGuidRaw = reader.IsDBNull(22) ? string.Empty : reader.GetString(22);
        Guid? closedByGuid = Guid.TryParse(closedByGuidRaw, out var parsedClosedBy) && parsedClosedBy != Guid.Empty
            ? parsedClosedBy
            : null;

        return CashClosure.Hydrate(
            id: reader.GetInt32(0),
            employeeGuid: employeeGuid,
            employeeName: reader.GetString(2),
            periodStart: ParseDate(reader.GetString(3)),
            periodEnd: ParseDate(reader.GetString(4)),
            closedAt: ParseDate(reader.GetString(5)),
            currencyCode: reader.GetString(6),
            openingFloat: ParseDecimal(reader.GetString(7)),
            cashSalesAmount: ParseDecimal(reader.GetString(8)),
            cashCreditPaymentsAmount: ParseDecimal(reader.GetString(9)),
            cashRefundsAmount: ParseDecimal(reader.GetString(10)),
            expectedCash: ParseDecimal(reader.GetString(11)),
            countedCash: ParseDecimal(reader.GetString(12)),
            cashDifference: ParseDecimal(reader.GetString(13)),
            transferAmount: ParseDecimal(reader.GetString(14)),
            cardAmount: ParseDecimal(reader.GetString(15)),
            addiAmount: ParseDecimal(reader.GetString(16)),
            sistecreditoAmount: ParseDecimal(reader.GetString(17)),
            storeCreditSalesAmount: ParseDecimal(reader.GetString(18)),
            salesCount: reader.GetInt32(19),
            creditPaymentsCount: reader.GetInt32(20),
            notes: reader.IsDBNull(21) ? string.Empty : reader.GetString(21),
            closedByGuid: closedByGuid,
            closedByName: reader.IsDBNull(23) ? "Sistema" : reader.GetString(23));
    }

    private static DateTime ParseDate(string raw) =>
        DateTime.Parse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private static decimal ParseDecimal(string raw) =>
        decimal.Parse(raw, CultureInfo.InvariantCulture);
}
