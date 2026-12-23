using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Entities;
using TiendaBodegas.UI.Services;

namespace TiendaBodegas.UI.ViewModels;

/// <summary>
/// Root navigation ViewModel coordinating section switching, location context, quick theme toggles,
/// sidebar badge counts, and non-intrusive toast notifications.
/// </summary>
public partial class MainViewModel : ObservableObject
{
    private readonly DashboardViewModel _dashboardViewModel;
    private readonly InventoryViewModel _inventoryViewModel;
    private readonly SuppliersViewModel _suppliersViewModel;
    private readonly MovementsViewModel _movementsViewModel;
    private readonly DispatchesViewModel? _dispatchesViewModel;
    private readonly StoreCreditsViewModel? _storeCreditsViewModel;
    private readonly AuditViewModel? _auditViewModel;
    private readonly ReportsViewModel _reportsViewModel;
    private readonly SettingsViewModel _settingsViewModel;
    private readonly IAuthService? _authService;
    private readonly ISettingsService? _settingsService;
    private readonly IToastService? _toastService;
    private readonly IDispatchService? _dispatchService;
    private readonly IStoreCreditService? _storeCreditService;
    private readonly ObservableCollection<ToastItem> _fallbackToasts = new();

    [ObservableProperty]
    private object _currentViewModel;

    [ObservableProperty]
    private string _currentSectionTitle = "Inventario";

    [ObservableProperty]
    private NavigationSection _activeSection = NavigationSection.Inventory;

    [ObservableProperty]
    private int _inventoryCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPendingDispatches))]
    private int _pendingDispatchesCount;

    /// <summary>Gets whether there are pending shipments awaiting owner approval.</summary>
    public bool HasPendingDispatches => PendingDispatchesCount > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOpenStoreCredits))]
    private int _openStoreCreditsCount;

    /// <summary>Gets whether there are open internal store credit accounts with pending balances.</summary>
    public bool HasOpenStoreCredits => OpenStoreCreditsCount > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDistinctUserRole))]
    [NotifyPropertyChangedFor(nameof(UserHeaderTooltip))]
    private string _currentUserName = "Admin";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDistinctUserRole))]
    [NotifyPropertyChangedFor(nameof(UserHeaderTooltip))]
    private string _currentUserRole = "Usuario";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCurrentUserGuid))]
    private string _currentUserShortGuid = string.Empty;

    [ObservableProperty]
    private string _currentUserFullGuid = string.Empty;

    /// <summary>Gets whether the signed-in user has an assigned audit GUID badge to display.</summary>
    public bool HasCurrentUserGuid => !string.IsNullOrWhiteSpace(CurrentUserShortGuid);

    [ObservableProperty]
    private string _currentBusinessName = "Almacén Central";

    [ObservableProperty]
    private string _currentCurrencyCode = "USD";

    [ObservableProperty]
    private bool _canAccessSuppliers = true;

    [ObservableProperty]
    private bool _canAccessReports = true;

    [ObservableProperty]
    private bool _canAccessAudit = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UserHeaderTooltip))]
    private bool _canAccessSettings = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ThemeToggleText))]
    [NotifyPropertyChangedFor(nameof(ThemeToggleTooltip))]
    private bool _isDarkTheme;

    /// <summary>Gets the caption for the quick light/dark theme toggle button.</summary>
    public string ThemeToggleText => IsDarkTheme ? "Modo claro" : "Modo oscuro";

    /// <summary>Gets the tooltip and accessible label for the compact theme icon button.</summary>
    public string ThemeToggleTooltip => IsDarkTheme ? "Cambiar a modo claro" : "Cambiar a modo oscuro";

    /// <summary>Gets whether the user's role label differs from their display name to avoid showing duplicate text.</summary>
    public bool HasDistinctUserRole =>
        !string.Equals(CurrentUserName?.Trim(), CurrentUserRole?.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>Gets the accessible tooltip for the top-bar user identity control.</summary>
    public string UserHeaderTooltip => CanAccessSettings
        ? (HasDistinctUserRole
            ? $"{CurrentUserName} ({CurrentUserRole}) · Abrir ajustes"
            : $"{CurrentUserName} · Abrir ajustes")
        : (HasDistinctUserRole
            ? $"{CurrentUserName} ({CurrentUserRole})"
            : CurrentUserName);

    /// <summary>Gets a concise description of the currently active workspace section.</summary>
    public string CurrentSectionDescription => ActiveSection switch
    {
        NavigationSection.Dashboard => "Resumen general y alertas de reposición",
        NavigationSection.Inventory => "Catálogo de productos y existencias",
        NavigationSection.Suppliers => "Directorio comercial de proveedores",
        NavigationSection.Sales => "Historial de entradas, salidas y tickets",
        NavigationSection.Dispatches => "Rectificación, aprobación, tickets y devoluciones de envíos",
        NavigationSection.StoreCredits => "Cartera de crédito propio, saldos pendientes y abonos",
        NavigationSection.Audit => "Auditoría separada por GUID de empleado y exportación JSON",
        NavigationSection.Reports => "Exportación de reportes y auditoría",
        NavigationSection.Settings => "Preferencias, respaldos y empleados",
        _ => string.Empty
    };

    /// <summary>Gets the active floating toast notifications displayed in the bottom-right corner.</summary>
    public ObservableCollection<ToastItem> Toasts => _toastService?.Toasts ?? _fallbackToasts;

    /// <summary>
    /// Raised when the user requests to sign out; the host closes the shell and shows the sign-in window.
    /// </summary>
    public event Action? LogoutRequested;

    /// <summary>Gets whether the Dashboard section is currently active.</summary>
    public bool IsDashboardActive => ActiveSection == NavigationSection.Dashboard;

    /// <summary>Gets whether the Inventory section is currently active.</summary>
    public bool IsInventoryActive => ActiveSection == NavigationSection.Inventory;

    /// <summary>Gets whether the Suppliers section is currently active.</summary>
    public bool IsSuppliersActive => ActiveSection == NavigationSection.Suppliers;

    /// <summary>Gets whether the Sales/Movements section is currently active.</summary>
    public bool IsSalesActive => ActiveSection == NavigationSection.Sales;

    /// <summary>Gets whether the Dispatches section is currently active.</summary>
    public bool IsDispatchesActive => ActiveSection == NavigationSection.Dispatches;

    /// <summary>Gets whether the Store Credits section is currently active.</summary>
    public bool IsStoreCreditsActive => ActiveSection == NavigationSection.StoreCredits;

    /// <summary>Gets whether the Audit section is currently active.</summary>
    public bool IsAuditActive => ActiveSection == NavigationSection.Audit;

    /// <summary>Gets whether the Reports section is currently active.</summary>
    public bool IsReportsActive => ActiveSection == NavigationSection.Reports;

    /// <summary>Gets whether the Settings section is currently active.</summary>
    public bool IsSettingsActive => ActiveSection == NavigationSection.Settings;

    /// <summary>
    /// Initializes a new instance of <see cref="MainViewModel"/> with the unified Inventory section active by default.
    /// </summary>
    public MainViewModel(
        DashboardViewModel dashboardViewModel,
        InventoryViewModel inventoryViewModel,
        SuppliersViewModel suppliersViewModel,
        MovementsViewModel movementsViewModel,
        ReportsViewModel reportsViewModel,
        SettingsViewModel settingsViewModel,
        IDatabaseBackupService? backupService = null,
        IAuthService? authService = null,
        ISettingsService? settingsService = null,
        IToastService? toastService = null,
        DispatchesViewModel? dispatchesViewModel = null,
        IDispatchService? dispatchService = null,
        AuditViewModel? auditViewModel = null,
        StoreCreditsViewModel? storeCreditsViewModel = null,
        IStoreCreditService? storeCreditService = null)
    {
        _authService = authService;
        _settingsService = settingsService;
        _toastService = toastService;
        _dispatchService = dispatchService;
        _storeCreditService = storeCreditService;
        _dashboardViewModel = dashboardViewModel;
        _inventoryViewModel = inventoryViewModel;
        _suppliersViewModel = suppliersViewModel;
        _movementsViewModel = movementsViewModel;
        _dispatchesViewModel = dispatchesViewModel;
        _storeCreditsViewModel = storeCreditsViewModel;
        _auditViewModel = auditViewModel;
        _reportsViewModel = reportsViewModel;
        _settingsViewModel = settingsViewModel;

        _currentViewModel = _inventoryViewModel;
        _inventoryCount = _inventoryViewModel.TotalProductsCount;
        _inventoryViewModel.TotalProductCountChanged += count => InventoryCount = count;
        _inventoryViewModel.DispatchCreated += () =>
        {
            RefreshPendingDispatchesCount();
            RefreshOpenStoreCreditsCount();
        };
        _dashboardViewModel.NavigateToInventoryRequested += ShowInventory;
        _dashboardViewModel.NavigateToCriticalAlertsRequested += ShowInventoryLowStock;
        _dashboardViewModel.NavigateToStoreCreditsRequested += ShowStoreCredits;
        _dashboardViewModel.NavigateToSalesRequested += ShowSales;

        if (_dispatchesViewModel != null)
        {
            _dispatchesViewModel.DispatchesChanged += () =>
            {
                RefreshPendingDispatchesCount();
                RefreshOpenStoreCreditsCount();
            };
        }

        if (_storeCreditsViewModel != null)
        {
            _storeCreditsViewModel.CreditsChanged += () =>
            {
                RefreshOpenStoreCreditsCount();
                _inventoryViewModel.LoadData();
                _movementsViewModel.LoadData();
                _dashboardViewModel.LoadData();
            };
        }

        _movementsViewModel.MovementRecorded += () =>
        {
            RefreshOpenStoreCreditsCount();
            if (ActiveSection == NavigationSection.Dashboard)
                _dashboardViewModel.LoadData();
        };

        if (backupService != null)
            backupService.DatabaseRestored += OnDatabaseRestored;

        if (_settingsService != null)
        {
            SyncFromSettings(_settingsService.GetSettings());
            _settingsService.SettingsChanged += SyncFromSettings;
        }

        RefreshPendingDispatchesCount();
        RefreshOpenStoreCreditsCount();
        ObserveStatusNotifications();
    }

    /// <summary>
    /// Applies the signed-in user's identity and role permissions to the sidebar and opens the Inventory section.
    /// </summary>
    public void StartSession()
    {
        var user = _authService?.CurrentUser;
        if (user != null)
        {
            CurrentUserName = user.DisplayName;
            CurrentUserRole = RolePermissions.GetDisplayLabel(user);
            CurrentUserShortGuid = user.ShortGuid;
            CurrentUserFullGuid = user.UserGuid.ToString("D");
        }
        else if (_authService != null && _authService.HasAnyUser())
        {
            CurrentUserName = string.Empty;
            CurrentUserRole = string.Empty;
            CurrentUserShortGuid = string.Empty;
            CurrentUserFullGuid = string.Empty;
        }

        CanAccessSuppliers = RolePermissions.IsAuthorized(_authService, RolePermissions.CanAccessSuppliers);
        CanAccessAudit = RolePermissions.IsAuthorized(_authService, RolePermissions.CanViewEmployeeAudits);
        CanAccessReports = RolePermissions.IsAuthorized(_authService, RolePermissions.CanViewReports);
        CanAccessSettings = RolePermissions.IsAuthorized(_authService, RolePermissions.CanManageSettings);

        if (_settingsService != null)
            SyncFromSettings(_settingsService.GetSettings());

        _toastService?.Clear();
        ResetAllViewModelsSessionState();
        RefreshPendingDispatchesCount();
        RefreshOpenStoreCreditsCount();
        ShowInventory();
    }

    /// <summary>
    /// Clears all section ViewModels, clears active session identity, and requests sign-out.
    /// </summary>
    [RelayCommand]
    public void Logout()
    {
        ResetAllViewModelsSessionState();
        _toastService?.Clear();
        CurrentUserName = string.Empty;
        CurrentUserRole = string.Empty;
        CurrentUserShortGuid = string.Empty;
        CurrentUserFullGuid = string.Empty;
        LogoutRequested?.Invoke();
    }

    private void ResetAllViewModelsSessionState()
    {
        _settingsViewModel.ResetSessionState();
        _dashboardViewModel.ResetSessionState();
        _inventoryViewModel.ResetSessionState();
        _suppliersViewModel.ResetSessionState();
        _movementsViewModel.ResetSessionState();
        _dispatchesViewModel?.ResetSessionState();
        _storeCreditsViewModel?.ResetSessionState();
        _auditViewModel?.ResetSessionState();
        _reportsViewModel.ResetSessionState();
    }

    /// <summary>
    /// Dismisses a floating toast notification immediately.
    /// </summary>
    [RelayCommand]
    public void DismissToast(ToastItem? toast) => _toastService?.Dismiss(toast);

    /// <summary>
    /// Toggles immediately between light and dark themes and persists the preference.
    /// </summary>
    [RelayCommand]
    public void ToggleTheme()
    {
        if (_settingsService == null)
            return;

        var current = _settingsService.GetSettings();
        var nextMode = ThemeService.ResolveIsDark(current.ThemeMode) ? ThemeModes.Light : ThemeModes.Dark;
        _settingsService.UpdateThemeMode(nextMode);
        _toastService?.Show(IsDarkTheme ? "Modo oscuro activado." : "Modo claro activado.", ToastKind.Info, "Apariencia");
    }

    private void SyncFromSettings(AppSettings settings)
    {
        var previousCurrency = CurrentCurrencyCode;
        IsDarkTheme = ThemeService.ResolveIsDark(settings.ThemeMode);
        CurrentBusinessName = string.IsNullOrWhiteSpace(settings.BusinessName) ? "Almacén Central" : settings.BusinessName;
        CurrentCurrencyCode = string.IsNullOrWhiteSpace(settings.CurrencyCode) ? "USD" : settings.CurrencyCode;

        if (!string.Equals(previousCurrency, CurrentCurrencyCode, StringComparison.OrdinalIgnoreCase)
            && ActiveSection == NavigationSection.Dashboard)
        {
            _dashboardViewModel.LoadData();
        }
    }

    partial void OnActiveSectionChanged(NavigationSection value)
    {
        OnPropertyChanged(nameof(IsDashboardActive));
        OnPropertyChanged(nameof(IsInventoryActive));
        OnPropertyChanged(nameof(IsSuppliersActive));
        OnPropertyChanged(nameof(IsSalesActive));
        OnPropertyChanged(nameof(IsDispatchesActive));
        OnPropertyChanged(nameof(IsStoreCreditsActive));
        OnPropertyChanged(nameof(IsAuditActive));
        OnPropertyChanged(nameof(IsReportsActive));
        OnPropertyChanged(nameof(IsSettingsActive));
        OnPropertyChanged(nameof(CurrentSectionDescription));
    }

    /// <summary>
    /// Navigates to the Dashboard section and refreshes its stock distribution and alert widgets.
    /// </summary>
    [RelayCommand]
    public void ShowDashboard()
    {
        _dashboardViewModel.LoadData();
        ActiveSection = NavigationSection.Dashboard;
        CurrentViewModel = _dashboardViewModel;
        CurrentSectionTitle = "Dashboard";
    }

    /// <summary>
    /// Navigates to the unified Inventory section and refreshes its data and badge counter.
    /// </summary>
    [RelayCommand]
    public void ShowInventory()
    {
        _inventoryViewModel.LoadData();
        InventoryCount = _inventoryViewModel.TotalProductsCount;
        ActiveSection = NavigationSection.Inventory;
        CurrentViewModel = _inventoryViewModel;
        CurrentSectionTitle = "Inventario";
    }

    /// <summary>
    /// Navigates to the unified Inventory section filtered to critical low-stock and out-of-stock products.
    /// </summary>
    [RelayCommand]
    public void ShowInventoryLowStock()
    {
        _inventoryViewModel.LoadData();
        _inventoryViewModel.FilterLowStock();
        InventoryCount = _inventoryViewModel.TotalProductsCount;
        ActiveSection = NavigationSection.Inventory;
        CurrentViewModel = _inventoryViewModel;
        CurrentSectionTitle = "Inventario";
    }

    /// <summary>
    /// Navigates to the Suppliers directory section and refreshes its data.
    /// </summary>
    [RelayCommand]
    public void ShowSuppliers()
    {
        if (!CanAccessSuppliers)
            return;

        _suppliersViewModel.LoadData();
        ActiveSection = NavigationSection.Suppliers;
        CurrentViewModel = _suppliersViewModel;
        CurrentSectionTitle = "Proveedores";
    }

    /// <summary>
    /// Navigates to the Sales and Movements section and refreshes its data.
    /// </summary>
    [RelayCommand]
    public void ShowSales()
    {
        _movementsViewModel.LoadData();
        ActiveSection = NavigationSection.Sales;
        CurrentViewModel = _movementsViewModel;
        CurrentSectionTitle = "Ventas";
    }

    /// <summary>
    /// Navigates to the Dispatches rectification section and refreshes shipment data.
    /// </summary>
    [RelayCommand]
    public void ShowDispatches()
    {
        if (_dispatchesViewModel == null)
            return;

        _dispatchesViewModel.LoadData();
        RefreshPendingDispatchesCount();
        ActiveSection = NavigationSection.Dispatches;
        CurrentViewModel = _dispatchesViewModel;
        CurrentSectionTitle = "Envíos";
    }

    /// <summary>
    /// Navigates to the internal Store Credits (Cartera) section and refreshes open balances and installments.
    /// </summary>
    [RelayCommand]
    public void ShowStoreCredits()
    {
        if (_storeCreditsViewModel == null)
            return;

        _storeCreditsViewModel.LoadData();
        RefreshOpenStoreCreditsCount();
        ActiveSection = NavigationSection.StoreCredits;
        CurrentViewModel = _storeCreditsViewModel;
        CurrentSectionTitle = "Cartera";
    }

    /// <summary>
    /// Navigates to the dedicated admin-only per-employee Audit section and refreshes summaries and events.
    /// </summary>
    [RelayCommand]
    public void ShowAudit()
    {
        if (!CanAccessAudit || _auditViewModel == null)
            return;

        _auditViewModel.LoadData();
        ActiveSection = NavigationSection.Audit;
        CurrentViewModel = _auditViewModel;
        CurrentSectionTitle = "Auditoría";
    }

    /// <summary>
    /// Navigates to the Reports section and resets stale banners.
    /// </summary>
    [RelayCommand]
    public void ShowReports()
    {
        if (!CanAccessReports)
            return;

        _reportsViewModel.LoadData();
        ActiveSection = NavigationSection.Reports;
        CurrentViewModel = _reportsViewModel;
        CurrentSectionTitle = "Reportes";
    }

    /// <summary>
    /// Navigates to the System Settings section and reloads persisted preferences.
    /// </summary>
    [RelayCommand]
    public void ShowSettings()
    {
        if (!CanAccessSettings)
            return;

        _settingsViewModel.LoadData();
        ActiveSection = NavigationSection.Settings;
        CurrentViewModel = _settingsViewModel;
        CurrentSectionTitle = "Ajustes";
    }

    private void OnDatabaseRestored()
    {
        _settingsViewModel.CancelPendingOperations();

        if (_authService != null)
        {
            var sessionValid = _authService.RevalidateCurrentSession();
            if (!sessionValid || (_authService.HasAnyUser() && _authService.CurrentUser == null))
            {
                _toastService?.Show(
                    "La base de datos restaurada requiere iniciar sesión nuevamente para sincronizar tu usuario.",
                    ToastKind.Info,
                    "Sesión");
                LogoutRequested?.Invoke();
                return;
            }

            if (_authService.CurrentUser is { } refreshedUser)
            {
                CurrentUserName = refreshedUser.DisplayName;
                CurrentUserRole = RolePermissions.GetLabel(refreshedUser.Role);
                CurrentUserShortGuid = refreshedUser.ShortGuid;
                CurrentUserFullGuid = refreshedUser.UserGuid.ToString("D");
                CanAccessSuppliers = RolePermissions.IsAuthorized(_authService, RolePermissions.CanAccessSuppliers);
                CanAccessAudit = RolePermissions.IsAuthorized(_authService, RolePermissions.CanViewEmployeeAudits);
                CanAccessReports = RolePermissions.IsAuthorized(_authService, RolePermissions.CanViewReports);
                CanAccessSettings = RolePermissions.IsAuthorized(_authService, RolePermissions.CanManageSettings);
            }
        }

        if (_settingsService != null)
            SyncFromSettings(_settingsService.GetSettings());

        _settingsViewModel.LoadData();
        _inventoryViewModel.LoadData();
        _suppliersViewModel.LoadData();
        _movementsViewModel.LoadData();
        _dashboardViewModel.LoadData();
        _reportsViewModel.LoadData();
        _dispatchesViewModel?.LoadData();
        _storeCreditsViewModel?.LoadData();
        _auditViewModel?.LoadData();
        InventoryCount = _inventoryViewModel.TotalProductsCount;
        RefreshPendingDispatchesCount();
        RefreshOpenStoreCreditsCount();
    }

    private void RefreshOpenStoreCreditsCount()
    {
        if (_storeCreditService != null)
            OpenStoreCreditsCount = _storeCreditService.GetOpenCount();
        else if (_storeCreditsViewModel != null)
            OpenStoreCreditsCount = _storeCreditsViewModel.OpenAccountsCount;
    }

    private void RefreshPendingDispatchesCount()
    {
        if (_dispatchService != null)
            PendingDispatchesCount = _dispatchService.GetPendingCount();
        else if (_dispatchesViewModel != null)
            PendingDispatchesCount = _dispatchesViewModel.PendingCount;
    }

    private void ObserveStatusNotifications()
    {
        if (_toastService == null)
            return;

        SubscribeStatus(_inventoryViewModel, () => _inventoryViewModel.StatusMessage, () => _inventoryViewModel.IsErrorMessage, "Inventario");
        SubscribeStatus(_suppliersViewModel, () => _suppliersViewModel.StatusMessage, () => _suppliersViewModel.IsErrorMessage, "Proveedores");
        SubscribeStatus(_movementsViewModel, () => _movementsViewModel.StatusMessage, () => _movementsViewModel.IsErrorMessage, "Ventas");
        if (_dispatchesViewModel != null)
            SubscribeStatus(_dispatchesViewModel, () => _dispatchesViewModel.StatusMessage, () => _dispatchesViewModel.IsErrorMessage, "Envíos");
        if (_storeCreditsViewModel != null)
            SubscribeStatus(_storeCreditsViewModel, () => _storeCreditsViewModel.StatusMessage, () => _storeCreditsViewModel.IsErrorMessage, "Cartera");
        if (_auditViewModel != null)
            SubscribeStatus(_auditViewModel, () => _auditViewModel.StatusMessage, () => _auditViewModel.IsErrorMessage, "Auditoría");
        SubscribeStatus(_reportsViewModel, () => _reportsViewModel.StatusMessage, () => _reportsViewModel.IsErrorMessage, "Reportes");
        SubscribeStatus(_settingsViewModel, () => _settingsViewModel.StatusMessage, () => _settingsViewModel.IsErrorMessage, "Ajustes");

        if (_settingsViewModel.Users != null)
        {
            var users = _settingsViewModel.Users;
            SubscribeStatus(users, () => users.StatusMessage, () => users.IsErrorMessage, "Empleados");
        }
    }

    private void SubscribeStatus(INotifyPropertyChanged source, Func<string> getMessage, Func<bool> getIsError, string sectionTitle)
    {
        source.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != "StatusMessage")
                return;

            var message = getMessage();
            if (string.IsNullOrWhiteSpace(message))
                return;

            var kind = getIsError() ? ToastKind.Error : ToastKind.Success;
            _toastService?.Show(message, kind, sectionTitle);
        };
    }
}
