using System.Globalization;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.Application.Services;

/// <summary>
/// Application service that parses StockFlow QR payloads (<c>SF:PRD</c>, <c>SF:ENV</c>, <c>SF:MOV</c>),
/// 6-character fallback verification codes, product SKUs, and standard QR links against live store records.
/// </summary>
public sealed class QrScannerManager : IQrScannerService
{
    private readonly IInventoryService _inventoryService;
    private readonly IDispatchService? _dispatchService;
    private readonly ISettingsService? _settingsService;
    private readonly IQrSigningKeyProvider? _signingKeyProvider;
    private readonly IAuthService? _authService;
    private readonly IStoreCreditService? _storeCreditService;

    /// <summary>
    /// Initializes a new instance of <see cref="QrScannerManager"/>.
    /// </summary>
    public QrScannerManager(
        IInventoryService inventoryService,
        IDispatchService? dispatchService = null,
        ISettingsService? settingsService = null,
        IQrSigningKeyProvider? signingKeyProvider = null,
        IAuthService? authService = null,
        IStoreCreditService? storeCreditService = null)
    {
        _inventoryService = inventoryService;
        _dispatchService = dispatchService;
        _settingsService = settingsService;
        _signingKeyProvider = signingKeyProvider;
        _authService = authService;
        _storeCreditService = storeCreditService;
    }

    private ReadOnlySpan<byte> ResolveHmacKey() =>
        _signingKeyProvider != null
            ? _signingKeyProvider.GetQrHmacKey()
            : QrPayloadBuilder.GetFallbackProcessKey();

    /// <inheritdoc />
    public QrScanResolutionDto ResolveScannedText(string rawInput)
    {
        if (!QrPayloadBuilder.TryParse(rawInput, out var parsed))
        {
            if (!string.IsNullOrWhiteSpace(rawInput))
            {
                return new QrScanResolutionDto(
                    Kind: QrScanResultKind.Tampered,
                    IsFound: false,
                    IsAuthentic: false,
                    StatusBadge: "Código alterado",
                    Title: "Formato de código QR StockFlow alterado",
                    Summary: "El código leído contiene segmentos faltantes o adicionales no permitidos.",
                    ExplanationMessage: "No acepte este comprobante sin revisar el registro original en StockFlow. El contenido del QR fue modificado o truncado.",
                    RawPayload: parsed.RawText,
                    Details: Array.Empty<QrScanDetailItem>());
            }

            return new QrScanResolutionDto(
                Kind: QrScanResultKind.NotFound,
                IsFound: false,
                IsAuthentic: false,
                StatusBadge: "Sin datos",
                Title: "No se ingresó ningún código",
                Summary: "Escanee un QR, cargue una imagen o escriba el código de verificación de 16 caracteres del ticket.",
                ExplanationMessage: "Asegúrese de que el cuadro de texto tenga el código antes de pulsar Verificar código.",
                RawPayload: string.Empty,
                Details: Array.Empty<QrScanDetailItem>());
        }

        var currencyCode = CurrencyFormatter.NormalizeCurrencyCode(_settingsService?.GetSettings().CurrencyCode);

        return parsed.Kind switch
        {
            QrPayloadKind.Product => ResolveProductPayload(parsed, currencyCode),
            QrPayloadKind.Dispatch => ResolveDispatchPayload(parsed, currencyCode),
            QrPayloadKind.Movement => ResolveMovementPayload(parsed, currencyCode),
            QrPayloadKind.CreditSettlement => ResolveCreditSettlementPayload(parsed, currencyCode),
            QrPayloadKind.ShortVerificationCode => ResolveShortVerificationCode(parsed, currencyCode),
            _ => ResolvePlainOrCustom(parsed, currencyCode)
        };
    }

    private QrScanResolutionDto ResolveProductPayload(ParsedQrPayload parsed, string currencyCode)
    {
        var products = _inventoryService.GetProductStockSummary().ToList();
        var product = (parsed.EntityId.HasValue
                ? products.FirstOrDefault(p => p.ProductId == parsed.EntityId.Value)
                : null)
            ?? products.FirstOrDefault(p =>
                string.Equals(p.ProductSku, parsed.Sku, StringComparison.OrdinalIgnoreCase)
                || QrPayloadBuilder.SegmentMatches(parsed.Sku, p.ProductSku));

        if (product == null)
        {
            return new QrScanResolutionDto(
                Kind: QrScanResultKind.NotFound,
                IsFound: false,
                IsAuthentic: false,
                StatusBadge: "Producto no encontrado",
                Title: "Este producto no existe en su inventario actual",
                Summary: $"Se leyó el código {parsed.Sku} (ID {parsed.EntityId?.ToString(CultureInfo.InvariantCulture) ?? "N/A"}), pero no aparece en el catálogo.",
                ExplanationMessage: "Es posible que el producto haya sido eliminado o que la etiqueta corresponda a otra tienda.",
                RawPayload: parsed.RawText,
                Details: new[]
                {
                    new QrScanDetailItem("SKU leído", string.IsNullOrWhiteSpace(parsed.Sku) ? "-" : parsed.Sku),
                    new QrScanDetailItem("Código interno", parsed.EntityId?.ToString(CultureInfo.InvariantCulture) ?? "-")
                });
        }

        return BuildProductResolution(product, parsed.RawText, currencyCode);
    }

    private QrScanResolutionDto ResolveDispatchPayload(ParsedQrPayload parsed, string currencyCode)
    {
        if (_dispatchService == null)
        {
            return new QrScanResolutionDto(
                Kind: QrScanResultKind.NotFound,
                IsFound: false,
                IsAuthentic: false,
                StatusBadge: "Servicio no disponible",
                Title: "No se pudo consultar el módulo de envíos",
                Summary: "El servicio de envíos no está habilitado en esta vista.",
                ExplanationMessage: "Intente verificar este QR desde la pestaña Envíos.",
                RawPayload: parsed.RawText,
                Details: Array.Empty<QrScanDetailItem>());
        }

        var order = parsed.EntityId.HasValue
            ? _dispatchService.GetDispatches().FirstOrDefault(d => d.Id == parsed.EntityId.Value)
            : null;

        if (order == null)
        {
            return new QrScanResolutionDto(
                Kind: QrScanResultKind.NotFound,
                IsFound: false,
                IsAuthentic: false,
                StatusBadge: "Envío no encontrado",
                Title: $"No existe el envío {parsed.Folio}",
                Summary: "El código QR corresponde a un envío que no está registrado en esta base de datos.",
                ExplanationMessage: "Revise si el ticket pertenece a otro computador o si el número de folio fue alterado.",
                RawPayload: parsed.RawText,
                Details: new[]
                {
                    new QrScanDetailItem("Folio leído", parsed.Folio),
                    new QrScanDetailItem("SKU leído", parsed.Sku),
                    new QrScanDetailItem("Cantidad leída", parsed.Quantity?.ToString(CultureInfo.InvariantCulture) ?? "-")
                });
        }

        var hmacKey = ResolveHmacKey();
        var codeFromCreated = QrPayloadBuilder.BuildDispatchPayload(
            order.Id,
            order.ProductSku,
            order.Quantity,
            order.RecipientName,
            order.CreatedAt,
            hmacKey).VerificationCode;
        var codeFromUpdated = QrPayloadBuilder.BuildDispatchPayload(
            order.Id,
            order.ProductSku,
            order.Quantity,
            order.RecipientName,
            order.UpdatedAt,
            hmacKey).VerificationCode;

        var codeMatches = QrPayloadBuilder.VerifyVerificationCode(codeFromCreated, parsed.VerificationCode)
            || QrPayloadBuilder.VerifyVerificationCode(codeFromUpdated, parsed.VerificationCode);
        var skuMatches = QrPayloadBuilder.SegmentMatches(parsed.Sku, order.ProductSku);
        var quantityMatches = parsed.Quantity.HasValue && parsed.Quantity.Value == order.Quantity;

        if (!codeMatches || !skuMatches || !quantityMatches)
        {
            return new QrScanResolutionDto(
                Kind: QrScanResultKind.Tampered,
                IsFound: true,
                IsAuthentic: false,
                StatusBadge: "Código alterado",
                Title: $"Alerta de seguridad en {order.FolioCode}",
                Summary: "El código QR no coincide con la firma HMAC-SHA256 ni con los datos guardados en StockFlow para este envío.",
                ExplanationMessage: "No entregue ni acepte este comprobante sin revisar el registro original en la pestaña Envíos. El SKU, la cantidad o la firma HMAC-SHA256 de 16 caracteres fueron modificados o generados sin la clave de esta tienda.",
                RawPayload: parsed.RawText,
                Details: new[]
                {
                    new QrScanDetailItem("Folio registrado", order.FolioCode),
                    new QrScanDetailItem("Producto real", $"{order.ProductName} ({order.ProductSku})"),
                    new QrScanDetailItem("Cantidad real", $"{order.Quantity} u."),
                    new QrScanDetailItem("Código recibido", string.IsNullOrWhiteSpace(parsed.VerificationCode) ? "-" : parsed.VerificationCode),
                    new QrScanDetailItem("Estado actual", order.StatusLabel)
                },
                ProductId: order.ProductId,
                ProductSku: order.ProductSku,
                DispatchId: order.Id,
                DispatchStatus: order.Status);
        }

        return BuildDispatchResolution(order, parsed.RawText, codeFromCreated, currencyCode);
    }

    private QrScanResolutionDto ResolveMovementPayload(ParsedQrPayload parsed, string currencyCode)
    {
        var movement = parsed.EntityId.HasValue
            ? GetAuthorizedMovements().FirstOrDefault(m => m.Id == parsed.EntityId.Value)
            : null;

        if (movement == null)
        {
            return new QrScanResolutionDto(
                Kind: QrScanResultKind.NotFound,
                IsFound: false,
                IsAuthentic: false,
                StatusBadge: "Comprobante no encontrado",
                Title: $"No existe el comprobante {parsed.Folio}",
                Summary: "Este código QR de ticket no coincide con ningún movimiento guardado.",
                ExplanationMessage: "Verifique si el ticket fue emitido por otro negocio o si la copia de seguridad es anterior a la venta.",
                RawPayload: parsed.RawText,
                Details: new[]
                {
                    new QrScanDetailItem("Folio leído", parsed.Folio),
                    new QrScanDetailItem("SKU leído", parsed.Sku)
                });
        }

        var (_, expectedCode) = QrPayloadBuilder.BuildMovementPayload(movement, ResolveHmacKey());
        var codeMatches = QrPayloadBuilder.VerifyVerificationCode(expectedCode, parsed.VerificationCode);
        var skuMatches = QrPayloadBuilder.SegmentMatches(parsed.Sku, movement.ProductSku);
        var quantityMatches = parsed.Quantity.HasValue && parsed.Quantity.Value == movement.Quantity;
        var typeMatches = parsed.IsMovementExit.HasValue
            && parsed.IsMovementExit.Value == (movement.MovementType == MovementType.Exit);

        if (!codeMatches || !skuMatches || !quantityMatches || !typeMatches)
        {
            return new QrScanResolutionDto(
                Kind: QrScanResultKind.Tampered,
                IsFound: true,
                IsAuthentic: false,
                StatusBadge: "Comprobante alterado",
                Title: $"Alerta en comprobante {parsed.Folio}",
                Summary: "El código de verificación del ticket no coincide con el movimiento original guardado en la tienda.",
                ExplanationMessage: "Revise el historial de Ventas y Salidas antes de aceptar cambios o devoluciones con este recibo.",
                RawPayload: parsed.RawText,
                Details: new[]
                {
                    new QrScanDetailItem("Producto real", $"{movement.ProductName} ({movement.ProductSku})"),
                    new QrScanDetailItem("Cantidad real", $"{movement.Quantity} u."),
                    new QrScanDetailItem("Código recibido", parsed.VerificationCode),
                    new QrScanDetailItem("Atendido por", movement.ActorDisplayLabel)
                },
                ProductId: movement.ProductId,
                ProductSku: movement.ProductSku,
                MovementId: movement.Id);
        }

        return BuildMovementResolution(movement, parsed.RawText, expectedCode, currencyCode);
    }

    private QrScanResolutionDto ResolveCreditSettlementPayload(ParsedQrPayload parsed, string currencyCode)
    {
        if (_storeCreditService == null)
        {
            return new QrScanResolutionDto(
                Kind: QrScanResultKind.NotFound,
                IsFound: false,
                IsAuthentic: false,
                StatusBadge: "Servicio no disponible",
                Title: "No se pudo consultar el módulo de cartera",
                Summary: "El servicio de créditos propios no está disponible en esta vista.",
                ExplanationMessage: "Consulte la liquidación directamente desde la pestaña Cartera.",
                RawPayload: parsed.RawText,
                Details: Array.Empty<QrScanDetailItem>());
        }

        var receipt = parsed.EntityId.HasValue
            ? _storeCreditService.GetSettlementReceipt(parsed.EntityId.Value)
            : null;

        if (receipt == null)
        {
            return new QrScanResolutionDto(
                Kind: QrScanResultKind.NotFound,
                IsFound: false,
                IsAuthentic: false,
                StatusBadge: "Liquidación no encontrada",
                Title: $"No existe liquidación activa para {parsed.Folio}",
                Summary: "El crédito no existe, fue reactivado por una reversión o aún mantiene saldo pendiente.",
                ExplanationMessage: "Verifique el estado vigente del crédito en el historial de Cartera antes de aceptar el comprobante.",
                RawPayload: parsed.RawText,
                Details: new[]
                {
                    new QrScanDetailItem("Folio leído", parsed.Folio),
                    new QrScanDetailItem("Comprobante leído", string.IsNullOrWhiteSpace(parsed.Sku) ? "-" : parsed.Sku)
                });
        }

        var codeMatches = QrPayloadBuilder.VerifyVerificationCode(receipt.VerificationCode, parsed.VerificationCode);
        var receiptMatches = QrPayloadBuilder.SegmentMatches(parsed.Sku, receipt.ReceiptCode);
        var expectedAmountText = receipt.TotalPaid.ToString("0.##", CultureInfo.InvariantCulture);
        var amountMatches = string.Equals(parsed.AmountText, expectedAmountText, StringComparison.Ordinal);

        if (!codeMatches || !receiptMatches || !amountMatches)
        {
            return new QrScanResolutionDto(
                Kind: QrScanResultKind.Tampered,
                IsFound: true,
                IsAuthentic: false,
                StatusBadge: "Comprobante alterado",
                Title: $"Alerta de verificación en {receipt.CreditFolio}",
                Summary: "La firma HMAC-SHA256 o el número de comprobante no coinciden con la liquidación guardada en StockFlow.",
                ExplanationMessage: "Revise el historial de Cartera antes de confirmar la paz y salvo del cliente.",
                RawPayload: parsed.RawText,
                Details: new[]
                {
                    new QrScanDetailItem("Crédito", receipt.CreditFolio),
                    new QrScanDetailItem("Cliente", receipt.CustomerName),
                    new QrScanDetailItem("Comprobante real", receipt.ReceiptCode),
                    new QrScanDetailItem("Código recibido", parsed.VerificationCode)
                },
                StoreCreditAccountId: receipt.CreditId);
        }

        return BuildCreditSettlementResolution(receipt, parsed.RawText, currencyCode);
    }

    private QrScanResolutionDto ResolveShortVerificationCode(ParsedQrPayload parsed, string currencyCode)
    {
        var hmacKey = ResolveHmacKey();
        if (_dispatchService != null)
        {
            foreach (var order in _dispatchService.GetDispatches())
            {
                var createdCode = QrPayloadBuilder.BuildDispatchPayload(
                    order.Id,
                    order.ProductSku,
                    order.Quantity,
                    order.RecipientName,
                    order.CreatedAt,
                    hmacKey).VerificationCode;
                var updatedCode = QrPayloadBuilder.BuildDispatchPayload(
                    order.Id,
                    order.ProductSku,
                    order.Quantity,
                    order.RecipientName,
                    order.UpdatedAt,
                    hmacKey).VerificationCode;

                if (QrPayloadBuilder.VerifyVerificationCode(createdCode, parsed.VerificationCode)
                    || QrPayloadBuilder.VerifyVerificationCode(updatedCode, parsed.VerificationCode))
                {
                    return BuildDispatchResolution(order, parsed.RawText, parsed.VerificationCode, currencyCode);
                }
            }
        }

        foreach (var movement in GetAuthorizedMovements())
        {
            var (_, code) = QrPayloadBuilder.BuildMovementPayload(movement, hmacKey);
            if (QrPayloadBuilder.VerifyVerificationCode(code, parsed.VerificationCode))
            {
                return BuildMovementResolution(movement, parsed.RawText, code, currencyCode);
            }
        }

        if (_storeCreditService != null && RolePermissions.IsAuthenticatedOrUnconfigured(_authService))
        {
            foreach (var settled in _storeCreditService.GetAccounts(new StoreCreditFilter(Status: StoreCreditStatus.Paid)))
            {
                var receipt = _storeCreditService.GetSettlementReceipt(settled.Id);
                if (receipt != null && QrPayloadBuilder.VerifyVerificationCode(receipt.VerificationCode, parsed.VerificationCode))
                {
                    return BuildCreditSettlementResolution(receipt, parsed.RawText, currencyCode);
                }
            }
        }

        var rawSku = parsed.RawText.Trim();
        var hasExplicitCodePrefix = QrPayloadBuilder.HasExplicitVerificationCodePrefix(rawSku);
        if (!hasExplicitCodePrefix)
        {
            var matchingProduct = _inventoryService.GetProductStockSummary()
                .FirstOrDefault(p =>
                    string.Equals(p.ProductSku, rawSku, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(p.ProductSku, parsed.VerificationCode, StringComparison.OrdinalIgnoreCase));
            if (matchingProduct != null)
            {
                return BuildProductResolution(matchingProduct, parsed.RawText, currencyCode);
            }
        }

        return new QrScanResolutionDto(
            Kind: QrScanResultKind.NotFound,
            IsFound: false,
            IsAuthentic: false,
            StatusBadge: "Código no encontrado",
            Title: $"No se encontró el código {parsed.VerificationCode}",
            Summary: "Ningún envío o comprobante de venta coincide con ese código de 16 caracteres.",
            ExplanationMessage: "Revise letra por letra el código impreso debajo del QR en el papel (solo usa números 0-9 y letras A-F).",
            RawPayload: parsed.RawText,
            Details: new[]
            {
                new QrScanDetailItem("Código buscado", parsed.VerificationCode)
            });
    }

    private QrScanResolutionDto ResolvePlainOrCustom(ParsedQrPayload parsed, string currencyCode)
    {
        var exactProduct = _inventoryService.GetProductStockSummary()
            .FirstOrDefault(p => string.Equals(p.ProductSku, parsed.RawText, StringComparison.OrdinalIgnoreCase));
        if (exactProduct != null)
        {
            return BuildProductResolution(exactProduct, parsed.RawText, currencyCode);
        }

        var isUrl = Uri.TryCreate(parsed.RawText, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

        return new QrScanResolutionDto(
            Kind: QrScanResultKind.CustomText,
            IsFound: true,
            IsAuthentic: true,
            StatusBadge: isUrl ? "Enlace QR leído" : "Texto QR leído",
            Title: isUrl ? "Enlace web detectado en el QR" : "Texto leído correctamente",
            Summary: parsed.RawText,
            ExplanationMessage: isUrl
                ? "Este QR contiene una dirección de internet externa (por ejemplo WhatsApp, catálogo o página de pago). Puede copiar el enlace o abrirlo si confía en su origen."
                : "Este QR contiene texto simple (no es un ticket interno de StockFlow). Puede copiar el texto para usarlo donde necesite.",
            RawPayload: parsed.RawText,
            Details: new[]
            {
                new QrScanDetailItem("Tipo", isUrl ? "Dirección web (URL)" : "Texto libre"),
                new QrScanDetailItem("Contenido", parsed.RawText)
            },
            IsWebUrl: isUrl);
    }

    private IEnumerable<StockMovementDisplayDto> GetAuthorizedMovements()
    {
        if (!RolePermissions.IsAuthenticatedOrUnconfigured(_authService))
            return Enumerable.Empty<StockMovementDisplayDto>();

        var movements = _inventoryService.GetMovementDetails();
        if (_authService?.CurrentUser is { } user && !RolePermissions.CanViewAllEmployeeActivity(user.Role))
        {
            var scopedGuid = user.UserGuid;
            return movements.Where(m => m.PerformedByGuid == scopedGuid);
        }

        return movements;
    }

    private static QrScanResolutionDto BuildProductResolution(ProductStockSummaryDto product, string rawPayload, string currencyCode)
    {
        var formattedSale = CurrencyFormatter.Format(product.SalePrice, currencyCode);
        var explanation = product.IsOutOfStock
            ? "Este producto está agotado actualmente (0 unidades). Puede ubicarlo en Inventario para revisar compras o ajustar su stock."
            : product.IsLowStock
                ? "Este producto tiene stock bajo. Conviene revisarlo en Inventario para reponer unidades pronto."
                : "Producto verificado correctamente en su inventario local. Puede ubicarlo directamente en la tabla de Inventario.";

        return new QrScanResolutionDto(
            Kind: QrScanResultKind.Product,
            IsFound: true,
            IsAuthentic: true,
            StatusBadge: "Producto encontrado",
            Title: product.ProductName,
            Summary: $"{product.ProductSku} · {formattedSale} · Stock actual: {product.TotalStock} u. ({product.StockStatusLabel})",
            ExplanationMessage: explanation,
            RawPayload: rawPayload,
            Details: new[]
            {
                new QrScanDetailItem("SKU", product.ProductSku),
                new QrScanDetailItem("Categoría", product.Category),
                new QrScanDetailItem("Proveedor", product.SupplierName),
                new QrScanDetailItem("Precio de venta", formattedSale),
                new QrScanDetailItem("Existencias actuales", $"{product.TotalStock} u. ({product.StockStatusLabel})")
            },
            ProductId: product.ProductId,
            ProductSku: product.ProductSku);
    }

    private static QrScanResolutionDto BuildDispatchResolution(
        DispatchOrderDto order,
        string rawPayload,
        string verificationCode,
        string currencyCode)
    {
        var formattedTotal = CurrencyFormatter.Format(order.StoreCollectableAmount, currencyCode);
        var explanation = order.Status switch
        {
            DispatchStatus.PendingReview => "Este envío es auténtico, pero todavía está Pendiente de revisión. El administrador debe aprobarlo antes de despacharlo.",
            DispatchStatus.Approved => "Este envío es auténtico y ya fue aceptado. Cuando salga con el repartidor o se entregue, el administrador puede marcarlo como Enviado aquí mismo.",
            DispatchStatus.Dispatched => "Este envío es auténtico y ya figura como Enviado al cliente.",
            DispatchStatus.Stopped => "Atención: este envío es real pero fue DETENIDO anteriormente y su stock ya se reintegró al inventario.",
            DispatchStatus.Returned => "Atención: este envío figura como DEVUELTO y su stock ya regresó al inventario.",
            _ => "Envío verificado correctamente en StockFlow."
        };

        return new QrScanResolutionDto(
            Kind: QrScanResultKind.Dispatch,
            IsFound: true,
            IsAuthentic: true,
            StatusBadge: $"Envío auténtico · {order.StatusLabel}",
            Title: $"{order.FolioCode} · {order.RecipientName}",
            Summary: $"{order.Quantity} u. de {order.ProductName} · {order.FinalTotalLabel}: {formattedTotal}",
            ExplanationMessage: explanation,
            RawPayload: rawPayload,
            Details: new[]
            {
                new QrScanDetailItem("Folio", order.FolioCode),
                new QrScanDetailItem("Estado actual", order.StatusLabel),
                new QrScanDetailItem("Destinatario", order.RecipientName),
                new QrScanDetailItem("Dirección", order.DestinationAddress),
                new QrScanDetailItem("Producto", $"{order.ProductName} ({order.ProductSku})"),
                new QrScanDetailItem("Cantidad y total", $"{order.Quantity} u. · {formattedTotal} ({order.PaymentMethodLabel})"),
                new QrScanDetailItem("Registrado por", order.CreatedByDisplay),
                new QrScanDetailItem("Código de seguridad", verificationCode)
            },
            ProductId: order.ProductId,
            ProductSku: order.ProductSku,
            DispatchId: order.Id,
            DispatchStatus: order.Status);
    }

    private static QrScanResolutionDto BuildMovementResolution(
        StockMovementDisplayDto movement,
        string rawPayload,
        string verificationCode,
        string currencyCode)
    {
        var folio = movement.MovementType == MovementType.Exit
            ? $"#V-{movement.Id:0000}"
            : $"#C-{movement.Id:0000}";
        var formattedTotal = CurrencyFormatter.Format(movement.TotalAmount, currencyCode);
        var kindLabel = movement.MovementType == MovementType.Exit ? "Venta / Salida" : "Compra / Entrada";

        return new QrScanResolutionDto(
            Kind: QrScanResultKind.Movement,
            IsFound: true,
            IsAuthentic: true,
            StatusBadge: "Comprobante auténtico",
            Title: $"Ticket {folio} · {kindLabel}",
            Summary: $"{movement.Quantity} u. de {movement.ProductName} · Total: {formattedTotal}",
            ExplanationMessage: "Este recibo coincide exactamente con el movimiento guardado en su tienda. La firma HMAC-SHA256 de 16 caracteres confirma que el ticket es auténtico y no fue alterado.",
            RawPayload: rawPayload,
            Details: new[]
            {
                new QrScanDetailItem("Folio", folio),
                new QrScanDetailItem("Fecha y hora", movement.Date.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)),
                new QrScanDetailItem("Producto", $"{movement.ProductName} ({movement.ProductSku})"),
                new QrScanDetailItem("Cantidad y total", $"{movement.Quantity} u. · {formattedTotal}"),
                new QrScanDetailItem("Atendido por", movement.ActorDisplayLabel),
                new QrScanDetailItem("Código de seguridad", verificationCode)
            },
            ProductId: movement.ProductId,
            ProductSku: movement.ProductSku,
            MovementId: movement.Id);
    }

    private static QrScanResolutionDto BuildCreditSettlementResolution(
        StoreCreditSettlementReceiptDto receipt,
        string rawPayload,
        string currencyCode)
    {
        var resolvedCurrency = string.IsNullOrWhiteSpace(receipt.CurrencyCode) ? currencyCode : receipt.CurrencyCode;
        var formattedPaid = CurrencyFormatter.Format(receipt.TotalPaid, resolvedCurrency);

        return new QrScanResolutionDto(
            Kind: QrScanResultKind.CreditSettlement,
            IsFound: true,
            IsAuthentic: true,
            StatusBadge: "Liquidación auténtica",
            Title: $"Liquidación {receipt.CreditFolio} · {receipt.CustomerName}",
            Summary: $"Crédito {receipt.CreditStatusLabel} · Total pagado: {formattedPaid} · Saldo: $0",
            ExplanationMessage: "La firma HMAC-SHA256 confirma que el comprobante corresponde a un crédito liquidado en su base de datos local.",
            RawPayload: rawPayload,
            Details: new[]
            {
                new QrScanDetailItem("Operación", receipt.OperationId),
                new QrScanDetailItem("Comprobante", receipt.ReceiptCode),
                new QrScanDetailItem("Crédito", receipt.CreditFolio),
                new QrScanDetailItem("Cliente", receipt.CustomerName),
                new QrScanDetailItem("Total pagado", formattedPaid),
                new QrScanDetailItem("Fecha liquidación", receipt.SettledAtShort),
                new QrScanDetailItem("Responsable", receipt.ResponsibleDisplay),
                new QrScanDetailItem("Código de seguridad", receipt.VerificationCode)
            },
            StoreCreditAccountId: receipt.CreditId);
    }
}
