using System.Windows;
using System.Windows.Input;
using TiendaBodegas.UI.ViewModels;

namespace TiendaBodegas.UI.Views;

/// <summary>
/// Modal dialog for applying quick +/- stock adjustments directly from an inventory row.
/// </summary>
public partial class StockAdjustmentWindow : Window
{
    /// <summary>
    /// Initializes a new instance of <see cref="StockAdjustmentWindow"/> bound to the supplied ViewModel.
    /// </summary>
    public StockAdjustmentWindow(StockAdjustmentFormViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        viewModel.RequestClose += result =>
        {
            DialogResult = result;
            Close();
        };
        Loaded += (_, _) =>
        {
            QuantityTextBox.Focus();
            QuantityTextBox.SelectAll();
        };
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
            DragMove();
    }
}
