using System.Text.Json.Serialization;

namespace TiendaBodegas.Application.DTOs;

/// <summary>
/// Unified audit timeline event attributed to an employee GUID across sales, inventory adjustments, and dispatches.
/// </summary>
public sealed record EmployeeAuditEventDto(
    DateTime Date,
    Guid? ActorGuid,
    string ActorName,
    string Category,
    string ActionLabel,
    string ProductSku,
    string ProductName,
    int QuantityDelta,
    decimal? MonetaryAmount,
    string Reference,
    string Notes)
{
    /// <summary>Gets the structured source event type when available (for example Settlement, Reversal, Cancellation).</summary>
    [JsonIgnore]
    public string? EventType { get; init; }

    /// <summary>Gets the structured transaction identifier when recorded by the source entity.</summary>
    [JsonIgnore]
    public string? TransactionId { get; init; }

    /// <summary>Gets the associated customer name when recorded on the source entity.</summary>
    [JsonIgnore]
    public string? CustomerName { get; init; }

    /// <summary>Gets the human-readable payment method label when available.</summary>
    [JsonIgnore]
    public string? PaymentMethodLabel { get; init; }

    /// <summary>Gets the ISO currency code recorded on the source entity, if any.</summary>
    [JsonIgnore]
    public string? CurrencyCode { get; init; }

    /// <summary>Gets the associated receipt or payment reference code when recorded.</summary>
    [JsonIgnore]
    public string? ReceiptReference { get; init; }

    /// <summary>Gets the raw observation text without concatenated metadata prefixes.</summary>
    [JsonIgnore]
    public string? RawNotes { get; init; }

    /// <summary>Gets the balance before the operation for structured store credit transitions.</summary>
    [JsonIgnore]
    public decimal? PreviousBalance { get; init; }

    /// <summary>Gets the balance after the operation for structured store credit transitions.</summary>
    [JsonIgnore]
    public decimal? NewBalance { get; init; }

    /// <summary>Gets the formatted status before the operation for structured store credit transitions.</summary>
    [JsonIgnore]
    public string? PreviousStatus { get; init; }

    /// <summary>Gets the formatted status after the operation for structured store credit transitions.</summary>
    [JsonIgnore]
    public string? NewStatus { get; init; }

    /// <summary>Gets the stock quantity before the operation for inventory modification records.</summary>
    [JsonIgnore]
    public int? PreviousStock { get; init; }

    /// <summary>Gets the stock quantity after the operation for inventory modification records.</summary>
    [JsonIgnore]
    public int? NewStock { get; init; }

    /// <summary>Gets the associated store credit account identifier when applicable.</summary>
    [JsonIgnore]
    public int? StoreCreditAccountId { get; init; }

    /// <summary>Gets the 8-character uppercase actor GUID code, or <c>-</c> for system actions.</summary>
    public string ShortActorGuid => ActorGuid.HasValue && ActorGuid.Value != Guid.Empty
        ? ActorGuid.Value.ToString("N")[..8].ToUpperInvariant()
        : "-";

    /// <summary>Gets the full canonical GUID string for external audit exports.</summary>
    public string FullActorGuid => ActorGuid.HasValue && ActorGuid.Value != Guid.Empty
        ? ActorGuid.Value.ToString("D")
        : string.Empty;

    /// <summary>Gets the signed quantity delta label (<c>+N</c>, <c>-N</c>, or <c>0</c>).</summary>
    public string SignedDeltaText => QuantityDelta > 0
        ? $"+{QuantityDelta}"
        : QuantityDelta.ToString();

    /// <summary>Gets whether the stock variation is positive.</summary>
    public bool IsPositiveDelta => QuantityDelta > 0;

    /// <summary>Gets whether the stock variation is negative.</summary>
    public bool IsNegativeDelta => QuantityDelta < 0;

    /// <summary>Gets whether this event carries a monetary amount.</summary>
    [JsonIgnore]
    public bool HasMonetaryAmount => MonetaryAmount.HasValue;

    /// <summary>Gets whether this event carries structured before/after balance values.</summary>
    [JsonIgnore]
    public bool HasBalanceTransition => PreviousBalance.HasValue && NewBalance.HasValue;

    /// <summary>Gets whether this event carries structured before/after status values.</summary>
    [JsonIgnore]
    public bool HasStatusTransition => !string.IsNullOrWhiteSpace(PreviousStatus) && !string.IsNullOrWhiteSpace(NewStatus);

    /// <summary>Gets whether this event carries structured before/after stock quantities.</summary>
    [JsonIgnore]
    public bool HasStockTransition => PreviousStock.HasValue && NewStock.HasValue;

    /// <summary>Gets whether this event represents a sensitive operation identifiable from existing audit data.</summary>
    [JsonIgnore]
    public bool IsCriticalOperation => !string.IsNullOrEmpty(CriticalReasonLabel);

    /// <summary>Gets the Spanish critical classification label for sensitive operations, or empty when routine.</summary>
    [JsonIgnore]
    public string CriticalReasonLabel
    {
        get
        {
            if (EventType is not null)
            {
                switch (EventType)
                {
                    case "Cancellation":
                        return "Anulación";
                    case "Reversal":
                        return "Reversión";
                    case "Reactivation":
                        return "Reactivación";
                    case "Refund":
                        return "Reembolso";
                    case "Settlement":
                        return "Liquidación";
                    case "CreditBalanceRefund":
                        return "Devolución saldo";
                    case "UnauthorizedAttempt":
                        return "Intento no autorizado";
                    case "LineSuspended":
                        return "Suspensión crédito";
                    case "LimitReduced":
                        return "Reducción cupo";
                    case "FinancingConfigChanged":
                        return "Cambio financiación";
                    case "RequestRejected":
                        return "Rechazo crédito";
                    case "DelinquencyBlocked":
                        return "Bloqueo mora";
                    case "LimitExceededBlocked":
                        return "Cupo excedido";
                }
            }

            if (string.Equals(ActionLabel, "Suma rápida", StringComparison.OrdinalIgnoreCase)
                || string.Equals(ActionLabel, "Reducción rápida", StringComparison.OrdinalIgnoreCase)
                || (string.Equals(Category, "Inventario", StringComparison.OrdinalIgnoreCase) && QuantityDelta != 0))
            {
                return "Ajuste manual";
            }

            if (string.Equals(ActionLabel, "Envío detenido", StringComparison.OrdinalIgnoreCase))
                return "Envío detenido";

            if (string.Equals(ActionLabel, "Devolución de envío", StringComparison.OrdinalIgnoreCase))
                return "Devolución envío";

            if (ActionLabel.Contains("Elimin", StringComparison.OrdinalIgnoreCase))
                return "Eliminación";

            if (ActionLabel.Contains("Anulación", StringComparison.OrdinalIgnoreCase))
                return "Anulación";

            if (ActionLabel.Contains("Reversión", StringComparison.OrdinalIgnoreCase))
                return "Reversión";

            if (ActionLabel.Contains("Reactivación", StringComparison.OrdinalIgnoreCase))
                return "Reactivación";

            if (ActionLabel.Contains("Reembolso", StringComparison.OrdinalIgnoreCase))
                return "Reembolso";

            if (ActionLabel.Contains("Liquidación", StringComparison.OrdinalIgnoreCase))
                return "Liquidación";

            if (ActionLabel.Contains("Devolución saldo a favor", StringComparison.OrdinalIgnoreCase))
                return "Devolución saldo";

            return string.Empty;
        }
    }

    /// <summary>Gets the semantic visual tone key used to map theme-aware category and alert brushes.</summary>
    [JsonIgnore]
    public string SemanticTone
    {
        get
        {
            if (EventType is "Cancellation" or "Refund" or "UnauthorizedAttempt" or "LineSuspended" or "RequestRejected" or "DelinquencyBlocked" or "LimitExceededBlocked"
                || string.Equals(ActionLabel, "Envío detenido", StringComparison.OrdinalIgnoreCase)
                || string.Equals(ActionLabel, "Devolución de envío", StringComparison.OrdinalIgnoreCase)
                || ActionLabel.Contains("Anulación", StringComparison.OrdinalIgnoreCase)
                || ActionLabel.Contains("Elimin", StringComparison.OrdinalIgnoreCase)
                || ActionLabel.Contains("Reembolso", StringComparison.OrdinalIgnoreCase))
            {
                return "Cancellation";
            }

            if (EventType is "Reversal" or "Reactivation" or "CreditBalanceRefund" or "LimitReduced" or "FinancingConfigChanged"
                || ActionLabel.Contains("Reversión", StringComparison.OrdinalIgnoreCase)
                || ActionLabel.Contains("Reactivación", StringComparison.OrdinalIgnoreCase)
                || ActionLabel.Contains("Devolución saldo a favor", StringComparison.OrdinalIgnoreCase))
            {
                return "Reversal";
            }

            return Category switch
            {
                "Venta" => "Sale",
                "Entrada" => "Entry",
                "Inventario" => "Inventory",
                "Cartera" => "Credit",
                "Envío" => "Dispatch",
                _ => "Neutral"
            };
        }
    }
}
