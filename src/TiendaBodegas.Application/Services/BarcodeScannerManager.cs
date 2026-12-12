using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;

namespace TiendaBodegas.Application.Services;

/// <summary>
/// Application service resolving scanned or manually entered 1D barcodes (Code 128 SKUs, commercial EAN-13,
/// and StockFlow internal EAN-13 tags) with live manual-typing feedback and near-match recovery suggestions.
/// </summary>
public sealed class BarcodeScannerManager : IBarcodeScannerService
{
    private readonly IInventoryService _inventoryService;
    private readonly ISettingsService? _settingsService;

    /// <summary>
    /// Initializes a new instance of <see cref="BarcodeScannerManager"/>.
    /// </summary>
    public BarcodeScannerManager(
        IInventoryService inventoryService,
        ISettingsService? settingsService = null)
    {
        _inventoryService = inventoryService;
        _settingsService = settingsService;
    }

    /// <inheritdoc />
    public ManualBarcodeFeedbackDto EvaluateManualInput(string? rawInput)
    {
        var text = (rawInput ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            return new ManualBarcodeFeedbackDto(
                Tone: ManualBarcodeFeedbackTone.Neutral,
                Headline: "Listo para escanear o escribir a mano",
                HelperText: "Pase el lector por las barras del producto o escriba el código (por ejemplo SKU-10482 o los 13 números del empaque).",
                CanSubmit: false);
        }

        var products = _inventoryService.GetProductStockSummary().ToList();
        var compactDigits = text.Replace("-", string.Empty).Replace(" ", string.Empty);

        // Check exact product match immediately so typing by hand confirms right away.
        var (exactMatch, matchedBy) = FindExactMatch(products, text);
        if (exactMatch != null)
        {
            return new ManualBarcodeFeedbackDto(
                Tone: ManualBarcodeFeedbackTone.Ready,
                Headline: $"Producto reconocido: {exactMatch.ProductName}",
                HelperText: $"Coincide por {matchedBy} (stock actual: {exactMatch.TotalStock} u.). Pulse Enter o Buscar producto.",
                CanSubmit: true,
                MatchedProductId: exactMatch.ProductId,
                MatchedProductName: exactMatch.ProductName);
        }

        // Pure numeric entry -> guide digit-by-digit toward EAN-13 and catch typos early.
        if (compactDigits.Length > 0 && compactDigits.All(char.IsAsciiDigit))
        {
            if (compactDigits.Length == 13)
            {
                if (!BarcodeValueHelper.TryNormalizeEan13(compactDigits, out _, out _))
                {
                    var expectedDigit = BarcodeValueHelper.CalculateEan13CheckDigit(compactDigits[..12]);
                    return new ManualBarcodeFeedbackDto(
                        Tone: ManualBarcodeFeedbackTone.Warning,
                        Headline: "Revise el último número del código",
                        HelperText: $"Escribió 13 números, pero el último dígito de control debería ser {expectedDigit} en lugar de {compactDigits[12]}. Revise el empaque.",
                        CanSubmit: true);
                }

                return new ManualBarcodeFeedbackDto(
                    Tone: ManualBarcodeFeedbackTone.Info,
                    Headline: "Código de 13 números válido",
                    HelperText: "El número está bien escrito, pero aún no coincide con un producto guardado. Pulse Buscar para confirmar.",
                    CanSubmit: true);
            }

            if (compactDigits.Length == 12)
            {
                var predicted = BarcodeValueHelper.CalculateEan13CheckDigit(compactDigits);
                var predictedEan = compactDigits + predicted;
                var predictedMatch = products.FirstOrDefault(p =>
                    string.Equals(p.ProductSku, predictedEan, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(BarcodeValueHelper.DeriveInternalEan13(p.ProductId, p.ProductSku), predictedEan, StringComparison.Ordinal));

                if (predictedMatch != null)
                {
                    return new ManualBarcodeFeedbackDto(
                        Tone: ManualBarcodeFeedbackTone.Ready,
                        Headline: $"Producto reconocido: {predictedMatch.ProductName}",
                        HelperText: $"Lleva 12 números (el último es {predicted}). Pulse Enter o Buscar producto para abrirlo.",
                        CanSubmit: true,
                        MatchedProductId: predictedMatch.ProductId,
                        MatchedProductName: predictedMatch.ProductName);
                }

                return new ManualBarcodeFeedbackDto(
                    Tone: ManualBarcodeFeedbackTone.Info,
                    Headline: "Lleva 12 de 13 números",
                    HelperText: $"Escriba el último número ({predicted}) o pulse Buscar producto y lo completaremos automáticamente.",
                    CanSubmit: true);
            }

            if (compactDigits.Length < 12)
            {
                var partialMatches = FindSuggestions(products, compactDigits);
                var hint = partialMatches.Count > 0
                    ? $"Lleva {compactDigits.Length} de 13 números. Hay {partialMatches.Count} producto(s) parecido(s) (ej. {partialMatches[0].ProductName})."
                    : $"Lleva {compactDigits.Length} de 13 números. Siga escribiendo los números de abajo de las barras o pulse Buscar si es un código corto.";

                return new ManualBarcodeFeedbackDto(
                    Tone: ManualBarcodeFeedbackTone.Info,
                    Headline: $"Escribiendo código numérico ({compactDigits.Length} dígitos)",
                    HelperText: hint,
                    CanSubmit: true);
            }

            return new ManualBarcodeFeedbackDto(
                Tone: ManualBarcodeFeedbackTone.Warning,
                Headline: $"Demasiados números ({compactDigits.Length})",
                HelperText: "Un código de barras EAN-13 tiene 13 números. Revise si se repitió algún dígito al escribir.",
                CanSubmit: true);
        }

        // Alphanumeric manual entry (SKU or product name search)
        var suggestions = FindSuggestions(products, text);
        if (suggestions.Count == 1)
        {
            return new ManualBarcodeFeedbackDto(
                Tone: ManualBarcodeFeedbackTone.Info,
                Headline: $"Posible coincidencia: {suggestions[0].ProductName}",
                HelperText: $"Código del producto: {suggestions[0].ProductSku}. Pulse Enter o Buscar para verlo y operar sobre su stock.",
                CanSubmit: true,
                MatchedProductId: suggestions[0].ProductId,
                MatchedProductName: suggestions[0].ProductName);
        }

        if (suggestions.Count > 1)
        {
            return new ManualBarcodeFeedbackDto(
                Tone: ManualBarcodeFeedbackTone.Info,
                Headline: $"Hay {suggestions.Count} productos parecidos",
                HelperText: "Siga escribiendo el código completo o pulse Buscar producto para elegir de la lista.",
                CanSubmit: true);
        }

        return new ManualBarcodeFeedbackDto(
            Tone: ManualBarcodeFeedbackTone.Info,
            Headline: "Código listo para buscar",
            HelperText: "Pulse Enter o Buscar producto para verificar si existe en su inventario.",
            CanSubmit: true);
    }

    /// <inheritdoc />
    public BarcodeScanResolutionDto ResolveScannedCode(string rawInput)
    {
        var text = (rawInput ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            return new BarcodeScanResolutionDto(
                Kind: BarcodeScanResultKind.InvalidInput,
                IsFound: false,
                StatusBadge: "Sin código",
                Title: "No se ingresó ningún código de barras",
                Summary: "Pase el lector por la etiqueta o escriba el código del producto arriba.",
                ExplanationMessage: "Haga clic en el cuadro de texto, apunte el lector al código de barras o escriba el código manualmente y pulse Buscar producto.",
                RawInput: string.Empty,
                MatchedByLabel: "-");
        }

        var products = _inventoryService.GetProductStockSummary().ToList();
        var currencyCode = CurrencyFormatter.NormalizeCurrencyCode(_settingsService?.GetSettings().CurrencyCode);

        var (exactMatch, matchedBy) = FindExactMatch(products, text);
        if (exactMatch != null)
            return BuildFoundResolution(exactMatch, text, matchedBy, currencyCode);

        var compactDigits = text.Replace("-", string.Empty).Replace(" ", string.Empty);
        if (compactDigits.Length == 13
            && compactDigits.All(char.IsAsciiDigit)
            && !BarcodeValueHelper.TryNormalizeEan13(compactDigits, out _, out var eanError))
        {
            var suggestions = FindSuggestions(products, compactDigits[..6]);
            return new BarcodeScanResolutionDto(
                Kind: BarcodeScanResultKind.InvalidInput,
                IsFound: false,
                StatusBadge: "Número con error",
                Title: "El número de 13 dígitos tiene un error de escritura",
                Summary: eanError ?? "El dígito de control no coincide con los números ingresados.",
                ExplanationMessage: "Cuando se escribe a mano un código de 13 números es fácil intercambiar un dígito. Vuelva a leer los números impresos debajo de las barras y corríjalo arriba.",
                RawInput: text,
                MatchedByLabel: "EAN-13 inválido",
                Suggestions: suggestions);
        }

        var closeSuggestions = FindSuggestions(products, text);
        if (closeSuggestions.Count == 1
            && string.Equals(closeSuggestions[0].ProductSku, text, StringComparison.OrdinalIgnoreCase))
        {
            return BuildFoundResolution(closeSuggestions[0], text, "código SKU", currencyCode);
        }

        var notFoundExplanation = closeSuggestions.Count > 0
            ? "No hubo una coincidencia exacta, pero encontramos productos parecidos abajo. Puede tocar cualquiera para seleccionarlo sin volver a escribir."
            : "Revise si el producto ya fue creado en Inventario o si el código de barras de fábrica aún no se guardó como SKU del producto.";

        return new BarcodeScanResolutionDto(
            Kind: BarcodeScanResultKind.NotFound,
            IsFound: false,
            StatusBadge: "No encontrado",
            Title: $"No encontramos el código \"{text}\"",
            Summary: closeSuggestions.Count > 0
                ? $"Encontramos {closeSuggestions.Count} producto(s) parecido(s) para elegir rápido."
                : "Ningún producto del inventario coincide con ese código de barras.",
            ExplanationMessage: notFoundExplanation,
            RawInput: text,
            MatchedByLabel: "Sin coincidencia",
            Suggestions: closeSuggestions);
    }

    private static (ProductStockSummaryDto? Product, string MatchedBy) FindExactMatch(
        IReadOnlyList<ProductStockSummaryDto> products,
        string rawText)
    {
        // 1. Direct SKU match (Code 128 or plain SKU)
        var bySku = products.FirstOrDefault(p =>
            string.Equals(p.ProductSku, rawText, StringComparison.OrdinalIgnoreCase));
        if (bySku != null)
            return (bySku, "código SKU (Code 128)");

        // 2. Product QR scanned by a 2D barcode reader (SF:PRD|SKU|ProductId)
        if (QrPayloadBuilder.TryParse(rawText, out var parsedQr) && parsedQr.Kind == QrPayloadKind.Product)
        {
            var byQr = (parsedQr.EntityId.HasValue
                    ? products.FirstOrDefault(p => p.ProductId == parsedQr.EntityId.Value)
                    : null)
                ?? products.FirstOrDefault(p => string.Equals(p.ProductSku, parsedQr.Sku, StringComparison.OrdinalIgnoreCase));
            if (byQr != null)
                return (byQr, "etiqueta QR de producto");
        }

        // 3. Valid EAN-13 (12 or 13 digits): match stored SKU or deterministic internal EAN-13 (prefix 20)
        if (BarcodeValueHelper.TryNormalizeEan13(rawText, out var normalizedEan13, out _))
        {
            var byStoredEan = products.FirstOrDefault(p =>
                string.Equals(p.ProductSku.Replace("-", string.Empty).Replace(" ", string.Empty), normalizedEan13, StringComparison.OrdinalIgnoreCase));
            if (byStoredEan != null)
                return (byStoredEan, "código EAN-13");

            var byInternalEan = products.FirstOrDefault(p =>
                string.Equals(BarcodeValueHelper.DeriveInternalEan13(p.ProductId, p.ProductSku), normalizedEan13, StringComparison.Ordinal));
            if (byInternalEan != null)
                return (byInternalEan, "etiqueta EAN-13 interna de la tienda");
        }

        return (null, string.Empty);
    }

    private static IReadOnlyList<ProductStockSummaryDto> FindSuggestions(
        IReadOnlyList<ProductStockSummaryDto> products,
        string query)
    {
        var clean = query.Trim();
        if (clean.Length < 2)
            return Array.Empty<ProductStockSummaryDto>();

        return products
            .Where(p =>
                p.ProductSku.Contains(clean, StringComparison.OrdinalIgnoreCase)
                || p.ProductName.Contains(clean, StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p.ProductName, StringComparer.OrdinalIgnoreCase)
            .Take(5)
            .ToList();
    }

    private static BarcodeScanResolutionDto BuildFoundResolution(
        ProductStockSummaryDto product,
        string rawInput,
        string matchedBy,
        string currencyCode)
    {
        var formattedSale = CurrencyFormatter.Format(product.SalePrice, currencyCode);
        var explanation = product.IsOutOfStock
            ? "Este producto está sin existencias (0 unidades). Puede sumar stock aquí mismo con +1 o agregar una entrada."
            : product.IsLowStock
                ? "Quedan pocas unidades en inventario. Puede registrar una venta rápida o sumar unidades recibidas aquí mismo."
                : "Producto listo para operar. Registre una venta rápida, ajuste las unidades en stock o ubíquelo en la tabla de Inventario.";

        return new BarcodeScanResolutionDto(
            Kind: BarcodeScanResultKind.ProductFound,
            IsFound: true,
            StatusBadge: $"Producto encontrado · {product.StockStatusLabel}",
            Title: product.ProductName,
            Summary: $"{product.ProductSku} · {formattedSale} · Stock actual: {product.TotalStock} u.",
            ExplanationMessage: explanation,
            RawInput: rawInput,
            MatchedByLabel: matchedBy,
            Product: product);
    }
}
