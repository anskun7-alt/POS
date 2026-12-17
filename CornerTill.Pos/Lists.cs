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

    /// <summary>Standing columns, one colour, the figure in a note when the mouse is on one.</summary>
    public static FrameworkElement Columns(IReadOnlyList<(string Name, long Amount)> data, double height = 190)
    {
        var max = Math.Max(1, data.Max(d => d.Amount));
        var g = new Grid { Height = height };
        g.RowDefinitions.Add(new());
        g.RowDefinitions.Add(new() { Height = new(22) });
        var line = Ui.Line();
        line.VerticalAlignment = VerticalAlignment.Bottom;
        g.Children.Add(line.At(0, 0, 1, data.Count));
        for (var i = 0; i < data.Count; i++)
        {
            g.ColumnDefinitions.Add(new());
            var (name, amount) = data[i];
            var h = Math.Max(0, amount) / (double)max * (height - 22 - 20);
            var bar = new Border { Height = amount > 0 ? Math.Max(2, h) : 0, MaxWidth = 34, CornerRadius = new(4, 4, 0, 0), Margin = new(2, 0, 2, 1) }.Res(Border.BackgroundProperty, "Accent");
            var top = amount == max ? Ui.T(Short(amount), 12, true) : Ui.T("", 12);
            top.HorizontalAlignment = HorizontalAlignment.Center;
            top.TextTrimming = TextTrimming.None;
            var col = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
            col.Children.Add(top);
            col.Children.Add(bar);
            // The whole height answers the mouse, not only the column.
            g.Children.Add(new Border { Child = col, Background = Brushes.Transparent, ToolTip = $"{name}: {Ui.M(amount)}" }.At(0, i));
            var label = Ui.T(name, 11, false, "FgDim");
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.TextTrimming = TextTrimming.None;
            g.Children.Add(label.At(1, i));
        }
        ToolTipService.SetInitialShowDelay(g, 0);
        return g;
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
