using System.Windows;
using System.Windows.Controls;

namespace TiendaBodegas.UI.Behaviors;

/// <summary>
/// Attached properties enabling two-way MVVM binding and placeholder visibility on <see cref="PasswordBox"/>.
/// </summary>
public static class PasswordBoxHelper
{
    private static readonly DependencyProperty IsUpdatingProperty =
        DependencyProperty.RegisterAttached("IsUpdating", typeof(bool), typeof(PasswordBoxHelper), new PropertyMetadata(false));

    private static readonly DependencyProperty IsAttachedProperty =
        DependencyProperty.RegisterAttached("IsAttached", typeof(bool), typeof(PasswordBoxHelper), new PropertyMetadata(false));

    /// <summary>
    /// Identifies the read-only-style attached property indicating whether the <see cref="PasswordBox"/> is currently empty.
    /// </summary>
    public static readonly DependencyProperty IsEmptyProperty =
        DependencyProperty.RegisterAttached("IsEmpty", typeof(bool), typeof(PasswordBoxHelper), new PropertyMetadata(true));

    /// <summary>
    /// Identifies the <c>BoundPassword</c> attached property.
    /// </summary>
    public static readonly DependencyProperty BoundPasswordProperty =
        DependencyProperty.RegisterAttached(
            "BoundPassword",
            typeof(string),
            typeof(PasswordBoxHelper),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnBoundPasswordChanged));

    /// <summary>Gets whether the password box is empty.</summary>
    public static bool GetIsEmpty(DependencyObject obj) => (bool)obj.GetValue(IsEmptyProperty);

    /// <summary>Sets whether the password box is empty.</summary>
    public static void SetIsEmpty(DependencyObject obj, bool value) => obj.SetValue(IsEmptyProperty, value);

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

        SetIsEmpty(box, string.IsNullOrEmpty(box.Password));
    }

    private static void OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        var box = (PasswordBox)sender;
        SetIsEmpty(box, string.IsNullOrEmpty(box.Password));
        box.SetValue(IsUpdatingProperty, true);
        SetBoundPassword(box, box.Password);
        box.SetValue(IsUpdatingProperty, false);
    }
}
