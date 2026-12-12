using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace TiendaBodegas.UI.Views;

/// <summary>
/// Read-only view displaying stock movement KPIs, filters, and paginated operation rows.
/// </summary>
public partial class MovementsView : UserControl
{
    /// <summary>
    /// Initializes a new instance of <see cref="MovementsView"/>.
    /// </summary>
    public MovementsView()
    {
        InitializeComponent();
    }

    private void OnDropdownMenuButtonClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button button)
            OpenHeaderMenu(button);
    }

    private void OnDropdownMenuButtonPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is Button button && e.Key == Key.Down)
        {
            OpenHeaderMenu(button);
            e.Handled = true;
        }
    }

    private void OpenHeaderMenu(Button button)
    {
        if (button.ContextMenu == null)
            return;

        if (button.ContextMenu.IsOpen)
        {
            button.ContextMenu.IsOpen = false;
            return;
        }

        button.ContextMenu.PlacementTarget = button;
        button.ContextMenu.Placement = PlacementMode.Bottom;
        button.ContextMenu.VerticalOffset = 4;
        button.ContextMenu.DataContext = DataContext;
        button.ContextMenu.IsOpen = true;
    }

    private void OnDropdownMenuOpened(object sender, RoutedEventArgs e)
    {
        if (sender is ContextMenu menu)
            menu.DataContext = DataContext;
    }

    private void OnDropdownMenuClosed(object sender, RoutedEventArgs e)
    {
        if (sender is ContextMenu menu && menu.PlacementTarget is Button button)
            button.Tag = null;
    }

    private void OnRowMenuButtonClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button button)
            OpenRowMenu(button);
    }

    private void OnRowMenuButtonPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is Button button && e.Key == Key.Down)
        {
            OpenRowMenu(button);
            e.Handled = true;
        }
    }

    private void OpenRowMenu(Button button)
    {
        if (button.ContextMenu == null)
            return;

        if (button.ContextMenu.IsOpen)
        {
            button.ContextMenu.IsOpen = false;
            return;
        }

        button.ContextMenu.PlacementTarget = button;
        button.ContextMenu.Placement = PlacementMode.Bottom;
        button.ContextMenu.VerticalOffset = 4;
        // Pass the ViewModel via Tag while preserving the row DTO as DataContext for CommandParameter bindings.
        button.ContextMenu.Tag = DataContext;
        button.ContextMenu.DataContext = button.DataContext;
        button.ContextMenu.IsOpen = true;
    }
}
