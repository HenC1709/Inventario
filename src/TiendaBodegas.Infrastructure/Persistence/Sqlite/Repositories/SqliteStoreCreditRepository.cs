using System.Globalization;
using Microsoft.Data.Sqlite;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Domain.Interfaces;

namespace TiendaBodegas.Infrastructure.Persistence.Sqlite.Repositories;

/// <summary>
/// SQLite-backed repository for internal store credit accounts and customer installment payments.
/// </summary>
public class SqliteStoreCreditRepository : IStoreCreditRepository
{
    private const string AccountColumns =
        "Id, CustomerName, CustomerDocument, CustomerPhone, MovementId, DispatchId, ProductSummary, "
        + "OriginalAmount, PaidAmount, Status, CreatedAt, DueDate, UpdatedAt, Notes, CreatedByGuid, CreatedByName, CurrencyCode, InstallmentCount, InstallmentFrequency";

    private const string PaymentColumns =
        "Id, StoreCreditAccountId, Date, Amount, PaymentMethod, ReferenceCode, Notes, ReceivedByGuid, ReceivedByName, CurrencyCode";

    private readonly SqliteDataContext _context;

    /// <summary>Initializes a new instance of <see cref="SqliteStoreCreditRepository"/>.</summary>
    public SqliteStoreCreditRepository(SqliteDataContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    /// <inheritdoc />
    public IEnumerable<StoreCreditAccount> GetAllAccounts()
    {
        var items = new List<StoreCreditAccount>();
        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = $"""
            SELECT {AccountColumns}
            FROM StoreCreditAccounts
            ORDER BY CreatedAt DESC, Id DESC;
            """;

        using var reader = command.ExecuteReader();
        while (reader.Read())
            items.Add(MapAccount(reader));

        return items;
    }

    /// <inheritdoc />
    public StoreCreditAccount? GetAccountById(int id)
    {
        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = $"""
            SELECT {AccountColumns}
            FROM StoreCreditAccounts
            WHERE Id = @Id;
            """;
        command.Parameters.AddWithValue("@Id", id);

        using var reader = command.ExecuteReader();
        return reader.Read() ? MapAccount(reader) : null;
    }

    /// <inheritdoc />
    public StoreCreditAccount? GetAccountByDispatchId(int dispatchId)
    {
        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = $"""
            SELECT {AccountColumns}
            FROM StoreCreditAccounts
            WHERE DispatchId = @DispatchId
            ORDER BY Id DESC
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("@DispatchId", dispatchId);

        using var reader = command.ExecuteReader();
        return reader.Read() ? MapAccount(reader) : null;
    }

    /// <inheritdoc />
    public void AddAccount(StoreCreditAccount account)
    {
        ArgumentNullException.ThrowIfNull(account);

        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = """
            INSERT INTO StoreCreditAccounts (
                CustomerName, CustomerDocument, CustomerPhone, MovementId, DispatchId, ProductSummary,
                OriginalAmount, PaidAmount, Status, CreatedAt, DueDate, UpdatedAt, Notes, CreatedByGuid, CreatedByName, CurrencyCode,
                InstallmentCount, InstallmentFrequency
            )
            VALUES (
                @CustomerName, @CustomerDocument, @CustomerPhone, @MovementId, @DispatchId, @ProductSummary,
                @OriginalAmount, @PaidAmount, @Status, @CreatedAt, @DueDate, @UpdatedAt, @Notes, @CreatedByGuid, @CreatedByName, @CurrencyCode,
                @InstallmentCount, @InstallmentFrequency
            );
            SELECT last_insert_rowid();
            """;
        command.Parameters.AddWithValue("@CustomerName", account.CustomerName);
        command.Parameters.AddWithValue("@CustomerDocument", account.CustomerDocument);
        command.Parameters.AddWithValue("@CustomerPhone", account.CustomerPhone);
        command.Parameters.AddWithValue("@MovementId", account.MovementId.HasValue ? account.MovementId.Value : DBNull.Value);
        command.Parameters.AddWithValue("@DispatchId", account.DispatchId.HasValue ? account.DispatchId.Value : DBNull.Value);
        command.Parameters.AddWithValue("@ProductSummary", account.ProductSummary);
        command.Parameters.AddWithValue("@OriginalAmount", account.OriginalAmount.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@PaidAmount", account.PaidAmount.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@Status", (int)account.Status);
        command.Parameters.AddWithValue("@CreatedAt", account.CreatedAt.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@DueDate", account.DueDate.HasValue ? account.DueDate.Value.ToString("O", CultureInfo.InvariantCulture) : string.Empty);
        command.Parameters.AddWithValue("@UpdatedAt", account.UpdatedAt.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@Notes", account.Notes);
        command.Parameters.AddWithValue("@CreatedByGuid", account.CreatedByGuid.HasValue ? account.CreatedByGuid.Value.ToString("D") : string.Empty);
        command.Parameters.AddWithValue("@CreatedByName", account.CreatedByName);
        command.Parameters.AddWithValue("@CurrencyCode", account.CurrencyCode ?? string.Empty);
        command.Parameters.AddWithValue("@InstallmentCount", account.InstallmentCount);
        command.Parameters.AddWithValue("@InstallmentFrequency", (int)account.InstallmentFrequency);

        var newId = Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
        account.AssignId(newId);
    }

    /// <inheritdoc />
    public void UpdateAccount(StoreCreditAccount account)
    {
        ArgumentNullException.ThrowIfNull(account);

        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = """
            UPDATE StoreCreditAccounts SET
                PaidAmount = @PaidAmount,
                Status = @Status,
                UpdatedAt = @UpdatedAt,
                Notes = @Notes
            WHERE Id = @Id;
            """;
        command.Parameters.AddWithValue("@Id", account.Id);
        command.Parameters.AddWithValue("@PaidAmount", account.PaidAmount.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@Status", (int)account.Status);
        command.Parameters.AddWithValue("@UpdatedAt", account.UpdatedAt.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@Notes", account.Notes);
        command.ExecuteNonQuery();
    }

    /// <inheritdoc />
    public IEnumerable<StoreCreditPayment> GetPaymentsByAccountId(int accountId)
    {
        var items = new List<StoreCreditPayment>();
        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = $"""
            SELECT {PaymentColumns}
            FROM StoreCreditPayments
            WHERE StoreCreditAccountId = @AccountId
            ORDER BY Date DESC, Id DESC;
            """;
        command.Parameters.AddWithValue("@AccountId", accountId);

        using var reader = command.ExecuteReader();
        while (reader.Read())
            items.Add(MapPayment(reader));

        return items;
    }

    /// <inheritdoc />
    public IEnumerable<StoreCreditPayment> GetAllPayments()
    {
        var items = new List<StoreCreditPayment>();
        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = $"""
            SELECT {PaymentColumns}
            FROM StoreCreditPayments
            ORDER BY Date DESC, Id DESC;
            """;

        using var reader = command.ExecuteReader();
        while (reader.Read())
            items.Add(MapPayment(reader));

        return items;
    }

    /// <inheritdoc />
    public void AddPayment(StoreCreditPayment payment)
    {
        ArgumentNullException.ThrowIfNull(payment);

        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = """
            INSERT INTO StoreCreditPayments (
                StoreCreditAccountId, Date, Amount, PaymentMethod, ReferenceCode, Notes, ReceivedByGuid, ReceivedByName, CurrencyCode
            )
            VALUES (
                @StoreCreditAccountId, @Date, @Amount, @PaymentMethod, @ReferenceCode, @Notes, @ReceivedByGuid, @ReceivedByName, @CurrencyCode
            );
            SELECT last_insert_rowid();
            """;
        command.Parameters.AddWithValue("@StoreCreditAccountId", payment.StoreCreditAccountId);
        command.Parameters.AddWithValue("@Date", payment.Date.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@Amount", payment.Amount.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@PaymentMethod", (int)payment.PaymentMethod);
        command.Parameters.AddWithValue("@ReferenceCode", payment.ReferenceCode);
        command.Parameters.AddWithValue("@Notes", payment.Notes);
        command.Parameters.AddWithValue("@ReceivedByGuid", payment.ReceivedByGuid.HasValue ? payment.ReceivedByGuid.Value.ToString("D") : string.Empty);
        command.Parameters.AddWithValue("@ReceivedByName", payment.ReceivedByName);
        command.Parameters.AddWithValue("@CurrencyCode", payment.CurrencyCode ?? string.Empty);

        var newId = Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
        payment.AssignId(newId);
    }

    /// <inheritdoc />
    public void UpdateCurrencyAmountsRange(
        IEnumerable<StoreCreditAccount> accounts,
        IEnumerable<StoreCreditPayment> payments)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(payments);

        var accountList = accounts.ToList();
        var paymentList = payments.ToList();
        if (accountList.Count == 0 && paymentList.Count == 0)
            return;

        _context.ExecuteInTransaction(() =>
        {
            using var lease = _context.AcquireConnection();

            foreach (var account in accountList)
            {
                using var command = lease.CreateCommand();
                command.CommandText = """
                    UPDATE StoreCreditAccounts SET
                        OriginalAmount = @OriginalAmount,
                        PaidAmount = @PaidAmount,
                        CurrencyCode = @CurrencyCode
                    WHERE Id = @Id;
                    """;
                command.Parameters.AddWithValue("@Id", account.Id);
                command.Parameters.AddWithValue("@OriginalAmount", account.OriginalAmount.ToString(CultureInfo.InvariantCulture));
                command.Parameters.AddWithValue("@PaidAmount", account.PaidAmount.ToString(CultureInfo.InvariantCulture));
                command.Parameters.AddWithValue("@CurrencyCode", account.CurrencyCode ?? string.Empty);
                command.ExecuteNonQuery();
            }

            foreach (var payment in paymentList)
            {
                using var command = lease.CreateCommand();
                command.CommandText = """
                    UPDATE StoreCreditPayments SET
                        Amount = @Amount,
                        CurrencyCode = @CurrencyCode
                    WHERE Id = @Id;
                    """;
                command.Parameters.AddWithValue("@Id", payment.Id);
                command.Parameters.AddWithValue("@Amount", payment.Amount.ToString(CultureInfo.InvariantCulture));
                command.Parameters.AddWithValue("@CurrencyCode", payment.CurrencyCode ?? string.Empty);
                command.ExecuteNonQuery();
            }
        });
    }

    private static StoreCreditAccount MapAccount(SqliteDataReader reader)
    {
        var movementId = reader.IsDBNull(4) ? (int?)null : reader.GetInt32(4);
        var dispatchId = reader.IsDBNull(5) ? (int?)null : reader.GetInt32(5);
        var dueDateText = reader.GetString(11);
        DateTime? dueDate = DateTime.TryParse(dueDateText, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsedDue)
            ? parsedDue
            : null;
        var guidText = reader.GetString(14);
        Guid? createdByGuid = Guid.TryParse(guidText, out var parsedGuid) ? parsedGuid : null;

        return StoreCreditAccount.Hydrate(
            id: reader.GetInt32(0),
            customerName: reader.GetString(1),
            customerDocument: reader.GetString(2),
            customerPhone: reader.GetString(3),
            movementId: movementId,
            dispatchId: dispatchId,
            productSummary: reader.GetString(6),
            originalAmount: decimal.Parse(reader.GetString(7), CultureInfo.InvariantCulture),
            paidAmount: decimal.Parse(reader.GetString(8), CultureInfo.InvariantCulture),
            status: (StoreCreditStatus)reader.GetInt32(9),
            createdAt: DateTime.Parse(reader.GetString(10), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            dueDate: dueDate,
            updatedAt: DateTime.Parse(reader.GetString(12), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            notes: reader.GetString(13),
            createdByGuid: createdByGuid,
            createdByName: reader.GetString(15),
            currencyCode: reader.IsDBNull(16) ? string.Empty : reader.GetString(16),
            installmentCount: reader.IsDBNull(17) ? 1 : reader.GetInt32(17),
            installmentFrequency: reader.IsDBNull(18) ? InstallmentFrequency.Monthly : (InstallmentFrequency)reader.GetInt32(18));
    }

    private static StoreCreditPayment MapPayment(SqliteDataReader reader)
    {
        var guidText = reader.GetString(7);
        Guid? receivedByGuid = Guid.TryParse(guidText, out var parsedGuid) ? parsedGuid : null;

        return StoreCreditPayment.Hydrate(
            id: reader.GetInt32(0),
            storeCreditAccountId: reader.GetInt32(1),
            date: DateTime.Parse(reader.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            amount: decimal.Parse(reader.GetString(3), CultureInfo.InvariantCulture),
            paymentMethod: (PaymentMethodType)reader.GetInt32(4),
            referenceCode: reader.GetString(5),
            notes: reader.GetString(6),
            receivedByGuid: receivedByGuid,
            receivedByName: reader.GetString(8),
            currencyCode: reader.IsDBNull(9) ? string.Empty : reader.GetString(9));
    }
}
