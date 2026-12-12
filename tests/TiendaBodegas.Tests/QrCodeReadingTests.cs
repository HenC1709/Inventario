using System.IO;
using Microsoft.Extensions.DependencyInjection;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.UI;
using TiendaBodegas.UI.Services;
using TiendaBodegas.UI.ViewModels;
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// Unit and integration tests for E6.2 QR code reading: round-trip PNG encode/decode via ZXing.Net + WPF BitmapDecoder,
/// StockFlow payload parsing, SHA-256 tamper detection, 6-character fallback verification codes,
/// role-guarded dispatch actions, and Inventory/Dispatches/Movements integration.
/// </summary>
public class QrCodeReadingTests : IDisposable
{
    private readonly string _tempDirectory;

    /// <summary>
    /// Initializes an isolated temporary directory for each test run.
    /// </summary>
    public QrCodeReadingTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "TiendaBodegasE62QrReadTests_" + Guid.NewGuid().ToString("N"));
    }

    /// <summary>
    /// Verifies full round-trip QR generation -> PNG file -> ZXing/WPF decoding -> StockFlow resolution
    /// for Product, Dispatch, Movement, and Custom URL QR codes.
    /// </summary>
    [Fact]
    public void RoundTrip_GeneratePngDecodeImageAndResolveAllQrTypes()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var qrCodeService = provider.GetRequiredService<IQrCodeService>();
        var qrImageReader = provider.GetRequiredService<IQrImageReader>();
        var qrScanner = provider.GetRequiredService<IQrScannerService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var dispatchService = provider.GetRequiredService<IDispatchService>();

        Directory.CreateDirectory(_tempDirectory);
        var product = inventory.GetProductStockSummary().First(p => p.TotalStock >= 5);

        // 1. Product QR round-trip
        var productArtifact = qrCodeService.CreateProductQr(product, "USD");
        var productPng = Path.Combine(_tempDirectory, "prd.png");
        File.WriteAllBytes(productPng, productArtifact.PngBytes);

        var decodedProduct = qrImageReader.DecodeQrFromImageFile(productPng);
        Assert.Equal(productArtifact.Payload, decodedProduct);

        var productResolution = qrScanner.ResolveScannedText(decodedProduct!);
        Assert.Equal(QrScanResultKind.Product, productResolution.Kind);
        Assert.True(productResolution.IsFound);
        Assert.True(productResolution.IsAuthentic);
        Assert.Equal(product.ProductId, productResolution.ProductId);
        Assert.Equal(product.ProductSku, productResolution.ProductSku);

        // 2. Dispatch QR round-trip + 6-character fallback lookup
        var order = dispatchService.CreatePendingDispatch(new CreateDispatchRequest(
            product.ProductId,
            2,
            "Marta Ramírez",
            "Calle 50 #12-30",
            DispatchPaymentMethod.CashOnDelivery));
        var dispatchArtifact = qrCodeService.CreateDispatchConfirmationQr(order);
        var dispatchPng = Path.Combine(_tempDirectory, "env.png");
        File.WriteAllBytes(dispatchPng, dispatchArtifact.PngBytes);

        var decodedDispatch = qrImageReader.DecodeQrFromImageFile(dispatchPng);
        Assert.Equal(dispatchArtifact.Payload, decodedDispatch);

        var dispatchResolution = qrScanner.ResolveScannedText(decodedDispatch!);
        Assert.Equal(QrScanResultKind.Dispatch, dispatchResolution.Kind);
        Assert.True(dispatchResolution.IsAuthentic);
        Assert.Equal(order.Id, dispatchResolution.DispatchId);
        Assert.Equal(DispatchStatus.PendingReview, dispatchResolution.DispatchStatus);

        // Fallback 6-char code alone resolves the exact same dispatch
        var fallbackResolution = qrScanner.ResolveScannedText($"COD: {dispatchArtifact.VerificationCode}");
        Assert.Equal(QrScanResultKind.Dispatch, fallbackResolution.Kind);
        Assert.True(fallbackResolution.IsAuthentic);
        Assert.Equal(order.Id, fallbackResolution.DispatchId);

        // 3. Movement receipt QR round-trip + 6-character fallback lookup
        var movement = inventory.GetMovementDetails().First();
        var movementArtifact = qrCodeService.CreateMovementTicketQr(movement);
        var movementPng = Path.Combine(_tempDirectory, "mov.png");
        File.WriteAllBytes(movementPng, movementArtifact.PngBytes);

        var decodedMovement = qrImageReader.DecodeQrFromImageFile(movementPng);
        Assert.Equal(movementArtifact.Payload, decodedMovement);

        var movementResolution = qrScanner.ResolveScannedText(decodedMovement!);
        Assert.Equal(QrScanResultKind.Movement, movementResolution.Kind);
        Assert.True(movementResolution.IsAuthentic);
        Assert.Equal(movement.Id, movementResolution.MovementId);

        var movementFallback = qrScanner.ResolveScannedText(movementArtifact.VerificationCode);
        Assert.Equal(QrScanResultKind.Movement, movementFallback.Kind);
        Assert.Equal(movement.Id, movementFallback.MovementId);

        // 4. Custom URL QR round-trip
        var customArtifact = qrCodeService.CreateCustomQr("WhatsApp", "https://wa.me/573001112233");
        var customPng = Path.Combine(_tempDirectory, "url.png");
        File.WriteAllBytes(customPng, customArtifact.PngBytes);

        var decodedUrl = qrImageReader.DecodeQrFromImageFile(customPng);
        var urlResolution = qrScanner.ResolveScannedText(decodedUrl!);
        Assert.Equal(QrScanResultKind.CustomText, urlResolution.Kind);
        Assert.True(urlResolution.IsWebUrl);
        Assert.Equal("https://wa.me/573001112233", urlResolution.RawPayload);
    }

    /// <summary>
    /// Verifies tampered dispatch and movement QR payloads are flagged as <see cref="QrScanResultKind.Tampered"/>
    /// and cannot trigger dispatch approval or handoff actions.
    /// </summary>
    [Fact]
    public void QrScanner_DetectsTamperedVerificationCodeAndBlocksDispatchActions()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var qrCodeService = provider.GetRequiredService<IQrCodeService>();
        var qrScanner = provider.GetRequiredService<IQrScannerService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var dispatchService = provider.GetRequiredService<IDispatchService>();
        var product = inventory.GetProductStockSummary().First(p => p.TotalStock >= 4);

        var order = dispatchService.CreatePendingDispatch(new CreateDispatchRequest(
            product.ProductId,
            1,
            "Pedro Castro",
            "Av. Norte #44-10",
            DispatchPaymentMethod.Prepaid,
            ReferenceCode: "REF-88"));

        var validQr = qrCodeService.CreateDispatchConfirmationQr(order);
        var codeLen = QrPayloadBuilder.VerificationCodeLength;
        var tamperedPayload = validQr.Payload[..^codeLen] + new string('F', codeLen);
        if (string.Equals(tamperedPayload, validQr.Payload, StringComparison.OrdinalIgnoreCase))
            tamperedPayload = validQr.Payload[..^codeLen] + new string('0', codeLen);

        var dialogStub = new ScannerDialogStub();
        var vm = new QrScannerViewModel(qrScanner, dialogStub, dispatchService: dispatchService);
        vm.ScannedInputText = tamperedPayload;
        vm.ScanTextCommand.Execute(null);

        Assert.True(vm.IsAlertResult);
        Assert.True(vm.IsErrorMessage);
        Assert.Equal(QrScanResultKind.Tampered, vm.CurrentResult!.Kind);
        Assert.False(vm.CurrentResult.IsAuthentic);
        Assert.False(vm.CanApproveDispatch);
        Assert.False(vm.CanMarkDispatchSent);

        // Tampered movement receipt
        var movement = inventory.GetMovementDetails().First();
        var validMovQr = qrCodeService.CreateMovementTicketQr(movement);
        var fakeCode = validMovQr.VerificationCode == "ABCDEF1234567890" ? "1234567890ABCDEF" : "ABCDEF1234567890";
        var fakeMovPayload = validMovQr.Payload[..^codeLen] + fakeCode;
        var movResolution = qrScanner.ResolveScannedText(fakeMovPayload);
        Assert.Equal(QrScanResultKind.Tampered, movResolution.Kind);
        Assert.False(movResolution.IsAuthentic);
    }

    /// <summary>
    /// Verifies QR authentication uses keyed HMAC-SHA256 persisted per store in SQLite:
    /// unkeyed SHA-256 digests and tags signed with a different store's secret key are rejected as tampered.
    /// </summary>
    [Fact]
    public void QrAuthentication_RequiresStoreHmacSha256KeyAndRejectsUnkeyedSha256OrForeignKey()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var keyProvider = provider.GetRequiredService<IQrSigningKeyProvider>();
        var qrCodeService = provider.GetRequiredService<IQrCodeService>();
        var qrScanner = provider.GetRequiredService<IQrScannerService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var dispatchService = provider.GetRequiredService<IDispatchService>();

        // 1. Key is 256-bit and persists across separate providers pointing to the same database
        var storeKey = keyProvider.GetQrHmacKey();
        Assert.Equal(32, storeKey.Length);
        using (var restartedProvider = BuildProvider())
        {
            var reloadedKey = restartedProvider.GetRequiredService<IQrSigningKeyProvider>().GetQrHmacKey();
            Assert.Equal(storeKey, reloadedKey);
        }

        var product = inventory.GetProductStockSummary().First(p => p.TotalStock >= 4);
        var order = dispatchService.CreatePendingDispatch(new CreateDispatchRequest(
            product.ProductId,
            2,
            "Diana Torres",
            "Carrera 7 #45-20",
            DispatchPaymentMethod.CashOnDelivery));

        var authenticQr = qrCodeService.CreateDispatchConfirmationQr(order);
        Assert.Equal(QrPayloadBuilder.VerificationCodeLength, authenticQr.VerificationCode.Length);

        // 2. Hyphenated fallback code resolves authentically
        var hyphenatedCode = $"{authenticQr.VerificationCode[..4]}-{authenticQr.VerificationCode[4..8]}-{authenticQr.VerificationCode[8..12]}-{authenticQr.VerificationCode[12..]}";
        var fallbackResult = qrScanner.ResolveScannedText(hyphenatedCode);
        Assert.Equal(QrScanResultKind.Dispatch, fallbackResult.Kind);
        Assert.True(fallbackResult.IsAuthentic);

        // 3. Forged payload using plain unkeyed SHA-256 must be rejected as tampered
        var seed = $"ENV|{order.Id}|{order.ProductSku}|{order.Quantity}|{QrPayloadBuilder.SanitizeSegment(order.RecipientName)}|{order.CreatedAt:yyyyMMddHHmm}";
        var plainShaCode = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(seed)))[..QrPayloadBuilder.VerificationCodeLength];
        var plainShaPayload = $"SF:ENV|{order.FolioCode}|{order.ProductSku}|{order.Quantity}|{plainShaCode}";
        var plainShaResult = qrScanner.ResolveScannedText(plainShaPayload);
        Assert.Equal(QrScanResultKind.Tampered, plainShaResult.Kind);
        Assert.False(plainShaResult.IsAuthentic);

        // 4. Payload signed with a different 256-bit HMAC key (another store) must be rejected as tampered
        var foreignKey = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
        var (foreignPayload, _) = QrPayloadBuilder.BuildDispatchPayload(
            order.Id,
            order.ProductSku,
            order.Quantity,
            order.RecipientName,
            order.CreatedAt,
            foreignKey);
        var foreignResult = qrScanner.ResolveScannedText(foreignPayload);
        Assert.Equal(QrScanResultKind.Tampered, foreignResult.Kind);
        Assert.False(foreignResult.IsAuthentic);

        // 5. Short/weak HMAC keys are rejected defensively
        Assert.Throws<ArgumentException>(() => QrPayloadBuilder.ComputeVerificationCode("seed", new byte[8]));
    }

    /// <summary>
    /// Verifies dispatch QR stays authentic across lifecycle transitions (Pending -> Approved -> Dispatched),
    /// enforces role permissions, and integrates with Inventory, Dispatches, and Movements ViewModels.
    /// </summary>
    [Fact]
    public void QrScannerViewModel_SupportsDispatchConfirmationLifecycleRoleGuardsAndViewIntegration()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var auth = provider.GetRequiredService<IAuthService>();
        var userService = provider.GetRequiredService<IUserService>();
        var qrCodeService = provider.GetRequiredService<IQrCodeService>();
        var qrImageReader = provider.GetRequiredService<IQrImageReader>();
        var qrScanner = provider.GetRequiredService<IQrScannerService>();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var dispatchService = provider.GetRequiredService<IDispatchService>();
        var exportService = provider.GetRequiredService<IInventoryExportService>();
        var settings = provider.GetRequiredService<ISettingsService>();

        // Register initial employer administrator and create an employee account to verify both roles
        auth.RegisterInitialAdministrator("admin", "Administrador", "admin123");
        userService.CreateUser("empleado_qr", "Camila Cajera", "emp12345", UserRole.Seller);

        var product = inventory.GetProductStockSummary().First(p => p.TotalStock >= 5);
        var order = dispatchService.CreatePendingDispatch(new CreateDispatchRequest(
            product.ProductId,
            2,
            "Lucía Vargas",
            "Diagonal 20 #8-15",
            DispatchPaymentMethod.CashOnDelivery));
        var dispatchQr = qrCodeService.CreateDispatchConfirmationQr(order);

        var dialogStub = new ScannerDialogStub();

        // 1. Employee can verify authenticity but cannot approve/dispatch
        auth.Login("empleado_qr", "emp12345");
        var empVm = new QrScannerViewModel(qrScanner, dialogStub, qrImageReader, dispatchService, auth);
        empVm.ScannedInputText = dispatchQr.Payload;
        empVm.ScanTextCommand.Execute(null);
        Assert.True(empVm.IsPositiveResult);
        Assert.False(empVm.CanApproveDispatch);
        Assert.False(empVm.CanMarkDispatchSent);

        // 2. Admin approves and then marks dispatched directly from the same QR payload
        auth.Login("admin", "admin123");
        var adminVm = new QrScannerViewModel(qrScanner, dialogStub, qrImageReader, dispatchService, auth, allowLocateDispatch: true);
        Assert.Equal(3, adminVm.GuideSteps.Count);

        adminVm.ScanTextCommand.Execute(null);
        Assert.True(adminVm.IsErrorMessage);

        adminVm.ScannedInputText = dispatchQr.Payload;
        adminVm.ScanTextCommand.Execute(null);
        Assert.True(adminVm.CanApproveDispatch);

        adminVm.ApproveScannedDispatchCommand.Execute(null);
        Assert.True(adminVm.DidModifyDispatches);
        Assert.Equal(DispatchStatus.Approved, adminVm.CurrentResult!.DispatchStatus);
        Assert.True(adminVm.CanMarkDispatchSent);

        adminVm.MarkScannedDispatchSentCommand.Execute(null);
        Assert.Equal(DispatchStatus.Dispatched, adminVm.CurrentResult!.DispatchStatus);
        Assert.False(adminVm.CanMarkDispatchSent);

        adminVm.CopyPayloadCommand.Execute(null);
        Assert.Equal(dispatchQr.Payload, dialogStub.LastCopiedText);

        adminVm.ClearScanCommand.Execute(null);
        Assert.True(adminVm.HasNoResult);
        Assert.Equal(string.Empty, adminVm.ScannedInputText);

        // 3. InventoryViewModel locates scanned product in table
        var inventoryVm = new InventoryViewModel(
            catalog,
            inventory,
            exportService,
            dialogStub,
            settings,
            dispatchService: dispatchService,
            authService: auth,
            qrCodeService: qrCodeService,
            qrScannerService: qrScanner,
            qrImageReader: qrImageReader);

        var productQr = qrCodeService.CreateProductQr(product, "USD");
        dialogStub.OnShowQrScanner = vm =>
        {
            vm.ScannedInputText = productQr.Payload;
            vm.ScanTextCommand.Execute(null);
            Assert.True(vm.CanLocateProduct);
            vm.LocateProductCommand.Execute(null);
        };

        inventoryVm.OpenQrScannerCommand.Execute(null);
        Assert.Equal(product.ProductSku, inventoryVm.SearchText);
        Assert.Contains(product.ProductSku, inventoryVm.StatusMessage);

        // 4. DispatchesViewModel locates scanned dispatch in table
        var dispatchesVm = new DispatchesViewModel(
            dispatchService,
            inventory,
            dialogStub,
            settingsService: settings,
            authService: auth,
            qrCodeService: qrCodeService,
            qrScannerService: qrScanner,
            qrImageReader: qrImageReader);

        dialogStub.OnShowQrScanner = vm =>
        {
            vm.ScannedInputText = dispatchQr.VerificationCode;
            vm.ScanTextCommand.Execute(null);
            Assert.True(vm.CanLocateDispatch);
            vm.LocateDispatchCommand.Execute(null);
        };

        dispatchesVm.OpenQrScannerCommand.Execute(null);
        Assert.NotNull(dispatchesVm.SelectedDispatch);
        Assert.Equal(order.Id, dispatchesVm.SelectedDispatch!.Id);

        // 5. MovementsViewModel opens QR scanner from header
        var movementsVm = new MovementsViewModel(
            inventory,
            catalog,
            dialogStub,
            settings,
            authService: auth,
            userService: userService,
            qrCodeService: qrCodeService,
            qrScannerService: qrScanner,
            qrImageReader: qrImageReader);

        var openedInMovements = false;
        dialogStub.OnShowQrScanner = vm =>
        {
            openedInMovements = true;
            vm.ScannedInputText = "https://stockflow.local/catalogo";
            vm.ScanTextCommand.Execute(null);
            Assert.True(vm.CanOpenWebUrl);
            vm.OpenWebUrlCommand.Execute(null);
        };

        movementsVm.OpenQrScannerCommand.Execute(null);
        Assert.True(openedInMovements);
        Assert.Equal("https://stockflow.local/catalogo", dialogStub.LastOpenedUrl);
    }

    /// <summary>
    /// Regression test for AUD-036: WPF QR and barcode image readers must reject oversized files and payloads
    /// before attempting bitmap decoding or huge pixel buffer allocation.
    /// </summary>
    [Fact]
    public void ImageReaders_RejectOversizedImagePayloadsBeforePixelAllocation()
    {
        using var provider = BuildProvider();
        var qrReader = new WpfQrImageReader(provider.GetRequiredService<IQrDecoder>());
        var barcodeReader = new WpfBarcodeImageReader(provider.GetRequiredService<IBarcodeDecoder>());

        var oversized = new byte[WpfQrImageReader.MaxImageFileBytes + 1];
        Assert.Throws<InvalidOperationException>(() => qrReader.DecodeQrFromImageBytes(oversized));
        Assert.Throws<InvalidOperationException>(() => barcodeReader.DecodeBarcodeFromImageBytes(oversized));
    }

    private ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(_tempDirectory);
        return services.BuildServiceProvider();
    }

    /// <summary>
    /// Cleans up temporary SQLite and QR image files.
    /// </summary>
    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDirectory))
            Directory.Delete(_tempDirectory, recursive: true);
    }

    private sealed class ScannerDialogStub : IDialogService
    {
        public Action<QrScannerViewModel>? OnShowQrScanner { get; set; }
        public string? LastCopiedText { get; private set; }
        public string? LastOpenedUrl { get; private set; }

        public bool ShowProductForm(ProductFormViewModel viewModel) => false;
        public bool ShowSupplierForm(SupplierFormViewModel viewModel) => false;
        public bool ShowMovementForm(MovementFormViewModel viewModel) => false;
        public bool Confirm(string message, string title) => true;
        public string? ShowSaveFileDialog(string defaultFileName, string filter) => null;
        public void CopyTextToClipboard(string text) => LastCopiedText = text;
        public void OpenExternalUrl(string url) => LastOpenedUrl = url;
        public void ShowQrScanner(QrScannerViewModel viewModel) => OnShowQrScanner?.Invoke(viewModel);
    }
}
