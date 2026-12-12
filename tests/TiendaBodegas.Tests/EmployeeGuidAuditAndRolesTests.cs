using System.IO;
using System.Text.Json;
using System.Windows.Documents;
using ClosedXML.Excel;
using Microsoft.Extensions.DependencyInjection;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Domain.Interfaces;
using TiendaBodegas.UI;
using TiendaBodegas.UI.Converters;
using TiendaBodegas.UI.Services;
using TiendaBodegas.UI.ViewModels;
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// End-to-end and unit tests for E5: immutable employee GUIDs across sales, inventory, and dispatches,
/// role separation between employer and employees over shared inventory, and isolated per-employee audits
/// with CSV, Excel, PDF, and portable JSON package exports.
/// </summary>
public class EmployeeGuidAuditAndRolesTests : IDisposable
{
    private readonly string _tempDirectory;

    /// <summary>
    /// Initializes an isolated temporary SQLite directory per test execution.
    /// </summary>
    public EmployeeGuidAuditAndRolesTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "TiendaBodegasE5Tests_" + Guid.NewGuid().ToString("N"));
    }

    /// <summary>
    /// Verifies each user gets a unique persistent GUID persisted in SQLite v7 and copyable from user management.
    /// </summary>
    [Fact]
    public void Users_PersistUniqueImmutableGuidsAndCopyFromUserManagement()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var auth = provider.GetRequiredService<IAuthService>();
        var users = provider.GetRequiredService<IUserService>();
        var userRepo = provider.GetRequiredService<IUserRepository>();

        var admin = auth.RegisterInitialAdministrator("admin", "Henry", "clave123");
        var emp1 = users.CreateUser("emp1", "Camila", "emp12345", UserRole.Seller);
        var emp2 = users.CreateUser("emp2", "Mateo", "emp12345", UserRole.Seller);

        Assert.NotEqual(Guid.Empty, admin.UserGuid);
        Assert.NotEqual(Guid.Empty, emp1.UserGuid);
        Assert.NotEqual(Guid.Empty, emp2.UserGuid);
        Assert.Equal(3, new[] { admin.UserGuid, emp1.UserGuid, emp2.UserGuid }.Distinct().Count());

        var reloaded = userRepo.GetByGuid(emp1.UserGuid);
        Assert.NotNull(reloaded);
        Assert.Equal(emp1.Id, reloaded!.Id);
        Assert.Equal(emp1.UserGuid, reloaded.UserGuid);

        var dialogStub = new E5DialogStub();
        var userVm = new UserManagementViewModel(users, auth, dialogStub);
        userVm.LoadData();

        var empItem = userVm.Users.Single(u => u.Username == "emp1");
        Assert.Equal(emp1.UserGuid, empItem.UserGuid);
        Assert.Equal(emp1.ShortGuid, empItem.ShortGuid);

        userVm.CopyUserGuidCommand.Execute(empItem);
        Assert.Equal(emp1.UserGuid.ToString("D"), dialogStub.LastCopiedText);
        Assert.False(userVm.IsErrorMessage);
    }

    /// <summary>
    /// Verifies multiple employees share the same live inventory while their sales, stock adjustments,
    /// and pending dispatches are stamped with their individual GUIDs and isolated in audits.
    /// </summary>
    [Fact]
    public void MultipleEmployees_ShareInventoryWithSeparateGuidAuditsAndScopedSalesView()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var auth = provider.GetRequiredService<IAuthService>();
        var users = provider.GetRequiredService<IUserService>();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var dispatchService = provider.GetRequiredService<IDispatchService>();
        var auditService = provider.GetRequiredService<IEmployeeAuditService>();

        var admin = auth.RegisterInitialAdministrator("admin", "Henry", "clave123");
        var camila = users.CreateUser("camila", "Camila", "emp12345", UserRole.Seller);
        var mateo = users.CreateUser("mateo", "Mateo", "emp12345", UserRole.Seller);

        var target = inventory.GetProductStockSummary().First(p => p.TotalStock >= 20);
        var startingStock = target.TotalStock;

        // Employee 1 sells 3 units and adjusts +2 on the shared product.
        auth.Logout();
        auth.Login("camila", "emp12345");

        Assert.Throws<InvalidOperationException>(() => catalog.CreateProduct("Bloqueado", "BLK-1", "Hogar", null, 1m, 2m, 1));
        Assert.Throws<InvalidOperationException>(() => catalog.DeleteProduct(target.ProductId));
        Assert.Throws<InvalidOperationException>(() => auditService.GetEmployeeAuditSummaries());

        inventory.RegisterExit(target.ProductId, 3, "Venta mostrador turno mañana");
        inventory.AdjustStockQuick(target.ProductId, 2, "Conteo físico caja");

        // Employee 2 sees the updated shared stock immediately (starting - 3 + 2), sells 4 units, and creates a pending dispatch for 1 unit.
        auth.Logout();
        auth.Login("mateo", "emp12345");

        Assert.Equal(startingStock - 1, inventory.GetTotalStockByProduct(target.ProductId));
        inventory.RegisterExit(target.ProductId, 4, "Venta mostrador turno tarde");
        var pendingDispatch = dispatchService.CreatePendingDispatch(new CreateDispatchRequest(
            target.ProductId,
            1,
            "Cliente Sur",
            "Calle 5 #10-20",
            DispatchPaymentMethod.CashOnDelivery));

        Assert.Equal(mateo.UserGuid, pendingDispatch.CreatedByGuid);
        Assert.Equal(startingStock - 6, inventory.GetTotalStockByProduct(target.ProductId));

        // MovementsViewModel scopes an employee to their own GUID history.
        var dialogStub = new E5DialogStub();
        var movementsVm = new MovementsViewModel(inventory, catalog, dialogStub, authService: auth, userService: users);
        Assert.False(movementsVm.CanFilterByEmployee);
        Assert.Contains(mateo.ShortGuid, movementsVm.PageSubtitle);
        Assert.All(movementsVm.Movements, m => Assert.Equal(mateo.UserGuid, m.PerformedByGuid));

        // InventoryViewModel hides catalog edits for employees and displays shared-inventory GUID badge.
        var inventoryVm = new InventoryViewModel(
            catalog,
            inventory,
            provider.GetRequiredService<IInventoryExportService>(),
            dialogStub,
            authService: auth);
        Assert.False(inventoryVm.CanManageCatalog);
        Assert.True(inventoryVm.IsEmployeeInventoryMode);
        Assert.Contains(mateo.ShortGuid, inventoryVm.InventoryScopeBadgeText);
        inventoryVm.CreateProductCommand.Execute(null);
        Assert.True(inventoryVm.IsErrorMessage);

        // Employer logs back in: sees all employees in MovementsViewModel and isolated audits in EmployeeAuditManager.
        auth.Logout();
        auth.Login("admin", "clave123");
        movementsVm.LoadData();
        Assert.True(movementsVm.CanFilterByEmployee);
        Assert.True(movementsVm.EmployeeFilters.Count >= 4);

        var camilaOption = movementsVm.EmployeeFilters.Single(f => f.UserGuid == camila.UserGuid);
        movementsVm.SelectedEmployeeFilter = camilaOption;
        Assert.NotEmpty(movementsVm.Movements);
        Assert.All(movementsVm.Movements, m => Assert.Equal(camila.UserGuid, m.PerformedByGuid));

        var summaries = auditService.GetEmployeeAuditSummaries();
        var camilaSummary = summaries.Single(s => s.UserGuid == camila.UserGuid);
        var mateoSummary = summaries.Single(s => s.UserGuid == mateo.UserGuid);

        Assert.Equal(1, camilaSummary.SalesCount);
        Assert.Equal(3, camilaSummary.SalesUnits);
        Assert.Equal(1, camilaSummary.AdjustmentsCount);
        Assert.Equal(0, camilaSummary.DispatchesCount);

        Assert.Equal(1, mateoSummary.SalesCount);
        Assert.Equal(4, mateoSummary.SalesUnits);
        Assert.Equal(1, mateoSummary.DispatchesCount);

        var camilaEvents = auditService.GetEmployeeAuditEvents(camila.UserGuid);
        Assert.Equal(2, camilaEvents.Count);
        Assert.All(camilaEvents, ev => Assert.Equal(camila.UserGuid, ev.ActorGuid));

        var mateoEvents = auditService.GetEmployeeAuditEvents(mateo.UserGuid);
        Assert.Equal(2, mateoEvents.Count);
        Assert.All(mateoEvents, ev => Assert.Equal(mateo.UserGuid, ev.ActorGuid));

        // Verify thermal 80 mm receipt and row subtitle include the employee's short GUID.
        var mateoSale = inventory.GetMovementDetails(new StockMovementFilter(PerformedByGuid: mateo.UserGuid))
            .First(m => m.Quantity == 4);
        Assert.Contains(mateo.ShortGuid, MovementTextFormatter.BuildSubtitle(mateoSale, DateTime.Now));

        Exception? staEx = null;
        var staThread = new Thread(() =>
        {
            try
            {
                var printer = new WpfPrinterService(provider.GetRequiredService<ISettingsService>(), (_, _) => true);
                var doc = printer.BuildMovementTicketDocument(mateoSale, "Almacén Central", "USD");
                var text = new TextRange(doc.ContentStart, doc.ContentEnd).Text;
                Assert.Contains($"Atendió: Mateo ({mateo.ShortGuid})", text);
            }
            catch (Exception ex)
            {
                staEx = ex;
            }
        });
        staThread.SetApartmentState(ApartmentState.STA);
        staThread.Start();
        staThread.Join();
        if (staEx != null)
            throw staEx;
    }

    /// <summary>
    /// Verifies <see cref="ReportsViewModel"/> previews per-employee audits, isolates events when selecting an employee,
    /// and exports valid CSV, Excel (two sheets), PDF, and portable JSON audit package files.
    /// </summary>
    [Fact]
    public void ReportsViewModel_GeneratesEmployeeAuditAndExportsCsvExcelPdfAndJsonPackage()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var auth = provider.GetRequiredService<IAuthService>();
        var users = provider.GetRequiredService<IUserService>();
        var inventory = provider.GetRequiredService<IInventoryService>();

        auth.RegisterInitialAdministrator("admin", "Henry", "clave123");
        var sofia = users.CreateUser("sofia", "Sofía", "emp12345", UserRole.Seller);

        var product = inventory.GetProductStockSummary().First(p => p.TotalStock >= 10);
        auth.Logout();
        auth.Login("sofia", "emp12345");
        inventory.RegisterExit(product.ProductId, 2, "Venta mostrador");
        inventory.AdjustStockQuick(product.ProductId, 1, "Revisión góndola");

        auth.Logout();
        auth.Login("admin", "clave123");

        var dialogStub = new E5DialogStub();
        var reportsVm = new ReportsViewModel(
            inventory,
            provider.GetRequiredService<IInventoryExportService>(),
            dialogStub,
            provider.GetRequiredService<IPdfExportService>(),
            provider.GetRequiredService<IPrinterService>(),
            provider.GetRequiredService<ISettingsService>(),
            provider.GetRequiredService<IExcelExportService>(),
            provider.GetRequiredService<IEmployeeAuditService>(),
            users);

        reportsVm.GenerateEmployeeAuditReportCommand.Execute(null);
        Assert.True(reportsVm.HasGeneratedEmployeeAudit);
        Assert.True(reportsVm.ShowEmployeeAuditPreview);
        Assert.Equal(2, reportsVm.EmployeeAuditSummaries.Count);

        var sofiaSummary = reportsVm.EmployeeAuditSummaries.Single(s => s.UserGuid == sofia.UserGuid);
        reportsVm.SelectedEmployeeAuditSummary = sofiaSummary;
        Assert.Equal(sofia.UserGuid, reportsVm.SelectedEmployeeAuditFilter?.UserGuid);
        Assert.Equal(2, reportsVm.EmployeeAuditEvents.Count);
        Assert.All(reportsVm.EmployeeAuditEvents, e => Assert.Equal(sofia.UserGuid, e.ActorGuid));

        Directory.CreateDirectory(_tempDirectory);

        var csvPath = Path.Combine(_tempDirectory, "auditoria.csv");
        dialogStub.NextSavePath = csvPath;
        reportsVm.ExportEmployeeAuditCsvCommand.Execute(null);
        Assert.True(File.Exists(csvPath));
        var csv = File.ReadAllText(csvPath);
        Assert.Contains(sofia.UserGuid.ToString("D"), csv);

        var xlsxPath = Path.Combine(_tempDirectory, "auditoria.xlsx");
        dialogStub.NextSavePath = xlsxPath;
        reportsVm.ExportEmployeeAuditExcelCommand.Execute(null);
        Assert.True(File.Exists(xlsxPath));
        using (var wb = new XLWorkbook(xlsxPath))
        {
            Assert.NotNull(wb.Worksheet("Resumen Empleados"));
            Assert.NotNull(wb.Worksheet("Auditoría Detallada"));
            Assert.Contains(sofia.UserGuid.ToString("D"), wb.Worksheet("Resumen Empleados").Cell(6, 3).GetString());
        }

        var pdfPath = Path.Combine(_tempDirectory, "auditoria.pdf");
        dialogStub.NextSavePath = pdfPath;
        reportsVm.ExportEmployeeAuditPdfCommand.Execute(null);
        Assert.True(File.Exists(pdfPath));
        var pdfBytes = File.ReadAllBytes(pdfPath);
        Assert.True(pdfBytes.Length > 500);
        Assert.Equal((byte)'%', pdfBytes[0]);

        var jsonPath = Path.Combine(_tempDirectory, "paquete_auditoria.json");
        dialogStub.NextSavePath = jsonPath;
        reportsVm.ExportAuditPackageJsonCommand.Execute(null);
        Assert.True(File.Exists(jsonPath));
        using var jsonDoc = JsonDocument.Parse(File.ReadAllText(jsonPath));
        Assert.Equal(1, jsonDoc.RootElement.GetProperty("schemaVersion").GetInt32());
        Assert.Equal(sofia.UserGuid.ToString("D"), jsonDoc.RootElement.GetProperty("scopeEmployeeGuid").GetString());
        Assert.Equal(1, jsonDoc.RootElement.GetProperty("employees").GetArrayLength());
        Assert.Equal(2, jsonDoc.RootElement.GetProperty("events").GetArrayLength());
    }

    /// <summary>
    /// Verifies the dedicated admin-only <see cref="AuditViewModel"/> tab enforces role navigation,
    /// filters by date range (<c>FromDate</c>/<c>ToDate</c>), rejects inverted dates, copies employee GUIDs,
    /// and exports scoped JSON audit packages.
    /// </summary>
    [Fact]
    public void AuditTab_EnforcesAdminNavigationFiltersByDateRangeAndExportsScopedPackage()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var auth = provider.GetRequiredService<IAuthService>();
        var users = provider.GetRequiredService<IUserService>();
        var inventory = provider.GetRequiredService<IInventoryService>();

        auth.RegisterInitialAdministrator("admin", "Henry", "clave123");
        var lucas = users.CreateUser("lucas", "Lucas", "emp12345", UserRole.Seller);

        var product = inventory.GetProductStockSummary().First(p => p.TotalStock >= 10);
        auth.Logout();
        auth.Login("lucas", "emp12345");
        inventory.RegisterExit(product.ProductId, 2, "Venta turno tarde");

        // Employee cannot navigate to the dedicated Audit tab.
        var main = provider.GetRequiredService<MainViewModel>();
        main.StartSession();
        Assert.False(main.CanAccessAudit);
        main.ShowAuditCommand.Execute(null);
        Assert.IsType<InventoryViewModel>(main.CurrentViewModel);

        // Employer navigates to the dedicated Audit tab and filters by date range.
        auth.Logout();
        auth.Login("admin", "clave123");
        main.StartSession();
        Assert.True(main.CanAccessAudit);
        main.ShowAuditCommand.Execute(null);
        var auditVm = Assert.IsType<AuditViewModel>(main.CurrentViewModel);
        Assert.Equal("Auditoría", main.CurrentSectionTitle);
        Assert.True(main.IsAuditActive);
        Assert.Equal(2, auditVm.EmployeeSummaries.Count);
        Assert.True(auditVm.TotalEventsCount >= 1);

        var dialogStub = new E5DialogStub();
        var testableAuditVm = new AuditViewModel(
            provider.GetRequiredService<IEmployeeAuditService>(),
            users,
            provider.GetRequiredService<IInventoryExportService>(),
            dialogStub,
            provider.GetRequiredService<ISettingsService>(),
            provider.GetRequiredService<IExcelExportService>(),
            provider.GetRequiredService<IPdfExportService>());
        testableAuditVm.LoadData();

        var lucasSummary = testableAuditVm.EmployeeSummaries.Single(s => s.UserGuid == lucas.UserGuid);
        testableAuditVm.CopyEmployeeGuidCommand.Execute(lucasSummary);
        Assert.Equal(lucas.UserGuid.ToString("D"), dialogStub.LastCopiedText);

        testableAuditVm.SelectedEmployeeSummary = lucasSummary;
        Assert.Single(testableAuditVm.AuditEvents);

        // Inverted date range triggers validation error and clears events.
        testableAuditVm.FromDate = DateTime.Today.AddDays(2);
        testableAuditVm.ToDate = DateTime.Today;
        Assert.True(testableAuditVm.IsErrorMessage);
        Assert.Empty(testableAuditVm.AuditEvents);

        // Future date window returns zero events without error.
        testableAuditVm.FromDate = DateTime.Today.AddDays(5);
        testableAuditVm.ToDate = DateTime.Today.AddDays(6);
        Assert.False(testableAuditVm.IsErrorMessage);
        Assert.Empty(testableAuditVm.AuditEvents);

        // Today window captures Lucas's sale and exports valid JSON.
        testableAuditVm.FromDate = DateTime.Today;
        testableAuditVm.ToDate = DateTime.Today;
        Assert.Single(testableAuditVm.AuditEvents);
        Assert.Equal(1, testableAuditVm.TotalSalesCount);

        Directory.CreateDirectory(_tempDirectory);
        var jsonPath = Path.Combine(_tempDirectory, "audit_tab_today.json");
        dialogStub.NextSavePath = jsonPath;
        testableAuditVm.ExportAuditPackageJsonCommand.Execute(null);
        Assert.True(File.Exists(jsonPath));
        using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
        Assert.Equal(1, doc.RootElement.GetProperty("events").GetArrayLength());

        testableAuditVm.ClearFiltersCommand.Execute(null);
        Assert.Null(testableAuditVm.FromDate);
        Assert.Null(testableAuditVm.ToDate);
        Assert.Null(testableAuditVm.SelectedEmployeeSummary);
    }

    [Fact]
    public void EmployeeAudit_CountsCreditPayments_IgnoresNotePrefixSpoofing_AndExportsMonetaryAmountInExcelAndPdf()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var auth = provider.GetRequiredService<IAuthService>();
        var users = provider.GetRequiredService<IUserService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var credits = provider.GetRequiredService<IStoreCreditService>();
        var audit = provider.GetRequiredService<IEmployeeAuditService>();
        var excelExporter = provider.GetRequiredService<IExcelExportService>();
        var pdfExporter = provider.GetRequiredService<IPdfExportService>();

        auth.RegisterInitialAdministrator("admin", "Empleador", "admin123");
        var cobrador = users.CreateUser("cobrador", "Laura Cobros", "clave1234", UserRole.Seller);
        var vendedor = users.CreateUser("vendedor", "Mateo Caja", "clave1234", UserRole.Seller);

        var credit = credits.CreateManualCredit(new CreateStoreCreditRequest(
            "Cliente Cartera",
            100m,
            "Saldo crédito",
            CustomerDocument: "1020304050"));

        // 1. Employee who ONLY collects a $50 store credit payment must appear with 1 action, $50 collected, and non-null LastActivityAt.
        auth.Logout();
        auth.Login("cobrador", "clave1234");
        credits.RegisterPayment(new RegisterStoreCreditPaymentRequest(
            credit.Id,
            50m,
            PaymentMethodType.Cash,
            Notes: "Abono mostrador"));

        // 2. POS sale whose note starts with "Devolución de envío" or "Reducción rápida" must NOT be dropped from audit/sales.
        auth.Logout();
        auth.Login("vendedor", "clave1234");
        var product = inventory.GetProductStockSummary().First(p => p.TotalStock >= 5);
        inventory.RegisterMovement(new StockMovementRequest(
            product.ProductId,
            MovementType.Exit,
            2,
            "Devolución de envío acordada en mostrador"));

        auth.Logout();
        auth.Login("admin", "admin123");

        var summaries = audit.GetEmployeeAuditSummaries();
        var cobradorSummary = summaries.Single(s => s.UserGuid == cobrador.UserGuid);
        Assert.Equal(1, cobradorSummary.CreditPaymentsCount);
        Assert.Equal(50m, cobradorSummary.CreditCollectedAmount);
        Assert.Equal(1, cobradorSummary.TotalActionsCount);
        Assert.NotNull(cobradorSummary.LastActivityAt);

        var vendedorSummary = summaries.Single(s => s.UserGuid == vendedor.UserGuid);
        Assert.Equal(1, vendedorSummary.SalesCount);
        Assert.Equal(2, vendedorSummary.SalesUnits);
        Assert.Equal(product.SalePrice * 2, vendedorSummary.SalesTotalAmount);

        var vendedorEvents = audit.GetEmployeeAuditEvents(vendedor.UserGuid);
        Assert.Contains(vendedorEvents, e => e.Category == "Venta" && e.QuantityDelta == -2 && e.MonetaryAmount == product.SalePrice * 2);

        var allEvents = audit.GetEmployeeAuditEvents();
        Assert.Contains(allEvents, e => e.ActorGuid == cobrador.UserGuid && e.Category == "Cartera" && e.MonetaryAmount == 50m);

        // 3. Excel export includes MONTO column in detailed events and credit collection columns in summary.
        var xlsxBytes = excelExporter.GenerateEmployeeAuditExcel(summaries, allEvents, "Tienda Test", "USD");
        using (var ms = new MemoryStream(xlsxBytes))
        using (var wb = new XLWorkbook(ms))
        {
            var summarySheet = wb.Worksheet("Resumen Empleados");
            Assert.Equal("ABONOS CARTERA", summarySheet.Cell(5, 12).GetString());
            Assert.Contains("RECAUDO CARTERA", summarySheet.Cell(5, 13).GetString());

            var cobradorRow = Enumerable.Range(6, summaries.Count)
                .First(r => summarySheet.Cell(r, 3).GetString() == cobrador.UserGuid.ToString("D"));
            Assert.Equal(1, summarySheet.Cell(cobradorRow, 12).GetValue<int>());
            Assert.Equal(50m, summarySheet.Cell(cobradorRow, 13).GetValue<decimal>());

            var eventsSheet = wb.Worksheet("Auditoría Detallada");
            Assert.Equal("MONTO (USD)", eventsSheet.Cell(5, 10).GetString());
            Assert.Equal("DETALLE", eventsSheet.Cell(5, 11).GetString());

            var creditEventRow = Enumerable.Range(6, allEvents.Count)
                .First(r => eventsSheet.Cell(r, 4).GetString() == "Cartera");
            Assert.Equal(50m, eventsSheet.Cell(creditEventRow, 10).GetValue<decimal>());
        }

        // 4. PDF export renders cleanly with the added MONTO and CARTERA columns.
        var pdfBytes = pdfExporter.GenerateEmployeeAuditPdf(summaries, allEvents, "Tienda Test", "USD");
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
    /// Cleans up temporary SQLite database and exported files.
    /// </summary>
    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDirectory))
            Directory.Delete(_tempDirectory, recursive: true);
    }

    private sealed class E5DialogStub : IDialogService
    {
        public string? NextSavePath { get; set; }
        public string? LastCopiedText { get; private set; }

        public bool ShowProductForm(ProductFormViewModel viewModel) => false;
        public bool ShowSupplierForm(SupplierFormViewModel viewModel) => false;
        public bool ShowMovementForm(MovementFormViewModel viewModel) => false;
        public bool Confirm(string message, string title) => true;
        public string? ShowSaveFileDialog(string defaultFileName, string filter) => NextSavePath;
        public void CopyTextToClipboard(string text) => LastCopiedText = text;
    }
}
