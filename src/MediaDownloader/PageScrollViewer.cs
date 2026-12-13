using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Animation;

namespace MediaDownloader;

// Overlay the thumb in the page gutter, keeping the content measure independent of overflow.
public sealed class PageScrollViewer : ScrollViewer
{
    private ScrollBar? bar;
    public override void OnApplyTemplate()
    {
        if (bar != null)
        {
            bar.MouseEnter -= OnHover;
            bar.MouseLeave -= OnHover;
            bar.IsMouseCaptureWithinChanged -= OnInteraction;
        }
        base.OnApplyTemplate();
        bar = GetTemplateChild("PART_VerticalScrollBar") as ScrollBar;
        if (bar == null) return;
        bar.MouseEnter += OnHover;
        bar.MouseLeave += OnHover;
        bar.IsMouseCaptureWithinChanged += OnInteraction;
        Reveal();
    }

    protected override void OnScrollChanged(ScrollChangedEventArgs e)
    {
        base.OnScrollChanged(e);
        if (e.OriginalSource == this) Reveal();
    }

    private void OnHover(object sender, System.Windows.Input.MouseEventArgs e) => Reveal();
    private void OnInteraction(object sender, DependencyPropertyChangedEventArgs e) => Reveal();

    private void Reveal()
    {
        if (bar == null) return;
        bool active = bar.IsMouseOver || bar.IsMouseCaptureWithin;
        bar.BeginAnimation(OpacityProperty, null);
        bar.Opacity = 1;
        if (active || !SystemParameters.ClientAreaAnimation) return;
        bar.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(280))
        {
            BeginTime = TimeSpan.FromSeconds(1.5)
        });
    }
}
