using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.UI.Services;

namespace TiendaBodegas.UI.ViewModels;

/// <summary>
/// ViewModel managing the searchable supplier directory and CRUD actions.
/// </summary>
public partial class SuppliersViewModel : ObservableObject
{
    private readonly ICatalogService _catalogService;
    private readonly IDialogService _dialogService;
    private readonly IAuthService? _authService;
    private List<Supplier> _allSuppliers = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(EditSupplierCommand), nameof(DeleteSupplierCommand))]
    private Supplier? _selectedSupplier;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private bool _isErrorMessage;

    /// <summary>
    /// Gets the filtered observable collection of suppliers bound to the UI.
    /// </summary>
    public ObservableCollection<Supplier> Suppliers { get; } = new();

    /// <summary>
    /// Initializes a new instance of <see cref="SuppliersViewModel"/> and loads initial data when authorized.
    /// </summary>
    public SuppliersViewModel(
        ICatalogService catalogService,
        IDialogService dialogService,
        IAuthService? authService = null)
    {
        _catalogService = catalogService;
        _dialogService = dialogService;
        _authService = authService;
        if (RolePermissions.IsAuthorized(_authService, RolePermissions.CanAccessSuppliers))
            LoadData();
    }

    /// <summary>
    /// Clears cached suppliers, selection, search filter, and status state between sessions.
    /// </summary>
    public void ResetSessionState()
    {
        _allSuppliers = new List<Supplier>();
        Suppliers.Clear();
        SelectedSupplier = null;
        SearchText = string.Empty;
        ClearStatus();
    }

    /// <summary>
    /// Reloads all suppliers from the catalog service and applies the current search filter.
    /// </summary>
    public void LoadData()
    {
        if (!RolePermissions.IsAuthorized(_authService, RolePermissions.CanAccessSuppliers))
        {
            _allSuppliers = new List<Supplier>();
            Suppliers.Clear();
            return;
        }

        _allSuppliers = _catalogService.GetAllSuppliers().ToList();
        ApplyFilter();
    }

    /// <summary>
    /// Opens the modal form to create a new supplier.
    /// </summary>
    [RelayCommand]
    public void CreateSupplier()
    {
        ClearStatus();
        var formViewModel = new SupplierFormViewModel(_catalogService);
        if (_dialogService.ShowSupplierForm(formViewModel))
        {
            LoadData();
            SetSuccessStatus("Proveedor creado correctamente.");
        }
    }

    /// <summary>
    /// Opens the modal form to edit the currently selected supplier.
    /// </summary>
    [RelayCommand(CanExecute = nameof(HasSelectedSupplier))]
    public void EditSupplier()
    {
        if (SelectedSupplier == null)
            return;

        ClearStatus();
        var formViewModel = new SupplierFormViewModel(_catalogService, SelectedSupplier);
        if (_dialogService.ShowSupplierForm(formViewModel))
        {
            LoadData();
            SetSuccessStatus("Proveedor actualizado correctamente.");
        }
    }

    /// <summary>
    /// Requests confirmation and deletes the selected supplier when permitted by business rules.
    /// </summary>
    [RelayCommand(CanExecute = nameof(HasSelectedSupplier))]
    public void DeleteSupplier()
    {
        if (SelectedSupplier == null)
            return;

        ClearStatus();
        var supplier = SelectedSupplier;
        if (!_dialogService.Confirm($"Se eliminará \"{supplier.Name}\" ({supplier.Code}) del directorio de proveedores.", "¿Eliminar proveedor?"))
            return;

        try
        {
            _catalogService.DeleteSupplier(supplier.Id);
            SelectedSupplier = null;
            LoadData();
            SetSuccessStatus("Proveedor eliminado correctamente.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    /// <summary>
    /// Opens the modal form to edit the supplier represented by the clicked table row.
    /// </summary>
    [RelayCommand]
    public void EditSupplierByItem(Supplier? item)
    {
        if (item == null)
            return;

        SelectedSupplier = item;
        EditSupplier();
    }

    /// <summary>
    /// Requests confirmation and deletes the supplier represented by the clicked table row.
    /// </summary>
    [RelayCommand]
    public void DeleteSupplierByItem(Supplier? item)
    {
        if (item == null)
            return;

        SelectedSupplier = item;
        DeleteSupplier();
    }

    /// <summary>
    /// Gets a value indicating whether the current search yielded no suppliers.
    /// </summary>
    public bool HasNoSuppliers => Suppliers.Count == 0;

    /// <summary>
    /// Updates the filtered list whenever the search text changes.
    /// </summary>
    partial void OnSearchTextChanged(string value) => ApplyFilter();

    /// <summary>
    /// Determines whether edit and delete actions are enabled.
    /// </summary>
    private bool HasSelectedSupplier() => SelectedSupplier != null;

    /// <summary>
    /// Filters the cached supplier list by code, business name, contact, or main category (case-insensitive).
    /// </summary>
    private void ApplyFilter()
    {
        var term = SearchText.Trim();
        var filtered = string.IsNullOrEmpty(term)
            ? _allSuppliers
            : _allSuppliers.Where(supplier =>
                supplier.Code.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                supplier.Name.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                supplier.Contact.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                supplier.MainCategory.Contains(term, StringComparison.OrdinalIgnoreCase));

        Suppliers.Clear();
        foreach (var supplier in filtered)
        {
            Suppliers.Add(supplier);
        }

        OnPropertyChanged(nameof(HasNoSuppliers));
    }

    /// <summary>
    /// Clears the visible status banner.
    /// </summary>
    private void ClearStatus()
    {
        StatusMessage = string.Empty;
        IsErrorMessage = false;
    }

    /// <summary>
    /// Sets a success status banner message.
    /// </summary>
    private void SetSuccessStatus(string message)
    {
        IsErrorMessage = false;
        StatusMessage = message;
    }

    /// <summary>
    /// Sets an error status banner message.
    /// </summary>
    private void SetErrorStatus(string message)
    {
        IsErrorMessage = true;
        StatusMessage = message;
    }
}
