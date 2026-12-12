using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using TiendaBodegas.UI.ViewModels;

namespace TiendaBodegas.UI.Views;

/// <summary>
/// Unified Inventory view presenting KPI cards, grouped search/filter/action toolbar, sortable paginated grid, and row actions.
/// </summary>
public partial class InventoryView : UserControl
{
    /// <summary>
    /// Initializes a new instance of <see cref="InventoryView"/> and hooks viewport resize events.
    /// </summary>
    public InventoryView()
        : this(null)
    {
    }

    /// <summary>
    /// Initializes a new instance of <see cref="InventoryView"/> with optional pre-merged host resources.
    /// </summary>
    public InventoryView(ResourceDictionary? hostResources)
    {
        if (hostResources != null)
            Resources.MergedDictionaries.Add(hostResources);

        InitializeComponent();
        Loaded += OnLoaded;
        DataContextChanged += OnDataContextChanged;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
        => SyncViewportPageSize();

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        => SyncViewportPageSize();

    private void OnProductsDataGridSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.HeightChanged)
            SyncViewportPageSize();
    }

    private void SyncViewportPageSize()
    {
        if (DataContext is InventoryViewModel viewModel && ProductsDataGrid.ActualHeight > 0)
        {
            viewModel.UpdatePageSizeForViewportHeight(ProductsDataGrid.ActualHeight);
        }
    }

    private void OnDropdownMenuButtonClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button button)
            OpenDropdownMenu(button);
    }

    private void OnDropdownMenuButtonPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is Button button && e.Key == Key.Down)
        {
            OpenDropdownMenu(button);
            e.Handled = true;
        }
    }

    private void OpenDropdownMenu(Button button)
    {
        if (button.ContextMenu == null)
            return;

        if (button.ContextMenu.IsOpen)
        {
            button.ContextMenu.IsOpen = false;
            return;
        }

        button.Tag = "Open";
        button.ContextMenu.PlacementTarget = button;
        button.ContextMenu.Placement = PlacementMode.Bottom;
        button.ContextMenu.VerticalOffset = 4;
        button.ContextMenu.DataContext = DataContext;
        button.ContextMenu.IsOpen = true;
    }

    private void OnDropdownMenuOpened(object sender, RoutedEventArgs e)
    {
        if (sender is ContextMenu menu)
        {
            menu.DataContext = DataContext;
            if (menu.PlacementTarget is Button button)
                button.Tag = "Open";
        }
    }

    private void OnDropdownMenuClosed(object sender, RoutedEventArgs e)
    {
        if (sender is ContextMenu menu && menu.PlacementTarget is Button button)
            button.Tag = null;
    }

    private void OnFiltersPopupOpened(object? sender, EventArgs e)
    {
        CategoryFilterCombo?.Focus();
    }

    private void OnFiltersPopupPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            FiltersToggleButton.IsChecked = false;
            FiltersToggleButton.Focus();
            e.Handled = true;
        }
    }

    private void OnCloseFiltersPopupClick(object sender, RoutedEventArgs e)
    {
        FiltersToggleButton.IsChecked = false;
        FiltersToggleButton.Focus();
    }

    private void OnClearSearchClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is InventoryViewModel viewModel)
            viewModel.SearchText = string.Empty;

        SearchInputTextBox?.Focus();
    }
}
