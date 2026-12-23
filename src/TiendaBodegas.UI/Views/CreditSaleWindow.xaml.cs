using System.Windows;
using System.Windows.Input;
using TiendaBodegas.UI.ViewModels;

namespace TiendaBodegas.UI.Views;

/// <summary>
/// Compact commercial modal window for catalog-backed store credit sales governed by owner-authorized credit lines.
/// </summary>
public partial class CreditSaleWindow : Window
{
    private readonly CreditSaleFormViewModel _viewModel;

    public CreditSaleWindow(CreditSaleFormViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        _viewModel.RequestClose += OnRequestClose;
        _viewModel.RequestProductSearchFocus += OnRequestProductSearchFocus;
        Closed += OnClosed;
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _viewModel.RequestClose -= OnRequestClose;
        _viewModel.RequestProductSearchFocus -= OnRequestProductSearchFocus;
    }

    private void OnRequestClose(bool confirmed)
    {
        DialogResult = confirmed;
        Close();
    }

    private void OnRequestProductSearchFocus()
    {
        ProductSearchTextBox.Focus();
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
            DragMove();
    }

    private void DocumentTextBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            _viewModel.LookupCustomerCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void ProductSearchTextBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            _viewModel.SubmitProductSearchCommand.Execute(null);
            e.Handled = true;
        }
    }
}
