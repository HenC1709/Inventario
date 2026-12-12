using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using TiendaBodegas.Application.Services;

namespace TiendaBodegas.UI.Behaviors;

/// <summary>
/// WPF attached behavior that automatically inserts dot (<c>.</c>) thousands separators as the user types numeric amounts
/// (for example: <c>300000</c> -> <c>300.000</c>, <c>1500000,50</c> -> <c>1.500.000,50</c>) while preserving caret position.
/// </summary>
public static class NumericGroupingBehavior
{
    private static readonly DependencyProperty IsUpdatingProperty = DependencyProperty.RegisterAttached(
        "IsUpdating",
        typeof(bool),
        typeof(NumericGroupingBehavior),
        new PropertyMetadata(false));

    /// <summary>Enables live dot thousands grouping on a <see cref="TextBox"/>.</summary>
    public static readonly DependencyProperty EnableDotGroupingProperty = DependencyProperty.RegisterAttached(
        "EnableDotGrouping",
        typeof(bool),
        typeof(NumericGroupingBehavior),
        new PropertyMetadata(false, OnEnableDotGroupingChanged));

    /// <summary>Controls whether comma (<c>,</c>) decimal input is accepted alongside dot thousands grouping.</summary>
    public static readonly DependencyProperty AllowDecimalsProperty = DependencyProperty.RegisterAttached(
        "AllowDecimals",
        typeof(bool),
        typeof(NumericGroupingBehavior),
        new PropertyMetadata(true));

    public static bool GetEnableDotGrouping(DependencyObject obj) => (bool)obj.GetValue(EnableDotGroupingProperty);

    public static void SetEnableDotGrouping(DependencyObject obj, bool value) => obj.SetValue(EnableDotGroupingProperty, value);

    public static bool GetAllowDecimals(DependencyObject obj) => (bool)obj.GetValue(AllowDecimalsProperty);

    public static void SetAllowDecimals(DependencyObject obj, bool value) => obj.SetValue(AllowDecimalsProperty, value);

    private static bool GetIsUpdating(DependencyObject obj) => (bool)obj.GetValue(IsUpdatingProperty);

    private static void SetIsUpdating(DependencyObject obj, bool value) => obj.SetValue(IsUpdatingProperty, value);

    /// <summary>
    /// Formats a live numeric string by inserting dot thousands separators every 3 integer digits
    /// and recalculates the resulting caret index.
    /// </summary>
    public static (string FormattedText, int CaretIndex) FormatLiveNumericText(
        string? input,
        int caretIndex,
        bool allowDecimals = true)
    {
        if (string.IsNullOrEmpty(input))
            return (string.Empty, 0);

        var safeCaret = Math.Clamp(caretIndex, 0, input.Length);

        var significantBeforeCaret = 0;
        var seenComma = false;
        var integerBuilder = new StringBuilder();
        var fractionBuilder = new StringBuilder();

        for (var i = 0; i < input.Length; i++)
        {
            var ch = input[i];
            if (char.IsDigit(ch))
            {
                if (!seenComma)
                {
                    integerBuilder.Append(ch);
                    if (i < safeCaret)
                        significantBeforeCaret++;
                }
                else if (fractionBuilder.Length < 2)
                {
                    fractionBuilder.Append(ch);
                    if (i < safeCaret)
                        significantBeforeCaret++;
                }
            }
            else if (ch == ',' && allowDecimals && !seenComma)
            {
                seenComma = true;
                if (i < safeCaret)
                    significantBeforeCaret++;
            }
        }

        var rawInteger = integerBuilder.ToString();
        if (rawInteger.Length == 0 && !seenComma)
            return (string.Empty, 0);

        var trimmedLeadingZeros = 0;
        while (rawInteger.Length > 1 && rawInteger[0] == '0')
        {
            rawInteger = rawInteger[1..];
            trimmedLeadingZeros++;
        }

        if (rawInteger.Length == 0 && seenComma)
            rawInteger = "0";

        if (trimmedLeadingZeros > 0)
            significantBeforeCaret = Math.Max(0, significantBeforeCaret - trimmedLeadingZeros);

        var groupedInteger = MonetaryInputParser.GroupDigitsWithDots(rawInteger);
        var formatted = seenComma
            ? $"{groupedInteger},{fractionBuilder}"
            : groupedInteger;

        var newCaret = 0;
        var seenSignificant = 0;
        while (newCaret < formatted.Length && seenSignificant < significantBeforeCaret)
        {
            if (char.IsDigit(formatted[newCaret]) || formatted[newCaret] == ',')
                seenSignificant++;

            newCaret++;
        }

        return (formatted, newCaret);
    }

    private static void OnEnableDotGroupingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox textBox)
            return;

        if ((bool)e.NewValue)
        {
            textBox.PreviewTextInput += OnPreviewTextInput;
            textBox.PreviewKeyDown += OnPreviewKeyDown;
            textBox.TextChanged += OnTextChanged;
            DataObject.AddPastingHandler(textBox, OnPasting);
        }
        else
        {
            textBox.PreviewTextInput -= OnPreviewTextInput;
            textBox.PreviewKeyDown -= OnPreviewKeyDown;
            textBox.TextChanged -= OnTextChanged;
            DataObject.RemovePastingHandler(textBox, OnPasting);
        }
    }

    private static void OnPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (sender is not TextBox textBox)
            return;

        var allowDecimals = GetAllowDecimals(textBox);
        foreach (var ch in e.Text)
        {
            if (char.IsDigit(ch))
                continue;

            if (ch == ',' && allowDecimals && !textBox.Text.Contains(','))
                continue;

            e.Handled = true;
            return;
        }
    }

    private static void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox textBox)
            return;

        if (e.Key == Key.Space)
        {
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Back
            && textBox.SelectionLength == 0
            && textBox.CaretIndex > 1
            && textBox.Text[textBox.CaretIndex - 1] == '.')
        {
            // Skip past the auto-inserted separator dot so Backspace deletes the preceding digit smoothly.
            var deleteDigitIndex = textBox.CaretIndex - 2;
            var withoutDigit = textBox.Text.Remove(deleteDigitIndex, 1);
            var (formatted, newCaret) = FormatLiveNumericText(withoutDigit, deleteDigitIndex, GetAllowDecimals(textBox));
            ApplyFormattedText(textBox, formatted, newCaret);
            e.Handled = true;
        }
    }

    private static void OnPasting(object sender, DataObjectPastingEventArgs e)
    {
        if (!e.DataObject.GetDataPresent(DataFormats.UnicodeText))
        {
            e.CancelCommand();
            return;
        }

        var pasted = e.DataObject.GetData(DataFormats.UnicodeText) as string;
        if (string.IsNullOrWhiteSpace(pasted) || !pasted.Any(char.IsDigit))
            e.CancelCommand();
    }

    private static void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is not TextBox textBox || GetIsUpdating(textBox))
            return;

        var (formatted, newCaret) = FormatLiveNumericText(
            textBox.Text,
            textBox.CaretIndex,
            GetAllowDecimals(textBox));

        if (!string.Equals(textBox.Text, formatted, StringComparison.Ordinal))
            ApplyFormattedText(textBox, formatted, newCaret);
    }

    private static void ApplyFormattedText(TextBox textBox, string formatted, int caretIndex)
    {
        SetIsUpdating(textBox, true);
        try
        {
            textBox.Text = formatted;
            textBox.CaretIndex = Math.Clamp(caretIndex, 0, formatted.Length);
            textBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        }
        finally
        {
            SetIsUpdating(textBox, false);
        }
    }
}
