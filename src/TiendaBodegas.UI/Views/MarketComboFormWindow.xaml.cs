using System.Windows;
using TiendaBodegas.UI.ViewModels;

namespace TiendaBodegas.UI.Views;

/// <summary>
/// Modal dialog window for creating an independent market combo product and previewing exact component stock deductions.
/// </summary>
public partial class MarketComboFormWindow : Window
{
    /// <summary>
    /// Initializes a new instance of <see cref="MarketComboFormWindow"/> bound to the supplied ViewModel.
    /// </summary>
    public MarketComboFormWindow(MarketComboFormViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        viewModel.RequestClose += result =>
        {
            DialogResult = result;
            Close();
        };
    }
}
