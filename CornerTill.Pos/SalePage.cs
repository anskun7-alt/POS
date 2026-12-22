using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using CornerTill.Core;

namespace CornerTill.Pos;

/// <summary>
/// The sale screen, in three layouts over the same actions and keys. Simple: few big buttons. Classic: scan or type,
/// the list fills the window, every button on the right. Visual: order on the left, product tiles on the right.
/// </summary>
partial class SalePage : Page
{
    readonly bool _standard = S.Layout != "visual";
    readonly bool _easy = S.Layout == "easy";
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
    /// <summary>A strip over the list while the sale on the screen is locked.</summary>
    readonly ContentControl _lockBar = new() { Focusable = false };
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
        _items.SelectionChanged += (_, _) => { if (!_filling) RefreshButtons(); };
        _items.Focusable = false;
        _search.Tag = "Search products by name, code or barcode";
        if (_standard) BuildStandard(); else BuildVisual();
        Refresh();
        if (!_standard) Tiles();
        _look.Tick += (_, _) => LookNow();
        Unloaded += (_, _) => _look.Stop();
        Loaded += (_, _) => _search.Focus();
    }

    RadioButton[] Kinds() => [Kind("all", Glyph.Star, "All fields"), Kind("barcode", Glyph.Scan, "Barcode"), Kind("code", Glyph.Hash, "Product code"), Kind("name", Glyph.Font, "Product name")];

    /// <summary>Scan box on top, the list under it, every button on the right.</summary>
    void BuildStandard()
    {
        _search.Height = 46;
        _search.Res(BackgroundProperty, "Bg");
        _search.TextChanged += (_, _) => Typing();
        // The simple screen always looks in all fields, so it needs no choice of where to search.
        var top = Ui.Panel(Ui.Grid("", "auto,auto,auto,*,auto,auto,auto,auto", _easy ? new StackPanel() : Ui.Row(Kinds()), Split().At(0, 1), Ui.Icon(Glyph.Search, 16, "FgDim").Margin(14, 0, 4, 0).At(0, 2), _search.At(0, 3),
            Ui.B(Ui.Icon(Glyph.X, 14), () => { _search.Clear(); _search.Focus(); }, "Flat", "Clear").At(0, 4),
            Ui.Row(Bare(Glyph.Keyboard, "Keyboard", Ui.Main.ToggleKeyboard, "Letters on the screen, for a touch screen"), Bare(Glyph.Layout, "Layout", () => Ui.Go(LayoutChoice.Ask), "Simple, classic, or product tiles")).At(0, 5), Ui.ThemeButton().At(0, 6)), "Bg");
        var menu = Bare(Glyph.Menu, "Menu", Ui.Main.OpenMenu, "All screens");
        menu.Uid = "menu";
        ((Grid)top.Child).Children.Add(menu.At(0, 7));
        top.Uid = "scan";
        top.BorderThickness = new(0, 0, 0, 1);

        static TextBlock H(string text, int col, bool right)
        {
            var h = Ui.T(text, 14).Margin(12, 0, 12, 0).At(0, col);
            h.HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            return h;
        }
        var heads = Ui.Grid("", "*," + Cols, H("Product name", 0, false), H("Quantity", 1, true), H("Price", 2, true), H("Total", 3, true));
        if (_easy) ((TextBlock)heads.Children[1]).HorizontalAlignment = HorizontalAlignment.Center;
        heads.Height = 39;
        var headLine = new Border { Child = heads, BorderThickness = new(0, 0, 0, 2) }.Res(Border.BorderBrushProperty, "Accent").Res(Border.BackgroundProperty, "BgDark");
        _items.BorderThickness = new(0);
        _items.FontSize = 15;
        var list = Ui.Panel(Ui.Grid("auto,auto,*", "", headLine.At(), _lockBar.At(1), _items.At(2), _none.At(2)), "BgDark");
        list.BorderThickness = new(1, 0, 1, 1);
        _totals.HorizontalAlignment = HorizontalAlignment.Right;
        _totals.MinWidth = 340;
        var sums = Ui.Panel(_totals, "Bg");
        sums.BorderThickness = new(1, 0, 1, 1);

        var split = Ui.Splitter();
        var work = Ui.Grid("*,auto", $"*,auto,{(Narrow ? 366 : Math.Clamp(S.Number("layout.rightWidth"), 380, 800))}", list.At(), sums.At(1), split.At(0, 1, 2), _side.Margin(0, 5, 0, 0).At(0, 2, 2));
        work.ColumnDefinitions[2].MinWidth = 366;
        work.ColumnDefinitions[2].MaxWidth = 800;
        split.DragCompleted += (_, _) => { if (!Narrow) S.Set("layout.rightWidth", ((int)work.ColumnDefinitions[2].ActualWidth).ToString()); };
        _live.Res(BorderBrushProperty, "Accent");
        _live.Margin = new(_easy ? 10 : 212, -1, _easy ? 300 : 110, 0);
        _live.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (ItemsControl.ContainerFromElement(_live, (DependencyObject)e.OriginalSource) is ListBoxItem) Ui.Go(AddLive);
        };
        Content = Ui.Grid("auto,*", "", top.At(), work.Margin(5, 0, 5, 5).At(1), _live.At(1));
    }

    readonly System.Windows.Threading.DispatcherTimer _look = new() { Interval = TimeSpan.FromMilliseconds(130) };
    string _looked = "";

    /// <summary>
    /// The list is looked up when the typing rests for a moment. A scanner never rests, so a scan does not search all products
    /// thirteen times and nothing flickers; an emptied box closes the list at once.
    /// </summary>
    void Typing()
    {
        _look.Stop();
        if (_search.Text.Trim() == "") LookNow(); else _look.Start();
    }

    void LookNow()
    {
        _look.Stop();
        var q = _search.Text.Trim();
        if (q == _looked) return;
        _looked = q;
        if (_standard) Live(); else { _page = 0; Tiles(); }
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

    static Button Bare(string glyph, string text, Action go, string tip) { var b = Ui.B(Ui.Label(glyph, text, 14, 17), go, "Flat", tip); b.Focusable = false; b.Height = 46; return b; }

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
        first.Children.Add(K("Del", Glyph.X, "Remove", () => Ui.Go(Delete), item is { Counts: true } && free));
        first.Children.Add(K("F3", null, "Search", () => { _search.Focus(); _search.SelectAll(); }));
        first.Children.Add(K("F4", null, _nextQty > 0 ? $"Quantity ({Ui.Q(_nextQty)})" : "Quantity", () => Ui.Go(Quantity), free));
        first.Children.Add(K("F8", null, "New sale", () => Ui.Go(NewSale)));

        // One touch closes the sale with that type; F10 Payment is for paid amounts, change and two ways.
        var pays = new StackPanel();
        pays.Children.Add(Ui.T("Quick pay: one touch closes the sale", 13, false, "FgDim").Margin(2, 0, 0, 5));
        foreach (var t in S.PaymentTypes(true))
        {
            var b = Ui.B(Ui.Grid("", "50,*,auto", Ui.T(t.Shortcut, 12, true, "FgDim"), Ui.T(t.Name, 16).At(0, 1), Ui.Icon(PaymentPage.TypeIcon(t), 16, "FgDim").At(0, 2)), () => Ui.Go(() => QuickPay(t)));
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
        var save = F("F9", "Hold", Save, O.NewItems > 0, O.NewItems);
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
        // Menu is at the top right, as on the other screens, so the last place is for the sales that wait.
        var waiting = S.OpenOrderCount;
        last.Children.Add(K(null, O.Locked ? Glyph.Unlock : Glyph.Lock, O.Locked ? "Unlock" : "Lock", () => Ui.Go(ToggleLock), O.HasItems));
        last.Children.Add(K("F7", Glyph.Transfer, "Move items", () => Ui.Go(Transfer), O.HasItems && free));
        last.Children.Add(K("F5", Glyph.Doc, waiting > 0 ? $"On hold ({waiting})" : "On hold", () => Ui.Main.Show(new OpenSalesPage()), waiting > 0));
        last.Children.Add(K(null, Glyph.Trash, "Cancel sale", () => Ui.Go(VoidOrder), (O.Items.Count > 0 || O.Id != 0) && free, "RedButton"));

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
        var left = Ui.Panel(Ui.Grid("auto,auto,*,auto,auto", "", _top.At(), _lockBar.At(1), _items.At(2), _totals.At(3), _under.At(4)), "Bg", pad: 5);
        left.BorderThickness = new(1);

        // ---- products, right
        _search.TextChanged += (_, _) => Typing();
        var searchRow = Ui.Panel(Ui.Grid("", "auto,auto,*,auto,auto", Ui.Row(Kinds()), Split().At(0, 1), _search.At(0, 2),
            Ui.B(Ui.Icon(Glyph.X, 14), () => { _search.Clear(); _search.Focus(); }, "Flat", "Clear").At(0, 3),
            Bare(Glyph.Keyboard, "Keyboard", Ui.Main.ToggleKeyboard, "Letters on the screen, for a touch screen").At(0, 4)));
        searchRow.Uid = "scan";
        var nav = Ui.Grid("", "*,auto", _pageText.Margin(8, 0, 0, 0), Ui.Row(
            Nav(Glyph.Home, "Home", () => { _group = null; _page = 0; _search.Clear(); Tiles(); }), Nav(Glyph.First, "First", () => Go(0)), Nav(Glyph.Left, "Previous", () => Go(_page - 1)),
            Nav(Glyph.Right, "Next", () => Go(_page + 1)), Nav(Glyph.Last, "Last", () => Go(int.MaxValue))).At(0, 1));
        nav.Height = 44;
        var right = Ui.Grid("51,*,auto", "", searchRow.At(), Ui.Panel(Ui.Grid("", "", _tiles, _none), "BgDark", pad: 2).At(1), nav.At(2));

        // ---- frame
        var split = Ui.Splitter();
        var work = Ui.Grid("", $"{Math.Clamp(S.Number("layout.orderWidth"), 300, 800)},auto,*", left.At(), split.At(0, 1), right.At(0, 2));
        work.ColumnDefinitions[0].MinWidth = 300;
        work.ColumnDefinitions[0].MaxWidth = 800;
        split.DragCompleted += (_, _) => S.Set("layout.orderWidth", ((int)work.ColumnDefinitions[0].ActualWidth).ToString());
        var menu = Ui.B(Ui.Stacked(Glyph.Menu, "Menu"), Ui.Main.OpenMenu, "Flat", "All screens");
        menu.Height = 60; menu.Width = 66; menu.Padding = new(0); menu.VerticalAlignment = VerticalAlignment.Top; menu.Focusable = false; menu.Uid = "menu";
        var layout = Ui.B(Ui.Stacked(Glyph.Layout, "Layout"), () => Ui.Go(LayoutChoice.Ask), "Flat", "Simple, classic, or product tiles");
        layout.Focusable = false; layout.Height = 60; layout.Width = 66; layout.Padding = new(0); layout.VerticalAlignment = VerticalAlignment.Top;
        var look = Ui.ThemeButton(true);
        look.Width = 66; look.Padding = new(0); look.Height = 60; look.VerticalAlignment = VerticalAlignment.Top;
        Content = Ui.Grid("auto,*", "", Ui.Grid("", "*,auto,auto,auto", _bar, layout.At(0, 1), look.At(0, 2), menu.At(0, 3)).Margin(5, 5, 5, 0).At(), work.Margin(5, 2, 5, 5).At(1));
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
            b.MinWidth = 76; b.Padding = new(5, 4, 5, 4); // all of them in one row on a 1366 wide screen
            b.IsEnabled = on;
            _bar.Children.Add(b);
        }
        var item = Selected;
        var free = !O.Locked;
        Add("customer", Glyph.Person, O.Customer?.Name ?? "Customer", () => Ui.Go(Customer));
        Add("transfer", Glyph.Transfer, "Move items", () => Ui.Go(Transfer), "F7", O.HasItems && free);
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
        _bar.Children.Add(new Border { Width = 1, Height = 60, Margin = new(3, 0, 8, 5) }.Res(Border.BackgroundProperty, "Line"));
        _bar.Children.Add(F("F9", "Hold", Save, O.NewItems > 0, O.NewItems));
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
        b.MinWidth = 88; b.Padding = new(6, 4, 6, 4);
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

    readonly Dictionary<OrderItem, ContentControl> _qtyCells = [], _priceCells = [];

    /// <summary>A figure in the list that can be clicked and typed over.</summary>
    FrameworkElement Typed(FrameworkElement shown, OrderItem i, Dictionary<OrderItem, ContentControl> cells, Action edit, string tip, bool button = false)
    {
        if (i.State != ItemState.New || O.Locked) return shown;
        var c = new ContentControl { Content = shown, Focusable = false, Background = System.Windows.Media.Brushes.Transparent, Cursor = Cursors.IBeam, ToolTip = tip, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        if (!button) c.PreviewMouseLeftButtonUp += (_, e) => { if (c.Content is TextBox) return; e.Handled = true; if (InPlace.Open?.Close(true) != false) Ui.Try(edit); };
        cells[i] = c;
        return c;
    }

    /// <summary>The quantity is typed in the list itself. Whoever keeps the number pad open gets the window with the pad.</summary>
    void TypeQty(OrderItem i)
    {
        O.NotLocked();
        Choose(i);
        if (S.Mine("pad.show") == "1" || !_qtyCells.TryGetValue(i, out var cell)) { Ui.Go(Quantity); return; }
        _ = new InPlace(cell, Ui.Q(i.Qty).Replace(",", ""), 76, text =>
        {
            if (Money.TryParseQty(text, out var none) && none == 0) { Choose(i); Ui.Go(Delete); return; }
            try { O.SetQty(i, QtyOf(text, i.AllowFraction, i.Name)); } finally { Refresh(i); }
            if (!Ui.Main.HasDialog) _search.Focus();
        }, InPlace.OneMore);
    }

    void TypePrice(OrderItem i)
    {
        O.NotLocked();
        Choose(i);
        if (!i.PriceChangeAllowed) throw new ShopException($"The price of {i.Name} is fixed. A manager can allow it: Edit product, Price & tax, \"Price change allowed\".");
        if (S.Mine("pad.show") == "1" || !S.May("price") || !_priceCells.TryGetValue(i, out var cell)) { Ui.Go(Price); return; }
        _ = new InPlace(cell, (i.Price / 100m).ToString("0.##"), 100, text =>
        {
            try { O.SetPrice(i, Ui.Amount(text)); } finally { Refresh(i); }
            _search.Focus();
        });
    }

    /// <summary>Double-click on a name: the product itself is changed, and this sale follows. A cashier needs a manager for it.</summary>
    async Task EditProduct(OrderItem i)
    {
        var p = S.Products().FirstOrDefault(x => x.Id == i.ProductId) ?? throw new ShopException("This product is no longer for sale.");
        if (!await Counter.Allowed("product") || !await Forms.Product(p)) return;
        p = S.Products().First(x => x.Id == i.ProductId);
        O.Follow(p);
        Ui.Main.ToSale();
    }

    OrderItem? Selected => (_items.SelectedItem as ListBoxItem)?.Tag as OrderItem;

    public void Refresh(OrderItem? select = null)
    {
        select ??= Selected;
        S.Prepare(O); // this customer's prices and the running offers
        CustomerScreen.Show(O);
        InPlace.Open?.Close(false);
        Safeguard.Changed();
        _filling = true;
        try { Fill(select); } finally { _filling = false; }
        if (_standard) Empty(O.Items.Count == 0);
        else if (O.Items.Count == 0)
        {
            var empty = Ui.T("No items", 18, true, "FgDim");
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            _items.Items.Add(new ListBoxItem { Content = empty, IsHitTestVisible = false, Height = 260, VerticalContentAlignment = VerticalAlignment.Center, BorderThickness = new(0) });
        }
        _lockBar.Content = O.Locked ? LockStrip() : null;
        _totals.Content = Totals(O.Totals);
        if (!_standard) { Top(); Under(); }
        RefreshButtons();
    }

    bool _filling;
    /// <summary>What each line on the screen shows. A line that would look the same stays as it is, so one more item costs one line and not all of them.</summary>
    readonly List<(OrderItem Item, string Shows)> _lines = [];

    void Fill(OrderItem? select)
    {
        if (_lines.Count != _items.Items.Count) { _items.Items.Clear(); _lines.Clear(); } // "No items" stood there
        for (var n = _lines.Count - 1; n >= O.Items.Count; n--) { Forget(n); _items.Items.RemoveAt(n); _lines.RemoveAt(n); }
        ListBoxItem? chosen = null;
        for (var n = 0; n < O.Items.Count; n++)
        {
            var i = O.Items[n];
            var shows = string.Join('|', i.State, i.NameAndPack, i.Unit, i.Code, i.Round, i.Time.Ticks, i.Qty, i.Price, i.Total, i.Discount, i.OfferOff, i.OfferName, i.Comment, i.VoidReason, O.Locked, Narrow, S.May("product"));
            if (n >= _lines.Count || _lines[n].Item != i || _lines[n].Shows != shows)
            {
                if (n < _lines.Count) Forget(n);
                _qtyCells.Remove(i); _priceCells.Remove(i);
                var row = _standard ? WideLine(i) : Line(i);
                if (n < _lines.Count) { _items.Items[n] = row; _lines[n] = (i, shows); } else { _items.Items.Add(row); _lines.Add((i, shows)); }
            }
            if (i == select) chosen = (ListBoxItem)_items.Items[n];
        }
        _items.SelectedItem = chosen;
        if (chosen != null) Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => chosen.BringIntoView());
        // After a line was taken out of the middle, an item can have a new line already: only cells no line holds are dropped.
        void Forget(int n) { var gone = _lines[n].Item; if (!O.Items.Contains(gone)) { _qtyCells.Remove(gone); _priceCells.Remove(gone); } }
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

    /// <summary>An old 1024 wide screen: the figures move together, so the names can be read.</summary>
    static bool Narrow => (Ui.Main.ActualWidth > 0 ? Ui.Main.ActualWidth : SystemParameters.PrimaryScreenWidth) < 1200;
    /// <summary>Quantity, price and total.</summary>
    string Cols => (_easy, Narrow) switch { (true, true) => "158,80,96", (true, _) => "170,130,130", (_, true) => "86,86,100", _ => "110,130,140" };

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
        text.ToolTip = S.May("product") ? "Double-click to change the product" : "Double-click to change the product (a manager must allow it)";
        if (!dead) text.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) { e.Handled = true; Ui.Go(() => EditProduct(i)); } };
        var steps = _easy && i.State == ItemState.New && !O.Locked;
        var g = Ui.Grid("", "32,*," + Cols, icon, text.At(0, 1), (steps ? Stepper(i) : Typed(qty, i, _qtyCells, () => TypeQty(i), "Click to type the quantity")).At(0, 2), Typed(price, i, _priceCells, () => TypePrice(i), "Click to type the price").At(0, 3), Cell(dead ? "" : Ui.M(i.Total), 4, true));
        g.Height = _easy ? 52 : 46;
        return new() { Content = g, Tag = i, Padding = new(0), Focusable = false };
    }

    ListBoxItem Line(OrderItem i)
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
        var g = Ui.Grid("", "28,*,auto", icon, Ui.Col(name, detail).At(0, 1), Typed(Ui.T(dead ? "" : Ui.Q(i.Qty), 17, true).Margin(10, 0, 10, 0), i, _qtyCells, () => TypeQty(i), "Click to type the quantity").At(0, 2));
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
        var del = Put(Ui.Label(Glyph.X, "Remove", 14, 13), () => Ui.Go(Delete), 0, "Del");
        del.Res(BorderBrushProperty, "Red");
        Put(Ui.T(_nextQty > 0 ? $"Quantity ({Ui.Q(_nextQty)})" : "Quantity"), () => Ui.Go(Quantity), 1, "F4");
        Put(O.Number == "" ? Ui.Label(Glyph.Rename, "Sale name", 14, 13) : Ui.T(O.Number, 16, true), () => Ui.Go(OrderNumber), 2, "A name or number for this sale");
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
        // Cancel sale sits far from Remove (top left), so the two are not mixed up.
        Put(O.Locked ? Glyph.Unlock : Glyph.Lock, O.Locked ? "Unlock" : "Lock", () => Ui.Go(ToggleLock), 0, O.HasItems);
        Put(Glyph.Repeat, "Repeat round", () => { O.RepeatRound(S.Now); Refresh(O.Items[^1]); }, 1, O.LastRound > 0 && !O.Locked);
        Put(Glyph.Trash, "Cancel sale", () => Ui.Go(VoidOrder), 2, (O.Items.Count > 0 || O.Id != 0) && !O.Locked, "RedButton");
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
            _quick ??= S.QuickProducts(_products, 30);
            if (_group == null && (_quick.Value.Chosen || _quick.Value.List.Count > 0)) tiles.Add(() => Tile(Own));
            if (_group == Own.Id)
            {
                tiles.AddRange(_quick.Value.List.Select(p => (Func<UIElement>)(() => Tile(p))));
                tiles.Add(() => Colour(Ui.B(Ui.Grid("*,26", "", TileName("Choose the buttons"), Ui.Icon(Glyph.Edit, 18).At(1)), () => Ui.Go(ChooseQuick), "Tile"), ""));
            }
            tiles.AddRange(_groups.Where(g => g.ParentId == _group).Select(g => (Func<UIElement>)(() => Tile(g))));
            tiles.AddRange(_products.Where(p => p.GroupId == _group).Select(p => (Func<UIElement>)(() => Tile(p))));
        }
        var here = searching || _group == null ? null : _group == Own.Id ? Own : _groups.FirstOrDefault(g => g.Id == _group);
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

    /// <summary>The cashier's quick buttons, shown as one more group in the tiles.</summary>
    static readonly ProductGroup Own = new() { Id = -1, Name = "Quick buttons", Color = "#1B74BE" };

    async Task ChooseQuick() { if (await QuickButtons.Edit(_products)) Ui.Main.ToSale(); }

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
        var pic = Pictures.Of(p.Id);
        if (pic == null) return Colour(Ui.B(Ui.Grid("*,26", "", TileName(p.Name), price.At(1)), () => Ui.Go(() => AddProduct(p)), "Tile"), p.Color);
        // With a picture: the picture on top, the name on one line under it.
        var name = TileName(p.Name);
        name.MaxHeight = 20; name.TextWrapping = TextWrapping.NoWrap; name.FontSize = 13;
        var image = new System.Windows.Controls.Image { Source = pic, Stretch = System.Windows.Media.Stretch.Uniform, Margin = new(0, 0, 0, 3) };
        return Colour(Ui.B(Ui.Grid("*,20,22", "", image, name.At(1), price.At(2)), () => Ui.Go(() => AddProduct(p)), "Tile"), p.Color);
    }

    Button Tile(ProductGroup g)
    {
        var icon = Ui.Icon(g == Own ? Glyph.Star2 : Glyph.Folder, 18);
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
            var typed = await AskQty("1", p.UnitName == "" ? p.Name : $"{p.Name} · {p.UnitName}", part, pack == null ? p.PriceWithTax : p.PriceOf(pack));
            if (typed == null) return;
            qty = QtyOf(typed, part, p.Name);
        }
        else if (!part && qty % Money.One != 0) throw new ShopException($"{p.Name} is sold in whole numbers only.");
        _nextQty = 0;
        Refresh(O.Add(p, qty, S.Flag("order.rowPerItem"), S.Now, pack));
        if (_search.Text != "") _search.Clear();
        _search.Focus();
    }

    static Task<string?> AskQty(string start, string note, bool part, long price) => Ui.Number("Quantity", start, note, ready: part ? ["0.25", "0.5", "0.75", "1", "1.5", "2", "3", "5"] : ["1", "2", "3", "4", "5", "6", "10", "12"],
        live: price == 0 ? null : t => Money.TryParseQty(t, out var q) && q > 0 ? $"{Ui.Q(q)} × {Ui.M(price)} = {Ui.M(Money.Times(price, q))}" : "");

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
            var typed = await AskQty(Ui.Q(i.Qty).Replace(",", ""), i.NameAndPack, i.AllowFraction, i.Price);
            if (typed == null) return;
            O.SetQty(i, QtyOf(typed, i.AllowFraction, i.Name));
            Refresh(i);
            return;
        }
        var next = await AskQty("1", "For the next product you add", false, 0);
        if (next == null) return;
        _nextQty = QtyOf(next, true, "");
        ShowNextQty();
    }

    /// <summary>Says plainly that this sale is locked, with the way out.</summary>
    FrameworkElement LockStrip()
    {
        var open = Ui.B(Ui.Label(Glyph.Unlock, "Unlock (manager)", 14), () => Ui.Go(ToggleLock));
        open.Height = 36; open.Focusable = false;
        var newSale = Ui.B(Ui.Label(Glyph.Add, "New sale (F8)", 14), () => Ui.Go(NewSale));
        newSale.Height = 36; newSale.Focusable = false; newSale.Margin = new(0, 0, 8, 0);
        var text = Ui.Col(Ui.T("This sale is locked", 15, true), Ui.T("Nothing can be added or changed. It waits under On hold; the till is free for other sales.", 13, false, null, true));
        var strip = Ui.Panel(Ui.Grid("", "auto,*,auto,auto", Ui.Icon(Glyph.Lock, 22, "Warn").Margin(4, 0, 14, 0), text.At(0, 1), newSale.At(0, 2), open.At(0, 3)), "Bg", pad: 10);
        strip.BorderThickness = new(5, 0, 0, 1);
        return strip.Res(Border.BorderBrushProperty, "Warn");
    }

    /// <summary>
    /// Lock: the sale is saved, locked, and put aside under On hold, so the till goes on with the next customer. Only a
    /// manager (or a manager's PIN) unlocks it again.
    /// </summary>
    async Task ToggleLock()
    {
        if (O.Locked)
        {
            if (!await Counter.Manager("Unlock this sale")) return;
            S.SetLocked(O, false);
            Refresh();
            Ui.Main.Toast("The sale is unlocked");
            return;
        }
        S.SetLocked(O, true);
        var name = O.Note != "" ? O.Note : O.Customer?.Name ?? (O.Number.All(char.IsAsciiDigit) ? $"Sale {O.Number}" : O.Number);
        Ui.Main.NewSale();
        Ui.Main.Toast($"{name} is locked and waits under On hold (F5). Only a manager can unlock it.");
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

    void Save() => Ui.Go(Hold);

    /// <summary>The sale waits while the next customer is served. A name helps to find it again; Enter alone is enough.</summary>
    async Task Hold()
    {
        if (O.NewItems == 0) throw new ShopException("There are no new items to save.");
        if (O.Id == 0 && O.Note == "" && S.Flag("hold.ask") && !await Dialogs.HoldName(O)) return;
        Counter.Saving(O, () => S.SaveOrder(O));
        var name = O.Note != "" ? O.Note : O.Customer?.Name ?? (O.Number.All(char.IsAsciiDigit) ? $"Sale {O.Number}" : O.Number);
        Ui.Main.NewSale();
        Ui.Main.Toast($"{name} is on hold. Press F5 to open it again.");
    }

    internal void Pay()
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
        if (InPlace.Open is { } typing)
        {
            if (typing.OnKey(k)) { _search.Focus(); return true; }
            if (k is < Key.F1 or > Key.F12 || !typing.Close(true)) return false;
        }
        switch (k)
        {
            case Key.F1: Ui.Main.Show(new HelpPage()); return true;
            case Key.F5: Ui.Main.Show(new OpenSalesPage()); return true;
            case >= Key.D1 and <= Key.D9 when Keyboard.Modifiers == ModifierKeys.Control: Quick(k - Key.D1); return true;
            case Key.F2: if (O.HasItems) Ui.Go(Discount); return true;
            case Key.F3: _search.Focus(); _search.SelectAll(); return true;
            case Key.F4: if (Selected is { State: ItemState.New } one) TypeQty(one); else Ui.Go(Quantity); return true;
            case Key.F6: Ui.Go(PriceCheck); return true;
            case Key.F11: Ui.Go(Counter.OpenDrawer); return true;
            case Key.F7: if (O.HasItems) Ui.Go(Transfer); return true;
            case Key.F8: Ui.Go(NewSale); return true;
            case Key.F9: Save(); return true;
            case Key.F10: Pay(); return true;
            case Key.F12: Ui.Go(QuickPay); return true;
            case Key.Delete when _search.Text == "": Ui.Go(Delete); return true;
            case Key.Escape: if (_search.Text != "") _search.Clear(); else { _items.SelectedItem = null; _nextQty = 0; ShowNextQty(); } return true;
            case Key.Up or Key.Down or Key.Enter when _look.IsEnabled: LookNow(); return OnKey(k); // a quick typist does not wait for the list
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

    /// <summary>Enter in the search box: a whole barcode or code first, then what is marked in the list.</summary>
    async Task EnterSearch()
    {
        var q = _search.Text.Trim();
        if (await Known(q)) return;
        if (_live.IsVisible) { await AddLive(); return; }
        var found = Found();
        if (found.Count == 1) { _search.Clear(); await AddProduct(found[0]); return; }
        if (found.Count == 0) await Unknown(q);
    }

    public override bool TakesScans => true;

    /// <summary>From the scanner. What somebody was typing in the search box is dropped: the scan is what counts now.</summary>
    public override void OnScan(string code)
    {
        InPlace.Open?.Close(true);
        _search.Clear();
        Ui.Go(async () => { if (!await Known(code)) await Unknown(code, true); });
    }

    /// <summary>A product or its pack, a label from the scale, a loyalty card, or a receipt that comes back.</summary>
    async Task<bool> Known(string q)
    {
        if (ScanCode.Find(_products, q) is var (product, pack)) { _search.Clear(); await AddProduct(product, pack); return true; }
        if (S.Weighed(q, _products) is { } weighed) { _search.Clear(); _nextQty = weighed.Qty; await AddProduct(weighed.Product); return true; }
        if (S.CustomerByCard(q) is { } member) { _search.Clear(); O.NotLocked(); Dialogs.SetCustomer(O, member); Refresh(); Ui.Main.Toast($"Customer: {member.Name}"); return true; }
        if (S.SaleByReceiptCode(q) is { } bill) { _search.Clear(); await Dialogs.Refund(bill); return true; }
        return false;
    }

    /// <param name="scanned">It came from the scanner, so it is a barcode however short it is.</param>
    async Task Unknown(string q, bool scanned = false)
    {
        if (S.Flag("sound")) System.Media.SystemSounds.Hand.Play();
        _search.Text = q;
        _search.SelectAll();
        if (ScanCode.Find(S.Products().Where(p => !p.Enabled).ToList(), q) != null) throw new ShopException("This product is switched off. A manager can switch it on: Management, Products.");
        // A barcode nobody knows: the product is on the list without it, or it is new. Both are settled on the spot.
        if (scanned || (q.Length >= 6 && q.Any(char.IsAsciiDigit) && !q.Contains(' ')))
        {
            if (await UnknownBarcode.Ask(q) is not { } p) return;
            _search.Clear();
            var next = _nextQty;
            Ui.Main.ToSale();
            Ui.Main.Sale!._nextQty = next;
            await Ui.Main.Sale.AddProduct(p);
            return;
        }
        throw new ShopException($"No product found for \"{q}\"");
    }

    /// <summary>
    /// Typing anywhere goes to the search box. With the box empty, + and − change the quantity of the chosen item;
    /// a number and then * is the quantity of the next product.
    /// </summary>
    public override void OnText(TextCompositionEventArgs e)
    {
        var free = Keyboard.FocusedElement is not TextBox || _search.IsKeyboardFocused;
        if (free && e.Text is "+" or "-" && _search.Text == "" && O.Items.Any(i => i.Counts)) { e.Handled = true; Ui.Try(() => More(e.Text == "+" ? Money.One : -Money.One)); return; }
        if (free && e.Text is "*")
        {
            e.Handled = true;
            if (_search.Text.Trim() == "") { Ui.Go(Quantity); return; }
            if (!Money.TryParseQty(_search.Text, out var q) || q <= 0) return;
            _search.Clear();
            _nextQty = q;
            _items.SelectedItem = null;
            ShowNextQty();
            Ui.Main.Toast($"{Ui.Q(q)} of the next product");
            return;
        }
        if (Keyboard.FocusedElement is TextBox || string.IsNullOrWhiteSpace(e.Text) || char.IsControl(e.Text[0])) return;
        _search.Text += e.Text;
        _search.CaretIndex = _search.Text.Length;
        _search.Focus();
        e.Handled = true;
    }

    /// <summary>One more or one less of the chosen item, or of the last one when none is chosen.</summary>
    void More(long by)
    {
        O.NotLocked();
        var i = Selected is { Counts: true } chosen ? chosen : O.Items.Last(x => x.Counts);
        if (i.State == ItemState.New) { Step(i, by); return; }
        // It is already saved: one more of it is a new line, one less has to be a delete with its reason.
        if (by < 0) throw new ShopException("This item is already saved. Press Del to take it off.");
        var p = ProductOf(i) ?? throw new ShopException("This product is no longer for sale.");
        Ui.Go(() => AddProduct(p, p.Packs.FirstOrDefault(k => i.IsPack && k.Label == i.Unit)));
    }

    void Quick(int n)
    {
        _quick ??= S.QuickProducts(_products, 30);
        if (_quick.Value.List.ElementAtOrDefault(n) is { } p) Ui.Go(() => AddProduct(p));
    }

    internal Task QuantityForShots() => Quantity();
    internal void TypeForShots(string text, Key then) { TypeQty(O.Items.Last(i => i.Counts)); InPlace.Open!.Box.Text = text; if (then != Key.None) OnKey(then); }

    internal void PressForShots(string text)
    {
        foreach (var c in text) OnText(new(InputManager.Current.PrimaryKeyboardDevice, new TextComposition(InputManager.Current, _search, c.ToString())) { RoutedEvent = TextCompositionManager.TextInputEvent });
    }

    internal void Open(string group) { _group = _groups.FirstOrDefault(g => g.Name == group)?.Id; _page = 0; Tiles(); }
}