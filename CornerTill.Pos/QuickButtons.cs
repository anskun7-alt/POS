using System.Windows;
using System.Windows.Controls;
using CornerTill.Core;

namespace CornerTill.Pos;

/// <summary>The cashier chooses which products have their own button, and in which order.</summary>
static class QuickButtons
{
    const int Most = 30;
    static Shop S => Ui.Shop;

    public static async Task<bool> Edit(List<Product> products)
    {
        var (chosen, now) = S.QuickProducts(products, 18);
        var mine = now.ToList();
        var auto = !chosen; // the till picks what sells most, until something is added or taken off here
        var stock = S.Stock().ToDictionary(r => r.Product.Id, r => r.Qty);
        var search = Ui.Box("", "Find it: name, code, or scan it");
        search.Height = 42;
        var groups = Ui.Pick(S.Groups().Prepend(new ProductGroup { Name = "All groups" }), g => g.Id == 0, 170);
        groups.Height = 42; groups.Margin = new(8, 0, 0, 0);
        var (all, own) = (new StackPanel(), new StackPanel());
        var count = Ui.T("", 13, false, "FgDim", true);

        static Button Small(string glyph, Action go, string tip, bool on = true) { var b = Ui.B(Ui.Icon(glyph, 12), go, null, tip); b.Width = 36; b.Height = 34; b.MinWidth = 0; b.Padding = new(0); b.Margin = new(4, 0, 0, 0); b.Focusable = false; b.IsEnabled = on; return b; }
        static Border RowOf(UIElement content) => new Border { Child = content, Padding = new(10, 6, 8, 6), BorderThickness = new(0, 0, 0, 1) }.Res(Border.BorderBrushProperty, "LineSoft");
        static Border Dot(Product p) { var d = new Border { Width = 12, Height = 12, CornerRadius = new(3), Margin = new(0, 0, 10, 0) }; if (p.Color != "") d.Background = Ui.Colour(p.Color); else d.Res(Border.BackgroundProperty, "TileBg"); return d; }

        void Add(Product p)
        {
            if (mine.Any(x => x.Id == p.Id)) { Ui.Main.Toast($"{p.Name} already has a button"); return; }
            if (mine.Count >= Most) throw new ShopException($"{Most} buttons are the most. Take one off first.");
            mine.Add(p);
            Changed();
        }
        void Stock()
        {
            all.Children.Clear();
            var q = search.Text.Trim();
            var g = (groups.SelectedItem as ProductGroup)?.Id ?? 0;
            var found = products.Where(p => (g == 0 || p.GroupId == g) && (q == "" || p.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) || p.Code == q || p.AllBarcodes.Contains(q))).ToList();
            foreach (var p in found.Take(80))
            {
                var has = mine.Any(x => x.Id == p.Id);
                var left = p.IsService ? "Service" : p.IsDeal ? "Deal" : $"{Ui.Q(stock.GetValueOrDefault(p.Id))} {p.UnitName} in stock";
                var b = has ? Ui.B(Ui.Label(Glyph.Ok, "Added", 13, 12), () => { mine.RemoveAll(x => x.Id == p.Id); Changed(); }, "Flat", "Press to take it off") : Ui.B(Ui.Label(Glyph.Add, "Add", 13, 12), () => Add(p));
                b.Height = 34; b.Width = 92; b.Padding = new(4, 0, 4, 0); b.Focusable = false;
                if (has) b.Res(Control.ForegroundProperty, "Success");
                all.Children.Add(RowOf(Ui.Grid("", "auto,*,auto", Dot(p), Ui.Col(Ui.T(p.Name, 14, true), Ui.T($"{Ui.M(p.PriceWithTax)}  ·  {left}", 12, false, "FgDim")).At(0, 1), b.At(0, 2))));
            }
            if (found.Count == 0) all.Children.Add(Lists.Empty("No product matches"));
            else if (found.Count > 80) all.Children.Add(Lists.Empty($"{found.Count - 80} more. Type a name to find them."));
        }
        void Changed() { auto = false; Draw(); }
        void Draw()
        {
            own.Children.Clear();
            for (var n = 0; n < mine.Count; n++)
            {
                var (p, at) = (mine[n], n);
                void Move(int by) { mine.RemoveAt(at); mine.Insert(at + by, p); Changed(); }
                own.Children.Add(RowOf(Ui.Grid("", "26,auto,*,auto", Ui.T((n + 1).ToString(), 13, false, "FgDim"), Dot(p).At(0, 1), Ui.T(p.Name, 14, true).At(0, 2),
                    Ui.Row(Small(Glyph.Up, () => Move(-1), "Further up", n > 0), Small(Glyph.Down, () => Move(1), "Further down", n < mine.Count - 1), Small(Glyph.X, () => { mine.RemoveAt(at); Changed(); }, "Take it off")).At(0, 3))));
            }
            if (mine.Count == 0) own.Children.Add(Lists.Empty(auto ? "The till shows what sells most, by itself." : "No buttons. Save it like this to keep that place empty, or press \"Show what sells most\"."));
            count.Text = mine.Count == 0 ? "" : $"{mine.Count} of {Most}. The first nine also have a key: Ctrl + 1 to 9.";
            Stock();
        }
        search.TextChanged += (_, _) => Stock();
        groups.SelectionChanged += (_, _) => Stock();
        Draw();

        static FrameworkElement Pane(UIElement rows) => Ui.Panel(new ScrollViewer { Content = rows, Height = 350, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        static TextBlock Head(string t) { var h = Ui.T(t, 15); h.FontWeight = FontWeights.SemiBold; h.Margin = new(0, 0, 0, 8); return h; }
        var left = Ui.Col(Head("Everything you sell"), Ui.Grid("", "*,auto", search, groups.At(0, 1)).Margin(0, 0, 0, 8), Pane(all));
        left.Width = 470;
        count.Height = 42; count.Margin = new(0, 0, 0, 8);
        var right = Ui.Col(Head("Your buttons"), count, Pane(own));
        right.Width = 430; right.Margin = new(24, 0, 0, 0);

        var everybody = Ui.Switch("For every cashier", false);
        everybody.Visibility = S.CurrentUser.IsManager ? Visibility.Visible : Visibility.Collapsed;
        everybody.Margin = new(16, 0, 0, 0);
        var most = Ui.B(Ui.Label(Glyph.Chart, "Show what sells most", 14), () => { mine.Clear(); auto = true; Draw(); }, null, "Takes your own choice away. The buttons then follow your sales by themselves.");
        most.MinHeight = 44; most.Focusable = false;
        var asked = Ui.Main.Ask("Choose the quick buttons", Ui.Row(left, right), () => S.SetQuick(auto ? null : mine.Select(p => p.Id), everybody.IsChecked == true), "Save", focus: search, extra: [most, everybody]);
        Ui.Main.TakeScans(code => Add(ScanCode.Find(products, code) is var (p, _) ? p : throw new ShopException("No product has this barcode.")));
        if (!await asked) return false;
        Ui.Main.Toast(auto ? "The buttons show what sells most" : mine.Count == 0 ? "Saved: no quick buttons" : $"{mine.Count} quick buttons saved");
        return true;
    }
}
