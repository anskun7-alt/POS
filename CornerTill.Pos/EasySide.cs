using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using CornerTill.Core;

namespace CornerTill.Pos;

/// <summary>
/// The simple right side of the sale screen: what a cashier needs for nearly every customer, big. Everything else is
/// behind "More". Settings, General switches back to all the buttons at once.
/// </summary>
partial class SalePage
{
    (bool Chosen, List<Product> List)? _quick;

    static Button Wide(string glyph, string text, Action go, bool on = true, string? style = null, string? tip = null, int badge = 0)
    {
        var name = Ui.T(text, 13.5);
        name.HorizontalAlignment = HorizontalAlignment.Center;
        var b = Ui.B(Ui.Col(Ui.Icon(glyph, 19).Margin(0, 2, 0, 5), name), go, style, tip);
        b.MinWidth = 0; b.Height = 66; b.Margin = new(0, 0, 5, 5); b.Padding = new(3); b.IsEnabled = on; b.Focusable = false;
        if (badge > 0) name.Text = $"{text} ({badge})";
        return b;
    }

    void EasySide()
    {
        var item = Selected;
        var free = !O.Locked;
        static UniformGrid Four() => new() { Columns = 4, Rows = 1, Margin = new(0, 0, -5, 0) };

        var first = Four();
        first.Children.Add(Wide(Glyph.X, "Remove", () => Ui.Go(Delete), item is { Counts: true } && free, tip: "Del"));
        // The quantity is changed on the line itself (− number +); tapping the number opens the quantity window.
        first.Children.Add(Wide(Glyph.Tag, "Discount", () => Ui.Go(Discount), O.HasItems && free, tip: "F2"));
        first.Children.Add(Wide(Glyph.Person, "Customer", () => Ui.Go(Customer), free));
        // On the screen, far from Pay; it asks before anything is removed.
        first.Children.Add(Wide(Glyph.Trash, "Cancel sale", () => Ui.Go(VoidOrder), (O.Items.Count > 0 || O.Id != 0) && free, "RedButton", "Remove everything from this sale"));

        _quick ??= S.QuickProducts(_products, 30);
        var (chosen, list) = _quick.Value;
        var tiles = new UniformGrid { Columns = 3, VerticalAlignment = VerticalAlignment.Top, Margin = new(0, 0, -2, 0) };
        var n = 0;
        foreach (var p in list)
        {
            n++;
            var name = TileName(p.Name);
            name.FontSize = 13; name.MaxHeight = 38;
            var price = Ui.T(Ui.M(p.PriceWithTax), 12.5);
            price.HorizontalAlignment = HorizontalAlignment.Center;
            price.Opacity = 0.8;
            var face = Ui.Grid("*,20", "", name, price.At(1));
            if (n < 10)
            {
                var digit = Ui.T(n.ToString(), 13, true);
                (digit.Opacity, digit.HorizontalAlignment, digit.VerticalAlignment) = (0.9, HorizontalAlignment.Left, VerticalAlignment.Center);
                face.Children.Add(digit.At(1));
            }
            var b = Colour(Ui.B(face, () => Ui.Go(() => AddProduct(p)), "Tile", n < 10 ? $"Ctrl + {n}" : null), p.Color);
            b.Height = 68; b.MinWidth = 0; b.Margin = new(0, 0, 5, 5); b.Focusable = false; b.IsEnabled = free;
            // The hint sits under the tile, clear of its edge.
            ToolTipService.SetPlacement(b, PlacementMode.Bottom);
            ToolTipService.SetVerticalOffset(b, 4);
            tiles.Children.Add(b);
        }
        FrameworkElement quick = list.Count > 0 ? new ScrollViewer { Content = tiles, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false }
            : Lists.Empty(chosen ? "No quick buttons. Press Change to add some." : "Products you sell often get a button here by themselves. Press Change to choose your own.");
        quick.Uid = "quick";
        var change = Ui.B(Ui.Label(Glyph.Edit, "Change", 13, 13), () => Ui.Go(ChooseQuick), "Flat", "Choose which products have a button here");
        (change.Focusable, change.Height, change.Padding) = (false, 30, new(8, 0, 8, 0));
        var title = Ui.Grid("", "*,auto", Ui.T(chosen || list.Count == 0 ? "Quick buttons" : "Sold most", 13, false, "FgDim").Margin(2, 0, 0, 0), change.At(0, 1)).Margin(0, 0, 0, 3);

        var total = O.Totals.Total;
        var pay = Ui.B(Ui.Grid("", "auto,*", Ui.T("Pay", 24, true), Right(Ui.T(total == 0 ? "" : Ui.M(total), 28, true)).At(0, 1)), Pay, "GreenButton", "F10");
        pay.Uid = "pay";
        pay.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        pay.Height = 74; pay.Padding = new(22, 0, 22, 0); pay.Margin = new(0, 0, 0, 5); pay.IsEnabled = O.HasItems; pay.Focusable = false;

        var last = Four();
        var waiting = S.OpenOrderCount;
        last.Children.Add(Wide(Glyph.Save, "Hold", Save, O.NewItems > 0, tip: "Keep this sale for later (F9)"));
        last.Uid = "hold";
        first.Uid = "item";
        last.Children.Add(Wide(Glyph.Doc, "On hold", () => Ui.Main.Show(new OpenSalesPage()), waiting > 0, badge: waiting, tip: "Sales that wait to be paid (F5)"));
        last.Children.Add(Wide(Glyph.Refund, "Refund", () => Ui.Go(() => Dialogs.Refund()), tip: "Something comes back"));
        last.Children.Add(Wide(Glyph.More, "More", () => Ui.Go(More)));

        var bottom = Ui.Col();
        if (Waiting(waiting) is { } held) bottom.Children.Add(held);
        if (Where() is { } where) bottom.Children.Add(where);
        bottom.Children.Add(Ui.T("Cash the customer gives", 13, false, "FgDim").Margin(2, 4, 0, 5));
        bottom.Children.Add(Counter.Notes(total, v => Ui.Go(() => Counter.Cash(v))));
        bottom.Children.Add(pay);
        bottom.Children.Add(last);
        _side.Content = Ui.Grid("auto,auto,auto,*,auto", "", first.At(), About(item, free).At(1), title.At(2), quick.At(3), bottom.At(4));
    }

    ((int Count, long Now) For, List<OpenOrderInfo> List)? _held;

    /// <summary>The one or two sales that were put on hold last: one touch goes on with it. The others are behind On hold; nobody waiting = nothing here.</summary>
    FrameworkElement? Waiting(int count)
    {
        // Read again only when it can have changed, not with every scan.
        if (_held?.For != (count, O.Id)) _held = ((count, O.Id), count == 0 ? [] : S.LastHeld(Ui.Main.ActualHeight is > 0 and < 850 ? 1 : 2, O.Id));
        var list = _held!.Value.List;
        if (list.Count == 0) return null;
        var col = Ui.Col(Ui.T("On hold", 13, false, "FgDim").Margin(2, 4, 0, 5));
        foreach (var o in list)
        {
            var name = Ui.T(o.Title, 14, true);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            var b = Ui.B(Ui.Grid("", "auto,*,auto", Ui.Icon(o.Locked ? Glyph.Lock : Glyph.Person, 16, "FgDim").Margin(0, 0, 10, 0),
                Ui.Col(name, Ui.T($"{o.Items} {(o.Items == 1 ? "item" : "items")}  ·  {OpenSalesPage.Ago(o.CreatedAt)}", 12, false, "FgDim")).At(0, 1), Ui.T(Ui.M(o.Total), 15, true).Margin(10, 0, 0, 0).At(0, 2)),
                () => Ui.Go(async () => { if (await OpenSalesPage.Take(o.Id)) Ui.Main.ToSale(); }), null, "Go on with this sale");
            b.Uid = "held";
            b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            (b.Height, b.MinWidth, b.Padding, b.Margin, b.Focusable) = (48, 0, new(12, 0, 12, 0), new(0, 0, 0, 5), false);
            col.Children.Add(b);
        }
        return col;
    }

    /// <summary>Takeaway or dine in when both are on, and the table.</summary>
    FrameworkElement? Where()
    {
        var tables = S.Service.DineInOn && S.Tables(true).Count > 0;
        if (!S.Service.ShowChoice && !tables) return null;
        var row = new UniformGrid { Rows = 1, Margin = new(0, 0, -5, 0) };
        void Add(string glyph, string text, Action go) { var b = Ui.B(Ui.Label(glyph, text, 14), go); b.Height = 42; b.MinWidth = 0; b.Margin = new(0, 0, 5, 5); b.Focusable = false; row.Children.Add(b); }
        if (S.Service.ShowChoice) Add(O.Service == ServiceType.DineIn ? Glyph.Dine : Glyph.Bag, ServiceRule.Label(O.Service), FlipService);
        if (tables) Add(Glyph.Dine, S.Tables(true).Any(t => t.Name == O.Number) ? O.Number : "Tables", () => Ui.Go(Table));
        return row;
    }

    async Task Table() { if (await Counter.Table(O)) Refresh(); }

    /// <summary>Everything that is needed only now and then.</summary>
    async Task More()
    {
        var item = Selected;
        var free = !O.Locked;
        var tiles = new UniformGrid { Columns = 4, Width = 660 };
        Action? chosen = null;
        void Add(string glyph, string text, string note, Action go, bool on = true, string? style = null)
        {
            var (a, b) = (Ui.T(text, 15, true), Ui.T(note, 11.5, wrap: true));
            a.HorizontalAlignment = b.HorizontalAlignment = HorizontalAlignment.Center;
            b.TextAlignment = TextAlignment.Center;
            b.Opacity = 0.75;
            // First this window closes, then the action may open its own.
            var x = Ui.B(Ui.Col(Ui.Icon(glyph, 21).Margin(0, 0, 0, 7), a, b.Margin(0, 3, 0, 0)), () => { chosen = go; Ui.Main.Finish(); }, style);
            x.Height = 108; x.MinWidth = 0; x.Margin = new(0, 0, 8, 8); x.Padding = new(6); x.IsEnabled = on;
            tiles.Children.Add(x);
        }
        var name = item == null ? "Choose an item first" : item.Name;
        // The tiles screen has Price, Comment and New sale on its top bar already; Menu is always at the top right.
        if (_easy)
        {
            Add(Glyph.Edit, "Change price", name, () => Ui.Go(Price), item is { Counts: true } && free);
            Add(Glyph.Comment, "Comment", name, () => Ui.Go(Comment), item is { State: ItemState.New } && free);
        }
        Add(Glyph.Search, "Price check", "See a price without selling (F6)", () => Ui.Go(PriceCheck));
        if (_easy) Add(Glyph.Add, "New sale", "Start with an empty list (F8)", () => Ui.Go(NewSale));
        if (_easy) Add(Glyph.Rename, "Sale name", "A name or number for this sale", () => Ui.Go(OrderNumber));
        Add(Glyph.Transfer, "Move items", "To another sale (F7)", () => Ui.Go(Transfer), O.HasItems && free);
        Add(Glyph.Doc, "Quotation", "Write this sale down as an offer on A4", () => Ui.Go(() => QuotesView.FromSale(O)), O.HasItems);
        Add(O.Locked ? Glyph.Unlock : Glyph.Lock, O.Locked ? "Unlock" : "Lock", O.Locked ? "A manager allows it" : "Put it aside; only a manager unlocks it", () => Ui.Go(ToggleLock), O.HasItems);
        Add(Glyph.Cash, "Cash in / out", "Money put in or taken out", () => Ui.Go(Dialogs.CashInOut));
        if (S.Flag("drawer.on")) Add(Glyph.Drawer, "Open drawer", "Without a sale (F11)", () => Ui.Go(Counter.OpenDrawer));
        Add(Glyph.Clock, "End of day", "Count and close the register", () => Ui.Main.Show(new EndOfDayPage()));
        if (await Ui.Main.Ask("More", tiles, () => { }, "Close", cancelText: null)) chosen?.Invoke();
    }

    internal Task MoreForShots() => More();
    internal Task AddForShots(Product p) => AddProduct(p);

    public async Task PriceCheck() { if (await Counter.PriceCheck() is { } p) await AddProduct(p); }

    /// <summary>The number in a row, with − and + beside it while the item is not saved yet.</summary>
    FrameworkElement Stepper(OrderItem i)
    {
        Button Key(object text, Action go, double width, string tip)
        {
            var b = Ui.B(text, go, null, tip);
            b.Width = width; b.Height = 38; b.MinWidth = 0; b.Padding = new(2, 0, 2, 0); b.Focusable = false;
            return b;
        }
        var row = Ui.Row(
            Key(Ui.Icon(Glyph.Minus, 13), () => Step(i, -Money.One), 40, "One less"),
            Typed(Key(Ui.T(Ui.Q(i.Qty) + (i.AllowFraction ? " " + i.Unit : ""), 16, true), () => TypeQty(i), 76, "Click to type the quantity"), i, _qtyCells, () => { }, "", true),
            Key(Ui.Icon(Glyph.Add, 13), () => Step(i, Money.One), 40, "One more"));
        row.HorizontalAlignment = HorizontalAlignment.Right;
        return row;
    }

    void Choose(OrderItem i) => _items.SelectedItem = _items.Items.Cast<ListBoxItem>().FirstOrDefault(r => r.Tag == i);

    void Step(OrderItem i, long by)
    {
        if (i.Qty + by <= 0) { Choose(i); Ui.Go(Delete); return; }
        O.SetQty(i, i.Qty + by);
        Refresh(i);
        _search.Focus();
    }
}
