using System.IO;
using System.Text;
using System.Windows.Documents;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Infrastructure.Services;
using TiendaBodegas.UI.Services;
using TiendaBodegas.UI.Views;
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// Verification tests for 80 mm thermal ticket rendering (PNG strips) and continuous 80 mm PDF export
/// across all five printable ticket types (movements, dispatches, QR labels, barcodes, and credit settlements).
/// </summary>
[Collection(WpfStaticStateCollection.Name)]
public class ThermalTicketPreviewAndPdfTests
{
    [Fact]
    public void RenderFlowDocumentToPngPages_AndGenerateThermalReceiptPdf_WorksForAllFiveTicketTypes()
    {
        var pdfService = new QuestPdfExportService();
        var barcodeService = new ZXingBarcodeService();
        var qrService = new QrCoderService(new FixedTestKeyProvider());
        var printer = new WpfPrinterService(settingsService: null, qrCodeService: qrService, pdfExportService: pdfService);

        var movement = new StockMovementDisplayDto(
            Id: 12,
            Date: new DateTime(2026, 12, 9, 14, 30, 0),
            MovementType: MovementType.Exit,
            MovementTypeLabel: "Salida",
            ProductId: 1,
            ProductSku: "CAF-500",
            ProductName: "Café Especial 500g",
            ProductDisplay: "CAF-500 · Café Especial 500g",
            Quantity: 2,
            UnitPrice: 25000m,
            TotalAmount: 50000m,
            Notes: "Mostrador",
            PerformedByGuid: Guid.NewGuid(),
            PerformedByName: "Camila",
            PaymentMethod: PaymentMethodType.Cash);

        var dispatch = new DispatchTicketDto(
            DispatchId: 7,
            MovementId: 107,
            Date: new DateTime(2026, 12, 9, 15, 0, 0),
            ProductId: 1,
            ProductSku: "CAF-500",
            ProductName: "Café Especial 500g",
            Quantity: 1,
            UnitPrice: 25000m,
            TotalAmount: 30000m,
            PaymentMethodLabel: "Contra entrega",
            RecipientName: "Carlos Pérez",
            DestinationAddress: "Calle 10 #20-30",
            ReferenceCode: "REF-7",
            Notes: "Portería",
            DispatchedBy: "Admin",
            SubtotalAmount: 25000m,
            ShippingFee: 5000m);

        var qrArtifact = qrService.CreateMovementTicketQr(movement);
        var barcodeArtifact = barcodeService.CreateCustomBarcode("Café Especial", "CAF-500", BarcodeSymbology.Code128, formattedPrice: "COP $25,000");

        var settlement = new StoreCreditSettlementReceiptDto(
            OperationId: "OP-4411",
            ReceiptCode: "LIQ-0004",
            CreditId: 4,
            CreditFolio: "#CR-0004",
            PaymentId: 9,
            CustomerName: "Laura Gómez",
            CustomerDocument: "CC 1020304050",
            CustomerPhone: "3120001122",
            ProductSummary: "Mercado semanal",
            OriginalAmount: 300000m,
            PreviousPaymentsTotal: 200000m,
            LastPaymentAmount: 100000m,
            TenderedAmount: 100000m,
            ExcessAmount: 0m,
            OverpaymentMode: OverpaymentHandlingMode.Reject,
            CustomerCreditBalance: 0m,
            TotalPaid: 300000m,
            RemainingBalance: 0m,
            PaymentMethod: PaymentMethodType.Cash,
            PaymentMethodLabel: "Efectivo",
            PaymentReference: string.Empty,
            SettledAt: new DateTime(2026, 12, 9, 16, 0, 0),
            ResponsibleUserGuid: Guid.NewGuid(),
            ResponsibleUserName: "Admin",
            CreditStatusLabel: "Liquidado",
            CurrencyCode: "COP",
            QrPayload: string.Empty,
            VerificationCode: "ABCD1234");

        RunOnSta(() =>
        {
            Func<FlowDocument>[] builders =
            [
                () => printer.BuildMovementTicketDocument(movement, "Bodega Norte", "COP"),
                () => printer.BuildDispatchTicketDocument(dispatch, "Bodega Norte", "COP"),
                () => printer.BuildQrLabelDocument(qrArtifact, "Bodega Norte"),
                () => printer.BuildBarcodeLabelDocument(barcodeArtifact, "Bodega Norte", copies: 2),
                () => printer.BuildStoreCreditSettlementDocument(settlement, "Bodega Norte", "COP")
            ];

            foreach (var build in builders)
            {
                var pngPages = WpfPrinterService.RenderFlowDocumentToPngPages(build());
                Assert.NotEmpty(pngPages);
                foreach (var png in pngPages)
                {
                    Assert.True(png.Length > 100);
                    // PNG signature bytes: 89 50 4E 47
                    Assert.Equal(0x89, png[0]);
                    Assert.Equal((byte)'P', png[1]);
                    Assert.Equal((byte)'N', png[2]);
                    Assert.Equal((byte)'G', png[3]);
                }

                var pdfBytes = pdfService.GenerateThermalReceiptPdf(pngPages, pageWidthMm: 80f);
                Assert.True(pdfBytes.Length > 500);
                Assert.Equal("%PDF-", Encoding.ASCII.GetString(pdfBytes, 0, 5));
            }
        });
    }

    [Fact]
    public void SanitizeFileName_StripsInvalidPathCharacters()
    {
        var clean = ThermalTicketPreviewWindow.SanitizeFileName("Ticket Envío #ENV-0007: A/B*?");
        Assert.Equal("Ticket_Envío_#ENV-0007_AB", clean);
    }

    private static void RunOnSta(Action action)
    {
        Exception? captured = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                captured = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (captured != null)
            throw new Xunit.Sdk.XunitException($"STA execution failed: {captured}");
    }

    private sealed class FixedTestKeyProvider : TiendaBodegas.Application.Interfaces.IQrSigningKeyProvider
    {
        public byte[] GetQrHmacKey() => Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
        public void Reload() { }
    }
}
