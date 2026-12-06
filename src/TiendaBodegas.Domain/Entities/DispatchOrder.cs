using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.Domain.Entities;

/// <summary>
/// Represents a tracked shipping order with distance/time fee calculation, payment verification status,
/// and stock reservation/restoration lifecycle.
/// </summary>
public class DispatchOrder
{
    public int Id { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }
    public int MovementId { get; private set; }
    public int ProductId { get; private set; }
    public string ProductSku { get; private set; } = string.Empty;
    public string ProductName { get; private set; } = string.Empty;
    public int Quantity { get; private set; }
    public decimal UnitPrice { get; private set; }
    public decimal SubtotalAmount { get; private set; }
    public decimal DistanceKm { get; private set; }
    public int EstimatedMinutes { get; private set; }
    public decimal ShippingFee { get; private set; }
    public decimal TotalAmount { get; private set; }
    public DispatchPaymentMethod PaymentMethod { get; private set; }
    public DispatchStatus Status { get; private set; }
    public string RecipientName { get; private set; } = string.Empty;
    public string DestinationAddress { get; private set; } = string.Empty;
    public string ReferenceCode { get; private set; } = string.Empty;
    public string Notes { get; private set; } = string.Empty;
    public string CreatedBy { get; private set; } = "Sistema";
    public Guid? CreatedByGuid { get; private set; }
    public string ReviewedBy { get; private set; } = string.Empty;
    public Guid? ReviewedByGuid { get; private set; }
    public string ReviewNotes { get; private set; } = string.Empty;
    public bool StockRestored { get; private set; }
    public string OriginChannel { get; private set; } = string.Empty;
    public string PaymentPlatform { get; private set; } = string.Empty;
    public string ProofFilePath { get; private set; } = string.Empty;
    public string CourierName { get; private set; } = string.Empty;
    public bool ShippingPaidByCustomerOnDelivery { get; private set; }
    public PaymentMethodType SalePaymentMethod { get; private set; } = PaymentMethodType.Cash;
    public decimal CommissionPercent { get; private set; }
    public decimal CommissionAmount { get; private set; }
    public bool FeeAddedToCustomer { get; private set; }
    public string CurrencyCode { get; private set; } = string.Empty;

    /// <summary>Gets the amount the store collects on this order (excludes shipping when the customer pays the courier directly).</summary>
    public decimal StoreCollectableAmount =>
        PaymentMethod == DispatchPaymentMethod.CashOnDelivery && ShippingPaidByCustomerOnDelivery
            ? SubtotalAmount
            : TotalAmount;

    /// <summary>Gets the net store payout after commissions, excluding courier-collected COD shipping.</summary>
    public decimal NetAmount
    {
        get
        {
            if (PaymentMethod == DispatchPaymentMethod.CashOnDelivery && ShippingPaidByCustomerOnDelivery)
                return Math.Max(0m, SubtotalAmount - CommissionAmount);

            return FeeAddedToCustomer
                ? SubtotalAmount + ShippingFee
                : Math.Max(0m, TotalAmount - CommissionAmount);
        }
    }

    /// <summary>
    /// Parameterless constructor for serialization/hydration.
    /// </summary>
    public DispatchOrder() { }

    /// <summary>
    /// Initializes a new pending dispatch order with reserved stock.
    /// </summary>
    public DispatchOrder(
        int movementId,
        int productId,
        string productSku,
        string productName,
        int quantity,
        decimal unitPrice,
        decimal distanceKm,
        int estimatedMinutes,
        decimal shippingFee,
        DispatchPaymentMethod paymentMethod,
        string recipientName,
        string destinationAddress,
        string referenceCode = "",
        string notes = "",
        string createdBy = "Sistema",
        DateTime? createdAt = null,
        string originChannel = "",
        string paymentPlatform = "",
        string proofFilePath = "",
        string courierName = "",
        bool shippingPaidByCustomerOnDelivery = false,
        Guid? createdByGuid = null,
        PaymentMethodType? salePaymentMethod = null,
        decimal commissionPercent = 0m,
        decimal commissionAmount = 0m,
        bool feeAddedToCustomer = false,
        string currencyCode = "")
    {
        var now = createdAt ?? DateTime.Now;
        CreatedAt = now;
        UpdatedAt = now;
        MovementId = movementId;
        ProductId = productId;
        ProductSku = (productSku ?? string.Empty).Trim();
        ProductName = (productName ?? string.Empty).Trim();
        Quantity = quantity;
        UnitPrice = unitPrice;
        SubtotalAmount = unitPrice * quantity;
        DistanceKm = Math.Max(0m, distanceKm);
        EstimatedMinutes = Math.Max(0, estimatedMinutes);
        ShippingFee = Math.Max(0m, shippingFee);
        CommissionPercent = Math.Clamp(commissionPercent, 0m, 100m);
        CommissionAmount = Math.Max(0m, commissionAmount);
        FeeAddedToCustomer = feeAddedToCustomer && CommissionAmount > 0m;
        CurrencyCode = string.IsNullOrWhiteSpace(currencyCode) ? string.Empty : currencyCode.Trim().ToUpperInvariant();
        TotalAmount = SubtotalAmount + ShippingFee + (FeeAddedToCustomer ? CommissionAmount : 0m);
        PaymentMethod = paymentMethod;
        Status = DispatchStatus.PendingReview;
        RecipientName = (recipientName ?? string.Empty).Trim();
        DestinationAddress = (destinationAddress ?? string.Empty).Trim();
        ReferenceCode = (referenceCode ?? string.Empty).Trim();
        Notes = (notes ?? string.Empty).Trim();
        CreatedBy = string.IsNullOrWhiteSpace(createdBy) ? "Sistema" : createdBy.Trim();
        CreatedByGuid = createdByGuid.HasValue && createdByGuid.Value != Guid.Empty ? createdByGuid : null;
        OriginChannel = (originChannel ?? string.Empty).Trim();
        PaymentPlatform = (paymentPlatform ?? string.Empty).Trim();
        ProofFilePath = (proofFilePath ?? string.Empty).Trim();
        CourierName = (courierName ?? string.Empty).Trim();
        ShippingPaidByCustomerOnDelivery = paymentMethod == DispatchPaymentMethod.CashOnDelivery && shippingPaidByCustomerOnDelivery;
        SalePaymentMethod = salePaymentMethod
            ?? (paymentMethod == DispatchPaymentMethod.CashOnDelivery ? PaymentMethodType.Cash : PaymentMethodType.Transfer);
    }

    /// <summary>
    /// Hydrates a persisted dispatch order with explicit status and review metadata.
    /// </summary>
    public static DispatchOrder Hydrate(
        int id,
        DateTime createdAt,
        DateTime updatedAt,
        int movementId,
        int productId,
        string productSku,
        string productName,
        int quantity,
        decimal unitPrice,
        decimal subtotalAmount,
        decimal distanceKm,
        int estimatedMinutes,
        decimal shippingFee,
        decimal totalAmount,
        DispatchPaymentMethod paymentMethod,
        DispatchStatus status,
        string recipientName,
        string destinationAddress,
        string referenceCode,
        string notes,
        string createdBy,
        string reviewedBy,
        string reviewNotes,
        bool stockRestored,
        string originChannel = "",
        string paymentPlatform = "",
        string proofFilePath = "",
        string courierName = "",
        bool shippingPaidByCustomerOnDelivery = false,
        Guid? createdByGuid = null,
        Guid? reviewedByGuid = null,
        PaymentMethodType? salePaymentMethod = null,
        decimal commissionPercent = 0m,
        decimal commissionAmount = 0m,
        bool feeAddedToCustomer = false,
        string currencyCode = "")
    {
        var order = new DispatchOrder
        {
            Id = id,
            CreatedAt = createdAt,
            UpdatedAt = updatedAt,
            MovementId = movementId,
            ProductId = productId,
            ProductSku = productSku,
            ProductName = productName,
            Quantity = quantity,
            UnitPrice = unitPrice,
            SubtotalAmount = subtotalAmount,
            DistanceKm = distanceKm,
            EstimatedMinutes = estimatedMinutes,
            ShippingFee = shippingFee,
            TotalAmount = totalAmount,
            PaymentMethod = paymentMethod,
            Status = status,
            RecipientName = recipientName,
            DestinationAddress = destinationAddress,
            ReferenceCode = referenceCode,
            Notes = notes,
            CreatedBy = createdBy,
            CreatedByGuid = createdByGuid.HasValue && createdByGuid.Value != Guid.Empty ? createdByGuid : null,
            ReviewedBy = reviewedBy,
            ReviewedByGuid = reviewedByGuid.HasValue && reviewedByGuid.Value != Guid.Empty ? reviewedByGuid : null,
            ReviewNotes = reviewNotes,
            StockRestored = stockRestored,
            OriginChannel = originChannel,
            PaymentPlatform = paymentPlatform,
            ProofFilePath = proofFilePath,
            CourierName = courierName,
            ShippingPaidByCustomerOnDelivery = shippingPaidByCustomerOnDelivery,
            SalePaymentMethod = salePaymentMethod
                ?? (paymentMethod == DispatchPaymentMethod.CashOnDelivery ? PaymentMethodType.Cash : PaymentMethodType.Transfer),
            CommissionPercent = Math.Clamp(commissionPercent, 0m, 100m),
            CommissionAmount = Math.Max(0m, commissionAmount),
            FeeAddedToCustomer = feeAddedToCustomer && commissionAmount > 0m,
            CurrencyCode = string.IsNullOrWhiteSpace(currencyCode) ? string.Empty : currencyCode.Trim().ToUpperInvariant()
        };
        return order;
    }

    /// <summary>
    /// Re-denominates this dispatch order's monetary amounts while preserving subtotal/total invariants.
    /// </summary>
    public void ConvertCurrency(decimal exchangeRate, string targetCurrencyCode, int decimalPlaces = 2)
    {
        if (exchangeRate <= 0m)
            throw new ArgumentOutOfRangeException(nameof(exchangeRate), "La tasa de cambio debe ser mayor a cero.");

        if (decimalPlaces is < 0 or > 4)
            throw new ArgumentOutOfRangeException(nameof(decimalPlaces), "Los decimales deben estar entre 0 y 4.");

        var minPositive = decimalPlaces == 0 ? 1m : (decimal)Math.Pow(10, -decimalPlaces);

        var convertedUnit = Math.Round(UnitPrice * exchangeRate, decimalPlaces, MidpointRounding.AwayFromZero);
        UnitPrice = UnitPrice > 0m && convertedUnit == 0m ? minPositive : convertedUnit;
        SubtotalAmount = UnitPrice * Quantity;

        if (ShippingFee > 0m)
        {
            var convertedShip = Math.Round(ShippingFee * exchangeRate, decimalPlaces, MidpointRounding.AwayFromZero);
            ShippingFee = convertedShip == 0m ? minPositive : convertedShip;
        }

        if (CommissionAmount > 0m)
        {
            var convertedCommission = Math.Round(CommissionAmount * exchangeRate, decimalPlaces, MidpointRounding.AwayFromZero);
            CommissionAmount = convertedCommission == 0m ? minPositive : convertedCommission;
        }

        TotalAmount = SubtotalAmount + ShippingFee + (FeeAddedToCustomer ? CommissionAmount : 0m);
        if (!string.IsNullOrWhiteSpace(targetCurrencyCode))
            CurrencyCode = targetCurrencyCode.Trim().ToUpperInvariant();
    }

    /// <summary>
    /// Assigns the persisted identifier after insertion.
    /// </summary>
    public void AssignId(int id)
    {
        if (id <= 0)
            throw new ArgumentOutOfRangeException(nameof(id), "Id must be greater than zero.");

        if (Id == 0)
            Id = id;
    }

    /// <summary>
    /// Approves a pending dispatch order, enabling 80 mm shipping ticket printing.
    /// </summary>
    public void Approve(string reviewedBy, string reviewNotes = "", DateTime? timestamp = null, Guid? reviewedByGuid = null)
    {
        if (Status != DispatchStatus.PendingReview)
            throw new InvalidOperationException("Solo se pueden aceptar envíos en estado Pendiente de revisión.");

        Status = DispatchStatus.Approved;
        ReviewedBy = string.IsNullOrWhiteSpace(reviewedBy) ? "Administrador" : reviewedBy.Trim();
        ReviewedByGuid = reviewedByGuid.HasValue && reviewedByGuid.Value != Guid.Empty ? reviewedByGuid : ReviewedByGuid;
        ReviewNotes = (reviewNotes ?? string.Empty).Trim();
        UpdatedAt = timestamp ?? DateTime.Now;
    }

    /// <summary>
    /// Marks an approved order as dispatched out for delivery.
    /// </summary>
    public void MarkDispatched(string reviewedBy, string reviewNotes = "", DateTime? timestamp = null, Guid? reviewedByGuid = null)
    {
        if (Status != DispatchStatus.Approved)
            throw new InvalidOperationException("Solo se pueden marcar como enviados los pedidos previamente aceptados.");

        Status = DispatchStatus.Dispatched;
        ReviewedBy = string.IsNullOrWhiteSpace(reviewedBy) ? "Administrador" : reviewedBy.Trim();
        ReviewedByGuid = reviewedByGuid.HasValue && reviewedByGuid.Value != Guid.Empty ? reviewedByGuid : ReviewedByGuid;
        if (!string.IsNullOrWhiteSpace(reviewNotes))
            ReviewNotes = reviewNotes.Trim();
        UpdatedAt = timestamp ?? DateTime.Now;
    }

    /// <summary>
    /// Stops a pending or approved order before dispatch (for example, fake payment proof) and flags stock for restoration.
    /// </summary>
    public void Stop(string reviewedBy, string reason, DateTime? timestamp = null, Guid? reviewedByGuid = null)
    {
        if (Status is not (DispatchStatus.PendingReview or DispatchStatus.Approved))
            throw new InvalidOperationException("Solo se pueden detener envíos pendientes o aceptados que aún no han salido.");

        if (string.IsNullOrWhiteSpace(reason))
            throw new ArgumentException("Indique el motivo para detener el envío.", nameof(reason));

        Status = DispatchStatus.Stopped;
        ReviewedBy = string.IsNullOrWhiteSpace(reviewedBy) ? "Administrador" : reviewedBy.Trim();
        ReviewedByGuid = reviewedByGuid.HasValue && reviewedByGuid.Value != Guid.Empty ? reviewedByGuid : ReviewedByGuid;
        ReviewNotes = reason.Trim();
        StockRestored = true;
        UpdatedAt = timestamp ?? DateTime.Now;
    }

    /// <summary>
    /// Marks an approved or dispatched order as returned by the customer and flags stock for restoration.
    /// </summary>
    public void MarkReturned(string reviewedBy, string reason, DateTime? timestamp = null, Guid? reviewedByGuid = null)
    {
        if (Status is not (DispatchStatus.Approved or DispatchStatus.Dispatched))
            throw new InvalidOperationException("Solo se pueden registrar devoluciones sobre envíos aceptados o despachados.");

        if (string.IsNullOrWhiteSpace(reason))
            throw new ArgumentException("Indique el motivo de la devolución.", nameof(reason));

        Status = DispatchStatus.Returned;
        ReviewedBy = string.IsNullOrWhiteSpace(reviewedBy) ? "Administrador" : reviewedBy.Trim();
        ReviewedByGuid = reviewedByGuid.HasValue && reviewedByGuid.Value != Guid.Empty ? reviewedByGuid : ReviewedByGuid;
        ReviewNotes = reason.Trim();
        StockRestored = true;
        UpdatedAt = timestamp ?? DateTime.Now;
    }
}
