using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;
using CornerTill.Core;

namespace CornerTill.Pos;

record TCol(string Name, double Width = 0, bool Right = false)
{
    /// <summary>How much of the paper's width it gets.</summary>
    public double Share => Width <= 0 ? 230 : Width;
}
record TRow(string[] C, object? Tag);

/// <summary>A plain table any screen can show, print or save for Excel.</summary>
class DataTable(string title, params TCol[] columns)
{
    public string Title { get; } = title;
    public TCol[] Columns { get; } = columns;
    public List<TRow> Rows { get; } = [];
    public string[]? Total { get; set; }
    /// <summary>A line or two under the title on paper.</summary>
    public string Note { get; set; } = "";
    /// <summary>The first column is the name of a part ("Sales", "Stock"); the receipt roll prints it as a heading.</summary>
    public bool Parts { get; set; }
    /// <summary>The title already says which dates it is about.</summary>
    public bool Dated { get; set; }
    /// <summary>Too wide for an upright page.</summary>
    public bool Sideways => Columns.Sum(c => c.Share) > 860;
    public DataTable Named(string title) { var t = new DataTable(title, Columns) { Total = Total, Note = Note, Parts = Parts, Dated = true }; t.Rows.AddRange(Rows); return t; }
    public void Add(object? tag, params string[] cells) => Rows.Add(new(cells, tag));
    public string TotalText => Total == null ? "" : string.Join("      ", Total.Select((v, i) => (v, Columns[i].Name)).Where(x => x.v != "" && x.Name != "").Select(x => x.v == "Total" ? "Total" : $"{x.Name}: {x.v}"));
}

/// <summary>The dates a list or report covers.</summary>
class Span(DateTime from, DateTime to)
{
    public DateTime From = from.Date, To = to.Date;
    public string Text => From == To ? From.ToString("dd-MM-yyyy") : $"{From:dd-MM-yyyy} – {To:dd-MM-yyyy}";
    public static Span Today => new(Ui.Shop.Now, Ui.Shop.Now);
    public static Span Month { get { var n = Ui.Shop.Now; return new(new(n.Year, n.Month, 1), n); } }
}

static class Lists
{
    /// <summary>The table on the screen. Columns sort as numbers, dates or words.</summary>
    public static DataGrid View(DataTable t, Action<object?>? open = null)
    {
        var g = Ui.Table(t.Columns.Select((c, i) => (c.Name, $"C[{i}]", c.Width, c.Right)).ToArray());
        g.ItemsSource = t.Rows;
        g.Sorting += (_, e) =>
        {
            e.Handled = true;
            var i = g.Columns.IndexOf(e.Column);
            var down = e.Column.SortDirection == System.ComponentModel.ListSortDirection.Ascending;
            foreach (var c in g.Columns) c.SortDirection = null;
            e.Column.SortDirection = down ? System.ComponentModel.ListSortDirection.Descending : System.ComponentModel.ListSortDirection.Ascending;
            var rows = ((IEnumerable<TRow>)g.ItemsSource).ToList();
            object Key(TRow r) => t.Columns[i].Right ? decimal.TryParse(r.C[i].TrimEnd('%'), NumberStyles.Any, CultureInfo.InvariantCulture, out var n) ? n : decimal.MinValue
                : DateTime.TryParseExact(r.C[i], ["dd-MM-yyyy HH:mm", "dd-MM-yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.ToString("yyyyMMddHHmm") : r.C[i].ToLower();
            g.ItemsSource = (down ? rows.OrderByDescending(Key) : rows.OrderBy(Key)).ToList();
        };
        if (open != null) g.MouseDoubleClick += (_, _) => { if (g.SelectedItem is TRow r) Ui.Try(() => open(r.Tag)); };
        return g;
    }

    public static T? Picked<T>(this DataGrid g) where T : class => (g.SelectedItem as TRow)?.Tag as T;

    public static T Need<T>(this DataGrid g, string what) where T : class => g.Picked<T>() ?? throw new ShopException($"Select {what} in the list first.");

    /// <summary>The strip of buttons above a list: symbol over its name.</summary>
    public static FrameworkElement Tools(params (string Glyph, string Text, Action Go)[] items)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (glyph, text, go) in items)
        {
            if (text == "") { var line = new Border { Width = 1, Margin = new(5, 10, 5, 10) }; row.Children.Add(line.Res(Border.BackgroundProperty, "Line")); continue; }
            var name = Ui.T(text, 12);
            name.HorizontalAlignment = HorizontalAlignment.Center;
            var b = Ui.B(Ui.Col(Ui.Icon(glyph, 19).Margin(0, 2, 0, 5), name), go, "Flat");
            b.MinWidth = 74; b.Height = 62; b.Padding = new(8, 4, 8, 4);
            // Adding stands out green, removing red, so neither is pressed by mistake for the other.
            if (glyph == Glyph.Add) b.Res(Control.ForegroundProperty, "Success");
            else if (glyph == Glyph.Trash) b.Res(Control.ForegroundProperty, "Danger");
            row.Children.Add(b);
        }
        var p = Ui.Panel(new ScrollViewer { Content = row, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false }, "Bg");
        p.BorderThickness = new(0, 0, 0, 1);
        return p;
    }

    public static Button Period(Span s, Action changed)
    {
        Button b = null!;
        b = Ui.B(Ui.Label(Glyph.Calendar, s.Text, 14), () => Ui.Go(async () =>
        {
            if (await Dialogs.Period(s.From, s.To) is not var (f, t)) return;
            (s.From, s.To) = (f, t);
            b.Content = Ui.Label(Glyph.Calendar, s.Text, 14);
            changed();
        }));
        b.Height = 36; b.Margin = new(0, 0, 10, 0); b.MinWidth = 150;
        return b;
    }

    public static TextBox Search(string hint, Action changed, double width = 300)
    {
        var b = Ui.Box("", hint, width);
        b.Height = 36;
        b.TextChanged += (_, _) => changed();
        return b;
    }

    public static FrameworkElement Card(string title, UIElement body)
    {
        var p = Ui.Panel(Ui.Grid("auto,*", "", Ui.T(title, 15, true).Margin(0, 0, 0, 12), body.At(1)), "BgDark", pad: 14);
        p.Margin = new(0, 0, 10, 10);
        p.CornerRadius = new(8);
        return p;
    }

    public static FrameworkElement Empty(string text)
    {
        var t = Ui.T(text, 15, false, "FgDim", true);
        t.HorizontalAlignment = HorizontalAlignment.Center;
        t.Margin = new(20);
        return t;
    }

    static string Short(long paisa) => Math.Abs(paisa) switch
    {
        >= 10_000_000_00 => (paisa / 10_000_000_00m).ToString("0.#") + " cr", >= 100_000_00 => (paisa / 100_000_00m).ToString("0.##") + " lac",
        >= 1000_00 => (paisa / 1000_00m).ToString("0.#") + "k", _ => (paisa / 100m).ToString("0"),
    };

    /// <summary>Pairs of standing columns: this period in the main colour, the one before it in grey beside it.</summary>
    public static FrameworkElement Compare(IReadOnlyList<SalesPoint> data, string now, string before, double height = 210)
    {
        if (data.All(d => d.Now <= 0 && d.Before <= 0)) return Empty("No sales in this period or the one before it");
        const double foot = 22, room = 18;
        // A round number at the top, so the lines can be read.
        double top = Math.Max(1, data.Max(d => Math.Max(d.Now, d.Before))), step = Math.Pow(10, Math.Floor(Math.Log10(top)));
        top = new[] { 1, 2, 4, 5, 10 }.Select(m => m * step).First(m => m >= top);
        var plot = new Grid { Height = height };
        var full = height - foot - room;
        foreach (var part in new[] { 0, 0.5, 1 })
        {
            var line = Ui.Line();
            line.VerticalAlignment = VerticalAlignment.Bottom;
            line.Margin = new(62, 0, 0, foot + part * full);
            if (part > 0) line.Opacity = 0.5;
            var t = Ui.T(Short((long)(top * part)), 11.5, false, "FgDim");
            (t.HorizontalAlignment, t.VerticalAlignment, t.Width, t.TextAlignment, t.Margin) = (HorizontalAlignment.Left, VerticalAlignment.Bottom, 54, TextAlignment.Right, new(0, 0, 0, foot + part * full - 8));
            plot.Children.Add(line);
            plot.Children.Add(t);
        }
        var g = new Grid { Margin = new(62, 0, 0, 0) };
        g.RowDefinitions.Add(new());
        g.RowDefinitions.Add(new() { Height = new(foot) });
        var best = data.MaxBy(d => d.Now)!;
        for (var i = 0; i < data.Count; i++)
        {
            g.ColumnDefinitions.Add(new());
            var d = data[i];
            FrameworkElement Bar(long amount, string colour)
            {
                var b = new Border { Height = amount > 0 ? Math.Max(2, amount / top * full) : 0, MaxWidth = 18, VerticalAlignment = VerticalAlignment.Bottom, CornerRadius = new(3, 3, 0, 0), Margin = new(1, 0, 1, 0) }.Res(Border.BackgroundProperty, colour);
                if (amount != best.Now || colour != "Accent" || amount <= 0) return b;
                var says = Ui.T(Short(amount), 12, true);
                (says.HorizontalAlignment, says.TextTrimming) = (HorizontalAlignment.Center, TextTrimming.None);
                var col = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Children = { new Canvas { Height = 17, Children = { says } }, b } };
                says.Loaded += (_, _) => Canvas.SetLeft(says, (col.ActualWidth - says.ActualWidth) / 2);
                return col;
            }
            var pair = Ui.Grid("", "*,*", Bar(d.Before, "Before"), Bar(d.Now, "Accent").At(0, 1));
            pair.Margin = new(data.Count > 20 ? 1 : 4, 0, data.Count > 20 ? 1 : 4, 0);
            pair.MaxWidth = 44;
            var hit = new Border { Child = pair, Background = Brushes.Transparent, ToolTip = $"{d.Name}\n{now}: {Ui.M(d.Now)}\n{before}: {Ui.M(d.Before)}" };
            hit.MouseEnter += (_, _) => hit.Res(Border.BackgroundProperty, "RowHover");
            hit.MouseLeave += (_, _) => hit.Background = Brushes.Transparent;
            g.Children.Add(hit.At(0, i));
            var label = Ui.T(data.Count > 12 && i % 2 == 1 ? "" : d.Name, 12, false, "FgDim");
            (label.HorizontalAlignment, label.TextTrimming) = (HorizontalAlignment.Center, TextTrimming.None);
            g.Children.Add(label.At(1, i));
        }
        ToolTipService.SetInitialShowDelay(g, 0);
        plot.Children.Add(g);
        static UIElement Key(string colour, string text) => Ui.Row(new Border { Width = 12, Height = 12, CornerRadius = new(3), Margin = new(0, 0, 7, 0) }.Res(Border.BackgroundProperty, colour), Ui.T(text, 13, false, "FgDim").Margin(0, 0, 20, 0));
        return Ui.Col(Ui.Row(Key("Accent", now), Key("Before", before)).Margin(62, 0, 0, 2), plot);
    }

    /// <summary>Lying bars, biggest first.</summary>
    public static FrameworkElement Bars(IReadOnlyList<NameAmount> data, int take = 8)
    {
        if (data.Count == 0) return Empty("No sales in this period");
        var max = Math.Max(1, data.Max(d => d.Amount));
        var list = new StackPanel();
        foreach (var d in data.OrderByDescending(x => x.Amount).Take(take))
        {
            var part = Math.Max(0, d.Amount) / (double)max;
            var track = new Grid { Height = 8, Margin = new(0, 4, 0, 10) };
            track.ColumnDefinitions.Add(new() { Width = new(Math.Max(0.002, part), GridUnitType.Star) });
            track.ColumnDefinitions.Add(new() { Width = new(1 - part, GridUnitType.Star) });
            track.Children.Add(new Border { CornerRadius = new(0, 4, 4, 0) }.Res(Border.BackgroundProperty, "Accent"));
            list.Children.Add(new StackPanel
            {
                ToolTip = d.Qty != 0 ? $"{d.Name}: {Ui.Q(d.Qty)} sold, {Ui.M(d.Amount)}" : $"{d.Name}: {Ui.M(d.Amount)}", Background = Brushes.Transparent,
                Children = { Ui.Grid("", "*,auto", Ui.T(d.Name, 13), Ui.T(Ui.M(d.Amount), 13, true).Margin(8, 0, 0, 0).At(0, 1)), track },
            });
        }
        return list;
    }

    // ------------------------------------------------------------- price tags

    /// <summary>The bars of an EAN-13 number, or just the digits for any other code.</summary>
    public static FrameworkElement Barcode(string code, double module = 1.4, double height = 38)
    {
        var digits = new TextBlock { Text = code, FontSize = 11, Foreground = Brushes.Black, HorizontalAlignment = HorizontalAlignment.Center };
        if (Ean13.Bars(code) is not { } bits) return digits;
        var shape = new GeometryGroup();
        for (var i = 0; i < bits.Length; i++) if (bits[i] == '1') shape.Children.Add(new RectangleGeometry(new(i * module, 0, module, height)));
        return Ui.Col(new Path { Data = shape, Fill = Brushes.Black, HorizontalAlignment = HorizontalAlignment.Center }, digits);
    }

    /// <summary>One shelf tag: name, price and barcode.</summary>
    public static Border Tag(Product p)
    {
        static TextBlock T(string s, double size, bool bold) => new() { Text = s, FontSize = size, FontWeight = bold ? FontWeights.Bold : FontWeights.Normal, Foreground = Brushes.Black, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var col = Ui.Col(T(p.Name, 13, true), T($"{Ui.Shop.Setting("shop.currency")} {Ui.M(p.PriceWithTax)}", 21, true));
        if (p.Barcodes.Count > 0) col.Children.Add(Barcode(p.Barcodes[0]));
        return new() { Child = col, Width = 175, Height = 118, Padding = new(6), BorderBrush = Brushes.LightGray, BorderThickness = new(0.5), Background = Brushes.White };
    }
}
