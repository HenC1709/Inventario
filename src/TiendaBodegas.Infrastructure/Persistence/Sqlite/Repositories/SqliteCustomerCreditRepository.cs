using System.Globalization;
using Microsoft.Data.Sqlite;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Domain.Interfaces;

namespace TiendaBodegas.Infrastructure.Persistence.Sqlite.Repositories;

/// <summary>
/// SQLite-backed repository for customers, owner-governed credit lines, authorization requests,
/// credit sale catalog items, and append-only credit governance audit logs.
/// </summary>
public sealed class SqliteCustomerCreditRepository : ICustomerCreditRepository
{
    private const int SqliteConstraintErrorCode = 19;

    private const string CustomerColumns =
        "Id, CustomerGuid, DocumentType, DocumentNumber, CanonicalDocument, FullName, Phone, Notes, CreatedAtUtc, UpdatedAtUtc, CreatedByGuid, CreatedByName";

    private const string CreditLineColumns =
        "Id, CustomerId, Status, ApprovedLimit, CurrencyCode, ApprovedAtUtc, OwnerGuid, OwnerName, "
        + "ScheduledLimit, ScheduledEffectiveDate, ScheduledByGuid, ScheduledByName, ScheduledRequestedAtUtc, "
        + "SuspendedAtUtc, SuspensionReason, Version, UpdatedAtUtc";

    private const string RequestColumns =
        "Id, CustomerId, RequestKind, Status, RequestedLimit, ApprovedLimit, CurrencyCode, Justification, "
        + "RequestedByGuid, RequestedByName, RequestedAtUtc, ReviewedByGuid, ReviewedByName, ReviewedAtUtc, ReviewNotes";

    private readonly SqliteDataContext _context;

    public SqliteCustomerCreditRepository(SqliteDataContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    public IEnumerable<Customer> GetAllCustomers()
    {
        var items = new List<Customer>();
        using var lease = _context.AcquireConnection();
        using var cmd = lease.CreateCommand();
        cmd.CommandText = $"SELECT {CustomerColumns} FROM Customers ORDER BY FullName COLLATE NOCASE, Id;";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            items.Add(MapCustomer(reader));
        return items;
    }

    public Customer? GetCustomerById(int id)
    {
        if (id <= 0)
            return null;

        using var lease = _context.AcquireConnection();
        using var cmd = lease.CreateCommand();
        cmd.CommandText = $"SELECT {CustomerColumns} FROM Customers WHERE Id = @Id;";
        cmd.Parameters.AddWithValue("@Id", id);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? MapCustomer(reader) : null;
    }

    public Customer? GetCustomerByCanonicalDocument(string canonicalDocument)
    {
        if (string.IsNullOrWhiteSpace(canonicalDocument))
            return null;

        using var lease = _context.AcquireConnection();
        using var cmd = lease.CreateCommand();
        cmd.CommandText = $"SELECT {CustomerColumns} FROM Customers WHERE CanonicalDocument = @Doc COLLATE NOCASE LIMIT 1;";
        cmd.Parameters.AddWithValue("@Doc", canonicalDocument.Trim());
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? MapCustomer(reader) : null;
    }

    public void AddCustomer(Customer customer)
    {
        ArgumentNullException.ThrowIfNull(customer);

        using var lease = _context.AcquireConnection();
        using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Customers (
                CustomerGuid, DocumentType, DocumentNumber, CanonicalDocument, FullName, Phone, Notes,
                CreatedAtUtc, UpdatedAtUtc, CreatedByGuid, CreatedByName
            )
            VALUES (
                @CustomerGuid, @DocumentType, @DocumentNumber, @CanonicalDocument, @FullName, @Phone, @Notes,
                @CreatedAtUtc, @UpdatedAtUtc, @CreatedByGuid, @CreatedByName
            );
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("@CustomerGuid", customer.CustomerGuid.ToString("D"));
        cmd.Parameters.AddWithValue("@DocumentType", (int)customer.DocumentType);
        cmd.Parameters.AddWithValue("@DocumentNumber", customer.DocumentNumber);
        cmd.Parameters.AddWithValue("@CanonicalDocument", customer.CanonicalDocument);
        cmd.Parameters.AddWithValue("@FullName", customer.FullName);
        cmd.Parameters.AddWithValue("@Phone", customer.Phone);
        cmd.Parameters.AddWithValue("@Notes", customer.Notes);
        cmd.Parameters.AddWithValue("@CreatedAtUtc", customer.CreatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@UpdatedAtUtc", customer.UpdatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@CreatedByGuid", customer.CreatedByGuid?.ToString("D") ?? string.Empty);
        cmd.Parameters.AddWithValue("@CreatedByName", customer.CreatedByName);

        try
        {
            customer.AssignId(Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture));
        }
        catch (SqliteException ex) when (IsUniqueViolation(ex))
        {
            throw new InvalidOperationException($"Ya existe un cliente registrado con el documento {customer.CanonicalDocument}.", ex);
        }
    }

    public void UpdateCustomer(Customer customer)
    {
        ArgumentNullException.ThrowIfNull(customer);

        using var lease = _context.AcquireConnection();
        using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            UPDATE Customers
            SET FullName = @FullName,
                Phone = @Phone,
                Notes = @Notes,
                UpdatedAtUtc = @UpdatedAtUtc
            WHERE Id = @Id;
            """;
        cmd.Parameters.AddWithValue("@Id", customer.Id);
        cmd.Parameters.AddWithValue("@FullName", customer.FullName);
        cmd.Parameters.AddWithValue("@Phone", customer.Phone);
        cmd.Parameters.AddWithValue("@Notes", customer.Notes);
        cmd.Parameters.AddWithValue("@UpdatedAtUtc", customer.UpdatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        if (cmd.ExecuteNonQuery() == 0)
            throw new InvalidOperationException($"No se encontró el cliente Id={customer.Id} para actualizar.");
    }

    public IEnumerable<CustomerCreditLine> GetAllCreditLines()
    {
        var items = new List<CustomerCreditLine>();
        using var lease = _context.AcquireConnection();
        using var cmd = lease.CreateCommand();
        cmd.CommandText = $"SELECT {CreditLineColumns} FROM CustomerCreditLines ORDER BY UpdatedAtUtc DESC, Id DESC;";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            items.Add(MapCreditLine(reader));
        return items;
    }

    public CustomerCreditLine? GetCreditLineByCustomerId(int customerId)
    {
        if (customerId <= 0)
            return null;

        using var lease = _context.AcquireConnection();
        using var cmd = lease.CreateCommand();
        cmd.CommandText = $"SELECT {CreditLineColumns} FROM CustomerCreditLines WHERE CustomerId = @CustomerId LIMIT 1;";
        cmd.Parameters.AddWithValue("@CustomerId", customerId);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? MapCreditLine(reader) : null;
    }

    public CustomerCreditLine? GetCreditLineById(int id)
    {
        if (id <= 0)
            return null;

        using var lease = _context.AcquireConnection();
        using var cmd = lease.CreateCommand();
        cmd.CommandText = $"SELECT {CreditLineColumns} FROM CustomerCreditLines WHERE Id = @Id;";
        cmd.Parameters.AddWithValue("@Id", id);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? MapCreditLine(reader) : null;
    }

    public void AddCreditLine(CustomerCreditLine line)
    {
        ArgumentNullException.ThrowIfNull(line);

        using var lease = _context.AcquireConnection();
        using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            INSERT INTO CustomerCreditLines (
                CustomerId, Status, ApprovedLimit, CurrencyCode, ApprovedAtUtc, OwnerGuid, OwnerName,
                ScheduledLimit, ScheduledEffectiveDate, ScheduledByGuid, ScheduledByName, ScheduledRequestedAtUtc,
                SuspendedAtUtc, SuspensionReason, Version, UpdatedAtUtc
            )
            VALUES (
                @CustomerId, @Status, @ApprovedLimit, @CurrencyCode, @ApprovedAtUtc, @OwnerGuid, @OwnerName,
                @ScheduledLimit, @ScheduledEffectiveDate, @ScheduledByGuid, @ScheduledByName, @ScheduledRequestedAtUtc,
                @SuspendedAtUtc, @SuspensionReason, @Version, @UpdatedAtUtc
            );
            SELECT last_insert_rowid();
            """;
        BindCreditLineParams(cmd, line);

        try
        {
            line.AssignId(Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture));
            line.SyncPersistedVersion();
        }
        catch (SqliteException ex) when (IsUniqueViolation(ex))
        {
            throw new InvalidOperationException("El cliente ya cuenta con una línea de crédito registrada.", ex);
        }
    }

    public void UpdateCreditLine(CustomerCreditLine line)
    {
        ArgumentNullException.ThrowIfNull(line);

        using var lease = _context.AcquireConnection();
        using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            UPDATE CustomerCreditLines
            SET Status = @Status,
                ApprovedLimit = @ApprovedLimit,
                CurrencyCode = @CurrencyCode,
                ApprovedAtUtc = @ApprovedAtUtc,
                OwnerGuid = @OwnerGuid,
                OwnerName = @OwnerName,
                ScheduledLimit = @ScheduledLimit,
                ScheduledEffectiveDate = @ScheduledEffectiveDate,
                ScheduledByGuid = @ScheduledByGuid,
                ScheduledByName = @ScheduledByName,
                ScheduledRequestedAtUtc = @ScheduledRequestedAtUtc,
                SuspendedAtUtc = @SuspendedAtUtc,
                SuspensionReason = @SuspensionReason,
                Version = @Version,
                UpdatedAtUtc = @UpdatedAtUtc
            WHERE Id = @Id AND Version = @ExpectedVersion;
            """;
        cmd.Parameters.AddWithValue("@Id", line.Id);
        cmd.Parameters.AddWithValue("@ExpectedVersion", line.ExpectedVersion);
        BindCreditLineParams(cmd, line);

        if (cmd.ExecuteNonQuery() == 0)
            throw new InvalidOperationException("La línea de crédito fue modificada por otra operación simultánea. Recargue e intente nuevamente.");

        line.SyncPersistedVersion();
    }

    public IEnumerable<CreditAuthorizationRequest> GetRequests(CreditRequestStatus? status = null, int? customerId = null)
    {
        var items = new List<CreditAuthorizationRequest>();
        using var lease = _context.AcquireConnection();
        using var cmd = lease.CreateCommand();

        var clauses = new List<string>();
        if (status.HasValue)
        {
            clauses.Add("Status = @Status");
            cmd.Parameters.AddWithValue("@Status", (int)status.Value);
        }
        if (customerId.HasValue)
        {
            clauses.Add("CustomerId = @CustomerId");
            cmd.Parameters.AddWithValue("@CustomerId", customerId.Value);
        }

        var where = clauses.Count > 0 ? $"WHERE {string.Join(" AND ", clauses)}" : string.Empty;
        cmd.CommandText = $"SELECT {RequestColumns} FROM CreditAuthorizationRequests {where} ORDER BY RequestedAtUtc DESC, Id DESC;";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            items.Add(MapRequest(reader));
        return items;
    }

    public CreditAuthorizationRequest? GetRequestById(int id)
    {
        if (id <= 0)
            return null;

        using var lease = _context.AcquireConnection();
        using var cmd = lease.CreateCommand();
        cmd.CommandText = $"SELECT {RequestColumns} FROM CreditAuthorizationRequests WHERE Id = @Id;";
        cmd.Parameters.AddWithValue("@Id", id);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? MapRequest(reader) : null;
    }

    public CreditAuthorizationRequest? GetPendingRequestByCustomerId(int customerId)
    {
        if (customerId <= 0)
            return null;

        using var lease = _context.AcquireConnection();
        using var cmd = lease.CreateCommand();
        cmd.CommandText = $"SELECT {RequestColumns} FROM CreditAuthorizationRequests WHERE CustomerId = @CustomerId AND Status = 0 LIMIT 1;";
        cmd.Parameters.AddWithValue("@CustomerId", customerId);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? MapRequest(reader) : null;
    }

    public void AddRequest(CreditAuthorizationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var lease = _context.AcquireConnection();
        using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            INSERT INTO CreditAuthorizationRequests (
                CustomerId, RequestKind, Status, RequestedLimit, ApprovedLimit, CurrencyCode, Justification,
                RequestedByGuid, RequestedByName, RequestedAtUtc, ReviewedByGuid, ReviewedByName, ReviewedAtUtc, ReviewNotes
            )
            VALUES (
                @CustomerId, @RequestKind, @Status, @RequestedLimit, @ApprovedLimit, @CurrencyCode, @Justification,
                @RequestedByGuid, @RequestedByName, @RequestedAtUtc, @ReviewedByGuid, @ReviewedByName, @ReviewedAtUtc, @ReviewNotes
            );
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("@CustomerId", request.CustomerId);
        cmd.Parameters.AddWithValue("@RequestKind", (int)request.RequestKind);
        cmd.Parameters.AddWithValue("@Status", (int)request.Status);
        cmd.Parameters.AddWithValue("@RequestedLimit", request.RequestedLimit.ToString(CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@ApprovedLimit", request.ApprovedLimit.HasValue ? request.ApprovedLimit.Value.ToString(CultureInfo.InvariantCulture) : DBNull.Value);
        cmd.Parameters.AddWithValue("@CurrencyCode", request.CurrencyCode);
        cmd.Parameters.AddWithValue("@Justification", request.Justification);
        cmd.Parameters.AddWithValue("@RequestedByGuid", request.RequestedByGuid.ToString("D"));
        cmd.Parameters.AddWithValue("@RequestedByName", request.RequestedByName);
        cmd.Parameters.AddWithValue("@RequestedAtUtc", request.RequestedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@ReviewedByGuid", request.ReviewedByGuid?.ToString("D") ?? string.Empty);
        cmd.Parameters.AddWithValue("@ReviewedByName", request.ReviewedByName);
        cmd.Parameters.AddWithValue("@ReviewedAtUtc", request.ReviewedAtUtc.HasValue ? request.ReviewedAtUtc.Value.ToString("O", CultureInfo.InvariantCulture) : string.Empty);
        cmd.Parameters.AddWithValue("@ReviewNotes", request.ReviewNotes);

        try
        {
            request.AssignId(Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture));
        }
        catch (SqliteException ex) when (IsUniqueViolation(ex))
        {
            throw new InvalidOperationException("Este cliente ya tiene una solicitud de crédito pendiente de revisión por el propietario.", ex);
        }
    }

    public void UpdateRequest(CreditAuthorizationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var lease = _context.AcquireConnection();
        using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            UPDATE CreditAuthorizationRequests
            SET Status = @Status,
                ApprovedLimit = @ApprovedLimit,
                ReviewedByGuid = @ReviewedByGuid,
                ReviewedByName = @ReviewedByName,
                ReviewedAtUtc = @ReviewedAtUtc,
                ReviewNotes = @ReviewNotes
            WHERE Id = @Id;
            """;
        cmd.Parameters.AddWithValue("@Id", request.Id);
        cmd.Parameters.AddWithValue("@Status", (int)request.Status);
        cmd.Parameters.AddWithValue("@ApprovedLimit", request.ApprovedLimit.HasValue ? request.ApprovedLimit.Value.ToString(CultureInfo.InvariantCulture) : DBNull.Value);
        cmd.Parameters.AddWithValue("@ReviewedByGuid", request.ReviewedByGuid?.ToString("D") ?? string.Empty);
        cmd.Parameters.AddWithValue("@ReviewedByName", request.ReviewedByName);
        cmd.Parameters.AddWithValue("@ReviewedAtUtc", request.ReviewedAtUtc.HasValue ? request.ReviewedAtUtc.Value.ToString("O", CultureInfo.InvariantCulture) : string.Empty);
        cmd.Parameters.AddWithValue("@ReviewNotes", request.ReviewNotes);

        if (cmd.ExecuteNonQuery() == 0)
            throw new InvalidOperationException($"No se encontró la solicitud Id={request.Id} para actualizar.");
    }

    public void AddSaleItems(IEnumerable<StoreCreditSaleItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        using var lease = _context.AcquireConnection();
        foreach (var item in items)
        {
            using var cmd = lease.CreateCommand();
            cmd.CommandText = """
                INSERT INTO StoreCreditSaleItems (
                    StoreCreditAccountId, ProductId, ProductSku, ProductName, IsCombo, Quantity, UnitSalePrice, LineSubtotal, ExitMovementId
                )
                VALUES (
                    @AccountId, @ProductId, @ProductSku, @ProductName, @IsCombo, @Quantity, @UnitSalePrice, @LineSubtotal, @ExitMovementId
                );
                SELECT last_insert_rowid();
                """;
            cmd.Parameters.AddWithValue("@AccountId", item.StoreCreditAccountId);
            cmd.Parameters.AddWithValue("@ProductId", item.ProductId);
            cmd.Parameters.AddWithValue("@ProductSku", item.ProductSku);
            cmd.Parameters.AddWithValue("@ProductName", item.ProductName);
            cmd.Parameters.AddWithValue("@IsCombo", item.IsCombo ? 1 : 0);
            cmd.Parameters.AddWithValue("@Quantity", item.Quantity);
            cmd.Parameters.AddWithValue("@UnitSalePrice", item.UnitSalePrice.ToString(CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("@LineSubtotal", item.LineSubtotal.ToString(CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("@ExitMovementId", item.ExitMovementId);
            item.AssignId(Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture));
        }
    }

    public IReadOnlyList<StoreCreditSaleItem> GetSaleItemsByAccountId(int storeCreditAccountId)
    {
        var items = new List<StoreCreditSaleItem>();
        if (storeCreditAccountId <= 0)
            return items;

        using var lease = _context.AcquireConnection();
        using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            SELECT Id, StoreCreditAccountId, ProductId, ProductSku, ProductName, IsCombo, Quantity, UnitSalePrice, LineSubtotal, ExitMovementId
            FROM StoreCreditSaleItems
            WHERE StoreCreditAccountId = @AccountId
            ORDER BY Id ASC;
            """;
        cmd.Parameters.AddWithValue("@AccountId", storeCreditAccountId);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            items.Add(StoreCreditSaleItem.Hydrate(
                id: reader.GetInt32(0),
                storeCreditAccountId: reader.GetInt32(1),
                productId: reader.GetInt32(2),
                productSku: reader.GetString(3),
                productName: reader.GetString(4),
                isCombo: reader.GetInt32(5) == 1,
                quantity: reader.GetInt32(6),
                unitSalePrice: decimal.Parse(reader.GetString(7), CultureInfo.InvariantCulture),
                lineSubtotal: decimal.Parse(reader.GetString(8), CultureInfo.InvariantCulture),
                exitMovementId: reader.GetInt32(9)));
        }

        return items;
    }

    public IReadOnlyList<StoreCreditSaleItem> GetAllSaleItems()
    {
        var items = new List<StoreCreditSaleItem>();
        using var lease = _context.AcquireConnection();
        using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            SELECT Id, StoreCreditAccountId, ProductId, ProductSku, ProductName, IsCombo, Quantity, UnitSalePrice, LineSubtotal, ExitMovementId
            FROM StoreCreditSaleItems
            ORDER BY Id ASC;
            """;
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            items.Add(StoreCreditSaleItem.Hydrate(
                id: reader.GetInt32(0),
                storeCreditAccountId: reader.GetInt32(1),
                productId: reader.GetInt32(2),
                productSku: reader.GetString(3),
                productName: reader.GetString(4),
                isCombo: reader.GetInt32(5) == 1,
                quantity: reader.GetInt32(6),
                unitSalePrice: decimal.Parse(reader.GetString(7), CultureInfo.InvariantCulture),
                lineSubtotal: decimal.Parse(reader.GetString(8), CultureInfo.InvariantCulture),
                exitMovementId: reader.GetInt32(9)));
        }

        return items;
    }

    public void UpdateCurrencyAmountsRange(
        IEnumerable<CustomerCreditLine> creditLines,
        IEnumerable<CreditAuthorizationRequest> pendingRequests,
        IEnumerable<StoreCreditSaleItem> saleItems)
    {
        ArgumentNullException.ThrowIfNull(creditLines);
        ArgumentNullException.ThrowIfNull(pendingRequests);
        ArgumentNullException.ThrowIfNull(saleItems);

        var lineList = creditLines.ToList();
        var requestList = pendingRequests.ToList();
        var itemList = saleItems.ToList();
        if (lineList.Count == 0 && requestList.Count == 0 && itemList.Count == 0)
            return;

        _context.ExecuteInTransaction(() =>
        {
            using var lease = _context.AcquireConnection();

            foreach (var line in lineList)
            {
                using var cmd = lease.CreateCommand();
                cmd.CommandText = """
                    UPDATE CustomerCreditLines SET
                        ApprovedLimit = @ApprovedLimit,
                        ScheduledLimit = @ScheduledLimit,
                        CurrencyCode = @CurrencyCode
                    WHERE Id = @Id;
                    """;
                cmd.Parameters.AddWithValue("@Id", line.Id);
                cmd.Parameters.AddWithValue("@ApprovedLimit", line.ApprovedLimit.ToString(CultureInfo.InvariantCulture));
                cmd.Parameters.AddWithValue("@ScheduledLimit", line.ScheduledLimit.HasValue ? line.ScheduledLimit.Value.ToString(CultureInfo.InvariantCulture) : DBNull.Value);
                cmd.Parameters.AddWithValue("@CurrencyCode", line.CurrencyCode);
                cmd.ExecuteNonQuery();
            }

            foreach (var req in requestList)
            {
                if (req.Status != CreditRequestStatus.Pending)
                    continue;

                using var cmd = lease.CreateCommand();
                cmd.CommandText = """
                    UPDATE CreditAuthorizationRequests SET
                        RequestedLimit = @RequestedLimit,
                        CurrencyCode = @CurrencyCode
                    WHERE Id = @Id AND Status = 0;
                    """;
                cmd.Parameters.AddWithValue("@Id", req.Id);
                cmd.Parameters.AddWithValue("@RequestedLimit", req.RequestedLimit.ToString(CultureInfo.InvariantCulture));
                cmd.Parameters.AddWithValue("@CurrencyCode", req.CurrencyCode);
                cmd.ExecuteNonQuery();
            }

            foreach (var item in itemList)
            {
                using var cmd = lease.CreateCommand();
                cmd.CommandText = """
                    UPDATE StoreCreditSaleItems SET
                        UnitSalePrice = @UnitSalePrice,
                        LineSubtotal = @LineSubtotal
                    WHERE Id = @Id;
                    """;
                cmd.Parameters.AddWithValue("@Id", item.Id);
                cmd.Parameters.AddWithValue("@UnitSalePrice", item.UnitSalePrice.ToString(CultureInfo.InvariantCulture));
                cmd.Parameters.AddWithValue("@LineSubtotal", item.LineSubtotal.ToString(CultureInfo.InvariantCulture));
                cmd.ExecuteNonQuery();
            }
        });
    }

    public void AddGovernanceAuditLog(CreditGovernanceAuditLog log)
    {
        ArgumentNullException.ThrowIfNull(log);

        using var lease = _context.AcquireConnection();
        using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            INSERT INTO CreditGovernanceAuditLogs (
                EventGuid, OccurredAtUtc, EventType, CustomerId, CreditLineId, RequestId, StoreCreditAccountId,
                ActorGuid, ActorName, ActorRole, PreviousValueJson, NewValueJson, CurrencyCode, Notes
            )
            VALUES (
                @EventGuid, @OccurredAtUtc, @EventType, @CustomerId, @CreditLineId, @RequestId, @StoreCreditAccountId,
                @ActorGuid, @ActorName, @ActorRole, @PreviousValueJson, @NewValueJson, @CurrencyCode, @Notes
            );
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("@EventGuid", log.EventGuid.ToString("D"));
        cmd.Parameters.AddWithValue("@OccurredAtUtc", log.OccurredAtUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@EventType", log.EventType);
        cmd.Parameters.AddWithValue("@CustomerId", log.CustomerId.HasValue ? log.CustomerId.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("@CreditLineId", log.CreditLineId.HasValue ? log.CreditLineId.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("@RequestId", log.RequestId.HasValue ? log.RequestId.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("@StoreCreditAccountId", log.StoreCreditAccountId.HasValue ? log.StoreCreditAccountId.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("@ActorGuid", log.ActorGuid?.ToString("D") ?? string.Empty);
        cmd.Parameters.AddWithValue("@ActorName", log.ActorName);
        cmd.Parameters.AddWithValue("@ActorRole", log.ActorRole);
        cmd.Parameters.AddWithValue("@PreviousValueJson", log.PreviousValueJson);
        cmd.Parameters.AddWithValue("@NewValueJson", log.NewValueJson);
        cmd.Parameters.AddWithValue("@CurrencyCode", log.CurrencyCode);
        cmd.Parameters.AddWithValue("@Notes", log.Notes);
        log.AssignId(Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture));
    }

    public IReadOnlyList<CreditGovernanceAuditLog> GetGovernanceAuditLogs(int? customerId = null, DateTime? fromUtc = null, DateTime? toUtc = null)
    {
        var items = new List<CreditGovernanceAuditLog>();
        using var lease = _context.AcquireConnection();
        using var cmd = lease.CreateCommand();
        var clauses = new List<string>();
        if (customerId.HasValue)
        {
            clauses.Add("CustomerId = @CustomerId");
            cmd.Parameters.AddWithValue("@CustomerId", customerId.Value);
        }
        if (fromUtc.HasValue)
        {
            clauses.Add("OccurredAtUtc >= @FromUtc");
            cmd.Parameters.AddWithValue("@FromUtc", fromUtc.Value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
        }
        if (toUtc.HasValue)
        {
            clauses.Add("OccurredAtUtc <= @ToUtc");
            cmd.Parameters.AddWithValue("@ToUtc", toUtc.Value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
        }

        var where = clauses.Count > 0 ? $"WHERE {string.Join(" AND ", clauses)}" : string.Empty;
        cmd.CommandText = $"""
            SELECT Id, EventGuid, OccurredAtUtc, EventType, CustomerId, CreditLineId, RequestId, StoreCreditAccountId,
                   ActorGuid, ActorName, ActorRole, PreviousValueJson, NewValueJson, CurrencyCode, Notes
            FROM CreditGovernanceAuditLogs
            {where}
            ORDER BY OccurredAtUtc DESC, Id DESC;
            """;

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var actorGuidRaw = reader.IsDBNull(8) ? string.Empty : reader.GetString(8);
            Guid? actorGuid = Guid.TryParse(actorGuidRaw, out var parsedActor) && parsedActor != Guid.Empty ? parsedActor : null;
            items.Add(CreditGovernanceAuditLog.Hydrate(
                id: reader.GetInt32(0),
                eventGuid: Guid.Parse(reader.GetString(1)),
                occurredAtUtc: ParseIso(reader.GetString(2)),
                eventType: reader.GetString(3),
                customerId: reader.IsDBNull(4) ? null : reader.GetInt32(4),
                creditLineId: reader.IsDBNull(5) ? null : reader.GetInt32(5),
                requestId: reader.IsDBNull(6) ? null : reader.GetInt32(6),
                storeCreditAccountId: reader.IsDBNull(7) ? null : reader.GetInt32(7),
                actorGuid: actorGuid,
                actorName: reader.GetString(9),
                actorRole: reader.GetString(10),
                previousValueJson: reader.GetString(11),
                newValueJson: reader.GetString(12),
                currencyCode: reader.GetString(13),
                notes: reader.GetString(14)));
        }

        return items;
    }

    private static void BindCreditLineParams(SqliteCommand cmd, CustomerCreditLine line)
    {
        cmd.Parameters.AddWithValue("@CustomerId", line.CustomerId);
        cmd.Parameters.AddWithValue("@Status", (int)line.Status);
        cmd.Parameters.AddWithValue("@ApprovedLimit", line.ApprovedLimit.ToString(CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@CurrencyCode", line.CurrencyCode);
        cmd.Parameters.AddWithValue("@ApprovedAtUtc", line.ApprovedAtUtc.HasValue ? line.ApprovedAtUtc.Value.ToString("O", CultureInfo.InvariantCulture) : string.Empty);
        cmd.Parameters.AddWithValue("@OwnerGuid", line.OwnerGuid?.ToString("D") ?? string.Empty);
        cmd.Parameters.AddWithValue("@OwnerName", line.OwnerName);
        cmd.Parameters.AddWithValue("@ScheduledLimit", line.ScheduledLimit.HasValue ? line.ScheduledLimit.Value.ToString(CultureInfo.InvariantCulture) : DBNull.Value);
        cmd.Parameters.AddWithValue("@ScheduledEffectiveDate", line.ScheduledEffectiveDate.HasValue ? line.ScheduledEffectiveDate.Value.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : string.Empty);
        cmd.Parameters.AddWithValue("@ScheduledByGuid", line.ScheduledByGuid?.ToString("D") ?? string.Empty);
        cmd.Parameters.AddWithValue("@ScheduledByName", line.ScheduledByName);
        cmd.Parameters.AddWithValue("@ScheduledRequestedAtUtc", line.ScheduledRequestedAtUtc.HasValue ? line.ScheduledRequestedAtUtc.Value.ToString("O", CultureInfo.InvariantCulture) : string.Empty);
        cmd.Parameters.AddWithValue("@SuspendedAtUtc", line.SuspendedAtUtc.HasValue ? line.SuspendedAtUtc.Value.ToString("O", CultureInfo.InvariantCulture) : string.Empty);
        cmd.Parameters.AddWithValue("@SuspensionReason", line.SuspensionReason);
        cmd.Parameters.AddWithValue("@Version", line.Version);
        cmd.Parameters.AddWithValue("@UpdatedAtUtc", line.UpdatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
    }

    private static Customer MapCustomer(SqliteDataReader r)
    {
        var createdByRaw = r.IsDBNull(10) ? string.Empty : r.GetString(10);
        Guid? createdByGuid = Guid.TryParse(createdByRaw, out var parsed) && parsed != Guid.Empty ? parsed : null;
        return Customer.Hydrate(
            id: r.GetInt32(0),
            customerGuid: Guid.Parse(r.GetString(1)),
            documentType: (CustomerDocumentType)r.GetInt32(2),
            documentNumber: r.GetString(3),
            canonicalDocument: r.GetString(4),
            fullName: r.GetString(5),
            phone: r.GetString(6),
            notes: r.GetString(7),
            createdAtUtc: ParseIso(r.GetString(8)),
            updatedAtUtc: ParseIso(r.GetString(9)),
            createdByGuid: createdByGuid,
            createdByName: r.GetString(11));
    }

    private static CustomerCreditLine MapCreditLine(SqliteDataReader r)
    {
        return CustomerCreditLine.Hydrate(
            id: r.GetInt32(0),
            customerId: r.GetInt32(1),
            status: (CreditLineStatus)r.GetInt32(2),
            approvedLimit: decimal.Parse(r.GetString(3), CultureInfo.InvariantCulture),
            currencyCode: r.GetString(4),
            approvedAtUtc: ParseNullableIso(r.GetString(5)),
            ownerGuid: ParseNullableGuid(r.GetString(6)),
            ownerName: r.GetString(7),
            scheduledLimit: r.IsDBNull(8) ? null : decimal.Parse(r.GetString(8), CultureInfo.InvariantCulture),
            scheduledEffectiveDate: ParseNullableDate(r.GetString(9)),
            scheduledByGuid: ParseNullableGuid(r.GetString(10)),
            scheduledByName: r.GetString(11),
            scheduledRequestedAtUtc: ParseNullableIso(r.GetString(12)),
            suspendedAtUtc: ParseNullableIso(r.GetString(13)),
            suspensionReason: r.GetString(14),
            version: r.GetInt32(15),
            updatedAtUtc: ParseIso(r.GetString(16)));
    }

    private static CreditAuthorizationRequest MapRequest(SqliteDataReader r)
    {
        return CreditAuthorizationRequest.Hydrate(
            id: r.GetInt32(0),
            customerId: r.GetInt32(1),
            requestKind: (CreditRequestKind)r.GetInt32(2),
            status: (CreditRequestStatus)r.GetInt32(3),
            requestedLimit: decimal.Parse(r.GetString(4), CultureInfo.InvariantCulture),
            approvedLimit: r.IsDBNull(5) ? null : decimal.Parse(r.GetString(5), CultureInfo.InvariantCulture),
            currencyCode: r.GetString(6),
            justification: r.GetString(7),
            requestedByGuid: Guid.Parse(r.GetString(8)),
            requestedByName: r.GetString(9),
            requestedAtUtc: ParseIso(r.GetString(10)),
            reviewedByGuid: ParseNullableGuid(r.GetString(11)),
            reviewedByName: r.GetString(12),
            reviewedAtUtc: ParseNullableIso(r.GetString(13)),
            reviewNotes: r.GetString(14));
    }

    private static DateTime ParseIso(string raw) =>
        DateTime.Parse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private static DateTime? ParseNullableIso(string? raw) =>
        string.IsNullOrWhiteSpace(raw) ? null : ParseIso(raw);

    private static DateTime? ParseNullableDate(string? raw) =>
        string.IsNullOrWhiteSpace(raw)
            ? null
            : DateTime.TryParseExact(raw.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                ? DateTime.SpecifyKind(d.Date, DateTimeKind.Unspecified)
                : ParseIso(raw).Date;

    private static Guid? ParseNullableGuid(string? raw) =>
        Guid.TryParse(raw, out var g) && g != Guid.Empty ? g : null;

    private static bool IsUniqueViolation(SqliteException ex) =>
        ex.SqliteErrorCode == SqliteConstraintErrorCode
        && ex.Message.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase);
}
