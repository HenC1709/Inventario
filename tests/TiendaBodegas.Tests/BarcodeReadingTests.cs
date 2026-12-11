using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Extensions.DependencyInjection;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.UI;
using TiendaBodegas.UI.Behaviors;
using TiendaBodegas.UI.Services;
using TiendaBodegas.UI.ViewModels;
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// Unit and integration tests for E6.4 barcode reading: round-trip PNG encode/decode via ZXing.Net,
/// live manual-entry feedback, near-match suggestions, on-the-fly sales and stock adjustments,
/// QR/barcode reveal animations, and typography/sharpness visual invariants.
/// </summary>
[Collection(WpfStaticStateCollection.Name)]
public class BarcodeReadingTests : IDisposable
{
    private readonly string _tempDirectory;

    /// <summary>
    /// Initializes an isolated temporary directory for each test execution.
    /// </summary>
    public BarcodeReadingTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "TiendaBodegasE64BarcodeReadTests_" + Guid.NewGuid().ToString("N"));
    }

    /// <summary>
    /// Verifies full E6.3 -> E6.4 round-trip: generate Code 128 and internal EAN-13 PNGs,
    /// decode from disk via <see cref="IBarcodeImageReader"/>, and resolve to the exact inventory product.
    /// </summary>
    [Fact]
    public void RoundTrip_GenerateBarcodePngDecodeFromImageAndResolveProduct()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var barcodeService = provider.GetRequiredService<IBarcodeService>();
        var imageReader = provider.GetRequiredService<IBarcodeImageReader>();
        var scanner = provider.GetRequiredService<IBarcodeScannerService>();
        var inventory = provider.GetRequiredService<IInventoryService>();

        Directory.CreateDirectory(_tempDirectory);
        var product = inventory.GetProductStockSummary().First(p => p.TotalStock >= 5);

        // 1. Code 128 SKU round-trip
        var code128Artifact = barcodeService.CreateProductBarcode(product, BarcodeSymbology.Code128, "USD");
        var code128Path = Path.Combine(_tempDirectory, "code128.png");
        File.WriteAllBytes(code128Path, code128Artifact.PngBytes);

        var decoded128 = imageReader.DecodeBarcodeFromImageFile(code128Path);
        Assert.Equal(product.ProductSku, decoded128);

        var resolved128 = scanner.ResolveScannedCode(decoded128!);
        Assert.Equal(BarcodeScanResultKind.ProductFound, resolved128.Kind);
        Assert.True(resolved128.IsFound);
        Assert.Equal(product.ProductId, resolved128.Product!.ProductId);

        // 2. Internal GS1 EAN-13 round-trip (derived from alphanumeric SKU)
        var ean13Artifact = barcodeService.CreateProductBarcode(product, BarcodeSymbology.Ean13, "USD");
        var ean13Path = Path.Combine(_tempDirectory, "ean13.png");
        File.WriteAllBytes(ean13Path, ean13Artifact.PngBytes);

        var decodedEan13 = imageReader.DecodeBarcodeFromImageFile(ean13Path);
        Assert.Equal(ean13Artifact.EncodedValue, decodedEan13);

        var resolvedEan13 = scanner.ResolveScannedCode(decodedEan13!);
        Assert.Equal(BarcodeScanResultKind.ProductFound, resolvedEan13.Kind);
        Assert.Equal(product.ProductId, resolvedEan13.Product!.ProductId);
    }

    /// <summary>
    /// Verifies live manual-entry feedback guides users digit-by-digit, catches EAN-13 check-digit typos,
    /// confirms exact matches before pressing Enter, and offers clickable suggestions when a code is partial.
    /// </summary>
    [Fact]
    public void BarcodeScanner_ProvidesLiveManualFeedbackAndNearMatchSuggestions()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var scanner = provider.GetRequiredService<IBarcodeScannerService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var product = inventory.GetProductStockSummary().First();
        var internalEan = BarcodeValueHelper.DeriveInternalEan13(product.ProductId, product.ProductSku);

        // Empty input -> Neutral
        var emptyFb = scanner.EvaluateManualInput("");
        Assert.Equal(ManualBarcodeFeedbackTone.Neutral, emptyFb.Tone);
        Assert.False(emptyFb.CanSubmit);

        // Exact SKU -> Ready with matched product
        var skuFb = scanner.EvaluateManualInput(product.ProductSku);
        Assert.Equal(ManualBarcodeFeedbackTone.Ready, skuFb.Tone);
        Assert.Equal(product.ProductId, skuFb.MatchedProductId);

        // 12 digits of internal EAN-13 -> Ready predicting the 13th digit
        var twelveDigitFb = scanner.EvaluateManualInput(internalEan[..12]);
        Assert.Equal(ManualBarcodeFeedbackTone.Ready, twelveDigitFb.Tone);
        Assert.Equal(product.ProductId, twelveDigitFb.MatchedProductId);

        // 13 digits with wrong check digit -> Warning catching the manual typo
        var wrongLastDigit = ((internalEan[12] - '0' + 1) % 10).ToString();
        var badEan = internalEan[..12] + wrongLastDigit;
        var typoFb = scanner.EvaluateManualInput(badEan);
        Assert.Equal(ManualBarcodeFeedbackTone.Warning, typoFb.Tone);
        Assert.Contains(internalEan[12].ToString(), typoFb.HelperText);

        var badResolution = scanner.ResolveScannedCode(badEan);
        Assert.Equal(BarcodeScanResultKind.InvalidInput, badResolution.Kind);
        Assert.False(badResolution.IsFound);

        // Partial text -> Info + clickable suggestions on lookup
        var partialQuery = product.ProductName.Split(' ')[0];
        var partialFb = scanner.EvaluateManualInput(partialQuery);
        Assert.Equal(ManualBarcodeFeedbackTone.Info, partialFb.Tone);

        var notFoundWithSuggestions = scanner.ResolveScannedCode(partialQuery);
        Assert.Equal(BarcodeScanResultKind.NotFound, notFoundWithSuggestions.Kind);
        Assert.True(notFoundWithSuggestions.HasSuggestions);
        Assert.Contains(notFoundWithSuggestions.Suggestions!, s => s.ProductId == product.ProductId);
    }

    /// <summary>
    /// Verifies on-the-fly sales registration, quick stock adjustments, reveal events,
    /// and integration with both <see cref="InventoryViewModel"/> and <see cref="MovementsViewModel"/>.
    /// </summary>
    [Fact]
    public void BarcodeScannerViewModel_SupportsSalesStockAdjustmentsRevealEventsAndViewIntegration()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var exportService = provider.GetRequiredService<IInventoryExportService>();
        var settings = provider.GetRequiredService<ISettingsService>();
        var barcodeScanner = provider.GetRequiredService<IBarcodeScannerService>();
        var barcodeImageReader = provider.GetRequiredService<IBarcodeImageReader>();

        var product = inventory.GetProductStockSummary().First(p => p.TotalStock >= 10);
        var initialStock = product.TotalStock;
        var dialogStub = new BarcodeScannerDialogStub();

        // 1. Direct ViewModel flow: reveal events, quick sale, +1/-1/+N stock adjustments
        var vm = new BarcodeScannerViewModel(
            barcodeScanner,
            inventory,
            dialogStub,
            barcodeImageReader,
            settings,
            allowLocateProduct: true);

        var revealLog = new List<bool>();
        vm.ScanResultRevealed += isAlert => revealLog.Add(isAlert);

        vm.ScannedInputText = "NO-EXISTE-999";
        vm.ScanCodeCommand.Execute(null);
        Assert.True(vm.IsAlertResult);
        Assert.Contains(true, revealLog);

        vm.ScannedInputText = product.ProductSku;
        Assert.True(vm.IsFeedbackReady);
        vm.ScanCodeCommand.Execute(null);
        Assert.True(vm.IsFoundResult);
        Assert.False(revealLog.Last());

        // Quick sale of 2 units
        vm.IncreaseQuantityCommand.Execute(null);
        Assert.Equal(2, vm.ActionQuantity);
        vm.RegisterSaleCommand.Execute(null);
        Assert.True(vm.DidModifyInventory);
        Assert.Equal(initialStock - 2, inventory.GetTotalStockByProduct(product.ProductId));

        // +1 and -1 quick stock adjustments
        vm.QuickAddStockCommand.Execute(null);
        Assert.Equal(initialStock - 1, inventory.GetTotalStockByProduct(product.ProductId));
        vm.QuickRemoveStockCommand.Execute(null);
        Assert.Equal(initialStock - 2, inventory.GetTotalStockByProduct(product.ProductId));

        // 2. InventoryViewModel integration: locates product and reloads modified stock
        var inventoryVm = new InventoryViewModel(
            catalog,
            inventory,
            exportService,
            dialogStub,
            settings,
            barcodeScannerService: barcodeScanner,
            barcodeImageReader: barcodeImageReader);

        Assert.True(inventoryVm.HasBarcodeScannerService);
        dialogStub.OnShowBarcodeScanner = scannerVm =>
        {
            scannerVm.ScannedInputText = product.ProductSku;
            scannerVm.ScanCodeCommand.Execute(null);
            scannerVm.QuickAddStockCommand.Execute(null);
            scannerVm.LocateProductCommand.Execute(null);
        };

        inventoryVm.OpenBarcodeScannerCommand.Execute(null);
        Assert.Equal(product.ProductSku, inventoryVm.SearchText);
        Assert.Equal(initialStock - 1, inventory.GetTotalStockByProduct(product.ProductId));

        // 3. MovementsViewModel integration: registers quick sale from Ventas tab
        var movementsVm = new MovementsViewModel(
            inventory,
            catalog,
            dialogStub,
            settings,
            barcodeScannerService: barcodeScanner,
            barcodeImageReader: barcodeImageReader);

        Assert.True(movementsVm.HasBarcodeScannerService);
        var beforeMovements = movementsVm.Movements.Count;
        dialogStub.OnShowBarcodeScanner = scannerVm =>
        {
            scannerVm.ScannedInputText = product.ProductSku;
            scannerVm.ScanCodeCommand.Execute(null);
            scannerVm.RegisterSaleCommand.Execute(null);
        };

        movementsVm.OpenBarcodeScannerCommand.Execute(null);
        Assert.True(movementsVm.Movements.Count > beforeMovements);
    }

    /// <summary>
    /// Verifies QR reveal events, <see cref="AnimationHelper.PlayScanResultReveal"/> in full and reduced-motion modes,
    /// upgraded font families, and removal of blurry DropShadowEffect from content-bearing card styles.
    /// </summary>
    [Fact]
    public void RevealAnimations_FontFamiliesAndCrispCardStyles_MeetVisualQualityInvariants()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var qrCodeService = provider.GetRequiredService<IQrCodeService>();
        var qrScanner = provider.GetRequiredService<IQrScannerService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var product = inventory.GetProductStockSummary().First();
        var dialogStub = new BarcodeScannerDialogStub();

        // QR scanner reveal event fires on both authentic and alert scans
        var qrScanVm = new QrScannerViewModel(qrScanner, dialogStub);
        var qrRevealFlags = new List<bool>();
        qrScanVm.ScanResultRevealed += isAlert => qrRevealFlags.Add(isAlert);

        qrScanVm.ScannedInputText = qrCodeService.CreateProductQr(product, "USD").Payload;
        qrScanVm.ScanTextCommand.Execute(null);
        Assert.Equal([false], qrRevealFlags);

        qrScanVm.ScannedInputText = "SF:ENV|#ENV-9999|SKU-NONE|1|DEADBEEF";
        qrScanVm.ScanTextCommand.Execute(null);
        Assert.Equal([false, true], qrRevealFlags);

        // QR preview fires ArtifactGenerated when custom QR is created
        var qrPreviewVm = new QrCodePreviewViewModel(qrCodeService, dialogStub);
        var generatedCount = 0;
        qrPreviewVm.ArtifactGenerated += () => generatedCount++;
        qrPreviewVm.CustomTitle = "Tienda";
        qrPreviewVm.CustomContent = "https://stockflow.local";
        qrPreviewVm.GenerateCustomQrCommand.Execute(null);
        Assert.Equal(1, generatedCount);

        // STA check: PlayScanResultReveal + crisp font & no-shadow-blur card styles
        Exception? staException = null;
        var staThread = new Thread(() =>
        {
            try
            {
                WpfTestResources.EnsurePackAndResourceAssembly();

                var panel = new Border();
                AnimationHelper.ReducedMotionOverride = false;
                AnimationHelper.PlayScanResultReveal(panel, durationMs: 180);
                Assert.NotNull(panel.RenderTransform);

                AnimationHelper.ReducedMotionOverride = true;
                AnimationHelper.PlayScanResultReveal(panel, durationMs: 180);
                Assert.Equal(1.0, panel.Opacity);

                var resources = new ResourceDictionary();
                resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/StockFlow;component/Themes/Colors.xaml", UriKind.Absolute)
                });
                resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/StockFlow;component/Themes/Controls.xaml", UriKind.Absolute)
                });

                Assert.NotNull(resources["DisplayFontFamily"]);
                Assert.Contains("Segoe UI", resources["AppFontFamily"]!.ToString()!, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("Cascadia Mono", resources["MonoFontFamily"]!.ToString()!, StringComparison.OrdinalIgnoreCase);

                var cardStyle = Assert.IsType<Style>(resources["CardBorderStyle"]);
                Assert.DoesNotContain(cardStyle.Setters.OfType<Setter>(), s => s.Property == UIElement.EffectProperty);
                var kpiStyle = Assert.IsType<Style>(resources["KpiCardStyle"]);
                Assert.DoesNotContain(kpiStyle.Setters.OfType<Setter>(), s => s.Property == UIElement.EffectProperty);
            }
            catch (Exception ex)
            {
                staException = ex;
            }
            finally
            {
                AnimationHelper.ReducedMotionOverride = null;
            }
        });

        staThread.SetApartmentState(ApartmentState.STA);
        staThread.Start();
        staThread.Join();

        if (staException != null)
            throw staException;
    }

    /// <summary>
    /// Regression tests for AUD-027: accented SKU in BarcodeLabelViewModel studio mode, FileFormatException in image
    /// scanners, int32 overflow in ZXing BGRA32 decoders, and oversized QR payloads in QrCoderService.
    /// </summary>
    [Fact]
    public void Aud027_BarcodeAndQrHandlers_HandleInvalidInputsCorruptImagesAndOverflowsSafely()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var barcodeService = provider.GetRequiredService<IBarcodeService>();
        var barcodeScanner = provider.GetRequiredService<IBarcodeScannerService>();
        var qrCodeService = provider.GetRequiredService<IQrCodeService>();
        var qrScanner = provider.GetRequiredService<IQrScannerService>();
        var inventory = provider.GetRequiredService<IInventoryService>();

        // 1. Accented SKU in studio mode must not crash constructor or product switching.
        var accentedProduct = new ProductStockSummaryDto(
            ProductId: 99,
            ProductSku: "CAFÉ-001",
            ProductName: "Café Molido",
            Category: "Bebidas",
            SupplierId: null,
            SupplierName: "Sin proveedor",
            PurchasePrice: 10m,
            SalePrice: 15m,
            MinStock: 5,
            TotalStock: 10,
            IsLowStock: false,
            IsOutOfStock: false,
            StockStatusLabel: "En Stock");

        var labelDialog = new BarcodeScannerDialogStub();
        var labelVm = new BarcodeLabelViewModel(
            barcodeService,
            labelDialog,
            product: null,
            batchProducts: new[] { accentedProduct });

        Assert.Null(labelVm.CurrentArtifact);
        Assert.True(labelVm.IsErrorMessage);
        Assert.False(string.IsNullOrWhiteSpace(labelVm.StatusMessage));

        // 2. Corrupt/truncated PNG triggering FileFormatException is handled in both image scanners.
        var corruptPath = Path.Combine(_tempDirectory, "corrupt.png");
        File.WriteAllBytes(corruptPath, new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x00 });
        var imageDialog = new BarcodeScannerDialogStub { NextOpenFilePath = corruptPath };

        var barcodeScanVm = new BarcodeScannerViewModel(
            barcodeScanner,
            inventory,
            imageDialog,
            new ThrowingFormatBarcodeImageReader());
        barcodeScanVm.ScanImageFileCommand.Execute(null);
        Assert.True(barcodeScanVm.IsErrorMessage);
        Assert.Contains("No se pudo leer la imagen", barcodeScanVm.StatusMessage);

        var qrScanVm = new QrScannerViewModel(
            qrScanner,
            imageDialog,
            new ThrowingFormatQrImageReader());
        qrScanVm.ScanImageFileCommand.Execute(null);
        Assert.True(qrScanVm.IsErrorMessage);
        Assert.Contains("No se pudo leer la imagen", qrScanVm.StatusMessage);

        // 3. Large dimensions that overflow 32-bit int (32768 * 32768 * 4 == 0) must return null safely.
        var zxingBarcode = new TiendaBodegas.Infrastructure.Services.ZXingBarcodeDecoder();
        var zxingQr = new TiendaBodegas.Infrastructure.Services.ZXingQrDecoder();
        Assert.Null(zxingBarcode.DecodeBarcodeFromBgra32(new byte[16], 32768, 32768));
        Assert.Null(zxingQr.DecodeQrFromBgra32(new byte[16], 32768, 32768));

        // 4. Oversized QR payload must throw ArgumentException instead of QRCoder.DataTooLongException.
        Assert.Throws<ArgumentException>(() => qrCodeService.CreateCustomQr("Texto largo", new string('A', 3000)));
        Assert.Throws<ArgumentException>(() => qrCodeService.GeneratePng(new string('A', 2000), thermalOptimized: true));

        var previewVm = new QrCodePreviewViewModel(qrCodeService, labelDialog);
        previewVm.CustomTitle = "Demasiado largo";
        previewVm.CustomContent = new string('A', 3000);
        previewVm.GenerateCustomQrCommand.Execute(null);
        Assert.True(previewVm.IsErrorMessage);
        Assert.Contains("capacidad máxima", previewVm.StatusMessage, StringComparison.OrdinalIgnoreCase);
    }

    private ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(_tempDirectory);
        services.AddOfflineTestExchangeRates();
        return services.BuildServiceProvider();
    }

    /// <summary>
    /// Cleans up temporary SQLite and decoded image files.
    /// </summary>
    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDirectory))
            Directory.Delete(_tempDirectory, recursive: true);
    }

    private sealed class BarcodeScannerDialogStub : IDialogService
    {
        public Action<BarcodeScannerViewModel>? OnShowBarcodeScanner { get; set; }
        public string? NextOpenFilePath { get; set; }

        public bool ShowProductForm(ProductFormViewModel viewModel) => false;
        public bool ShowSupplierForm(SupplierFormViewModel viewModel) => false;
        public bool ShowMovementForm(MovementFormViewModel viewModel) => false;
        public bool Confirm(string message, string title) => true;
        public string? ShowSaveFileDialog(string defaultFileName, string filter) => null;
        public string? ShowOpenFileDialog(string filter) => NextOpenFilePath;
        public void ShowBarcodeScanner(BarcodeScannerViewModel viewModel) => OnShowBarcodeScanner?.Invoke(viewModel);
    }

    private sealed class ThrowingFormatBarcodeImageReader : IBarcodeImageReader
    {
        public string? DecodeBarcodeFromImageFile(string imagePath) =>
            throw new FileFormatException("Imagen PNG corrupta o truncada.");
    }

    private sealed class ThrowingFormatQrImageReader : IQrImageReader
    {
        public string? DecodeQrFromImageFile(string imagePath) =>
            throw new FileFormatException("Imagen PNG corrupta o truncada.");
    }
}
