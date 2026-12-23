using System.Windows;
using System.Windows.Input;
using TiendaBodegas.UI.ViewModels;

namespace TiendaBodegas.UI.Views;

/// <summary>
/// Modal dialog for recording and reconciling an employee shift cash closure.
/// </summary>
public partial class CashClosureWindow : Window
{
    public CashClosureWindow(CashClosureFormViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        viewModel.RequestClose += OnRequestClose;
        Loaded += (_, _) => CountedCashTextBox.Focus();
    }

    private void OnRequestClose(bool saved)
    {
        if (DataContext is CashClosureFormViewModel vm)
            vm.RequestClose -= OnRequestClose;

        DialogResult = saved;
        Close();
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
            DragMove();
    }
}
