using System.Windows;
using System.Windows.Controls;

namespace TiendaBodegas.UI.Behaviors;

/// <summary>
/// Attached property enabling two-way MVVM binding of <see cref="PasswordBox.Password"/>.
/// </summary>
public static class PasswordBoxHelper
{
    private static readonly DependencyProperty IsUpdatingProperty =
        DependencyProperty.RegisterAttached("IsUpdating", typeof(bool), typeof(PasswordBoxHelper), new PropertyMetadata(false));

    private static readonly DependencyProperty IsAttachedProperty =
        DependencyProperty.RegisterAttached("IsAttached", typeof(bool), typeof(PasswordBoxHelper), new PropertyMetadata(false));

    /// <summary>
    /// Identifies the <c>BoundPassword</c> attached property.
    /// </summary>
    public static readonly DependencyProperty BoundPasswordProperty =
        DependencyProperty.RegisterAttached(
            "BoundPassword",
            typeof(string),
            typeof(PasswordBoxHelper),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnBoundPasswordChanged));

    /// <summary>Gets the bound password text.</summary>
    public static string GetBoundPassword(DependencyObject obj) => (string)(obj.GetValue(BoundPasswordProperty) ?? string.Empty);

    /// <summary>Sets the bound password text.</summary>
    public static void SetBoundPassword(DependencyObject obj, string value) => obj.SetValue(BoundPasswordProperty, value);

    private static void OnBoundPasswordChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not PasswordBox box)
            return;

        if (!(bool)box.GetValue(IsAttachedProperty))
        {
            box.PasswordChanged += OnPasswordChanged;
            box.SetValue(IsAttachedProperty, true);
        }

        var targetPassword = e.NewValue as string ?? string.Empty;
        if (!(bool)box.GetValue(IsUpdatingProperty) && !string.Equals(box.Password, targetPassword, StringComparison.Ordinal))
        {
            box.PasswordChanged -= OnPasswordChanged;
            box.Password = targetPassword;
            box.PasswordChanged += OnPasswordChanged;
        }
    }

    private static void OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        var box = (PasswordBox)sender;
        box.SetValue(IsUpdatingProperty, true);
        SetBoundPassword(box, box.Password);
        box.SetValue(IsUpdatingProperty, false);
    }
}
