using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using TiendaBodegas.UI.Behaviors;
using TiendaBodegas.UI.ViewModels;

namespace TiendaBodegas.UI.Views;

/// <summary>
/// Modal dialog window for creating a standalone manual store credit account with entrance,
/// plan-change, validation-shake, and exit animations.
/// </summary>
public partial class ManualStoreCreditWindow : Window
{
    private readonly ManualStoreCreditFormViewModel _viewModel;
    private bool _isClosing;

    public ManualStoreCreditWindow(ManualStoreCreditFormViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;

        _viewModel.RequestClose += OnRequestClose;
        _viewModel.ValidationFailed += OnValidationFailed;
        _viewModel.PlanChanged += OnPlanChanged;
        Loaded += OnLoaded;
    }

    protected override void OnClosed(EventArgs e)
    {
        Loaded -= OnLoaded;
        _viewModel.RequestClose -= OnRequestClose;
        _viewModel.ValidationFailed -= OnValidationFailed;
        _viewModel.PlanChanged -= OnPlanChanged;
        DataContext = null;
        base.OnClosed(e);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        AnimationHelper.PlayScanResultReveal(ModalCard, durationMs: 220);
        AnimationHelper.PlayStaggeredEntrance(CustomerSectionCard, delayMs: 40, offsetX: 0, offsetY: 10, durationMs: 220);
        AnimationHelper.PlayStaggeredEntrance(TermsSectionCard, delayMs: 95, offsetX: 0, offsetY: 12, durationMs: 230);
        CustomerNameTextBox.Focus();
    }

    private void OnRequestClose(bool result)
    {
        if (_isClosing)
            return;

        _isClosing = true;
        AnimationHelper.PlayExitTransition(ModalCard, () =>
        {
            try
            {
                DialogResult = result;
            }
            catch (InvalidOperationException)
            {
                Close();
            }
        }, durationMs: 125);
    }

    private void OnValidationFailed()
    {
        if (_viewModel.HasGeneralError)
            AnimationHelper.PlayBannerReveal(ErrorBanner, durationMs: 170);

        AnimationHelper.PlayErrorShake(ModalCard, durationMs: 220);
    }

    private void OnPlanChanged()
    {
        AnimationHelper.PlayPulse(InstallmentPreviewCard, fromScale: 0.985, durationMs: 130);
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
            DragMove();
    }

    private void ProductSummaryTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Down)
        {
            if (!_viewModel.IsProductDropdownOpen)
                _viewModel.ToggleProductDropdown();
            else
                _viewModel.MoveProductSuggestionSelection(+1);

            e.Handled = true;
            return;
        }

        if (!_viewModel.IsProductDropdownOpen)
            return;

        if (e.Key == Key.Up)
        {
            _viewModel.MoveProductSuggestionSelection(-1);
            e.Handled = true;
        }
        else if (e.Key is Key.Enter or Key.Tab && _viewModel.SelectedProductSuggestion != null)
        {
            _viewModel.SelectProductSuggestion(_viewModel.SelectedProductSuggestion);
            ProductSummaryTextBox.CaretIndex = ProductSummaryTextBox.Text.Length;
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            _viewModel.IsProductDropdownOpen = false;
            e.Handled = true;
        }
    }

    private void ProductDropdownToggleButton_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // Prevent StaysOpen=False popup from closing on mouse down and immediately re-opening on Click.
        if (_viewModel.IsProductDropdownOpen)
        {
            _viewModel.IsProductDropdownOpen = false;
            e.Handled = true;
        }
    }

    private void ProductSuggestionsListBox_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source)
            return;

        var container = ItemsControl.ContainerFromElement(ProductSuggestionsListBox, source) as ListBoxItem;
        if (container?.DataContext is not ManualStoreCreditProductSuggestion suggestion)
            return;

        _viewModel.SelectProductSuggestion(suggestion);
        ProductSuggestionsListBox.SelectedItem = null;
        if (!_viewModel.IsProductDropdownOpen)
        {
            ProductSummaryTextBox.Focus();
            ProductSummaryTextBox.CaretIndex = ProductSummaryTextBox.Text.Length;
        }

        e.Handled = true;
    }
}
