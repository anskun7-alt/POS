using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using CornerTill.Core;

namespace CornerTill.Pos;

/// <summary>The small pictures of the dashboard: an icon in a soft circle, a ring of parts, bars by the hour, a bar in a row.</summary>
static class DashboardCharts
{
    /// <summary>The colours of the parts, in turn; always beside a name and a figure, never the only sign.</summary>
    static readonly string[] Colours = ["Accent", "Success", "Warn", "Danger", "FgDim"];

    /// <summary>A symbol in a soft round tile of its colour.</summary>
    public static FrameworkElement IconTile(string glyph, string colour)
    {
        var back = new Border { Width = 40, Height = 40, CornerRadius = new(20), Opacity = 0.16 }.Res(Border.BackgroundProperty, colour);
        var icon = Ui.Icon(glyph, 18, colour);
        icon.HorizontalAlignment = HorizontalAlignment.Center; icon.VerticalAlignment = VerticalAlignment.Center;
        return new Grid { Width = 40, Height = 40, Children = { back, icon } };
    }

    /// <summary>A ring of the parts of a whole, with a list beside it: name, share and figure.</summary>
    public static FrameworkElement Ring(IReadOnlyList<NameAmount> data, string empty, int take = 5)
    {
        var parts = data.Where(d => d.Amount > 0).OrderByDescending(d => d.Amount).ToList();
        if (parts.Count == 0) return Lists.Empty(empty);
        // More than fit: the smallest together as "Other".
        if (parts.Count > take) parts = [.. parts.Take(take - 1), new NameAmount("Other", parts.Skip(take - 1).Sum(p => p.Amount))];
        var all = (double)parts.Sum(p => p.Amount);
        const double size = 150, thick = 22, r = (size - thick) / 2;
        var c = new Point(size / 2, size / 2);
        var canvas = new Canvas { Width = size, Height = size };
        var legend = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(20, 0, 0, 0) };
        var from = -90.0;
        for (var i = 0; i < parts.Count; i++)
        {
            var p = parts[i];
            var colour = Colours[i % Colours.Length];
            var sweep = p.Amount / all * 360;
            Shape piece;
            if (sweep >= 359.9) piece = new Ellipse { Width = r * 2, Height = r * 2, StrokeThickness = thick, Margin = new(thick / 2, thick / 2, 0, 0) };
            else
            {
                // A small gap between parts so they read apart.
                var gap = parts.Count > 1 ? Math.Min(2, sweep / 4) : 0;
                Point At(double deg) => new(c.X + r * Math.Cos(deg * Math.PI / 180), c.Y + r * Math.Sin(deg * Math.PI / 180));
                var fig = new PathFigure { StartPoint = At(from + gap / 2), IsClosed = false };
                fig.Segments.Add(new ArcSegment(At(from + sweep - gap / 2), new(r, r), 0, sweep - gap > 180, SweepDirection.Clockwise, true));
                piece = new Path { Data = new PathGeometry([fig]), StrokeThickness = thick };
            }
            piece.Res(Shape.StrokeProperty, colour);
            piece.ToolTip = $"{p.Name}: {Ui.M(p.Amount)} ({p.Amount / all:P0})";
            canvas.Children.Add(piece);
            from += sweep;

            var dot = new Border { Width = 10, Height = 10, CornerRadius = new(5), Margin = new(0, 4, 8, 0), VerticalAlignment = VerticalAlignment.Top }.Res(Border.BackgroundProperty, colour);
            var share = Ui.T($"{p.Amount / all:P0}", 13, true);
            share.MinWidth = 44;
            legend.Children.Add(Ui.Grid("", "auto,auto,*,auto", dot, share.At(0, 1), Ui.T(p.Name, 13).At(0, 2), Ui.T(Ui.M(p.Amount), 13, false, "FgDim").Margin(10, 0, 0, 0).At(0, 3)).Margin(0, 0, 0, 8));
        }
        var middle = Ui.Col(Ui.T(Ui.M((long)all), 15, true), Ui.T("in all", 11, false, "FgDim"));
        foreach (TextBlock t in middle.Children) t.HorizontalAlignment = HorizontalAlignment.Center;
        middle.HorizontalAlignment = HorizontalAlignment.Center; middle.VerticalAlignment = VerticalAlignment.Center;
        var ring = new Grid { Width = size, Height = size, Children = { canvas, middle } };
        return Ui.Grid("", "auto,*", ring, legend.At(0, 1));
    }

    /// <summary>Sales in each hour of the day, the busiest one marked; hours with nothing before the first and after the last are left out.</summary>
    public static FrameworkElement Hours(IReadOnlyList<NameAmount> data, double height = 150)
    {
        var by = new long[24];
        foreach (var d in data) if (int.TryParse(d.Name, out var h) && h is >= 0 and < 24) by[h] += Math.Max(0, d.Amount);
        if (by.All(x => x == 0)) return Lists.Empty("No sales in this period");
        var first = Array.FindIndex(by, x => x > 0);
        var last = Array.FindLastIndex(by, x => x > 0);
        // At least a working day's width, so one busy hour does not fill the card.
        while (last - first < 8) { if (first > 0) first--; if (last - first < 8 && last < 23) last++; if (first == 0 && last == 23) break; }
        var max = by.Max();
        var top = Array.IndexOf(by, max);
        var grid = new Grid { Height = height + 22 };
        grid.RowDefinitions.Add(new() { Height = new(height) });
        grid.RowDefinitions.Add(new() { Height = new(22) });
        for (var h = first; h <= last; h++)
        {
            var col = h - first;
            grid.ColumnDefinitions.Add(new());
            var bar = new Border { Height = Math.Max(by[h] > 0 ? 3 : 0, by[h] / (double)max * (height - 18)), VerticalAlignment = VerticalAlignment.Bottom, CornerRadius = new(4, 4, 0, 0), Margin = new(3, 0, 3, 0), Opacity = h == top ? 1 : 0.5 };
            bar.Res(Border.BackgroundProperty, "Accent");
            var cell = new Grid { Background = Brushes.Transparent, ToolTip = $"{h:00}:00 to {(h + 1) % 24:00}:00 · {Ui.M(by[h])}" };
            cell.Children.Add(bar);
            if (h == top)
            {
                var busy = Ui.T("Busiest", 11, true, "Accent");
                busy.HorizontalAlignment = HorizontalAlignment.Center; busy.VerticalAlignment = VerticalAlignment.Bottom;
                busy.Margin = new(-20, 0, -20, bar.Height + 2);
                cell.Children.Add(busy);
            }
            grid.Children.Add(cell.At(0, col));
            var span = last - first + 1;
            if (span <= 12 || h % 2 == 0)
            {
                var label = Ui.T($"{h:00}", 11, false, "FgDim");
                label.HorizontalAlignment = HorizontalAlignment.Center;
                grid.Children.Add(label.At(1, col));
            }
        }
        return grid;
    }

    /// <summary>A thin bar for a row of a list: how big this figure is beside the biggest.</summary>
    public static FrameworkElement RowBar(long value, long max, bool now)
    {
        var part = max <= 0 ? 0 : Math.Clamp(value / (double)max, 0, 1);
        var track = new Grid { Height = 8, VerticalAlignment = VerticalAlignment.Center };
        track.ColumnDefinitions.Add(new() { Width = new(Math.Max(0.001, part), GridUnitType.Star) });
        track.ColumnDefinitions.Add(new() { Width = new(Math.Max(0.001, 1 - part), GridUnitType.Star) });
        track.Children.Add(new Border { CornerRadius = new(4), Opacity = now ? 1 : 0.55 }.Res(Border.BackgroundProperty, value > 0 ? "Accent" : "Line"));
        return track;
    }
}
