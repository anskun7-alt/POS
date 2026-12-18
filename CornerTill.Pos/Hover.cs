using System.Windows;
using System.Windows.Input;

namespace CornerTill.Pos;

/// <summary>
/// Hover looks follow the mouse only while the mouse is being used. A key press rebuilds parts of the screen, and whatever then
/// lies under a mouse that has not moved would light up as if it were pointed at or pressed. Off on any key, on again when the
/// mouse really moves.
/// </summary>
static class Hover
{
    public static readonly DependencyProperty OnProperty = DependencyProperty.RegisterAttached("On", typeof(bool), typeof(Hover),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.Inherits));

    public static bool GetOn(DependencyObject d) => (bool)d.GetValue(OnProperty);
    public static void SetOn(DependencyObject d, bool on) => d.SetValue(OnProperty, on);

    /// <summary>Watches the window: keys switch hover looks off, a real mouse move switches them on.</summary>
    public static void Watch(Window w)
    {
        Point? last = null;
        w.PreviewKeyDown += (_, _) => SetOn(w, false);
        w.PreviewTextInput += (_, _) => SetOn(w, false);
        w.PreviewMouseMove += (_, e) =>
        {
            var at = e.GetPosition(w);
            // A screen that is rebuilt under a still mouse also sends a move, from the same place.
            if (last is { } l && Math.Abs(l.X - at.X) < 1 && Math.Abs(l.Y - at.Y) < 1) return;
            last = at;
            if (!GetOn(w)) SetOn(w, true);
        };
        w.PreviewMouseDown += (_, _) => { if (!GetOn(w)) SetOn(w, true); };
    }
}
