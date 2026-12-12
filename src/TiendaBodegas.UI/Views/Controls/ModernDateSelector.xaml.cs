using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TiendaBodegas.UI.Views.Controls;

/// <summary>
/// Theme-aware date selector replacing the native WPF <see cref="DatePicker"/>
/// so dark mode renders consistently without white popup surfaces.
/// </summary>
public partial class ModernDateSelector : UserControl
{
    private static readonly CultureInfo SpanishCulture = CultureInfo.GetCultureInfo("es-ES");

    /// <summary>
    /// Identifies the <see cref="SelectedDate"/> dependency property.
    /// </summary>
    public static readonly DependencyProperty SelectedDateProperty =
        DependencyProperty.Register(
            nameof(SelectedDate),
            typeof(DateTime?),
            typeof(ModernDateSelector),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnSelectedDateChanged));

    /// <summary>
    /// Identifies the <see cref="Placeholder"/> dependency property.
    /// </summary>
    public static readonly DependencyProperty PlaceholderProperty =
        DependencyProperty.Register(
            nameof(Placeholder),
            typeof(string),
            typeof(ModernDateSelector),
            new PropertyMetadata("Seleccionar", OnAppearanceChanged));

    private DateTime _displayMonth = new(DateTime.Today.Year, DateTime.Today.Month, 1);

    /// <summary>
    /// Gets or sets the selected date, or <c>null</c> when cleared.
    /// </summary>
    public DateTime? SelectedDate
    {
        get => (DateTime?)GetValue(SelectedDateProperty);
        set => SetValue(SelectedDateProperty, value);
    }

    /// <summary>
    /// Gets or sets the placeholder text displayed when <see cref="SelectedDate"/> is <c>null</c>.
    /// </summary>
    public string Placeholder
    {
        get => (string)GetValue(PlaceholderProperty);
        set => SetValue(PlaceholderProperty, value);
    }

    /// <summary>
    /// Initializes a new instance of <see cref="ModernDateSelector"/>.
    /// </summary>
    public ModernDateSelector()
    {
        InitializeComponent();
        RefreshDisplay();
        BuildCalendarGrid();
    }

    private static void OnSelectedDateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (ModernDateSelector)d;
        if (e.NewValue is DateTime date)
            control._displayMonth = new DateTime(date.Year, date.Month, 1);

        control.RefreshDisplay();
        control.BuildCalendarGrid();
    }

    private static void OnAppearanceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((ModernDateSelector)d).RefreshDisplay();

    private void RefreshDisplay()
    {
        if (SelectedDate is DateTime date)
        {
            DisplayTextBlock.Text = date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
            DisplayTextBlock.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            ClearButton.Visibility = Visibility.Visible;
        }
        else
        {
            DisplayTextBlock.Text = Placeholder;
            DisplayTextBlock.SetResourceReference(TextBlock.ForegroundProperty, "TextSubtleBrush");
            ClearButton.Visibility = Visibility.Collapsed;
        }
    }

    private void BuildCalendarGrid()
    {
        var monthName = SpanishCulture.TextInfo.ToTitleCase(_displayMonth.ToString("MMMM yyyy", SpanishCulture));
        MonthTitleText.Text = monthName;

        var firstOfMonth = new DateTime(_displayMonth.Year, _displayMonth.Month, 1);
        var mondayOffset = ((int)firstOfMonth.DayOfWeek + 6) % 7;
        var startDate = firstOfMonth.AddDays(-mondayOffset);
        var today = DateTime.Today;
        var selected = SelectedDate?.Date;

        var cells = new List<CalendarDayCell>(42);
        for (var i = 0; i < 42; i++)
        {
            var date = startDate.AddDays(i);
            cells.Add(new CalendarDayCell(
                date,
                date.Day,
                date.Month == _displayMonth.Month,
                date == today,
                selected.HasValue && date == selected.Value));
        }

        DaysGrid.ItemsSource = cells;
    }

    private void TriggerBorder_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (SelectedDate is DateTime date)
            _displayMonth = new DateTime(date.Year, date.Month, 1);
        else
            _displayMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);

        BuildCalendarGrid();
        DatePopup.IsOpen = !DatePopup.IsOpen;
    }

    private void PrevMonth_Click(object sender, RoutedEventArgs e)
    {
        _displayMonth = _displayMonth.AddMonths(-1);
        BuildCalendarGrid();
    }

    private void NextMonth_Click(object sender, RoutedEventArgs e)
    {
        _displayMonth = _displayMonth.AddMonths(1);
        BuildCalendarGrid();
    }

    private void DayButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: DateTime date })
            SelectAndClose(date);
    }

    private void PresetToday_Click(object sender, RoutedEventArgs e) => SelectAndClose(DateTime.Today);

    private void PresetYesterday_Click(object sender, RoutedEventArgs e) => SelectAndClose(DateTime.Today.AddDays(-1));

    private void PresetLast7Days_Click(object sender, RoutedEventArgs e) => SelectAndClose(DateTime.Today.AddDays(-7));

    private void PresetMonthStart_Click(object sender, RoutedEventArgs e)
        => SelectAndClose(new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1));

    private void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        SelectedDate = null;
        DatePopup.IsOpen = false;
    }

    private void SelectAndClose(DateTime date)
    {
        SelectedDate = date.Date;
        DatePopup.IsOpen = false;
    }

    /// <summary>
    /// View item representing a single day cell inside <see cref="ModernDateSelector"/>.
    /// </summary>
    public sealed record CalendarDayCell(DateTime Date, int DayNumber, bool IsCurrentMonth, bool IsToday, bool IsSelected);
}
