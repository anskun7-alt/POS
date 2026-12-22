using System.IO;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using CornerTill.Core;
using Microsoft.Win32;

namespace CornerTill.Pos;

/// <summary>The office side of the shop, with its sections down the left.</summary>
class ManagementPage : Page
{
    static Shop S => Ui.Shop;
    static bool _narrow;
    readonly ContentControl _body = new() { Focusable = false };
    readonly TextBlock _name = Ui.T("", 16, true);

    static readonly (string Name, string Glyph, Func<FrameworkElement> Make)[] Sections =
    [
        ("Dashboard", Glyph.Chart, () => new DashboardView()), ("Documents", Glyph.Doc, () => new DocumentsView()), ("Quotations", Glyph.Doc, () => new QuotesView()), ("Products", Glyph.Tag, () => new ProductsView()),
        ("Offers", Glyph.Percent, () => Simple("offer", "money", () => S.OfferList(), Forms.Offer, [new("Name"), new("The customer gets", 190), new("For", 190), new("When", 220), new("Running now", 110), new("Active", 80)],
            o => [o.Name, o.What, o.ForText, o.When, Yes(o.Runs(S.Now)), Yes(o.Enabled)])),
        ("Price lists", Glyph.Tag, () => Simple("price list", "money", () => S.PriceLists(), Forms.PriceList, [new("Name"), new("Off every product", 150, true), new("Own prices", 120, true), new("Customers", 120, true), new("Active", 90)],
            l => [l.Name, l.Percent == 0 ? "" : $"{l.Percent / 100m:0.##}%", l.Prices.Count.ToString(), S.Customers().Count(c => c.PriceListId == l.Id).ToString(), Yes(l.Enabled)])),
        ("Stock", Glyph.Box, () => new StockView()), ("Reporting", Glyph.History, () => new ReportsView()), ("Audit trail", Glyph.Clock, () => new AuditView()), ("Customers & suppliers", Glyph.People, () => new CustomersView()),
        ("Users & security", Glyph.Person, () => Simple("user", "", () => S.Users(), Forms.User, [new("Name"), new("Access", 160), new("PIN", 100), new("Active", 90)], u => [u.Name, u.LevelText, u.HasPin ? "Yes" : "No", Yes(u.Enabled)])),
        ("Registers", Glyph.Cash, () => Simple("register", "", () => S.Registers(), Forms.Register, [new("Number", 100), new("Name"), new("This computer", 140), new("Active", 90)], r => [r.Id.ToString(), r.Name, r.IsThis ? "Yes" : "", Yes(r.Enabled)])),
        ("Tables", Glyph.Dine, () => Simple("table", "lists", () => S.Tables(), Forms.Table, [new("Name"), new("Part of the shop", 220), new("Active", 90)], t => [t.Name, t.Area, Yes(t.Enabled)])),
        ("Payment types", Glyph.Card, () => Simple("payment type", "money", () => S.PaymentTypes(), Forms.PaymentType, [new("Name"), new("Key", 80), new("Quick payment", 130), new("Customer required", 150), new("Change allowed", 130), new("Marks as paid", 120), new("Active", 80)],
            p => [p.Name, p.Shortcut, Yes(p.Quick), Yes(p.CustomerRequired), Yes(p.ChangeAllowed), Yes(p.MarkAsPaid), Yes(p.Enabled)])),
        ("Tax rates", Glyph.Percent, () => Simple("tax rate", "money", () => S.Taxes(), Forms.Tax, [new("Name"), new("Code", 140), new("Rate", 110, true), new("Active", 90)], t => [t.Name, t.Code, t.RateText, Yes(t.Enabled)])),
        ("Units of measurement", Glyph.Hash, () => Simple("unit", "lists", () => S.Units(), Forms.Unit, [new("Name"), new("Sold in parts", 140), new("Active", 90)], u => [u.Name, Yes(u.AllowFraction), Yes(u.Enabled)])),
        ("Void reasons", Glyph.X, () => Simple("void reason", "lists", S.VoidReasons, Forms.VoidReason, [new("Reason")], v => [v.Name], S.DeleteVoidReason)),
        ("My company", Glyph.Shop, Company),
    ];

    /// <summary>
    /// Null = open to whoever is signed in. Otherwise what a manager's PIN is asked for. A cashier works in every other section:
    /// adding is free there, a change asks for a manager where the shop wants it (Settings, Cashiers), and a delete always does.
    /// </summary>
    static string? LockOf(string section) => S.CurrentUser.IsManager ? null : section switch
    {
        "Dashboard" or "Reporting" => S.May("reports") ? null : Shop.CashierRights.First(r => r.Key == "reports").Text,
        "Users & security" or "Registers" or "My company" or "Audit trail" => section,
        _ => null,
    };

    FrameworkElement Locked(string section, string what, Func<FrameworkElement> make)
    {
        static TextBlock Mid(TextBlock t) { t.HorizontalAlignment = HorizontalAlignment.Center; t.TextAlignment = TextAlignment.Center; return t; }
        var open = Ui.B(Ui.Label(Glyph.Unlock, "Open with a manager's PIN", 15), () => Ui.Go(async () => { if (await Counter.Manager(what, true)) _body.Content = make(); }), "Solid");
        (open.Height, open.Padding, open.HorizontalAlignment) = (48, new(24, 0, 24, 0), HorizontalAlignment.Center);
        var col = Ui.Col(Ui.Icon(Glyph.Lock, 36, "FgDim"), Mid(Ui.T(section + " is for a manager", 21, true)).Margin(0, 16, 0, 8),
            Mid(Ui.T("A manager can open it here with their PIN. It closes again when you leave this section. The audit trail notes who allowed it, never the PIN.", 14, false, "FgDim", true)), open.Margin(0, 22, 0, 0));
        (col.MaxWidth, col.HorizontalAlignment, col.VerticalAlignment) = (460, HorizontalAlignment.Center, VerticalAlignment.Center);
        return col;
    }

    public ManagementPage(string? start = null)
    {
        start ??= LockOf("Dashboard") == null ? "Dashboard" : "Products";
        var tabs = new StackPanel();
        foreach (var (name, glyph, make) in Sections)
        {
            if (name == "Tables" && !S.Service.DineInOn) continue; // a takeaway shop has none
            FrameworkElement label = _narrow ? Ui.Icon(glyph, 17) : Ui.Label(glyph, name, 14, 17);
            var r = new RadioButton { Content = label, GroupName = "management", ToolTip = _narrow ? name : null, Style = (Style)Application.Current.Resources["SideTab"] };
            r.Checked += (_, _) =>
            {
                Counter.Release(); // what a manager opened in another section is closed again
                _name.Text = "Management • " + name;
                _body.Content = LockOf(name) is { } what ? Locked(name, what, make) : make();
            };
            tabs.Children.Add(r);
            if (name == start) r.IsChecked = true;
        }
        var fold = Ui.B(Ui.Icon(_narrow ? Glyph.Right : Glyph.Left, 14), () => { _narrow = !_narrow; Ui.Main.Show(new ManagementPage(_name.Text[(_name.Text.IndexOf('•') + 2)..])); }, "Flat", "Show or hide the names");
        fold.Height = 40;
        var side = Ui.Panel(Ui.Grid("*,auto", "", new ScrollViewer { Content = tabs, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false }, fold.At(1)));
        side.BorderThickness = new(0, 0, 1, 0);
        side.Width = _narrow ? 56 : 220;
        var head = Ui.Panel(Ui.Grid("", "auto,*,auto", Ui.B(Ui.Icon(Glyph.Back, 16), Ui.Main.ToSale, "Flat", "Back (Esc)"), _name.Margin(6, 0, 20, 0).At(0, 1), Ui.ThemeButton().At(0, 2)));
        head.Height = 50; head.BorderThickness = new(0, 0, 0, 1);
        Content = Ui.Grid("auto,*", "auto,*", head.At(0, 0, 1, 2), side.At(1), _body.At(1, 1));
    }

    static string Yes(bool b) => b ? "Yes" : "No";

    /// <summary>A short list with New and Edit.</summary>
    /// <param name="right">
    /// What a cashier needs for a change: "lists" (adding is free), "money" (adding is not: an offer or a tax is money), or "" where
    /// the whole section is a manager's. A delete always asks for a manager.
    /// </param>
    static FrameworkElement Simple<T>(string what, string right, Func<List<T>> load, Func<T, Task<bool>> edit, TCol[] cols, Func<T, string[]> row, Action<T>? delete = null) where T : class, new()
    {
        async Task<bool> May(bool adding) => right == "" || (adding && right == "lists") || await Counter.Allowed(right);
        var host = new ContentControl { Focusable = false };
        DataGrid g = null!;
        void Load()
        {
            var t = new DataTable(what, cols);
            foreach (var x in load()) t.Add(x, row(x));
            host.Content = g = Lists.View(t, x => Ui.Go(() => Edit((T)x!, false)));
        }
        async Task Edit(T x, bool adding) { if (await May(adding) && await edit(x)) Load(); }
        Load();
        var tools = new List<(string, string, Action)> { (Glyph.Add, "New", () => Ui.Go(() => Edit(new(), true))), (Glyph.Edit, "Edit", () => Ui.Go(() => Edit(g.Need<T>("a " + what), false))) };
        if (delete != null) tools.Add((Glyph.Trash, "Delete", () => Ui.Go(async () =>
        {
            var x = g.Need<T>("a " + what);
            if (await Counter.Manager($"Delete a {what}") && await Ui.Confirm("Delete", $"Delete the {what} \"{x}\"?", "Delete", true)) { delete(x); Load(); }
        })));
        return Ui.Grid("auto,*", "", Lists.Tools([.. tools]), host.At(1));
    }

    static FrameworkElement Company()
    {
        var col = new StackPanel { Width = 460, HorizontalAlignment = HorizontalAlignment.Left, Margin = new(25) };
        var boxes = new List<(string Key, TextBox Box, string Label)>();
        foreach (var (key, label) in new[] { ("shop.name", "Shop name"), ("shop.branch", "Branch (for example Main branch)"), ("shop.address", "Address"), ("shop.phone", "Phone"), ("shop.tax", "Tax number (NTN / STRN)"), ("shop.currency", "Currency sign") })
        {
            var b = Ui.Box(S.Setting(key));
            boxes.Add((key, b, label));
            col.Children.Add(Ui.Field(label, b));
        }
        // What is typed shows at once on the paper beside it.
        var paper = new ContentControl { Focusable = false };
        var last = S.Documents(S.Now.AddDays(-60), S.Now).FirstOrDefault(d => !d.IsRefund);
        var roll = Ui.Switch("Show it as the receipt printer prints it", false);
        roll.Click += (_, _) => Draw();
        var black = Ui.Switch("Black-and-white logo on the receipt printer", S.Flag("receipt.blackLogo"));
        black.Click += (_, _) => { S.Set("receipt.blackLogo", black.IsChecked == true, "Black-and-white logo on the receipt printer"); roll.IsChecked = true; Draw(); };
        void Draw() => paper.Content = last == null ? Lists.Empty("The receipt is shown here after the first sale.") : Receipt.Sale(last, roll.IsChecked == true);
        var pick = Ui.B("Choose picture", () =>
        {
            var f = new OpenFileDialog { Filter = "Pictures (*.png;*.jpg;*.jpeg;*.bmp;*.ico)|*.png;*.jpg;*.jpeg;*.bmp;*.ico" };
            if (f.ShowDialog() != true) return;
            S.Set("shop.logo", SmallPicture(f.FileName));
            S.Note("Settings", "Logo on the receipt", Path.GetFileName(f.FileName));
            Draw();
        });
        var none = Ui.B("No picture", () => { S.Set("shop.logo", "none"); S.Note("Settings", "Logo on the receipt", "No picture"); Draw(); });
        col.Children.Add(Ui.Field("Logo on the receipt", Ui.Row(pick, none.Margin(6, 0, 0, 0))));
        col.Children.Add(black.Margin(0, 10, 0, 0));
        col.Children.Add(roll);
        var save = Ui.B("Save", () =>
        {
            if (boxes[0].Box.Text.Trim() == "") throw new ShopException("Enter the shop's name.");
            boxes.ForEach(b => S.Set(b.Key, b.Box.Text.Trim(), b.Label));
            Ui.Main.Toast("Saved");
            Draw();
        }, "Solid");
        save.HorizontalAlignment = HorizontalAlignment.Left;
        col.Children.Add(save.Margin(0, 18, 0, 0));
        Draw();
        col.Children.Add(Ui.T("These lines are printed at the top of every receipt.", 13, false, "FgDim").Margin(0, 10, 0, 0));
        return Ui.Grid("", "auto,*", col, new ScrollViewer { Content = paper, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Margin = new(10, 25, 10, 10) }.At(0, 1));
    }

    /// <summary>Small enough for the paper and for the shop's data: at most 380 dots wide.</summary>
    static string SmallPicture(string file)
    {
        try
        {
            using var f = File.OpenRead(file);
            var all = System.Windows.Media.Imaging.BitmapDecoder.Create(f, System.Windows.Media.Imaging.BitmapCreateOptions.IgnoreColorProfile, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
            System.Windows.Media.Imaging.BitmapSource pic = all.Frames.MaxBy(x => x.PixelWidth)!;
            var by = Math.Min(1, 380.0 / Math.Max(pic.PixelWidth, pic.PixelHeight));
            if (by < 1) pic = new System.Windows.Media.Imaging.TransformedBitmap(pic, new System.Windows.Media.ScaleTransform(by, by));
            var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
            png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(pic));
            using var to = new MemoryStream();
            png.Save(to);
            return Convert.ToBase64String(to.ToArray());
        }
        catch (Exception x) when (x is NotSupportedException or IOException or ArgumentException or UnauthorizedAccessException) { throw new ShopException("This file is not a picture that can be used. Choose a PNG or JPG."); }
    }
}

// ---------------------------------------------------------------- documents

/// <summary>Purchases, returns to suppliers, losses, shelf counts, and the sales beside them.</summary>
class DocumentsView : UserControl
{
    static Shop S => Ui.Shop;
    const string NotPaid = "Not paid yet";
    static string _kind = "All stock documents";
    readonly Span _span = Span.Month;
    readonly TextBox _search;
    readonly FrameworkElement _period;
    readonly ContentControl _list = new() { Focusable = false }, _side = new() { Focusable = false };
    DataTable _table = null!;

    public DocumentsView()
    {
        _search = Lists.Search("Number, supplier or reference", Load, 260);
        var kinds = new[] { "All stock documents", "Purchase", "Return to supplier", "Loss and damage", "Inventory count", NotPaid, "Sales and refunds" };
        var kind = new ComboBox { ItemsSource = kinds, SelectedItem = _kind, Width = 210, Height = 36, Margin = new(0, 0, 10, 0) };
        kind.SelectionChanged += (_, _) => { _kind = (string)kind.SelectedItem; Load(); };
        static Action New(StockKind k) => () => Ui.Main.Show(new StockPaperPage(k));
        Content = Ui.Grid("auto,auto,*", "*,360",
            Lists.Tools((Glyph.Down, "Purchase", New(StockKind.Purchase)), (Glyph.Out, "Return to supplier", New(StockKind.ReturnToSupplier)), (Glyph.Trash, "Loss and damage", New(StockKind.LossAndDamage)), (Glyph.Ok, "Inventory count", New(StockKind.InventoryCount)),
                ("", "", () => { }), (Glyph.Print, "Print", () => Printer.Print(_table)), (Glyph.Doc, "PDF", () => Printer.Pdf(_table)), (Glyph.Save, "Excel", () => Printer.Excel(_table))).At(0, 0, 1, 2),
            Ui.Row(kind, _period = Lists.Period(_span, Load), _search).Margin(8, 8, 8, 8).At(1, 0, 1, 2), _list.At(2), _side.At(2, 1));
        Load();
    }

    void Load() => Load(0);

    void Load(long select)
    {
        _side.Content = null;
        _table = new(_kind, new("Type", 115), new("Number", 125), new("Date", 90), new("Customer / supplier"), new("Reference", 80), new("User", 60), new("Total", 85, true), new("Paid", 75));
        _period.Visibility = _kind == NotPaid ? Visibility.Collapsed : Visibility.Visible; // a debt is a debt, whenever it was made
        if (_kind == NotPaid) _table = SupplierMoney.OwedShort(_search.Text);
        else if (_kind == "Sales and refunds")
            foreach (var d in S.Documents(_span.From, _span.To, _search.Text)) _table.Add(d, d.KindText, d.Number, d.CreatedAt.ToString("dd-MM-yyyy"), d.CustomerName, d.RefundOf, d.UserName, Ui.M(d.IsRefund ? -d.Total : d.Total), d.IsRefund ? "" : d.StatusText);
        else
            foreach (var d in S.StockDocuments(_span.From, _span.To, _search.Text).Where(d => _kind.StartsWith("All") || d.KindText == _kind))
                _table.Add(d, d.Loss == "" ? d.KindText : "Loss: " + d.Loss.ToLower(), d.Number, d.CreatedAt.ToString("dd-MM-yyyy"), d.Refund != "" ? "Returned, " + d.Refund : d.SupplierName, d.Reference, d.UserName, Ui.M(d.Total), d.PaidText);
        var g = Lists.View(_table);
        g.SelectionChanged += (_, _) => Side((g.SelectedItem as TRow)?.Tag);
        _list.Content = _table.Rows.Count == 0 ? Lists.Empty(_kind == NotPaid ? "You owe nothing to any supplier" : "No documents in this period. Press Purchase to record goods that came in.") : g;
        if (_table.Rows.Count > 0) g.SelectedIndex = Math.Max(0, _table.Rows.FindIndex(r => r.Tag is StockDocument d && d.Id == select));
    }

    void Side(object? doc)
    {
        var col = new StackPanel { Margin = new(14) };
        Action? print = null;
        FrameworkElement? after = null;
        void Line(string name, string sub, string right)
            => col.Children.Add(Ui.Grid("", "*,auto", Ui.Col(Ui.T(name, 14, true), Ui.T(sub, 12, false, "FgDim")), Ui.T(right, 14, true).Margin(8, 0, 0, 0).At(0, 1)).Margin(0, 0, 0, 9));
        void Head(string title, string sub, string note)
        {
            col.Children.Add(Ui.T(title, 18, true));
            col.Children.Add(Ui.T(sub, 13, false, "FgDim", true).Margin(0, 3, 0, note == "" ? 14 : 3));
            if (note != "") col.Children.Add(Ui.T(note, 13, false, null, true).Margin(0, 0, 0, 14));
        }
        if (doc is StockDocument s)
        {
            Head($"{s.KindText} {s.Number}", $"{s.CreatedAt:dd-MM-yyyy HH:mm} · {s.UserName}" + (s.SupplierName == "" ? "" : " · " + s.SupplierName), string.Join("\n", new[] { s.Loss == "" ? "" : "Why: " + s.Loss, s.Refund == "" ? "" : "Returned by a customer, " + s.Refund, s.Note }.Where(x => x != "")));
            var counted = s.Kind == StockKind.InventoryCount;
            var paper = new DataTable($"{s.KindText} {s.Number}", new("Code", 70), new("Product"), new("Unit", 90), new(counted ? "Counted" : "Quantity", 90, true), new(counted ? "Difference" : "Cost of one", 100, true), new("Total", 110, true))
            {
                Dated = true,
                Note = string.Join("     ", new[] { $"{s.CreatedAt:dd-MM-yyyy HH:mm}", s.UserName, s.SupplierName == "" ? "" : "Supplier: " + s.SupplierName, s.Reference == "" ? "" : "Reference: " + s.Reference, s.Loss == "" ? "" : "Why: " + s.Loss, s.Refund == "" ? "" : "Returned: " + s.Refund, s.Note }.Where(x => x != "")),
            };
            foreach (var l in S.StockLines(s.Id)) paper.Add(null, l.Code, l.Expires is { } day ? $"{l.Name} (expires {day:dd-MM-yyyy})" : l.Name, l.Unit, Ui.Q(l.Qty), counted ? (l.Change > 0 ? "+" : "") + Ui.Q(l.Change) : Ui.M(l.Cost), counted ? "" : Ui.M(l.Total));
            if (SupplierMoney.About(s, () => Load(s.Id)) is { } money) after = money;
            if (!counted) paper.Total = ["Total", "", "", "", "", Ui.M(s.Total)];
            print = () => Printer.Print(paper);
            foreach (var l in S.StockLines(s.Id))
                Line(l.Name, (s.Kind == StockKind.InventoryCount ? $"counted {Ui.Q(l.Qty)} {l.Unit}" : $"{Ui.Q(l.Qty)} {l.Unit} x {Ui.M(l.Cost)}") + (l.Expires is { } bad ? $"  ·  expires {bad:dd-MM-yyyy}" : ""), s.Kind == StockKind.InventoryCount ? (l.Change > 0 ? "+" : "") + Ui.Q(l.Change) : Ui.M(l.Total));
        }
        else if (doc is SaleDocument d)
        {
            Head($"{d.KindText} {d.Number}", $"{d.CreatedAt:dd-MM-yyyy HH:mm} · {d.UserName}" + (d.CustomerName == "" ? "" : " · " + d.CustomerName), d.Note);
            foreach (var l in S.Lines(d.Id)) Line(l.Name, $"{Ui.Q(l.Qty)} {l.Unit} x {Ui.M(l.Price)}", Ui.M(l.Total));
            print = () => Ui.Go(() => Dialogs.Bill(d.Number, d));
        }
        if (after != null) col.Children.Add(after);
        var body = Ui.Grid("*,auto", "", new ScrollViewer { Content = col, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        if (print != null) { var b = Ui.B(Ui.Label(Glyph.Print, "Print this paper", 14), print); b.Height = 44; body.Children.Add(b.Margin(10, 6, 10, 10).At(1)); }
        var p = Ui.Panel(body);
        p.BorderThickness = new(1, 0, 0, 0);
        _side.Content = p;
    }
}

/// <summary>One stock paper being made: scan, set quantity and cost, save.</summary>
class StockPaperPage : Page
{
    static Shop S => Ui.Shop;
    readonly StockKind _kind;
    readonly List<StockLine> _lines = [];
    readonly StackPanel _rows = new();
    readonly TextBox _scan = Ui.Box("", "Scan a barcode, or type a name or code, then Enter");
    readonly ListBox _live = new() { VerticalAlignment = VerticalAlignment.Top, MaxHeight = 330, Visibility = Visibility.Collapsed, Focusable = false, Margin = new(10, 0, 10, 0) };
    readonly TextBox _ref = Ui.Box("", "Their bill number"), _note = Ui.Box("", "What happened?");
    readonly TextBlock _total = Ui.T("", 20, true, "Accent"), _who = Ui.T("No supplier", 14, false, "FgDim");
    readonly ComboBox _why = new() { ItemsSource = new[] { "Why are they lost?" }.Concat(LossReason.All).ToList(), SelectedIndex = 0, Width = 220, Height = 38, Margin = new(0, 0, 12, 0) };
    readonly ComboBox _pay = new() { Width = 270, Height = 38 };
    readonly TextBox _due = Ui.Box("", "Pay by (31-12-2026)", 170);
    /// <summary>What is typed as expiry, also when it is not a date yet.</summary>
    readonly Dictionary<StockLine, string> _dates = [];
    Customer? _supplier;
    bool Dates => _kind is StockKind.Purchase or StockKind.InventoryCount;
    bool Loss => _kind == StockKind.LossAndDamage;
    bool Costs => _kind != StockKind.InventoryCount;
    bool Supplier => _kind is StockKind.Purchase or StockKind.ReturnToSupplier;

    public StockPaperPage(StockKind kind)
    {
        _kind = kind;
        var save = Ui.B(Ui.Label(Glyph.Ok, "Save", 15), () => Ui.Go(Save), "GreenButton");
        save.Height = 38; save.MinWidth = 130; save.Margin = new(0, 0, 8, 0);
        _scan.Height = 44; _scan.FontSize = 16;
        _scan.TextChanged += (_, _) => Live();
        _live.PreviewMouseLeftButtonUp += (_, _) => { if (_live.SelectedItem is ListBoxItem { Tag: Product p }) { _scan.Clear(); Add(p); } };
        _live.Res(BorderBrushProperty, "Accent");
        var top = new StackPanel { Margin = new(10) };
        var fields = Ui.Grid("", Supplier ? "auto,auto,260,20,*" : "auto,*,auto");
        if (Supplier)
        {
            var pick = Ui.B(Ui.Label(Glyph.People, "Supplier", 14), () => Ui.Go(async () => { if (await Dialogs.PickPerson("Select supplier", true) is { } c) SetSupplier(c); }));
            pick.Height = 38;
            fields.Children.Add(pick);
            fields.Children.Add(_who.Margin(12, 0, 25, 0).At(0, 1));
            fields.Children.Add(_ref.At(0, 2));
            _note.Tag = "Note";
        }
        if (Loss) fields.Children.Add(_why);
        fields.Children.Add(_note.At(0, Supplier ? 4 : 1));
        if (kind == StockKind.InventoryCount) _note.Tag = "Note";
        top.Children.Add(fields);
        if (Loss) fields.Children.Add(Second().At(0, 2));
        if (Supplier) top.Children.Add(Second().Margin(0, 10, 0, 0));
        top.Children.Add(_scan.Margin(0, 10, 0, 0));
        static TextBlock H(string t, int col, bool right = true) { var h = Ui.T(t, 13, true).At(0, col); if (right) h.HorizontalAlignment = HorizontalAlignment.Right; return h; }
        var heads = Ui.Grid("", Cols, H("Product", 0, false), H("In stock now", 1), H("Unit", 2), H(Costs ? "Quantity" : "On the shelf", 3), H(Costs ? "Cost of one" : "", 4), H(Dates ? "Expires" : "", 5), H(Costs ? "Total" : "Difference", 6));
        heads.Margin = new(12, 0, 12, 0);
        var strip = new Border { Child = heads, Height = 38, BorderThickness = new(0, 0, 0, 2) }.Res(Border.BorderBrushProperty, "Accent").Res(Border.BackgroundProperty, "BgDark");
        var foot = Ui.Panel(Ui.Grid("", "*,auto", Ui.T(Help, 13, false, "FgDim", true), _total.At(0, 1)), pad: 12);
        foot.BorderThickness = new(0, 1, 0, 0);
        Content = Ui.Grid("auto,auto,auto,*,auto", "", Head(StockDocument.Label(kind), () => Ui.Go(Leave), save), top.At(1), strip.At(2),
            new ScrollViewer { Content = _rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false }.At(3), _live.At(2, 0, 2), foot.At(4));
        Draw();
        Loaded += (_, _) => _scan.Focus();
    }

    string Cols => $"*,150,150,110,120,{(Dates ? 125 : 0)},120,50";

    void SetSupplier(Customer c) { _supplier = c; _who.Text = c.Name; _who.Res(TextBlock.ForegroundProperty, "Fg"); }

    /// <summary>How it is paid, and a button that fills the paper from what the program already knows.</summary>
    FrameworkElement Second()
    {
        var buy = _kind == StockKind.Purchase;
        var fill = Ui.B(Ui.Label(buy ? Glyph.Refresh : Glyph.Clock, buy ? "Add what has to be bought" : Loss ? "Add what is expired" : "", 14), buy ? FillLow : FillExpired);
        fill.Height = 38; fill.HorizontalAlignment = HorizontalAlignment.Right;
        if (Loss) return fill.Margin(12, 0, 0, 0);
        _pay.ItemsSource = new[] { new SupplierMoney.Way(buy ? "How is it paid?" : "How does the money come back?", null), new(buy ? "Pay later" : "Take it off what we owe", null, true) }.Concat(SupplierMoney.Ways(buy ? "Paid: " : "Got back: ")).ToList();
        _pay.SelectedIndex = 0;
        _due.Height = 38; _due.Visibility = Visibility.Collapsed;
        _pay.SelectionChanged += (_, _) => _due.Visibility = buy && _pay.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        return Ui.Grid("", "auto,auto,*", _pay, _due.Margin(10, 0, 0, 0).At(0, 1), buy ? fill.At(0, 2) : new Grid());
    }

    void FillLow()
    {
        var list = S.Reorder().Where(r => _supplier == null || r.SupplierId == null || r.SupplierId == _supplier.Id).Where(r => _lines.All(l => l.Product.Id != r.Product.Id)).ToList();
        if (list.Count == 0) throw new ShopException(_supplier == null ? "Nothing has to be bought now." : $"Nothing has to be bought from {_supplier.Name} now.");
        foreach (var r in list)
        {
            // Whole packs when it comes out even.
            var pack = r.Product.Packs.Where(k => r.Order >= k.Contains && r.Order % k.Contains == 0).MaxBy(k => k.Contains);
            _lines.Add(new() { Product = r.Product, Pack = pack, Qty = r.Order == 0 ? Money.One : pack == null ? r.Order : r.Order / pack.Contains * Money.One, Cost = CostOf(r.Product, pack) });
        }
        Draw();
    }

    void FillExpired()
    {
        var list = S.ExpiryDates().Where(l => l.Expired).GroupBy(l => l.Product.Id).Where(g => _lines.All(l => l.Product.Id != g.Key)).ToList();
        if (list.Count == 0) throw new ShopException("Nothing in stock is past its date.");
        foreach (var g in list) _lines.Add(new() { Product = g.First().Product, Qty = g.Sum(l => l.Qty), Cost = g.First().Product.Cost });
        _why.SelectedItem = "Expired";
        Draw();
    }
    string Help => _kind switch
    {
        StockKind.Purchase => "The goods are added to the stock, and the cost becomes the product's cost.",
        StockKind.ReturnToSupplier => "The goods are taken off the stock.",
        StockKind.LossAndDamage => "These goods are taken off the stock. Choose why; write a note too when it is Other. Use one paper for each reason.",
        _ => "Type what is really on the shelf. The stock is corrected to it.",
    };

    void Live()
    {
        _live.Items.Clear();
        var q = _scan.Text.Trim();
        if (q != "")
            foreach (var p in S.Products().Where(p => !p.IsService && (p.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) || p.Code == q || p.AllBarcodes.Any(b => b.StartsWith(q)))).Take(10))
                _live.Items.Add(new ListBoxItem { Tag = p, Focusable = false, Content = Ui.Grid("", "*,auto", Ui.T(p.Name, 15, true), Ui.T($"{Ui.Q(S.StockOf(p.Id))} {p.UnitName} in stock", 13, false, "FgDim").At(0, 1)) });
        if (_live.Items.Count > 0) _live.SelectedIndex = 0;
        _live.Visibility = _live.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    public override bool TakesScans => true;
    public override void OnScan(string code) { _scan.Text = code; Ui.Go(() => Enter(true)); }

    /// <param name="scanned">From the scanner: only the product with exactly this code, never the first one that looks like it.</param>
    async Task Enter(bool scanned = false)
    {
        var q = ScanCode.Clean(_scan.Text);
        if (q == "") return;
        var p = scanned ? ScanCode.Find(S.Products(), q)?.Product : S.ProductByBarcode(q) ?? (_live.SelectedItem as ListBoxItem)?.Tag as Product;
        if (p == null && (scanned || IsCode(q)))
        {
            _scan.SelectAll();
            p = await UnknownBarcode.Ask(q, stock: true);
            if (p == null) return;
        }
        else if (p == null)
        {
            _scan.SelectAll();
            if (!await Ui.Confirm("Not found", $"No product matches \"{q}\".\n\nAdd a new product?", "New product")) return;
            var made = new Product { Code = S.NextProductCode(), Barcodes = IsCode(q) ? [ScanCode.ToKeep(q)] : [], Name = IsCode(q) || q.All(char.IsAsciiDigit) ? "" : q };
            if (!await Forms.Product(made)) return;
            p = S.Products().First(x => x.Id == made.Id);
        }
        _scan.Clear();
        Add(p, ScanCode.Ways(q).Select(p.PackByBarcode).FirstOrDefault(k => k != null));
    }

    static bool IsCode(string q) => q.Length >= 6 && q.Any(char.IsAsciiDigit) && !q.Contains(' ');

    public void Add(Product p, ProductPack? pack = null)
    {
        if (p.IsService) throw new ShopException($"{p.Name} is a service and has no stock.");
        // A count is in singles, so a scanned carton counts as what is inside it.
        var more = Costs || pack == null ? Money.One : pack.Contains;
        if (!Costs) pack = null;
        // A line that has its date is finished: the same product again may be another carton with another date.
        var line = _lines.FirstOrDefault(l => l.Product.Id == p.Id && l.Pack?.Label == pack?.Label && (!Costs || _dates.GetValueOrDefault(l, "") == ""));
        if (line != null) line.Qty = Math.Max(0, line.Qty) + more;
        else _lines.Insert(0, new() { Product = p, Pack = pack, Qty = more, Cost = Costs ? CostOf(p, pack) : 0 });
        Draw();
        _scan.Focus();
    }

    static long CostOf(Product p, ProductPack? k) => k == null ? p.Cost : Money.Times(p.Cost, k.Contains);

    /// <summary>Received in pieces or in cartons: the choice is there when the product has packs.</summary>
    FrameworkElement UnitOf(StockLine l)
    {
        if (!Costs || l.Product.Packs.Count == 0) { var t = Ui.T(l.Pack?.Label ?? l.Product.UnitName, 14, false, "FgDim"); t.HorizontalAlignment = HorizontalAlignment.Right; return t; }
        var pick = new ComboBox { ItemsSource = new[] { l.Product.UnitName == "" ? "Single" : l.Product.UnitName }.Concat(l.Product.Packs.Select(k => k.Label)).ToList(), SelectedIndex = l.Pack == null ? 0 : l.Product.Packs.FindIndex(k => k.Label == l.Pack.Label) + 1, Margin = new(10, 0, 0, 0) };
        pick.SelectionChanged += (_, _) => { l.Pack = pick.SelectedIndex == 0 ? null : l.Product.Packs[pick.SelectedIndex - 1]; l.Cost = CostOf(l.Product, l.Pack); Draw(); };
        return pick;
    }

    void Draw()
    {
        _rows.Children.Clear();
        if (_lines.Count == 0) _rows.Children.Add(Lists.Empty("Nothing yet. Scan the first product.").Margin(0, 60, 0, 0));
        foreach (var l in _lines)
        {
            var now = S.StockOf(l.Product.Id);
            var end = Ui.T("", 15, true);
            end.HorizontalAlignment = HorizontalAlignment.Right;
            void Show() { end.Text = Costs ? Ui.M(l.Total) : (l.Qty > now ? "+" : "") + Ui.Q(l.Qty - now); Sum(); }
            var qty = Ui.Box(Ui.Q(l.Qty).Replace(",", "")).Margin(10, 0, 0, 0);
            var cost = Ui.Box((l.Cost / 100m).ToString("0.##")).Margin(10, 0, 0, 0);
            foreach (var b in new[] { qty, cost }) { b.TextAlignment = TextAlignment.Right; b.GotKeyboardFocus += (_, _) => b.SelectAll(); }
            qty.TextChanged += (_, _) => { l.Qty = Money.TryParseQty(qty.Text, out var v) ? v : -1; Show(); };
            cost.TextChanged += (_, _) => { l.Cost = Money.TryParse(cost.Text == "" ? "0" : cost.Text, out var v) ? v : -1; Show(); };
            var stock = Ui.T($"{Ui.Q(now)} {l.Product.UnitName}", 14, false, "FgDim");
            stock.HorizontalAlignment = HorizontalAlignment.Right;
            var g = Ui.Grid("", Cols, Ui.Col(Ui.T(l.Product.Name, 15, true), Ui.T($"{l.Product.Code}   {l.Product.BarcodesText}", 11, false, "FgDim")), stock.At(0, 1), UnitOf(l).At(0, 2), qty.At(0, 3), end.At(0, 6),
                Ui.B(Ui.Icon(Glyph.X, 13), () => { _lines.Remove(l); _dates.Remove(l); Draw(); }, "Flat", "Remove").At(0, 7));
            if (Costs) g.Children.Add(cost.At(0, 4));
            if (Dates)
            {
                var good = Ui.Box(_dates.GetValueOrDefault(l, ""), "12-2026").Margin(10, 0, 0, 0);
                good.TextAlignment = TextAlignment.Right;
                good.ToolTip = "Day-month-year, or only month-year. Leave it empty when the product has no date.";
                good.TextChanged += (_, _) => { _dates[l] = good.Text.Trim(); l.Expires = TypedDate.TryParse(good.Text, out var day) ? day : null; };
                good.LostKeyboardFocus += (_, _) => { if (l.Expires is { } day) good.Text = day.ToString("dd-MM-yyyy"); };
                g.Children.Add(good.At(0, 5));
            }
            var row = Ui.Panel(g, "Bg", pad: 6);
            row.BorderThickness = new(0, 0, 0, 1); row.Padding = new(12, 6, 12, 6);
            _rows.Children.Add(row);
            Show();
        }
        Sum();
    }

    void Sum() => _total.Text = Costs ? $"{_lines.Count} products     Total {Ui.M(_lines.Sum(l => l.Qty > 0 && l.Cost > 0 ? l.Total : 0))}" : $"{_lines.Count} products counted";

    async Task Save()
    {
        if (Loss && _why.SelectedIndex == 0) throw new ShopException("Choose why these products are lost: expired, spoiled, damaged, missing or other.");
        if (_lines.FirstOrDefault(l => l.Qty < 0 || l.Cost < 0) is { } bad) throw new ShopException($"Check the numbers for {bad.Product.Name}.");
        if (_lines.FirstOrDefault(l => l.Expires == null && _dates.GetValueOrDefault(l, "") != "") is { } when) throw new ShopException($"Check the expiry date of {when.Product.Name}: day-month-year, for example 31-12-2026.");
        if (_lines.FirstOrDefault(l => l.Expires < S.Now.Date) is { } gone && !await Ui.Confirm("Already expired", $"{gone.Product.Name} has the date {gone.Expires:dd-MM-yyyy}, which has passed. Is that right?", "Yes, it is right")) return;
        Settle? settle = null;
        if (Supplier && _lines.Sum(l => l.Total) > 0)
        {
            if (_pay.SelectedIndex == 0) throw new ShopException(_kind == StockKind.Purchase ? "Choose how it is paid: later, or how it was paid now." : "Choose how the money comes back.");
            var way = (SupplierMoney.Way)_pay.SelectedItem;
            if (way.Later && _supplier == null) throw new ShopException("Choose the supplier first.");
            settle = new(way.Later, way.Type, way.Later ? TypedDate.Read(_due.Text, "day to pay by") : null);
        }
        if (!await Counter.Allowed("stock")) return;
        if (_lines.Count > 0 && !await Ui.Confirm(StockDocument.Label(_kind), $"Save this paper with {_lines.Count} products? It cannot be changed later; a mistake is corrected with a new paper or a count.", "Save")) return;
        var d = S.SaveStock(_kind, _lines, _supplier, _ref.Text, _note.Text, Loss ? (string)_why.SelectedItem : "", settle);
        if (settle?.Type?.ChangeAllowed == true) Counter.Drawer();
        Ui.Main.Show(new ManagementPage("Documents"));
        Ui.Main.Toast($"{d.KindText} {d.Number} saved. The stock is updated.");
    }

    async Task Leave()
    {
        if (_lines.Count > 0 && !await Ui.Confirm("Leave", "This paper is not saved.", "Leave without saving", true)) return;
        Ui.Main.Show(new ManagementPage("Documents"));
    }

    public override bool OnKey(Key k)
    {
        switch (k)
        {
            case Key.Escape when _live.IsVisible: _scan.Clear(); return true;
            case Key.Escape: Ui.Go(Leave); return true;
            case Key.Up or Key.Down when _live.IsVisible: _live.SelectedIndex = Math.Clamp(_live.SelectedIndex + (k == Key.Up ? -1 : 1), 0, _live.Items.Count - 1); return true;
            case Key.Enter when _scan.IsKeyboardFocused: Ui.Go(() => Enter()); return true;
            case Key.Enter when Keyboard.FocusedElement is TextBox: _scan.Focus(); return true;
            case Key.F10: Ui.Go(Save); return true;
            default: return false;
        }
    }
}

// --------------------------------------------------- products and stock

/// <summary>Product groups as a tree; "All products" on top.</summary>
class GroupTree : UserControl
{
    readonly TreeView _tree = new();
    public ProductGroup? Group => (_tree.SelectedItem as TreeViewItem)?.Tag as ProductGroup;
    public event Action? Changed;
    List<ProductGroup> _all = [];

    public GroupTree() { Content = _tree; Load(); _tree.SelectedItemChanged += (_, _) => Changed?.Invoke(); }

    public void Load()
    {
        var keep = Group?.Id;
        _all = Ui.Shop.Groups();
        _tree.Items.Clear();
        TreeViewItem Item(ProductGroup? g)
        {
            var i = new TreeViewItem { Header = Ui.Label(g == null ? Glyph.Home : Glyph.Folder, g?.Name ?? "All products", 14), Tag = g, IsExpanded = true, IsSelected = g?.Id == keep };
            foreach (var c in _all.Where(x => x.ParentId == g?.Id)) i.Items.Add(Item(c));
            return i;
        }
        _tree.Items.Add(Item(null));
    }

    /// <summary>The chosen group with everything inside it; null = all.</summary>
    public HashSet<long>? Ids()
    {
        if (Group is not { } g) return null;
        var ids = new HashSet<long> { g.Id };
        while (_all.Where(x => x.ParentId is { } p && ids.Contains(p)).Any(x => ids.Add(x.Id))) { }
        return ids;
    }
}

/// <summary>
/// Everybody may add a product. Changing one is a cashier's right like the others (Settings, Cashiers): when it is off, a manager
/// types their PIN for each change. Deleting, and joining two (which deletes one), always asks for a manager.
/// </summary>
class ProductsView : UserControl
{
    static Shop S => Ui.Shop;
    static Task<bool> MayChange => Counter.Allowed("product");
    readonly GroupTree _tree = new();
    readonly TextBox _search;
    readonly TextBlock _count = Ui.T("", 14);
    readonly ContentControl _list = new() { Focusable = false };
    DataGrid _grid = null!;
    DataTable _table = null!;

    public ProductsView()
    {
        _search = Lists.Search("Product name, code or barcode", Load, 360);
        _tree.Changed += Load;
        var side = Ui.Panel(_tree);
        side.BorderThickness = new(0, 0, 1, 0);
        Content = Ui.Grid("auto,*", "180,*",
            Lists.Tools((Glyph.Refresh, "Refresh", Reload), ("", "", () => { }), (Glyph.NewFolder, "New group", () => Ui.Go(() => Group(new() { ParentId = _tree.Group?.Id }))), (Glyph.Edit, "Edit group", () => Ui.Go(() => Group(Chosen))), (Glyph.Trash, "Delete group", () => Ui.Go(DeleteGroup)),
                ("", "", () => { }), (Glyph.Add, "New product", () => Ui.Go(() => Edit(new() { Code = S.NextProductCode(), GroupId = _tree.Group?.Id }))), (Glyph.Edit, "Edit product", () => Ui.Go(() => Edit(Picked))), (Glyph.Doc, "Copy product", () => Ui.Go(() => Edit(Copy(Picked)))), (Glyph.Copy, "Join two", () => Ui.Go(Join)), (Glyph.Trash, "Delete product", () => Ui.Go(Delete)),
                ("", "", () => { }), (Glyph.Print, "Print", () => Printer.Print(_table)), (Glyph.Doc, "PDF", () => Printer.Pdf(_table)), (Glyph.Tag, "Price tags", () => Ui.Go(Tags)), (Glyph.Down, "Import", () => Ui.Go(Import)), (Glyph.Save, "Export", Export)).At(0, 0, 1, 2),
            side.At(1), Ui.Grid("auto,*", "", Ui.Grid("", "auto,*", _search, _count.Margin(20, 0, 0, 0).At(0, 1)).Margin(8, 8, 8, 8), _list.At(1)).At(1, 1));
        Load();
    }

    ProductGroup Chosen => _tree.Group ?? throw new ShopException("Select a group on the left first.");
    Product Picked => _grid.Need<Product>("a product");
    void Reload() { _tree.Load(); Load(); }

    void Load()
    {
        var ids = _tree.Ids();
        var q = _search.Text.Trim();
        var all = S.Products().Where(p => (ids == null || (p.GroupId is { } g && ids.Contains(g))) && (q == "" || p.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) || p.Code.Contains(q, StringComparison.OrdinalIgnoreCase) || p.AllBarcodes.Any(b => b.Contains(q)))).ToList();
        _table = new("Products", new("Code", 50), new("Name"), new("In stock", 70, true), new("Unit", 60), new("Group", 90), new("Barcode", 110), new("Cost", 70, true), new("Before tax", 80, true), new("Taxes", 55), new("Sale price", 80, true), new("Active", 55), new("Updated", 86));
        var stock = S.Stock().ToDictionary(r => r.Product.Id, r => r.Qty);
        foreach (var p in all) _table.Add(p, p.Code, p.Name, stock.TryGetValue(p.Id, out var left) ? Ui.Q(left) : "", p.UnitName, p.GroupName, p.BarcodesText, Ui.M(p.Cost), Ui.M(p.PriceBeforeTax), p.TaxText, Ui.M(p.PriceWithTax), p.Enabled ? "Yes" : "No", p.UpdatedAt.ToString("dd-MM-yyyy"));
        _count.Text = $"Products count: {all.Count}     " + (S.May("product") ? "Double-click a price, a cost or the stock to change it here" : "Adding is free. Changing asks for a manager.");
        _grid = Lists.View(_table, p => { if (InPlace.Open == null) Ui.Go(() => Edit((Product)p!)); });
        _grid.PreviewMouseDoubleClick += (_, e) => { if (Cell(e.OriginalSource) is { } c) e.Handled = Ui.Try(() => Type(c)) && InPlace.Open != null; };
        _grid.SelectionMode = DataGridSelectionMode.Extended;
        _list.Content = _grid;
        if (all.Count > 0 || q != "" || ids != null) return;
        var sample = Ui.B("Add sample products", () => { S.AddSampleProducts(); Reload(); });
        sample.HorizontalAlignment = HorizontalAlignment.Center; sample.Height = 42;
        _list.Content = Ui.Col(Lists.Empty("No products yet. Press New product, import a file, or try the program with sample goods.").Margin(20, 80, 20, 10), sample);
    }

    async Task Edit(Product p) { if ((p.Id == 0 || await MayChange) && await Forms.Product(p)) Reload(); }

    static DataGridCell? Cell(object from)
    {
        var d = from as DependencyObject;
        while (d is not (null or DataGridCell)) d = d is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return d as DataGridCell;
    }

    /// <summary>Price, cost and stock are typed in the list itself. Everything else opens the product.</summary>
    internal void Type(DataGridCell cell)
    {
        if (cell.DataContext is not TRow { Tag: Product picked } row) return;
        var what = cell.Column.Header as string;
        if (!S.May(what == "In stock" ? "stock" : "product")) return; // the double-click opens the product instead, after a manager's PIN
        var p = S.Products().First(x => x.Id == picked.Id);
        var at = Array.FindIndex(_table.Columns, c => c.Name == what);
        void Done(string shown, string said) { row.C[at] = shown; _grid.Items.Refresh(); Ui.Main.Toast(said); }
        switch (what)
        {
            case "Sale price" when p.TaxIncluded || p.TaxRate == 0:
                _ = new InPlace(cell, (p.Price / 100m).ToString("0.##"), cell.ActualWidth, t => { p.Price = Ui.Amount(t); S.SaveProduct(p); Done(Ui.M(p.PriceWithTax), $"{p.Name}: {Ui.M(p.PriceWithTax)}"); });
                break;
            case "Cost":
                _ = new InPlace(cell, (p.Cost / 100m).ToString("0.##"), cell.ActualWidth, t => { p.Cost = Ui.Amount(t); S.SaveProduct(p); Done(Ui.M(p.Cost), $"{p.Name}: costs {Ui.M(p.Cost)}"); });
                break;
            case "In stock" when !p.IsDeal && !p.IsService:
                _ = new InPlace(cell, Ui.Q(S.StockOf(p.Id)).Replace(",", ""), cell.ActualWidth, t =>
                {
                    if (!Money.TryParseQty(t, out var q) || q < 0) throw new ShopException("Enter a valid quantity.");
                    S.SaveStock(StockKind.InventoryCount, [new() { Product = p, Qty = q }], note: "Typed in the product list");
                    Done(Ui.Q(q), $"{p.Name}: {Ui.Q(q)} in stock");
                }, InPlace.OneMore);
                break;
        }
    }

    /// <summary>For another size or flavour of the same thing: everything is filled in but the code and the barcodes.</summary>
    static Product Copy(Product picked)
    {
        var p = S.Products().First(x => x.Id == picked.Id);
        p.Id = 0; p.Code = S.NextProductCode(); p.Barcodes = []; p.Packs.ForEach(k => k.Barcode = ""); p.Name += " (copy)";
        return p;
    }
    async Task Group(ProductGroup g) { if ((g.Id == 0 || await MayChange) && await Forms.Group(g)) Reload(); }

    async Task DeleteGroup()
    {
        var g = Chosen;
        if (!await Counter.Manager("Delete a product group") || !await Ui.Confirm("Delete group", $"Delete the group \"{g.Name}\"?", "Delete", true)) return;
        S.DeleteGroup(g);
        Reload();
    }

    async Task Delete()
    {
        var p = Picked;
        if (!await Counter.Manager("Delete a product") || !await Ui.Confirm("Delete product", $"Delete \"{p.Name}\"?\n\nPast sales keep it. To stop selling it for a while, switch off Active instead.", "Delete", true)) return;
        S.DeleteProduct(p);
        Reload();
    }

    /// <summary>The same thing was entered twice: one stays and takes over the other's barcodes and stock.</summary>
    async Task Join()
    {
        var two = _grid.SelectedItems.Cast<TRow>().Select(r => (Product)r.Tag!).ToList();
        if (two.Count != 2) throw new ShopException("Select the two products first: click one, hold Ctrl and click the other.");
        if (!await Counter.Manager("Join two products (one of them leaves the list)")) return;
        var keep = new ComboBox { ItemsSource = two.Select(p => $"{p.Name} ({p.Code})").ToList(), SelectedIndex = 0, Width = 420, HorizontalAlignment = HorizontalAlignment.Left };
        var note = Ui.T("", 14, false, null, true);
        void Say()
        {
            var (a, b) = (two[keep.SelectedIndex], two[1 - keep.SelectedIndex]);
            note.Text = $"\"{b.Name}\" leaves the product list. Its barcodes and its stock ({b.StockText(S.StockOf(b.Id))}) go to \"{a.Name}\".\n\nPrice, cost and name stay as they are on \"{a.Name}\". Past bills do not change. This cannot be undone.";
        }
        keep.SelectionChanged += (_, _) => Say();
        Say();
        var body = Ui.Col(Ui.Field("Which one stays?", keep), note.Margin(0, 14, 0, 0));
        body.Width = 540;
        if (!await Ui.Main.Ask("Join two products", body, () => S.MergeProducts(two[keep.SelectedIndex].Id, two[1 - keep.SelectedIndex].Id), "Join them", true)) return;
        Reload();
        Ui.Main.Toast($"Joined into {two[keep.SelectedIndex].Name}");
    }

    async Task Tags()
    {
        var chosen = _grid.SelectedItems.Cast<TRow>().Select(r => (Product)r.Tag!).ToList();
        if (chosen.Count == 0) throw new ShopException("Select one or more products first. Hold Ctrl to select several.");
        var copies = Ui.Box("1", "", 120);
        var view = new WrapPanel { Width = 540 };
        foreach (var p in chosen.Take(9)) view.Children.Add(Lists.Tag(p));
        if (!await Ui.Main.Ask($"Price tags ({chosen.Count} products)", Ui.Col(view, Ui.Field("Copies of each", copies)), () => { if (!int.TryParse(copies.Text, out var n) || n is < 1 or > 200) throw new ShopException("Enter a number from 1 to 200."); }, "Print", focus: copies)) return;
        var dialog = new PrintDialog();
        if (dialog.ShowDialog() != true) return;
        var doc = new FixedDocument();
        var (w, h) = (dialog.PrintableAreaWidth, dialog.PrintableAreaHeight);
        var (across, down) = (Math.Max(1, (int)((w - 40) / 180)), Math.Max(1, (int)((h - 40) / 123)));
        foreach (var sheet in chosen.SelectMany(p => Enumerable.Repeat(p, int.Parse(copies.Text))).Chunk(across * down))
        {
            var page = new FixedPage { Width = w, Height = h };
            for (var i = 0; i < sheet.Length; i++) { var t = Lists.Tag(sheet[i]); FixedPage.SetLeft(t, 20 + i % across * 180); FixedPage.SetTop(t, 20 + i / across * 123); page.Children.Add(t); }
            var content = new PageContent();
            ((IAddChild)content).AddChild(page);
            doc.Pages.Add(content);
        }
        try { dialog.PrintDocument(doc.DocumentPaginator, "CornerTill price tags"); } catch (PrintSystemException x) { throw new ShopException("The printer did not answer: " + x.Message); }
    }

    static void Export()
    {
        var t = new DataTable("Products", Shop.ImportColumns.Select((c, i) => new TCol(c, 0, i > 4)).ToArray());
        var stock = S.Stock().ToDictionary(r => r.Product.Id, r => r.Qty);
        foreach (var p in S.Products()) t.Add(p, p.Code, p.Name, string.Join(" ", p.Barcodes), p.GroupName, p.UnitName, Ui.M(p.Cost), Ui.M(p.Price), p.IsService ? "" : Ui.Q(stock.GetValueOrDefault(p.Id)));
        Printer.Excel(t);
    }

    async Task Import()
    {
        if (!await MayChange) return; // a file changes the products that are here already
        using var held = Counter.Holding();
        if (!await Ui.Confirm("Import products", $"Choose a .csv file. The first line must hold the column names:\n\n{string.Join(", ", Shop.ImportColumns)}\n\nOnly Name and Sale price are required. Products with the same code or barcode are updated. Export gives a file in this form.\n\nThe product file that Aronium saves is read as it is.", "Choose file")) return;
        var d = new OpenFileDialog { Filter = "Excel / CSV file (*.csv)|*.csv" };
        if (d.ShowDialog() != true) return;
        string text;
        try { text = File.ReadAllText(d.FileName); } catch (IOException) { throw new ShopException("The file could not be read. Is it open in Excel?"); }
        // The sample goods have the codes 1, 2, 3… that a real list starts with: left in, the file would turn them into other products.
        var samples = S.SampleProducts().Count;
        var without = samples > 0 && await Ui.Main.Ask("Sample products", Ui.T($"The {samples} sample products are still on the list. Take them off before the file is read?\n\nPast bills keep them.", 16, wrap: true),
            () => { }, "Take them off", cancelText: "Keep them");
        var (added, updated) = S.ImportProducts(Shop.ParseCsv(text), without);
        Reload();
        Ui.Main.Toast($"{added} products added, {updated} updated" + (without ? $", {samples} sample products taken off" : ""));
    }
}

class StockView : UserControl
{
    static Shop S => Ui.Shop;
    readonly GroupTree _tree = new();
    readonly TextBox _search;
    readonly ComboBox _filter = new() { ItemsSource = new[] { "All", "Low or out of stock", "Negative quantity", "Zero quantity", "Non zero quantity" }, SelectedIndex = 0, Width = 190, Height = 36, Margin = new(0, 0, 10, 0) };
    readonly TextBlock _sums = Ui.T("", 14, true);
    readonly ContentControl _list = new() { Focusable = false };
    /// <summary>The dates "Came in", "Sold" and the others are about.</summary>
    readonly Span _span = Span.Month;
    DataGrid _grid = null!;
    DataTable _table = null!;

    public StockView()
    {
        _search = Lists.Search("Product name, code or barcode", Load, 320);
        _tree.Changed += Load;
        _filter.SelectionChanged += (_, _) => Load();
        var side = Ui.Panel(_tree);
        side.BorderThickness = new(0, 0, 1, 0);
        var foot = Ui.Panel(_sums, pad: 12);
        foot.BorderThickness = new(0, 1, 0, 0);
        static Action New(StockKind k) => () => Ui.Main.Show(new StockPaperPage(k));
        Content = Ui.Grid("auto,*", "180,*",
            Lists.Tools((Glyph.Refresh, "Refresh", Load), (Glyph.History, "Stock history", () => Ui.Go(History)), (Glyph.Ok, "Quick inventory", () => Ui.Go(Quick)), ("", "", () => { }),
                (Glyph.Down, "Stock in", New(StockKind.Purchase)), (Glyph.Trash, "Loss and damage", New(StockKind.LossAndDamage)), (Glyph.Doc, "Inventory count", New(StockKind.InventoryCount)), ("", "", () => { }),
                (Glyph.Print, "Print", () => Printer.Print(_table)), (Glyph.Doc, "PDF", () => Printer.Pdf(_table)), (Glyph.Save, "Excel", () => Printer.Excel(_table))).At(0, 0, 1, 2),
            side.At(1), Ui.Grid("auto,*,auto", "", Ui.Row(Lists.Period(_span, Load), _filter, _search).Margin(8, 8, 8, 8), _list.At(1), foot.At(2)).At(1, 1));
        Load();
    }

    void Load()
    {
        var ids = _tree.Ids();
        var q = _search.Text.Trim();
        // Up to today it is what is there now; for older dates, what was there when the last day ended.
        var now = _span.To >= S.Now.Date;
        var flows = S.StockFlows(_span.From, _span.To);
        var rows = S.Stock(now ? null : _span.To).Where(r => (ids == null || (r.Product.GroupId is { } g && ids.Contains(g))) && (q == "" || r.Product.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) || r.Product.Code == q || r.Product.AllBarcodes.Any(b => b.Contains(q)))
            && _filter.SelectedIndex switch { 1 => r.IsLow, 2 => r.Qty < 0, 3 => r.Qty == 0, 4 => r.Qty != 0, _ => true }).ToList();
        _table = new DataTable("Stock " + _span.Text.Replace("–", "to"), new("Code", 50), new("Name"), new("At start", 70, true), new("Came in", 72, true), new("Sold", 60, true), new("Returned", 76, true), new("Lost", 55, true), new("Counted", 76, true), new(now ? "In stock" : "At the end", 80, true), new("Unit", 62), new("State", 92),
            new("Group", 95), new("Cost price", 80, true), new("Cost", 95, true), new("Sale price", 80, true), new("Value", 95, true)) { Dated = true };
        foreach (var r in rows)
        {
            var x = flows[r.Product.Id];
            _table.Add(r, r.Product.Code, r.Product.Name, Ui.Q(x.Opening), Ui.Q(x.In), Ui.Q(x.Sold), Ui.Q(x.Returned), Ui.Q(x.Lost), Ui.Q(x.Counted), Ui.Q(r.Qty), r.Product.UnitName, State(r), r.Product.GroupName, Ui.M(r.Product.Cost), Ui.M(r.CostTotal), Ui.M(r.Product.PriceWithTax), Ui.M(r.ValueTotal));
        }
        _table.Total = ["Total", "", "", "", "", "", "", "", "", "", "", "", "", Ui.M(rows.Sum(r => r.CostTotal)), "", Ui.M(rows.Sum(r => r.ValueTotal))];
        _sums.Text = $"{rows.Count} products       Total cost: {Ui.M(rows.Sum(r => r.CostTotal))}       Total value at sale price: {Ui.M(rows.Sum(r => r.ValueTotal))}";
        _grid = Lists.View(_table, _ => Ui.Go(History));
        _grid.FrozenColumnCount = 2; // the name stays in sight while the prices are scrolled to
        _list.Content = _grid;
    }

    public static string State(StockRow r) => r.Qty < 0 ? "Below zero" : r.Qty == 0 ? "Out of stock" : r.IsLow ? "Low" : "In stock";

    Product Picked => _grid.Need<StockRow>("a product").Product;

    async Task History()
    {
        var p = Picked;
        var span = Span.Month;
        var host = new ContentControl { Focusable = false, Height = 400 };
        DataTable shown = null!;
        void Fill()
        {
            var t = new DataTable("Stock history of " + p.Name, new("Type", 140), new("Document", 130), new("Date", 140), new("Customer / supplier"), new("In / out", 85, true), new("In stock", 85, true), new("Cost", 90, true));
            foreach (var m in S.StockHistory(p.Id, span.From, span.To)) t.Add(m, m.KindText, m.Number, m.At.ToString("dd-MM-yyyy HH:mm"), m.Party, (m.Change > 0 ? "+" : "") + Ui.Q(m.Change), Ui.Q(m.InStock), Ui.M(m.Cost));
            shown = t.Named($"{t.Title} {span.Text.Replace("–", "to")}");
            host.Content = t.Rows.Count == 0 ? Lists.Empty("Nothing came in or went out in this period") : Lists.View(t);
        }
        Fill();
        var body = Ui.Col(Ui.Row(Lists.Period(span, Fill), Ui.T($"In stock now: {p.StockText(S.StockOf(p.Id))}", 15, true)).Margin(0, 0, 0, 10), host);
        body.Width = 880;
        var print = Ui.B(Ui.Label(Glyph.Print, "Print", 14), () => Printer.Print(shown));
        print.MinHeight = 40; print.MinWidth = 120; print.Margin = new(0, 0, 8, 0);
        await Ui.Main.Ask("Stock history · " + p.Name, body, () => { }, "Close", cancelText: null, extra: print);
    }

    async Task Quick()
    {
        var p = Picked;
        if (!await Counter.Allowed("stock")) return;
        if (await Ui.Number("Quick inventory", Ui.Q(S.StockOf(p.Id)).Replace(",", ""), $"How many of {p.Name} are really on the shelf?") is not { } text) return;
        if (!Money.TryParseQty(text, out var q)) throw new ShopException("Enter a valid quantity.");
        S.SaveStock(StockKind.InventoryCount, [new() { Product = p, Qty = q }], note: "Quick inventory");
        Load();
        Ui.Main.Toast($"{p.Name}: {Ui.Q(q)} in stock");
    }
}

// ------------------------------------------------------------ audit trail

/// <summary>Who changed what, when, and which manager allowed it. It is only read here: nothing in it can be changed or deleted.</summary>
class AuditView : UserControl
{
    static Shop S => Ui.Shop;
    readonly Span _span = Span.Month;
    readonly TextBox _search;
    readonly TextBlock _count = Ui.T("", 14);
    readonly ContentControl _list = new() { Focusable = false };
    DataTable _table = null!;

    public AuditView()
    {
        _search = Lists.Search("A name, a product, or what was done", Load, 320);
        Content = Ui.Grid("auto,auto,*", "",
            Lists.Tools((Glyph.Refresh, "Refresh", Load), ("", "", () => { }), (Glyph.Print, "Print", () => Printer.Print(_table)), (Glyph.Doc, "PDF", () => Printer.Pdf(_table)), (Glyph.Save, "Excel", () => Printer.Excel(_table))),
            Ui.Row(Lists.Period(_span, Load), _search, _count.Margin(20, 0, 0, 0)).Margin(8, 8, 8, 8).At(1), _list.At(2));
        Load();
    }

    void Load()
    {
        var lines = S.AuditTrail(_span.From, _span.To, _search.Text);
        var many = S.ManyRegisters;
        var cols = new List<TCol> { new("Date", 135), new("User", 120), new("Allowed by", 120), new("Where", 150), new("What", 220), new("What it is, or before → after") };
        if (many) cols.Insert(1, new("Register", 110));
        _table = new DataTable("Audit trail " + _span.Text.Replace("–", "to"), [.. cols]) { Dated = true, Note = "Sales, refunds, voided items, cash in and out and drawer openings have their own lists under Reporting." };
        foreach (var l in lines)
        {
            var row = new List<string> { l.At.ToString("dd-MM-yyyy HH:mm"), l.User, l.AllowedBy, l.Area, l.What, l.Detail };
            if (many) row.Insert(1, l.Register);
            _table.Add(l, [.. row]);
        }
        _count.Text = $"{lines.Count} lines. Double-click one to read all of it.";
        _list.Content = lines.Count == 0 ? Lists.Empty("Nothing was changed in this period") : Lists.View(_table, x => Ui.Go(() => Whole((AuditLine)x!)));
    }

    static Task Whole(AuditLine l)
    {
        var text = Ui.T(l.Detail == "" ? "Nothing more was written down." : l.Detail.Replace("; ", "\n"), 15, wrap: true);
        var who = Ui.T($"{l.At:dd-MM-yyyy HH:mm}  ·  {l.User}" + (l.AllowedBy == "" ? "" : $"  ·  allowed by {l.AllowedBy}") + $"  ·  {l.Area}", 13, false, "FgDim", true);
        var body = Ui.Col(who.Margin(0, 0, 0, 12), text);
        body.Width = 620;
        return Ui.Main.Ask(l.What, body, () => { }, "Close", cancelText: null);
    }
}

// ---------------------------------------------------------------- reports

class ReportsView : UserControl
{
    static Shop S => Ui.Shop;
    static int _last;
    readonly Span _span = Span.Today;
    readonly ContentControl _list = new() { Focusable = false };
    readonly TextBlock _sum = Ui.T("", 14, true), _note = Ui.T("", 13, false, "FgDim", true).Margin(0, 4, 0, 0);
    readonly ListBox _names = new();
    readonly Button _old;
    DataTable _table = null!;

    static DataTable Amounts(string title, string first, IEnumerable<NameAmount> data, bool qty, bool byTime = false)
    {
        var list = data.ToList();
        var total = list.Sum(x => x.Amount);
        var cols = new List<TCol> { new(first) };
        cols.Add(qty ? new("Quantity", 130, true) : new("Bills", 130, true));
        cols.Add(new("Total", 150, true));
        cols.Add(new("Part", 90, true));
        var t = new DataTable(title, [.. cols]);
        foreach (var x in byTime ? list : list.OrderByDescending(x => x.Amount).ToList())
            t.Add(x, x.Name, qty ? Ui.Q(x.Qty) : x.Count.ToString(), Ui.M(x.Amount), total == 0 ? "0%" : (x.Amount * 100m / total).ToString("0.0") + "%");
        t.Total = ["Total", qty ? Ui.Q(list.Sum(x => x.Qty)) : list.Sum(x => x.Count).ToString(), Ui.M(total), ""];
        return t;
    }

    static string Day(string s) => DateTime.TryParse(s, out var d) ? d.ToString("dd-MM-yyyy") : s;

    static DataTable InOut(DateTime f, DateTime t)
    {
        var d = new DataTable("Stock in and out", new("Code", 70), new("Product"), new("Unit", 70), new("At the start", 95, true), new("Came in", 90, true), new("Sold", 90, true), new("Returned", 90, true), new("Lost", 80, true), new("Counted +/-", 95, true), new("At the end", 95, true));
        foreach (var x in S.StockInOut(f, t)) d.Add(x, x.Code, x.Name, x.Unit, Ui.Q(x.Opening), Ui.Q(x.In), Ui.Q(x.Sold), Ui.Q(x.Returned), Ui.Q(x.Lost), Ui.Q(x.Counted), Ui.Q(x.Closing));
        return d;
    }

    static DataTable LowStock()
    {
        var d = new DataTable("Low stock", new("Code", 70), new("Product"), new("Group", 140), new("In stock", 100, true), new("Warn at", 100, true), new("Unit", 90), new("Last cost", 110, true));
        foreach (var r in S.Stock().Where(r => r.IsLow && r.Product.Enabled).OrderBy(r => r.Qty)) d.Add(r, r.Product.Code, r.Product.Name, r.Product.GroupName, Ui.Q(r.Qty), Ui.Q(r.Product.LowStock), r.Product.UnitName, Ui.M(r.Product.Cost));
        return d;
    }

    static DataTable Purchases(DateTime f, DateTime t)
    {
        var d = new DataTable("Purchases by supplier", new("Supplier"), new("Papers", 130, true), new("Total", 150, true));
        var docs = S.StockDocuments(f, t).Where(x => x.Kind == StockKind.Purchase).ToList();
        foreach (var g in docs.GroupBy(x => x.SupplierName == "" ? "(no supplier)" : x.SupplierName).OrderByDescending(g => g.Sum(x => x.Total))) d.Add(null, g.Key, g.Count().ToString(), Ui.M(g.Sum(x => x.Total)));
        d.Total = ["Total", docs.Count.ToString(), Ui.M(docs.Sum(x => x.Total))];
        return d;
    }

    static DataTable PurchasesByProduct(DateTime f, DateTime t)
    {
        var rows = S.PurchasesByProduct(f, t);
        var d = new DataTable("Purchases by product", new("Code", 55), new("Product"), new("Bought", 75, true), new("Unit", 65), new("Cost", 105, true), new("Cost of one", 95, true),
            new("Sent back", 130, true), new("Last bought", 95), new("Suppliers", 150))
            { Note = "Purchase papers in these dates, one line per product. Quantities are in single units, packs included. Cost of one is the average. Sent back = returned to suppliers, with what it was worth." };
        foreach (var r in rows)
            d.Add(r, r.Code, r.Name, Ui.Q(r.Bought), r.Unit, Ui.M(r.Cost), r.Bought == 0 ? "-" : Ui.M(r.AverageCost), r.Returned == 0 ? "" : $"{Ui.Q(r.Returned)} ({Ui.M(r.ReturnedCost)})",
                r.Last == DateTime.MinValue ? "" : r.Last.ToString("dd-MM-yyyy"), r.Suppliers == "" ? "(no supplier)" : r.Suppliers);
        d.Total = ["Total", "", "", "", Ui.M(rows.Sum(r => r.Cost)), "", rows.Sum(r => r.ReturnedCost) == 0 ? "" : Ui.M(rows.Sum(r => r.ReturnedCost)), "", ""];
        return d;
    }

    static DataTable TaxRates(DateTime f, DateTime t)
    {
        var rows = S.TaxByRate(f, t);
        var d = new DataTable("Tax by rate", new("Rate"), new("Bills", 80, true), new("Sales without tax", 150, true), new("Tax", 120, true), new("Sales with tax", 150, true))
            { Note = "Each tax rate on its own line, as the goods were sold. Refunds are taken off. Sales to tax-free customers count under No tax." };
        foreach (var r in rows) d.Add(r, r.RateText, r.Bills.ToString(), Ui.M(r.Net), Ui.M(r.Tax), Ui.M(r.Total));
        d.Total = ["Total", "", Ui.M(rows.Sum(r => r.Net)), Ui.M(rows.Sum(r => r.Tax)), Ui.M(rows.Sum(r => r.Total))];
        return d;
    }

    static DataTable Voids(DateTime f, DateTime t)
    {
        var rows = S.Voids(f, t);
        var d = new DataTable("Voided items", new("Date", 150), new("Sale", 90), new("Product"), new("Quantity", 90, true), new("Total", 110, true), new("Reason", 220), new("User", 110));
        foreach (var r in rows) d.Add(null, r);
        return d;
    }

    static string To(DateTime f, DateTime t) => f.Date == t.Date ? $"{f:dd-MM-yyyy}" : $"{f:dd-MM-yyyy} to {t:dd-MM-yyyy}";

    /// <summary>Everything about a day (or any dates) on one paper: who came, what was sold, the money, the cash, the stock.</summary>
    static DataTable Summary(DateTime f, DateTime t)
    {
        var s = S.Summary(f, t);
        var d = new DataTable("Day summary " + To(f, t), new("Part", 130), new("What"), new("Number", 110, true), new("Amount", 150, true))
            { Parts = true, Dated = true, Note = "Every bill is counted as one customer. Names are known only when a customer was chosen on the sale." };
        void Add(string part, string what, string number, string amount) => d.Add(null, part, what, number, amount);
        Add("Customers", "Customers served (bills)", s.Bills.ToString(), "");
        Add("Customers", "Bills with a customer's name", s.WithName.ToString(), "");
        Add("Customers", "Different named customers", s.People.ToString(), "");
        Add("Customers", "Bills without a name", s.NoName.ToString(), "");
        Add("Customers", "Average bill", "", s.Bills == 0 ? "-" : Ui.M(s.Sales / s.Bills));
        Add("Sales", "Sales", s.Bills.ToString(), Ui.M(s.Sales));
        Add("Sales", "Refunds", s.Refunds.ToString(), Ui.M(-s.RefundTotal));
        Add("Sales", "Sales after refunds", "", Ui.M(s.Net));
        Add("Sales", "Discounts given", "", Ui.M(s.Discount));
        Add("Sales", "Tax in it", "", Ui.M(s.Tax));
        foreach (var p in S.ByPayment(f, t).OrderByDescending(x => x.Amount)) Add("Paid by", p.Name + " (after refunds)", p.Count.ToString(), Ui.M(p.Amount));
        if (s.CreditCollected > 0) Add("Paid by", "Old credit paid", "", Ui.M(s.CreditCollected));
        Add("Register cash", "Cash from sales", "", Ui.M(s.CashSales));
        if (s.CashCollected > 0) Add("Register cash", "Credit paid in cash", "", Ui.M(s.CashCollected));
        Add("Register cash", "Refunds given in cash", "", Ui.M(-s.CashRefunds));
        Add("Register cash", "Cash put in", "", Ui.M(s.CashIn));
        Add("Register cash", "Cash taken out", "", Ui.M(-s.CashOut));
        Add("Register cash", "Cash more or less than before", "", Ui.M(s.CashChange));
        var p2 = S.ProfitTotal(f, t);
        var lost = S.LostCost(f, t);
        Add("Profit", "Sales without tax, after refunds", "", Ui.M(p2.Sales));
        Add("Profit", "What the sold goods cost", "", Ui.M(-p2.Cost));
        Add("Profit", "Earned on sales", p2.Margin, Ui.M(p2.Earned));
        if (lost > 0) { Add("Profit", "Expired, damaged and missing goods", "", Ui.M(-lost)); Add("Profit", "Left after them", "", Ui.M(p2.Earned - lost)); }
        var papers = S.StockDocuments(f, t);
        foreach (var k in new[] { StockKind.Purchase, StockKind.ReturnToSupplier })
            if (papers.Where(x => x.Kind == k).ToList() is { Count: > 0 } some) Add("Stock", StockDocument.Label(k), some.Count.ToString(), Ui.M(some.Sum(x => x.Total)));
        foreach (var why in LossReason.All)
            if (papers.Where(x => x.Loss == why).ToList() is { Count: > 0 } some) Add("Stock", "Lost: " + why.ToLower(), some.Count.ToString(), Ui.M(some.Sum(x => x.Total)));
        var stock = S.Stock(t);
        Add("Stock", "Products in stock at the end", stock.Count(r => r.Qty > 0).ToString(), "");
        Add("Stock", "Low or out of stock", stock.Count(r => r.IsLow && r.Product.Enabled).ToString(), "");
        Add("Stock", "Stock at cost price", "", Ui.M(stock.Sum(r => r.CostTotal)));
        Add("Stock", "Stock at sale price", "", Ui.M(stock.Sum(r => r.ValueTotal)));
        return d;
    }

    static DataTable CustomersByDay(DateTime f, DateTime t)
    {
        var list = S.CustomersByDay(f, t);
        var d = new DataTable("Customers by day", new("Date"), new("Customers served", 130, true), new("Different names", 120, true), new("Without a name", 120, true), new("Refunds", 80, true), new("Average bill", 110, true), new("Sales after refunds", 140, true))
            { Note = "Every bill is counted as one customer." };
        foreach (var x in list) d.Add(x, x.Day.ToString("dd-MM-yyyy"), x.Bills.ToString(), x.People.ToString(), x.NoName.ToString(), x.Refunds.ToString(), x.Bills == 0 ? "-" : Ui.M(x.Sales / x.Bills), Ui.M(x.Sales - x.RefundTotal));
        var bills = list.Sum(x => x.Bills);
        // The same person on two days is one name, so that column has no sum.
        d.Total = ["Total", bills.ToString(), "", list.Sum(x => x.NoName).ToString(), list.Sum(x => x.Refunds).ToString(), bills == 0 ? "-" : Ui.M(list.Sum(x => x.Sales) / bills), Ui.M(list.Sum(x => x.Sales - x.RefundTotal))];
        return d;
    }

    static DataTable Refunds(DateTime f, DateTime t)
    {
        var d = new DataTable("Refunds", new("Date", 125), new("Refund", 125), new("From bill", 125), new("Products"), new("Products went", 115), new("Out of register", 115, true), new("Refund total", 100, true), new("Reason", 130), new("Given back by", 110), new("Customer", 120));
        var (cash, total) = (0L, 0L);
        foreach (var x in S.Documents(f, t).Where(x => x.IsRefund))
        {
            var given = S.CashGiven(x.Id);
            (cash, total) = (cash + given, total + x.Total);
            d.Add(x, x.CreatedAt.ToString("dd-MM-yyyy HH:mm"), x.Number, x.RefundOf, string.Join(", ", S.Lines(x.Id).Select(l => $"{Ui.Q(l.Qty)} {l.NameAndPack}")), S.LossOfRefund(x.Id) is { } lost ? "Out: " + lost.Loss.ToLower() : "Back on shelf",
                Ui.M(given), Ui.M(x.Total), x.Note, string.Join(" + ", S.Tenders(x.Id).Select(p => p.Name)), x.CustomerName);
        }
        d.Total = ["Total", "", "", "", "", Ui.M(cash), Ui.M(total), "", "", ""];
        return d;
    }

    static DataTable Cash(DateTime f, DateTime t)
    {
        var moves = S.CashMoves(f, t);
        var many = S.ManyRegisters;
        TCol[] cols = [new("Date", 125), new("Type", 90), new("Number", 125), new("Description"), new("User", 110), new("In", 100, true), new("Out", 100, true)];
        var d = new DataTable("Cash in and out of the register", many ? [cols[0], new("Register", 100), .. cols[1..]] : cols);
        string[] Line(string a, string register, params string[] rest) => many ? [a, register, .. rest] : [a, .. rest];
        foreach (var m in moves)
            d.Add(m, Line(m.At.ToString("dd-MM-yyyy HH:mm"), m.Register, m.KindText, m.Number, m.Reason != "" ? m.Reason : m.Customer, m.User, m.Amount > 0 ? Ui.M(m.Amount) : "", m.Amount < 0 ? Ui.M(-m.Amount) : ""));
        d.Total = Line("Total", "", "", "", "", "", Ui.M(moves.Where(m => m.Amount > 0).Sum(m => m.Amount)), Ui.M(-moves.Where(m => m.Amount < 0).Sum(m => m.Amount)));
        return d;
    }

    static DataTable InHand(DateTime f, DateTime t)
    {
        var today = t.Date >= S.Now.Date;
        var rows = S.Stock(t).Where(r => r.Product.Enabled || r.Qty != 0).OrderBy(r => r.Product.Name).ToList();
        var d = new DataTable(today ? $"Stock in hand {S.Now:dd-MM-yyyy}" : $"Stock in hand at the end of {t:dd-MM-yyyy}", new("Code", 60), new("Product"), new("Group", 110), new("In stock", 85, true), new("Unit", 70), new("State", 90),
            new("Cost price", 90, true), new("At cost", 105, true), new("Sale price", 90, true), new("At sale price", 110, true))
            { Dated = true, Note = today ? "" : "The quantities are of that day; the prices are today's." };
        foreach (var r in rows)
            d.Add(r, r.Product.Code, r.Product.Name, r.Product.GroupName, Ui.Q(r.Qty), r.Product.UnitName, StockView.State(r), Ui.M(r.Product.Cost), Ui.M(r.CostTotal), Ui.M(r.Product.PriceWithTax), Ui.M(r.ValueTotal));
        d.Total = ["Total", "", "", "", "", "", "", Ui.M(rows.Sum(r => r.CostTotal)), "", Ui.M(rows.Sum(r => r.ValueTotal))];
        return d;
    }

    /// <summary>One line for each product and reason: what the shop found and what customers brought back, together.</summary>
    static DataTable Lost(DateTime f, DateTime t)
    {
        var d = new DataTable("Expired, spoiled and damaged", new("Why", 80), new("Code", 60), new("Product"), new("Found in shop", 105, true), new("Returned", 90, true), new("Lost in all", 90, true), new("Unit", 70), new("Cost value", 110, true))
            { Note = "Found in shop and returned by customers are added together for each product and reason." };
        var rows = S.LostStock(f, t);
        foreach (var x in rows) d.Add(null, x.Reason, x.Code, x.Name, Ui.Q(x.Found), Ui.Q(x.Returned), Ui.Q(x.Qty), x.Unit, Ui.M(x.Value));
        d.Total = ["Total", "", "", "", "", "", "", Ui.M(rows.Sum(x => x.Value))];
        return d;
    }

    static DataTable LostEach(DateTime f, DateTime t)
    {
        var d = new DataTable("Lost stock, every entry", new("Date", 125), new("Paper", 115), new("Why", 75), new("Product"), new("Quantity", 80, true), new("Unit", 70), new("Cost value", 95, true), new("Where from", 190), new("Customer", 120), new("Note", 150), new("User", 120));
        var rows = S.LostItems(f, t);
        foreach (var x in rows)
            d.Add(x.RefundId is { } r ? S.Document(r) : null, x.At.ToString("dd-MM-yyyy HH:mm"), x.Number, x.Reason, x.Name, Ui.Q(x.Qty), x.Unit, Ui.M(x.Value), x.Refund == "" ? "Found in the shop" : "Returned, " + x.Refund, x.Customer, x.Note, x.User);
        d.Total = ["Total", "", "", "", "", "", Ui.M(rows.Sum(x => x.Value)), "", "", "", ""];
        return d;
    }

    static DataTable OffersGiven(DateTime f, DateTime t)
    {
        var d = Amounts("Offers given", "Offer", S.ByOffer(f, t), true);
        d.Note = "Total is what the offers took off the price. A discount on the whole bill is counted with the items it was shared over.";
        return d;
    }

    static DataTable Drawer(DateTime f, DateTime t)
    {
        var d = new DataTable("Drawer opened without a sale", new("Date", 150), new("Register", 160), new("Why"), new("User", 160));
        foreach (var r in S.DrawerOpenings(f, t)) d.Add(null, r);
        return d;
    }

    /// <summary>Whole weeks, months or years: a part of one would mislead. Weeks and months show the whole year of the chosen dates.</summary>
    static DataTable ByPeriod(string title, PeriodKind kind, DateTime f, DateTime t)
    {
        (f, t) = kind == PeriodKind.Year ? (S.FirstSale, S.Now) : (new(f.Year, 1, 1), new(t.Year, 12, 31));
        var rows = S.PeriodRows(kind, f, t);
        var d = new DataTable(title, new(kind.ToString()), new("Bills", 80, true), new("Sales", 120, true), new("Given back", 110, true), new("Sales after refunds", 140, true), new("Average bill", 110, true), new("Earned", 120, true))
            { Dated = true, Note = kind == PeriodKind.Year ? "Every year since the first sale." : $"The whole of {(f.Year == t.Year ? f.Year : $"{f.Year} to {t.Year}")}. Earned is after cost and tax." };
        foreach (var r in rows) d.Add(r, r.Period.Dates, r.Bills.ToString(), Ui.M(r.Sales), Ui.M(r.Returned), Ui.M(r.Net), r.Bills == 0 ? "-" : Ui.M(r.Sales / r.Bills), Ui.M(r.Earned));
        var bills = rows.Sum(r => r.Bills);
        d.Total = ["Total", bills.ToString(), Ui.M(rows.Sum(r => r.Sales)), Ui.M(rows.Sum(r => r.Returned)), Ui.M(rows.Sum(r => r.Net)), bills == 0 ? "-" : Ui.M(rows.Sum(r => r.Sales) / bills), Ui.M(rows.Sum(r => r.Earned))];
        return d;
    }

    static readonly (string Name, Func<DateTime, DateTime, DataTable> Make)[] Reports =
    [
        ("Day summary", Summary), ("Customers by day", CustomersByDay), ("Refunds", Refunds), ("Cash in and out", Cash), ("Stock in hand", InHand),
        ("Profit by product", (f, t) => BuyingReports.Profit("Profit by product", "Product", S.ProfitByProduct(f, t), f, t)), ("Profit by day", (f, t) => BuyingReports.Profit("Profit by day", "Date", S.ProfitByDay(f, t).Select(x => x with { Name = Day(x.Name) }).ToList(), f, t)),
        ("Expiry dates", (_, _) => BuyingReports.Expiry()), ("What to buy", (_, _) => BuyingReports.ToBuy()), ("Money owed to suppliers", (_, _) => SupplierMoney.Owed()),
        ("Expired, spoiled, damaged", Lost), ("Lost stock, every entry", LostEach),
        ("Sales by product", (f, t) => Amounts("Sales by product", "Product", S.ByProduct(f, t), true)), ("Sales by product group", (f, t) => Amounts("Sales by product group", "Group", S.ByGroup(f, t), true)),
        ("Sales by customer", (f, t) => Amounts("Sales by customer", "Customer", S.ByCustomer(f, t), false)), ("Sales by user", (f, t) => Amounts("Sales by user", "User", S.ByUser(f, t), false)), ("Sales by register", (f, t) => Amounts("Sales by register", "Register", S.ByRegister(f, t), false)),
        ("Sales by payment type", (f, t) => Amounts("Sales by payment type", "Payment type", S.ByPayment(f, t), false)),
        ("Daily sales", (f, t) => Amounts("Daily sales", "Date", S.ByDay(f, t).Select(x => x with { Name = Day(x.Name) }), false, true)), ("Weekly sales", (f, t) => ByPeriod("Weekly sales", PeriodKind.Week, f, t)), ("Monthly sales", (f, t) => ByPeriod("Monthly sales", PeriodKind.Month, f, t)), ("Yearly sales", (f, t) => ByPeriod("Yearly sales", PeriodKind.Year, f, t)),
        ("Hourly sales", (f, t) => Amounts("Hourly sales", "Hour", S.ByHour(f, t).Select(x => x with { Name = x.Name + ":00" }), false, true)),
        ("Takeaway and dine in", (f, t) => Amounts("Takeaway and dine in", "Type", S.ByService(f, t), false)),
        ("Stock in and out", InOut), ("Low stock", (_, _) => LowStock()), ("Purchases by supplier", Purchases), ("Purchases by product", PurchasesByProduct), ("Tax by rate", TaxRates), ("Voided items", Voids), ("Offers given", OffersGiven), ("Drawer opened without a sale", Drawer),
    ];

    public ReportsView()
    {
        // These two mean nothing while there is only one kind of service, or only one till.
        var shown = Reports.Where(r => (r.Name != "Takeaway and dine in" || S.Service.ShowChoice) && (r.Name != "Drawer opened without a sale" || S.Flag("drawer.on")) && (r.Name != "Sales by register" || S.ManyRegisters)).ToList();
        foreach (var r in shown) _names.Items.Add(new ListBoxItem { Content = Ui.T(r.Name, 14), Tag = r.Make, Padding = new(14, 10, 14, 10) });
        _names.SelectedIndex = Math.Min(_last, shown.Count - 1);
        _names.SelectionChanged += (_, _) => { _last = _names.SelectedIndex; Load(); };
        _names.BorderThickness = new(0, 0, 1, 0);
        var foot = Ui.Panel(Ui.Col(_sum, _note), pad: 12);
        foot.BorderThickness = new(0, 1, 0, 0);
        _old = Ui.B("", () => Ui.Go(async () => { if (await Dialogs.OldReturn()) Load(); }));
        _old.Height = 36; _old.HorizontalAlignment = HorizontalAlignment.Left;
        var bar = Ui.Grid("", "auto,*,auto", Lists.Period(_span, Load), _old.At(0, 1), Ui.Row(Ui.B(Ui.Label(Glyph.Print, "Print", 14), () => Printer.Print(Full)).Margin(0, 0, 6, 0), Ui.B(Ui.Label(Glyph.Doc, "PDF", 14), () => Printer.Pdf(Full)).Margin(0, 0, 6, 0), Ui.B(Ui.Label(Glyph.Save, "Excel", 14), () => Printer.Excel(Full))).At(0, 2)).Margin(8, 8, 8, 8);
        Content = Ui.Grid("", "230,*", _names, Ui.Grid("auto,*,auto", "", bar, _list.At(1), foot.At(2)).At(0, 1));
        Load();
    }

    /// <summary>The dates go into the printed title.</summary>
    DataTable Full
    {
        get => _table.Dated ? _table : _table.Named($"{_table.Title} {_span.Text.Replace("–", "to")}");
    }

    void Load()
    {
        _table = ((Func<DateTime, DateTime, DataTable>)((ListBoxItem)_names.SelectedItem).Tag)(_span.From, _span.To);
        var old = _table.Title.StartsWith("Expired") || _table.Title.StartsWith("Lost") ? S.OldBadReturns().Count : 0;
        _old.Content = $"Earlier bad returns still in stock: {old}";
        _old.Visibility = old > 0 ? Visibility.Visible : Visibility.Collapsed;
        _sum.Text = _table.Total == null ? $"{_table.Rows.Count} lines" : _table.TotalText;
        _note.Text = _table.Note;
        _note.Visibility = _table.Note == "" ? Visibility.Collapsed : Visibility.Visible;
        _list.Content = _table.Rows.Count == 0 ? Lists.Empty("Nothing in this period") : Lists.View(_table, x => { if (x is SaleDocument d) Ui.Go(() => Dialogs.Bill(d.Number, d)); });
    }
}

// -------------------------------------------------------------- customers

/// <summary>Everybody on the left; the chosen one's own lists on the right: bills, every item, totals by product.</summary>
class CustomersView : UserControl
{
    static Shop S => Ui.Shop;
    readonly TextBox _search;
    readonly ComboBox _who = new() { ItemsSource = new[] { "Everyone", "Customers", "Suppliers", "Customers who owe" }, SelectedIndex = 0, Width = 160, Height = 36, Margin = new(0, 0, 10, 0) };
    readonly ContentControl _list = new() { Focusable = false }, _side = new() { Focusable = false };
    DataGrid _grid = null!;
    static int _tab;

    public CustomersView()
    {
        _search = Lists.Search("Name, phone or code", () => Load(), 210);
        _who.SelectionChanged += (_, _) => Load();
        Content = Ui.Grid("auto,auto,*", "4*,7*",
            Lists.Tools((Glyph.Refresh, "Refresh", () => Load()), (Glyph.Add, "New customer", () => Ui.Go(() => Edit(new()))), (Glyph.Add, "New supplier", () => Ui.Go(() => Edit(new() { IsCustomer = false, IsSupplier = true }))), (Glyph.Edit, "Edit", () => Ui.Go(() => Edit(_grid.Need<Customer>("somebody")))), (Glyph.Trash, "Delete", () => Ui.Go(Delete)),
                ("", "", () => { }), (Glyph.Down, "Import", () => Ui.Go(Import)), (Glyph.Save, "Export", Export)).At(0, 0, 1, 2),
            Ui.Row(_who, _search).Margin(8, 8, 8, 8).At(1), _list.At(2), _side.At(1, 1, 2));
        Load();
    }

    /// <summary>Adding somebody is free; changing somebody is a cashier's right. Deleting always asks for a manager.</summary>
    async Task Edit(Customer c) { if ((c.Id == 0 || await Counter.Allowed("lists")) && await Forms.Customer(c)) Load(c.Id); }

    async Task Delete()
    {
        var c = _grid.Need<Customer>("somebody");
        var kind = c.IsSupplier && !c.IsCustomer ? "supplier" : "customer";
        if (!await Counter.Manager($"Delete a {kind}") || !await Ui.Confirm($"Delete {kind}", $"Delete \"{c.Name}\"?\n\nPast bills and purchases keep the name.", "Delete", true)) return;
        S.DeleteCustomer(c);
        Load();
    }

    static void Export()
    {
        var t = new DataTable("Customers", Shop.CustomerColumns.Select(c => new TCol(c)).ToArray());
        foreach (var c in S.Customers())
            t.Add(c, c.Code, c.Name, c.Phone, c.Email, c.Address, c.TaxNumber, c.DiscountPercent == 0 ? "" : (c.DiscountPercent / 100m).ToString("0.##"), c.Card,
                c.IsCustomer && c.IsSupplier ? "Both" : c.IsSupplier ? "Supplier" : "Customer");
        Printer.Excel(t);
    }

    async Task Import()
    {
        if (!await Counter.Allowed("lists")) return; // a file changes the people who are here already
        using var held = Counter.Holding();
        if (!await Ui.Confirm("Import customers", $"Choose a .csv file. The first line must hold the column names:\n\n{string.Join(", ", Shop.CustomerColumns)}\n\nOnly Name is required. Type is Customer, Supplier or Both. " +
            "Somebody with the same code, phone or card is updated. What people owe is not imported. Export gives a file in this form.", "Choose file")) return;
        var d = new OpenFileDialog { Filter = "Excel / CSV file (*.csv)|*.csv" };
        if (d.ShowDialog() != true) return;
        string text;
        try { text = File.ReadAllText(d.FileName); } catch (IOException) { throw new ShopException("The file could not be read. Is it open in Excel?"); }
        var (added, updated) = S.ImportCustomers(Shop.ParseCsv(text));
        Load();
        Ui.Main.Toast($"{added} added, {updated} updated");
    }

    void Load(long select = 0)
    {
        var owed = S.Unpaid().Where(d => d.CustomerId != null).GroupBy(d => d.CustomerId!.Value).ToDictionary(g => g.Key, g => g.Sum(d => d.Owed));
        var people = S.Customers(_search.Text).Where(c => _who.SelectedIndex switch { 1 => c.IsCustomer, 2 => c.IsSupplier, 3 => owed.ContainsKey(c.Id), _ => true }).ToList();
        var t = new DataTable("Customers", new("Name"), new("Phone", 105), new("Type", 75), new("Owes", 85, true));
        foreach (var c in people) t.Add(c, c.Name, c.Phone, c.IsCustomer && c.IsSupplier ? "Both" : c.IsSupplier ? "Supplier" : "Customer", owed.TryGetValue(c.Id, out var o) ? Ui.M(o) : "");
        _grid = Lists.View(t, c => Ui.Go(() => Edit((Customer)c!)));
        _grid.SelectionChanged += (_, _) => Side(_grid.Picked<Customer>());
        _list.Content = people.Count == 0 ? Lists.Empty("Nobody here yet") : _grid;
        Side(null);
        if (people.Count > 0) _grid.SelectedIndex = Math.Max(0, people.FindIndex(c => c.Id == select));
    }

    void Side(Customer? c)
    {
        if (c == null) { _side.Content = null; return; }
        var bought = c.IsSupplier ? S.SupplierDocuments(c.Id) : [];
        var weOwe = bought.Sum(d => d.Left);
        var docs = S.CustomerDocuments(c.Id);
        var spent = docs.Sum(d => d.IsRefund ? -d.Total : d.Total);
        var owes = docs.Where(d => !d.IsRefund).Sum(d => d.Owed);
        static FrameworkElement Fact(string a, string b, string? colour = null) => Ui.Col(Ui.T(a, 12, false, "FgDim"), Ui.T(b, 18, true, colour)).Margin(0, 0, 30, 0);
        var about = string.Join("  ·  ", new[] { c.Phone, c.Address, c.Email, c.TaxNumber }.Where(x => x != ""));
        var head = Ui.Col(Ui.T(c.Name, 22, true), Ui.T(about == "" ? "No phone or address saved" : about, 13, false, "FgDim").Margin(0, 2, 0, 10),
            Ui.Row(Fact("Bills", docs.Count(d => !d.IsRefund).ToString()), Fact("Bought in total", Ui.M(spent)), Fact("Owes", Ui.M(owes), owes > 0 ? "Danger" : null), Fact("Last visit", docs.Count == 0 ? "---" : docs[0].CreatedAt.ToString("dd-MM-yyyy"))));
        var facts = (StackPanel)head.Children[2];
        if (!c.IsCustomer)
        {
            facts.Children.Clear();
            facts.Children.Add(Fact("Purchases", bought.Count(d => d.Kind == StockKind.Purchase).ToString()));
            facts.Children.Add(Fact("Bought from them", Ui.M(bought.Sum(d => d.Kind == StockKind.Purchase ? d.Total : -d.Total))));
            facts.Children.Add(Fact("Last purchase", bought.FirstOrDefault(d => d.Kind == StockKind.Purchase) is { } p1 ? p1.CreatedAt.ToString("dd-MM-yyyy") : "---"));
        }
        if (c.IsSupplier) facts.Children.Add(Fact(weOwe < 0 ? "They owe you" : "You owe them", Ui.M(Math.Abs(weOwe)), weOwe > 0 ? "Danger" : null));
        if (S.PointsOn && c.IsCustomer) ((StackPanel)head.Children[2]).Children.Add(Fact("Points", S.Points(c.Id).ToString(), "Success"));

        var host = new ContentControl { Focusable = false };
        DataTable table = null!;
        void Show(int tab)
        {
            _tab = tab;
            if (tab == 0)
            {
                table = new($"Items bought by {c.Name}", new("Date", 130), new("Receipt", 120), new("Product"), new("Quantity", 75, true), new("Price", 80, true), new("Total", 95, true));
                var items = S.CustomerItems(c.Id);
                foreach (var i in items) table.Add(null, i.At.ToString("dd-MM-yyyy HH:mm"), i.Number, i.NameAndPack, Ui.Q(i.Qty), Ui.M(i.Price), Ui.M(i.Total));
                table.Total = ["Total", "", "", "", "", Ui.M(items.Sum(i => i.Total))];
            }
            else if (tab == 1)
            {
                table = new($"Bills of {c.Name}", new("Receipt", 130), new("Date", 135), new("Payment"), new("Total", 95, true), new("Paid", 95, true), new("Status", 80));
                foreach (var d in docs) table.Add(d, d.Number, d.CreatedAt.ToString("dd-MM-yyyy HH:mm"), d.Payments, Ui.M(d.IsRefund ? -d.Total : d.Total), Ui.M(d.IsRefund ? -d.Paid : d.Paid), d.IsRefund ? "Refund" : d.StatusText);
                table.Total = ["Total", "", "", Ui.M(spent), "", ""];
            }
            else if (tab == 4) table = SupplierMoney.Of(c, bought);
            else if (tab == 3)
            {
                table = new($"Points of {c.Name}", new("Date", 135), new("What"), new("Receipt", 130), new("Points", 80, true), new("Left", 80, true), new("User", 110));
                foreach (var m in S.PointsHistory(c.Id)) table.Add(null, m.At.ToString("dd-MM-yyyy HH:mm"), m.What, m.Number, (m.Points > 0 ? "+" : "") + m.Points, m.Left.ToString(), m.User);
            }
            else
            {
                table = new($"Products bought by {c.Name}", new("Product"), new("Times", 80, true), new("Quantity", 100, true), new("Total", 110, true));
                foreach (var p in S.CustomerProducts(c.Id)) table.Add(null, p.Name, p.Count.ToString(), Ui.Q(p.Qty), Ui.M(p.Amount));
                table.Total = ["Total", "", "", Ui.M(spent)];
            }
            host.Content = table.Rows.Count == 0 ? Lists.Empty(tab == 4 ? "No purchases yet. Choose this supplier on a purchase and it is listed here." : "Nothing bought yet. Choose this customer on the sale screen (Customer button) and the sale is listed here.")
                : Lists.View(table, x => { if (x is SaleDocument d) Ui.Go(() => Paper(d)); if (x is StockDocument { Left: not 0 } o) Ui.Go(async () => { if (await SupplierMoney.Pay(o)) Side(c); }); });
        }
        var tabs = new StackPanel { Orientation = Orientation.Horizontal };
        var names = new List<(string Name, int Tab)>();
        if (c.IsCustomer || !c.IsSupplier || docs.Count > 0) names.AddRange([("Items bought", 0), ("Bills", 1), ("By product", 2)]);
        if (S.PointsOn && c.IsCustomer) names.Add(("Points", 3));
        if (c.IsSupplier) names.Add(("Purchases", 4));
        if (names.All(n => n.Tab != _tab)) _tab = names[0].Tab;
        for (var n = 0; n < names.Count; n++)
        {
            var i = names[n].Tab;
            var r = new RadioButton { Content = Ui.T(names[n].Name, 14), GroupName = "person", Height = 38, Padding = new(14, 0, 14, 0) };
            r.Checked += (_, _) => Show(i);
            tabs.Children.Add(r);
            if (i == _tab) r.IsChecked = true;
        }
        var acts = Ui.Row(Ui.B("Print", () => Printer.Print(table)), Ui.B("PDF", () => Printer.Pdf(table)).Margin(6, 0, 0, 0), Ui.B("Excel", () => Printer.Excel(table)).Margin(6, 0, 0, 0));
        if (S.PointsOn && c.IsCustomer) acts.Children.Insert(0, Ui.B("Change points", () => Ui.Go(async () => { if (await Forms.Points(c)) { _tab = 3; Side(c); } })).Margin(0, 0, 6, 0));
        var bar = Ui.Grid("", "*,auto", tabs, acts.At(0, 1));
        var p = Ui.Panel(Ui.Grid("auto,auto,*", "", head.Margin(14, 12, 14, 12), bar.Margin(8, 0, 8, 8).At(1), host.At(2)), "Bg");
        p.BorderThickness = new(1, 0, 0, 0);
        _side.Content = p;
    }

    static Task Paper(SaleDocument d) => Dialogs.Bill(d.Number, d);
}
