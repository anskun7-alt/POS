using System.IO;
using System.Windows;
using System.Windows.Controls;
using CornerTill.Core;
using Microsoft.Win32;

namespace CornerTill.Pos;

/// <summary>Every bill, with the paper slip on the right.</summary>
class HistoryPage : Page
{
    static Shop S => Ui.Shop;
    readonly Span _span = Span.Today;
    readonly TextBox _search;
    readonly ContentControl _list = new() { Focusable = false }, _side = new() { Focusable = false };
    readonly TextBlock _sum = Ui.T("", 14, true);
    readonly List<Register> _tills = [new() { Name = "All registers" }, .. S.Registers()];
    readonly ComboBox _till;
    DataTable _table = null!;

    public HistoryPage()
    {
        _till = Ui.Pick(_tills, r => r.Id == 0, 170);
        _till.Height = 36; _till.Margin = new(0, 0, 10, 0);
        _till.Visibility = _tills.Count > 2 ? Visibility.Visible : Visibility.Collapsed;
        _till.SelectionChanged += (_, _) => Load();
        _search = Lists.Search("Receipt number or customer", Load);
        var bar = Ui.Panel(Ui.Grid("", "auto,auto,auto,*,auto", Lists.Period(_span, Load), _till.At(0, 1), _search.At(0, 2), _sum.Margin(20, 0, 0, 0).At(0, 3),
            Ui.Row(Ui.B("Print", () => Printer.Print(_table)), Ui.B("PDF", () => Printer.Pdf(_table)).Margin(6, 0, 0, 0), Ui.B("Excel", () => Printer.Excel(_table)).Margin(6, 0, 0, 0)).At(0, 4)), "Bg", pad: 8);
        bar.BorderThickness = new(0, 0, 0, 1);
        Content = Ui.Grid("auto,auto,*", "*,340", Head("View sales history", Ui.Main.ToSale).At(0, 0, 1, 2), bar.At(1, 0, 1, 2), _list.At(2), _side.At(2, 1));
        Load();
    }

    void Load()
    {
        var docs = S.Documents(_span.From, _span.To, _search.Text, ((Register)_till.SelectedItem).Id);
        _table = new("Sales history", new("Number", 135), new("Type", 70), new("Date", 135), new("Customer"), new("User", 90), new("Payment", 130), new("Discount", 85, true), new("Tax", 80, true), new("Total", 100, true), new("Status", 80));
        foreach (var d in docs)
            _table.Add(d, d.Number, d.KindText, d.CreatedAt.ToString("dd-MM-yyyy HH:mm"), d.CustomerName, d.UserName, d.Payments, Ui.M(d.Discount), Ui.M(d.Tax), Ui.M(d.IsRefund ? -d.Total : d.Total), d.IsRefund ? "Refunded" : d.StatusText);
        var total = docs.Sum(d => d.IsRefund ? -d.Total : d.Total);
        _table.Total = ["Total", "", "", "", "", "", Ui.M(docs.Sum(d => d.IsRefund ? 0 : d.Discount)), Ui.M(docs.Sum(d => d.IsRefund ? -d.Tax : d.Tax)), Ui.M(total), ""];
        _sum.Text = $"{docs.Count} bills     Total {Ui.M(total)}";
        var g = Lists.View(_table);
        g.SelectionChanged += (_, _) => Side(g.Picked<SaleDocument>());
        _list.Content = docs.Count == 0 ? Lists.Empty("No sales in this period") : g;
        if (docs.Count > 0) g.SelectedIndex = 0; else Side(null);
    }

    void Side(SaleDocument? d)
    {
        if (d == null) { _side.Content = null; return; }
        var buttons = new StackPanel { Margin = new(10) };
        void Add(string glyph, string text, Action go, string? style = null) { var b = Ui.B(Ui.Label(glyph, text, 14), go, style); b.Height = 44; b.Margin = new(0, 0, 0, 6); buttons.Children.Add(b); }
        Add(Glyph.Print, Share.PrintText(d), () => Share.Print(d));
        Add(Glyph.Save, "Save as PDF", () => Share.SavePdf(d));
        Add(Glyph.Chat, "Send on WhatsApp", () => Ui.Go(() => Share.WhatsApp(d)));
        if (!d.IsRefund)
        {
            if (!d.IsPaid) Add(Glyph.Cash, "Collect payment", () => Ui.Go(async () => { if (await CreditPage.Collect(d)) Load(); }));
            Add(Glyph.Refund, "Refund", () => Ui.Go(async () => { if (await Dialogs.Refund(d)) Load(); }), "RedButton");
        }
        var paper = new ScrollViewer { Content = Receipt.Sale(d), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new(15, 15, 5, 15), Focusable = false };
        var p = Ui.Panel(Ui.Grid("*,auto", "", paper, buttons.At(1)), "Bg");
        p.BorderThickness = new(1, 0, 0, 0);
        _side.Content = p;
    }
}

/// <summary>Sales on credit, and the money coming in for them.</summary>
class CreditPage : Page
{
    static Shop S => Ui.Shop;
    readonly ContentControl _list = new() { Focusable = false };
    readonly TextBlock _sum = Ui.T("", 15, true);
    readonly TextBox _search;
    DataGrid? _grid;

    public CreditPage()
    {
        _search = Lists.Search("Customer or receipt number", Load);
        var collect = Ui.B(Ui.Label(Glyph.Cash, "Collect payment", 14), () => Ui.Go(Pay), "GreenButton");
        collect.Height = 36;
        var bar = Ui.Panel(Ui.Grid("", "auto,*,auto", _search, _sum.Margin(20, 0, 0, 0).At(0, 1), collect.At(0, 2)), "Bg", pad: 8);
        bar.BorderThickness = new(0, 0, 0, 1);
        Content = Ui.Grid("auto,auto,*", "", Head("Credit payments", Ui.Main.ToSale), bar.At(1), _list.At(2));
        Load();
    }

    void Load()
    {
        var q = _search.Text.Trim();
        var docs = S.Unpaid().Where(d => q == "" || d.CustomerName.Contains(q, StringComparison.CurrentCultureIgnoreCase) || d.Number.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        var t = new DataTable("Credit payments", new("Customer"), new("Receipt", 150), new("Date", 150), new("Total", 120, true), new("Paid", 120, true), new("Balance", 130, true));
        foreach (var d in docs) t.Add(d, d.CustomerName, d.Number, d.CreatedAt.ToString("dd-MM-yyyy HH:mm"), Ui.M(d.Total), Ui.M(d.Paid), Ui.M(d.Owed));
        _sum.Text = $"{docs.Count} unpaid     Balance {Ui.M(docs.Sum(d => d.Owed))}";
        _grid = Lists.View(t, _ => Ui.Go(Pay));
        _list.Content = docs.Count == 0 ? Lists.Empty("Nobody owes anything") : _grid;
        if (docs.Count > 0) _grid.SelectedIndex = 0;
    }

    async Task Pay() { if (await Collect((_grid ?? throw new ShopException("Nothing to collect.")).Need<SaleDocument>("a bill"))) Load(); }

    public static async Task<bool> Collect(SaleDocument d)
    {
        var amount = Ui.Box((d.Owed / 100m).ToString("0.##"));
        amount.FontSize = 30; amount.FontWeight = FontWeights.Bold; amount.TextAlignment = TextAlignment.Right; amount.Height = 56;
        var type = Ui.Pick(S.PaymentTypes(true).Where(p => p.MarkAsPaid && !p.IsPoints), p => p.ChangeAllowed, 265);
        if (type.SelectedItem == null) type.SelectedIndex = 0;
        var body = Ui.Col(Ui.T($"{d.CustomerName} · {d.Number}", 15, true), Ui.T($"Balance {Ui.M(d.Owed)}", 14, false, "Danger").Margin(0, 2, 0, 6), Ui.Field("Payment type", type), Ui.Field("Amount", amount), new NumPad(() => amount, null).Margin(0, 10, 0, 0));
        if (!await Ui.Main.Ask("Collect payment", body, () => S.CollectCredit(d.Id, (PaymentType)type.SelectedItem!, Ui.Amount(amount.Text)), "Collect", focus: amount)) return false;
        if (((PaymentType)type.SelectedItem!).ChangeAllowed) Counter.Drawer();
        Ui.Main.Toast("Payment saved");
        return true;
    }
}

class EndOfDayPage : Page
{
    static Shop S => Ui.Shop;
    readonly ContentControl _paper = new() { Focusable = false };
    ZReport? _shown;

    public EndOfDayPage() => Build();

    void Build()
    {
        var day = S.PreviewDay();
        Show(null);
        var many = S.ManyRegisters;
        var open = S.OpenOrders().Count(o => o.RegisterName == S.Register.Name);
        var close = Ui.B(Ui.Label(Glyph.Lock, "Close register", 16), () => Ui.Go(Close), "GreenButton");
        close.Height = 56; close.Margin = new(0, 0, 0, 8);
        var print = Ui.B(Ui.Label(Glyph.Print, "Print", 14), () => { Printer.Receipt(Receipt.Z(_shown ?? S.PreviewDay(), _shown != null, true)); Ui.Main.Toast("Report sent to the printer"); });
        print.Height = 44;
        var left = Ui.Col(close, print, Ui.T($"Day total {Ui.M(day.Total)}", 22, true, "Accent").Margin(0, 18, 0, 0), Ui.T($"Cash in drawer should be {Ui.M(day.CashInDrawer)}", 15, true).Margin(0, 6, 0, 0));
        if (many) left.Children.Insert(0, Ui.T(S.Register.Name, 22, true).Margin(0, 0, 0, 10));
        if (open > 0) left.Children.Add(Ui.T($"{open} saved sales are still open. Pay or void them before closing the register.", 13, false, "FgDim", true).Margin(0, 12, 0, 0));
        left.Margin = new(15);

        var t = new DataTable("History of Z reports", new("Number", many ? 150 : 80), new("Closed", 150), new("User"), new("Total", 120, true));
        foreach (var z in S.ZReports()) t.Add(z, many && z.RegisterName != "" ? $"{z.RegisterName} · {z.Number}" : z.Number.ToString(), z.CreatedAt.ToString("dd-MM-yyyy HH:mm"), z.UserName, Ui.M(z.Total));
        var g = Lists.View(t);
        g.SelectionChanged += (_, _) => { if (g.Picked<ZReport>() is { } z) Show(z); };
        var paper = new ScrollViewer { Content = _paper, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new(15), Focusable = false };
        Content = Ui.Grid("auto,*", "300,345,*", Head("End of day", Ui.Main.ToSale).At(0, 0, 1, 3), left.At(1), paper.At(1, 1),
            Ui.Grid("auto,*", "", Ui.Title("History of Z reports"), (t.Rows.Count == 0 ? Lists.Empty("No day has been closed yet") : g).At(1)).At(1, 2));
    }

    /// <summary>A closed day, or with null the day so far.</summary>
    void Show(ZReport? z) { _shown = z; _paper.Content = Receipt.Z(z ?? S.PreviewDay(), z != null); }

    async Task Close()
    {
        if (!await Counter.Allowed("close")) return;
        if (!await Ui.Confirm("Close register", "The day so far becomes a Z report and counting starts again from zero.", "Close register")) return;
        var z = S.CloseDay();
        Build();
        Show(z);
        Ui.Main.Toast($"Z report {z.Number} saved");
    }
}

/// <summary>
/// A cashier may open the settings, look at everything, and change what is theirs to choose: the colours and the printers.
/// The rest opens with a manager's PIN, or without one when the shop gives cashiers that right. Who may do what (Cashiers) and
/// the backups are a manager's in any case. Every change is written into the audit trail.
/// </summary>
class SettingsPage : Page
{
    static Shop S => Ui.Shop;
    readonly ContentControl _body = new() { Focusable = false };

    /// <summary>A manager typed their PIN on this screen. It is over when the settings are left.</summary>
    static bool _open;
    public static void Lock() => _open = false;
    static bool Boss => S.CurrentUser.IsManager || _open;
    static T Free<T>(T e) where T : FrameworkElement { e.Tag = "free"; return e; }

    FrameworkElement Tab(string name, Func<FrameworkElement> make)
    {
        var made = make();
        if (name is "Cashiers" or "Data & backup" ? Boss : Boss || S.May("settings")) return made;
        // Everything can be read; only what is marked free can be touched.
        if (made is Panel all) foreach (var x in all.Children.OfType<FrameworkElement>()) if (x is not TextBlock && x.Tag as string != "free") x.IsEnabled = false;
        var open = Ui.B(Ui.Label(Glyph.Unlock, "Unlock with a manager's PIN", 14), () => Ui.Go(async () =>
        {
            if (!await Counter.Manager("Change the till's settings", true)) return;
            _open = true;
            _body.Content = Tab(name, make).Margin(25, 15, 25, 25);
        }), "Solid");
        (open.Height, open.Padding) = (42, new(18, 0, 18, 0));
        var note = Ui.Panel(Ui.Grid("", "auto,*,auto", Ui.Icon(Glyph.Lock, 20, "FgDim").Margin(0, 0, 14, 0),
            Ui.T(name == "Cashiers" ? "What a cashier may do is decided by a manager." : name == "Data & backup" ? "You can save a backup copy. The rest is a manager's." : "You can look, and choose the colours and the printers. For the rest a manager types their PIN.", 14, wrap: true).At(0, 1), open.Margin(14, 0, 0, 0).At(0, 2)), "BgDark", pad: 14);
        note.CornerRadius = new(8);
        return Ui.Col(note.Margin(0, 0, 0, 6), made);
    }

    public SettingsPage() : this("General") { }

    public SettingsPage(string start)
    {
        var tabs = new StackPanel { Width = 210 };
        foreach (var (name, glyph, make) in new (string, string, Func<FrameworkElement>)[]
                 { ("General", Glyph.Settings, General), ("Order & payment", Glyph.Cash, OrderPayment), ("Cashiers", Glyph.Person, Cashiers), ("Stock", Glyph.Box, Stock), ("Receipt & printer", Glyph.Print, Paper), ("Drawer & screens", Glyph.Full, Devices), ("Loyalty points", Glyph.Star, Loyalty), ("Data & backup", Glyph.Save, Data) })
        {
            var r = new RadioButton { Content = Ui.Label(glyph, name, 14), GroupName = "settings", Style = (Style)Application.Current.Resources["SideTab"] };
            r.Checked += (_, _) => _body.Content = Tab(name, make).Margin(25, 15, 25, 25);
            tabs.Children.Add(r);
            if (name == start) r.IsChecked = true;
        }
        var side = Ui.Panel(tabs);
        side.BorderThickness = new(0, 0, 1, 0);
        Content = Ui.Grid("auto,*", "auto,*", Head("Settings", Ui.Main.ToSale).At(0, 0, 1, 2), side.At(1), new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false }.At(1, 1));
    }

    static FrameworkElement H(string t) => Ui.T(t, 17, true).Margin(0, 18, 0, 6);
    static CheckBox Flag(string text, string key) => Ui.Switch(text, S.Flag(key), on => S.Set(key, on, text));

    /// <summary>A setting that is typed. It is kept with each key, so leaving the page any way does not lose it; the audit trail gets one line, when the box is left.</summary>
    /// <param name="read">What is typed as it is stored; null = not usable, and the last good value comes back.</param>
    static TextBox Typed(string key, string label, string now, double width, Func<string, string?> read, string wrong = "")
    {
        var b = Ui.Box(now, "", width);
        b.TextChanged += (_, _) => { if (read(b.Text) is { } v && v != S.Setting(key)) S.Set(key, v); };
        var good = now;
        void Left()
        {
            var said = read(b.Text) != null;
            if (!said)
            {
                // Half a number ("" after "12") can have been kept on the way: what was there before is kept again.
                if (read(good) is { } old) S.Set(key, old);
                b.Text = good;
                if (wrong != "") Ui.Main.Toast(wrong, "Danger");
            }
            else if (b.Text != good) { S.Note("Settings", label, $"{good} → {b.Text}"); good = b.Text; }
        }
        b.LostFocus += (_, _) => Left();
        b.Unloaded += (_, _) => Left();
        return b;
    }

    /// <param name="label">What it is called in the audit trail.</param>
    static ComboBox Choice(string key, string label, params (string Value, string Text)[] items)
    {
        var c = new ComboBox { Width = 300, HorizontalAlignment = HorizontalAlignment.Left, ItemsSource = items.Select(i => i.Text).ToList(), SelectedIndex = Math.Max(0, Array.FindIndex(items, i => i.Value == S.Setting(key))) };
        var was = c.SelectedIndex;
        c.SelectionChanged += (_, _) =>
        {
            S.Set(key, items[c.SelectedIndex].Value);
            S.Note("Settings", label, $"{items[was].Text} → {items[c.SelectedIndex].Text}");
            was = c.SelectedIndex;
        };
        return c;
    }

    static FrameworkElement General()
    {
        var theme = Choice("theme", "Colour scheme", ("dark", "Dark"), ("light", "Light"));
        theme.SelectionChanged += (_, _) => { App.ApplyTheme(S.Setting("theme")); Ui.Main.Show(new SettingsPage()); };
        static string[] Range(int a, int b) => Enumerable.Range(a, b - a + 1).Select(n => n.ToString()).ToArray();
        var layout = new ComboBox { Width = 300, HorizontalAlignment = HorizontalAlignment.Left, ItemsSource = LayoutChoice.All.Select(x => x.Name).ToList(), SelectedIndex = Array.FindIndex(LayoutChoice.All, x => x.Key == S.Layout) };
        layout.SelectionChanged += (_, _) => Ui.Go(() => LayoutChoice.ForAll(layout));
        var till = Ui.Pick(S.Registers(true), r => r.IsThis);
        till.SelectionChanged += (_, _) => { if (!Ui.Try(() => S.UseRegister((Register)till.SelectedItem))) Ui.Main.Show(new SettingsPage()); };
        return Ui.Col(H("Register"), Ui.Field("This computer is", till), Ui.T("New registers are added under Management › Registers.", 13, false, "FgDim").Margin(0, 6, 0, 0), H("Look"), Free(Ui.Field("Colour scheme", theme)),
            Ui.Field("Sale screen for everybody (each cashier can change their own with the Layout button)", layout), Flag("Ask who it is for when a sale is put on hold", "hold.ask"),
            H("Size of the product tiles (Product tiles layout)"), Ui.Row(Ui.Field("Columns", Choice("grid.columns", "Product tiles: columns", Range(3, 8).Select(x => (x, x)).ToArray())).Margin(0, 0, 20, 0), Ui.Field("Rows", Choice("grid.rows", "Product tiles: rows", Range(3, 8).Select(x => (x, x)).ToArray()))),
            H("Buttons on the top bar (Product tiles layout)"), Flag("Search", "bar.search"), Flag("Customer", "bar.customer"), Flag("Discount", "bar.discount"), Flag("Price", "bar.price"), Flag("Comment", "bar.comment"), Flag("Transfer", "bar.transfer"), Flag("New sale", "bar.new"), Flag("Refund", "bar.refund"));
    }

    static FrameworkElement OrderPayment()
    {
        var qty = Typed("order.defaultQty", "Default quantity", S.Setting("order.defaultQty"), 120, t => Money.TryParseQty(t, out var q) && q > 0 ? Ui.Q(q).Replace(",", "") : null, "Enter a number above zero.");
        return Ui.Col(H("Service"),
            Ui.Switch("Takeaway", S.Service.TakeawayOn, on => S.SetService(ServiceType.Takeaway, on)), Ui.Switch("Dine in", S.Service.DineInOn, on => S.SetService(ServiceType.DineIn, on)),
            Ui.T("The choice is shown on the sale screen only when both are on.", 13, false, "FgDim"),
            H("Order"), Ui.Field("Default quantity", qty), Flag("A separate row for each item added", "order.rowPerItem"), Flag("Sound when a barcode is scanned", "sound"), Flag("Order numbers start again when the day is closed", "order.resetOnClose"), Flag("Leave out the paisa: a total of 2,175.40 becomes 2,175", "total.whole"),
            H("Payment"), Flag("Show the receipt preview on the payment screen", "payment.showItems"), Flag("Ask before a quick payment (F12)", "payment.quickConfirm"), Flag("Ask for the cash in the drawer before the first sale of the day", "cash.askStart"),
            H("Void"), Flag("Ask for a reason when a saved item is voided", "void.requireReason"), Flag("Keep a record of unsaved items that were removed", "void.trackNew"));
    }

    static FrameworkElement Cashiers()
    {
        var col = Ui.Col(H("A cashier may, without asking"));
        foreach (var (key, text) in Shop.CashierRights) col.Children.Add(Flag(text, "cashier." + key));
        col.Children.Add(Ui.T("Adding a product, a customer or a supplier is always free. Deleting anything always needs a manager's PIN, and so do the users, the registers, the company and the audit trail.", 13, false, "FgDim", true).Margin(0, 10, 0, 0));
        col.Children.Add(Ui.T("When one is off, the till asks for a manager's PIN at that moment. A manager needs a PIN for this: Management, Users & security.", 13, false, "FgDim", true).Margin(0, 8, 0, 0));
        return col;
    }

    static FrameworkElement Stock()
    {
        var average = Flag("Average it with the cost of what was still in stock", "stock.averageCost");
        average.IsEnabled = S.Flag("stock.updateCost");
        var newest = Ui.Switch("A purchase changes the product's cost", S.Flag("stock.updateCost"), on => { S.Set("stock.updateCost", on); average.IsEnabled = on; });
        var mark = Typed("scale.mark", "The scale label starts with", S.Setting("scale.mark"), 120, t => t.Trim() is { Length: 2 } m && m.All(char.IsAsciiDigit) ? m : null, "Enter 2 digits.");
        return Ui.Col(H("Stock"), Flag("Prevent negative inventory (cannot sell more than is in stock)", "stock.prevent"), newest, average.Margin(26, 0, 0, 0),
            H("Labels from a scale"), Flag("Read the weight from a scale's barcode label", "scale.on"), Ui.Field("The label starts with", mark),
            Ui.T("The label must hold: these 2 digits, 5 digits for the product's code, 5 digits for the weight in grams, 1 check digit. The product needs a unit that is sold in parts, like Kg.", 13, false, "FgDim", true).Margin(0, 6, 0, 0));
    }

    static ComboBox PrinterChoice(string key, string none, string label)
    {
        var names = Printer.Names();
        var c = new ComboBox { Width = 420, HorizontalAlignment = HorizontalAlignment.Left, ItemsSource = names.Prepend(none).ToList(), SelectedIndex = names.IndexOf(S.Setting(key)) + 1 };
        c.SelectionChanged += (_, _) => S.Set(key, c.SelectedIndex <= 0 ? "" : names[c.SelectedIndex - 1], label);
        return c;
    }

    static FrameworkElement Devices()
    {
        var test = Ui.B("Open it now (test)", () => { if (!S.Flag("drawer.on")) throw new ShopException("Switch the drawer on first."); S.LogDrawer("Test from Settings"); Counter.Drawer(); });
        test.HorizontalAlignment = HorizontalAlignment.Left; test.Height = 38;
        return Ui.Col(H("Cash drawer"), Flag("A cash drawer is connected to the receipt printer", "drawer.on"),
            Ui.T("It opens after a cash sale, a cash refund and cash in / out. \"Open drawer\" under More opens it without a sale, and every such opening is written down (Reporting).", 13, false, "FgDim", true),
            Ui.Field("Plug of the drawer (try the other one if it stays shut)", Choice("drawer.pin", "Plug of the drawer", ("0", "First (most printers)"), ("1", "Second"))), test.Margin(0, 10, 0, 0),
            H("Screen for the customer"), Ui.Switch("Show the sale on a second screen", S.Flag("device.customerScreen"), on =>
            {
                S.Set("device.customerScreen", on);
                if (CustomerScreen.Apply(Window.GetWindow(Ui.Main))) { CustomerScreen.Show(Ui.Order); S.Note("Settings", "Show the sale on a second screen", on ? "Off → On" : "On → Off"); return; }
                S.Set("device.customerScreen", false);
                throw new ShopException("Windows sees only one screen. Connect the second one and choose Extend in the Windows display settings.");
            }),
            Ui.T("The customer sees the items, the total and the change, and the running offers while nothing is being sold.", 13, false, "FgDim", true),
            H("Kitchen"), Free(Ui.Field("Kitchen printer", PrinterChoice("kitchen.printer", "No kitchen printer", "Kitchen printer"))),
            Ui.T("New items are printed there without prices when a sale is put on hold or paid. Groups the kitchen does not make are switched off under Management, Products, Edit group.", 13, false, "FgDim", true).Margin(0, 6, 0, 0));
    }

    static FrameworkElement Loyalty()
    {
        static TextBox Whole(string key, Func<string, string?> read, string now, string label) => Typed(key, label, now, 140, read, "Enter a number above zero.");
        var rs = S.Setting("shop.currency");
        var per = Whole("points.per", t => int.TryParse(t.Trim(), out var n) && n > 0 ? n.ToString() : null, S.Setting("points.per"), "One point for every amount spent");
        var worth = Whole("points.worth", t => Money.TryParse(t, out var v) && v is > 0 and < int.MaxValue ? v.ToString() : null, (S.Number("points.worth") / 100m).ToString("0.##"), "One point pays for");
        return Ui.Col(H("Loyalty points"), Flag("Give customers points", "points.on"),
            Ui.Field($"One point for every ({rs} spent)", per), Ui.Field($"One point pays for ({rs})", worth),
            Ui.T("Points are counted when a customer is chosen on the sale, or their card is scanned. They can pay with \"Loyalty points\" on the payment screen. A refund takes the points back. The card's number is kept on the customer (Customers & suppliers).", 13, false, "FgDim", true).Margin(0, 10, 0, 0));
    }

    static FrameworkElement Paper()
    {
        var printer = PrinterChoice("receipt.printer", "Ask the first time", "Receipt printer");
        var foot = Typed("receipt.footer", "Last line of the receipt", S.Setting("receipt.footer"), 420, t => t);
        return Ui.Col(H("Printer"), Free(Ui.Field("Receipt printer", printer)), Free(Ui.Field("Paper width", Choice("receipt.width", "Paper width", ("80", "80 mm"), ("58", "58 mm")))),
            H("Receipt numbers"), BillFormatChoice.Setting(), H("Receipt"), Flag("Show the receipt window after each sale", "receipt.ask"), Flag("Barcode at the foot of the receipt (scan it for a refund)", "receipt.barcode"),
            H("Second copy for the shop to keep"), Flag("For a refund (the customer signs it)", "receipt.shopCopy.refund"), Flag("For a sale on credit (the customer signs it)", "receipt.shopCopy.credit"), Flag("For every other sale", "receipt.shopCopy.sale"),
            H("Text"), Ui.Field("Last line of the receipt", foot),
            Ui.T("The shop's name, address and phone are under Management › My company.", 13, false, "FgDim").Margin(0, 10, 0, 0));
    }

    static async Task Restore()
    {
        if (!S.CurrentUser.IsManager) throw new ShopException("Only a manager can bring back a backup.");
        if (Ui.Order.NewItems > 0) throw new ShopException("The sale on the screen is not saved. Finish or clear it first.");
        var d = new OpenFileDialog { Title = "Choose the backup", Filter = "CornerTill backup (*.db)|*.db" };
        if (d.ShowDialog() != true) return;
        await Restore(d.FileName);
    }

    internal static async Task Restore(string file)
    {
        var b = Shop.ReadBackup(file);
        if (!await Ui.Confirm("Bring back a backup", $"{Path.GetFileName(file)}\n\nShop: {b.ShopName}\nProducts: {b.Products}\nBills: {b.Bills}\nLast bill: {(b.LastBill is { } at ? at.ToString("dd-MM-yyyy HH:mm") : "none")}\n\n" +
            "The till goes back to this. Sales, stock and changes made after it will not be in the till any more; they stay in a file saved next to the data. Then you sign in with the names and PINs of the backup.", "Bring it back", true)) return;
        var (shop, saved, problem) = S.Restore(App.DataFile, file);
        Ui.Shop = shop;
        Ui.Order = new();
        App.ApplyTheme(shop.Setting("theme"));
        Ui.Main.Start();
        if (problem != null) Ui.Main.Toast("The backup was not brought back; nothing was changed. " + problem, "Danger");
        else Ui.Main.Toast("The backup is back. What was here before is in the file " + Path.GetFileName(saved));
    }

    static FrameworkElement Data()
    {
        var copy = Ui.B(Ui.Label(Glyph.Save, "Save a backup copy", 14), () =>
        {
            var d = new SaveFileDialog { FileName = $"CornerTill backup {S.Now:dd-MM-yyyy HHmm}.db", Filter = "CornerTill backup (*.db)|*.db", OverwritePrompt = false };
            if (d.ShowDialog() != true) return;
            S.Backup(d.FileName);
            S.Note("Data", "Backup copy saved", d.FileName);
            Ui.Main.Toast("Backup saved: " + d.FileName);
        });
        copy.HorizontalAlignment = HorizontalAlignment.Left; copy.Height = 44;
        Free(copy);
        var back = Ui.B(Ui.Label(Glyph.Refresh, "Bring back a backup", 14), () => Ui.Go(Restore));
        back.HorizontalAlignment = HorizontalAlignment.Left; back.Height = 44;
        var folder = Ui.T("", 14, true, null, true);
        void Say() => folder.Text = $"{Safeguard.Folder}\nLast copy: {(Shop.LastDaily(Safeguard.Folder) is { } at ? at.ToString("dd-MM-yyyy HH:mm") : "none yet")}";
        Say();
        var pick = Ui.B(Ui.Label(Glyph.Folder, "Choose another folder", 14), () =>
        {
            var d = new OpenFolderDialog { Title = "Where the daily copies go" };
            if (d.ShowDialog() != true) return;
            var was = S.Setting("backup.folder");
            S.Set("backup.folder", d.FolderName);
            if (Safeguard.Copy(true) is { } no) { S.Set("backup.folder", was); throw new ShopException(no); }
            S.Note("Settings", "Folder for the daily copies", $"{(was == "" ? "(the usual one)" : was)} → {d.FolderName}");
            Say();
            Ui.Main.Toast("Copy made in " + d.FolderName);
        });
        pick.HorizontalAlignment = HorizontalAlignment.Left; pick.Height = 40;
        return Ui.Col(H("A copy every day"), Flag("Save a copy of everything each day, by itself (the newest 30 are kept)", "backup.auto"), folder.Margin(0, 6, 0, 8),
            Ui.T("Best is a USB stick that stays in, or a OneDrive folder. A copy on the same disk does not help when the disk breaks.", 13, false, "FgDim", true).Margin(0, 0, 0, 8), pick,
            H("Backup by hand"), Ui.T("Keep a copy on a USB stick or another computer. Everything is in this one file: products, sales, stock and customers.", 14, false, "FgDim", true).Margin(0, 0, 0, 10), copy,
            H("Bring back a backup"), Ui.T("When this computer is new, or the data was damaged. Everything goes back to the day of the backup. What is here now is saved in a file of its own first.", 14, false, "FgDim", true).Margin(0, 0, 0, 10), back,
            H("Where the data is"), Ui.T(Path.GetDirectoryName(App.DataFile) ?? "", 14, false, "FgDim", true));
    }
}
