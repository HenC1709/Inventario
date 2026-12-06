using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TiendaBodegas.UI.Behaviors;

/// <summary>
/// WPF attached behavior restricting a <see cref="TextBox"/> to ASCII digits (<c>0-9</c>) only,
/// sanitizing pasted text automatically (used for Colombian CC and PPT identity document inputs).
/// </summary>
public static class DigitsOnlyBehavior
{
    private static readonly DependencyProperty IsUpdatingProperty = DependencyProperty.RegisterAttached(
        "IsUpdating",
        typeof(bool),
        typeof(DigitsOnlyBehavior),
        new PropertyMetadata(false));

    /// <summary>Enables strict digits-only filtering on a <see cref="TextBox"/>.</summary>
    public static readonly DependencyProperty EnableDigitsOnlyProperty = DependencyProperty.RegisterAttached(
        "EnableDigitsOnly",
        typeof(bool),
        typeof(DigitsOnlyBehavior),
        new PropertyMetadata(false, OnEnableDigitsOnlyChanged));

    public static bool GetEnableDigitsOnly(DependencyObject obj) => (bool)obj.GetValue(EnableDigitsOnlyProperty);

    public static void SetEnableDigitsOnly(DependencyObject obj, bool value) => obj.SetValue(EnableDigitsOnlyProperty, value);

    private static bool GetIsUpdating(DependencyObject obj) => (bool)obj.GetValue(IsUpdatingProperty);

    private static void SetIsUpdating(DependencyObject obj, bool value) => obj.SetValue(IsUpdatingProperty, value);

    /// <summary>Strips all non-ASCII-digit characters and trims to <paramref name="maxLength"/> when positive.</summary>
    public static string SanitizeDigits(string? input, int maxLength = 0)
    {
        if (string.IsNullOrEmpty(input))
            return string.Empty;

        var chars = input.Where(c => c is >= '0' and <= '9');
        if (maxLength > 0)
            chars = chars.Take(maxLength);

        return new string(chars.ToArray());
    }

    private static void OnEnableDigitsOnlyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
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
        foreach (var ch in e.Text)
        {
            if (ch is < '0' or > '9')
            {
                e.Handled = true;
                return;
            }
        }
    }

    private static void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space)
            e.Handled = true;
    }

    private static void OnPasting(object sender, DataObjectPastingEventArgs e)
    {
        if (!e.DataObject.GetDataPresent(DataFormats.UnicodeText))
        {
            e.CancelCommand();
            return;
        }

        var pasted = e.DataObject.GetData(DataFormats.UnicodeText) as string;
        if (string.IsNullOrWhiteSpace(SanitizeDigits(pasted)))
            e.CancelCommand();
    }

    private static void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is not TextBox textBox || GetIsUpdating(textBox))
            return;

        var sanitized = SanitizeDigits(textBox.Text, textBox.MaxLength);
        if (string.Equals(textBox.Text, sanitized, StringComparison.Ordinal))
            return;

        SetIsUpdating(textBox, true);
        try
        {
            var oldCaret = textBox.CaretIndex;
            textBox.Text = sanitized;
            textBox.CaretIndex = Math.Clamp(oldCaret, 0, sanitized.Length);
            textBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        }
        finally
        {
            SetIsUpdating(textBox, false);
        }
    }
}
