using System.IO;
using System.Windows.Documents;
using ClosedXML.Excel;
using Microsoft.Extensions.DependencyInjection;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.UI;
using TiendaBodegas.UI.Services;
using TiendaBodegas.UI.ViewModels;
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// End-to-end and unit tests for E2 advanced product adjustments: inline +/- stock adjustments,
/// 80 mm shipping/dispatch tickets, and persisted product modification reports (CSV, Excel, PDF).
/// </summary>
public class AdvancedProductAdjustmentsTests : IDisposable
{
    private readonly string _tempDirectory;

    /// <summary>
    /// Initializes an isolated temporary directory for each test execution.
    /// </summary>
    public AdvancedProductAdjustmentsTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "TiendaBodegasE2AdvTests_" + Guid.NewGuid().ToString("N"));
    }

    /// <summary>
    /// Verifies quick stock +/- adjustments from <see cref="InventoryViewModel"/> and <see cref="StockAdjustmentFormViewModel"/>
    /// update net stock, reject negative balances, and persist auditable modification records.
    /// </summary>
    [Fact]
    public void QuickStockAdjustment_UpdatesStockAndRecordsAuditWithoutEditingMetadata()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var auth = provider.GetRequiredService<IAuthService>();
        auth.RegisterInitialAdministrator("admin", "Henry", "clave123");

        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var export = provider.GetRequiredService<IInventoryExportService>();
        var dialogStub = new AdvancedDialogStub();

        var vm = new InventoryViewModel(catalog, inventory, export, dialogStub);
        var product = vm.PagedItems.First(i => i.TotalStock > 5);
        var initialStock = product.TotalStock;

        vm.QuickIncreaseStockCommand.Execute(product);
        Assert.Equal(initialStock + 1, inventory.GetTotalStockByProduct(product.ProductId));
        Assert.False(vm.IsErrorMessage);

        var refreshedAfterPlus = inventory.GetProductStockSummary().Single(p => p.ProductId == product.ProductId);
        vm.QuickDecreaseStockCommand.Execute(refreshedAfterPlus);
        Assert.Equal(initialStock, inventory.GetTotalStockByProduct(product.ProductId));

        dialogStub.OnStockAdjustment = form =>
        {
            form.SelectAdditionCommand.Execute(null);
            form.QuantityText = "4";
            form.Notes = "Reposición directa";
            form.SaveCommand.Execute(null);
            return form.AppliedModification != null;
        };

        var currentRow = inventory.GetProductStockSummary().Single(p => p.ProductId == product.ProductId);
        vm.OpenStockAdjustmentCommand.Execute(currentRow);
        Assert.Equal(initialStock + 4, inventory.GetTotalStockByProduct(product.ProductId));

        var zeroStockProduct = catalog.CreateProduct("Sin Stock Test", "SKU-ZERO-1", "Hogar", null, 2m, 5m, 1);
        var zeroRow = inventory.GetProductStockSummary().Single(p => p.ProductId == zeroStockProduct.Id);
        vm.QuickDecreaseStockCommand.Execute(zeroRow);
        Assert.True(vm.IsErrorMessage);
        Assert.Contains("Stock insuficiente", vm.StatusMessage);

        var modifications = inventory.GetProductModifications().ToList();
        Assert.Contains(modifications, m => m.ProductId == product.ProductId && m.ActionType == "Suma rápida" && m.QuantityDelta == 1 && m.PerformedBy == "Henry");
        Assert.Contains(modifications, m => m.ProductId == product.ProductId && m.ActionType == "Reducción rápida" && m.QuantityDelta == -1);
        Assert.Contains(modifications, m => m.ProductId == product.ProductId && m.ActionType == "Suma rápida" && m.QuantityDelta == 4 && m.Notes == "Reposición directa");
    }

    /// <summary>
    /// Verifies product dispatch registration reduces stock, records an audit entry, and formats an 80 mm thermal dispatch ticket.
    /// </summary>
    [Fact]
    public void DispatchTicket_RegistersExitLogsAuditAndBuilds80mmThermalDocument()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var auth = provider.GetRequiredService<IAuthService>();
        auth.RegisterInitialAdministrator("admin", "Henry", "clave123");

        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var export = provider.GetRequiredService<IInventoryExportService>();
        var settings = provider.GetRequiredService<ISettingsService>();
        var printerSpy = new DispatchPrinterSpy { ReturnValue = true };
        var dialogStub = new AdvancedDialogStub
        {
            OnDispatch = form =>
            {
                form.QuantityText = "2";
                form.RecipientName = "Cliente Norte";
                form.DestinationAddress = "Av. 15 #40-22";
                form.ReferenceCode = "GUIA-901";
                form.Notes = "Entregar en recepción";
                form.PrintImmediately = true;
                form.SaveCommand.Execute(null);
                return form.CreatedTicket != null;
            }
        };

        var vm = new InventoryViewModel(catalog, inventory, export, dialogStub, settings, printerService: printerSpy);
        var target = vm.PagedItems.First(i => i.TotalStock >= 5);
        var beforeStock = target.TotalStock;

        vm.OpenDispatchTicketCommand.Execute(target);

        Assert.Equal(beforeStock - 2, inventory.GetTotalStockByProduct(target.ProductId));
        Assert.False(vm.IsErrorMessage);
        Assert.Contains("ticket 80 mm", vm.StatusMessage);
        Assert.NotNull(printerSpy.LastTicket);
        Assert.Equal("Cliente Norte", printerSpy.LastTicket!.RecipientName);
        Assert.Equal("GUIA-901", printerSpy.LastTicket.ReferenceCode);

        var dispatchAudit = inventory.GetProductModifications(new ProductModificationFilter(ActionType: "Envío")).ToList();
        Assert.Single(dispatchAudit);
        Assert.Equal(-2, dispatchAudit[0].QuantityDelta);
        Assert.Equal("Henry", dispatchAudit[0].PerformedBy);

        Exception? staException = null;
        var staThread = new Thread(() =>
        {
            try
            {
                var wpfPrinter = new WpfPrinterService(settings, (_, _) => true);
                var doc = wpfPrinter.BuildDispatchTicketDocument(printerSpy.LastTicket!, "Bodega Norte", "USD");

                Assert.Equal(WpfPrinterService.ThermalPrintableWidthDips, doc.PageWidth);
                Assert.Equal(doc.PageWidth, doc.ColumnWidth);

                var text = new TextRange(doc.ContentStart, doc.ContentEnd).Text;
                Assert.Contains("TICKET DE ENVÍO", text);
                Assert.Contains("Cliente Norte", text);
                Assert.Contains("Av. 15 #40-22", text);
                Assert.Contains("GUIA-901", text);
                Assert.Contains(target.ProductSku, text);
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
    /// Verifies catalog updates, stock adjustments, and dispatches appear in the modifications report
    /// and export cleanly to CSV, Excel (.xlsx), and PDF formats.
    /// </summary>
    [Fact]
    public void ModificationsReport_TracksCatalogAndStockChangesAndExportsCsvExcelPdf()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var auth = provider.GetRequiredService<IAuthService>();
        auth.RegisterInitialAdministrator("admin", "Henry", "clave123");

        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var csvExporter = provider.GetRequiredService<IInventoryExportService>();
        var excelExporter = provider.GetRequiredService<IExcelExportService>();
        var pdfExporter = provider.GetRequiredService<IPdfExportService>();
        var settings = provider.GetRequiredService<ISettingsService>();

        var product = catalog.GetAllProducts().First();
        catalog.UpdateProduct(product.Id, product.Name, product.SKU, product.Category, product.SupplierId, product.PurchasePrice, product.SalePrice + 2m, product.MinStock);
        inventory.AdjustStockQuick(product.Id, 3, "Ajuste de prueba");

        var dialogStub = new AdvancedDialogStub();
        var reportsVm = new ReportsViewModel(inventory, csvExporter, dialogStub, pdfExporter, settingsService: settings, excelExportService: excelExporter);
        reportsVm.GenerateModificationsReportCommand.Execute(null);

        Assert.True(reportsVm.HasGeneratedModificationsReport);
        Assert.True(reportsVm.ShowModificationsPreview);
        Assert.True(reportsVm.ModificationItems.Count >= 2);
        Assert.Contains(reportsVm.ModificationItems, m => m.ActionType == "Edición de producto" && m.Notes.Contains("Venta:"));
        Assert.Contains(reportsVm.ModificationItems, m => m.ActionType == "Suma rápida" && m.QuantityDelta == 3);

        var csvPath = Path.Combine(_tempDirectory, "modificaciones.csv");
        dialogStub.NextSavePath = csvPath;
        reportsVm.ExportModificationsCsvCommand.Execute(null);
        Assert.True(File.Exists(csvPath));
        var csvText = File.ReadAllText(csvPath);
        Assert.Contains("Fecha,SKU,Producto,Acción,Variación,Stock Anterior,Stock Nuevo,Usuario,Detalle", csvText);
        Assert.Contains("Suma rápida", csvText);

        var xlsxPath = Path.Combine(_tempDirectory, "modificaciones.xlsx");
        dialogStub.NextSavePath = xlsxPath;
        reportsVm.ExportModificationsExcelCommand.Execute(null);
        Assert.True(File.Exists(xlsxPath));
        using (var wb = new XLWorkbook(xlsxPath))
        {
            var sheet = wb.Worksheet("Modificaciones");
            Assert.Equal("FECHA", sheet.Cell(5, 1).GetString());
            Assert.True(sheet.LastRowUsed()!.RowNumber() >= 7);
        }

        var pdfPath = Path.Combine(_tempDirectory, "modificaciones.pdf");
        dialogStub.NextSavePath = pdfPath;
        reportsVm.ExportModificationsPdfCommand.Execute(null);
        Assert.True(File.Exists(pdfPath));
        var pdfBytes = File.ReadAllBytes(pdfPath);
        Assert.True(pdfBytes.Length > 500);
        Assert.Equal((byte)'%', pdfBytes[0]);
        Assert.Equal((byte)'P', pdfBytes[1]);
        Assert.Equal((byte)'D', pdfBytes[2]);
        Assert.Equal((byte)'F', pdfBytes[3]);
    }

    private ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(_tempDirectory);
        return services.BuildServiceProvider();
    }

    /// <summary>
    /// Cleans up temporary SQLite and exported report files.
    /// </summary>
    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDirectory))
            Directory.Delete(_tempDirectory, recursive: true);
    }

    private sealed class AdvancedDialogStub : IDialogService
    {
        public string? NextSavePath { get; set; }
        public Func<StockAdjustmentFormViewModel, bool>? OnStockAdjustment { get; set; }
        public Func<DispatchTicketFormViewModel, bool>? OnDispatch { get; set; }

        public bool ShowProductForm(ProductFormViewModel viewModel) => false;
        public bool ShowSupplierForm(SupplierFormViewModel viewModel) => false;
        public bool ShowMovementForm(MovementFormViewModel viewModel) => false;
        public bool Confirm(string message, string title) => false;
        public string? ShowSaveFileDialog(string defaultFileName, string filter) => NextSavePath;
        public bool ShowStockAdjustmentForm(StockAdjustmentFormViewModel viewModel) => OnStockAdjustment?.Invoke(viewModel) ?? false;
        public bool ShowDispatchTicketForm(DispatchTicketFormViewModel viewModel) => OnDispatch?.Invoke(viewModel) ?? false;
    }

    private sealed class DispatchPrinterSpy : IPrinterService
    {
        public bool ReturnValue { get; set; } = true;
        public DispatchTicketDto? LastTicket { get; private set; }

        public bool PrintMovementTicket(StockMovementDisplayDto movement, string? businessName = null, string? currencyCode = null) => ReturnValue;

        public bool PrintDispatchTicket(DispatchTicketDto ticket, string? businessName = null, string? currencyCode = null)
        {
            LastTicket = ticket;
            return ReturnValue;
        }
    }
}
