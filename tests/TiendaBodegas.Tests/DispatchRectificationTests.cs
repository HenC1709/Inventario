using System.IO;
using System.Windows.Documents;
using Microsoft.Extensions.DependencyInjection;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Domain.Interfaces;
using TiendaBodegas.UI;
using TiendaBodegas.UI.Services;
using TiendaBodegas.UI.ViewModels;
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// End-to-end tests for E2.5 managed dispatches: owner-defined distance/time shipping fees,
/// pending review stock reservation, role-gated approval and ticket printing, fake-receipt halts,
/// and customer returns with automatic stock restoration.
/// </summary>
public class DispatchRectificationTests : IDisposable
{
    private readonly string _tempDirectory;

    /// <summary>
    /// Initializes an isolated temporary data directory for each test run.
    /// </summary>
    public DispatchRectificationTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "TiendaBodegasE25Tests_" + Guid.NewGuid().ToString("N"));
    }

    /// <summary>
    /// Verifies owner shipping rate criteria persist in SQLite settings and drive live distance/time fee calculation.
    /// </summary>
    [Fact]
    public async Task ShippingRates_PersistInSettingsAndCalculateDistanceTimeFee()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var settingsVm = provider.GetRequiredService<SettingsViewModel>();
        settingsVm.ShippingBaseFeeText = "2.50";
        settingsVm.ShippingRatePerKmText = "0.80";
        settingsVm.ShippingRatePerMinuteText = "0.10";
        await settingsVm.SaveSettingsCommand.ExecuteAsync(null);

        var persisted = provider.GetRequiredService<ISettingsService>().GetSettings();
        Assert.Equal(2.50m, persisted.ShippingBaseFee);
        Assert.Equal(0.80m, persisted.ShippingRatePerKm);
        Assert.Equal(0.10m, persisted.ShippingRatePerMinute);

        var dispatchService = provider.GetRequiredService<IDispatchService>();
        // 2.50 + (5 km * 0.80) + (20 min * 0.10) = 2.50 + 4.00 + 2.00 = 8.50
        Assert.Equal(8.50m, dispatchService.CalculateShippingFee(distanceKm: 5m, estimatedMinutes: 20));
    }

    /// <summary>
    /// Verifies employees can create pending dispatches (reserving stock immediately) while only the administrator
    /// can approve, stop (restoring stock on fake receipts), print tickets, or register returns (restoring stock).
    /// </summary>
    [Fact]
    public void DispatchLifecycle_EnforcesRoleGuardsTicketGatingAndStockRestoration()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var auth = provider.GetRequiredService<IAuthService>();
        var users = provider.GetRequiredService<IUserService>();
        auth.RegisterInitialAdministrator("admin", "Henry", "clave123");
        users.CreateUser("ventas", "Camila", "venta123", UserRole.Seller);

        var settings = provider.GetRequiredService<ISettingsService>();
        settings.UpdateSettings("Almacén Central", "USD", 10, shippingBaseFee: 2.00m, shippingRatePerKm: 1.00m, shippingRatePerMinute: 0.20m);

        var inventory = provider.GetRequiredService<IInventoryService>();
        var dispatchService = provider.GetRequiredService<IDispatchService>();
        var target = inventory.GetProductStockSummary().First(p => p.TotalStock >= 10);
        var initialStock = target.TotalStock;

        // Employee signs in and creates a pending prepaid dispatch (reserving 3 units immediately).
        auth.Logout();
        auth.Login("ventas", "venta123");

        var fakeReceiptOrder = dispatchService.CreatePendingDispatch(new CreateDispatchRequest(
            target.ProductId,
            Quantity: 3,
            RecipientName: "Cliente Dudoso",
            DestinationAddress: "Carrera 10 #20-30",
            PaymentMethod: DispatchPaymentMethod.Prepaid,
            DistanceKm: 4m,
            EstimatedMinutes: 15,
            ReferenceCode: "TRF-9981"));

        Assert.Equal(DispatchStatus.PendingReview, fakeReceiptOrder.Status);
        Assert.Equal(9.00m, fakeReceiptOrder.ShippingFee); // 2 + 4*1 + 15*0.2
        Assert.Equal(initialStock - 3, inventory.GetTotalStockByProduct(target.ProductId));
        Assert.Equal(1, dispatchService.GetPendingCount());

        // Employee cannot approve, stop, or print while pending.
        Assert.Throws<InvalidOperationException>(() => dispatchService.ApproveDispatch(fakeReceiptOrder.Id));
        Assert.Throws<InvalidOperationException>(() => dispatchService.StopDispatch(fakeReceiptOrder.Id, "Comprobante falso"));
        Assert.Throws<InvalidOperationException>(() => dispatchService.BuildTicketDto(fakeReceiptOrder.Id));

        // Administrator signs in and stops the shipment because of a fake receipt -> stock is restored automatically.
        auth.Logout();
        auth.Login("admin", "clave123");

        var stopped = dispatchService.StopDispatch(fakeReceiptOrder.Id, "Comprobante de transferencia falso");
        Assert.Equal(DispatchStatus.Stopped, stopped.Status);
        Assert.True(stopped.StockRestored);
        Assert.Equal(initialStock, inventory.GetTotalStockByProduct(target.ProductId));
        Assert.Equal(0, dispatchService.GetPendingCount());
        Assert.Throws<InvalidOperationException>(() => dispatchService.BuildTicketDto(stopped.Id));

        // Administrator creates a COD shipment, approves it, prints 80 mm ticket, dispatches it, and later handles a return.
        var codOrder = dispatchService.CreatePendingDispatch(new CreateDispatchRequest(
            target.ProductId,
            Quantity: 2,
            RecipientName: "Laura Gómez",
            DestinationAddress: "Calle 80 #15-40",
            PaymentMethod: DispatchPaymentMethod.CashOnDelivery,
            DistanceKm: 3m,
            EstimatedMinutes: 10));

        Assert.Equal(initialStock - 2, inventory.GetTotalStockByProduct(target.ProductId));

        var approved = dispatchService.ApproveDispatch(codOrder.Id, "Contraentrega confirmada");
        Assert.Equal(DispatchStatus.Approved, approved.Status);
        Assert.True(approved.CanPrintTicket);

        var ticketDto = dispatchService.BuildTicketDto(approved.Id);
        Assert.Equal("Contra entrega", ticketDto.PaymentMethodLabel);
        Assert.Equal(7.00m, ticketDto.ShippingFee); // 2 + 3*1 + 10*0.2
        Assert.Equal(approved.TotalAmount, ticketDto.TotalAmount);

        Exception? staException = null;
        var staThread = new Thread(() =>
        {
            try
            {
                var printer = new WpfPrinterService(settings, (_, _) => true);
                var doc = printer.BuildDispatchTicketDocument(ticketDto, "Almacén Central", "USD");
                var text = new TextRange(doc.ContentStart, doc.ContentEnd).Text;
                Assert.Contains("TICKET DE ENVÍO", text);
                Assert.Contains("Contra entrega", text);
                Assert.Contains("Solo efectivo al entregar", text);
                Assert.Contains("3 km · 10 min", text);
                Assert.Contains("Tarifa de envío", text);
                Assert.Contains("Laura Gómez", text);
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

        var dispatched = dispatchService.MarkDispatched(approved.Id);
        Assert.Equal(DispatchStatus.Dispatched, dispatched.Status);

        var returned = dispatchService.ReturnDispatch(dispatched.Id, "Cliente solicitó devolución por empaque");
        Assert.Equal(DispatchStatus.Returned, returned.Status);
        Assert.True(returned.StockRestored);
        Assert.Equal(initialStock, inventory.GetTotalStockByProduct(target.ProductId));

        var mods = inventory.GetProductModifications().ToList();
        Assert.Contains(mods, m => m.ActionType == "Envío detenido" && m.QuantityDelta == 3);
        Assert.Contains(mods, m => m.ActionType == "Devolución de envío" && m.QuantityDelta == 2);
    }

    /// <summary>
    /// Verifies <see cref="MainViewModel"/> navigates to <see cref="DispatchesViewModel"/> and tracks pending badge counts.
    /// </summary>
    [Fact]
    public void MainAndDispatchesViewModels_TrackPendingBadgeAndRolePermissions()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var auth = provider.GetRequiredService<IAuthService>();
        var users = provider.GetRequiredService<IUserService>();
        auth.RegisterInitialAdministrator("admin", "Henry", "clave123");
        users.CreateUser("ventas", "Camila", "venta123", UserRole.Seller);

        var inventory = provider.GetRequiredService<IInventoryService>();
        var dispatchService = provider.GetRequiredService<IDispatchService>();
        var target = inventory.GetProductStockSummary().First(p => p.TotalStock >= 5);

        dispatchService.CreatePendingDispatch(new CreateDispatchRequest(
            target.ProductId,
            1,
            "Pedro Ruiz",
            "Av. Central 100",
            DispatchPaymentMethod.Prepaid,
            ReferenceCode: "NEQ-88412",
            OriginChannel: "WhatsApp",
            PaymentPlatform: "Nequi"));

        var main = provider.GetRequiredService<MainViewModel>();
        main.StartSession();
        Assert.Equal(1, main.PendingDispatchesCount);
        Assert.True(main.HasPendingDispatches);

        main.ShowDispatchesCommand.Execute(null);
        var dispatchesVm = Assert.IsType<DispatchesViewModel>(main.CurrentViewModel);
        Assert.Equal("Envíos", main.CurrentSectionTitle);
        Assert.True(dispatchesVm.CanManageDispatches);
        Assert.Single(dispatchesVm.Dispatches);

        dispatchesVm.ApproveSelectedCommand.Execute(null);
        Assert.Equal(0, main.PendingDispatchesCount);
        Assert.False(main.HasPendingDispatches);

        auth.Logout();
        auth.Login("ventas", "venta123");
        main.StartSession();
        main.ShowDispatchesCommand.Execute(null);
        Assert.False(dispatchesVm.CanManageDispatches);
        Assert.True(dispatchesVm.IsEmployeeReadOnlyMode);
    }

    /// <summary>
    /// Verifies reactive form behavior for COD vs. Prepaid dispatches: mandatory transfer reference in Prepaid,
    /// payment platform and proof attachment, COD courier and shipping-paid-by-customer mode, and origin channel persistence.
    /// </summary>
    [Fact]
    public void DispatchFormViewModel_AdaptsFieldsForCodVsPrepaidAndPersistsOriginChannel()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var settings = provider.GetRequiredService<ISettingsService>();
        settings.UpdateSettings("Almacén Central", "USD", 10, shippingBaseFee: 3.00m, shippingRatePerKm: 1.00m, shippingRatePerMinute: 0m);

        var inventory = provider.GetRequiredService<IInventoryService>();
        var dispatchService = provider.GetRequiredService<IDispatchService>();
        var target = inventory.GetProductStockSummary().First(p => p.TotalStock >= 6);

        var proofFile = Path.Combine(_tempDirectory, "comprobante_nequi.png");
        Directory.CreateDirectory(_tempDirectory);
        File.WriteAllBytes(proofFile, new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D });

        var dialogStub = new ProofPickerDialogStub(proofFile);

        // 1. Prepaid without reference is rejected by both ViewModel and DispatchManager.
        Assert.Throws<ArgumentException>(() => dispatchService.CreatePendingDispatch(new CreateDispatchRequest(
            target.ProductId,
            1,
            "Sofía Díaz",
            "Calle 12 #4-56",
            DispatchPaymentMethod.Prepaid)));

        var prepaidForm = new DispatchTicketFormViewModel(
            dispatchService,
            target,
            settingsService: settings,
            currencyCode: "USD",
            dialogService: dialogStub);

        prepaidForm.SelectPrepaidCommand.Execute(null);
        Assert.Equal("Nequi", prepaidForm.PaymentPlatform);
        Assert.Contains(prepaidForm.PaymentPlatform, prepaidForm.PaymentPlatformOptions);
        prepaidForm.RecipientName = "Sofía Díaz";
        prepaidForm.DestinationAddress = "Calle 12 #4-56";
        prepaidForm.SelectedOriginChannel = "WhatsApp";
        prepaidForm.PaymentPlatform = "Bancolombia";
        Assert.Contains(prepaidForm.PaymentPlatform, prepaidForm.PaymentPlatformOptions);
        prepaidForm.PaymentPlatform = "Nequi";
        prepaidForm.DistanceKmText = "2";
        prepaidForm.AttachProofCommand.Execute(null);
        Assert.True(prepaidForm.HasProofFile);
        Assert.Equal("comprobante_nequi.png", prepaidForm.ProofFileName);

        prepaidForm.SaveCommand.Execute(null);
        Assert.Null(prepaidForm.CreatedOrder);
        Assert.NotEmpty(prepaidForm.ReferenceError);

        prepaidForm.ReferenceCode = "NEQ-77501";
        prepaidForm.SaveCommand.Execute(null);
        Assert.NotNull(prepaidForm.CreatedOrder);
        Assert.Equal("WhatsApp", prepaidForm.CreatedOrder!.OriginChannel);
        Assert.Equal("Nequi", prepaidForm.CreatedOrder.PaymentPlatform);
        Assert.Equal("NEQ-77501", prepaidForm.CreatedOrder.ReferenceCode);
        Assert.NotEqual(proofFile, prepaidForm.CreatedOrder.ProofFilePath);
        Assert.StartsWith(Path.Combine(_tempDirectory, "proofs"), prepaidForm.CreatedOrder.ProofFilePath, StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(prepaidForm.CreatedOrder.ProofFilePath));
        Assert.True(prepaidForm.CreatedOrder.HasProofFile);

        // 2. COD succeeds without reference, ignores stale prepaid fields, and tracks courier + customer-paid shipping.
        var codForm = new DispatchTicketFormViewModel(
            dispatchService,
            target,
            settingsService: settings,
            currencyCode: "USD",
            dialogService: dialogStub);

        codForm.SelectPrepaidCommand.Execute(null);
        codForm.ReferenceCode = "STALE-REF";
        codForm.SelectCashOnDeliveryCommand.Execute(null);
        Assert.Equal(string.Empty, codForm.ReferenceError);

        codForm.RecipientName = "Andrés Morales";
        codForm.DestinationAddress = "Av. 5 #30-10";
        codForm.SelectedOriginChannel = "Instagram";
        codForm.CourierName = "Domiciliario Carlos";
        codForm.DistanceKmText = "2"; // shipping = 3 + 2 = 5.00
        codForm.SelectShippingPaidByCustomerCommand.Execute(null);
        Assert.Equal("Cobrar productos: ", codForm.CollectionSummaryLabel);
        Assert.Contains("al repartidor", codForm.CollectionSummaryFootnote);

        codForm.SaveCommand.Execute(null);
        Assert.NotNull(codForm.CreatedOrder);
        Assert.Equal(DispatchPaymentMethod.CashOnDelivery, codForm.CreatedOrder!.PaymentMethod);
        Assert.Equal(string.Empty, codForm.CreatedOrder.ReferenceCode);
        Assert.Equal(string.Empty, codForm.CreatedOrder.PaymentPlatform);
        Assert.Equal("Instagram", codForm.CreatedOrder.OriginChannel);
        Assert.Equal("Domiciliario Carlos", codForm.CreatedOrder.CourierName);
        Assert.True(codForm.CreatedOrder.ShippingPaidByCustomerOnDelivery);
        Assert.Equal("Lo paga el cliente al recibir", codForm.CreatedOrder.ShippingCollectionLabel);

        // 3. DispatchesViewModel shows receipt verification notes only for Prepaid, never for COD, and opens proof files.
        var dispatchesVm = new DispatchesViewModel(dispatchService, inventory, dialogStub, settingsService: settings);
        dispatchesVm.SelectedDispatch = dispatchesVm.Dispatches.First(d => d.Id == prepaidForm.CreatedOrder.Id);
        Assert.True(dispatchesVm.CanOpenSelectedProof);
        Assert.True(dispatchesVm.ShowPrepaidVerificationNotes);
        Assert.False(dispatchesVm.ShowCodIncidentReasonBox);
        dispatchesVm.OpenSelectedProofCommand.Execute(null);
        Assert.Equal(prepaidForm.CreatedOrder.ProofFilePath, dialogStub.LastOpenedFilePath);

        dispatchesVm.SelectedDispatch = dispatchesVm.Dispatches.First(d => d.Id == codForm.CreatedOrder.Id);
        Assert.False(dispatchesVm.ShowPrepaidVerificationNotes);
        Assert.False(dispatchesVm.ShowCodIncidentReasonBox);
        Assert.Equal("Pendiente", dispatchesVm.SelectedDispatch.ShortStatusLabel);

        // Clicking Stop on COD without a reason reveals the inline incident reason input without mentioning receipts.
        dispatchesVm.StopSelectedCommand.Execute(null);
        Assert.True(dispatchesVm.ShowCodIncidentReasonBox);
        Assert.DoesNotContain("comprobante", dispatchesVm.StatusMessage, StringComparison.OrdinalIgnoreCase);

        // 4. KPI filter tabs toggle active state and filter Stopped/Returned accurately.
        Assert.False(dispatchesVm.IsPendingFilterActive);
        Assert.False(dispatchesVm.IsApprovedFilterActive);
        Assert.False(dispatchesVm.IsDispatchedFilterActive);
        Assert.False(dispatchesVm.IsStoppedOrReturnedFilterActive);
        Assert.Equal("Mostrando 2 de 2 envíos", dispatchesVm.FilteredSummaryText);

        dispatchService.ApproveDispatch(codForm.CreatedOrder.Id);
        dispatchService.StopDispatch(prepaidForm.CreatedOrder.Id, "Comprobante no coincide");
        dispatchesVm.LoadData();

        dispatchesVm.FilterApprovedCommand.Execute(null);
        Assert.True(dispatchesVm.IsApprovedFilterActive);
        Assert.False(dispatchesVm.IsStoppedOrReturnedFilterActive);
        Assert.Single(dispatchesVm.Dispatches);
        Assert.Equal("Mostrando 1 de 2 envíos", dispatchesVm.FilteredSummaryText);

        dispatchesVm.FilterStoppedOrReturnedCommand.Execute(null);
        Assert.False(dispatchesVm.IsApprovedFilterActive);
        Assert.True(dispatchesVm.IsStoppedOrReturnedFilterActive);
        Assert.Single(dispatchesVm.Dispatches);
        Assert.Equal(DispatchStatus.Stopped, dispatchesVm.Dispatches[0].Status);

        // Clicking the already-active KPI tab toggles back to all dispatches.
        dispatchesVm.FilterStoppedOrReturnedCommand.Execute(null);
        Assert.False(dispatchesVm.IsStoppedOrReturnedFilterActive);
        Assert.Equal(2, dispatchesVm.Dispatches.Count);
        Assert.Equal("Mostrando 2 de 2 envíos", dispatchesVm.FilteredSummaryText);
    }

    /// <summary>
    /// Verifies AUD-008: when COD shipping is paid directly by the customer to the courier,
    /// store NetAmount, StockMovement.NetAmount, DispatchTicketDto, and the 80 mm thermal ticket
    /// exclude the shipping fee from the store-collectable total while keeping courier fee as reference.
    /// </summary>
    [Fact]
    public void CashOnDelivery_ShippingPaidByCustomer_ExcludesShippingFromNetAmountAndThermalCharge()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var auth = provider.GetRequiredService<IAuthService>();
        auth.RegisterInitialAdministrator("admin", "Admin", "admin123");

        var settings = provider.GetRequiredService<ISettingsService>();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var dispatchService = provider.GetRequiredService<IDispatchService>();
        var dispatchRepo = provider.GetRequiredService<IDispatchRepository>();
        var movementRepo = provider.GetRequiredService<IStockMovementRepository>();

        var supplier = catalog.GetAllSuppliers().First();
        var product = catalog.CreateProduct(
            sku: "AUD008-01",
            name: "Chaqueta Impermeable",
            category: "Ropa",
            purchasePrice: 12.00m,
            salePrice: 25.00m,
            minStock: 2,
            supplierId: supplier.Id);
        inventory.RegisterEntry(product.Id, 10, "Stock inicial AUD-008");

        // Case 1: Customer pays shipping directly to courier (ShippingPaidByCustomerOnDelivery = true).
        var customerPaidOrder = dispatchService.CreatePendingDispatch(new CreateDispatchRequest(
            ProductId: product.Id,
            Quantity: 2,
            RecipientName: "Laura Gómez",
            DestinationAddress: "Calle 80 #15-22",
            PaymentMethod: DispatchPaymentMethod.CashOnDelivery,
            DistanceKm: 4m,
            EstimatedMinutes: 15,
            CustomShippingFee: 10.00m,
            CourierName: "Mensajero Mateo",
            ShippingPaidByCustomerOnDelivery: true));

        Assert.Equal(50.00m, customerPaidOrder.SubtotalAmount);
        Assert.Equal(10.00m, customerPaidOrder.ShippingFee);
        Assert.Equal(50.00m, customerPaidOrder.StoreCollectableAmount);
        Assert.Equal(50.00m, customerPaidOrder.NetAmount);

        var persistedCustomerPaidOrder = dispatchRepo.GetById(customerPaidOrder.Id)!;
        Assert.Equal(50.00m, persistedCustomerPaidOrder.StoreCollectableAmount);
        Assert.Equal(50.00m, persistedCustomerPaidOrder.NetAmount);

        var customerPaidMovement = movementRepo.GetByProductId(product.Id)
            .First(m => m.Id == customerPaidOrder.MovementId);
        Assert.Equal(50.00m, customerPaidMovement.NetAmount);

        dispatchService.ApproveDispatch(customerPaidOrder.Id);
        var customerPaidTicket = dispatchService.BuildTicketDto(customerPaidOrder.Id);
        Assert.Equal(50.00m, customerPaidTicket.TotalAmount);
        Assert.Equal(50.00m, customerPaidTicket.StoreCollectableAmount);
        Assert.Equal(10.00m, customerPaidTicket.ShippingFee);
        Assert.True(customerPaidTicket.ShippingPaidByCustomerOnDelivery);

        // Case 2: Store collects shipping included in total (ShippingPaidByCustomerOnDelivery = false).
        var storeIncludedOrder = dispatchService.CreatePendingDispatch(new CreateDispatchRequest(
            ProductId: product.Id,
            Quantity: 2,
            RecipientName: "Pedro Ruiz",
            DestinationAddress: "Carrera 7 #40-10",
            PaymentMethod: DispatchPaymentMethod.CashOnDelivery,
            DistanceKm: 4m,
            EstimatedMinutes: 15,
            CustomShippingFee: 10.00m,
            CourierName: "Mensajero Mateo",
            ShippingPaidByCustomerOnDelivery: false));

        Assert.Equal(60.00m, storeIncludedOrder.StoreCollectableAmount);
        Assert.Equal(60.00m, storeIncludedOrder.NetAmount);

        var storeIncludedMovement = movementRepo.GetByProductId(product.Id)
            .First(m => m.Id == storeIncludedOrder.MovementId);
        Assert.Equal(60.00m, storeIncludedMovement.NetAmount);

        dispatchService.ApproveDispatch(storeIncludedOrder.Id);
        var storeIncludedTicket = dispatchService.BuildTicketDto(storeIncludedOrder.Id);
        Assert.Equal(60.00m, storeIncludedTicket.TotalAmount);
        Assert.Equal(60.00m, storeIncludedTicket.StoreCollectableAmount);

        // Verify both 80 mm thermal FlowDocuments on an STA thread.
        Exception? staException = null;
        var sta = new Thread(() =>
        {
            try
            {
                var printer = new WpfPrinterService(settings, (_, _) => true);

                var docCustomerPaid = printer.BuildDispatchTicketDocument(customerPaidTicket, "StockFlow Demo", "USD");
                var textCustomerPaid = new TextRange(docCustomerPaid.ContentStart, docCustomerPaid.ContentEnd).Text;
                Assert.Contains("Domicilio: Lo paga el cliente al recibir", textCustomerPaid);
                Assert.Contains("COBRAR PRODUCTOS: $50.00", textCustomerPaid);
                Assert.DoesNotContain("USD", textCustomerPaid);
                Assert.Contains("Domicilio ref. (paga al repartidor): $10.00", textCustomerPaid);
                Assert.DoesNotContain("VALOR ENVÍO", textCustomerPaid);
                Assert.DoesNotContain("$60.00", textCustomerPaid);

                var docStoreIncluded = printer.BuildDispatchTicketDocument(storeIncludedTicket, "StockFlow Demo", "USD");
                var textStoreIncluded = new TextRange(docStoreIncluded.ContentStart, docStoreIncluded.ContentEnd).Text;
                Assert.Contains("Tarifa de envío", textStoreIncluded);
                Assert.Contains("VALOR ENVÍO: $60.00", textStoreIncluded);
                Assert.DoesNotContain("USD", textStoreIncluded);
            }
            catch (Exception ex)
            {
                staException = ex;
            }
        });
        sta.SetApartmentState(ApartmentState.STA);
        sta.Start();
        sta.Join();

        Assert.Null(staException);
    }

    [Fact]
    public void MovementDetails_IncludesStoreBilledShippingInTotal_AndExcludesQuickAdjustmentsFromCashFilter()
    {
        using var provider = BuildProvider();
        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var dispatchService = provider.GetRequiredService<IDispatchService>();

        var product = catalog.CreateProduct("Mouse Pro", "MOU-100", "Periféricos", null, 50m, 100m, 2);
        inventory.RegisterEntry(product.Id, 20, "Compra inicial");

        // 1. Dispatch with store-billed shipping ($100 product + $20 shipping -> TotalAmount == 120, Net == 120)
        var storeShippingOrder = dispatchService.CreatePendingDispatch(new CreateDispatchRequest(
            product.Id,
            1,
            "Camila Ríos",
            "Cra 15 #20-10",
            DispatchPaymentMethod.CashOnDelivery,
            CustomShippingFee: 20m,
            ShippingPaidByCustomerOnDelivery: false));

        // 2. Dispatch with customer-paid shipping ($100 product + $20 paid to courier -> TotalAmount == 100, Net == 100)
        var customerShippingOrder = dispatchService.CreatePendingDispatch(new CreateDispatchRequest(
            product.Id,
            1,
            "Diego Lara",
            "Av 9 #30-12",
            DispatchPaymentMethod.CashOnDelivery,
            CustomShippingFee: 20m,
            ShippingPaidByCustomerOnDelivery: true));

        // 3. Quick negative adjustment (damaged/expired stock) must NOT be treated as a Cash sale.
        inventory.AdjustStockQuick(product.Id, -2, "Vencido");

        var allDetails = inventory.GetMovementDetails().ToList();
        var storeShippingMove = allDetails.Single(m => m.Id == storeShippingOrder.MovementId);
        Assert.Equal(MovementOriginType.Dispatch, storeShippingMove.OriginType);
        Assert.Equal(20m, storeShippingMove.ShippingFee);
        Assert.Equal(120m, storeShippingMove.TotalAmount);
        Assert.Equal(120m, storeShippingMove.ResolvedNetAmount);
        Assert.True(storeShippingMove.ResolvedNetAmount <= storeShippingMove.TotalAmount);

        var customerShippingMove = allDetails.Single(m => m.Id == customerShippingOrder.MovementId);
        Assert.Equal(MovementOriginType.Dispatch, customerShippingMove.OriginType);
        Assert.Equal(0m, customerShippingMove.ShippingFee);
        Assert.Equal(100m, customerShippingMove.TotalAmount);
        Assert.Equal(100m, customerShippingMove.ResolvedNetAmount);

        var quickLossMove = allDetails.Single(m => m.OriginType == MovementOriginType.QuickAdjustment && m.MovementType == MovementType.Exit);
        Assert.Equal("Ajuste rápido", quickLossMove.PaymentMethodLabel);

        var cashSales = inventory.GetMovementDetails(new StockMovementFilter(PaymentMethod: PaymentMethodType.Cash)).ToList();
        Assert.DoesNotContain(cashSales, m => m.Id == quickLossMove.Id);
        Assert.Contains(cashSales, m => m.Id == storeShippingMove.Id);
    }

    /// <summary>
    /// Regression test for AUD-032: CreatePendingDispatch must reject incompatible PaymentMethod/SalePaymentMethod
    /// combinations and undefined enum values instead of silently coercing them.
    /// </summary>
    [Fact]
    public void CreatePendingDispatch_RejectsIncompatiblePaymentMethodCombinationsAndUndefinedEnums()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var auth = provider.GetRequiredService<IAuthService>();
        auth.RegisterInitialAdministrator("admin", "Admin", "ClaveAdmin123");

        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var dispatchService = provider.GetRequiredService<IDispatchService>();

        var product = catalog.CreateProduct("Cafe 500g", "CAF-032", "Alimentos", null, 10m, 25m);
        inventory.RegisterEntry(product.Id, 20, "Carga inicial");

        Assert.Throws<ArgumentException>(() => dispatchService.CreatePendingDispatch(new CreateDispatchRequest(
            product.Id, 1, "Cliente Uno", "Calle 1",
            DispatchPaymentMethod.Prepaid,
            ReferenceCode: "REF-1",
            SalePaymentMethod: PaymentMethodType.Cash)));

        Assert.Throws<ArgumentException>(() => dispatchService.CreatePendingDispatch(new CreateDispatchRequest(
            product.Id, 1, "Cliente Dos", "Calle 2",
            DispatchPaymentMethod.CashOnDelivery,
            SalePaymentMethod: PaymentMethodType.Card)));

        Assert.Throws<ArgumentException>(() => dispatchService.CreatePendingDispatch(new CreateDispatchRequest(
            product.Id, 1, "Cliente Tres", "Calle 3",
            DispatchPaymentMethod.CashOnDelivery,
            SalePaymentMethod: PaymentMethodType.StoreCredit)));

        Assert.Throws<ArgumentException>(() => dispatchService.CreatePendingDispatch(new CreateDispatchRequest(
            product.Id, 1, "Cliente Cuatro", "Calle 4",
            (DispatchPaymentMethod)99,
            ReferenceCode: "REF-4")));

        Assert.Throws<ArgumentException>(() => dispatchService.CreatePendingDispatch(new CreateDispatchRequest(
            product.Id, 1, "Cliente Cinco", "Calle 5",
            DispatchPaymentMethod.Prepaid,
            ReferenceCode: "REF-5",
            SalePaymentMethod: (PaymentMethodType)99)));

        // Stock must remain completely untouched after rejected requests.
        Assert.Equal(20, inventory.GetTotalStockByProduct(product.Id));
    }

    /// <summary>
    /// Regression test for AUD-033: DispatchesViewModel must load dispatches once per LoadData()
    /// and filter SearchText/Status/Payment changes in memory without issuing extra GetDispatches() queries.
    /// </summary>
    [Fact]
    public void DispatchesViewModel_SearchAndFilters_FilterInMemoryWithoutExtraServiceQueries()
    {
        using var provider = BuildProvider();
        DependencyInjection.InitializeDatabase(provider);

        var auth = provider.GetRequiredService<IAuthService>();
        auth.RegisterInitialAdministrator("admin", "Admin", "ClaveAdmin123");

        var catalog = provider.GetRequiredService<ICatalogService>();
        var inventory = provider.GetRequiredService<IInventoryService>();
        var realDispatch = provider.GetRequiredService<IDispatchService>();

        var product = catalog.CreateProduct("Arroz 1kg", "ARR-033", "Alimentos", null, 3m, 6m);
        inventory.RegisterEntry(product.Id, 20, "Carga inicial");

        realDispatch.CreatePendingDispatch(new CreateDispatchRequest(
            product.Id, 1, "Carlos Perez", "Calle 10", DispatchPaymentMethod.CashOnDelivery));
        var second = realDispatch.CreatePendingDispatch(new CreateDispatchRequest(
            product.Id, 1, "Maria Gomez", "Calle 20", DispatchPaymentMethod.Prepaid, ReferenceCode: "REF-20"));
        realDispatch.ApproveDispatch(second.Id, "OK");

        var countingService = new CountingDispatchService(realDispatch);
        var vm = new DispatchesViewModel(countingService, inventory, new ProofPickerDialogStub(""));

        Assert.Equal(1, countingService.GetDispatchesCalls);
        Assert.Equal(2, vm.Dispatches.Count);
        Assert.Equal(1, vm.PendingCount);
        Assert.Equal(1, vm.ApprovedCount);

        vm.SearchText = "M";
        vm.SearchText = "Ma";
        vm.SearchText = "Maria";
        Assert.Single(vm.Dispatches);
        Assert.Equal("Maria Gomez", vm.Dispatches[0].RecipientName);

        vm.SearchText = string.Empty;
        vm.FilterPendingCommand.Execute(null);
        Assert.Single(vm.Dispatches);
        Assert.Equal("Carlos Perez", vm.Dispatches[0].RecipientName);

        vm.ResetFiltersCommand.Execute(null);
        Assert.Equal(2, vm.Dispatches.Count);

        // Zero additional DB/service calls during search and filter interactions.
        Assert.Equal(1, countingService.GetDispatchesCalls);
    }

    private sealed class CountingDispatchService : IDispatchService
    {
        private readonly IDispatchService _inner;
        public int GetDispatchesCalls { get; private set; }

        public CountingDispatchService(IDispatchService inner) => _inner = inner;

        public decimal CalculateShippingFee(decimal distanceKm, int estimatedMinutes) => _inner.CalculateShippingFee(distanceKm, estimatedMinutes);
        public DispatchOrderDto CreatePendingDispatch(CreateDispatchRequest request) => _inner.CreatePendingDispatch(request);
        public DispatchOrderDto ApproveDispatch(int dispatchId, string reviewNotes = "") => _inner.ApproveDispatch(dispatchId, reviewNotes);
        public DispatchOrderDto MarkDispatched(int dispatchId, string reviewNotes = "") => _inner.MarkDispatched(dispatchId, reviewNotes);
        public DispatchOrderDto StopDispatch(int dispatchId, string reason) => _inner.StopDispatch(dispatchId, reason);
        public DispatchOrderDto ReturnDispatch(int dispatchId, string reason) => _inner.ReturnDispatch(dispatchId, reason);
        public IEnumerable<DispatchOrderDto> GetDispatches(DispatchFilter? filter = null)
        {
            GetDispatchesCalls++;
            return _inner.GetDispatches(filter);
        }
        public int GetPendingCount() => _inner.GetPendingCount();
        public DispatchTicketDto BuildTicketDto(int dispatchId) => _inner.BuildTicketDto(dispatchId);
    }

    private sealed class ProofPickerDialogStub : IDialogService
    {
        private readonly string _proofPath;

        public string? LastOpenedFilePath { get; private set; }

        public ProofPickerDialogStub(string proofPath) => _proofPath = proofPath;

        public bool ShowProductForm(ProductFormViewModel viewModel) => false;
        public bool ShowSupplierForm(SupplierFormViewModel viewModel) => false;
        public bool ShowMovementForm(MovementFormViewModel viewModel) => false;
        public bool Confirm(string message, string title) => true;
        public string? ShowSaveFileDialog(string defaultFileName, string filter) => null;
        public string? ShowOpenFileDialog(string filter) => _proofPath;
        public void OpenLocalFile(string filePath) => LastOpenedFilePath = filePath;
    }

    private ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddTiendaBodegasServices(_tempDirectory);
        return services.BuildServiceProvider();
    }

    /// <summary>
    /// Cleans up temporary SQLite files.
    /// </summary>
    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDirectory))
            Directory.Delete(_tempDirectory, recursive: true);
    }
}
