using System.Windows;
using System.Windows.Input;
using TiendaBodegas.UI.ViewModels;

namespace TiendaBodegas.UI.Views;

/// <summary>
/// Modal dialog window for registering inventory movements.
/// </summary>
public partial class MovementFormWindow : Window
{
    /// <summary>
    /// Initializes a new instance of <see cref="MovementFormWindow"/> bound to the supplied ViewModel.
    /// </summary>
    public MovementFormWindow(MovementFormViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        viewModel.RequestClose += OnRequestClose;
    }

    private void OnRequestClose(bool result)
    {
        if (DataContext is MovementFormViewModel vm)
            vm.RequestClose -= OnRequestClose;

        DialogResult = result;
        Close();
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
            DragMove();
    }
}
