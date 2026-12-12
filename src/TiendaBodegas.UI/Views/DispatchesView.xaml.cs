using System.Windows;
using System.Windows.Controls;

namespace TiendaBodegas.UI.Views;

/// <summary>
/// Interaction logic for <see cref="DispatchesView"/> with responsive reflow for compact windows.
/// </summary>
public partial class DispatchesView : UserControl
{
    private const double CompactKpiBreakpoint = 760.0;
    private const double CompactSplitBreakpoint = 920.0;

    /// <summary>
    /// Initializes a new instance of <see cref="DispatchesView"/>.
    /// </summary>
    public DispatchesView()
    {
        InitializeComponent();
        SizeChanged += OnViewSizeChanged;
        Loaded += (_, _) => ApplyResponsiveLayout(ActualWidth);
    }

    private void OnViewSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (Math.Abs(e.NewSize.Width - e.PreviousSize.Width) > 1.0)
            ApplyResponsiveLayout(e.NewSize.Width);
    }

    private void ApplyResponsiveLayout(double width)
    {
        if (width <= 0)
            return;

        KpiTabsGrid.Columns = width < CompactKpiBreakpoint ? 2 : 4;

        var isCompactSplit = width < CompactSplitBreakpoint;
        if (isCompactSplit)
        {
            SplitGapColumn.Width = new GridLength(0);
            DetailColumn.Width = new GridLength(0);
            PrimaryRow.Height = new GridLength(1, GridUnitType.Star);
            PrimaryRow.MinHeight = 220;
            StackedGapRow.Height = new GridLength(12);
            StackedDetailRow.Height = GridLength.Auto;
            Grid.SetRow(DetailCard, 2);
            Grid.SetColumn(DetailCard, 0);
            DetailCard.MaxHeight = 320;
        }
        else
        {
            SplitGapColumn.Width = new GridLength(16);
            DetailColumn.Width = new GridLength(335);
            PrimaryRow.Height = new GridLength(1, GridUnitType.Star);
            PrimaryRow.MinHeight = 0;
            StackedGapRow.Height = new GridLength(0);
            StackedDetailRow.Height = new GridLength(0);
            Grid.SetRow(DetailCard, 0);
            Grid.SetColumn(DetailCard, 2);
            DetailCard.MaxHeight = double.PositiveInfinity;
        }
    }
}
