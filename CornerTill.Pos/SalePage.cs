using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using CornerTill.Core;

namespace CornerTill.Pos;

/// <summary>
/// The sale screen, in two layouts over the same actions and keys. Standard: scan or type, the list fills the
/// window, buttons on the right. Visual: order on the left, product tiles on the right.
/// </summary>
partial class SalePage : Page
{
    readonly bool _standard = S.Setting("layout.sale") != "visual";
    readonly bool _easy = S.Setting("layout.sale") != "visual" && S.Flag("layout.easy");
    readonly ListBox _live = new() { VerticalAlignment = VerticalAlignment.Top, MaxHeight = 430, Visibility = Visibility.Collapsed, Focusable = false };
    readonly ContentControl _side = new() { Focusable = false };
    static Shop S => Ui.Shop;
    static Order O => Ui.Order;

    readonly List<Product> _products = S.Products(true);
    readonly List<ProductGroup> _groups = S.Groups();
    readonly WrapPanel _bar = new();
    readonly ListBox _items = new() { BorderThickness = new(0, 1, 0, 1) };
    readonly ContentControl _totals = new() { Focusable = false };
    readonly Grid _top = new(), _under = new() { Margin = new(0, 5, 0, 0) };
    readonly UniformGrid _tiles = new();
    readonly Grid _none = new() { IsHitTestVisible = false };
    readonly TextBlock _pageText = Ui.T("", 16);
    readonly TextBox _search = new() { FontSize = 16, BorderThickness = new(0), Height = 49, Padding = new(12, 5, 6, 5) };
    long? _group;
    int _page;
    long _nextQty;
    string _searchIn = "all";

    public SalePage()
    {
        Focusable = false;
        _items.Res(BackgroundProperty, "BgDark");
        _items.SelectionChanged += (_, _) => RefreshButtons();
        _items.Focusable = false;
        _search.Tag = "Search products by name, code or barcode";
        if (_standard) BuildStandard(); else BuildVisual();
        Refresh();
        if (!_standard) Tiles();
        Loaded += (_, _) => _search.Focus();
    }

    RadioButton[] Kinds() => [Kind("all", Glyph.Star, "All fields"), Kind("barcode", Glyph.Scan, "Barcode"), Kind("code", Glyph.Hash, "Product code"), Kind("name", Glyph.Font, "Product name")];

    /// <summary>Scan box on top, the list under it, every button on the right.</summary>
    void BuildStandard()
    {
        _search.Height = 46;
        _search.Res(BackgroundProperty, "Bg");
        _search.TextChanged += (_, _) => Live();
        // The simple screen always looks in all fields, so it needs no choice of where to search.
        var top = Ui.Panel(Ui.Grid("", "auto,auto,auto,*,auto,auto,auto,auto", _easy ? new StackPanel() : Ui.Row(Kinds()), Split().At(0, 1), Ui.Icon(Glyph.Search, 16, "FgDim").Margin(14, 0, 4, 0).At(0, 2), _search.At(0, 3),
            Ui.B(Ui.Icon(Glyph.X, 14), () => { _search.Clear(); _search.Focus(); }, "Flat", "Clear").At(0, 4),
            Ui.B(Ui.Icon(Glyph.Keyboard, 22), Ui.Main.ToggleKeyboard, "Flat", "On-screen keyboard").At(0, 5), Ui.ThemeButton().At(0, 6)), "Bg");
        if (_easy) ((Grid)top.Child).Children.Add(Ui.B(Ui.Label(Glyph.Menu, "Menu", 15, 20), Ui.Main.OpenMenu, "Flat", "All screens").At(0, 7));
        top.BorderThickness = new(0, 0, 0, 1);

        static TextBlock H(string text, int col, bool right)
        {
            var h = Ui.T(text, 14).Margin(12, 0, 12, 0).At(0, col);
            h.HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            return h;
        }
        var heads = Ui.Grid("", _easy ? "*,170,130,130" : "*,110,130,140", H("Product name", 0, false), H("Quantity", 1, true), H("Price", 2, true), H("Total", 3, true));
        if (_easy) ((TextBlock)heads.Children[1]).HorizontalAlignment = HorizontalAlignment.Center;
        heads.Height = 39;
        var headLine = new Border { Child = heads, BorderThickness = new(0, 0, 0, 2) }.Res(Border.BorderBrushProperty, "Accent").Res(Border.BackgroundProperty, "BgDark");
        _items.BorderThickness = new(0);
        _items.FontSize = 15;
        var list = Ui.Panel(Ui.Grid("auto,*", "", headLine.At(), _items.At(1), _none.At(1)), "BgDark");
        list.BorderThickness = new(1, 0, 1, 1);
        _totals.HorizontalAlignment = HorizontalAlignment.Right;
        _totals.MinWidth = 340;
        var sums = Ui.Panel(_totals, "Bg");
        sums.BorderThickness = new(1, 0, 1, 1);

        var split = new GridSplitter { Width = 6, HorizontalAlignment = HorizontalAlignment.Stretch, Background = System.Windows.Media.Brushes.Transparent, Focusable = false };
        var work = Ui.Grid("*,auto", $"*,auto,{Math.Clamp(S.Number("layout.rightWidth"), 380, 800)}", list.At(), sums.At(1), split.At(0, 1, 2), _side.Margin(0, 5, 0, 0).At(0, 2, 2));
        work.ColumnDefinitions[2].MinWidth = 380;
        work.ColumnDefinitions[2].MaxWidth = 800;
        split.DragCompleted += (_, _) => S.Set("layout.rightWidth", ((int)work.ColumnDefinitions[2].ActualWidth).ToString());
        _live.Res(BorderBrushProperty, "Accent");
        _live.Margin = new(_easy ? 10 : 212, -1, _easy ? 300 : 110, 0);
        _live.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (ItemsControl.ContainerFromElement(_live, (DependencyObject)e.OriginalSource) is ListBoxItem) Ui.Go(AddLive);
        };
        Content = Ui.Grid("auto,*", "", top.At(), work.Margin(5, 0, 5, 5).At(1), _live.At(1));
    }

    /// <summary>The drop-down of products that match what is typed.</summary>
    void Live()
    {
        _live.Items.Clear();
        var q = _search.Text.Trim();
        var found = q == "" ? [] : Found().Take(12).ToList();
        foreach (var p in found)
        {
            var left = p.IsDeal ? Counter.Contents(p) : p.IsService ? "" : $"{Ui.Q(S.StockOf(p.Id))} in stock";
            Row(p, null, Ui.T(p.Name, 15, true), left);
            // Its cartons and boxes right under it, each with its own price.
            foreach (var k in p.Packs) Row(p, k, Ui.T(k.Label, 14).Margin(22, 0, 0, 0), "");
        }
        void Row(Product p, ProductPack? k, FrameworkElement name, string left) => _live.Items.Add(new ListBoxItem
        {
            Tag = (p, k), Focusable = false, Padding = new(10, 7, 10, 7),
            Content = Ui.Grid("", "*,auto,110", name, Ui.T(left, 12).Margin(10, 0, 10, 0).At(0, 1), Right(Ui.T(Ui.M(p.PriceOf(k)), 15, true)).At(0, 2)),
        });
        if (_live.Items.Count > 0) _live.SelectedIndex = 0;
        _live.Visibility = _live.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    static TextBlock Right(TextBlock t) { t.HorizontalAlignment = HorizontalAlignment.Right; return t; }

    async Task AddLive()
    {
        if ((_live.SelectedItem as ListBoxItem)?.Tag is not (Product p, var k)) return;
        _search.Clear();
        await AddProduct(p, k as ProductPack);
    }

    /// <summary>The button block on the right of the standard layout.</summary>
    void Side()
    {
        if (_easy) { EasySide(); return; }
        var item = Selected;
        var free = !O.Locked;
        static UniformGrid Four() => new() { Columns = 4, Rows = 1, Margin = new(0, 0, -5, 0) };
        static Button K(string? key, string? glyph, string text, Action go, bool on = true, string? style = null)
        {
            var name = Ui.T(text, 12.5);
            name.HorizontalAlignment = HorizontalAlignment.Center;
            var head = glyph != null ? Ui.Icon(glyph, 18).Margin(0, 2, 0, 5) : Ui.T(key!, 17, true).Margin(0, 0, 0, 3);
            head.HorizontalAlignment = HorizontalAlignment.Center;
            var b = Ui.B(Ui.Col(head, name), go, style);
            b.MinWidth = 0; b.Height = 66; b.Margin = new(0, 0, 5, 5); b.Padding = new(3); b.IsEnabled = on; b.Focusable = false;
            if (key != null && glyph != null) b.ToolTip = key;
            return b;
        }

        var first = Four();
        first.Children.Add(K("Del", Glyph.X, "Delete", () => Ui.Go(Delete), item is { Counts: true } && free));
        first.Children.Add(K("F3", null, "Search", () => { _search.Focus(); _search.SelectAll(); }));
        first.Children.Add(K("F4", null, _nextQty > 0 ? $"Quantity ({Ui.Q(_nextQty)})" : "Quantity", () => Ui.Go(Quantity), free));
        first.Children.Add(K("F8", null, "New sale", () => Ui.Go(NewSale)));

        var pays = new StackPanel();
        foreach (var t in S.PaymentTypes(true))
        {
            var b = Ui.B(Ui.Grid("", "50,*,auto", Ui.T(t.Shortcut, 12, true, "FgDim"), Ui.T(t.Name, 16).At(0, 1), Ui.Icon(t.ChangeAllowed ? Glyph.Cash : t.MarkAsPaid ? Glyph.Card : Glyph.People, 16, "FgDim").At(0, 2)), () => Ui.Go(() => QuickPay(t)));
            b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            b.Height = 50; b.Margin = new(0, 0, 0, 5); b.IsEnabled = O.HasItems; b.Focusable = false;
            pays.Children.Add(b);
        }

        var about = About(item, free);

        var second = Four();
        second.Children.Add(K("F2", null, "Discount", () => Ui.Go(Discount), O.HasItems && free));
        second.Children.Add(K(null, Glyph.Edit, "Price", () => Ui.Go(Price), item is { Counts: true } && free));
        second.Children.Add(K(null, Glyph.Comment, "Comment", () => Ui.Go(Comment), item is { State: ItemState.New } && free));
        second.Children.Add(K(null, Glyph.Person, "Customer", () => Ui.Go(Customer), free));

        var third = Ui.Grid("", "*,*,2*");
        third.Margin = new(0, 5, -5, 5);
        var save = F("F9", "Save sale", Save, O.NewItems > 0, O.NewItems);
        var sb = save as Button ?? (Button)((Grid)save).Children[0];
        sb.MinWidth = 0; sb.Height = 72; sb.Margin = new(0, 0, 5, 0); sb.Padding = new(3);
        third.Children.Add(save);
        var refund = K(null, Glyph.Refund, "Refund", () => Ui.Go(() => Dialogs.Refund()));
        refund.Height = 72; refund.Margin = new(0, 0, 5, 0);
        third.Children.Add(refund.At(0, 1));
        var pay = F("F10", "Payment", Pay, O.HasItems);
        var pb = (Button)pay;
        pb.Style = (Style)Application.Current.Resources["GreenButton"];
        pb.MinWidth = 0; pb.Height = 72; pb.Margin = new(0, 0, 5, 0);
        third.Children.Add(pay.At(0, 2));

        var last = Four();
        last.Children.Add(K(null, O.Locked ? Glyph.Unlock : Glyph.Lock, O.Locked ? "Unlock" : "Lock", () => { S.SetLocked(O, !O.Locked); Refresh(); }, O.HasItems));
        last.Children.Add(K("F7", null, "Transfer", () => Ui.Go(Transfer), O.HasItems && free));
        last.Children.Add(K(null, Glyph.Trash, "Void order", () => Ui.Go(VoidOrder), (O.Items.Count > 0 || O.Id != 0) && free, "RedButton"));
        last.Children.Add(K(null, Glyph.Menu, "Menu", Ui.Main.OpenMenu));

        var bottom = Ui.Col(second, third, last);
        if (Where() is { } where) bottom.Children.Insert(0, where);
        _side.Content = Ui.Grid("auto,auto,*,auto", "", first.At(), about.At(1),
            new ScrollViewer { Content = pays, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false }.At(2), bottom.At(3));
    }

    /// <summary>This sale in two lines: its number, the customer, and the chosen item's stock and packs.</summary>
    StackPanel About(OrderItem? item, bool free)
    {
        var about = new StackPanel { Margin = new(2, 4, 2, 8) };
        about.Children.Add(Ui.Grid("", "*,auto", Ui.T(O.Number == "" ? "New sale" : $"Sale {O.Number}", 15, true), Ui.T(O.Items.Count(i => i.Counts) is 1 ? "1 item" : $"{O.Items.Count(i => i.Counts)} items", 14, false, "FgDim").At(0, 1)));
        if (O.Customer is { } c) about.Children.Add(Ui.Grid("", "auto,*", Ui.Icon(Glyph.Person, 13, "Accent").Margin(0, 4, 8, 0),
            Ui.T(string.Join(" · ", new[] { c.Name, c.Phone, S.PointsOn ? $"{S.Points(c.Id)} points" : "" }.Where(x => x != "")), 14).Margin(0, 4, 0, 0).At(0, 1)));
        if (item is { Counts: true })
        {
            var p = ProductOf(item);
            if (p?.IsService != true || p.IsDeal)
                about.Children.Add(Ui.T($"{item.Name}: {(p == null ? Ui.Q(S.StockOf(item.ProductId)) + " in stock" : p.IsDeal ? Counter.Contents(p) : p.StockText(S.StockOf(p.Id)) + " in stock")}", 13, false, "FgDim", true).Margin(0, 4, 0, 0));
            if (p is { Packs.Count: > 0 } && item.State == ItemState.New && free)
            {
                var packs = new WrapPanel { Margin = new(0, 6, 0, 0) };
                foreach (var k in new ProductPack?[] { null }.Concat(p.Packs))
                {
                    var b = Ui.B(Ui.T(k?.Label ?? p.UnitName, 13), () => Refresh(O.SetPack(item, p, k)), IsPack(item, k) ? "GreenButton" : null, Ui.M(p.PriceOf(k)));
                    b.Height = 34; b.MinWidth = 0; b.Padding = new(12, 0, 12, 0); b.Margin = new(0, 0, 5, 5); b.Focusable = false;
                    packs.Children.Add(b);
                }
                about.Children.Add(packs);
            }
        }
        return about;
    }

    Product? ProductOf(OrderItem i) => _products.FirstOrDefault(p => p.Id == i.ProductId);
    static bool IsPack(OrderItem i, ProductPack? k) => k == null ? !i.IsPack : i.IsPack && i.Unit == k.Label;

    /// <summary>Piece, box or carton for the item that is selected.</summary>
    async Task ChoosePack()
    {
        var i = NeedItem();
        var p = ProductOf(i) ?? throw new ShopException("This product is no longer for sale.");
        var list = new ListBox { Width = 420 };
        foreach (var k in new ProductPack?[] { null }.Concat(p.Packs))
            list.Items.Add(new ListBoxItem { Tag = k, IsSelected = IsPack(i, k), Padding = new(12, 11, 12, 11), Content = Ui.Grid("", "*,auto", Ui.T(k?.Label ?? (p.UnitName == "" ? "Single" : p.UnitName), 16, true), Ui.T(Ui.M(p.PriceOf(k)), 16).At(0, 1)) });
        if (await Ui.Main.Ask("Pack of " + p.Name, list, () => { }, "OK")) Refresh(O.SetPack(i, p, (ProductPack?)((ListBoxItem)list.SelectedItem).Tag));
    }

    void FlipService()
    {
        O.NotLocked();
        O.Service = O.Service == ServiceType.DineIn ? ServiceType.Takeaway : ServiceType.DineIn;
        RefreshButtons();
    }

    /// <summary>Buttons along the top, tiles on the right.</summary>
    void BuildVisual()
    {
        _tiles.Columns = Math.Clamp(S.Number("grid.columns"), 2, 10);
        _tiles.Rows = Math.Clamp(S.Number("grid.rows"), 2, 10);
        var left = Ui.Panel(Ui.Grid("auto,*,auto,auto", "", _top.At(), _items.At(1), _totals.At(2), _under.At(3)), "Bg", pad: 5);
        left.BorderThickness = new(1);

        // ---- products, right
        _search.TextChanged += (_, _) => { _page = 0; Tiles(); };
        var searchRow = Ui.Panel(Ui.Grid("", "auto,auto,*,auto,auto", Ui.Row(Kinds()), Split().At(0, 1), _search.At(0, 2),
            Ui.B(Ui.Icon(Glyph.X, 14), () => { _search.Clear(); _search.Focus(); }, "Flat", "Clear").At(0, 3),
            Ui.B(Ui.Icon(Glyph.Keyboard, 22), Ui.Main.ToggleKeyboard, "Flat", "On-screen keyboard").At(0, 4)));
        var nav = Ui.Grid("", "*,auto", _pageText.Margin(8, 0, 0, 0), Ui.Row(
            Nav(Glyph.Home, "Home", () => { _group = null; _page = 0; _search.Clear(); Tiles(); }), Nav(Glyph.First, "First", () => Go(0)), Nav(Glyph.Left, "Previous", () => Go(_page - 1)),
            Nav(Glyph.Right, "Next", () => Go(_page + 1)), Nav(Glyph.Last, "Last", () => Go(int.MaxValue))).At(0, 1));
        nav.Height = 44;
        var right = Ui.Grid("51,*,auto", "", searchRow.At(), Ui.Panel(Ui.Grid("", "", _tiles, _none), "BgDark", pad: 2).At(1), nav.At(2));

        // ---- frame
        var split = new GridSplitter { Width = 6, HorizontalAlignment = HorizontalAlignment.Stretch, Background = System.Windows.Media.Brushes.Transparent, Focusable = false };
        var work = Ui.Grid("", $"{Math.Clamp(S.Number("layout.orderWidth"), 300, 800)},auto,*", left.At(), split.At(0, 1), right.At(0, 2));
        work.ColumnDefinitions[0].MinWidth = 300;
        work.ColumnDefinitions[0].MaxWidth = 800;
        split.DragCompleted += (_, _) => S.Set("layout.orderWidth", ((int)work.ColumnDefinitions[0].ActualWidth).ToString());
        var menu = Ui.B(Ui.Icon(Glyph.Menu, 24), Ui.Main.OpenMenu, "Flat", "Menu");
        menu.Height = 60; menu.Width = 70; menu.VerticalAlignment = VerticalAlignment.Top;
        var look = Ui.ThemeButton();
        look.Height = 60; look.VerticalAlignment = VerticalAlignment.Top;
        Content = Ui.Grid("auto,*", "", Ui.Grid("", "*,auto,auto", _bar, look.At(0, 1), menu.At(0, 2)).Margin(5, 5, 5, 0).At(), work.Margin(5, 2, 5, 5).At(1));
    }

    static Border Split() => new Border { Width = 1 }.Res(Border.BackgroundProperty, "Line");

    RadioButton Kind(string key, string glyph, string name)
    {
        var r = new RadioButton { Content = Ui.Icon(glyph, 17), GroupName = "kind", IsChecked = key == _searchIn, Width = 50, Height = 49, ToolTip = name };
        r.Checked += (_, _) =>
        {
            _searchIn = key;
            _search.Tag = key == "all" ? "Search products by name, code or barcode" : $"Search by {name.ToLower()}";
            if (_standard) Live(); else Tiles();
            _search.Focus();
        };
        return r;
    }

    static Button Nav(string glyph, string name, Action go) { var b = Ui.B(Ui.Icon(glyph, 17), go, "Flat", name); b.Width = 76; b.Height = 40; b.Focusable = false; return b; }

    // ------------------------------------------------------------- top buttons

    void RefreshButtons()
    {
        if (_standard) { Side(); return; }
        _bar.Children.Clear();
        void Add(string key, string glyph, string text, Action go, string? tip = null, bool on = true)
        {
            if (key != "" && !S.Flag("bar." + key)) return;
            var b = Ui.Big(glyph, text, go, tip);
            b.Focusable = false;
            b.IsEnabled = on;
            _bar.Children.Add(b);
        }
        var item = Selected;
        var free = !O.Locked;
        Add("search", Glyph.Search, "Search", () => _search.Focus(), "F3");
        Add("customer", Glyph.Person, O.Customer?.Name ?? "Customer", () => Ui.Go(Customer));
        Add("transfer", Glyph.Transfer, "Transfer", () => Ui.Go(Transfer), "F7", O.HasItems && free);
        Add("discount", Glyph.Tag, "Discount", () => Ui.Go(Discount), "F2", O.HasItems && free);
        Add("price", Glyph.Edit, "Price", () => Ui.Go(Price), null, item is { Counts: true } && free);
        Add("comment", Glyph.Comment, "Comment", () => Ui.Go(Comment), null, item is { State: ItemState.New } && free);
        if (item is { State: ItemState.New } && free && ProductOf(item) is { Packs.Count: > 0 }) Add("", Glyph.Box, "Pack", () => Ui.Go(ChoosePack), "Sell it as a piece, box or carton");
        Add("new", Glyph.Add, "New sale", () => Ui.Go(NewSale), "F8");
        Add("refund", Glyph.Refund, "Refund", () => Ui.Go(() => Dialogs.Refund()));
        // The choice is there only when both are switched on.
        if (S.Service.ShowChoice)
            Add("", O.Service == ServiceType.DineIn ? Glyph.Dine : Glyph.Bag, ServiceRule.Label(O.Service), FlipService, "Takeaway / dine in");
        if (S.Service.DineInOn && S.Tables(true).Count > 0) Add("", Glyph.Dine, "Tables", () => Ui.Go(Table));
        Add("", Glyph.More, "More", () => Ui.Go(More), "Price check, cash in and out, and the rest");
        _bar.Children.Add(new Border { Width = 1, Height = 60, Margin = new(5, 0, 10, 5) }.Res(Border.BackgroundProperty, "Line"));
        _bar.Children.Add(F("F9", "Save sale", Save, O.NewItems > 0, O.NewItems));
        _bar.Children.Add(F("F10", "Payment", Pay, O.HasItems));
        if (S.QuickPayment is { } quick) _bar.Children.Add(F("F12", quick.Name, () => Ui.Go(QuickPay), O.HasItems));
    }

    static FrameworkElement F(string key, string text, Action go, bool on, int badge = 0)
    {
        var k = Ui.T(key, 28, true);
        k.HorizontalAlignment = HorizontalAlignment.Center;
        k.LineHeight = 30; k.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        var t = Ui.T(text, 13);
        t.FontWeight = FontWeights.SemiBold;
        t.HorizontalAlignment = HorizontalAlignment.Center;
        var b = Ui.B(Ui.Col(k, t), go, "Big");
        b.MinWidth = 110;
        b.IsEnabled = on;
        b.Focusable = false;
        if (badge == 0) return b;
        var n = Ui.T(badge.ToString(), 12, true);
        n.HorizontalAlignment = HorizontalAlignment.Center;
        n.Foreground = System.Windows.Media.Brushes.White;
        var dot = new Border { Child = n, MinWidth = 22, Height = 22, CornerRadius = new(11), Padding = new(5, 0, 5, 0), Margin = new(0, 4, 10, 0),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false }.Res(Border.BackgroundProperty, "Red");
        return Ui.Grid("", "", b, dot);
    }

    // ------------------------------------------------------------------- order

    OrderItem? Selected => (_items.SelectedItem as ListBoxItem)?.Tag as OrderItem;

    public void Refresh(OrderItem? select = null)
    {
        select ??= Selected;
        S.Prepare(O); // this customer's prices and the running offers
        CustomerScreen.Show(O);
        _items.Items.Clear();
        foreach (var i in O.Items)
        {
            var row = _standard ? WideLine(i) : Line(i);
            _items.Items.Add(row);
            if (i == select) { _items.SelectedItem = row; row.Loaded += (_, _) => row.BringIntoView(); }
        }
        if (_standard) Empty(O.Items.Count == 0);
        else if (O.Items.Count == 0)
        {
            var empty = Ui.T("No items", 18, true, "FgDim");
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            _items.Items.Add(new ListBoxItem { Content = empty, IsHitTestVisible = false, Height = 260, VerticalContentAlignment = VerticalAlignment.Center, BorderThickness = new(0) });
        }
        _totals.Content = Totals(O.Totals);
        if (!_standard) { Top(); Under(); }
        RefreshButtons();
    }

    void Empty(bool show)
    {
        _none.Children.Clear();
        if (!show) return;
        var big = Ui.T("No items", 24, true);
        big.HorizontalAlignment = HorizontalAlignment.Center;
        var small = Ui.T("Scan a barcode, or type a product name, to add it to the sale", 16, false, "FgDim");
        small.HorizontalAlignment = HorizontalAlignment.Center;
        var col = Ui.Col(Ui.Icon(Glyph.Scan, 60, "FgDim").Margin(0, 0, 0, 14), big, small.Margin(0, 6, 0, 0));
        col.VerticalAlignment = VerticalAlignment.Center;
        _none.Children.Add(col);
    }

    ListBoxItem WideLine(OrderItem i)
    {
        var dead = i.State == ItemState.Voided;
        var icon = i.State switch
        {
            ItemState.Confirmed => Ui.Icon(Glyph.Lock, 12, "Success"),
            ItemState.Voided => Ui.Icon(Glyph.Minus, 12, "Danger"),
            _ => Ui.Icon(Glyph.Add, 12),
        };
        var name = Ui.T(i.NameAndPack, 15, false, dead ? "Danger" : null);
        name.FontWeight = FontWeights.SemiBold;
        if (dead) name.TextDecorations = TextDecorations.Strikethrough;
        var info = $"#{i.Round}   {i.Time:HH:mm}   SKU: {(i.Code == "" ? "---" : i.Code)}";
        var about = dead ? i.VoidReason : i.Comment;
        if (about != "") info += "   " + about;
        var small = Ui.T(info, 11);
        small.Opacity = 0.75;
        FrameworkElement under = i.OfferOff > 0 && !i.Discount.IsSet && !dead ? Ui.Row(Ui.T($"{i.OfferName}  −{Ui.M(i.OfferOff)}", 12, true, "Success").Margin(0, 0, 10, 0), small) : small;
        var text = Ui.Col(name, under);
        text.VerticalAlignment = VerticalAlignment.Center;
        static TextBlock Cell(string s, int col, bool bold) { var c = Right(Ui.T(s, 15, bold)).Margin(12, 0, 12, 0).At(0, col); return c; }
        var price = Ui.Row(Ui.T(i.Discount.IsSet ? i.Discount.ToString() : "", 12, true, "Success").Margin(0, 0, 8, 0), Ui.T(Ui.M(i.Price), 15));
        price.HorizontalAlignment = HorizontalAlignment.Right;
        price.Margin = new(0, 0, 12, 0);
        var qty = Cell(dead ? "" : Ui.Q(i.Qty) + (i.AllowFraction ? " " + i.Unit : ""), 1, true);
        var steps = _easy && i.State == ItemState.New && !O.Locked;
        var g = Ui.Grid("", _easy ? "32,*,170,130,130" : "32,*,110,130,140", icon, text.At(0, 1), steps ? Stepper(i).At(0, 2) : qty.At(0, 2), price.At(0, 3), Cell(dead ? "" : Ui.M(i.Total), 4, true));
        g.Height = _easy ? 52 : 46;
        return new() { Content = g, Tag = i, Padding = new(0), Focusable = false };
    }

    static ListBoxItem Line(OrderItem i)
    {
        var dead = i.State == ItemState.Voided;
        var icon = i.State switch
        {
            ItemState.Confirmed => Ui.Icon(Glyph.Lock, 12, "Success"),
            ItemState.Voided => Ui.Icon(Glyph.Minus, 12, "Danger"),
            _ => Ui.Icon(Glyph.Add, 12),
        };
        var name = Ui.T(i.NameAndPack, 14, true, dead ? "Danger" : null);
        if (dead) name.TextDecorations = TextDecorations.Strikethrough;
        var detail = Ui.Row(Ui.T($"#{i.Round}", 12).Margin(0, 0, 6, 0), Ui.T(i.Time.ToString("HH:mm"), 12).Margin(0, 0, 6, 0), Ui.T(Ui.M(i.Price), 12, true).Margin(0, 0, 6, 0));
        ((TextBlock)detail.Children[1]).Opacity = 0.7;
        if (i.Discount.IsSet) { detail.Children.Add(Ui.Icon(Glyph.Down, 10, "Success").Margin(0, 1, 3, 0)); detail.Children.Add(Ui.T(i.Discount.ToString(), 12).Margin(0, 0, 6, 0)); }
        else if (i.OfferOff > 0 && !dead) detail.Children.Add(Ui.T(i.OfferName, 12, true, "Success").Margin(0, 0, 6, 0));
        if (!dead && (i.Qty != Money.One || i.ItemDiscount > 0)) detail.Children.Add(Ui.T(Ui.M(i.Total), 12, true));
        var g = Ui.Grid("", "28,*,auto", icon, Ui.Col(name, detail).At(0, 1), Ui.T(dead ? "" : Ui.Q(i.Qty), 17, true).Margin(10, 0, 10, 0).At(0, 2));
        g.MinHeight = 48;
        var about = dead ? i.VoidReason : i.Comment;
        if (about != "") ((StackPanel)g.Children[1]).Children.Add(Ui.T(about, 12).Margin(0, 0, 0, 3));
        ((StackPanel)g.Children[1]).VerticalAlignment = VerticalAlignment.Center;
        return new() { Content = g, Tag = i, Padding = new(0), Focusable = false };
    }

    public static FrameworkElement Totals(OrderTotals t)
    {
        static Grid R(string label, TextBlock value, double size, bool bold) => Ui.Grid("", "*,auto", Ui.T(label, size, bold), value.At(0, 1));
        var col = new StackPanel { Margin = new(8, 6, 8, 6) };
        if (t.Discount > 0)
        {
            var was = Ui.T(Ui.M(t.BeforeDiscount), 13, false, "FgDim");
            was.TextDecorations = TextDecorations.Strikethrough;
            was.HorizontalAlignment = HorizontalAlignment.Right;
            col.Children.Add(Ui.Grid("", "*,auto", Ui.T($"Discount {Ui.M(t.Discount)}", 13, false, "Success"), was.At(0, 1)));
        }
        col.Children.Add(R("Subtotal", Ui.T(Ui.M(t.Subtotal), 18), 14, false));
        col.Children.Add(R("Tax", Ui.T(Ui.M(t.Tax), 18), 14, false));
        col.Children.Add(Ui.Line().Margin(0, 4, 0, 2));
        col.Children.Add(R("Total", Ui.T(Ui.M(t.Total), 26, true), 16, true));
        return col;
    }

    void Top()
    {
        _top.Children.Clear();
        _top.ColumnDefinitions.Clear();
        for (var i = 0; i < 3; i++) _top.ColumnDefinitions.Add(new());
        Button Put(object content, Action go, int col, string? tip = null)
        {
            var b = Ui.B(content, go, null, tip);
            b.Height = 40; b.Margin = new(col == 0 ? 0 : 5, 0, 0, 5); b.Padding = new(4, 0, 4, 0); b.Focusable = false;
            _top.Children.Add(b.At(0, col));
            return b;
        }
        var del = Put(Ui.Label(Glyph.X, "Delete", 14, 13), () => Ui.Go(Delete), 0, "Del");
        del.Res(BorderBrushProperty, "Red");
        Put(Ui.T(_nextQty > 0 ? $"Quantity ({Ui.Q(_nextQty)})" : "Quantity"), () => Ui.Go(Quantity), 1, "F4");
        Put(Ui.T(O.Number == "" ? "---" : O.Number, 16, true), () => Ui.Go(OrderNumber), 2, "Order number");
    }

    void Under()
    {
        _under.Children.Clear();
        _under.ColumnDefinitions.Clear();
        for (var i = 0; i < 3; i++) _under.ColumnDefinitions.Add(new());
        void Put(string glyph, string text, Action go, int col, bool on, string? style = null)
        {
            var t = Ui.T(text, 12);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            var b = Ui.B(Ui.Col(Ui.Icon(glyph, 17).Margin(0, 0, 0, 3), t), go, style);
            b.MinWidth = 0; b.Height = 54; b.Margin = new(col == 0 ? 0 : 5, 0, 0, 0); b.Padding = new(2); b.IsEnabled = on; b.Focusable = false;
            _under.Children.Add(b.At(0, col));
        }
        Put(Glyph.Trash, "Void order", () => Ui.Go(VoidOrder), 0, (O.Items.Count > 0 || O.Id != 0) && !O.Locked, "RedButton");
        Put(O.Locked ? Glyph.Unlock : Glyph.Lock, O.Locked ? "Unlock" : "Lock", () => { S.SetLocked(O, !O.Locked); Refresh(); }, 1, O.HasItems);
        Put(Glyph.Repeat, "Repeat round", () => { O.RepeatRound(S.Now); Refresh(O.Items[^1]); }, 2, O.LastRound > 0 && !O.Locked);
    }

    // ---------------------------------------------------------------- products

    List<Product> Found()
    {
        var q = _search.Text.Trim();
        bool Has(string s) => s.Contains(q, StringComparison.CurrentCultureIgnoreCase);
        return _products.Where(p => _searchIn switch
        {
            "barcode" => p.AllBarcodes.Any(Has), "code" => Has(p.Code), "name" => Has(p.Name),
            _ => Has(p.Name) || Has(p.Code) || p.AllBarcodes.Any(Has),
        }).ToList();
    }

    void Tiles()
    {
        _tiles.Children.Clear();
        _none.Children.Clear();
        var tiles = new List<Func<UIElement>>();
        var searching = _search.Text.Trim() != "";
        if (searching) tiles.AddRange(Found().Select(p => (Func<UIElement>)(() => Tile(p))));
        else
        {
            tiles.AddRange(_groups.Where(g => g.ParentId == _group).Select(g => (Func<UIElement>)(() => Tile(g))));
            tiles.AddRange(_products.Where(p => p.GroupId == _group).Select(p => (Func<UIElement>)(() => Tile(p))));
        }
        var here = !searching && _group != null ? _groups.FirstOrDefault(g => g.Id == _group) : null;
        // The "back" tile keeps its place on every page.
        var size = _tiles.Columns * _tiles.Rows - (here == null ? 0 : 1);
        var pages = Math.Max(1, (tiles.Count + size - 1) / size);
        _page = Math.Clamp(_page, 0, pages - 1);
        _pageText.Text = $"Page {_page + 1} / {pages}";
        if (here != null) _tiles.Children.Add(BackTile(here));
        foreach (var t in tiles.Skip(_page * size).Take(size)) _tiles.Children.Add(t());
        if (tiles.Count > 0 || here != null) return;
        var big = Ui.T(searching ? $"No results for \"{_search.Text.Trim()}\"" : "No products available", 24, true);
        big.HorizontalAlignment = HorizontalAlignment.Center;
        var small = Ui.T(searching ? "Please check your search and try again" : "Add products in Management to start selling", 16, false, "FgDim");
        small.HorizontalAlignment = HorizontalAlignment.Center;
        var col = Ui.Col(Ui.Icon(Glyph.Tag, 64, "Danger").Margin(0, 0, 0, 14), big, small.Margin(0, 6, 0, 0));
        col.VerticalAlignment = VerticalAlignment.Center;
        _none.Children.Add(col);
    }

    void Go(int page) { _page = page; Tiles(); }

    static TextBlock TileName(string name)
    {
        var t = Ui.T(name, 14, wrap: true);
        t.FontWeight = FontWeights.SemiBold;
        t.TextAlignment = TextAlignment.Center;
        t.TextTrimming = TextTrimming.CharacterEllipsis;
        t.MaxHeight = 58;
        return t;
    }

    static Button Colour(Button b, string colour)
    {
        if (colour != "") b.Background = Ui.Colour(colour); else b.Res(ForegroundProperty, "Fg");
        return b;
    }

    Button Tile(Product p)
    {
        var price = Ui.T(Ui.M(p.PriceWithTax) + (p.PriceChangeAllowed ? " *" : ""), 13);
        price.HorizontalAlignment = HorizontalAlignment.Center;
        return Colour(Ui.B(Ui.Grid("*,26", "", TileName(p.Name), price.At(1)), () => Ui.Go(() => AddProduct(p)), "Tile"), p.Color);
    }

    Button Tile(ProductGroup g)
    {
        var icon = Ui.Icon(Glyph.Folder, 18);
        icon.Opacity = 0.75;
        return Colour(Ui.B(Ui.Grid("*,26", "", TileName(g.Name), icon.At(1)), () => { _group = g.Id; _page = 0; Tiles(); }, "Tile"), g.Color);
    }

    Button BackTile(ProductGroup g)
    {
        var parent = _groups.FirstOrDefault(x => x.Id == g.ParentId);
        var name = Ui.T(g.Name, 13, true);
        name.HorizontalAlignment = HorizontalAlignment.Center;
        var b = Ui.B(Ui.Grid("auto,*,auto", "", Ui.T(parent?.Name ?? "Home", 12, false, "FgDim"), Ui.Icon(Glyph.Back, 26).At(1), name.Margin(0, 0, 0, 5).At(2)),
            () => { _group = g.ParentId; _page = 0; Tiles(); }, "Tile");
        return Colour(b.Res(BackgroundProperty, "Bg"), "");
    }

    async Task AddProduct(Product p, ProductPack? pack = null)
    {
        var part = p.AllowFraction && pack == null;
        O.NotLocked();
        if (!O.HasItems) await Counter.StartingCash();
        var age = Shop.AgeFor(p, _products);
        if (age > O.AgeChecked)
        {
            // The answer must be a person's: a scanner ends with Enter, and that lands on "Do not sell".
            var no = Ui.B("Do not sell it", () => Ui.Main.Finish(false));
            no.MinHeight = 40; no.Margin = new(0, 0, 8, 0);
            var ask = Ui.T($"{p.Name} is only for customers of {age} years or older.\n\nBorn on {S.Now.AddYears(-age):dd-MM-yyyy} or before?", 16, wrap: true);
            if (!await Ui.Main.Ask("Check the age", ask, () => { }, "Yes, old enough", focus: no, cancelText: null, extra: no)) return;
            O.AgeChecked = age;
        }
        var qty = _nextQty > 0 ? _nextQty : Money.TryParseQty(S.Setting("order.defaultQty"), out var d) && d > 0 ? d : Money.One;
        if (_nextQty == 0 && !p.UseDefaultQuantity && pack == null)
        {
            var typed = await Ui.Number("Quantity", "1", p.UnitName == "" ? p.Name : $"{p.Name} · {p.UnitName}");
            if (typed == null) return;
            qty = QtyOf(typed, part, p.Name);
        }
        else if (!part && qty % Money.One != 0) throw new ShopException($"{p.Name} is sold in whole numbers only.");
        _nextQty = 0;
        Refresh(O.Add(p, qty, S.Flag("order.rowPerItem"), S.Now, pack));
        if (_search.Text != "") _search.Clear();
        _search.Focus();
    }

    static long QtyOf(string text, bool fraction, string name)
    {
        if (!Money.TryParseQty(text, out var q) || q <= 0) throw new ShopException("Enter a valid quantity.");
        return fraction || q % Money.One == 0 ? q : throw new ShopException($"{name} is sold in whole numbers only.");
    }

    // ----------------------------------------------------------------- actions

    OrderItem NeedItem() => Selected ?? throw new ShopException("Select an item first.");

    async Task Quantity()
    {
        O.NotLocked();
        if (Selected is { State: ItemState.New } i)
        {
            var typed = await Ui.Number("Quantity", Ui.Q(i.Qty), i.NameAndPack);
            if (typed == null) return;
            O.SetQty(i, QtyOf(typed, i.AllowFraction, i.Name));
            Refresh(i);
            return;
        }
        var next = await Ui.Number("Quantity", "1", "For the next product you add");
        if (next == null) return;
        _nextQty = QtyOf(next, true, "");
        ShowNextQty();
    }

    void ShowNextQty() { if (_standard) Side(); else Top(); }

    async Task OrderNumber()
    {
        var box = Ui.Box(O.Number, "Number or name, for example Table 4", 320);
        if (await Ui.Main.Ask("Order number", box, () => S.SetOrderNumber(O, box.Text), focus: box)) Refresh();
    }

    async Task Delete()
    {
        O.NotLocked();
        var i = NeedItem();
        if (i.State == ItemState.Voided) throw new ShopException("This item is already voided.");
        if (i.State == ItemState.Confirmed && !await Counter.Allowed("void")) return;
        var reason = "";
        if (S.VoidNeedsReason(i))
        {
            if (await Dialogs.VoidReason($"Enter or select void reason for voiding \"{i.Name}\"") is not { } r) return;
            reason = r;
        }
        var at = O.Items.IndexOf(i);
        S.VoidItem(O, i, reason);
        Refresh(O.Items.Contains(i) ? i : O.Items.ElementAtOrDefault(Math.Min(at, O.Items.Count - 1)));
    }

    async Task VoidOrder()
    {
        if (O.Id != 0 && !await Counter.Allowed("void")) return;
        var reason = "";
        if (S.VoidOrderNeedsReason(O))
        {
            if (await Dialogs.VoidReason("Enter or select void reason for voiding items") is not { } r) return;
            reason = r;
        }
        else if (!await Ui.Confirm("Void order", "Remove all items from this sale?", "Void order", true)) return;
        S.VoidOrder(O, reason);
        Ui.Main.NewSale();
        Ui.Main.Toast("Order voided");
    }

    async Task Customer()
    {
        O.NotLocked();
        if (await Dialogs.ChooseCustomer(O)) Refresh();
    }

    async Task Discount() { O.NotLocked(); if (await Dialogs.Discount(O, Selected)) Refresh(); }

    async Task Price()
    {
        var i = NeedItem();
        if (!i.PriceChangeAllowed) throw new ShopException($"Price change is not allowed for \"{i.Name}\".");
        if (!await Counter.Allowed("price")) return;
        if (await Ui.Number("Price", (i.Price / 100m).ToString("0.##"), i.Name) is not { } typed) return;
        O.SetPrice(i, Ui.Amount(typed));
        Refresh(i);
    }

    async Task Comment()
    {
        var i = NeedItem();
        if (await Dialogs.Comment(i, _products.FirstOrDefault(p => p.Id == i.ProductId)?.Comments ?? [])) Refresh(i);
    }

    async Task Transfer() { if (await Dialogs.Transfer(O)) { if (O.HasItems) Refresh(); else Ui.Main.NewSale(); } }

    async Task NewSale() { if (await Dialogs.LeaveSale()) Ui.Main.NewSale(); }

    void Save()
    {
        if (O.NewItems == 0) throw new ShopException("There are no new items to save.");
        Counter.Saving(O, () => S.SaveOrder(O));
        var n = O.Number;
        Ui.Main.NewSale();
        Ui.Main.Toast(_easy ? $"Sale {n} is on hold. Press On hold to open it again." : $"Sale {n} saved. Find it under View open sales.");
    }

    void Pay()
    {
        if (!O.HasItems) throw new ShopException("There are no items to pay.");
        Ui.Main.Show(new PaymentPage());
    }

    Task QuickPay() => QuickPay(S.QuickPayment ?? throw new ShopException("No quick payment type is set."));

    async Task QuickPay(PaymentType type)
    {
        if (!O.HasItems) throw new ShopException("There are no items to pay.");
        if (type.CustomerRequired && O.Customer == null && !await Dialogs.ChooseCustomer(O)) return;
        S.Prepare(O);
        var total = O.Totals.Total;
        if (S.Flag("payment.quickConfirm") && !await Ui.Confirm(type.Name, $"Close this sale with {type.Name}?\n\nTotal: {Ui.M(total)}", "Confirm")) return;
        await Counter.Sell(O, [new(type, total)]);
    }

    // -------------------------------------------------------------------- keys

    public override bool OnKey(Key k)
    {
        switch (k)
        {
            case Key.F2: if (O.HasItems) Ui.Go(Discount); return true;
            case Key.F3: _search.Focus(); _search.SelectAll(); return true;
            case Key.F4: Ui.Go(Quantity); return true;
            case Key.F6: Ui.Go(PriceCheck); return true;
            case Key.F11: Ui.Go(Counter.OpenDrawer); return true;
            case Key.F7: if (O.HasItems) Ui.Go(Transfer); return true;
            case Key.F8: Ui.Go(NewSale); return true;
            case Key.F9: Save(); return true;
            case Key.F10: Pay(); return true;
            case Key.F12: Ui.Go(QuickPay); return true;
            case Key.Delete when _search.Text == "": Ui.Go(Delete); return true;
            case Key.Escape: if (_search.Text != "") _search.Clear(); else { _items.SelectedItem = null; _nextQty = 0; ShowNextQty(); } return true;
            case Key.Up or Key.Down when _live.IsVisible:
                _live.SelectedIndex = Math.Clamp(_live.SelectedIndex + (k == Key.Up ? -1 : 1), 0, _live.Items.Count - 1);
                return true;
            case Key.Up or Key.Down when O.Items.Count > 0:
                _items.SelectedIndex = Math.Clamp(_items.SelectedIndex + (k == Key.Up ? -1 : 1), 0, O.Items.Count - 1);
                (_items.SelectedItem as ListBoxItem)?.BringIntoView();
                return true;
            case Key.Enter when _search.Text.Trim() != "": Ui.Go(EnterSearch); return true;
            default: return false;
        }
    }

    /// <summary>A scanner types the code and presses Enter, so an exact barcode or code goes first.</summary>
    async Task EnterSearch()
    {
        var q = _search.Text.Trim();
        var found = Found();
        if (_products.FirstOrDefault(p => p.PackByBarcode(q) != null) is { } whole) { _search.Clear(); await AddProduct(whole, whole.PackByBarcode(q)); return; }
        var exact = _products.FirstOrDefault(p => p.Barcodes.Contains(q)) ?? _products.FirstOrDefault(p => p.Code.Equals(q, StringComparison.CurrentCultureIgnoreCase));
        // A label from the scale holds the product and its weight; a loyalty card holds the customer.
        if (exact == null && S.Weighed(q, _products) is { } weighed) { _search.Clear(); _nextQty = weighed.Qty; await AddProduct(weighed.Product); return; }
        if (exact == null && S.CustomerByCard(q) is { } member) { _search.Clear(); O.NotLocked(); Dialogs.SetCustomer(O, member); Refresh(); Ui.Main.Toast($"Customer: {member.Name}"); return; }
        if (exact == null && _live.IsVisible) { await AddLive(); return; }
        var hit = exact ?? (found.Count == 1 ? found[0] : null);
        if (hit != null) { _search.Clear(); await AddProduct(hit); return; }
        if (found.Count > 0) return;
        // A receipt was scanned: something is coming back.
        if (S.SaleByReceiptCode(q) is { } bill) { _search.Clear(); await Dialogs.Refund(bill); return; }
        if (S.Flag("sound")) System.Media.SystemSounds.Hand.Play();
        _search.SelectAll();
        // A new barcode: a manager can add the product on the spot.
        if (S.CurrentUser.IsManager && q.Length >= 6 && q.All(char.IsAsciiDigit)
            && await Ui.Confirm("Barcode not found", $"No product has the barcode {q}.\n\nAdd a new product with it?", "New product"))
        {
            var made = new Product { Code = S.NextProductCode(), Barcodes = [q] };
            if (!await Forms.Product(made)) return;
            Ui.Main.ToSale();
            await Ui.Main.Sale!.AddProduct(S.Products().First(x => x.Id == made.Id));
            return;
        }
        throw new ShopException($"No results for \"{q}\"");
    }

    /// <summary>Typing (or scanning) anywhere goes to the search box.</summary>
    public override void OnText(TextCompositionEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox || string.IsNullOrWhiteSpace(e.Text) || char.IsControl(e.Text[0])) return;
        _search.Text += e.Text;
        _search.CaretIndex = _search.Text.Length;
        _search.Focus();
        e.Handled = true;
    }

    internal void Open(string group) { _group = _groups.FirstOrDefault(g => g.Name == group)?.Id; _page = 0; Tiles(); }
}