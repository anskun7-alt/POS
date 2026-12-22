using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CornerTill.Core;
using CornerTill.Pos;

// Shots <empty folder> [width] [height]: demo data in memory, one PNG per screen.
static class Program
{
    static HwndSource _host = null!;
    static MainView _m = null!;
    static string _out = "";
    static int _w = 1366, _h = 768;

    [STAThread]
    static int Main(string[] args)
    {
        _out = args[0];
        if (args.Length > 2) (_w, _h) = (int.Parse(args[1]), int.Parse(args[2]));
        Directory.CreateDirectory(_out);
        var now = new DateTime(2026, 12, 15, 18, 20, 0);
        var clock = now;
        var s = new Shop(":memory:", () => clock);
        s.SignIn(s.Users().First(u => u.IsManager), "");
        Demo(s, now, t => clock = t);
        s.SetMine("tour.done", "1");
        clock = now;

        // Styles only: no window, and never the shop's real data file.
        App.StylesOnly = true;
        var app = new App();
        app.InitializeComponent();
        App.ApplyTheme("dark");
        Ui.Shop = s;
        // A window that is never shown: style 0 has no "visible" bit.
        _host = new HwndSource(new HwndSourceParameters("shots") { Width = _w * 3, Height = _h * 3, WindowStyle = 0 });
        Ui.Main = _m = new MainView { Width = _w, Height = _h, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        _host.RootVisual = new Grid { Children = { _m } };
        _m.NewSale();
        if (args.Contains("new")) { NewPapers(s, now); return 0; }
        if (args.Contains("cashier")) { CashierOffice(s); return 0; }

        Shot("01_sale_empty");
        var goods = s.Products().Where(p => p.UseDefaultQuantity).ToList();
        for (var i = 0; i < 6; i++) Ui.Order.Add(goods[i * 2], (i % 3 + 1) * 1000, false, now.AddMinutes(-6 + i));
        Ui.Order.Customer = s.Customers()[0];
        Ui.Order.Items[1].Discount = new(DiscountKind.Percent, 1000);
        _m.ToSale();
        Shot("02_sale");
        Button Look() => All<Button>(_m).First(b => All<TextBlock>(b).Any(x => x.Text is "Light" or "Dark"));
        void SwitchLook() => Look().RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        var before = Ui.Order.Totals.Total; SwitchLook(); Follow(); Shot("02_sale_light");
        if (s.Setting("theme") != "light" || Ui.Order.Totals.Total != before || !ReferenceEquals(_m.Current, _m.Sale)) throw new Exception("The look did not switch, or the sale was lost.");
        SwitchLook(); Follow(); if (s.Setting("theme") != "dark") throw new Exception("The look did not switch back.");
        Find<TextBox>(_m)!.Text = "co";
        Shot("03_sale_search");
        _m.ToSale();
        _m.OpenMenu(); Shot("04_menu"); _m.CloseMenu();
        _m.Show(new PaymentPage()); Shot("05_payment");
        _m.ToSale();
        Ask(Dialogs.Discount(Ui.Order, Ui.Order.Items[0]), "06_discount");
        Ask(Dialogs.CashInOut(), "07_cash");
        Ui.Order.Customer = null; Ask(Dialogs.ChooseCustomer(Ui.Order), "08_customer"); Ui.Order.Customer = s.Customers()[0];
        var bill = s.Documents(now.AddDays(-9), now).Where(x => !x.IsRefund && x.Discount > 0).FirstOrDefault(x => s.Lines(x.Id).Count > 2) ?? s.Documents(now.AddDays(-9), now).First(x => !x.IsRefund && s.Lines(x.Id).Count > 2);
        var back = Dialogs.Refund(bill); Pump(); All<TextBox>(_m).Where(b => b.Text == "0").Take(2).ToList().ForEach(b => b.Text = "1"); All<TextBox>(_m).First(b => b.Tag as string == "Why is it coming back?").Text = "Spoiled"; Ask(back, "09_refund");
        Ask(Dialogs.Refund(), "41_find_bill");
        var taxed = s.Products().First(p => p.Name == "Cola 345 ml"); s.SaveTax(new() { Name = "GST", Rate = 1800 }); taxed.TaxIds = [s.Taxes()[^1].Id]; taxed.TaxIncluded = true; s.SaveProduct(taxed); taxed = s.Products().First(p => p.Id == taxed.Id);
        s.Set("shop.branch", "Main branch"); s.Set("shop.address", "12 Market Road"); s.Set("shop.phone", "021-0000000");
        var o2 = s.NewOrder(); o2.Customer = s.Customers()[0]; o2.Add(taxed, 5000, false, now); o2.Add(s.Products().First(p => p.Name == "Toffee"), 1000, false, now, s.Products().First(p => p.Name == "Toffee").Packs[0]); o2.Items[0].Discount = new(DiscountKind.Percent, 1000); o2.Discount = new(DiscountKind.Percent, 500);
        var sold = s.Checkout(o2, [new(s.PaymentTypes()[0], o2.Totals.Total)], 100000);
        Ask(Dialogs.Bill("Sale completed", sold), "42_receipt");
        var returned = s.Refund(sold.Id, s.PaymentTypes()[0], "Damaged", new Dictionary<long, long> { [s.Lines(sold.Id)[0].Id] = 2000 });
        Ask(Dialogs.Bill("Refund completed", returned), "43_refund_receipt");
        Pdf.Save(Path.Combine(_out, "receipt.pdf"), Receipt.Sale(sold));
        var list = new DataTable("Products", new("Code", 55), new("Name"), new("Price", 90, true)); foreach (var p in s.Products()) list.Add(p, p.Code, p.Name, Ui.M(p.PriceWithTax)); Pdf.Save(Path.Combine(_out, "list.pdf"), Printer.Pages(list, 794, 1123));
        Pdf.Save(Path.Combine(_out, "receipt_printer.pdf"), Receipt.Sale(sold, true));
        Pdf.Save(Path.Combine(_out, "refund_shop_copy.pdf"), Receipt.Sale(returned, true, ReceiptCopy.Shop));
        _m.Show(new SettingsPage("Receipt & printer")); Shot("45_settings_receipt"); _m.ToSale();
        s.SaveStock(StockKind.LossAndDamage, [new() { Product = taxed, Qty = 3000, Cost = taxed.Cost }], note: "Found on the shelf", loss: "Damaged");
        s.SaveStock(StockKind.LossAndDamage, [new() { Product = goods[1], Qty = 5000, Cost = goods[1].Cost }], loss: "Expired");
        s.Refund(s.Documents(now.AddDays(-5), now).First(x => !x.IsRefund && x.IsPaid && s.Lines(x.Id).All(l => l.Left > 0)).Id, s.PaymentTypes()[0], "Expired", loss: ""); s.Set("loss.oldUntil", "100000");
        var lossPaper = new StockPaperPage(StockKind.LossAndDamage); _m.Show(lossPaper); lossPaper.Add(taxed); Shot("57_loss_paper"); Ask(Dialogs.OldReturn(), "58_old_return");
        // The new reports, each with its print view on a page and on the receipt roll.
        foreach (var name in new[] { "Day summary", "Customers by day", "Refunds", "Cash in and out", "Stock in hand", "Expired, spoiled, damaged", "Lost stock, every entry" })
        {
            _m.Show(new ManagementPage("Reporting")); Pump();
            var names = All<ListBox>(_m).First(l => l.Items.Count > 10);
            names.SelectedItem = names.Items.Cast<ListBoxItem>().First(i => i.Content is TextBlock b && b.Text == name);
            var file = "5" + names.SelectedIndex + "_report_" + name.Split(' ')[0].Trim(',').ToLower();
            Shot(file);
            All<Button>(_m).First(b => All<TextBlock>(b).Any(x => x.Text == "Print")).RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Shot(file + "_print");
            var papers = All<ComboBox>(_m).First(c => c.Items.Count == 3 && c.Items[2] as string == "Receipt roll");
            papers.SelectedIndex = 2; Shot(file + "_roll"); papers.SelectedIndex = 0;
            while (_m.HasDialog) _m.OnKey(Key.Escape);
        }
        var big = new DataTable("A long list", new("Code", 70), new("Product"), new("In stock", 90, true)) { Total = ["Total", "", "650"] };
        for (var i = 1; i <= 130; i++) big.Add(null, i.ToString(), "Product " + i, "5");
        Pdf.Save(Path.Combine(_out, "long_list.pdf"), Printer.Pages(big, 794, 1123));
        var longer = Preview.Open(big); Pump(); foreach (var v in All<ScrollViewer>(_m)) v.ScrollToVerticalOffset(1130); Ask(longer, "56_long_list_page_2");
        _m.ToSale();
        var form = Forms.Product(taxed); Pump(); All<RadioButton>(_m).First(r => r.Content is TextBlock { Text: "Price & tax" }).IsChecked = true; Ask(form, "44_tax");
        Ask(Dialogs.Period(now.AddDays(-10), now), "10_period");
        var keep = Ui.Order;
        Ask(Dialogs.Paid(s.Documents(now, now).First(x => x.Change > 0)), "11_completed");
        Ui.Order = keep;
        _m.Show(new HistoryPage()); Shot("12_history");
        _m.Show(new OpenSalesPage()); Shot("13_open_sales");
        _m.Show(new CreditPage()); Shot("14_credit");
        _m.Show(new EndOfDayPage()); Shot("15_end_of_day");
        _m.Show(new SettingsPage("General")); Shot("16_settings");
        _m.Show(new SettingsPage("Order & payment")); Shot("17_settings_order");
        var n = 20;
        foreach (var t in new[] { "Dashboard", "Documents", "Products", "Stock", "Reporting", "Customers & suppliers", "Users & security", "Payment types", "My company" })
        { _m.Show(new ManagementPage(t)); Shot($"{n++}_{t.Split(' ')[0].ToLower()}");
            if (t == "Stock") { All<Button>(_m).First(b => All<TextBlock>(b).Any(x => x.Text == "Print")).RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Shot("23_stock_print"); while (_m.HasDialog) _m.OnKey(Key.Escape); } }
        Scroll(); Shot("29_company_end");
        _m.Show(new ManagementPage("Dashboard")); Scroll(); Shot("30_dashboard_end");
        Ask(Forms.Product(goods[0]), "31_product");
        Ask(UnknownBarcode.Ask("8964000123457"), "31_unknown_barcode");
        // A product that is on the list without this barcode: scanned, chosen by name, sold, and known the next time.
        Ui.Order = s.NewOrder(); _m.ToSale(); Pump();
        void Scan(string c) { _m.Scan(c); Pump(); }
        Scan("8964000123457");
        if (!_m.HasDialog) Console.WriteLine("Unknown barcode: the till did not ask");
        _m.Press(); Pump(); if (!_m.HasDialog || Ui.Order.HasItems) Console.WriteLine("Unknown barcode: Enter alone chose a product");
        All<TextBox>(_m).Last(b => b.IsVisible).Text = "toff"; Pump(); _m.Press(); Pump(); while (_m.HasDialog) { Console.WriteLine("Unknown barcode: another window opened"); _m.OnKey(Key.Escape); }
        if (Ui.Order.Items is not [{ Name: "Toffee" }]) Console.WriteLine("Unknown barcode: the chosen product is not on the sale");
        Scan("8964000123457");
        if (_m.HasDialog || Ui.Order.Items is not [{ Qty: 2000 }]) Console.WriteLine("Unknown barcode: the second scan did not make it 2 on the same line");
        Scan("8964000123457"); Scan("8964000123457");
        Console.WriteLine("scanned 4 times: " + string.Join(", ", Ui.Order.Items.Select(i => $"{Ui.Q(i.Qty)} {i.Name}")) + (_m.HasDialog ? " and a window is open" : ""));
        Ask(Forms.Product(new() { Code = "900", Barcodes = ["8964000123464"] }), "31_product_new");
        Ui.Order = s.NewOrder(); _m.ToSale(); _m.ClearToasts();
        Ask(Forms.Customer(s.Customers()[0]), "32_customer_form");
        // One product, several packs: on the product, on a purchase and on the sale screen.
        var toffee = s.Products().First(p => p.Name == "Toffee");
        var packs = Forms.Product(toffee); Pump(); All<RadioButton>(_m).First(r => r.Content is TextBlock { Text: "Packs" }).IsChecked = true; Ask(packs, "37_packs");
        Ui.Order = s.NewOrder(); Ui.Order.Add(toffee, 3000, false, now); Ui.Order.Add(s.Products().First(p => p.Name == "Ghee 1 kg"), 1000, false, now, s.Products().First(p => p.Name == "Ghee 1 kg").Packs[0]);
        Ui.Order.Add(toffee, 1000, false, now, toffee.Packs[0]); _m.ToSale(); Pump(); All<ListBox>(_m).First(l => l.Items.Count == 3).SelectedIndex = 2; Shot("38_sale_packs");
        All<TextBox>(_m).First().Text = "toff"; Shot("39_search_packs");
        // A mouse click on the third row (the carton) must add exactly that row.
        Pump(); _m.UpdateLayout(); Pump();
        var rows = All<ListBoxItem>(_m).Where(r => r.Tag is ValueTuple<Product, ProductPack?>).ToList();
        MouseButtonEventArgs Click(RoutedEvent e) => new(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = e };
        var target = All<TextBlock>(rows[2]).First(); Console.WriteLine($"rows {rows.Count}, clicking {target.Text}, focusable {rows[2].Focusable}, app {App.Current?.GetType().Name}");
        rows[2].Selected += (_, _) => Console.WriteLine("row selected");
        target.RaiseEvent(Click(Mouse.PreviewMouseDownEvent)); target.RaiseEvent(Click(Mouse.PreviewMouseUpEvent)); Pump();
        Console.WriteLine("clicked: " + string.Join(", ", Ui.Order.Items.Select(i => Ui.Q(i.Qty) + " " + i.NameAndPack)) + " | search now: " + All<TextBox>(_m).First().Text + " | dialog " + _m.HasDialog);
        s.SaveRegister(new() { Name = "Back counter" }); _m.Show(new ManagementPage("Registers")); Shot("40_registers");
        var paper = new StockPaperPage(StockKind.Purchase);
        _m.Show(paper); foreach (var p in goods.Take(3)) paper.Add(p); paper.Add(toffee); foreach (var g in s.Products().Where(p => p.Name.StartsWith("Ghee"))) paper.Add(g, g.Packs[0]); Shot("33_purchase");
        Extras(s, now);
        Buying(s, now);
        NewPapers(s, now);
        _m.Show(new LoginPage()); Shot("34_login");
        s.Layout = "visual"; _m.ToSale(); Shot("35_visual");
        App.ApplyTheme("light"); _m.ClearValue(Control.BackgroundProperty); _m.ClearValue(Control.ForegroundProperty); _m.Res(Control.BackgroundProperty, "Bg").Res(Control.ForegroundProperty, "Fg"); s.Layout = "easy"; _m.ToSale(); Shot("36_light"); Fresh(s, now);
        Console.WriteLine("done");
        return 0;
    }

    /// <summary>Own buttons, layouts, number pad, people on hold, dashboard, help and the tour; every one in both looks.</summary>
    static Task BillFirst() { var b = new BillFormatChoice { Width = 520 }; return Ui.Main.Ask("Receipt numbers", b, () => { }, "Use this", cancelText: null); }

    static void Fresh(Shop s, DateTime now)
    {
        foreach (var look in new[] { "dark", "light" })
        {
            s.Set("theme", look); App.ApplyTheme(look); Follow(); Ui.Order = s.NewOrder();
            string N(string x) => $"a_{x}_{look}";
            var goods = s.Products().Where(p => p.UseDefaultQuantity && p.MinAge == 0).ToList();
            Ui.Order.Add(goods[0], 2000, false, now); Ui.Order.Add(goods[3], 1000, false, now); _m.ToSale(); Shot(N("sale"));
            _m.Sale!.PressForShots("++-"); Console.WriteLine("after ++- : " + string.Join(", ", Ui.Order.Items.Select(i => Ui.Q(i.Qty) + " " + i.Name)));
            _m.Sale!.OnScan(goods[5].Barcodes.FirstOrDefault() ?? goods[5].Code); Pump(); Console.WriteLine("after a scan: " + string.Join(", ", Ui.Order.Items.Select(i => Ui.Q(i.Qty) + " " + i.Name)));
            _m.Sale!.TypeForShots("12", System.Windows.Input.Key.None); Shot(N("type_quantity")); _m.Sale.OnKey(System.Windows.Input.Key.Enter); Pump(); Console.WriteLine("typed in the list: " + string.Join(", ", Ui.Order.Items.Select(i => Ui.Q(i.Qty) + " " + i.Name)));
            _m.Sale!.TypeForShots("7", System.Windows.Input.Key.Escape); _m.Sale!.TypeForShots("1", System.Windows.Input.Key.Enter); Console.WriteLine("Esc, then 1: " + string.Join(", ", Ui.Order.Items.Select(i => Ui.Q(i.Qty) + " " + i.Name)));
            s.SetBillFormat(BillFormat.Standard); var chosen = new SettingsPage("Receipt & printer"); _m.Show(chosen); Shot(N("settings_receipt")); _m.Show(new SettingsPage("Data & backup")); Shot(N("settings_backup")); Ask(s.BillFormatChosen ? BillFirst() : Task.CompletedTask, N("bill_format")); _m.ToSale();
            Ask(QuickButtons.Edit(s.Products()), N("quick")); Ask(LayoutChoice.Ask(), N("layout"));
            s.SetMine("pad.show", "0"); Ask(_m.Sale!.QuantityForShots(), N("quantity"));
            s.SetMine("pad.show", "1"); Ask(_m.Sale!.QuantityForShots(), N("quantity_pad")); s.SetMine("pad.show", "0");
            Ask(Ui.Number("PIN for Hamza", "", secret: true), N("pin"));
            Ask(Dialogs.HoldName(Ui.Order), N("hold"));
            if (look == "dark") { var o = s.NewOrder(); o.Add(goods[1], 3000, false, now); o.Add(goods[4], 1000, false, now); s.SetNote(o, "Man with the blue car"); s.SaveOrder(o); }
            _m.Show(new OpenSalesPage()); Shot(N("on_hold"));
            _m.ToSale(); _m.Show(new PaymentPage()); Shot(N("payment")); _m.ToSale();
            foreach (var k in Enum.GetValues<PeriodKind>()) { var d = new ManagementPage("Dashboard"); _m.Show(d); Pump(); All<DashboardView>(_m).First().Go(Period.Of(k, now)); Shot(N("dashboard_" + k.ToString().ToLower())); }
            Scroll(); Shot(N("dashboard_end"));
            foreach (var g in new[] { "1-first-day", "3-keys", "4-scanner" }) { _m.Show(new HelpPage(g)); Shot(N("help_" + g)); }
            var test = ScannerTest.Open(); Pump(); Shot(N("scanner_test")); _m.ScanTook = 86; _m.Scan(goods[5].Barcodes.FirstOrDefault() ?? goods[5].Code); Ask(test, N("scanner_test_done"));
            _m.OpenMenu(); Shot(N("menu")); _m.CloseMenu();
            _m.ToSale(); var tour = Tour.Run(true); Pump();
            for (var i = 1; _m.Tour is { } t; i++) { Shot(N($"tour_{i:00}")); t.Go(1); Pump(); if (i > 30) throw new Exception("The tour does not end."); }
            GC.KeepAlive(tour);
        }
    }

    /// <summary>Offers, deals, points, price lists, tables and the customer's screen.</summary>
    static void Extras(Shop s, DateTime now)
    {
        var goods = s.Products();
        Product P(int n) => goods[n];
        s.SaveOffer(new() { Name = "Weekend offer", Kind = OfferKind.Percent, Value = 1000, GroupId = P(0).GroupId });
        s.SaveOffer(new() { Name = "Buy 2 get 1", Kind = OfferKind.BuyGetFree, ProductId = P(9).Id });
        var list = new PriceList { Name = "Shopkeepers", Percent = 500 }; list.Prices[P(2).Id] = P(2).PriceWithTax * 8 / 10; s.SavePriceList(list);
        s.Set("points.on", true); s.Set("drawer.on", true);
        var ahmed = s.Customers().First(c => c.Name == "Ahmed Raza"); ahmed.PriceListId = list.Id; ahmed.Card = "990001"; s.SaveCustomer(ahmed); s.CorrectPoints(ahmed.Id, 120, "Opening present");
        var deal = new Product { Name = "Tea time deal", Code = s.NextProductCode(), UnitId = P(0).UnitId, Price = 25000, Favourite = false, Parts = [new() { ProductId = P(4).Id, Name = P(4).Name, Unit = P(4).UnitName, Cost = P(4).Cost }, new() { ProductId = P(6).Id, Name = P(6).Name, Unit = P(6).UnitName, Cost = P(6).Cost, Qty = 2000 }] };
        s.SaveProduct(deal); deal = s.Products().First(p => p.Name == deal.Name);
        var adult = s.Products().First(p => p.Id == P(5).Id); adult.MinAge = 18; s.SaveProduct(adult);
        Ui.Order = s.NewOrder(); Ui.Order.Customer = s.Customers().First(c => c.Id == ahmed.Id);
        foreach (var (n, q) in new[] { (0, 2000L), (2, 1000L), (9, 3000L) }) Ui.Order.Add(P(n), q, false, now);
        Ui.Order.Add(deal, 1000, false, now);
        _m.ToSale(); Shot("60_sale_offers");
        Ask(_m.Sale!.MoreForShots(), "61_more");
        var check = _m.Sale!.PriceCheck(); Pump(); All<TextBox>(_m).Last().Text = P(0).Name; Ask(check, "62_price_check");
        _m.Show(new PaymentPage()); Shot("63_payment_points");
        var screen = new CustomerView { Width = _w, Height = _h, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        ((Grid)_host.RootVisual).Children.Insert(0, screen);
        Shot("64_customer_screen", screen);
        var o = Ui.Order; var bill = s.Checkout(o, [new(s.PaymentTypes()[0], o.Totals.Total)], (o.Totals.Total / 100000 + 1) * 100000);
        screen.Done(bill); Shot("65_customer_screen_paid", screen);
        screen.Show(s.NewOrder()); Shot("66_customer_screen_idle", screen);
        ((Grid)_host.RootVisual).Children.Remove(screen);
        Ask(Dialogs.Paid(bill), "67_completed_points");
        Pdf.Save(Path.Combine(_out, "receipt_points.pdf"), Receipt.Sale(bill));
        s.SetService(ServiceType.DineIn, true);
        for (var i = 1; i <= 8; i++) s.SaveTable(new() { Name = "Table " + i, Area = i > 5 ? "Garden" : "Inside" });
        var t3 = s.NewOrder(); s.SetOrderNumber(t3, "Table 3"); t3.Add(P(1), 2000, false, now); s.SaveOrder(t3);
        Ui.Order = s.NewOrder(); _m.ToSale(); Shot("68_sale_empty_dine_in");
        Ask(Counter.Table(Ui.Order), "69_tables");
        Pdf.Save(Path.Combine(_out, "kitchen.pdf"), Receipt.Kitchen("Table 3", t3, t3.Items));
        Ask(Forms.Offer(s.OfferList()[0]), "70_offer_form");
        Ask(Forms.PriceList(s.PriceLists()[0]), "71_price_list_form");
        var form = Forms.Product(deal); Pump(); All<RadioButton>(_m).First(r => r.Content is TextBlock { Text: "Deal" }).IsChecked = true; Ask(form, "72_deal_form");
        _m.Show(new ManagementPage("Offers")); Shot("73_offers");
        _m.Show(new ManagementPage("Price lists")); Shot("74_price_lists");
        _m.Show(new ManagementPage("Products")); Pump(); var g = All<DataGrid>(_m).First(); g.SelectedItems.Clear(); g.SelectedItems.Add(g.Items[0]); g.SelectedItems.Add(g.Items[3]);
        All<Button>(_m).First(b => All<TextBlock>(b).Any(x => x.Text == "Join two")).RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Shot("75_join"); while (_m.HasDialog) _m.OnKey(Key.Escape);
        foreach (var t in new[] { "Cashiers", "Stock", "Drawer & screens", "Loyalty points" }) { _m.Show(new SettingsPage(t)); Shot("76_settings_" + t.Split(' ')[0].ToLower()); }
        s.SetService(ServiceType.DineIn, false); s.Layout = "standard";
        Ui.Order = s.NewOrder(); Ui.Order.Add(P(0), 2000, false, now); _m.ToSale(); Shot("77_sale_all_buttons"); s.Layout = "easy";
        var asked = _m.Sale!.AddForShots(s.Products().First(p => p.MinAge > 0)); Ask(asked, "78_age");
    }

    /// <summary>Profit, expiry dates, suppliers' money, what to buy, and bringing back a backup.</summary>
    static void Buying(Shop s, DateTime now)
    {
        Ui.Order = s.NewOrder();
        void Report(string name, string file)
        {
            _m.Show(new ManagementPage("Reporting")); Pump();
            var names = All<ListBox>(_m).First(l => l.Items.Count > 10);
            names.SelectedItem = names.Items.Cast<ListBoxItem>().First(i => i.Content is TextBlock b && b.Text == name);
            Shot(file);
        }
        _m.Show(new ManagementPage("Reporting")); Pump();
        Report("Profit by product", "80_profit_by_product"); Report("Profit by day", "81_profit_by_day"); Report("Expiry dates", "82_expiry"); Report("What to buy", "83_what_to_buy"); Report("Money owed to suppliers", "84_owed");
        All<Button>(_m).First(b => All<TextBlock>(b).Any(x => x.Text == "Print")).RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Shot("84_owed_print"); while (_m.HasDialog) _m.OnKey(Key.Escape);
        void Press(string text) => All<Button>(_m).First(b => b.Content is TextBlock t && t.Text == text || All<TextBlock>(b).Any(x => x.Text == text)).RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        var page = new StockPaperPage(StockKind.Purchase); _m.Show(page); Pump(); Press("Add what has to be bought"); Pump();
        All<ComboBox>(_m).First(c => c.Items.Count > 3 && c.Items[1]?.ToString() == "Pay later").SelectedIndex = 1;
        Pump(); All<TextBox>(_m).First(b => b.Tag as string == "12-2026").Text = "06-2027"; Shot("85_purchase_to_buy");
        Press("Supplier"); Pump(); _m.Press(); Pump(); Press("Save"); Pump(); _m.Press(); Pump(); Shot("85_purchase_saved");
        Console.WriteLine("saved purchase: " + string.Join(", ", s.StockDocuments(now, now).Take(1).Select(d => $"{d.Number} {d.SupplierName} {d.PaidText} {Ui.M(d.Left)}"))); _m.ClearToasts();
        var wrong = new StockPaperPage(StockKind.Purchase); _m.Show(wrong); wrong.Add(s.Products()[0]); Pump(); All<TextBox>(_m).First(b => b.Tag as string == "12-2026").Text = "40-40"; Press("Save"); Shot("85_purchase_wrong_date"); _m.ClearToasts();
        var lost = new StockPaperPage(StockKind.LossAndDamage); _m.Show(lost); Pump(); Press("Add what is expired"); Shot("86_loss_expired");
        _m.Show(new StockPaperPage(StockKind.ReturnToSupplier)); Shot("87_return");
        _m.Show(new ManagementPage("Documents")); Pump(); Shot("88_documents_paid");
        All<ComboBox>(_m).First(c => c.Items.Contains("Not paid yet")).SelectedItem = "Not paid yet"; Shot("89_not_paid");
        Ask(SupplierMoney.Pay(s.UnpaidToSuppliers()[0]), "90_pay_supplier");
        _m.Show(new ManagementPage("Customers & suppliers")); Pump();
        All<ComboBox>(_m).First(c => c.Items.Contains("Suppliers")).SelectedItem = "Suppliers"; Shot("91_supplier");
        _m.Show(new ManagementPage("Dashboard")); Shot("92_dashboard");
        var form = Forms.Product(s.Products().First(p => p.SupplierId != null)); Pump(); All<RadioButton>(_m).First(r => r.Content is TextBlock { Text: "Stock" }).IsChecked = true; Ask(form, "93_product_stock");
        _m.Show(new SettingsPage("Data & backup")); Shot("94_settings_backup");
        // A real restore, with a data file of its own in the temp folder.
        var dir = Path.Combine(Path.GetTempPath(), "till-shots-" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("CORNERTILL_DATA", Path.Combine(dir, "shop.db"));
        var live = new Shop(App.DataFile, () => now); live.AddSampleProducts(); live.Set("shop.name", "Saved day"); live.Backup(Path.Combine(dir, "Backup.db")); live.Set("shop.name", "Today"); live.SignIn(live.Users().First(u => u.IsManager), "");
        Ui.Shop = live;
        var back = SettingsPage.Restore(Path.Combine(dir, "Backup.db")); Shot("95_restore"); _m.Press(); Pump(); Shot("96_restored");
        Console.WriteLine($"restored: {Ui.Shop.Setting("shop.name")}, {Ui.Shop.Products().Count} products, files: {string.Join(", ", Directory.GetFiles(dir).Select(Path.GetFileName))}, {back.Exception?.InnerException}");
        Ui.Shop.Dispose(); Directory.Delete(dir, true);
        Environment.SetEnvironmentVariable("CORNERTILL_DATA", null);
        Ui.Shop = s; Ui.Order = s.NewOrder(); _m.ClearToasts();
    }

    /// <summary>Tax by rate, purchases by product, customer import, product pictures, A4 invoices and quotations. "Shots.exe folder w h new" draws only these.</summary>
    static void NewPapers(Shop s, DateTime now)
    {
        if (!s.BillFormatChosen) s.SetBillFormat(BillFormat.Standard);
        while (_m.HasDialog) _m.OnKey(Key.Escape);
        // Today: two tax rates sold, and goods bought.
        var gst = s.Taxes().FirstOrDefault(t => t.Name == "GST"); // the full run has made it already; the shop takes no second tax of one name
        if (gst == null) { gst = new Tax { Name = "GST", Rate = 1800 }; s.SaveTax(gst); }
        var low = new Tax { Name = "Reduced GST", Rate = 500 }; s.SaveTax(low);
        var all = s.Products().Where(p => !p.IsDeal && !p.IsService).ToList();
        for (var i = 0; i < 4; i++) { var p = all[i]; p.TaxIds = [i % 2 == 0 ? gst.Id : low.Id]; s.SaveProduct(p); }
        all = s.Products().Where(p => !p.IsDeal && !p.IsService).ToList();
        var day = s.NewOrder(); for (var i = 0; i < 6; i++) day.Add(all[i], 3000, false, now);
        s.Prepare(day); // as the sale screen does: the running offers change what is due
        s.Checkout(day, [new(s.PaymentTypes()[0], day.Totals.Total)], day.Totals.Total);
        var from = s.Customers().First(c => c.IsSupplier);
        s.SaveStock(StockKind.Purchase, all.Take(5).Select(p => new StockLine { Product = p, Qty = 24_000, Cost = p.Cost }).ToList(), from, "CT-5701");
        s.SaveStock(StockKind.ReturnToSupplier, [new() { Product = all[1], Qty = 2000, Cost = all[1].Cost }], from, "CT-5701");
        Ui.Order = s.NewOrder();
        _m.ToSale();
        foreach (var (name, file) in new[] { ("Tax by rate", "97_report_tax"), ("Purchases by product", "97_report_purchases") })
        {
            _m.Show(new ManagementPage("Reporting")); Pump();
            var names = All<ListBox>(_m).First(l => l.Items.Count > 10);
            names.SelectedItem = names.Items.Cast<ListBoxItem>().First(i => i.Content is TextBlock b && b.Text == name);
            Shot(file);
        }
        _m.Show(new ManagementPage("Customers & suppliers")); Shot("98_customers");

        // A made-up picture for the first products: a coloured round with the first letter.
        var goods = s.Products().Where(p => !p.IsDeal).Take(6).ToList();
        var colours = new[] { Colors.Firebrick, Colors.SteelBlue, Colors.DarkOrange, Colors.SeaGreen, Colors.MediumPurple, Colors.Goldenrod };
        for (var i = 0; i < goods.Count; i++)
        {
            var v = new DrawingVisual();
            using (var c = v.RenderOpen())
            {
                c.DrawRectangle(Brushes.White, null, new(0, 0, 240, 240));
                c.DrawEllipse(new SolidColorBrush(colours[i]), null, new(120, 120), 95, 95);
                c.DrawText(new FormattedText(goods[i].Name[..1], System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new("Segoe UI"), 110, Brushes.White, 1), new(88, 48));
            }
            var bmp = new RenderTargetBitmap(240, 240, 96, 96, PixelFormats.Pbgra32); bmp.Render(v);
            var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bmp));
            var tmp = Path.Combine(Path.GetTempPath(), $"shot-pic-{i}.png");
            using (var f = File.Create(tmp)) png.Save(f);
            s.SetPicture(goods[i].Id, Pictures.Shrink(tmp)); Pictures.Changed(goods[i].Id);
            File.Delete(tmp);
        }
        if (!s.BillFormatChosen) s.SetBillFormat(BillFormat.Standard);
        while (_m.HasDialog) _m.OnKey(Key.Escape);
        s.Layout = "visual"; _m.ToSale(); Pump();
        var group = All<Button>(_m).First(b => All<TextBlock>(b).Any(x => x.Text == goods[0].GroupName)); group.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Shot("99_tiles_pictures"); s.Layout = "easy"; _m.ToSale();
        var form = Forms.Product(goods[0]); Pump(); All<RadioButton>(_m).First(r => r.Content is TextBlock { Text: "More" }).IsChecked = true; Ask(form, "100_product_picture");

        var o = s.NewOrder(); o.Customer = s.Customers().First(c => c.IsCustomer);
        foreach (var p in goods.Take(4)) o.Add(p, 2000, false, now);
        o.Discount = new(DiscountKind.Percent, 500);
        s.Prepare(o);
        var sold = s.Checkout(o, [new(s.PaymentTypes()[0], o.Totals.Total)], o.Totals.Total);
        Ask(Dialogs.Bill("Sale completed", sold), "101_bill_with_a4");
        Ask(A4.Show(A4.Invoice(sold)), "101_a4_invoice");
        Pdf.Save(Path.Combine(_out, "invoice_a4.pdf"), A4.Pages(A4.Invoice(sold)));

        var q = s.NewOrder(); q.Customer = s.Customers().First(c => c.IsCustomer);
        foreach (var p in goods) q.Add(p, 5000, false, now);
        Ui.Order = q; _m.ToSale();
        Ask(QuotesView.FromSale(q), "102_make_quote");
        var quote = s.SaveQuote(q, now.AddDays(7), "Delivery on Friday. Prices include tax.");
        Ask(A4.Show(A4.Quotation(quote)), "103_a4_quote");
        Pdf.Save(Path.Combine(_out, "quote_a4.pdf"), A4.Pages(A4.Quotation(quote)));
        // Long enough for three pages.
        var big = s.NewOrder();
        for (var i = 0; i < 70; i++) big.Add(s.Products()[i % s.Products().Count], 1000, true, now);
        var longPages = A4.Pages(A4.Quotation(s.SaveQuote(big))); Pdf.Save(Path.Combine(_out, "quote_a4_long.pdf"), longPages);
        for (var i = 0; i < longPages.Count; i++) { var pb = new RenderTargetBitmap(794, 1123, 96, 96, PixelFormats.Pbgra32); pb.Render(longPages[i]); var pe = new PngBitmapEncoder(); pe.Frames.Add(BitmapFrame.Create(pb)); using var pf = File.Create(Path.Combine(_out, $"quote_long_page{i + 1}.png")); pe.Save(pf); }
        s.CancelQuote(s.SaveQuote(big).Id);
        Ui.Order = s.NewOrder(); _m.ToSale();
        _m.Show(new ManagementPage("Quotations")); Shot("104_quotations");
        Console.WriteLine($"quotes: {string.Join(", ", s.Quotes(now, now).Select(x => x.Number + " " + x.StateText(now)))}; pages long: {A4.Pages(A4.Quotation(s.Quotes(now, now)[0])).Count}");
    }

    /// <summary>Screens in a real window follow a new look by themselves; here there is no window, so they are asked to.</summary>
    static void Follow()
    {
        var all = Application.Current.Resources;
        _m.Resources = new ResourceDictionary { MergedDictionaries = { all.MergedDictionaries[0] } };
        Pump();
    }

    static void Scroll() { Pump(); foreach (var v in All<ScrollViewer>(_m)) if (v.ActualWidth > 500) v.ScrollToEnd(); }

    static void Ask(Task dialog, string name) { Shot(name); if (dialog.IsCompleted) Console.WriteLine($"{name} did not open: {dialog.Exception?.InnerException}"); _m.ClearToasts(); while (_m.HasDialog) _m.OnKey(Key.Escape); Pump(); GC.KeepAlive(dialog); }

    static void Pump()
    {
        var f = new DispatcherFrame();
        var t = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromMilliseconds(250) };
        t.Tick += (_, _) => { t.Stop(); f.Continue = false; };
        t.Start();
        Dispatcher.PushFrame(f);
    }

    static void Shot(string name) => Shot(name, _m);

    static void Shot(string name, FrameworkElement what)
    {
        Pump();
        what.UpdateLayout();
        var b = new RenderTargetBitmap(_w, _h, 96, 96, PixelFormats.Pbgra32);
        b.Render(what);
        var e = new PngBitmapEncoder();
        e.Frames.Add(BitmapFrame.Create(b));
        using var file = File.Create(Path.Combine(_out, name + ".png"));
        e.Save(file);
    }

    /// <summary>What a cashier sees of the office, and that a manager's PIN lasts for one piece of work only.</summary>
    static void CashierOffice(Shop s)
    {
        static Button Press(string text) => All<Button>(_m).First(b => b.IsVisible && All<TextBlock>(b).Any(x => x.Text == text));
        static void Click(Button b) { b.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Pump(); }
        void Pin(string pin) { All<TextBox>(_m).Last(b => b.IsVisible).Text = pin; _m.Press(); Pump(); }
        var boss = s.Users().First(u => u.IsManager); s.SaveUser(boss, "4321"); s.SetBillFormat(BillFormat.Standard);
        s.SignIn(s.Users().First(u => !u.IsManager), "1234"); s.SetMine("tour.done", "1");
        _m.ClearToasts(); Pump(); while (_m.HasDialog) { _m.OnKey(Key.Escape); Pump(); }
        Ui.Order = s.NewOrder(); _m.ToSale(); Shot("c01_classic");
        _m.ToggleKeyboard(); Shot("c02_keyboard"); Click(Press("Shift")); Shot("c03_keyboard_shift"); Click(Press("#+=")); Shot("c04_keyboard_signs"); Click(Press("abc")); _m.ToggleKeyboard();
        _m.OpenMenu(); Shot("c05_menu"); _m.CloseMenu();
        _m.Show(new ManagementPage()); Shot("c06_products");
        _m.Show(new ManagementPage("Reporting")); Shot("c07_locked");
        _m.Show(new ManagementPage("Customers & suppliers")); Pump();
        var who = s.Customers().First(c => c.Name == "Usman Tariq" || c.Name == "Sana Malik"); var people = s.Customers().Count;
        Click(Press("Delete")); Shot("c08_pin");
        Pin("0000"); if (s.Customers().Count != people || !_m.HasDialog && s.Approver != "") throw new Exception("A wrong PIN let something through.");
        while (_m.HasDialog) { _m.OnKey(Key.Escape); Pump(); }
        _m.ClearToasts();
        _m.Show(new SettingsPage()); Shot("c09_settings");
        if (All<CheckBox>(_m).Any(c => c.IsEnabled)) throw new Exception("A cashier can change a setting.");
        Click(Press("Unlock with a manager's PIN")); Pin("4321"); _m.ClearToasts(); Shot("c10_settings_open");
        if (!All<CheckBox>(_m).All(c => c.IsEnabled) || s.Approver != boss.Name) throw new Exception("The PIN did not open the settings.");
        _m.Show(new SettingsPage("Cashiers")); Shot("c11_rights");
        _m.ToSale(); Pump(); if (s.Approver != "") throw new Exception("The permission outlived the settings.");
        _m.Show(new SettingsPage()); Pump(); if (All<CheckBox>(_m).Any(c => c.IsEnabled)) throw new Exception("The settings stayed open.");
        _m.Show(new ManagementPage("Products")); Pump(); var first = s.Products()[0]; var n = s.Products().Count;
        All<DataGrid>(_m).First().SelectedIndex = 0; Click(Press("Delete product")); Pin("4321"); _m.Press(); Pump();
        if (s.Products().Count != n - 1 || s.Approver != "") throw new Exception($"Delete with a PIN: {n} -> {s.Products().Count}, approver '{s.Approver}'.");
        var line = s.AuditTrail(s.Now, s.Now)[0]; if (line.What != "Product deleted" || line.AllowedBy != boss.Name) throw new Exception("The audit line is wrong: " + line);
        _m.ClearToasts();
        _m.Show(new ManagementPage("Audit trail")); Pump(); Click(Press("Open with a manager's PIN")); Pin("4321"); _m.ClearToasts(); Shot("c12_audit");
        _m.ToSale(); s.Layout = "visual"; _m.ToSale(); s.Layout = "standard";
        _ = LayoutChoice.Ask(); Pump(); Click(Press("Product tiles")); Shot("c13_layout_sure");
        Click(Press("Back to Classic")); if (s.Layout != "standard") throw new Exception("Not back to Classic.");
        Console.WriteLine("cashier checks passed");
    }

    static T? Find<T>(DependencyObject o) where T : DependencyObject => All<T>(o).FirstOrDefault();
    static IEnumerable<T> All<T>(DependencyObject o) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
        {
            var c = VisualTreeHelper.GetChild(o, i);
            if (c is T t) yield return t;
            foreach (var x in All<T>(c)) yield return x;
        }
    }

    static void Demo(Shop s, DateTime now, Action<DateTime> at)
    {
        var r = new Random(7);
        at(now.AddDays(-22));
        s.AddSampleProducts();
        foreach (var (n, p) in new[] { ("Ahmed Raza", "03001234567"), ("Bilal Hussain", "03219876543"), ("Sana Malik", "03335551234"), ("Usman Tariq", "03451112233") }) s.SaveCustomer(new() { Name = n, Phone = p, Address = "Street 4, Block B" });
        s.SaveCustomer(new() { Name = "City Traders", Phone = "0421234567", IsCustomer = false, IsSupplier = true });
        var cashier = s.Users().First(u => !u.IsManager); cashier.Name = "Hamza"; s.SaveUser(cashier, "1234");
        var supplier = s.Customers().First(c => c.IsSupplier);
        var people = s.Customers().Where(c => c.IsCustomer).ToList();
        var types = s.PaymentTypes();
        var goods = s.Products();
        s.SaveStock(StockKind.Purchase, goods.Select(p => new StockLine { Product = p, Qty = 60_000, Cost = p.Cost }).ToList(), supplier, "CT-5521");
        for (var d = 21; d >= 0; d--)
        {
            for (var k = 0; k < 7; k++)
            {
                var t = now.Date.AddDays(-d).AddHours(9 + r.Next(d == 0 ? 8 : 13)).AddMinutes(r.Next(60));
                at(t);
                var o = s.NewOrder();
                for (var i = 0; i < 1 + r.Next(4); i++) o.Add(goods[(int)(goods.Count * r.NextDouble() * r.NextDouble())], 1000 * (1 + r.Next(3)), false, t);
                if (r.Next(3) == 0) o.Customer = people[r.Next(people.Count)];
                var type = types[r.Next(10) switch { < 7 => 0, < 9 => 1, _ => 3 }];
                if (type.CustomerRequired) o.Customer ??= people[0];
                var total = o.Totals.Total;
                s.Checkout(o, [new(type, total)], type.ChangeAllowed ? (total + 49999) / 50000 * 50000 : total);
            }
        }
        at(now.AddDays(-2)); s.SaveStock(StockKind.LossAndDamage, [new() { Product = goods[3], Qty = 4000, Cost = goods[3].Cost }], note: "Broken bottles");
        at(now.AddDays(-1)); s.Refund(s.Documents(now.AddDays(-3), now).First(x => !x.IsRefund && x.IsPaid).Id, types[0], "Wrong item");
        var city = s.Customers().First(c => c.Name == "City Traders");
        StockLine Came(int n, int qty, int days) => new() { Product = goods[n], Qty = qty * 1000L, Cost = goods[n].Cost, Expires = now.Date.AddDays(days) };
        at(now.AddDays(-12)); s.SaveStock(StockKind.Purchase, [Came(2, 24, -3), Came(6, 12, 9)], city, "CT-5602", settle: new(true, Due: now.AddDays(-2)));
        at(now.AddDays(-4)); var metro = s.SaveStock(StockKind.Purchase, [Came(8, 36, 24), Came(11, 24, 140)], supplier, "B-118", settle: new(true, Due: now.AddDays(10)));
        at(now.AddDays(-1)); s.PaySupplier(metro.Id, types[0], 150000); s.SaveStock(StockKind.Purchase, [Came(1, 12, 60)], city, "CT-5640", settle: new(false, types[0]));
        foreach (var (n, want) in new[] { (0, 48), (3, 0), (4, 0) }) { var p = s.Products().First(x => x.Id == goods[n].Id); p.LowStock = Math.Max(1000, s.StockOf(p.Id)); p.OrderQty = want * 1000; if (want > 0) p.SupplierId = city.Id; s.SaveProduct(p); }
        at(now.AddHours(-2)); s.AddCash(true, 500000, "Change for the drawer"); s.AddCash(false, 120000, "Tea and cleaning");
        for (var i = 0; i < 2; i++) { var o = s.NewOrder(); o.Add(goods[i], 2000, false, now); o.Add(goods[i + 5], 1000, false, now); if (i == 1) o.Customer = people[1]; s.SaveOrder(o); }
    }
}