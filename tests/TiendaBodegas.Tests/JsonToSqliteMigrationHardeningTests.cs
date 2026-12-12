using System.IO;
using Microsoft.Data.Sqlite;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Infrastructure.Persistence.Sqlite;
using TiendaBodegas.Infrastructure.Persistence.Sqlite.Repositories;
using Xunit;

namespace TiendaBodegas.Tests;

/// <summary>
/// Regression tests for AUD-012 verifying that <see cref="JsonToSqliteMigrator"/> preserves all
/// <c>Settings</c> and <c>StockMovements</c> columns, trims product SKUs, backfills movement snapshots,
/// and rejects null records, null strings, and invalid numeric bounds atomically.
/// </summary>
public class JsonToSqliteMigrationHardeningTests : IDisposable
{
    private readonly string _tempDirectory;

    public JsonToSqliteMigrationHardeningTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "StockFlowAud012Tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDirectory);
    }

    [Fact]
    public void MigrateIfNeeded_PreservesAllSettingsAndMovementColumns_AndTrimsProductSku()
    {
        var actorGuid = Guid.NewGuid();

        File.WriteAllText(Path.Combine(_tempDirectory, "proveedores.json"), """
        [
          {
            "Id": 1,
            "Codigo": " PRV-07 ",
            "Nombre": " Distribuidora Cafetera ",
            "Contacto": " ventas@cafetera.co ",
            "CategoriaPrincipal": " Bebidas ",
            "Estado": 1
          }
        ]
        """);

        File.WriteAllText(Path.Combine(_tempDirectory, "productos.json"), """
        [
          {
            "Id": 1,
            "Nombre": " Café Especial 500g ",
            "SKU": " ABC-01 ",
            "Categoria": " Bebidas ",
            "ProveedorId": 1,
            "PrecioCompra": 18000,
            "PrecioVenta": 25000,
            "StockMinimo": 4
          }
        ]
        """);

        File.WriteAllText(Path.Combine(_tempDirectory, "tickets.json"), $$"""
        [
          {
            "Id": 1,
            "Fecha": "2026-11-10T09:00:00",
            "ProductoId": 1,
            "Cantidad": 10,
            "Tipo": 0,
            "Observaciones": "Compra inicial"
          },
          {
            "Id": 2,
            "Fecha": "2026-11-11T15:45:00",
            "ProductoId": 1,
            "Cantidad": 2,
            "Tipo": 1,
            "Observaciones": "Venta mostrador",
            "PerformedByGuid": "{{actorGuid:D}}",
            "PerformedByName": " Camila Rojas ",
            "PaymentMethod": 3,
            "PaymentReference": " ADDI-8841 ",
            "CustomerName": " Carlos Méndez ",
            "CommissionPercent": 7.5,
            "CommissionAmount": 3750,
            "NetAmount": 50000,
            "FeeAddedToCustomer": true,
            "UnitPrice": 25000,
            "CurrencyCode": "cop",
            "ProductSku": " ABC-01 "
          }
        ]
        """);

        File.WriteAllText(Path.Combine(_tempDirectory, "settings.json"), """
        {
          "NombreNegocio": " Bodega Premium ",
          "MonedaPrincipal": " cop ",
          "UmbralBajoStock": 6,
          "Tema": "Dark",
          "TarifaBaseEnvio": 5000,
          "TarifaPorKm": 1250,
          "TarifaPorMinuto": 300,
          "MediosPagoActivos": "Cash,Transfer,Addi",
          "ComisionAddiPorcentaje": 7.5,
          "ComisionSistecreditoPorcentaje": 4.25,
          "ModoComisionCredito": 1
        }
        """);

        using var context = new SqliteDataContext(_tempDirectory);
        var result = JsonToSqliteMigrator.MigrateIfNeeded(_tempDirectory, context);

        Assert.True(result.Migrated);
        Assert.True(result.SettingsMigrated);
        Assert.Equal(1, result.SuppliersMigrated);
        Assert.Equal(1, result.ProductsMigrated);
        Assert.Equal(2, result.MovementsMigrated);

        var supplierRepo = new SqliteSupplierRepository(context);
        var supplier = Assert.Single(supplierRepo.GetAll());
        Assert.Equal("PRV-07", supplier.Code);
        Assert.Equal("Distribuidora Cafetera", supplier.Name);
        Assert.Equal("ventas@cafetera.co", supplier.Contact);
        Assert.Equal("Bebidas", supplier.MainCategory);
        Assert.Equal(SupplierStatus.UnderReview, supplier.Status);

        var productRepo = new SqliteProductRepository(context);
        var product = productRepo.GetBySku("ABC-01");
        Assert.NotNull(product);
        Assert.Equal("ABC-01", product!.SKU);
        Assert.Equal("Café Especial 500g", product.Name);
        Assert.Equal("Bebidas", product.Category);

        var settings = new SqliteSettingsRepository(context).Get();
        Assert.Equal("Bodega Premium", settings.BusinessName);
        Assert.Equal("COP", settings.CurrencyCode);
        Assert.Equal(6, settings.DefaultLowStockThreshold);
        Assert.Equal(ThemeModes.Dark, settings.ThemeMode);
        Assert.Equal(5000m, settings.ShippingBaseFee);
        Assert.Equal(1250m, settings.ShippingRatePerKm);
        Assert.Equal(300m, settings.ShippingRatePerMinute);
        Assert.Equal("Cash,Transfer,Addi", settings.EnabledPaymentMethods);
        Assert.Equal(7.5m, settings.AddiCommissionPercent);
        Assert.Equal(4.25m, settings.SistecreditoCommissionPercent);
        Assert.Equal(CreditFeeMode.DeductFromStore, settings.CreditFeeMode);

        var movements = new SqliteStockMovementRepository(context).GetAll().OrderBy(m => m.Id).ToList();
        Assert.Equal(2, movements.Count);

        // Legacy entry without explicit snapshots receives backfilled UnitPrice, CurrencyCode, and trimmed ProductSku
        var entry = movements[0];
        Assert.Null(entry.PerformedByGuid);
        Assert.Equal("Sistema", entry.PerformedByName);
        Assert.Equal(18000m, entry.UnitPrice);
        Assert.Equal("COP", entry.CurrencyCode);
        Assert.Equal("ABC-01", entry.ProductSku);

        // Rich exit movement preserves all POS, audit, commission, and snapshot columns
        var sale = movements[1];
        Assert.Equal(actorGuid, sale.PerformedByGuid);
        Assert.Equal("Camila Rojas", sale.PerformedByName);
        Assert.Equal(PaymentMethodType.Addi, sale.PaymentMethod);
        Assert.Equal("ADDI-8841", sale.PaymentReference);
        Assert.Equal("Carlos Méndez", sale.CustomerName);
        Assert.Equal(7.5m, sale.CommissionPercent);
        Assert.Equal(3750m, sale.CommissionAmount);
        Assert.Equal(50000m, sale.NetAmount);
        Assert.True(sale.FeeAddedToCustomer);
        Assert.Equal(25000m, sale.UnitPrice);
        Assert.Equal("COP", sale.CurrencyCode);
        Assert.Equal("ABC-01", sale.ProductSku);
    }

    [Fact]
    public void MigrateIfNeeded_LegacyMinimalSettingsJson_PreservesV10ReferenceCommissionDefaults()
    {
        File.WriteAllText(Path.Combine(_tempDirectory, "settings.json"), """
        {
          "NombreNegocio": "Tienda Legada",
          "MonedaPrincipal": "USD",
          "UmbralBajoStock": 10
        }
        """);

        using var context = new SqliteDataContext(_tempDirectory);
        var result = JsonToSqliteMigrator.MigrateIfNeeded(_tempDirectory, context);

        Assert.True(result.Migrated);
        Assert.True(result.SettingsMigrated);

        var settings = new SqliteSettingsRepository(context).Get();
        Assert.Equal(PaymentMethodCatalog.DefaultAddiCommissionPercent, settings.AddiCommissionPercent);
        Assert.Equal(PaymentMethodCatalog.DefaultSistecreditoCommissionPercent, settings.SistecreditoCommissionPercent);
        Assert.Equal(PaymentMethodCatalog.DefaultEnabledCsv, settings.EnabledPaymentMethods);
        Assert.Equal(ThemeModes.Light, settings.ThemeMode);
        Assert.Equal(CreditFeeMode.AddToCustomer, settings.CreditFeeMode);
    }

    [Theory]
    [InlineData("proveedores.json", "[null]")]
    [InlineData("productos.json", "[null]")]
    [InlineData("tickets.json", "[null]")]
    public void MigrateIfNeeded_WhenJsonArrayContainsNullElement_ThrowsInvalidOperationExceptionWithoutWritingData(
        string fileName,
        string content)
    {
        File.WriteAllText(Path.Combine(_tempDirectory, fileName), content);

        using var context = new SqliteDataContext(_tempDirectory);
        Assert.Throws<InvalidOperationException>(() =>
            JsonToSqliteMigrator.MigrateIfNeeded(_tempDirectory, context));

        AssertDatabaseIsEmpty(context);
    }

    [Theory]
    [InlineData("""[{"Id":1,"Codigo":"PRV-01","Nombre":null,"Contacto":"a@b.com","CategoriaPrincipal":"Cat","Estado":0}]""")]
    [InlineData("""[{"Id":1,"Codigo":"PRV-01","Nombre":"Prov","Contacto":null,"CategoriaPrincipal":"Cat","Estado":0}]""")]
    [InlineData("""[{"Id":1,"Codigo":"PRV-01","Nombre":"Prov","Contacto":"a@b.com","CategoriaPrincipal":null,"Estado":0}]""")]
    [InlineData("""[{"Id":1,"Codigo":"PRV-01","Nombre":"Prov","Contacto":"a@b.com","CategoriaPrincipal":"Cat","Estado":99}]""")]
    public void MigrateIfNeeded_WhenSupplierHasNullOrInvalidField_ThrowsInvalidOperationException(string suppliersJson)
    {
        File.WriteAllText(Path.Combine(_tempDirectory, "proveedores.json"), suppliersJson);

        using var context = new SqliteDataContext(_tempDirectory);
        Assert.Throws<InvalidOperationException>(() =>
            JsonToSqliteMigrator.MigrateIfNeeded(_tempDirectory, context));

        AssertDatabaseIsEmpty(context);
    }

    [Theory]
    [InlineData("""[{"Id":1,"Nombre":null,"SKU":"SKU-1","Categoria":"Cat","PrecioCompra":1,"PrecioVenta":2,"StockMinimo":0}]""")]
    [InlineData("""[{"Id":1,"Nombre":"Prod","SKU":"SKU-1","Categoria":null,"PrecioCompra":1,"PrecioVenta":2,"StockMinimo":0}]""")]
    [InlineData("""[{"Id":1,"Nombre":"Prod","SKU":"SKU-1","Categoria":"Cat","PrecioCompra":-1,"PrecioVenta":2,"StockMinimo":0}]""")]
    [InlineData("""[{"Id":1,"Nombre":"Prod","SKU":"SKU-1","Categoria":"Cat","PrecioCompra":1,"PrecioVenta":0,"StockMinimo":0}]""")]
    [InlineData("""[{"Id":1,"Nombre":"Prod","SKU":"SKU-1","Categoria":"Cat","PrecioCompra":1,"PrecioVenta":-5,"StockMinimo":0}]""")]
    [InlineData("""[{"Id":1,"Nombre":"Prod","SKU":"SKU-1","Categoria":"Cat","PrecioCompra":1,"PrecioVenta":2,"StockMinimo":-1}]""")]
    public void MigrateIfNeeded_WhenProductHasNullOrOutOfRangeField_ThrowsInvalidOperationException(string productsJson)
    {
        File.WriteAllText(Path.Combine(_tempDirectory, "productos.json"), productsJson);

        using var context = new SqliteDataContext(_tempDirectory);
        Assert.Throws<InvalidOperationException>(() =>
            JsonToSqliteMigrator.MigrateIfNeeded(_tempDirectory, context));

        AssertDatabaseIsEmpty(context);
    }

    [Theory]
    [InlineData("""{"NombreNegocio":null,"MonedaPrincipal":"COP","UmbralBajoStock":5}""")]
    [InlineData("""{"NombreNegocio":"Tienda","MonedaPrincipal":null,"UmbralBajoStock":5}""")]
    [InlineData("""{"NombreNegocio":"Tienda","MonedaPrincipal":"COP","UmbralBajoStock":-1}""")]
    [InlineData("""{"NombreNegocio":"Tienda","MonedaPrincipal":"COP","UmbralBajoStock":5,"TarifaBaseEnvio":-100}""")]
    [InlineData("""{"NombreNegocio":"Tienda","MonedaPrincipal":"COP","UmbralBajoStock":5,"ComisionAddiPorcentaje":150}""")]
    public void MigrateIfNeeded_WhenSettingsHasNullOrInvalidField_ThrowsInvalidOperationException(string settingsJson)
    {
        File.WriteAllText(Path.Combine(_tempDirectory, "settings.json"), settingsJson);

        using var context = new SqliteDataContext(_tempDirectory);
        Assert.Throws<InvalidOperationException>(() =>
            JsonToSqliteMigrator.MigrateIfNeeded(_tempDirectory, context));

        AssertDatabaseIsEmpty(context);
    }

    private static void AssertDatabaseIsEmpty(SqliteDataContext context)
    {
        Assert.Empty(new SqliteSupplierRepository(context).GetAll());
        Assert.Empty(new SqliteProductRepository(context).GetAll());
        Assert.Empty(new SqliteStockMovementRepository(context).GetAll());

        using var connection = context.CreateOpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM Settings;";
        Assert.Equal(0, Convert.ToInt32(command.ExecuteScalar()));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDirectory))
            Directory.Delete(_tempDirectory, recursive: true);
    }
}
