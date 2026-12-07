using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace TiendaBodegas.UI.Behaviors;

/// <summary>
/// Attached animation helpers providing purposeful entrance, directional, feedback, and exit transitions.
/// </summary>
public static class AnimationHelper
{
    private static readonly QuinticEase DecelerateEase = new() { EasingMode = EasingMode.EaseOut };
    private static readonly BackEase SpringEase = new() { EasingMode = EasingMode.EaseOut, Amplitude = 0.28 };
    private static readonly CubicEase AccelerateEase = new() { EasingMode = EasingMode.EaseIn };

    static AnimationHelper()
    {
        DecelerateEase.Freeze();
        SpringEase.Freeze();
        AccelerateEase.Freeze();
    }

    /// <summary>
    /// Optional override for reduced-motion behavior, primarily used in automated tests.
    /// </summary>
    public static bool? ReducedMotionOverride { get; set; }

    /// <summary>
    /// Gets whether animations should be bypassed to respect Windows motion or high-contrast settings.
    /// </summary>
    public static bool ShouldReduceMotion =>
        ReducedMotionOverride ?? (!SystemParameters.ClientAreaAnimation || SystemParameters.HighContrast);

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
    /// Plays a smooth fade-and-glide transition on <paramref name="element"/> (used for tab/section switches)
    /// and clears the render transform on completion so text remains pixel-snapped ClearType.
    /// </summary>
    public static void PlayTransition(FrameworkElement element, double fromOpacity = 0.0, double offsetY = 10, int durationMs = 220)
    {
        ArgumentNullException.ThrowIfNull(element);

        if (ShouldReduceMotion)
        {
            element.BeginAnimation(UIElement.OpacityProperty, null);
            element.Opacity = 1.0;
            element.RenderTransform = Transform.Identity;
            return;
        }

        var scale = new ScaleTransform(0.992, 0.992);
        var translate = new TranslateTransform(0.0, offsetY);
        element.RenderTransformOrigin = new Point(0.5, 0.12);
        element.RenderTransform = new TransformGroup { Children = [scale, translate] };

        var duration = TimeSpan.FromMilliseconds(durationMs);
        var yAnim = new DoubleAnimation(offsetY, 0.0, duration) { EasingFunction = DecelerateEase };
        yAnim.Completed += (_, _) => element.RenderTransform = Transform.Identity;

        element.BeginAnimation(
            UIElement.OpacityProperty,
            new DoubleAnimation(fromOpacity, 1.0, TimeSpan.FromMilliseconds(Math.Max(120, durationMs - 40))) { EasingFunction = DecelerateEase });
        scale.BeginAnimation(
            ScaleTransform.ScaleXProperty,
            new DoubleAnimation(0.992, 1.0, duration) { EasingFunction = DecelerateEase });
        scale.BeginAnimation(
            ScaleTransform.ScaleYProperty,
            new DoubleAnimation(0.992, 1.0, duration) { EasingFunction = DecelerateEase });
        translate.BeginAnimation(TranslateTransform.YProperty, yAnim);
    }

    /// <summary>
    /// Plays a brief tactile pop on compact badges or indicators when their context changes.
    /// </summary>
    public static void PlayPulse(FrameworkElement element, double fromScale = 0.93, int durationMs = 200)
    {
        ArgumentNullException.ThrowIfNull(element);

        if (ShouldReduceMotion)
        {
            element.RenderTransform = Transform.Identity;
            return;
        }

        var scale = new ScaleTransform(fromScale, fromScale);
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        element.RenderTransform = scale;

        var duration = TimeSpan.FromMilliseconds(durationMs);
        var scaleXAnim = new DoubleAnimation(fromScale, 1.0, duration) { EasingFunction = SpringEase };
        scaleXAnim.Completed += (_, _) => element.RenderTransform = Transform.Identity;

        scale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleXAnim);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(fromScale, 1.0, duration) { EasingFunction = SpringEase });
    }

    /// <summary>
    /// Plays a staggered fade-and-spring-slide entrance after <paramref name="delayMs"/> milliseconds,
    /// resetting <see cref="UIElement.RenderTransform"/> cleanly on completion to preserve ClearType sharpness.
    /// </summary>
    public static void PlayStaggeredEntrance(FrameworkElement element, int delayMs, double offsetX = 0, double offsetY = 14, int durationMs = 280)
    {
        ArgumentNullException.ThrowIfNull(element);

        var translate = EnsureTranslateTransform(element);
        if (ShouldReduceMotion)
        {
            ResetOpacityAndTranslate(element, translate);
            return;
        }

        var beginTime = TimeSpan.FromMilliseconds(Math.Max(0, delayMs));
        var duration = TimeSpan.FromMilliseconds(durationMs);

        element.BeginAnimation(UIElement.OpacityProperty, null);
        element.Opacity = 0.0;
        translate.BeginAnimation(TranslateTransform.XProperty, null);
        translate.BeginAnimation(TranslateTransform.YProperty, null);
        translate.X = offsetX;
        translate.Y = offsetY;

        var opacityAnim = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(Math.Max(160, durationMs - 40)))
        {
            BeginTime = beginTime,
            EasingFunction = DecelerateEase
        };
        element.BeginAnimation(UIElement.OpacityProperty, opacityAnim);

        if (Math.Abs(offsetX) > 0.01)
        {
            var xAnim = new DoubleAnimation(offsetX, 0.0, duration) { BeginTime = beginTime, EasingFunction = SpringEase };
            if (Math.Abs(offsetY) <= 0.01)
                xAnim.Completed += (_, _) => element.RenderTransform = Transform.Identity;
            translate.BeginAnimation(TranslateTransform.XProperty, xAnim);
        }

        if (Math.Abs(offsetY) > 0.01)
        {
            var yAnim = new DoubleAnimation(offsetY, 0.0, duration) { BeginTime = beginTime, EasingFunction = SpringEase };
            yAnim.Completed += (_, _) => element.RenderTransform = Transform.Identity;
            translate.BeginAnimation(TranslateTransform.YProperty, yAnim);
        }
    }

    /// <summary>
    /// Plays a directional fade-and-slide transition along X/Y axes when switching views or modes.
    /// </summary>
    public static void PlayDirectionalTransition(FrameworkElement element, double offsetX, double offsetY = 0, double fromOpacity = 0.0, int durationMs = 200)
    {
        ArgumentNullException.ThrowIfNull(element);

        var translate = EnsureTranslateTransform(element);
        if (ShouldReduceMotion)
        {
            ResetOpacityAndTranslate(element, translate);
            return;
        }

        var duration = TimeSpan.FromMilliseconds(durationMs);
        var xAnim = new DoubleAnimation(offsetX, 0.0, duration) { EasingFunction = SpringEase };
        var yAnim = new DoubleAnimation(offsetY, 0.0, duration) { EasingFunction = SpringEase };
        yAnim.Completed += (_, _) => element.RenderTransform = Transform.Identity;

        element.BeginAnimation(
            UIElement.OpacityProperty,
            new DoubleAnimation(fromOpacity, 1.0, TimeSpan.FromMilliseconds(Math.Max(140, durationMs - 40))) { EasingFunction = DecelerateEase });
        translate.BeginAnimation(TranslateTransform.XProperty, xAnim);
        translate.BeginAnimation(TranslateTransform.YProperty, yAnim);
    }

    /// <summary>
    /// Reveals an inline alert or status banner with a subtle downward settle.
    /// </summary>
    public static void PlayBannerReveal(FrameworkElement element, int durationMs = 180)
    {
        ArgumentNullException.ThrowIfNull(element);
        PlayDirectionalTransition(element, offsetX: 0, offsetY: -6, fromOpacity: 0.0, durationMs: durationMs);
    }

    /// <summary>
    /// Plays a crisp opening reveal animation (scale-in + upward glide + fade-in) when a QR or barcode
    /// scan result is resolved or a new scannable label preview opens.
    /// </summary>
    public static void PlayScanResultReveal(FrameworkElement element, int durationMs = 260)
    {
        ArgumentNullException.ThrowIfNull(element);

        if (ShouldReduceMotion)
        {
            element.BeginAnimation(UIElement.OpacityProperty, null);
            element.Opacity = 1.0;
            element.RenderTransform = Transform.Identity;
            return;
        }

        var scale = new ScaleTransform(0.94, 0.94);
        var translate = new TranslateTransform(0.0, 14.0);
        element.RenderTransformOrigin = new Point(0.5, 0.25);
        element.RenderTransform = new TransformGroup { Children = [scale, translate] };

        var duration = TimeSpan.FromMilliseconds(durationMs);
        var yAnim = new DoubleAnimation(14.0, 0.0, duration) { EasingFunction = SpringEase };
        yAnim.Completed += (_, _) => element.RenderTransform = Transform.Identity;

        element.BeginAnimation(
            UIElement.OpacityProperty,
            new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(Math.Max(150, durationMs - 50))) { EasingFunction = DecelerateEase });
        scale.BeginAnimation(
            ScaleTransform.ScaleXProperty,
            new DoubleAnimation(0.94, 1.0, duration) { EasingFunction = SpringEase });
        scale.BeginAnimation(
            ScaleTransform.ScaleYProperty,
            new DoubleAnimation(0.94, 1.0, duration) { EasingFunction = SpringEase });
        translate.BeginAnimation(TranslateTransform.YProperty, yAnim);
    }

    /// <summary>
    /// Plays a damped horizontal shake on <paramref name="element"/> to signal validation rejection.
    /// </summary>
    public static void PlayErrorShake(FrameworkElement element, int durationMs = 240)
    {
        ArgumentNullException.ThrowIfNull(element);

        var translate = EnsureTranslateTransform(element);
        if (ShouldReduceMotion)
        {
            translate.BeginAnimation(TranslateTransform.XProperty, null);
            translate.X = 0.0;
            return;
        }

        var keyframes = new DoubleAnimationUsingKeyFrames
        {
            Duration = TimeSpan.FromMilliseconds(durationMs)
        };
        keyframes.KeyFrames.Add(new DiscreteDoubleKeyFrame(0.0, KeyTime.FromPercent(0.0)));
        keyframes.KeyFrames.Add(new EasingDoubleKeyFrame(-6.0, KeyTime.FromPercent(0.18)) { EasingFunction = DecelerateEase });
        keyframes.KeyFrames.Add(new EasingDoubleKeyFrame(5.0, KeyTime.FromPercent(0.38)) { EasingFunction = DecelerateEase });
        keyframes.KeyFrames.Add(new EasingDoubleKeyFrame(-3.5, KeyTime.FromPercent(0.58)) { EasingFunction = DecelerateEase });
        keyframes.KeyFrames.Add(new EasingDoubleKeyFrame(2.0, KeyTime.FromPercent(0.78)) { EasingFunction = DecelerateEase });
        keyframes.KeyFrames.Add(new EasingDoubleKeyFrame(0.0, KeyTime.FromPercent(1.0)) { EasingFunction = DecelerateEase });

        translate.BeginAnimation(TranslateTransform.XProperty, keyframes);
    }

    /// <summary>
    /// Plays a subtle rotation-and-fade swap on compact icon controls such as theme or visibility toggles.
    /// </summary>
    public static void PlayMicroSwap(FrameworkElement element, double fromAngle = -24, int durationMs = 170)
    {
        ArgumentNullException.ThrowIfNull(element);

        if (element.RenderTransform is not RotateTransform rotate || rotate.IsFrozen)
        {
            rotate = new RotateTransform();
            element.RenderTransformOrigin = new Point(0.5, 0.5);
            element.RenderTransform = rotate;
        }

        if (ShouldReduceMotion)
        {
            element.BeginAnimation(UIElement.OpacityProperty, null);
            element.Opacity = 1.0;
            rotate.BeginAnimation(RotateTransform.AngleProperty, null);
            rotate.Angle = 0.0;
            return;
        }

        var duration = TimeSpan.FromMilliseconds(durationMs);
        element.BeginAnimation(
            UIElement.OpacityProperty,
            new DoubleAnimation(0.35, 1.0, duration) { EasingFunction = DecelerateEase });

        if (Math.Abs(fromAngle) > 0.01)
        {
            rotate.BeginAnimation(
                RotateTransform.AngleProperty,
                new DoubleAnimation(fromAngle, 0.0, duration) { EasingFunction = SpringEase });
        }
    }

    /// <summary>
    /// Smoothly animates horizontal scale (for example, password-strength fill bars).
    /// </summary>
    public static void AnimateScaleX(FrameworkElement element, double targetScaleX, int durationMs = 180)
    {
        ArgumentNullException.ThrowIfNull(element);

        if (element.RenderTransform is not ScaleTransform scale || scale.IsFrozen)
        {
            scale = new ScaleTransform(0.0, 1.0);
            element.RenderTransformOrigin = new Point(0.0, 0.5);
            element.RenderTransform = scale;
        }

        if (ShouldReduceMotion)
        {
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.ScaleX = targetScaleX;
            return;
        }

        if (Math.Abs(scale.ScaleX - targetScaleX) <= 0.001)
            return;

        var duration = TimeSpan.FromMilliseconds(durationMs);
        scale.BeginAnimation(
            ScaleTransform.ScaleXProperty,
            new DoubleAnimation(targetScaleX, duration) { EasingFunction = DecelerateEase });
    }

    /// <summary>
    /// Plays a crisp exit fade-and-scale before invoking <paramref name="onCompleted"/>.
    /// </summary>
    public static void PlayExitTransition(FrameworkElement element, Action onCompleted, int durationMs = 130)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentNullException.ThrowIfNull(onCompleted);

        if (ShouldReduceMotion || !element.IsLoaded || !element.IsVisible)
        {
            onCompleted();
            return;
        }

        var scale = new ScaleTransform(1.0, 1.0);
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        element.RenderTransform = scale;

        var completed = false;
        void Finish()
        {
            if (completed)
                return;

            completed = true;
            onCompleted();
        }

        var duration = TimeSpan.FromMilliseconds(durationMs);
        var opacityAnim = new DoubleAnimation(element.Opacity, 0.0, duration) { EasingFunction = AccelerateEase };
        opacityAnim.Completed += (_, _) => Finish();

        var scaleXAnim = new DoubleAnimation(1.0, 0.986, duration) { EasingFunction = AccelerateEase };
        var scaleYAnim = new DoubleAnimation(1.0, 0.986, duration) { EasingFunction = AccelerateEase };

        element.BeginAnimation(UIElement.OpacityProperty, opacityAnim);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleXAnim);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleYAnim);
    }

    private static TranslateTransform EnsureTranslateTransform(FrameworkElement element)
    {
        if (element.RenderTransform is not TranslateTransform translate || translate.IsFrozen)
        {
            translate = new TranslateTransform();
            element.RenderTransform = translate;
        }

        return translate;
    }

    private static void ResetOpacityAndTranslate(FrameworkElement element, TranslateTransform translate)
    {
        element.BeginAnimation(UIElement.OpacityProperty, null);
        element.Opacity = 1.0;
        translate.BeginAnimation(TranslateTransform.XProperty, null);
        translate.BeginAnimation(TranslateTransform.YProperty, null);
        translate.X = 0.0;
        translate.Y = 0.0;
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

        if (ShouldReduceMotion)
        {
            element.BeginAnimation(UIElement.OpacityProperty, null);
            element.Opacity = 1.0;
            element.RenderTransform = Transform.Identity;
            return;
        }

        var scale = new ScaleTransform(0.985, 0.985);
        var translate = new TranslateTransform(0, 8);
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        element.RenderTransform = new TransformGroup { Children = [scale, translate] };

        var duration = TimeSpan.FromMilliseconds(220);
        var yAnim = new DoubleAnimation(8.0, 0.0, duration) { EasingFunction = DecelerateEase };
        // Clear transform once settled so WPF renders all child text with crisp ClearType subpixel alignment.
        yAnim.Completed += (_, _) => element.RenderTransform = Transform.Identity;

        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(180)) { EasingFunction = DecelerateEase });
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.985, 1.0, duration) { EasingFunction = DecelerateEase });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.985, 1.0, duration) { EasingFunction = DecelerateEase });
        translate.BeginAnimation(TranslateTransform.YProperty, yAnim);
    }
}
