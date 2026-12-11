using System.IO;
using System.Windows.Controls;
using System.Windows.Documents;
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
/// Unit and integration tests for E6.1 QR code generation: compact StockFlow payloads,
/// tamper-evident 6-character verification codes, PNG rendering, 80 mm thermal ticket QR embedding,
/// and modal preview/save/print/copy workflows.
/// </summary>
public class QrCodeGenerationTests : IDisposable
{
    private readonly string _tempDirectory;

    /// <summary>
    /// Initializes an isolated temporary directory for each test run.
    /// </summary>
    public QrCodeGenerationTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "TiendaBodegasE61QrTests_" + Guid.NewGuid().ToString("N"));
    }

    /// <summary>
    /// Verifies <see cref="QrPayloadBuilder"/> and <see cref="IQrCodeService"/> generate deterministic compact payloads,
    /// 6-character SHA-256 verification codes, and valid PNG binaries for products, dispatches, movements, and custom text.
    /// </summary>
    [Fact]
    public void QrCodeService_GeneratesValidPngAndDeterministicPayloadsForAllTargets()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var qrService = provider.GetRequiredService<IQrCodeService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var product = inventory.GetProductStockSummary().First();

        var productQr = qrService.CreateProductQr(product, "USD");
        Assert.Equal($"SF:PRD|{product.ProductSku}|{product.ProductId}", productQr.Payload);
        Assert.False(productQr.HasVerificationCode);
        AssertValidPng(productQr.PngBytes);

        var dispatchTicket = new DispatchTicketDto(
            DispatchId: 14,
            MovementId: 1014,
            Date: new DateTime(2026, 11, 30, 14, 30, 0),
            ProductId: product.ProductId,
            ProductSku: product.ProductSku,
            ProductName: product.ProductName,
            Quantity: 2,
            UnitPrice: product.SalePrice,
            TotalAmount: product.SalePrice * 2,
            RecipientName: "Laura Gómez",
            DestinationAddress: "Calle 80 #15-40",
            ReferenceCode: "TRF-201",
            Notes: "Entregar en portería",
            DispatchedBy: "Henry");

        var dispatchQr1 = qrService.CreateDispatchConfirmationQr(dispatchTicket);
        var dispatchQr2 = qrService.CreateDispatchConfirmationQr(dispatchTicket);
        Assert.True(dispatchQr1.HasVerificationCode);
        Assert.Equal(QrPayloadBuilder.VerificationCodeLength, dispatchQr1.VerificationCode.Length);
        Assert.Equal(dispatchQr1.VerificationCode, dispatchQr2.VerificationCode);
        Assert.StartsWith("SF:ENV|#ENV-0014|", dispatchQr1.Payload);
        Assert.EndsWith($"|{dispatchQr1.VerificationCode}", dispatchQr1.Payload);
        AssertValidPng(dispatchQr1.PngBytes);

        var movement = inventory.GetMovementDetails().First();
        var movementQr = qrService.CreateMovementTicketQr(movement);
        Assert.True(movementQr.HasVerificationCode);
        Assert.StartsWith("SF:MOV|", movementQr.Payload);
        AssertValidPng(movementQr.PngBytes);

        var customQr = qrService.CreateCustomQr("Catálogo WhatsApp", "https://wa.me/573001112233");
        Assert.Equal("https://wa.me/573001112233", customQr.Payload);
        AssertValidPng(customQr.PngBytes);

        Assert.Throws<ArgumentException>(() => qrService.CreateCustomQr("Vacío", "   "));
    }

    /// <summary>
    /// Verifies <see cref="WpfPrinterService"/> embeds centered crisp QR images and human-readable fallback codes
    /// inside 80 mm dispatch tickets, movement tickets, and standalone QR labels on an STA thread.
    /// </summary>
    [Fact]
    public void WpfPrinterService_EmbedsConfirmationQrInDispatchMovementAndLabelDocuments()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var qrService = provider.GetRequiredService<IQrCodeService>();
        var settings = provider.GetRequiredService<ISettingsService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var movement = inventory.GetMovementDetails().First();
        var product = inventory.GetProductStockSummary().First();

        var dispatchTicket = new DispatchTicketDto(
            DispatchId: 7,
            MovementId: 1007,
            Date: new DateTime(2026, 11, 30, 15, 0, 0),
            ProductId: product.ProductId,
            ProductSku: product.ProductSku,
            ProductName: product.ProductName,
            Quantity: 3,
            UnitPrice: product.SalePrice,
            TotalAmount: product.SalePrice * 3,
            RecipientName: "Carlos Ruiz",
            DestinationAddress: "Av. 10 #22-18",
            ReferenceCode: "NEQ-5501",
            Notes: string.Empty,
            DispatchedBy: "Henry");

        Exception? staException = null;
        var staThread = new Thread(() =>
        {
            try
            {
                var printer = new WpfPrinterService(settings, (_, _) => true, qrService);

                var dispatchDoc = printer.BuildDispatchTicketDocument(dispatchTicket, "Almacén Central", "USD");
                var dispatchText = new TextRange(dispatchDoc.ContentStart, dispatchDoc.ContentEnd).Text;
                Assert.Contains("CONFIRMACIÓN DE ENTREGA", dispatchText);
                Assert.Contains("Apunte la cámara del celular", dispatchText);
                Assert.Contains("#ENV-0007", dispatchText);
                Assert.Contains(dispatchDoc.Blocks.OfType<BlockUIContainer>(), b => b.Child is Border { Child: Image });

                var movementDoc = printer.BuildMovementTicketDocument(movement, "Almacén Central", "USD");
                var movementText = new TextRange(movementDoc.ContentStart, movementDoc.ContentEnd).Text;
                Assert.Contains("COMPROBANTE VERIFICABLE", movementText);
                Assert.Contains("Apunte la cámara de su celular", movementText);
                Assert.Contains(movementDoc.Blocks.OfType<BlockUIContainer>(), b => b.Child is Border { Child: Image });

                var productQr = qrService.CreateProductQr(product, "USD");
                var labelDoc = printer.BuildQrLabelDocument(productQr, "Almacén Central");
                var labelText = new TextRange(labelDoc.ContentStart, labelDoc.ContentEnd).Text;
                Assert.Contains("ETIQUETA QR", labelText);
                Assert.Contains(product.ProductName, labelText);
                Assert.Contains(labelDoc.Blocks.OfType<BlockUIContainer>(), b => b.Child is Border { Child: Image });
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

    /// <summary>
    /// Verifies <see cref="QrCodePreviewViewModel"/>, <see cref="InventoryViewModel"/>, <see cref="DispatchesViewModel"/>,
    /// and <see cref="MovementsViewModel"/> open QR previews, generate custom QRs, save PNG files, copy payloads, and print labels.
    /// </summary>
    [Fact]
    public void ViewModels_OpenProductDispatchMovementAndCustomQrWithSavePrintAndCopy()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var qrService = provider.GetRequiredService<IQrCodeService>();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var dispatchService = provider.GetRequiredService<IDispatchService>();
        var settings = provider.GetRequiredService<ISettingsService>();
        var exportService = provider.GetRequiredService<IInventoryExportService>();

        var dialogStub = new QrDialogStub();
        var printerSpy = new QrPrinterSpy();

        // 1. Product QR and Custom QR from InventoryViewModel
        var inventoryVm = new InventoryViewModel(
            catalog,
            inventory,
            exportService,
            dialogStub,
            settings,
            printerService: printerSpy,
            dispatchService: dispatchService,
            qrCodeService: qrService);

        var product = inventoryVm.PagedItems.First(p => p.TotalStock >= 5);
        inventoryVm.OpenProductQrCommand.Execute(product);
        Assert.NotNull(dialogStub.LastQrViewModel);
        Assert.True(dialogStub.LastQrViewModel!.HasQrArtifact);
        Assert.Equal($"SF:PRD|{product.ProductSku}|{product.ProductId}", dialogStub.LastQrViewModel.QrPayload);
        Assert.Contains("producto", dialogStub.LastQrViewModel.GuideHeading, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(3, dialogStub.LastQrViewModel.GuideSteps.Count);

        Directory.CreateDirectory(_tempDirectory);
        var pngPath = Path.Combine(_tempDirectory, "producto_qr.png");
        dialogStub.NextSavePath = pngPath;
        dialogStub.LastQrViewModel.SavePngCommand.Execute(null);
        Assert.True(File.Exists(pngPath));
        AssertValidPng(File.ReadAllBytes(pngPath));

        dialogStub.LastQrViewModel.CopyPayloadCommand.Execute(null);
        Assert.Equal(dialogStub.LastQrViewModel.QrPayload, dialogStub.LastCopiedText);

        dialogStub.LastQrViewModel.PrintLabelCommand.Execute(null);
        Assert.Equal(1, printerSpy.LabelPrintCount);

        // Custom / normal QR mode
        inventoryVm.OpenCustomQrGeneratorCommand.Execute(null);
        var customVm = dialogStub.LastQrViewModel!;
        Assert.True(customVm.IsCustomMode);
        Assert.True(customVm.HasNoQrArtifact);

        customVm.GenerateCustomQrCommand.Execute(null);
        Assert.True(customVm.IsErrorMessage);

        customVm.CustomTitle = "Tienda Online";
        customVm.CustomContent = "https://stockflow.local/tienda";
        customVm.GenerateCustomQrCommand.Execute(null);
        Assert.False(customVm.IsErrorMessage);
        Assert.True(customVm.HasQrArtifact);
        Assert.Equal("https://stockflow.local/tienda", customVm.QrPayload);

        // 2. Dispatch confirmation QR from DispatchesViewModel
        var order = dispatchService.CreatePendingDispatch(new CreateDispatchRequest(
            product.ProductId,
            1,
            "Andrea Silva",
            "Carrera 15 #40-10",
            DispatchPaymentMethod.CashOnDelivery));

        var dispatchesVm = new DispatchesViewModel(
            dispatchService,
            inventory,
            dialogStub,
            printerSpy,
            settings,
            qrCodeService: qrService);
        Assert.True(dispatchesVm.CanShowSelectedQr);
        dispatchesVm.ShowSelectedQrCommand.Execute(null);
        Assert.StartsWith($"SF:ENV|{order.FolioCode}|", dialogStub.LastQrViewModel!.QrPayload);
        Assert.True(dialogStub.LastQrViewModel.HasVerificationCode);

        // 3. Movement receipt QR from MovementsViewModel
        var movementsVm = new MovementsViewModel(
            inventory,
            catalog,
            dialogStub,
            settings,
            printerSpy,
            qrCodeService: qrService);
        movementsVm.ShowMovementQrCommand.Execute(movementsVm.Movements.First());
        Assert.StartsWith("SF:MOV|", dialogStub.LastQrViewModel!.QrPayload);
        Assert.True(dialogStub.LastQrViewModel.HasVerificationCode);
    }

    private static void AssertValidPng(byte[] bytes)
    {
        Assert.NotNull(bytes);
        Assert.True(bytes.Length > 100);
        // Standard PNG signature: 89 50 4E 47 0D 0A 1A 0A
        Assert.Equal(0x89, bytes[0]);
        Assert.Equal(0x50, bytes[1]);
        Assert.Equal(0x4E, bytes[2]);
        Assert.Equal(0x47, bytes[3]);
    }

    private ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(_tempDirectory);
        return services.BuildServiceProvider();
    }

    /// <summary>
    /// Cleans up temporary SQLite and exported PNG files.
    /// </summary>
    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDirectory))
            Directory.Delete(_tempDirectory, recursive: true);
    }

    private sealed class QrDialogStub : IDialogService
    {
        public string? NextSavePath { get; set; }
        public string? LastCopiedText { get; private set; }
        public QrCodePreviewViewModel? LastQrViewModel { get; private set; }

        public bool ShowProductForm(ProductFormViewModel viewModel) => false;
        public bool ShowSupplierForm(SupplierFormViewModel viewModel) => false;
        public bool ShowMovementForm(MovementFormViewModel viewModel) => false;
        public bool Confirm(string message, string title) => true;
        public string? ShowSaveFileDialog(string defaultFileName, string filter) => NextSavePath;
        public void CopyTextToClipboard(string text) => LastCopiedText = text;
        public void ShowQrCodePreview(QrCodePreviewViewModel viewModel) => LastQrViewModel = viewModel;
    }

    private sealed class QrPrinterSpy : IPrinterService
    {
        public int LabelPrintCount { get; private set; }

        public bool PrintMovementTicket(StockMovementDisplayDto movement, string? businessName = null, string? currencyCode = null) => true;
        public bool PrintDispatchTicket(DispatchTicketDto ticket, string? businessName = null, string? currencyCode = null) => true;

        public bool PrintQrLabel(QrCodeArtifactDto artifact, string? businessName = null)
        {
            LabelPrintCount++;
            return true;
        }
    }
}
