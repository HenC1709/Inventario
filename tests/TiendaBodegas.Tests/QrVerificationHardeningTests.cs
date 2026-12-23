using System.Globalization;
using System.IO;
using Microsoft.Extensions.DependencyInjection;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.UI;
using TiendaBodegas.UI.Converters;
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// Regression tests for AUD-011: sanitized pipe-character SKUs, immutable movement SKU snapshots across catalog edits,
/// 8-character hexadecimal product SKU scanning, and compact table price formatting.
/// </summary>
public sealed class QrVerificationHardeningTests : IDisposable
{
    private readonly string _tempDirectory;

    public QrVerificationHardeningTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "TiendaBodegasAud011QrTests_" + Guid.NewGuid().ToString("N"));
    }

    [Fact]
    public void PipeCharacterInSku_VerifiesProductMovementAndDispatchQrsAsAuthentic()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var dispatchService = provider.GetRequiredService<IDispatchService>();
        var qrCodeService = provider.GetRequiredService<IQrCodeService>();
        var qrScanner = provider.GetRequiredService<IQrScannerService>();

        var product = catalog.CreateProduct("Camisa Rayas", "CAM|01|XL", "Ropa", null, 25000m, 45000m, 3);
        inventory.RegisterEntry(product.Id, 10, "Stock inicial");
        inventory.RegisterExit(product.Id, 2, "Venta mostrador");

        var summary = inventory.GetProductStockSummary().Single(p => p.ProductId == product.Id);

        // 1. Product QR (including fallback lookup without EntityId)
        var productQr = qrCodeService.CreateProductQr(summary, "COP");
        var productResolution = qrScanner.ResolveScannedText(productQr.Payload);
        Assert.Equal(QrScanResultKind.Product, productResolution.Kind);
        Assert.True(productResolution.IsAuthentic);
        Assert.Equal(product.Id, productResolution.ProductId);

        var skuOnlyProductPayload = $"{QrPayloadBuilder.ProductPrefix}|{QrPayloadBuilder.SanitizeSegment(product.SKU)}|invalid";
        var skuOnlyResolution = qrScanner.ResolveScannedText(skuOnlyProductPayload);
        Assert.Equal(QrScanResultKind.Product, skuOnlyResolution.Kind);
        Assert.Equal(product.Id, skuOnlyResolution.ProductId);

        // 2. Movement receipt QR + 8-char fallback code
        var saleMovement = inventory.GetMovementDetails()
            .First(m => m.ProductId == product.Id && m.MovementType == MovementType.Exit);
        var movementQr = qrCodeService.CreateMovementTicketQr(saleMovement);

        var movementResolution = qrScanner.ResolveScannedText(movementQr.Payload);
        Assert.Equal(QrScanResultKind.Movement, movementResolution.Kind);
        Assert.True(movementResolution.IsAuthentic);
        Assert.Equal(saleMovement.Id, movementResolution.MovementId);

        var movementShortCode = qrScanner.ResolveScannedText(movementQr.VerificationCode);
        Assert.Equal(QrScanResultKind.Movement, movementShortCode.Kind);
        Assert.True(movementShortCode.IsAuthentic);

        // 3. Dispatch confirmation QR + 8-char fallback code
        var dispatch = dispatchService.CreatePendingDispatch(new CreateDispatchRequest(
            product.Id,
            2,
            "Andrea Gómez",
            "Calle 10 #20-30",
            DispatchPaymentMethod.CashOnDelivery));
        var dispatchQr = qrCodeService.CreateDispatchConfirmationQr(dispatch);

        var dispatchResolution = qrScanner.ResolveScannedText(dispatchQr.Payload);
        Assert.Equal(QrScanResultKind.Dispatch, dispatchResolution.Kind);
        Assert.True(dispatchResolution.IsAuthentic);
        Assert.Equal(dispatch.Id, dispatchResolution.DispatchId);

        var dispatchShortCode = qrScanner.ResolveScannedText(dispatchQr.VerificationCode);
        Assert.Equal(QrScanResultKind.Dispatch, dispatchShortCode.Kind);
        Assert.True(dispatchShortCode.IsAuthentic);
    }

    [Fact]
    public void EditingProductSkuAfterSale_PreservesPrintedMovementQrAuthenticityAcrossRestarts()
    {
        int movementId;
        string printedPayload;
        string printedShortCode;

        using (var provider = BuildProvider())
        {
            DependencyInjection.InitializeDatabase(provider);

            var catalog = provider.GetRequiredService<ICatalogService>();
            var inventory = provider.GetRequiredService<IInventoryService>();
            var qrCodeService = provider.GetRequiredService<IQrCodeService>();

            var product = catalog.CreateProduct("Audífonos Pro", "AUD-ORIG-01", "Audio", null, 50000m, 95000m, 2);
            inventory.RegisterEntry(product.Id, 6, "Compra proveedor");
            inventory.RegisterExit(product.Id, 1, "Venta directa");

            var saleMovement = inventory.GetMovementDetails()
                .First(m => m.ProductId == product.Id && m.MovementType == MovementType.Exit);
            movementId = saleMovement.Id;

            var receiptQr = qrCodeService.CreateMovementTicketQr(saleMovement);
            printedPayload = receiptQr.Payload;
            printedShortCode = receiptQr.VerificationCode;

            // Admin edits the catalog SKU after the customer already received the printed receipt.
            catalog.UpdateProduct(
                product.Id,
                product.Name,
                "AUD-NEW-99",
                product.Category,
                product.SupplierId,
                product.PurchasePrice,
                product.SalePrice,
                product.MinStock);
        }

        // Verify from a fresh provider (simulated app restart) that the snapshot persisted in SQLite.
        using (var restartedProvider = BuildProvider())
        {
            var qrScanner = restartedProvider.GetRequiredService<IQrScannerService>();
            var inventory = restartedProvider.GetRequiredService<IInventoryService>();

            var movementResolution = qrScanner.ResolveScannedText(printedPayload);
            Assert.Equal(QrScanResultKind.Movement, movementResolution.Kind);
            Assert.True(movementResolution.IsAuthentic);
            Assert.Equal(movementId, movementResolution.MovementId);
            Assert.Equal("AUD-ORIG-01", movementResolution.ProductSku);

            var shortCodeResolution = qrScanner.ResolveScannedText(printedShortCode);
            Assert.Equal(QrScanResultKind.Movement, shortCodeResolution.Kind);
            Assert.True(shortCodeResolution.IsAuthentic);
            Assert.Equal(movementId, shortCodeResolution.MovementId);

            // Real tampering (modified quantity) must still be flagged as Tampered.
            var tamperedPayload = printedPayload.Replace("|1|", "|9|", StringComparison.Ordinal);
            var tamperedResolution = qrScanner.ResolveScannedText(tamperedPayload);
            Assert.Equal(QrScanResultKind.Tampered, tamperedResolution.Kind);
            Assert.False(tamperedResolution.IsAuthentic);

            // Meanwhile the catalog itself exposes the updated SKU.
            var updatedSummary = inventory.GetProductStockSummary().Single(p => p.ProductSku == "AUD-NEW-99");
            Assert.Equal("Audífonos Pro", updatedSummary.ProductName);
        }
    }

    [Fact]
    public void EightCharHexProductSkus_ResolveAsProductWhileExplicitCodePrefixStaysTicketOnly()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var catalog = provider.GetRequiredService<ICatalogService>();
        var qrScanner = provider.GetRequiredService<IQrScannerService>();

        var numericHexProduct = catalog.CreateProduct("Cable USB-C", "12345678", "Accesorios", null, 8000m, 15000m, 5);
        var alphaHexProduct = catalog.CreateProduct("Cargador 65W", "ABCD1234", "Accesorios", null, 40000m, 75000m, 3);
        var hyphenHexProduct = catalog.CreateProduct("Hub HDMI", "CAFE-BABE", "Accesorios", null, 55000m, 99000m, 2);

        var r1 = qrScanner.ResolveScannedText("12345678");
        Assert.Equal(QrScanResultKind.Product, r1.Kind);
        Assert.True(r1.IsFound);
        Assert.True(r1.IsAuthentic);
        Assert.Equal(numericHexProduct.Id, r1.ProductId);

        var r2 = qrScanner.ResolveScannedText("abcd1234");
        Assert.Equal(QrScanResultKind.Product, r2.Kind);
        Assert.Equal(alphaHexProduct.Id, r2.ProductId);

        var r3 = qrScanner.ResolveScannedText("CAFE-BABE");
        Assert.Equal(QrScanResultKind.Product, r3.Kind);
        Assert.Equal(hyphenHexProduct.Id, r3.ProductId);

        // Explicit ticket code prefix must not accidentally match a product SKU.
        var explicitTicketLookup = qrScanner.ResolveScannedText("COD: 12345678");
        Assert.Equal(QrScanResultKind.NotFound, explicitTicketLookup.Kind);
        Assert.False(explicitTicketLookup.IsFound);
    }

    [Fact]
    public void CurrencyAmountConverter_SupportsCompactNoPrefixParameter()
    {
        var converter = new CurrencyAmountConverter();

        var defaultCop = converter.Convert(new object[] { 1250000m, "COP" }, typeof(string), null, CultureInfo.InvariantCulture);
        var withoutPrefix = converter.Convert(new object[] { 1250000m, "COP" }, typeof(string), "NoPrefix", CultureInfo.InvariantCulture);
        var withPrefix = converter.Convert(new object[] { 1250000m, "COP" }, typeof(string), "WithPrefix", CultureInfo.InvariantCulture);

        Assert.Equal("$1.250.000", defaultCop);
        Assert.Equal("$1.250.000", withoutPrefix);
        Assert.Equal("COP $1.250.000", withPrefix);
    }

    [Fact]
    public void QrSigningKey_IsProtectedWithDpapiAtRest_AndUpgradesLegacyPlaintextHexInPlace()
    {
        byte[] generatedKey;
        using (var provider = BuildProvider())
        {
            DependencyInjection.InitializeDatabase(provider);
            var keyProvider = provider.GetRequiredService<IQrSigningKeyProvider>();
            generatedKey = keyProvider.GetQrHmacKey();
            Assert.Equal(32, generatedKey.Length);

            var dataContext = provider.GetRequiredService<TiendaBodegas.Infrastructure.Persistence.Sqlite.SqliteDataContext>();
            using var connection = dataContext.CreateOpenConnection();
            using var readCmd = connection.CreateCommand();
            readCmd.CommandText = "SELECT SecretHex FROM SecurityKeys WHERE Name = 'QrHmacSha256';";
            var stored = readCmd.ExecuteScalar() as string;

            Assert.NotNull(stored);
            Assert.StartsWith("DPAPI:", stored, StringComparison.Ordinal);
            Assert.DoesNotContain(Convert.ToHexString(generatedKey), stored, StringComparison.OrdinalIgnoreCase);

            // Simulate a legacy database containing a plaintext hex key and verify transparent upgrade.
            var legacyKey = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
            var legacyHex = Convert.ToHexString(legacyKey);
            using (var updateCmd = connection.CreateCommand())
            {
                updateCmd.CommandText = "UPDATE SecurityKeys SET SecretHex = @Hex WHERE Name = 'QrHmacSha256';";
                updateCmd.Parameters.AddWithValue("@Hex", legacyHex);
                updateCmd.ExecuteNonQuery();
            }

            if (keyProvider is TiendaBodegas.Infrastructure.Persistence.Sqlite.SqliteQrSigningKeyProvider sqliteProvider)
                sqliteProvider.InvalidateCache();

            var upgradedKey = keyProvider.GetQrHmacKey();
            Assert.Equal(legacyKey, upgradedKey);

            var storedAfterUpgrade = readCmd.ExecuteScalar() as string;
            Assert.NotNull(storedAfterUpgrade);
            Assert.StartsWith("DPAPI:", storedAfterUpgrade, StringComparison.Ordinal);
            Assert.DoesNotContain(legacyHex, storedAfterUpgrade, StringComparison.OrdinalIgnoreCase);
            generatedKey = legacyKey;
        }

        using (var restarted = BuildProvider())
        {
            var reloaded = restarted.GetRequiredService<IQrSigningKeyProvider>().GetQrHmacKey();
            Assert.Equal(generatedKey, reloaded);
        }
    }

    [Fact]
    public void QrParserAndScanner_RejectExtraSegmentsSwappedMovementPrefixAndSanitizeDispatchRecipient()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var dispatchService = provider.GetRequiredService<IDispatchService>();
        var qrCodeService = provider.GetRequiredService<IQrCodeService>();
        var qrScanner = provider.GetRequiredService<IQrScannerService>();

        var product = catalog.CreateProduct("Teclado Mecánico", "TEC-01", "Periféricos", null, 80000m, 150000m, 2);
        inventory.RegisterEntry(product.Id, 5, "Compra inicial");

        var entryMovement = inventory.GetMovementDetails()
            .First(m => m.ProductId == product.Id && m.MovementType == MovementType.Entry);
        var entryQr = qrCodeService.CreateMovementTicketQr(entryMovement);
        Assert.Equal(16, entryQr.VerificationCode.Length);

        // Changing #C- to #V- with the original HMAC tag must be rejected as Tampered.
        var swappedPrefixPayload = entryQr.Payload.Replace("|#C-", "|#V-", StringComparison.Ordinal);
        var swappedResult = qrScanner.ResolveScannedText(swappedPrefixPayload);
        Assert.Equal(QrScanResultKind.Tampered, swappedResult.Kind);
        Assert.False(swappedResult.IsAuthentic);

        // Appending extra pipe segments must fail strict TryParse and resolve as Tampered.
        var extraSegmentPayload = entryQr.Payload + "|extra";
        Assert.False(QrPayloadBuilder.TryParse(extraSegmentPayload, out _));
        var extraResult = qrScanner.ResolveScannedText(extraSegmentPayload);
        Assert.Equal(QrScanResultKind.Tampered, extraResult.Kind);
        Assert.False(extraResult.IsAuthentic);

        // Dispatch recipient containing '|' must be sanitized identically during signing and verification.
        var order = dispatchService.CreatePendingDispatch(new CreateDispatchRequest(
            product.Id,
            1,
            "Ana|Pérez",
            "Calle 1 #2-3",
            DispatchPaymentMethod.CashOnDelivery));
        var dispatchQr = qrCodeService.CreateDispatchConfirmationQr(order);
        var dispatchResult = qrScanner.ResolveScannedText(dispatchQr.Payload);
        Assert.Equal(QrScanResultKind.Dispatch, dispatchResult.Kind);
        Assert.True(dispatchResult.IsAuthentic);

        Assert.False(QrPayloadBuilder.TryParse(dispatchQr.Payload + "|extra", out _));
        var extraDispatchResult = qrScanner.ResolveScannedText(dispatchQr.Payload + "|extra");
        Assert.Equal(QrScanResultKind.Tampered, extraDispatchResult.Kind);
        Assert.False(extraDispatchResult.IsAuthentic);

        var key = provider.GetRequiredService<IQrSigningKeyProvider>().GetQrHmacKey();
        var (_, codeWithPipe) = QrPayloadBuilder.BuildDispatchPayload(order.Id, order.ProductSku, order.Quantity, "Ana|Pérez", order.CreatedAt, key);
        var (_, codeWithDash) = QrPayloadBuilder.BuildDispatchPayload(order.Id, order.ProductSku, order.Quantity, "Ana-Pérez", order.CreatedAt, key);
        Assert.Equal(codeWithDash, codeWithPipe);
    }

    private ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(_tempDirectory);
        return services.BuildServiceProvider();
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDirectory))
            Directory.Delete(_tempDirectory, recursive: true);
    }
}
