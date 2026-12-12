using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.Domain.Interfaces;

namespace TiendaBodegas.Application.Services;

/// <summary>
/// Application service enforcing validation and referential integrity rules for products and suppliers.
/// </summary>
public class CatalogManager : ICatalogService
{
    private readonly IProductRepository _productRepository;
    private readonly ISupplierRepository _supplierRepository;
    private readonly IStockMovementRepository _movementRepository;
    private readonly IProductModificationRepository? _modificationRepository;
    private readonly IAuthService? _authService;
    private readonly IUnitOfWork? _unitOfWork;

    /// <summary>
    /// Initializes a new instance of <see cref="CatalogManager"/>.
    /// </summary>
    public CatalogManager(
        IProductRepository productRepository,
        ISupplierRepository supplierRepository,
        IStockMovementRepository movementRepository,
        IProductModificationRepository? modificationRepository = null,
        IAuthService? authService = null,
        IUnitOfWork? unitOfWork = null)
    {
        _productRepository = productRepository;
        _supplierRepository = supplierRepository;
        _movementRepository = movementRepository;
        _modificationRepository = modificationRepository;
        _authService = authService;
        _unitOfWork = unitOfWork;
    }

    /// <summary>
    /// Retrieves all persisted products.
    /// </summary>
    public IEnumerable<Product> GetAllProducts() => _productRepository.GetAll();

    /// <summary>
    /// Validates product inputs, checks SKU uniqueness and supplier existence, and creates a new product.
    /// </summary>
    public Product CreateProduct(
        string name,
        string sku,
        string category,
        int? supplierId,
        decimal purchasePrice,
        decimal salePrice,
        int minStock = 0)
    {
        EnsureCanManageCatalog("crear productos en el catálogo");
        return ExecuteInTransaction(() =>
        {
            ValidateProductInputs(name, sku, category, supplierId, purchasePrice, salePrice, minStock, excludeProductId: null);

            var product = new Product(name, sku, category, supplierId, purchasePrice, salePrice, minStock);
            _productRepository.Add(product);

            RecordProductAudit(
                product.Id,
                product.SKU,
                product.Name,
                "Creación de producto",
                stock: 0,
                notes: $"Categoría: {product.Category} · Venta: {product.SalePrice:0.##} · Mín.: {product.MinStock}");

            return product;
        });
    }

    /// <summary>
    /// Validates product inputs, checks SKU uniqueness and supplier existence, and updates the matching product.
    /// </summary>
    public void UpdateProduct(
        int id,
        string name,
        string sku,
        string category,
        int? supplierId,
        decimal purchasePrice,
        decimal salePrice,
        int minStock = 0)
    {
        EnsureCanManageCatalog("editar productos del catálogo");
        ExecuteInTransaction(() =>
        {
            var existing = _productRepository.GetById(id)
                ?? throw new ArgumentException("El producto especificado no existe.", nameof(id));

            ValidateProductInputs(name, sku, category, supplierId, purchasePrice, salePrice, minStock, excludeProductId: id);

            var changes = DescribeProductChanges(existing, name, sku, category, supplierId, purchasePrice, salePrice, minStock);
            existing.Update(name, sku, category, supplierId, purchasePrice, salePrice, minStock);
            _productRepository.Update(existing);

            if (changes.Count > 0)
            {
                var currentStock = CalculateCurrentStock(existing.Id);
                RecordProductAudit(
                    existing.Id,
                    existing.SKU,
                    existing.Name,
                    "Edición de producto",
                    stock: currentStock,
                    notes: string.Join(" · ", changes));
            }
        });
    }

    /// <summary>
    /// Deletes a product only when it has no recorded stock movements.
    /// </summary>
    public void DeleteProduct(int id)
    {
        EnsureCanManageCatalog("eliminar productos del catálogo");
        ExecuteInTransaction(() =>
        {
            var existing = _productRepository.GetById(id)
                ?? throw new ArgumentException("El producto especificado no existe.", nameof(id));

            if (_movementRepository.GetByProductId(id).Any())
                throw new InvalidOperationException("No se puede eliminar un producto que ya tiene movimientos registrados.");

            _productRepository.Delete(id);
            RecordProductAudit(
                existing.Id,
                existing.SKU,
                existing.Name,
                "Eliminación de producto",
                stock: 0,
                notes: $"Producto eliminado ({existing.Category})");
        });
    }

    /// <summary>
    /// Determines whether the provided SKU is free to use (optionally excluding the product being edited).
    /// </summary>
    public bool IsSkuAvailable(string sku, int? excludeProductId = null)
    {
        if (string.IsNullOrWhiteSpace(sku))
            return false;

        var existing = _productRepository.GetBySku(sku.Trim());
        return existing == null || (excludeProductId.HasValue && existing.Id == excludeProductId.Value);
    }

    /// <summary>
    /// Retrieves all persisted suppliers.
    /// </summary>
    public IEnumerable<Supplier> GetAllSuppliers()
    {
        RolePermissions.EnsureAuthorized(_authService, RolePermissions.CanAccessSuppliers, "consultar el directorio de proveedores");
        return _supplierRepository.GetAll();
    }

    /// <summary>
    /// Validates supplier inputs, verifies optional code uniqueness, and creates a new supplier.
    /// </summary>
    public Supplier CreateSupplier(
        string name,
        string contact,
        string mainCategory,
        SupplierStatus status = SupplierStatus.Active,
        string code = "")
    {
        EnsureCanManageCatalog("crear proveedores");
        return ExecuteInTransaction(() =>
        {
            ValidateSupplierInputs(name, contact, mainCategory, status, code, excludeSupplierId: null);

            var supplier = new Supplier(name, contact, mainCategory, status, code);
            _supplierRepository.Add(supplier);
            return supplier;
        });
    }

    /// <summary>
    /// Validates supplier inputs, verifies optional code uniqueness, and updates the matching supplier.
    /// </summary>
    public void UpdateSupplier(
        int id,
        string name,
        string contact,
        string mainCategory,
        SupplierStatus status,
        string? code = null)
    {
        EnsureCanManageCatalog("editar proveedores");
        ExecuteInTransaction(() =>
        {
            var existing = _supplierRepository.GetById(id)
                ?? throw new ArgumentException("El proveedor especificado no existe.", nameof(id));

            ValidateSupplierInputs(name, contact, mainCategory, status, code, excludeSupplierId: id);

            existing.Update(name, contact, mainCategory, status, code);
            _supplierRepository.Update(existing);
        });
    }

    /// <summary>
    /// Deletes a supplier only when it has no linked products.
    /// </summary>
    public void DeleteSupplier(int id)
    {
        EnsureCanManageCatalog("eliminar proveedores");
        ExecuteInTransaction(() =>
        {
            _ = _supplierRepository.GetById(id)
                ?? throw new ArgumentException("El proveedor especificado no existe.", nameof(id));

            if (_productRepository.GetBySupplierId(id).Any())
                throw new InvalidOperationException("No se puede eliminar un proveedor que tiene productos asociados.");

            _supplierRepository.Delete(id);
        });
    }

    private void ExecuteInTransaction(Action work)
    {
        if (_unitOfWork != null)
            _unitOfWork.ExecuteInTransaction(work);
        else
            work();
    }

    private T ExecuteInTransaction<T>(Func<T> work) =>
        _unitOfWork != null ? _unitOfWork.ExecuteInTransaction(work) : work();

    /// <summary>
    /// Determines whether the provided supplier code is non-empty and free to use (optionally excluding the supplier being edited).
    /// </summary>
    public bool IsSupplierCodeAvailable(string code, int? excludeSupplierId = null)
    {
        if (string.IsNullOrWhiteSpace(code))
            return false;

        var existing = _supplierRepository.GetByCode(code.Trim());
        return existing == null || (excludeSupplierId.HasValue && existing.Id == excludeSupplierId.Value);
    }

    /// <summary>
    /// Validates required fields, pricing bounds, supplier reference, non-negative minimum stock, and SKU uniqueness.
    /// </summary>
    private void ValidateProductInputs(
        string name,
        string sku,
        string category,
        int? supplierId,
        decimal purchasePrice,
        decimal salePrice,
        int minStock,
        int? excludeProductId)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("El nombre del producto es obligatorio.", nameof(name));

        if (string.IsNullOrWhiteSpace(sku))
            throw new ArgumentException("El SKU del producto es obligatorio.", nameof(sku));

        if (string.IsNullOrWhiteSpace(category))
            throw new ArgumentException("La categoría del producto es obligatoria.", nameof(category));

        if (purchasePrice < 0)
            throw new ArgumentOutOfRangeException(nameof(purchasePrice), "El precio de compra no puede ser negativo.");

        if (salePrice <= 0)
            throw new ArgumentOutOfRangeException(nameof(salePrice), "El precio de venta debe ser mayor a cero.");

        if (minStock < 0)
            throw new ArgumentOutOfRangeException(nameof(minStock), "El stock mínimo no puede ser negativo.");

        if (supplierId.HasValue && _supplierRepository.GetById(supplierId.Value) == null)
            throw new ArgumentException("El proveedor especificado no existe.", nameof(supplierId));

        if (!IsSkuAvailable(sku, excludeProductId))
            throw new InvalidOperationException("Ya existe un producto con el mismo SKU.");
    }

    /// <summary>
    /// Validates required fields, status enum value, and optional code uniqueness for supplier creation or update.
    /// </summary>
    private void ValidateSupplierInputs(
        string name,
        string contact,
        string mainCategory,
        SupplierStatus status,
        string? code,
        int? excludeSupplierId)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("La razón social del proveedor es obligatoria.", nameof(name));

        if (string.IsNullOrWhiteSpace(contact))
            throw new ArgumentException("El contacto del proveedor es obligatorio.", nameof(contact));

        if (string.IsNullOrWhiteSpace(mainCategory))
            throw new ArgumentException("La categoría principal del proveedor es obligatoria.", nameof(mainCategory));

        if (!Enum.IsDefined(status))
            throw new ArgumentOutOfRangeException(nameof(status), "El estado del proveedor no es válido.");

        if (!string.IsNullOrWhiteSpace(code) && !IsSupplierCodeAvailable(code, excludeSupplierId))
            throw new InvalidOperationException("Ya existe un proveedor con el mismo código.");
    }

    private int CalculateCurrentStock(int productId)
    {
        return _movementRepository.GetByProductId(productId)
            .Sum(m => m.MovementType == MovementType.Entry ? m.Quantity : -m.Quantity);
    }

    private void EnsureCanManageCatalog(string actionDescription)
    {
        RolePermissions.EnsureAuthorized(_authService, RolePermissions.CanManageCatalog, actionDescription);
    }

    private void RecordProductAudit(
        int productId,
        string sku,
        string name,
        string actionType,
        int stock,
        string notes)
    {
        if (_modificationRepository == null)
            return;

        var user = _authService?.CurrentUser;
        var actor = user?.DisplayName;
        if (string.IsNullOrWhiteSpace(actor))
            actor = user?.Username ?? "Sistema";

        _modificationRepository.Add(new ProductModification(
            productId,
            sku,
            name,
            actionType,
            quantityDelta: 0,
            previousStock: stock,
            newStock: stock,
            performedBy: actor,
            notes: notes,
            performedByGuid: user?.UserGuid));
    }

    private static List<string> DescribeProductChanges(
        Product existing,
        string name,
        string sku,
        string category,
        int? supplierId,
        decimal purchasePrice,
        decimal salePrice,
        int minStock)
    {
        var changes = new List<string>();
        var trimmedName = name.Trim();
        var trimmedSku = sku.Trim();
        var trimmedCategory = category.Trim();

        if (!string.Equals(existing.Name, trimmedName, StringComparison.Ordinal))
            changes.Add($"Nombre: {existing.Name} -> {trimmedName}");
        if (!string.Equals(existing.SKU, trimmedSku, StringComparison.Ordinal))
            changes.Add($"SKU: {existing.SKU} -> {trimmedSku}");
        if (!string.Equals(existing.Category, trimmedCategory, StringComparison.Ordinal))
            changes.Add($"Categoría: {existing.Category} -> {trimmedCategory}");
        if (existing.PurchasePrice != purchasePrice)
            changes.Add($"Compra: {existing.PurchasePrice:0.##} -> {purchasePrice:0.##}");
        if (existing.SalePrice != salePrice)
            changes.Add($"Venta: {existing.SalePrice:0.##} -> {salePrice:0.##}");
        if (existing.MinStock != minStock)
            changes.Add($"Stock mín.: {existing.MinStock} -> {minStock}");
        if (existing.SupplierId != supplierId)
            changes.Add("Proveedor actualizado");

        return changes;
    }
}
