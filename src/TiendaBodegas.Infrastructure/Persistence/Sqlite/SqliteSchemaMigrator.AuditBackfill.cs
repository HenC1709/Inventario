using System.Globalization;
using Microsoft.Data.Sqlite;

namespace TiendaBodegas.Infrastructure.Persistence.Sqlite;

public static partial class SqliteSchemaMigrator
{
    private static void BackfillLegacyStoreCreditAuditLogs(SqliteConnection connection, SqliteTransaction transaction)
    {
        var accountsWithCreation = new HashSet<int>();
        var accountsWithCancellation = new HashSet<int>();
        var auditedPaymentIds = new HashSet<int>();

        using (var existingCmd = connection.CreateCommand())
        {
            existingCmd.Transaction = transaction;
            existingCmd.CommandText = "SELECT StoreCreditAccountId, PaymentId, EventType FROM StoreCreditAuditLogs;";
            using var reader = existingCmd.ExecuteReader();
            while (reader.Read())
            {
                var accountId = reader.GetInt32(0);
                if (!reader.IsDBNull(1))
                    auditedPaymentIds.Add(reader.GetInt32(1));

                var eventType = reader.GetString(2);
                if (string.Equals(eventType, "Creation", StringComparison.OrdinalIgnoreCase))
                    accountsWithCreation.Add(accountId);
                else if (string.Equals(eventType, "Cancellation", StringComparison.OrdinalIgnoreCase)
                         || string.Equals(eventType, "Refund", StringComparison.OrdinalIgnoreCase))
                    accountsWithCancellation.Add(accountId);
            }
        }

        var accounts = new List<(int Id, decimal OriginalAmount, int Status, string CreatedAt, string UpdatedAt, string ProductSummary, string Notes, string CreatedByGuid, string CreatedByName, string CurrencyCode)>();
        using (var accountsCmd = connection.CreateCommand())
        {
            accountsCmd.Transaction = transaction;
            accountsCmd.CommandText = """
                SELECT Id, OriginalAmount, Status, CreatedAt, UpdatedAt, ProductSummary, Notes, CreatedByGuid, CreatedByName, CurrencyCode
                FROM StoreCreditAccounts
                ORDER BY Id;
                """;
            using var reader = accountsCmd.ExecuteReader();
            while (reader.Read())
            {
                accounts.Add((
                    reader.GetInt32(0),
                    decimal.Parse(reader.GetString(1), CultureInfo.InvariantCulture),
                    reader.GetInt32(2),
                    reader.GetString(3),
                    reader.GetString(4),
                    reader.GetString(5),
                    reader.GetString(6),
                    reader.GetString(7),
                    reader.GetString(8),
                    reader.IsDBNull(9) ? string.Empty : reader.GetString(9)));
            }
        }

        foreach (var account in accounts)
        {
            if (!accountsWithCreation.Contains(account.Id))
            {
                InsertBackfillAuditRow(
                    connection,
                    transaction,
                    transactionId: $"MIG-CRT-{account.Id}",
                    accountId: account.Id,
                    paymentId: null,
                    eventType: "Creation",
                    occurredAt: account.CreatedAt,
                    actorGuid: account.CreatedByGuid,
                    actorName: account.CreatedByName,
                    previousBalance: 0m,
                    newBalance: account.OriginalAmount,
                    amount: account.OriginalAmount,
                    paymentMethod: 5,
                    previousStatus: 0,
                    newStatus: 0,
                    receiptReference: $"#CR-{account.Id:0000}",
                    notes: string.IsNullOrWhiteSpace(account.Notes) ? account.ProductSummary : account.Notes,
                    currencyCode: account.CurrencyCode);
            }

            var payments = new List<(int Id, string Date, decimal Amount, int PaymentMethod, string ReferenceCode, string Notes, string ReceivedByGuid, string ReceivedByName, string CurrencyCode, int EntryKind, string ReceiptCode)>();
            using (var payCmd = connection.CreateCommand())
            {
                payCmd.Transaction = transaction;
                payCmd.CommandText = """
                    SELECT Id, Date, Amount, PaymentMethod, ReferenceCode, Notes, ReceivedByGuid, ReceivedByName, CurrencyCode, EntryKind, ReceiptCode
                    FROM StoreCreditPayments
                    WHERE StoreCreditAccountId = @AccountId
                    ORDER BY Date ASC, Id ASC;
                    """;
                payCmd.Parameters.AddWithValue("@AccountId", account.Id);
                using var reader = payCmd.ExecuteReader();
                while (reader.Read())
                {
                    payments.Add((
                        reader.GetInt32(0),
                        reader.GetString(1),
                        decimal.Parse(reader.GetString(2), CultureInfo.InvariantCulture),
                        reader.GetInt32(3),
                        reader.GetString(4),
                        reader.GetString(5),
                        reader.GetString(6),
                        reader.GetString(7),
                        reader.IsDBNull(8) ? account.CurrencyCode : reader.GetString(8),
                        reader.IsDBNull(9) ? 0 : reader.GetInt32(9),
                        reader.IsDBNull(10) ? string.Empty : reader.GetString(10)));
                }
            }

            var runningPaid = 0m;
            var runningStatus = 0; // Open
            foreach (var payment in payments)
            {
                var prevBalance = Math.Max(0m, account.OriginalAmount - runningPaid);
                var prevStatus = runningStatus;
                runningPaid = Math.Clamp(runningPaid + payment.Amount, 0m, account.OriginalAmount);
                var newBalance = Math.Max(0m, account.OriginalAmount - runningPaid);

                int newStatus;
                string eventType;
                if (payment.Amount < 0m)
                {
                    eventType = payment.EntryKind == 2 ? (prevStatus == 1 ? "Reactivation" : "Reversal") : "Refund";
                    newStatus = payment.EntryKind == 2 ? (newBalance > 0m ? 0 : 1) : 2;
                }
                else if (newBalance <= 0m)
                {
                    eventType = "Settlement";
                    newStatus = 1;
                }
                else
                {
                    eventType = "Payment";
                    newStatus = 0;
                }

                runningStatus = newStatus;

                if (auditedPaymentIds.Contains(payment.Id))
                    continue;

                var receiptRef = !string.IsNullOrWhiteSpace(payment.ReceiptCode)
                    ? payment.ReceiptCode
                    : (eventType == "Settlement" ? $"#LIQ-{account.Id:0000}-{payment.Id:0000}" : payment.ReferenceCode);

                InsertBackfillAuditRow(
                    connection,
                    transaction,
                    transactionId: $"MIG-PAY-{payment.Id}",
                    accountId: account.Id,
                    paymentId: payment.Id,
                    eventType: eventType,
                    occurredAt: payment.Date,
                    actorGuid: payment.ReceivedByGuid,
                    actorName: payment.ReceivedByName,
                    previousBalance: prevBalance,
                    newBalance: newBalance,
                    amount: payment.Amount,
                    paymentMethod: payment.PaymentMethod,
                    previousStatus: prevStatus,
                    newStatus: newStatus,
                    receiptReference: receiptRef,
                    notes: payment.Notes,
                    currencyCode: payment.CurrencyCode);
            }

            if (account.Status == 2 && !accountsWithCancellation.Contains(account.Id) && runningStatus != 2)
            {
                var prevBalance = Math.Max(0m, account.OriginalAmount - runningPaid);
                InsertBackfillAuditRow(
                    connection,
                    transaction,
                    transactionId: $"MIG-CAN-{account.Id}",
                    accountId: account.Id,
                    paymentId: null,
                    eventType: "Cancellation",
                    occurredAt: account.UpdatedAt,
                    actorGuid: account.CreatedByGuid,
                    actorName: account.CreatedByName,
                    previousBalance: prevBalance,
                    newBalance: 0m,
                    amount: 0m,
                    paymentMethod: null,
                    previousStatus: runningStatus,
                    newStatus: 2,
                    receiptReference: $"#CR-{account.Id:0000}",
                    notes: account.Notes,
                    currencyCode: account.CurrencyCode);
            }
        }
    }

    private static void InsertBackfillAuditRow(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string transactionId,
        int accountId,
        int? paymentId,
        string eventType,
        string occurredAt,
        string actorGuid,
        string actorName,
        decimal previousBalance,
        decimal newBalance,
        decimal amount,
        int? paymentMethod,
        int previousStatus,
        int newStatus,
        string receiptReference,
        string notes,
        string currencyCode)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            INSERT OR IGNORE INTO StoreCreditAuditLogs (
                TransactionId, StoreCreditAccountId, PaymentId, EventType, OccurredAt, ActorGuid, ActorName,
                PreviousBalance, NewBalance, Amount, PaymentMethod, PreviousStatus, NewStatus, ReceiptReference, Notes, CurrencyCode
            )
            VALUES (
                @TransactionId, @StoreCreditAccountId, @PaymentId, @EventType, @OccurredAt, @ActorGuid, @ActorName,
                @PreviousBalance, @NewBalance, @Amount, @PaymentMethod, @PreviousStatus, @NewStatus, @ReceiptReference, @Notes, @CurrencyCode
            );
            """;
        cmd.Parameters.AddWithValue("@TransactionId", transactionId);
        cmd.Parameters.AddWithValue("@StoreCreditAccountId", accountId);
        cmd.Parameters.AddWithValue("@PaymentId", paymentId.HasValue ? paymentId.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("@EventType", eventType);
        cmd.Parameters.AddWithValue("@OccurredAt", occurredAt);
        cmd.Parameters.AddWithValue("@ActorGuid", actorGuid ?? string.Empty);
        cmd.Parameters.AddWithValue("@ActorName", string.IsNullOrWhiteSpace(actorName) ? "Sistema" : actorName);
        cmd.Parameters.AddWithValue("@PreviousBalance", previousBalance.ToString(CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@NewBalance", newBalance.ToString(CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@Amount", amount.ToString(CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@PaymentMethod", paymentMethod.HasValue ? paymentMethod.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("@PreviousStatus", previousStatus);
        cmd.Parameters.AddWithValue("@NewStatus", newStatus);
        cmd.Parameters.AddWithValue("@ReceiptReference", receiptReference ?? string.Empty);
        cmd.Parameters.AddWithValue("@Notes", notes ?? string.Empty);
        cmd.Parameters.AddWithValue("@CurrencyCode", currencyCode ?? string.Empty);
        cmd.ExecuteNonQuery();
    }
}
