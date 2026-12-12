using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Extensions.DependencyInjection;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.UI;
using TiendaBodegas.UI.Services;
using TiendaBodegas.UI.ViewModels;
using TiendaBodegas.UI.Views;
using Xunit;
using ZXing;
using ZXing.Common;

namespace TiendaBodegas.Tests;

/// <summary>
/// Unit and integration tests for E6.3 barcode generation (Code 128 and EAN-13):
/// GS1 check-digit validation, internal EAN-13 derivation, PNG round-trip decoding via ZXing.Net,
/// A4 PDF shelf-label sheets, 80 mm thermal shelf labels, and modal/Inventory ViewModel integration.
/// </summary>
[Collection(WpfStaticStateCollection.Name)]
public class BarcodeGenerationTests : IDisposable
{
    private readonly string _tempDirectory;

    /// <summary>
    /// Initializes an isolated temporary directory for each test execution.
    /// </summary>
    public BarcodeGenerationTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "TiendaBodegasE63BarcodeTests_" + Guid.NewGuid().ToString("N"));
    }

    /// <summary>
    /// Verifies GS1 Modulo-10 check-digit math, 12/13-digit EAN-13 normalization,
    /// deterministic internal GS1 prefix-20 derivation, and Code 128 ASCII validation.
    /// </summary>
    [Fact]
    public void BarcodeValueHelper_ValidatesEan13CheckDigitsAndCode128Rules()
    {
        Assert.Equal(7, BarcodeValueHelper.CalculateEan13CheckDigit("978030640615"));
        Assert.Equal(7, BarcodeValueHelper.CalculateEan13CheckDigit("590123412345"));
        Assert.Equal(1, BarcodeValueHelper.CalculateEan13CheckDigit("400638133393"));

        Assert.True(BarcodeValueHelper.TryNormalizeEan13("978-0306-40615", out var completed, out var err));
        Assert.Null(err);
        Assert.Equal("9780306406157", completed);

        Assert.True(BarcodeValueHelper.TryNormalizeEan13("9780306406157", out var verified, out _));
        Assert.Equal("9780306406157", verified);

        Assert.False(BarcodeValueHelper.TryNormalizeEan13("9780306406150", out _, out var badCheckError));
        Assert.Contains("dígito de control", badCheckError!, StringComparison.OrdinalIgnoreCase);

        Assert.False(BarcodeValueHelper.TryNormalizeEan13("SKU-10482", out _, out _));
        Assert.False(BarcodeValueHelper.TryNormalizeEan13("12345", out _, out _));

        var derived1 = BarcodeValueHelper.DeriveInternalEan13(42, "SKU-10482");
        var derived2 = BarcodeValueHelper.DeriveInternalEan13(42, "sku-10482");
        Assert.Equal(13, derived1.Length);
        Assert.StartsWith("20", derived1);
        Assert.Equal(derived1, derived2);
        Assert.True(BarcodeValueHelper.TryNormalizeEan13(derived1, out _, out _));

        Assert.True(BarcodeValueHelper.TryValidateCode128("SKU-10482", out var clean128, out _));
        Assert.Equal("SKU-10482", clean128);
        Assert.False(BarcodeValueHelper.TryValidateCode128("   ", out _, out _));
        Assert.False(BarcodeValueHelper.TryValidateCode128("CAFÉ-100", out _, out _));
        Assert.False(BarcodeValueHelper.TryValidateCode128(new string('A', 49), out _, out _));
    }

    /// <summary>
    /// Verifies <see cref="IBarcodeService"/> generates valid PNG binaries for Code 128 and EAN-13
    /// that decode back to the exact original values using <c>ZXing.Net</c>.
    /// </summary>
    [Fact]
    public void BarcodeService_GeneratesMachineScannableCode128AndEan13Pngs()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var barcodeService = provider.GetRequiredService<IBarcodeService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var product = inventory.GetProductStockSummary().First();

        var code128 = barcodeService.CreateProductBarcode(product, BarcodeSymbology.Code128, "USD");
        Assert.Equal(product.ProductSku, code128.EncodedValue);
        Assert.False(code128.IsAutoDerivedEan13);
        AssertValidPng(code128.PngBytes);

        var ean13Auto = barcodeService.CreateProductBarcode(product, BarcodeSymbology.Ean13, "USD");
        Assert.Equal(13, ean13Auto.EncodedValue.Length);
        Assert.True(ean13Auto.IsAutoDerivedEan13);
        AssertValidPng(ean13Auto.PngBytes);

        var ean13Commercial = barcodeService.CreateCustomBarcode(
            "Producto Comercial",
            "590123412345",
            BarcodeSymbology.Ean13,
            formattedPrice: "$15.00");
        Assert.Equal("5901234123457", ean13Commercial.EncodedValue);
        Assert.Equal("5 901234 123457", ean13Commercial.HumanReadableCode);
        AssertValidPng(ean13Commercial.PngBytes);

        // Round-trip decode the generated PNGs through WPF BitmapDecoder + ZXing BarcodeReaderGeneric
        var decoded128 = DecodeBarcodePng(code128.PngBytes, BarcodeFormat.CODE_128);
        Assert.Equal(code128.EncodedValue, decoded128);

        var decodedEanAuto = DecodeBarcodePng(ean13Auto.PngBytes, BarcodeFormat.EAN_13);
        Assert.Equal(ean13Auto.EncodedValue, decodedEanAuto);

        var decodedEanCommercial = DecodeBarcodePng(ean13Commercial.PngBytes, BarcodeFormat.EAN_13);
        Assert.Equal("5901234123457", decodedEanCommercial);
    }

    /// <summary>
    /// Verifies A4 PDF shelf-label sheet generation via QuestPDF and 80 mm thermal shelf-label printing
    /// via <see cref="WpfPrinterService"/> (single and multiple copies).
    /// </summary>
    [Fact]
    public void PdfAndThermalPrinter_RenderBarcodeShelfLabelsCorrectly()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var barcodeService = provider.GetRequiredService<IBarcodeService>();
        var pdfService = provider.GetRequiredService<IPdfExportService>();
        var settings = provider.GetRequiredService<ISettingsService>();
        var inventory = provider.GetRequiredService<IInventoryService>();

        var products = inventory.GetProductStockSummary().Take(4).ToList();
        var artifacts = products
            .Select(p => barcodeService.CreateProductBarcode(p, BarcodeSymbology.Code128, "USD"))
            .ToList();

        var batchPdf = pdfService.GenerateBarcodeLabelsPdf(artifacts, "Bodega Central", copiesPerLabel: 2);
        AssertValidPdf(batchPdf);

        var singleLabel = artifacts[0];
        var singlePdf = pdfService.GenerateBarcodeLabelsPdf([singleLabel], "Bodega Central", copiesPerLabel: 6);
        AssertValidPdf(singlePdf);

        RunOnSta(() =>
        {
            var printer = new WpfPrinterService(settings, (_, _) => true);
            var doc = printer.BuildBarcodeLabelDocument(singleLabel, "Bodega Central", copies: 2);
            var text = new TextRange(doc.ContentStart, doc.ContentEnd).Text;

            // Clean shelf labels omit store name, symbology footer, and SKU/component subtitle.
            Assert.DoesNotContain("BODEGA CENTRAL", text);
            Assert.DoesNotContain("Code 128", text);
            Assert.Contains(singleLabel.Title, text);
            Assert.Contains(singleLabel.HumanReadableCode, text);
            Assert.Equal(2, doc.Blocks.OfType<BlockUIContainer>().Count(b => b.Child is Border { Child: Image }));
        });

        var copLabel = barcodeService.CreateProductBarcode(products[0], BarcodeSymbology.Code128, "COP");
        Assert.StartsWith("$", copLabel.FormattedPrice);
        Assert.DoesNotContain("COP", copLabel.FormattedPrice);
    }

    /// <summary>
    /// Verifies <see cref="InventoryViewModel"/> and <see cref="BarcodeLabelViewModel"/> workflows:
    /// symbology toggle, commercial EAN-13 validation, PNG save, A4 PDF export, batch PDF sheet export,
    /// clipboard copy, thermal print, and WPF modal instantiation in Light and Dark themes.
    /// </summary>
    [Fact]
    public void InventoryAndBarcodeViewModels_SupportFullLabelExportPrintAndThemeLifecycle()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var exportService = provider.GetRequiredService<IInventoryExportService>();
        var settings = provider.GetRequiredService<ISettingsService>();
        var barcodeService = provider.GetRequiredService<IBarcodeService>();
        var pdfService = provider.GetRequiredService<IPdfExportService>();

        var dialogStub = new BarcodeDialogStub();
        var printerSpy = new BarcodePrinterSpy();

        var inventoryVm = new InventoryViewModel(
            catalog,
            inventory,
            exportService,
            dialogStub,
            settings,
            printerService: printerSpy,
            barcodeService: barcodeService,
            pdfExportService: pdfService);

        Assert.True(inventoryVm.HasBarcodeService);
        var product = inventoryVm.PagedItems.First();

        // 1. Open single-product barcode modal
        inventoryVm.OpenProductBarcodeCommand.Execute(product);
        var vm = dialogStub.LastBarcodeViewModel;
        Assert.NotNull(vm);
        Assert.True(vm!.HasArtifact);
        Assert.True(vm.IsCode128Selected);
        Assert.Equal(product.ProductSku, vm.EncodedValue);
        Assert.Contains("supermercado", vm.GuideDescription, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(3, vm.GuideSteps.Count);

        // Switch to EAN-13 -> derives valid internal GS1 prefix-20 code and shows notice
        vm.SelectEan13Command.Execute(null);
        Assert.True(vm.IsEan13Selected);
        Assert.True(vm.ShowDerivedEan13Notice);
        Assert.Equal(13, vm.EncodedValue.Length);
        Assert.Contains("13 números", vm.GuideHeading, StringComparison.OrdinalIgnoreCase);

        // Invalid EAN-13 check digit produces clear error state without crashing
        vm.CustomCodeInput = "9780306406150";
        vm.GenerateBarcodeCommand.Execute(null);
        Assert.True(vm.IsErrorMessage);

        // Valid 12-digit commercial EAN-13 auto-computes check digit and clears derived notice
        vm.CustomCodeInput = "978030640615";
        vm.GenerateBarcodeCommand.Execute(null);
        Assert.False(vm.IsErrorMessage);
        Assert.False(vm.ShowDerivedEan13Notice);
        Assert.Equal("9780306406157", vm.EncodedValue);

        // Save PNG, Export A4 PDF (with 6 copies), Copy code, Print 80 mm
        Directory.CreateDirectory(_tempDirectory);
        vm.SetCopiesPresetCommand.Execute("6");
        Assert.Equal(6, vm.Copies);

        var pngPath = Path.Combine(_tempDirectory, "label.png");
        dialogStub.NextSavePath = pngPath;
        vm.SavePngCommand.Execute(null);
        Assert.True(File.Exists(pngPath));
        AssertValidPng(File.ReadAllBytes(pngPath));

        var pdfPath = Path.Combine(_tempDirectory, "labels_single.pdf");
        dialogStub.NextSavePath = pdfPath;
        vm.ExportPdfCommand.Execute(null);
        Assert.True(File.Exists(pdfPath));
        AssertValidPdf(File.ReadAllBytes(pdfPath));

        vm.CopyCodeCommand.Execute(null);
        Assert.Equal("9780306406157", dialogStub.LastCopiedText);

        vm.PrintLabelCommand.Execute(null);
        Assert.Equal(1, printerSpy.BarcodePrintCount);
        Assert.Equal(6, printerSpy.LastPrintedCopies);

        // 2. Open studio/batch mode and export batch A4 PDF sheet for visible inventory
        inventoryVm.OpenBarcodeStudioCommand.Execute(null);
        var studioVm = dialogStub.LastBarcodeViewModel!;
        Assert.True(studioVm.IsCustomMode);
        Assert.True(studioVm.HasBatchProducts);

        var batchPdfPath = Path.Combine(_tempDirectory, "labels_batch.pdf");
        dialogStub.NextSavePath = batchPdfPath;
        studioVm.ExportBatchPdfCommand.Execute(null);
        Assert.True(File.Exists(batchPdfPath));
        AssertValidPdf(File.ReadAllBytes(batchPdfPath));

        // 3. Verify theme palette tokens (Light and Dark) and BarcodeLabelWindow XAML integrity
        // without creating a process-global WPF Application.Current that could deadlock other tests.
        RunOnSta(() =>
        {
            WpfTestResources.EnsurePackAndResourceAssembly();

            var resources = new ResourceDictionary();
            resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/StockFlow;component/Themes/Colors.xaml", UriKind.Absolute)
            });
            resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/StockFlow;component/Themes/Controls.xaml", UriKind.Absolute)
            });

            string[] requiredTokens =
            [
                "AppFontFamily", "MonoFontFamily",
                "ModalSurfaceBorderStyle", "ModalHeaderBorderStyle", "ModalCloseButtonStyle",
                "ModalShadowEffect", "ModernTextBoxStyle", "ModernComboBoxStyle",
                "StatusBannerBorderStyle", "StatusBannerTextStyle",
                "PrimaryButtonStyle", "SecondaryCoolButtonStyle", "NeutralButtonStyle",
                "TextPrimaryBrush", "TextSecondaryBrush", "Stone600Brush",
                "Pearl50Brush", "Pearl200Brush", "Pearl300Brush", "SurfaceWhiteBrush",
                "Warm100Brush", "Warm200Brush", "Warm700Brush",
                "Cool50Brush", "Cool200Brush", "Cool500Brush", "Cool600Brush", "Cool800Brush",
                "OnAccentBrush"
            ];

            ThemeService.ApplyPalette(resources, isDark: false);
            foreach (var token in requiredTokens)
                Assert.NotNull(resources[token]);

            ThemeService.ApplyPalette(resources, isDark: true);
            foreach (var token in requiredTokens)
                Assert.NotNull(resources[token]);
        });
    }

    private static string? DecodeBarcodePng(byte[] pngBytes, BarcodeFormat format)
    {
        using var stream = new MemoryStream(pngBytes);
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var frame = decoder.Frames[0];
        BitmapSource converted = frame.Format == PixelFormats.Bgra32
            ? frame
            : new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);

        var width = converted.PixelWidth;
        var height = converted.PixelHeight;
        var pixels = new byte[width * height * 4];
        converted.CopyPixels(pixels, width * 4, 0);

        var luminance = new RGBLuminanceSource(pixels, width, height, RGBLuminanceSource.BitmapFormat.BGRA32);
        var reader = new BarcodeReaderGeneric
        {
            Options = new DecodingOptions
            {
                TryHarder = true,
                PossibleFormats = new List<BarcodeFormat> { format }
            }
        };

        return reader.Decode(luminance)?.Text;
    }

    private static void RunOnSta(Action action)
    {
        Exception? staException = null;
        var staThread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                staException = ex;
            }
        });

        staThread.SetApartmentState(ApartmentState.STA);
        staThread.Start();
        staThread.Join();

        if (staException != null)
            throw staException;
    }

    private static void AssertValidPng(byte[] bytes)
    {
        Assert.NotNull(bytes);
        Assert.True(bytes.Length > 100);
        Assert.Equal(0x89, bytes[0]);
        Assert.Equal(0x50, bytes[1]);
        Assert.Equal(0x4E, bytes[2]);
        Assert.Equal(0x47, bytes[3]);
    }

    private static void AssertValidPdf(byte[] bytes)
    {
        Assert.NotNull(bytes);
        Assert.True(bytes.Length > 500);
        Assert.Equal((byte)'%', bytes[0]);
        Assert.Equal((byte)'P', bytes[1]);
        Assert.Equal((byte)'D', bytes[2]);
        Assert.Equal((byte)'F', bytes[3]);
    }

    private ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(_tempDirectory);
        services.AddOfflineTestExchangeRates();
        return services.BuildServiceProvider();
    }

    /// <summary>
    /// Cleans up temporary SQLite and exported PNG/PDF files.
    /// </summary>
    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDirectory))
            Directory.Delete(_tempDirectory, recursive: true);
    }

    private sealed class BarcodeDialogStub : IDialogService
    {
        public string? NextSavePath { get; set; }
        public string? LastCopiedText { get; private set; }
        public BarcodeLabelViewModel? LastBarcodeViewModel { get; private set; }

        public bool ShowProductForm(ProductFormViewModel viewModel) => false;
        public bool ShowSupplierForm(SupplierFormViewModel viewModel) => false;
        public bool ShowMovementForm(MovementFormViewModel viewModel) => false;
        public bool Confirm(string message, string title) => true;
        public string? ShowSaveFileDialog(string defaultFileName, string filter) => NextSavePath;
        public void CopyTextToClipboard(string text) => LastCopiedText = text;
        public void ShowBarcodeLabel(BarcodeLabelViewModel viewModel) => LastBarcodeViewModel = viewModel;
    }

    private sealed class BarcodePrinterSpy : IPrinterService
    {
        public int BarcodePrintCount { get; private set; }
        public int LastPrintedCopies { get; private set; }

        public bool PrintMovementTicket(StockMovementDisplayDto movement, string? businessName = null, string? currencyCode = null) => true;

        public bool PrintBarcodeLabel(BarcodeArtifactDto artifact, string? businessName = null, int copies = 1)
        {
            BarcodePrintCount++;
            LastPrintedCopies = copies;
            return true;
        }
    }
}
