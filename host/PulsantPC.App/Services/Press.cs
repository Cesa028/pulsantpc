using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace PulsantPC.App.Services;

/// <summary>L'elemento si stringe un poco mentre lo si preme. Rispetta l'opzione di Windows che disattiva le animazioni.</summary>
public static class Press
{
    public static readonly DependencyProperty OnProperty =
        DependencyProperty.RegisterAttached("On", typeof(bool), typeof(Press), new PropertyMetadata(false, Attach));

    public static bool GetOn(DependencyObject target) => (bool)target.GetValue(OnProperty);
    public static void SetOn(DependencyObject target, bool value) => target.SetValue(OnProperty, value);

    private static void Attach(DependencyObject target, DependencyPropertyChangedEventArgs change)
    {
        if (target is not FrameworkElement element) return;
        var scale = new ScaleTransform(1, 1);
        element.RenderTransform = scale;
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        element.PreviewMouseLeftButtonDown += (_, _) => To(0.97);
        element.PreviewMouseLeftButtonUp += (_, _) => To(1);
        element.MouseLeave += (_, _) => To(1);

        void To(double value)
        {
            if (!SystemParameters.ClientAreaAnimation) return;
            var animation = new DoubleAnimation(value, (Duration)element.FindResource("MotionShort")) { EasingFunction = Fade.Ease };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
        }
    }
}
