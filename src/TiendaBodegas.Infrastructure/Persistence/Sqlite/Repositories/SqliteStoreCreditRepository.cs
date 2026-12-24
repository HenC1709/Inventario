using System.Globalization;
using Microsoft.Data.Sqlite;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Domain.Interfaces;

namespace TiendaBodegas.Infrastructure.Persistence.Sqlite.Repositories;

/// <summary>
/// SQLite-backed repository for internal store credit accounts, append-only installment ledger entries,
/// and persistent financial audit logs.
/// </summary>
public class SqliteStoreCreditRepository : IStoreCreditRepository
{
    private const int SqliteConstraintErrorCode = 19;
    private const int SqliteConstraintUniqueExtendedErrorCode = 2067;

    private const string AccountColumns =
        "Id, CustomerName, CustomerDocument, CustomerPhone, MovementId, DispatchId, ProductSummary, "
        + "OriginalAmount, PaidAmount, Status, CreatedAt, DueDate, UpdatedAt, Notes, CreatedByGuid, CreatedByName, "
        + "CurrencyCode, InstallmentCount, InstallmentFrequency, SettledAt, CustomerCreditBalance, Version, "
        + "CustomerId, SubtotalAmount, FinancingPercent, FinancingAmount, TotalFinancedAmount, IsLegacyManual, OperationId";

    private const string PaymentColumns =
        "Id, StoreCreditAccountId, Date, Amount, PaymentMethod, ReferenceCode, Notes, ReceivedByGuid, ReceivedByName, "
        + "CurrencyCode, EntryKind, OperationId, ReversedPaymentId, ReceiptCode, TenderedAmount, ExcessAmount, OverpaymentMode, SourceStoreCreditAccountId";

    private const string AuditColumns =
        "Id, TransactionId, StoreCreditAccountId, PaymentId, EventType, OccurredAt, ActorGuid, ActorName, "
        + "PreviousBalance, NewBalance, Amount, PaymentMethod, PreviousStatus, NewStatus, ReceiptReference, Notes, CurrencyCode";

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
    public int CountAccountsByStatus(StoreCreditStatus status)
    {
        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM StoreCreditAccounts WHERE Status = @Status;";
        command.Parameters.AddWithValue("@Status", (int)status);
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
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
    public StoreCreditAccount? GetAccountByOperationId(string operationId)
    {
        if (string.IsNullOrWhiteSpace(operationId))
            return null;

        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = $"""
            SELECT {AccountColumns}
            FROM StoreCreditAccounts
            WHERE OperationId = @OperationId
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("@OperationId", operationId.Trim());

        using var reader = command.ExecuteReader();
        return reader.Read() ? MapAccount(reader) : null;
    }

    /// <inheritdoc />
    public IReadOnlyList<StoreCreditAccount> GetOpenAccountsByCustomer(int customerId, string canonicalDocument)
    {
        var items = new List<StoreCreditAccount>();
        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = $"""
            SELECT {AccountColumns}
            FROM StoreCreditAccounts
            WHERE Status = @OpenStatus
              AND (
                    (@CustomerId > 0 AND CustomerId = @CustomerId)
                    OR (@CanonicalDocument <> '' AND CustomerDocument = @CanonicalDocument COLLATE NOCASE)
                  )
            ORDER BY CreatedAt ASC, Id ASC;
            """;
        command.Parameters.AddWithValue("@OpenStatus", (int)StoreCreditStatus.Open);
        command.Parameters.AddWithValue("@CustomerId", customerId);
        command.Parameters.AddWithValue("@CanonicalDocument", (canonicalDocument ?? string.Empty).Trim());

        using var reader = command.ExecuteReader();
        while (reader.Read())
            items.Add(MapAccount(reader));

        return items;
    }

    /// <inheritdoc />
    public bool ExistsAccountByMovementId(int movementId)
    {
        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = "SELECT 1 FROM StoreCreditAccounts WHERE MovementId = @MovementId LIMIT 1;";
        command.Parameters.AddWithValue("@MovementId", movementId);
        return command.ExecuteScalar() is not null;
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
                InstallmentCount, InstallmentFrequency, SettledAt, CustomerCreditBalance, Version,
                CustomerId, SubtotalAmount, FinancingPercent, FinancingAmount, TotalFinancedAmount, IsLegacyManual, OperationId
            )
            VALUES (
                @CustomerName, @CustomerDocument, @CustomerPhone, @MovementId, @DispatchId, @ProductSummary,
                @OriginalAmount, @PaidAmount, @Status, @CreatedAt, @DueDate, @UpdatedAt, @Notes, @CreatedByGuid, @CreatedByName, @CurrencyCode,
                @InstallmentCount, @InstallmentFrequency, @SettledAt, @CustomerCreditBalance, @Version,
                @CustomerId, @SubtotalAmount, @FinancingPercent, @FinancingAmount, @TotalFinancedAmount, @IsLegacyManual, @OperationId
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
        command.Parameters.AddWithValue("@DueDate", account.DueDate.HasValue ? account.DueDate.Value.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : string.Empty);
        command.Parameters.AddWithValue("@UpdatedAt", account.UpdatedAt.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@Notes", account.Notes);
        command.Parameters.AddWithValue("@CreatedByGuid", account.CreatedByGuid.HasValue ? account.CreatedByGuid.Value.ToString("D") : string.Empty);
        command.Parameters.AddWithValue("@CreatedByName", account.CreatedByName);
        command.Parameters.AddWithValue("@CurrencyCode", account.CurrencyCode ?? string.Empty);
        command.Parameters.AddWithValue("@InstallmentCount", account.InstallmentCount);
        command.Parameters.AddWithValue("@InstallmentFrequency", (int)account.InstallmentFrequency);
        command.Parameters.AddWithValue("@SettledAt", account.SettledAt.HasValue ? account.SettledAt.Value.ToString("O", CultureInfo.InvariantCulture) : string.Empty);
        command.Parameters.AddWithValue("@CustomerCreditBalance", account.CustomerCreditBalance.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@Version", account.Version);
        command.Parameters.AddWithValue("@CustomerId", account.CustomerId.HasValue ? account.CustomerId.Value : DBNull.Value);
        command.Parameters.AddWithValue("@SubtotalAmount", account.SubtotalAmount.HasValue ? account.SubtotalAmount.Value.ToString(CultureInfo.InvariantCulture) : DBNull.Value);
        command.Parameters.AddWithValue("@FinancingPercent", account.FinancingPercent.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@FinancingAmount", account.FinancingAmount.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@TotalFinancedAmount", account.TotalFinancedAmount.HasValue ? account.TotalFinancedAmount.Value.ToString(CultureInfo.InvariantCulture) : DBNull.Value);
        command.Parameters.AddWithValue("@IsLegacyManual", account.IsLegacyManual ? 1 : 0);
        command.Parameters.AddWithValue("@OperationId", account.OperationId ?? string.Empty);

        try
        {
            var newId = Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
            account.AssignId(newId);
            account.SyncPersistedVersion();
        }
        catch (SqliteException ex) when (IsUniqueConstraintViolation(ex)
            && ex.Message.Contains("OperationId", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Esta venta a crédito ya fue registrada anteriormente (operación duplicada).", ex);
        }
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
                Notes = @Notes,
                SettledAt = @SettledAt,
                CustomerCreditBalance = @CustomerCreditBalance,
                Version = @Version
            WHERE Id = @Id AND Version = @ExpectedVersion;
            """;
        command.Parameters.AddWithValue("@Id", account.Id);
        command.Parameters.AddWithValue("@PaidAmount", account.PaidAmount.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@Status", (int)account.Status);
        command.Parameters.AddWithValue("@UpdatedAt", account.UpdatedAt.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@Notes", account.Notes);
        command.Parameters.AddWithValue("@SettledAt", account.SettledAt.HasValue ? account.SettledAt.Value.ToString("O", CultureInfo.InvariantCulture) : string.Empty);
        command.Parameters.AddWithValue("@CustomerCreditBalance", account.CustomerCreditBalance.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@Version", account.Version);
        command.Parameters.AddWithValue("@ExpectedVersion", account.ExpectedVersion);

        var rowsAffected = command.ExecuteNonQuery();
        if (rowsAffected == 0)
            throw new InvalidOperationException("El crédito fue modificado por otra operación simultánea. Recargue la vista e intente nuevamente.");

        account.SyncPersistedVersion();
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
    public StoreCreditPayment? GetPaymentById(int paymentId)
    {
        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = $"""
            SELECT {PaymentColumns}
            FROM StoreCreditPayments
            WHERE Id = @Id;
            """;
        command.Parameters.AddWithValue("@Id", paymentId);

        using var reader = command.ExecuteReader();
        return reader.Read() ? MapPayment(reader) : null;
    }

    /// <inheritdoc />
    public StoreCreditPayment? GetPaymentByOperationId(string operationId)
    {
        if (string.IsNullOrWhiteSpace(operationId))
            return null;

        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = $"""
            SELECT {PaymentColumns}
            FROM StoreCreditPayments
            WHERE OperationId = @OperationId
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("@OperationId", operationId.Trim());

        using var reader = command.ExecuteReader();
        return reader.Read() ? MapPayment(reader) : null;
    }

    /// <inheritdoc />
    public bool HasReversalForPayment(int paymentId)
    {
        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = """
            SELECT 1
            FROM StoreCreditPayments
            WHERE ReversedPaymentId = @PaymentId
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("@PaymentId", paymentId);
        return command.ExecuteScalar() != null;
    }

    /// <inheritdoc />
    public void AddPayment(StoreCreditPayment payment)
    {
        ArgumentNullException.ThrowIfNull(payment);

        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = """
            INSERT INTO StoreCreditPayments (
                StoreCreditAccountId, Date, Amount, PaymentMethod, ReferenceCode, Notes, ReceivedByGuid, ReceivedByName,
                CurrencyCode, EntryKind, OperationId, ReversedPaymentId, ReceiptCode, TenderedAmount, ExcessAmount, OverpaymentMode, SourceStoreCreditAccountId
            )
            VALUES (
                @StoreCreditAccountId, @Date, @Amount, @PaymentMethod, @ReferenceCode, @Notes, @ReceivedByGuid, @ReceivedByName,
                @CurrencyCode, @EntryKind, @OperationId, @ReversedPaymentId, @ReceiptCode, @TenderedAmount, @ExcessAmount, @OverpaymentMode, @SourceStoreCreditAccountId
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
        command.Parameters.AddWithValue("@EntryKind", (int)payment.EntryKind);
        command.Parameters.AddWithValue("@OperationId", payment.OperationId ?? string.Empty);
        command.Parameters.AddWithValue("@ReversedPaymentId", payment.ReversedPaymentId.HasValue ? payment.ReversedPaymentId.Value : DBNull.Value);
        command.Parameters.AddWithValue("@ReceiptCode", payment.ReceiptCode ?? string.Empty);
        command.Parameters.AddWithValue("@TenderedAmount", payment.TenderedAmount.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@ExcessAmount", payment.ExcessAmount.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@OverpaymentMode", (int)payment.OverpaymentMode);
        command.Parameters.AddWithValue("@SourceStoreCreditAccountId", payment.SourceStoreCreditAccountId.HasValue ? payment.SourceStoreCreditAccountId.Value : DBNull.Value);

        try
        {
            var newId = Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
            payment.AssignId(newId);
        }
        catch (SqliteException ex) when (IsUniqueConstraintViolation(ex))
        {
            if (ex.Message.Contains("ReversedPaymentId", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Este abono ya fue revertido anteriormente.", ex);

            throw new InvalidOperationException("Este pago ya fue registrado anteriormente (operación duplicada).", ex);
        }
    }

    /// <inheritdoc />
    public void AddAuditEntry(StoreCreditAuditEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = """
            INSERT INTO StoreCreditAuditLogs (
                TransactionId, StoreCreditAccountId, PaymentId, EventType, OccurredAt, ActorGuid, ActorName,
                PreviousBalance, NewBalance, Amount, PaymentMethod, PreviousStatus, NewStatus, ReceiptReference, Notes, CurrencyCode
            )
            VALUES (
                @TransactionId, @StoreCreditAccountId, @PaymentId, @EventType, @OccurredAt, @ActorGuid, @ActorName,
                @PreviousBalance, @NewBalance, @Amount, @PaymentMethod, @PreviousStatus, @NewStatus, @ReceiptReference, @Notes, @CurrencyCode
            );
            SELECT last_insert_rowid();
            """;
        command.Parameters.AddWithValue("@TransactionId", entry.TransactionId);
        command.Parameters.AddWithValue("@StoreCreditAccountId", entry.StoreCreditAccountId);
        command.Parameters.AddWithValue("@PaymentId", entry.PaymentId.HasValue ? entry.PaymentId.Value : DBNull.Value);
        command.Parameters.AddWithValue("@EventType", entry.EventType);
        command.Parameters.AddWithValue("@OccurredAt", entry.OccurredAt.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@ActorGuid", entry.ActorGuid.HasValue ? entry.ActorGuid.Value.ToString("D") : string.Empty);
        command.Parameters.AddWithValue("@ActorName", entry.ActorName);
        command.Parameters.AddWithValue("@PreviousBalance", entry.PreviousBalance.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@NewBalance", entry.NewBalance.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@Amount", entry.Amount.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@PaymentMethod", entry.PaymentMethod.HasValue ? (int)entry.PaymentMethod.Value : DBNull.Value);
        command.Parameters.AddWithValue("@PreviousStatus", (int)entry.PreviousStatus);
        command.Parameters.AddWithValue("@NewStatus", (int)entry.NewStatus);
        command.Parameters.AddWithValue("@ReceiptReference", entry.ReceiptReference);
        command.Parameters.AddWithValue("@Notes", entry.Notes);
        command.Parameters.AddWithValue("@CurrencyCode", entry.CurrencyCode ?? string.Empty);

        var newId = Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
        entry.AssignId(newId);
    }

    /// <inheritdoc />
    public IEnumerable<StoreCreditAuditEntry> GetAuditEntriesByAccountId(int accountId)
    {
        var items = new List<StoreCreditAuditEntry>();
        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = $"""
            SELECT {AuditColumns}
            FROM StoreCreditAuditLogs
            WHERE StoreCreditAccountId = @AccountId
            ORDER BY OccurredAt DESC, Id DESC;
            """;
        command.Parameters.AddWithValue("@AccountId", accountId);

        using var reader = command.ExecuteReader();
        while (reader.Read())
            items.Add(MapAuditEntry(reader));

        return items;
    }

    /// <inheritdoc />
    public IEnumerable<StoreCreditAuditEntry> GetAllAuditEntries()
    {
        var items = new List<StoreCreditAuditEntry>();
        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = $"""
            SELECT {AuditColumns}
            FROM StoreCreditAuditLogs
            ORDER BY OccurredAt DESC, Id DESC;
            """;

        using var reader = command.ExecuteReader();
        while (reader.Read())
            items.Add(MapAuditEntry(reader));

        return items;
    }

    /// <inheritdoc />
    public StoreCreditAuditEntry? GetAuditEntryByTransactionId(string transactionId)
    {
        if (string.IsNullOrWhiteSpace(transactionId))
            return null;

        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = $"""
            SELECT {AuditColumns}
            FROM StoreCreditAuditLogs
            WHERE TransactionId = @TransactionId
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("@TransactionId", transactionId.Trim());

        using var reader = command.ExecuteReader();
        return reader.Read() ? MapAuditEntry(reader) : null;
    }

    /// <inheritdoc />
    public void AddStockMovementLink(int storeCreditAccountId, int exitMovementId, int productId, int quantity)
    {
        if (storeCreditAccountId <= 0)
            throw new ArgumentOutOfRangeException(nameof(storeCreditAccountId));
        if (exitMovementId <= 0)
            throw new ArgumentOutOfRangeException(nameof(exitMovementId));
        if (productId <= 0)
            throw new ArgumentOutOfRangeException(nameof(productId));
        if (quantity <= 0)
            throw new ArgumentOutOfRangeException(nameof(quantity));

        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = """
            INSERT INTO StoreCreditStockMovements (
                StoreCreditAccountId, ExitMovementId, ProductId, Quantity, RestoredMovementId, RestoredAt
            )
            VALUES (
                @StoreCreditAccountId, @ExitMovementId, @ProductId, @Quantity, NULL, ''
            );
            """;
        command.Parameters.AddWithValue("@StoreCreditAccountId", storeCreditAccountId);
        command.Parameters.AddWithValue("@ExitMovementId", exitMovementId);
        command.Parameters.AddWithValue("@ProductId", productId);
        command.Parameters.AddWithValue("@Quantity", quantity);
        command.ExecuteNonQuery();
    }

    /// <inheritdoc />
    public IReadOnlyList<StoreCreditStockMovementLink> GetStockMovementLinksByAccountId(int storeCreditAccountId)
    {
        if (storeCreditAccountId <= 0)
            return Array.Empty<StoreCreditStockMovementLink>();

        var items = new List<StoreCreditStockMovementLink>();
        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = """
            SELECT Id, StoreCreditAccountId, ExitMovementId, ProductId, Quantity, RestoredMovementId, RestoredAt
            FROM StoreCreditStockMovements
            WHERE StoreCreditAccountId = @AccountId
            ORDER BY Id ASC;
            """;
        command.Parameters.AddWithValue("@AccountId", storeCreditAccountId);

        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var restoredMovementId = reader.IsDBNull(5) ? (int?)null : reader.GetInt32(5);
            var restoredAtText = reader.IsDBNull(6) ? string.Empty : reader.GetString(6);
            DateTime? restoredAt = DateTime.TryParse(restoredAtText, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed)
                ? parsed
                : null;

            items.Add(new StoreCreditStockMovementLink(
                Id: reader.GetInt32(0),
                StoreCreditAccountId: reader.GetInt32(1),
                ExitMovementId: reader.GetInt32(2),
                ProductId: reader.GetInt32(3),
                Quantity: reader.GetInt32(4),
                RestoredMovementId: restoredMovementId,
                RestoredAt: restoredAt));
        }

        return items;
    }

    /// <inheritdoc />
    public IReadOnlySet<int> GetCancelledSaleMovementIds()
    {
        var ids = new HashSet<int>();
        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = """
            SELECT MovementId
            FROM StoreCreditAccounts
            WHERE Status = @Cancelled AND MovementId IS NOT NULL AND MovementId > 0
            UNION
            SELECT l.ExitMovementId
            FROM StoreCreditStockMovements l
            INNER JOIN StoreCreditAccounts a ON a.Id = l.StoreCreditAccountId
            WHERE a.Status = @Cancelled AND l.ExitMovementId > 0;
            """;
        command.Parameters.AddWithValue("@Cancelled", (int)StoreCreditStatus.Cancelled);

        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            ids.Add(reader.GetInt32(0));
        }

        return ids;
    }

    /// <inheritdoc />
    public bool TryMarkStockMovementRestored(int linkId, int restoredMovementId, DateTime restoredAt)
    {
        if (linkId <= 0 || restoredMovementId <= 0)
            return false;

        using var lease = _context.AcquireConnection();
        using var command = lease.CreateCommand();
        command.CommandText = """
            UPDATE StoreCreditStockMovements
            SET RestoredMovementId = @RestoredMovementId,
                RestoredAt = @RestoredAt
            WHERE Id = @Id AND RestoredMovementId IS NULL;
            """;
        command.Parameters.AddWithValue("@Id", linkId);
        command.Parameters.AddWithValue("@RestoredMovementId", restoredMovementId);
        command.Parameters.AddWithValue("@RestoredAt", restoredAt.ToString("O", CultureInfo.InvariantCulture));
        return command.ExecuteNonQuery() == 1;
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
                        CustomerCreditBalance = @CustomerCreditBalance,
                        SubtotalAmount = @SubtotalAmount,
                        FinancingAmount = @FinancingAmount,
                        TotalFinancedAmount = @TotalFinancedAmount,
                        CurrencyCode = @CurrencyCode
                    WHERE Id = @Id;
                    """;
                command.Parameters.AddWithValue("@Id", account.Id);
                command.Parameters.AddWithValue("@OriginalAmount", account.OriginalAmount.ToString(CultureInfo.InvariantCulture));
                command.Parameters.AddWithValue("@PaidAmount", account.PaidAmount.ToString(CultureInfo.InvariantCulture));
                command.Parameters.AddWithValue("@CustomerCreditBalance", account.CustomerCreditBalance.ToString(CultureInfo.InvariantCulture));
                command.Parameters.AddWithValue("@SubtotalAmount", account.SubtotalAmount.HasValue ? account.SubtotalAmount.Value.ToString(CultureInfo.InvariantCulture) : DBNull.Value);
                command.Parameters.AddWithValue("@FinancingAmount", account.FinancingAmount.ToString(CultureInfo.InvariantCulture));
                command.Parameters.AddWithValue("@TotalFinancedAmount", account.TotalFinancedAmount.HasValue ? account.TotalFinancedAmount.Value.ToString(CultureInfo.InvariantCulture) : DBNull.Value);
                command.Parameters.AddWithValue("@CurrencyCode", account.CurrencyCode ?? string.Empty);
                command.ExecuteNonQuery();
            }

            foreach (var payment in paymentList)
            {
                using var command = lease.CreateCommand();
                command.CommandText = """
                    UPDATE StoreCreditPayments SET
                        Amount = @Amount,
                        TenderedAmount = @TenderedAmount,
                        ExcessAmount = @ExcessAmount,
                        CurrencyCode = @CurrencyCode
                    WHERE Id = @Id;
                    """;
                command.Parameters.AddWithValue("@Id", payment.Id);
                command.Parameters.AddWithValue("@Amount", payment.Amount.ToString(CultureInfo.InvariantCulture));
                command.Parameters.AddWithValue("@TenderedAmount", payment.TenderedAmount.ToString(CultureInfo.InvariantCulture));
                command.Parameters.AddWithValue("@ExcessAmount", payment.ExcessAmount.ToString(CultureInfo.InvariantCulture));
                command.Parameters.AddWithValue("@CurrencyCode", payment.CurrencyCode ?? string.Empty);
                command.ExecuteNonQuery();
            }
        });
    }

    private static DateTime? ParseCalendarDate(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        if (DateTime.TryParseExact(raw.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dateOnly))
            return DateTime.SpecifyKind(dateOnly.Date, DateTimeKind.Unspecified);

        // Backward compatibility for legacy rows persisted with full ISO-8601 offsets.
        if (DateTimeOffset.TryParse(raw.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var legacyOffset))
            return DateTime.SpecifyKind(legacyOffset.Date, DateTimeKind.Unspecified);

        return DateTime.TryParse(raw.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var fallback)
            ? DateTime.SpecifyKind(fallback.Date, DateTimeKind.Unspecified)
            : null;
    }

    private static bool IsUniqueConstraintViolation(SqliteException ex) =>
        ex.SqliteExtendedErrorCode == SqliteConstraintUniqueExtendedErrorCode
        || (ex.SqliteErrorCode == SqliteConstraintErrorCode
            && ex.Message.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase));

    private static StoreCreditAccount MapAccount(SqliteDataReader reader)
    {
        var movementId = reader.IsDBNull(4) ? (int?)null : reader.GetInt32(4);
        var dispatchId = reader.IsDBNull(5) ? (int?)null : reader.GetInt32(5);
        var dueDateText = reader.GetString(11);
        DateTime? dueDate = ParseCalendarDate(dueDateText);
        var guidText = reader.GetString(14);
        Guid? createdByGuid = Guid.TryParse(guidText, out var parsedGuid) ? parsedGuid : null;

        var settledAtText = reader.IsDBNull(19) ? string.Empty : reader.GetString(19);
        DateTime? settledAt = DateTime.TryParse(settledAtText, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsedSettled)
            ? parsedSettled
            : null;
        var creditBalanceText = reader.IsDBNull(20) ? "0" : reader.GetString(20);
        var creditBalance = decimal.TryParse(creditBalanceText, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsedBalance)
            ? parsedBalance
            : 0m;
        var version = reader.IsDBNull(21) ? 1 : reader.GetInt32(21);
        int? customerId = reader.FieldCount > 22 && !reader.IsDBNull(22) ? reader.GetInt32(22) : null;
        decimal? subtotalAmount = reader.FieldCount > 23 && !reader.IsDBNull(23) && decimal.TryParse(reader.GetString(23), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsedSubtotal)
            ? parsedSubtotal
            : null;
        var financingPercent = reader.FieldCount > 24 && !reader.IsDBNull(24) && decimal.TryParse(reader.GetString(24), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsedFinPct)
            ? parsedFinPct
            : 0m;
        var financingAmount = reader.FieldCount > 25 && !reader.IsDBNull(25) && decimal.TryParse(reader.GetString(25), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsedFinAmt)
            ? parsedFinAmt
            : 0m;
        decimal? totalFinancedAmount = reader.FieldCount > 26 && !reader.IsDBNull(26) && decimal.TryParse(reader.GetString(26), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsedTotalFin)
            ? parsedTotalFin
            : null;
        var isLegacyManual = reader.FieldCount > 27 && !reader.IsDBNull(27) && reader.GetInt32(27) == 1;
        var operationId = reader.FieldCount > 28 && !reader.IsDBNull(28) ? reader.GetString(28) : string.Empty;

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
            installmentFrequency: reader.IsDBNull(18) ? InstallmentFrequency.Monthly : (InstallmentFrequency)reader.GetInt32(18),
            settledAt: settledAt,
            customerCreditBalance: creditBalance,
            version: version,
            customerId: customerId,
            subtotalAmount: subtotalAmount,
            financingPercent: financingPercent,
            financingAmount: financingAmount,
            totalFinancedAmount: totalFinancedAmount,
            isLegacyManual: isLegacyManual,
            operationId: operationId);
    }

    private static StoreCreditPayment MapPayment(SqliteDataReader reader)
    {
        var guidText = reader.GetString(7);
        Guid? receivedByGuid = Guid.TryParse(guidText, out var parsedGuid) ? parsedGuid : null;
        var amount = decimal.Parse(reader.GetString(3), CultureInfo.InvariantCulture);
        var entryKind = reader.IsDBNull(10)
            ? (amount < 0m ? StoreCreditPaymentKind.Refund : StoreCreditPaymentKind.Installment)
            : (StoreCreditPaymentKind)reader.GetInt32(10);
        var operationId = reader.IsDBNull(11) ? string.Empty : reader.GetString(11);
        var reversedPaymentId = reader.IsDBNull(12) ? (int?)null : reader.GetInt32(12);
        var receiptCode = reader.IsDBNull(13) ? string.Empty : reader.GetString(13);
        var tenderedText = reader.IsDBNull(14) ? string.Empty : reader.GetString(14);
        decimal? tendered = decimal.TryParse(tenderedText, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsedTendered)
            ? parsedTendered
            : null;
        var excessText = reader.IsDBNull(15) ? "0" : reader.GetString(15);
        var excess = decimal.TryParse(excessText, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsedExcess)
            ? parsedExcess
            : 0m;
        var overpaymentMode = reader.IsDBNull(16) ? OverpaymentHandlingMode.Reject : (OverpaymentHandlingMode)reader.GetInt32(16);
        var sourceStoreCreditAccountId = reader.FieldCount > 17 && !reader.IsDBNull(17)
            ? (int?)reader.GetInt32(17)
            : null;

        return StoreCreditPayment.Hydrate(
            id: reader.GetInt32(0),
            storeCreditAccountId: reader.GetInt32(1),
            date: DateTime.Parse(reader.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            amount: amount,
            paymentMethod: (PaymentMethodType)reader.GetInt32(4),
            referenceCode: reader.GetString(5),
            notes: reader.GetString(6),
            receivedByGuid: receivedByGuid,
            receivedByName: reader.GetString(8),
            currencyCode: reader.IsDBNull(9) ? string.Empty : reader.GetString(9),
            entryKind: entryKind,
            operationId: operationId,
            reversedPaymentId: reversedPaymentId,
            receiptCode: receiptCode,
            tenderedAmount: tendered,
            excessAmount: excess,
            overpaymentMode: overpaymentMode,
            sourceStoreCreditAccountId: sourceStoreCreditAccountId);
    }

    private static StoreCreditAuditEntry MapAuditEntry(SqliteDataReader reader)
    {
        var paymentId = reader.IsDBNull(3) ? (int?)null : reader.GetInt32(3);
        var guidText = reader.GetString(6);
        Guid? actorGuid = Guid.TryParse(guidText, out var parsedGuid) ? parsedGuid : null;
        PaymentMethodType? paymentMethod = reader.IsDBNull(11) ? null : (PaymentMethodType)reader.GetInt32(11);

        return StoreCreditAuditEntry.Hydrate(
            id: reader.GetInt32(0),
            transactionId: reader.GetString(1),
            storeCreditAccountId: reader.GetInt32(2),
            paymentId: paymentId,
            eventType: reader.GetString(4),
            occurredAt: DateTime.Parse(reader.GetString(5), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            actorGuid: actorGuid,
            actorName: reader.GetString(7),
            previousBalance: decimal.Parse(reader.GetString(8), CultureInfo.InvariantCulture),
            newBalance: decimal.Parse(reader.GetString(9), CultureInfo.InvariantCulture),
            amount: decimal.Parse(reader.GetString(10), CultureInfo.InvariantCulture),
            paymentMethod: paymentMethod,
            previousStatus: (StoreCreditStatus)reader.GetInt32(12),
            newStatus: (StoreCreditStatus)reader.GetInt32(13),
            receiptReference: reader.GetString(14),
            notes: reader.GetString(15),
            currencyCode: reader.IsDBNull(16) ? string.Empty : reader.GetString(16));
    }
}
