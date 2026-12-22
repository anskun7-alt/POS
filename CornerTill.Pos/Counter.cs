using System.Printing;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using CornerTill.Core;

namespace CornerTill.Pos;

/// <summary>What happens at the counter around a sale: a manager's permission, the cash drawer, the kitchen, tables, looking up a price.</summary>
static class Counter
{
    static Shop S => Ui.Shop;

    // ------------------------------------------------------------- permission

    /// <summary>True when this user may do it, or a manager types their PIN here.</summary>
    public static async Task<bool> Allowed(string right) => S.May(right) || await Pin(Shop.CashierRights.First(r => r.Key == right).Text, false);

    /// <summary>
    /// A manager is signed in, or one types their PIN here. For what no cashier may ever do on their own: deleting anything,
    /// unlocking a sale, the users.
    /// </summary>
    /// <param name="hold">The permission stays for the screen that is open, not for one piece of work.</param>
    public static async Task<bool> Manager(string what, bool hold = false) => S.CurrentUser.IsManager || await Pin(what, hold);

    static bool _held;

    /// <summary>The PIN is written into the audit trail, and so is the manager's name on what the cashier then changes.</summary>
    static async Task<bool> Pin(string what, bool hold)
    {
        if (await Ui.Number("Manager's PIN", "", $"{what}: a manager must allow it.", true) is not { } pin) return false;
        var manager = S.ManagerByPin(pin);
        S.NoteAllowed(what, manager);
        (S.Approver, _held) = (manager.Name, hold);
        EndWhenDone();
        Ui.Main.Toast($"Allowed by {manager.Name}");
        return true;
    }

    /// <summary>A permission is for one piece of work: it is over when the till is at rest again with no window open.</summary>
    internal static void EndWhenDone() => Ui.Main.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () => { if (!_held && !Ui.Main.HasDialog) Ui.Shop.Approver = ""; });

    /// <summary>Another screen, another section, somebody else: nothing is allowed any more.</summary>
    internal static void Release() { _held = false; Ui.Shop.Approver = ""; }

    /// <summary>Keeps the permission while a Windows file window is open, which lets the till come to rest in between.</summary>
    internal static IDisposable Holding()
    {
        var was = _held;
        _held = true;
        return new Later(() => { _held = was; EndWhenDone(); });
    }

    sealed class Later(Action end) : IDisposable { public void Dispose() => end(); }

    // ----------------------------------------------------------------- selling

    /// <summary>Takes the payment, then opens the drawer, prints for the kitchen and offers the receipt.</summary>
    public static async Task<SaleDocument> Sell(Order o, IReadOnlyList<PaymentPart> parts, long tendered = 0, ICollection<int>? rounds = null)
    {
        var fresh = Fresh(o);
        Safeguard.Stop();
        var d = S.Checkout(o, parts, tendered, rounds);
        if (parts.Any(p => p.Type.ChangeAllowed && p.Amount > 0)) Drawer();
        Kitchen(d.OrderNumber, o, fresh);
        await Dialogs.Paid(d);
        return d;
    }

    /// <summary>Does something that saves the sale, and sends what was new in it to the kitchen.</summary>
    public static void Saving(Order o, Action save)
    {
        var fresh = Fresh(o);
        save();
        Kitchen(o.Number, o, fresh);
    }

    static List<OrderItem> Fresh(Order o) => S.Setting("kitchen.printer") == "" ? [] : o.Items.Where(i => i.State == ItemState.New).ToList();

    static void Kitchen(string number, Order o, List<OrderItem> fresh)
    {
        if (fresh.Count == 0 || S.ForKitchen(fresh) is not { Count: > 0 } items) return;
        Ui.Try(() => Printer.To(S.Setting("kitchen.printer"), Receipt.Kitchen(number, o, items), "CornerTill kitchen"));
    }

    /// <summary>The cash button: exactly the amount, or the note the customer hands over.</summary>
    public static async Task Cash(long given)
    {
        var o = Ui.Order;
        if (!o.HasItems) throw new ShopException("There are no items to pay.");
        S.Prepare(o);
        var total = o.Totals.Total;
        await Sell(o, [new(CashType ?? throw new ShopException("No payment type gives change. Add Cash in Management, Payment types."), total)], Math.Max(given, total));
    }

    public static PaymentType? CashType => S.PaymentTypes(true).Where(t => t.ChangeAllowed && !t.CustomerRequired).OrderByDescending(t => t.Quick).FirstOrDefault();

    /// <summary>One button for each amount a customer is likely to hand over.</summary>
    public static UniformGrid Notes(long total, Action<long> give, double height = 58)
    {
        var row = new UniformGrid { Rows = 1, Margin = new(0, 0, -5, 0) };
        void Add(string big, string small, long v)
        {
            var (a, b) = (Ui.T(big, 18, true), Ui.T(small, 11));
            a.HorizontalAlignment = b.HorizontalAlignment = HorizontalAlignment.Center;
            b.Opacity = 0.75;
            var x = Ui.B(Ui.Col(a, b), () => give(v));
            x.MinWidth = 0; x.Height = height; x.Padding = new(2); x.Margin = new(0, 0, 5, 5); x.Focusable = false; x.IsEnabled = total > 0;
            row.Children.Add(x);
        }
        Add("Exact", "no change", total);
        foreach (var n in total > 0 ? CashNotes.For(total).Take(3) : [500_00, 1000_00, 5000_00]) Add(Money.Format(n, 0), total > 0 ? $"change {Money.Format(n - total, (n - total) % 100 == 0 ? 0 : 2)}" : " ", n);
        return row;
    }

    // ------------------------------------------------------------------ drawer

    /// <summary>The drawer hangs on the receipt printer and opens on a short command to it. Never holds up the sale.</summary>
    public static void Drawer()
    {
        if (!S.Flag("drawer.on")) return;
        var (printer, pin) = (S.Setting("receipt.printer"), (byte)(S.Setting("drawer.pin") == "1" ? 1 : 0));
        var ui = Ui.Main.Dispatcher;
        Task.Run(() =>
        {
            if (RawPrinter.Send(printer, [27, 112, pin, 50, 250])) return;
            ui.BeginInvoke(() => Ui.Main.Toast(printer == "" ? "The drawer did not open: choose the receipt printer in Settings." : $"The drawer did not open: {printer} did not answer.", "Danger"));
        });
    }

    public static async Task OpenDrawer()
    {
        if (!S.Flag("drawer.on")) throw new ShopException("The cash drawer is switched off. Switch it on in Settings, Receipt & printer.");
        if (!await Allowed("drawer")) return;
        S.LogDrawer("Opened without a sale");
        Drawer();
    }

    /// <summary>The first thing in the day: what is in the drawer before anything is sold.</summary>
    public static async Task StartingCash()
    {
        if (!S.NeedsStartingCash) return;
        if (await Ui.Number("Cash in the drawer", "0", "Count the cash before the first sale. Leave 0 if the drawer is empty.") is not { } typed) return;
        if (Ui.Amount(typed) is not 0 and var v) { S.AddCash(true, v, "Starting cash"); Ui.Main.Toast($"Starting cash: {Ui.M(v)}"); }
    }

    // ------------------------------------------------------------- price check

    /// <summary>Scan something to see its price, without selling it. Gives the product when it should go on the sale after all.</summary>
    public static async Task<Product?> PriceCheck()
    {
        var all = S.Products(true);
        var box = Ui.Box("", "Scan it, or type its name or code");
        box.Height = 46; box.FontSize = 17;
        var show = new ContentControl { Focusable = false, MinHeight = 190 };
        Product? found = null;
        void Look()
        {
            var q = box.Text.Trim();
            found = q == "" ? null : S.ProductByBarcode(q) ?? all.FirstOrDefault(p => p.Code.Equals(q, StringComparison.CurrentCultureIgnoreCase)) ?? all.FirstOrDefault(p => p.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase));
            if (found is not { } p) { show.Content = Lists.Empty(q == "" ? "The price is shown here" : "Nothing found"); return; }
            var col = Ui.Col(Ui.T(p.Name, 24, true, wrap: true), Ui.T($"{S.Setting("shop.currency")} {Ui.M(p.PriceWithTax)}", 46, true, "Accent"));
            foreach (var k in p.Packs) col.Children.Add(Ui.T($"{k.Label}: {Ui.M(p.PriceOf(k))}", 16));
            foreach (var o in S.OfferList(true).Where(o => o.Runs(S.Now) && (o.Products == null || o.Products.Contains(p.Id)))) col.Children.Add(Ui.T($"Offer: {o.Name} ({o.What})", 16, true, "Success"));
            col.Children.Add(Ui.T(p.IsDeal ? Contents(p) : p.IsService ? "" : $"{p.StockText(S.StockOf(p.Id))} in stock", 15, false, "FgDim", true).Margin(0, 8, 0, 0));
            show.Content = col;
        }
        box.TextChanged += (_, _) => Look();
        // Enter comes from the scanner: ready for the next one.
        box.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) { box.SelectAll(); e.Handled = true; } };
        Look();
        var body = Ui.Col(box, show.Margin(4, 18, 4, 0));
        body.Width = 560;
        var asked = Ui.Main.Ask("Price check", body, () => { if (found == null) throw new ShopException("Scan or type a product first."); }, "Add to sale", focus: box, cancelText: "Close");
        Ui.Main.TakeScans(code => { box.Text = code; box.SelectAll(); });
        return await asked ? found : null;
    }

    public static string Contents(Product deal) => string.Join(" + ", deal.Parts.Select(x => (x.Qty == Money.One ? "" : Ui.Q(x.Qty) + " ") + x.Name));

    // ----------------------------------------------------------- which product

    /// <summary>Choose one product by scanning or typing.</summary>
    public static async Task<Product?> PickProduct(string title, Func<Product, bool>? only = null)
    {
        var all = S.Products().Where(p => only == null || only(p)).ToList();
        var box = Ui.Box("", "Scan a barcode, or type a name or code");
        box.Height = 42;
        var list = new ListBox { Height = 360, Margin = new(0, 8, 0, 0), Focusable = false };
        void Fill()
        {
            list.Items.Clear();
            var q = box.Text.Trim();
            foreach (var p in all.Where(p => q == "" || p.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) || p.Code == q || p.AllBarcodes.Any(b => b.StartsWith(q))).Take(60))
                list.Items.Add(new ListBoxItem { Tag = p, Focusable = false, Content = Ui.Grid("", "*,auto", Ui.T(p.Name, 15, true), Ui.T(Ui.M(p.PriceWithTax), 14).At(0, 1)) });
            if (list.Items.Count > 0) list.SelectedIndex = 0;
        }
        box.TextChanged += (_, _) => Fill();
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Up or Key.Down) || list.Items.Count == 0) return;
            list.SelectedIndex = Math.Clamp(list.SelectedIndex + (e.Key == Key.Up ? -1 : 1), 0, list.Items.Count - 1);
            (list.SelectedItem as ListBoxItem)?.BringIntoView();
            e.Handled = true;
        };
        list.MouseDoubleClick += (_, _) => Ui.Main.Press();
        Fill();
        var body = Ui.Col(box, list);
        body.Width = 560;
        Product? chosen = null;
        var asked = Ui.Main.Ask(title, body, () => chosen = (list.SelectedItem as ListBoxItem)?.Tag as Product ?? throw new ShopException("No product matches."), "Select", focus: box);
        Ui.Main.TakeScans(code =>
        {
            if (ScanCode.Find(all, code) is not var (p, _)) { box.Text = code; box.SelectAll(); throw new ShopException("No product has this barcode."); }
            box.Text = p.Name;
            list.SelectedItem = list.Items.OfType<ListBoxItem>().FirstOrDefault(i => (i.Tag as Product)?.Id == p.Id);
            Ui.Main.Press();
        });
        return await asked ? chosen : null;
    }

    // ------------------------------------------------------------------ tables

    /// <summary>Every table: free ones take this sale, a busy one opens the sale that is on it.</summary>
    public static async Task<bool> Table(Order o)
    {
        var open = S.OpenOrders().ToDictionary(x => x.Number, StringComparer.CurrentCultureIgnoreCase);
        var col = new StackPanel { Width = 820 };
        DiningTable? picked = null;
        foreach (var area in S.Tables(true).GroupBy(t => t.Area))
        {
            if (area.Key != "") col.Children.Add(Ui.T(area.Key, 15, true).Margin(0, 8, 0, 6));
            var wrap = new WrapPanel();
            foreach (var t in area)
            {
                var busy = open.GetValueOrDefault(t.Name);
                var (a, b) = (Ui.T(t.Name, 17, true), Ui.T(busy == null ? "Free" : Ui.M(busy.Total), 13));
                a.HorizontalAlignment = b.HorizontalAlignment = HorizontalAlignment.Center;
                var x = Ui.B(Ui.Col(a, b.Margin(0, 4, 0, 0)), () => { picked = t; Ui.Main.Finish(); }, busy == null ? null : "GreenButton");
                x.Width = 154; x.Height = 78; x.Margin = new(0, 0, 8, 8);
                wrap.Children.Add(x);
            }
            col.Children.Add(wrap);
        }
        if (!await Ui.Main.Ask("Tables", col, () => { }, "Close", cancelText: null) || picked == null) return false;
        if (open.GetValueOrDefault(picked.Name) is { } there)
        {
            if (there.Id == o.Id) return false;
            if (!await Dialogs.LeaveSale()) return false;
            Ui.Order = S.LoadOrder(there.Id);
            Ui.Main.ToSale();
            return false;
        }
        S.SetOrderNumber(o, picked.Name);
        o.Service = ServiceType.DineIn;
        return true;
    }
}

/// <summary>Sends plain bytes to a printer, past the page drawing. Used only for the drawer's "open" command.</summary>
static partial class RawPrinter
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Doc { public string Name; public string? Output; public string Type; }

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool OpenPrinterW(string name, out IntPtr printer, IntPtr defaults);
    [DllImport("winspool.drv")] static extern bool ClosePrinter(IntPtr printer);
    [DllImport("winspool.drv", CharSet = CharSet.Unicode)] static extern int StartDocPrinterW(IntPtr printer, int level, ref Doc doc);
    [DllImport("winspool.drv")] static extern bool EndDocPrinter(IntPtr printer);
    [DllImport("winspool.drv")] static extern bool WritePrinter(IntPtr printer, byte[] data, int count, out int written);

    public static bool Send(string printer, byte[] data)
    {
        if (printer == "" || !OpenPrinterW(printer, out var h, IntPtr.Zero)) return false;
        try
        {
            var doc = new Doc { Name = "CornerTill drawer", Type = "RAW" };
            if (StartDocPrinterW(h, 1, ref doc) == 0) return false;
            var ok = WritePrinter(h, data, data.Length, out var sent) && sent == data.Length;
            EndDocPrinter(h);
            return ok;
        }
        finally { ClosePrinter(h); }
    }
}
