using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace TiendaBodegas.UI.Behaviors;

/// <summary>
/// Attached animation helpers providing subtle fade-and-slide entrance transitions for modals and tab views.
/// </summary>
public static class AnimationHelper
{
    private static readonly CubicEase EaseOut = new() { EasingMode = EasingMode.EaseOut };

    /// <summary>
    /// Enables a gentle fade, slight upward slide, and subtle scale-in animation when the element loads.
    /// </summary>
    public static readonly DependencyProperty AnimateEntranceProperty =
        DependencyProperty.RegisterAttached(
            "AnimateEntrance",
            typeof(bool),
            typeof(AnimationHelper),
            new PropertyMetadata(false, OnAnimateEntranceChanged));

    /// <summary>Gets whether entrance animation is enabled.</summary>
    public static bool GetAnimateEntrance(DependencyObject obj) => (bool)obj.GetValue(AnimateEntranceProperty);

    /// <summary>Sets whether entrance animation is enabled.</summary>
    public static void SetAnimateEntrance(DependencyObject obj, bool value) => obj.SetValue(AnimateEntranceProperty, value);

    /// <summary>
    /// Plays a lightweight fade-and-slide transition on <paramref name="element"/> (used for tab/form switches).
    /// </summary>
    public static void PlayTransition(FrameworkElement element, double fromOpacity = 0.2, double offsetY = 8, int durationMs = 180)
    {
        if (element.RenderTransform is not TranslateTransform translate || translate.IsFrozen)
        {
            translate = new TranslateTransform();
            element.RenderTransform = translate;
        }

        var duration = TimeSpan.FromMilliseconds(durationMs);
        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(fromOpacity, 1.0, duration) { EasingFunction = EaseOut });
        translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(offsetY, 0.0, duration) { EasingFunction = EaseOut });
    }

    private static void OnAnimateEntranceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element)
            return;

        if ((bool)e.NewValue)
            element.Loaded += OnElementLoaded;
        else
            element.Loaded -= OnElementLoaded;
    }

    private static void OnElementLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement element)
            return;

        var scale = new ScaleTransform(0.97, 0.97);
        var translate = new TranslateTransform(0, 8);
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        element.RenderTransform = new TransformGroup { Children = [scale, translate] };

        var duration = TimeSpan.FromMilliseconds(180);
        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.0, 1.0, duration) { EasingFunction = EaseOut });
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.97, 1.0, duration) { EasingFunction = EaseOut });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.97, 1.0, duration) { EasingFunction = EaseOut });
        translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8.0, 0.0, duration) { EasingFunction = EaseOut });
    }
}
