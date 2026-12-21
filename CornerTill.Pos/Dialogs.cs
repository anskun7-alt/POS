using System.Windows;
using System.Windows.Controls;
using CornerTill.Core;

namespace CornerTill.Pos;

static class Dialogs
{
    static Shop S => Ui.Shop;

    static TextBox BigBox(string text)
    {
        var b = Ui.Box(text);
        b.FontSize = 30; b.FontWeight = FontWeights.Bold; b.TextAlignment = TextAlignment.Right; b.Height = 56;
        Ui.NoMinus(b);
        return b;
    }

    static Button Side(object content, Action go, bool on = true)
    {
        var b = Ui.B(content, go);
        b.MinHeight = 40; b.Margin = new(0, 0, 8, 0); b.IsEnabled = on;
        return b;
    }

    /// <summary>Asks about unsaved items before leaving the sale. False = stay.</summary>
    public static async Task<bool> LeaveSale()
    {
        if (Ui.Order.NewItems == 0) return true;
        var save = false;
        var keep = Ui.B("Save sale", () => { save = true; Ui.Main.Finish(); }, "GreenButton");
        keep.Margin = new(0, 0, 8, 0);
        if (!await Ui.Main.Ask("New sale", Ui.T("This sale has items that are not saved.\nSave it for later, or remove the items?", 16, wrap: true),
                () => { }, "Remove items", true, focus: keep, extra: keep)) return false;
        if (save) Counter.Saving(Ui.Order, () => S.SaveOrder(Ui.Order));
        return true;
    }

    /// <summary>Who a sale on hold is for. Nothing typed is fine.</summary>
    public static async Task<bool> HoldName(Order o)
    {
        var box = Ui.Box(o.Note, "For example: man with the blue car");
        box.Height = 44; box.FontSize = 16;
        var who = Ui.T(o.Customer is { } c ? $"Customer: {c.Name} {c.Phone}" : "", 14, false, "FgDim").Margin(0, 10, 0, 0);
        var pick = Side(Ui.Label(Glyph.Person, o.Customer == null ? "Choose a customer" : "Another customer", 14), () => Ui.Go(async () =>
        {
            if (await PickPerson("Who is it for?", false) is not { } picked) return;
            SetCustomer(o, picked);
            who.Text = $"Customer: {picked.Name} {picked.Phone}";
        }));
        var body = Ui.Col(Ui.T("The sale waits under On hold while you serve the next customer. Give it a name to find it again, or just press Enter.", 15, false, "FgDim", true).Margin(0, 0, 0, 14), box, who);
        body.Width = 500;
        return await Ui.Main.Ask(o.Id == 0 ? "Put this sale on hold" : "Who is this sale for?", body, () => S.SetNote(o, box.Text), o.Id == 0 ? "Hold" : "Save", focus: box, extra: o.Id == 0 ? [pick] : []);
    }

    static WrapPanel Choices(IEnumerable<string> texts, Action<string> pick)
    {
        var list = new WrapPanel { Margin = new(0, 10, 0, 0) };
        foreach (var t in texts) { var b = Ui.B(t, () => pick(t)); b.Height = 44; b.Margin = new(0, 0, 6, 6); list.Children.Add(b); }
        return list;
    }

    public static async Task<string?> VoidReason(string info)
    {
        var box = Ui.Box("", "Enter void reason here");
        var body = Ui.Col(Ui.T(info, 14, wrap: true).Margin(0, 0, 0, 10), box,
            Choices(S.VoidReasons().Select(r => r.Name), t => { box.Text = t; Ui.Main.Press(); }));
        body.Width = 560;
        return await Ui.Main.Ask("Enter void reason", body,
            () => { if (box.Text.Trim() == "") throw new ShopException("Enter the void reason."); }, focus: box) ? box.Text.Trim() : null;
    }

    public static async Task<bool> Comment(OrderItem item, List<string> ready)
    {
        var box = Ui.Box(item.Comment, "Comment for this item");
        var body = Ui.Col(box, Choices(ready, t => box.Text = box.Text.Trim() == "" ? t : box.Text.Trim() + ", " + t));
        body.Width = 560;
        return await Ui.Main.Ask($"Comment · {item.Name}", body, () => item.Comment = box.Text.Trim(), focus: box);
    }

    static RadioButton One(string text, string group, bool on, double width = double.NaN, double size = 14) =>
        new() { Content = Ui.T(text, size, size > 16), GroupName = group, IsChecked = on, Height = 42, Width = width };

    public static async Task<bool> Discount(Order o, OrderItem? item)
    {
        if (!await Counter.Allowed("discount")) return false;
        if (item is { Counts: false }) item = null;
        var onItem = One(item == null ? "Item discount" : $"Item: {item.Name}", "dt", item != null);
        onItem.IsEnabled = item != null;
        var onCart = One("Cart discount", "dt", item == null);
        var percent = One("%", "dk", true, 90, 20);
        var fix = One(S.Setting("shop.currency"), "dk", false, 90, 18);
        var box = BigBox("0");
        var left = Ui.T("", 14, false, "FgDim");

        Core.Discount Typed()
        {
            if (box.Text.Trim() is "" or "0") return Core.Discount.None;
            var v = Ui.Amount(box.Text);
            if (v < 0) throw new ShopException("The discount cannot be below zero.");
            if (percent.IsChecked == true && v > 10000) throw new ShopException("The discount cannot be more than 100%.");
            return v == 0 ? Core.Discount.None : new(percent.IsChecked == true ? DiscountKind.Percent : DiscountKind.Fixed, v);
        }
        void Show()
        {
            try
            {
                var whole = onItem.IsChecked == true ? item!.Gross : o.Items.Sum(i => i.Total);
                var off = Typed().On(whole);
                left.Text = $"{Ui.M(whole)}  −  {Ui.M(off)}  =  {Ui.M(whole - off)}";
            }
            catch (ShopException) { left.Text = ""; }
        }
        void Load()
        {
            var d = onItem.IsChecked == true ? item!.Discount : o.Discount;
            fix.IsChecked = d.Kind == DiscountKind.Fixed;
            percent.IsChecked = d.Kind != DiscountKind.Fixed;
            box.Text = (d.Value / 100m).ToString("0.##");
            box.SelectAll();
            Show();
        }
        Load();
        foreach (var r in new[] { onItem, onCart }) r.Checked += (_, _) => Load();
        foreach (var r in new[] { percent, fix }) r.Checked += (_, _) => Show();
        box.TextChanged += (_, _) => Show();
        var clear = Side("Clear discounts", () =>
        {
            foreach (var i in o.Items) i.Discount = Core.Discount.None;
            o.Discount = Core.Discount.None;
            Ui.Main.Finish();
        });
        var body = Ui.Col(Ui.Row(onItem, onCart), Ui.Row(percent, fix).Margin(0, 6, 0, 6), box, left.Margin(0, 6, 0, 8), new NumPad(() => box, null));
        return await Ui.Main.Ask("Discount", body,
            () => { if (onItem.IsChecked == true) item!.Discount = Typed(); else o.Discount = Typed(); }, focus: box, extra: clear);
    }

    // -------------------------------------------------------------- customers

    /// <summary>Find by name, phone or code, or add a new one. Used for customers and suppliers.</summary>
    public static async Task<Customer?> PickPerson(string title, bool supplier)
    {
        var search = Ui.Box("", "Search by name, phone or code");
        var list = new ListBox { Height = 330, Margin = new(0, 8, 0, 0), Focusable = false };
        void Load()
        {
            list.Items.Clear();
            foreach (var c in S.Customers(search.Text, true).Where(c => supplier ? c.IsSupplier : c.IsCustomer).Take(60))
                list.Items.Add(new ListBoxItem { Tag = c, Focusable = false, Content = Ui.Grid("", "*,auto", Ui.T(c.Name, 15, true), Ui.T(c.Phone, 14).At(0, 1)) });
            if (list.Items.Count > 0) list.SelectedIndex = 0;
        }
        search.TextChanged += (_, _) => Load();
        list.MouseDoubleClick += (_, _) => Ui.Main.Press();
        Load();
        Customer? made = null;
        var add = Side(Ui.Label(Glyph.Add, supplier ? "New supplier" : "New customer", 14), () => Ui.Go(async () =>
        {
            var typed = search.Text.Trim();
            var isName = typed.Any(char.IsLetter);
            var c = new Customer { Name = isName ? typed : "", Phone = isName ? "" : typed, IsSupplier = supplier, IsCustomer = !supplier };
            if (await Forms.Customer(c)) { made = c; Ui.Main.Finish(); }
        }));
        var body = Ui.Col(search, list);
        body.Width = 620;
        var asked = Ui.Main.Ask(title, body, () => { if (list.SelectedItem == null) throw new ShopException("Nobody found. Add a new one."); }, "Select", focus: search, extra: add);
        Ui.Main.TakeScans(code =>
        {
            if (S.CustomerByCard(code) is not { } member || (supplier ? !member.IsSupplier : !member.IsCustomer)) throw new ShopException("Nobody has this card.");
            made = member;
            Ui.Main.Finish();
        });
        if (!await asked) return null;
        return made ?? (Customer)((ListBoxItem)list.SelectedItem).Tag;
    }

    public static async Task<bool> ChooseCustomer(Order o)
    {
        if (o.Customer != null)
        {
            var none = false;
            var remove = Side("Remove from this sale", () => { none = true; Ui.Main.Finish(); });
            var c = o.Customer;
            var info = Ui.Col(Ui.T(c.Name, 22), Ui.T(c.Phone, 15, false, "FgDim").Margin(0, 4, 0, 0));
            if (S.Owed(c.Id) is > 0 and var owed) info.Children.Add(Ui.T($"Outstanding balance: {Ui.M(owed)}", 15, true, "Danger").Margin(0, 8, 0, 0));
            if (S.PointsOn) info.Children.Add(Ui.T($"{S.Points(c.Id)} points, worth {Ui.M(S.PointsMoney(c.Id))}", 15, true, "Success").Margin(0, 8, 0, 0));
            if (!await Ui.Main.Ask("Customer on this sale", info, () => { }, "Change customer", extra: remove)) return false;
            if (none) { o.Customer = null; return true; }
        }
        if (await PickPerson("Select customer", false) is not { } picked) return false;
        SetCustomer(o, picked);
        return true;
    }

    public static void SetCustomer(Order o, Customer picked)
    {
        o.Customer = picked;
        if (picked.DiscountPercent > 0 && !o.Discount.IsSet) o.Discount = new(DiscountKind.Percent, picked.DiscountPercent);
    }

    // --------------------------------------------------------------- transfer

    public static async Task<bool> Transfer(Order o)
    {
        var picks = o.Items.Where(i => i.Counts).Select(i => (Item: i, Box: Ui.Switch($"{Ui.Q(i.Qty)} × {i.NameAndPack}   {Ui.M(i.Total)}", false))).ToList();
        var targets = S.OpenOrders().Where(x => x.Id != o.Id && !x.Locked).ToList();
        var to = new ComboBox
        {
            Width = 320, HorizontalAlignment = HorizontalAlignment.Left, SelectedIndex = 0,
            ItemsSource = targets.Select(t => $"Sale {t.Number}   {Ui.M(t.Total)}").Prepend("New sale").ToList(),
        };
        var body = Ui.Col(Ui.T("Choose the items to move", 14, false, "FgDim").Margin(0, 0, 0, 6), Ui.Col(picks.Select(p => (UIElement)p.Box).ToArray()), Ui.Field("Move to", to));
        Order? made = null;
        if (!await Ui.Main.Ask("Transfer", body, () => made = S.Transfer(o, picks.Where(p => p.Box.IsChecked == true).Select(p => p.Item).ToList(),
                to.SelectedIndex == 0 ? null : targets[to.SelectedIndex - 1].Id), "Transfer")) return false;
        Ui.Main.Toast($"Items moved to sale {made!.Number}");
        return true;
    }

    // ------------------------------------------------------------ after payment

    /// <summary>Starts the next sale and offers the receipt.</summary>
    public static async Task Paid(SaleDocument d)
    {
        Ui.Main.NewSale();
        CustomerScreen.Done(d);
        if (!S.Flag("receipt.ask"))
        {
            Ui.Main.Toast(d.Change > 0 ? $"{d.Number} · Change {Ui.M(d.Change)}" : $"{d.Number} saved");
            return;
        }
        var sums = Ui.Col(Sum("Total", d.Total, 26), Sum("Paid", d.IsPaid ? d.Tendered : d.Paid, 22));
        // The one thing the cashier must read now comes first.
        if (d.Change > 0) sums.Children.Insert(0, Ui.Col(Ui.T("Give back", 16), Ui.T(Ui.M(d.Change), 50, true, "Success")).Margin(0, 0, 0, 10));
        if (S.PointsOf(d) is { } p) sums.Children.Add(Ui.T($"+{p.Earned} points" + (p.Used > 0 ? $", {p.Used} used" : "") + $", {p.Left} left", 14, true, "Success").Margin(0, 8, 0, 0));
        if (!d.IsPaid) sums.Children.Add(Sum("On credit", d.Owed, 28, "Danger").Margin(0, 8, 0, 0));
        await Bill("Sale completed", d, sums, true);
    }

    static Grid Sum(string a, long v, double size, string? colour = null)
    {
        var r = Ui.T(Ui.M(v), size, true, colour);
        r.HorizontalAlignment = HorizontalAlignment.Right;
        return Ui.Grid("", "*,auto", Ui.T(a, size > 20 ? 16 : 14, false, size > 20 ? null : "FgDim"), r.Margin(12, 0, 0, 0).At(0, 1));
    }

    /// <summary>Where a refund's money came from: the register, the card, or only the customer's debt.</summary>
    static StackPanel GivenBack(SaleDocument d)
    {
        var col = Ui.Col(Sum("Refund", d.Total, 26));
        var cash = S.CashGiven(d.Id);
        var off = S.Tenders(d.Id).Where(t => t.Name == "Off the balance").Sum(t => t.Amount);
        if (cash > 0) col.Children.Add(Sum("Out of the register", cash, 22, "Danger").Margin(0, 6, 0, 0));
        if (d.Total - cash - off is > 0 and var rest) col.Children.Add(Sum("Not in cash", rest, 22).Margin(0, 6, 0, 0));
        if (off > 0) col.Children.Add(Sum("Taken off what they owed", off, 14).Margin(0, 6, 0, 0));
        col.Children.Add(Ui.T(S.LossOfRefund(d.Id) is { } lost ? $"Products: out of stock, {lost.Loss.ToLower()} ({lost.Number})" : "Products: back on the shelf", 13, false, "FgDim", true).Margin(0, 8, 0, 0));
        return col;
    }

    /// <summary>The paper, with everything that can be done with it.</summary>
    public static async Task Bill(string title, SaleDocument d, StackPanel? sums = null, bool next = false)
    {
        sums ??= d.IsRefund ? GivenBack(d) : Ui.Col(Sum("Total", d.Total, 26));
        sums.Children.Add(Ui.T($"{d.Number}  ·  {d.Payments}", 13, false, "FgDim", true).Margin(0, 12, 0, 16));
        void Add(string glyph, string text, Action go)
        {
            var b = Ui.B(Ui.Label(glyph, text, 15), go);
            b.Height = 46; b.Margin = new(0, 0, 0, 8); b.HorizontalContentAlignment = HorizontalAlignment.Left; b.Padding = new(16, 0, 16, 0);
            sums.Children.Add(b);
        }
        Add(Glyph.Save, "Save as PDF", () => Share.SavePdf(d));
        Add(Glyph.Doc, d.IsRefund ? "A4 credit note" : "A4 invoice", () => Ui.Go(() => A4.Show(A4.Invoice(d))));
        Add(Glyph.Chat, "Send on WhatsApp", () => Ui.Go(() => Share.WhatsApp(d)));
        Add(Glyph.Print, "Print shop copy only", () => Share.PrintShopCopy(d));
        if (S.ReceiptCopies(d).Count > 1) sums.Children.Add(Ui.T(Shop.NeedsSignature(d) ? "One copy for the customer. The customer signs the other one and the shop keeps it." : "One copy for the customer, one for the shop.", 13, false, "FgDim", true).Margin(0, 6, 0, 0));
        sums.Width = 300;
        var paper = new ScrollViewer { Content = Receipt.Sale(d), MaxHeight = 470, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new(0, 0, 30, 0), Focusable = false };
        var asked = Ui.Main.Ask(title, Ui.Grid("", "auto,auto", paper, sums.At(0, 1)), () => Share.Print(d), Share.PrintText(d), cancelText: next ? "Next customer" : "Close");
        // The next customer's first product is scanned while the last receipt is still on the screen.
        if (next) Ui.Main.TakeScans(code => { Ui.Main.Finish(false); Ui.Main.Scan(code); });
        await asked;
    }

    // ------------------------------------------------------------------ refund

    /// <summary>The bill something comes back from: scan its barcode, or look it up by number, customer, phone or product.</summary>
    static async Task<SaleDocument?> FindBill()
    {
        var box = Ui.Box("", "Scan the receipt, or type its number, the customer, a phone or a product");
        box.Height = 44; box.FontSize = 16;
        const string cols = "150,*,110,110";
        TextBlock H(string t, int c, bool right = false) { var h = Ui.T(t, 13, true).At(0, c); h.HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left; return h; }
        var list = new ListBox { Height = 400 };
        void Fill()
        {
            list.Items.Clear();
            foreach (var f in S.FindBills(box.Text))
            {
                var d = f.Sale;
                static TextBlock Right(TextBlock t, int c) { t.HorizontalAlignment = HorizontalAlignment.Right; return t.At(0, c); }
                static TextBlock Soft(string s, double size) { var t = Ui.T(s, size); t.Opacity = 0.7; return t; } // stays readable on the chosen row
                var what = Soft(f.Items, 12);
                what.TextTrimming = TextTrimming.CharacterEllipsis;
                var state = f.Returned >= d.Total ? "Returned" : f.Returned > 0 ? "Part returned" : d.StatusText;
                list.Items.Add(new ListBoxItem { Tag = d, Padding = new(10, 6, 10, 6), Focusable = false, Content = Ui.Grid("", cols,
                    Ui.Col(Ui.T(d.Number, 14, true), Soft(d.CreatedAt.ToString("dd-MM-yyyy HH:mm"), 12)),
                    Ui.Col(Ui.T(d.CustomerName == "" ? "No customer" : d.CustomerName, 14), what).Margin(10, 0, 10, 0).At(0, 1),
                    Right(Ui.T(Ui.M(d.Total), 15, true), 2), Right(state == "Unpaid" ? Ui.T(state, 13, true, "Danger") : Soft(state, 13), 3)) });
            }
            if (list.Items.Count > 0) list.SelectedIndex = 0; else list.Items.Add(new ListBoxItem { IsEnabled = false, Content = Ui.T("No bill found", 15, false, "FgDim").Margin(10, 20, 10, 20) });
        }
        box.TextChanged += (_, _) => Fill();
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is not (System.Windows.Input.Key.Up or System.Windows.Input.Key.Down)) return;
            list.SelectedIndex = Math.Clamp(list.SelectedIndex + (e.Key == System.Windows.Input.Key.Up ? -1 : 1), 0, list.Items.Count - 1);
            (list.SelectedItem as ListBoxItem)?.BringIntoView();
            e.Handled = true;
        };
        list.MouseDoubleClick += (_, _) => Ui.Main.Press();
        Fill();
        var body = Ui.Col(box, Ui.Grid("", cols, H("Receipt", 0), H("Customer and products", 1).Margin(10, 0, 0, 0), H("Total", 2, true), H("State", 3, true)).Margin(12, 12, 24, 6), list);
        body.Width = 820;
        SaleDocument? d = null;
        var asked = Ui.Main.Ask("Refund: find the receipt", body, () => d = (list.SelectedItem as ListBoxItem)?.Tag as SaleDocument ?? throw new ShopException("Choose a bill first."), "Open this bill", focus: box);
        Ui.Main.TakeScans(code =>
        {
            // The receipt itself opens at once. A product shows the bills it is on.
            if (S.SaleByReceiptCode(code) is { } bill) { d = bill; Ui.Main.Finish(); return; }
            box.Text = ScanCode.Find(S.Products(), code) is var (p, _) ? p.Name : code;
            box.SelectAll();
        });
        return await asked ? d : null;
    }

    static readonly string[] ReturnReasons = ["Expired", "Spoiled", "Damaged", "Wrong item", "Customer changed mind"];

    public static async Task<bool> Refund(SaleDocument? d = null)
    {
        if (!await Counter.Allowed("refund")) return false;
        d ??= await FindBill();
        if (d == null) return false;
        if (d.IsRefund) throw new ShopException("A refund cannot be refunded.");
        var lines = S.Lines(d.Id);
        if (lines.All(l => l.Left == 0)) throw new ShopException($"Everything on {d.Number} was returned already.");
        var boxes = lines.Select(_ => Ui.Box("0")).ToList();
        var gives = lines.Select(_ => Ui.T("", 15, true)).ToList();
        Dictionary<long, long> Chosen() => lines.Select((l, n) => (l.Id, Q: Money.TryParseQty(boxes[n].Text == "" ? "0" : boxes[n].Text, out var q) ? q : throw new ShopException("Enter a valid quantity."))).ToDictionary(x => x.Id, x => x.Q);

        // The bill as it was: each product with that day's price, discount and tax.
        const string cols = "*,95,75,75,100,166,105";
        static TextBlock Cell(TextBlock t, int c) { t.HorizontalAlignment = HorizontalAlignment.Right; return t.At(0, c); }
        static TextBlock H(string t, int c) { var h = Ui.T(t, 13, true).At(0, c); h.HorizontalAlignment = c == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right; return h; }
        var rows = new StackPanel();
        for (var n = 0; n < lines.Count; n++)
        {
            var (l, box) = (lines[n], boxes[n]);
            box.TextAlignment = TextAlignment.Right; box.Width = 66; box.Height = 36;
            Button Step(string g, long by)
            {
                var b = Ui.B(Ui.Icon(g, 12), () => box.Text = Ui.Q(Math.Clamp((Money.TryParseQty(box.Text, out var q) ? q : 0) + by, 0, l.Left)));
                b.MinWidth = 0; b.Width = 38; b.Height = 36; b.Focusable = false; b.IsEnabled = l.Left > 0;
                return b;
            }
            box.IsEnabled = l.Left > 0;
            var small = string.Join("   ", new[] { l.Unit, l.Discount > 0 ? $"discount {Ui.M(l.Discount)}" : "", l.Tax > 0 ? $"{S.TaxName(l.TaxRate)} {Ui.M(l.Tax)}" : "" }.Where(x => x != ""));
            var pick = Ui.Row(Step(Glyph.Minus, -Money.One), box, Step(Glyph.Add, Money.One));
            pick.HorizontalAlignment = HorizontalAlignment.Right;
            var row = Ui.Grid("", cols, Ui.Col(Ui.T(l.Name, 14, true), Ui.T(small, 12, false, "FgDim")), Cell(Ui.T(Ui.M(l.Price), 14), 1), Cell(Ui.T(Ui.Q(l.Qty), 14), 2),
                Cell(Ui.T(l.Refunded == 0 ? "-" : Ui.Q(l.Refunded), 14, false, l.Refunded == 0 ? "FgDim" : "Danger"), 3), Cell(Ui.T(Ui.M(l.Total), 14), 4), pick.At(0, 5), Cell(gives[n], 6));
            row.Margin = new(0, 5, 0, 5);
            rows.Children.Add(row);
        }
        var table = Ui.Grid("auto,*", "", Ui.Panel(Ui.Grid("", cols, H("Product", 0), H("Price then", 1), H("Bought", 2), H("Returned", 3), H("They paid", 4), H("Coming back", 5), H("Refund", 6)), pad: 0).Margin(0, 0, 14, 4),
            new ScrollViewer { Content = rows.Margin(0, 0, 14, 0), MaxHeight = 250, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false }.At(1));
        ((Border)table.Children[0]).BorderThickness = new(0, 0, 0, 1);
        ((Border)table.Children[0]).Padding = new(0, 0, 0, 6);

        var pay = Ui.Pick(S.PaymentTypes(true).Where(p => p.MarkAsPaid && !p.IsPoints), t => t.ChangeAllowed, 200);
        if (pay.SelectedItem == null) pay.SelectedIndex = 0;
        var reason = Ui.Box("", "Why is it coming back?", 310);
        // The reason decides where the products go: expired, spoiled and damaged goods never go back on the shelf. The choice
        // is shown in words; Change opens it for the rare case the reason does not say it.
        var goes = new ComboBox { ItemsSource = new[] { "Back on the shelf" }.Concat(LossReason.OfReturns.Select(x => "Out of stock: " + x.ToLower())).ToList(), SelectedIndex = 0, Width = 215, HorizontalAlignment = HorizontalAlignment.Left , Visibility = Visibility.Collapsed };
        var goesText = Ui.T("", 14, true); goesText.TextWrapping = TextWrapping.Wrap; goesText.Width = 250;
        var change = Ui.B(Ui.Label(Glyph.Edit, "Change where they go", 13), () => { }, "Flat");
        change.Height = 30; change.Padding = new(8, 0, 8, 0); change.Margin = new(-8, 0, 0, 0); change.HorizontalAlignment = HorizontalAlignment.Left;
        var byHand = false;
        int Named() => Array.IndexOf(LossReason.OfReturns, LossReason.OfReturn(reason.Text)) + 1;
        void Where()
        {
            if (!byHand) goes.SelectedIndex = Named();
            var shelf = goes.SelectedIndex == 0;
            goesText.Text = shelf ? "Back on the shelf, to sell again" : $"Stays out of stock: {LossReason.OfReturns[goes.SelectedIndex - 1].ToLower()} (a loss paper is made)";
            goesText.Res(TextBlock.ForegroundProperty, shelf ? "Success" : "Warn");
        }
        // Only a person's own choice counts as "by hand", not the list filling itself when it is first drawn.
        goes.SelectionChanged += (_, _) => { if (goes.IsDropDownOpen || goes.IsKeyboardFocusWithin) byHand = true; Where(); };
        change.Click += (_, _) => { goes.Visibility = Visibility.Visible; change.Visibility = Visibility.Collapsed; goes.Focus(); goes.IsDropDownOpen = true; };
        reason.TextChanged += (_, _) => Where();
        Where();
        var sums = new StackPanel { Width = 290, Margin = new(24, 0, 0, 0) };
        var inside = S.PreviewDay().CashInDrawer;
        var ready = false;
        Button? refund = null;
        void Show()
        {
            RefundPlan p;
            try { p = S.PlanRefund(d.Id, Chosen()); }
            catch (ShopException x) { sums.Children.Clear(); sums.Children.Add(Ui.T(x.Message, 15, false, "Danger", true)); ready = false; if (refund != null) refund.IsEnabled = false; return; }
            for (var n = 0; n < lines.Count; n++) gives[n].Text = p.Lines.FirstOrDefault(x => x.Line.Id == lines[n].Id) is { } x ? Ui.M(x.Total) : "-";
            ready = p.Total > 0;
            if (refund != null) refund.IsEnabled = ready;
            sums.Children.Clear();
            void Add(string a, long v, bool dim = true) => sums.Children.Add(Sum(a, v, dim ? 14 : 16).Margin(0, 0, 0, 6));
            // The same figure is said once: products and discount only when there was a discount, paid only when it differs.
            if (p.Sale.Discount > 0) { Add("Products", p.Sale.BeforeDiscount); Add("Discount", -p.Sale.Discount); }
            if (p.Sale.Tax > 0) Add("Tax in it", p.Sale.Tax);
            Add("Bill total", p.Sale.Total, false);
            if (p.PaidIn != p.Sale.Total) Add("Customer paid", p.PaidIn, false);
            if (p.Sale.Owed > 0) Add("Customer still owes", p.Sale.Owed, false);
            if (p.ReturnedBefore > 0) Add("Returned before", p.ReturnedBefore);
            sums.Children.Add(new Border { Height = 1, Margin = new(0, 6, 0, 12) }.Res(Border.BackgroundProperty, "Line"));
            Add("Coming back now", p.Total, false);
            if (p.OffBalance > 0) Add("Taken off what they owe", -p.OffBalance, false);
            if (p.InPoints > 0) Add("Goes back as points", -p.InPoints, false);
            sums.Children.Add(Ui.T("We owe the customer", 15).Margin(0, 8, 0, 0));
            sums.Children.Add(Ui.T(Ui.M(p.InMoney), 34, true, "Success"));
            pay.IsEnabled = p.InMoney > 0 || p.Total == 0;
            if (p.InMoney == 0) return;
            var rest = inside - p.InMoney;
            var (note, colour) = pay.SelectedItem is not PaymentType { ChangeAllowed: true } ? ($"Given back by {pay.SelectedItem}. No cash leaves the register.", "FgDim")
                : rest < 0 ? ($"Comes out of the register, but it should hold only {Ui.M(inside)}.", "Danger")
                : ($"Comes out of the register. It holds {Ui.M(inside)} now, {Ui.M(rest)} after.", "FgDim");
            sums.Children.Add(Ui.T(note, 13, false, colour, true).Margin(0, 4, 0, 0));
        }
        boxes.ForEach(b => b.TextChanged += (_, _) => Show());
        pay.SelectionChanged += (_, _) => Show();
        Show();
        static FrameworkElement Fact(string a, string b) => Ui.Col(Ui.T(a, 12, false, "FgDim"), Ui.T(b == "" ? "-" : b, 14, true)).Margin(0, 0, 26, 12);
        var phone = d.CustomerId is { } c ? S.Customers().FirstOrDefault(x => x.Id == c)?.Phone ?? "" : "";
        var facts = new WrapPanel();
        foreach (var (a, b) in new[] { ("Receipt", d.Number), ("Bought on", d.CreatedAt.ToString("dd-MM-yyyy HH:mm")), ("Customer", phone == "" ? d.CustomerName : $"{d.CustomerName}, {phone}"), ("Paid by", d.Payments), ("Cashier", d.UserName) }) facts.Children.Add(Fact(a, b));
        var left = Ui.Col(facts, table, Ui.Row(Ui.Field("Give back by", pay).Margin(0, 0, 20, 0), Ui.Field("Reason", reason).Margin(0, 0, 20, 0), Ui.Field("The products go", Ui.Col(goesText, Ui.Row(change, goes.Margin(8, 0, 0, 0)).Margin(0, 4, 0, 0)))).Margin(0, 6, 0, 0), Choices(ReturnReasons, t => reason.Text = t).Margin(0, 8, 0, 0));
        left.Width = 800;
        var all = Side("Return everything", () => { for (var n = 0; n < lines.Count; n++) boxes[n].Text = Ui.Q(lines[n].Left); });
        SaleDocument? made = null;
        var asked = Ui.Main.Ask("Refund", Ui.Grid("", "auto,auto", left, sums.At(0, 1)), () =>
        {
            if (goes.SelectedIndex == 0 && Named() > 0)
                throw new ShopException($"The reason says {LossReason.OfReturn(reason.Text).ToLower()}: these products cannot go back on the shelf. Change the reason, or choose where they go.");
            made = S.Refund(d.Id, (PaymentType)pay.SelectedItem!, reason.Text, Chosen(), goes.SelectedIndex == 0 ? "" : LossReason.OfReturns[goes.SelectedIndex - 1]);
        }, "Refund", true, extra: all);
        // Nothing coming back yet: nothing to refund.
        refund = Ui.Main.TopButton;
        if (refund != null) refund.IsEnabled = ready;
        if (!await asked) return false;
        if (S.CashGiven(made!.Id) > 0) Counter.Drawer();
        var lost = S.LossOfRefund(made.Id);
        Ui.Main.Toast(lost == null ? $"{made.Number} saved. The products are back in stock." : $"{made.Number} saved. The products stay out of stock: {lost.Loss.ToLower()} ({lost.Number}).");
        var after = GivenBack(made);
        after.Children.Add(Sum("In the register now", S.PreviewDay().CashInDrawer, 14).Margin(0, 6, 0, 0));
        await Bill("Refund completed", made, after);
        return true;
    }

    /// <summary>One refund from before bad returns were kept apart: take its products off the stock, or leave them.</summary>
    public static async Task<bool> OldReturn()
    {
        if (S.OldBadReturns().FirstOrDefault() is not { } d) return false;
        var pick = new ComboBox { ItemsSource = LossReason.OfReturns.Select(x => "Take them off the stock: " + x.ToLower()).Append("Leave the stock as it is").ToList(), Width = 320, HorizontalAlignment = HorizontalAlignment.Left };
        pick.SelectedIndex = Array.IndexOf(LossReason.OfReturns, LossReason.OfReturn(d.Note));
        var body = Ui.Col(Ui.T($"{d.Number}     {d.CreatedAt:dd-MM-yyyy HH:mm}     Reason: {d.Note}", 15, true),
            Ui.T(string.Join(", ", S.Lines(d.Id).Select(l => $"{Ui.Q(l.Qty)} {l.NameAndPack}")), 15, wrap: true).Margin(0, 8, 0, 8),
            Ui.T("These products still count as stock that can be sold. Leave the stock as it is if they were already written off by hand or counted.", 14, false, "FgDim", true), Ui.Field("What to do", pick));
        body.Width = 560;
        return await Ui.Main.Ask("Earlier return", body, () => S.SettleOldReturn(d.Id, pick.SelectedIndex < LossReason.OfReturns.Length ? LossReason.OfReturns[pick.SelectedIndex] : null), "Save");
    }

    // ------------------------------------------------------------ cash, people

    public static async Task CashInOut()
    {
        if (!await Counter.Allowed("cash")) return;
        var add = One("Add cash", "cash", true, 132, 15);
        var take = One("Remove cash", "cash", false, 132, 15);
        var amount = BigBox("0");
        var why = Ui.Box("", "Reason for adding or removing");
        var left = Ui.Col(Ui.Row(add, take), Ui.Field("Amount", amount), Ui.Field("Description", why), new NumPad(() => amount, null).Margin(0, 10, 0, 0));
        left.Width = 270;
        // Everything that moved the cash, so a refund is seen leaving the register.
        var moves = S.CashNow();
        var list = new DataTable("Cash in the register", new("Time", 95), new("Type", 85), new("Number", 125), new("Description"), new("Amount", 95, true), new("Left", 95, true)) { Note = $"{S.Register.Name}, since the last end of day" };
        foreach (var m in Enumerable.Reverse(moves)) list.Add(m, m.At.ToString("dd-MM HH:mm"), m.KindText, m.Number, m.Reason != "" ? m.Reason : m.Customer, Ui.M(m.Amount), Ui.M(m.Left));
        FrameworkElement table = moves.Count == 0 ? Lists.Empty("No cash has moved since the last end of day") : Lists.View(list);
        table.Height = 380;
        var inNow = moves.Count == 0 ? 0 : moves[^1].Left;
        // The figure after this entry, while it is typed: "10,000.00 + 500.00 = 10,500.00".
        var after = Ui.T("", 15, true);
        void Sum()
        {
            if (!Money.TryParse(amount.Text, out var a)) a = 0;
            var adding = add.IsChecked == true;
            after.Text = a == 0 ? "" : $"{Ui.M(inNow)} {(adding ? "+" : "−")} {Ui.M(a)} = {Ui.M(inNow + (adding ? a : -a))}";
            after.Res(TextBlock.ForegroundProperty, !adding && a > inNow ? "Danger" : "Accent");
        }
        amount.TextChanged += (_, _) => Sum(); add.Checked += (_, _) => Sum(); take.Checked += (_, _) => Sum();
        var now = Ui.Grid("", "*,auto", Ui.Col(Ui.T("In the register now", 13, false, "FgDim"), Ui.T(Ui.M(inNow), 26, true), after), Side("Print", () => Printer.Print(list)).At(0, 1));
        var right = Ui.Col(now.Margin(0, 6, 0, 8), table);
        right.Width = 660; right.Margin = new(30, 0, 0, 0);
        if (await Ui.Main.Ask("Cash In / Out", Ui.Grid("", "auto,auto", left, right.At(0, 1)), () => S.AddCash(add.IsChecked == true, Ui.Amount(amount.Text), why.Text), "Save", focus: amount))
        {
            Counter.Drawer();
            Ui.Main.Toast("Cash entry saved");
        }
    }

    public static async Task UserInfo()
    {
        var u = S.CurrentUser;
        var pin = Side("Change PIN", () => Ui.Go(async () =>
        {
            if (await Ui.Number("New PIN", "", "At least 4 digits. Leave empty for no PIN.", true) is not { } p) return;
            S.SaveUser(S.Users().First(x => x.Id == u.Id), p);
            Ui.Main.Toast(p == "" ? "PIN removed" : "PIN changed");
        }));
        await Ui.Main.Ask("User info", Ui.Row(Ui.Icon(Glyph.Person, 46).Margin(0, 0, 18, 0),
            Ui.Col(Ui.T(u.Name, 20, true), Ui.T(u.LevelText, 14, false, "FgDim").Margin(0, 2, 0, 10), pin)), () => { }, "Close", cancelText: null);
    }

    // ------------------------------------------------------------------ period

    /// <summary>Ready-made periods and two small calendars.</summary>
    public static async Task<(DateTime From, DateTime To)?> Period(DateTime from, DateTime to)
    {
        var today = S.Now.Date;
        var week = today.AddDays(-((int)today.DayOfWeek + 6) % 7);
        var month = new DateTime(today.Year, today.Month, 1);
        var (a, b) = (new MonthGrid(from), new MonthGrid(to));
        a.Title = "From"; b.Title = "To";
        var ready = new StackPanel { Width = 150, Margin = new(0, 0, 20, 0) };
        void Add(string name, DateTime f, DateTime t)
        {
            var x = Ui.B(name, () => { a.Day = f; b.Day = t; Ui.Main.Press(); });
            x.Height = 38; x.Margin = new(0, 0, 0, 5);
            ready.Children.Add(x);
        }
        Add("Today", today, today);
        Add("Yesterday", today.AddDays(-1), today.AddDays(-1));
        Add("This week", week, today);
        Add("Last week", week.AddDays(-7), week.AddDays(-1));
        Add("This month", month, today);
        Add("Last month", month.AddMonths(-1), month.AddDays(-1));
        Add("This year", new(today.Year, 1, 1), today);
        Add("Last year", new(today.Year - 1, 1, 1), new(today.Year - 1, 12, 31));
        return await Ui.Main.Ask("Select period", Ui.Row(ready, a.Margin(0, 0, 20, 0), b),
            () => { if (b.Day < a.Day) throw new ShopException("The last day is before the first one."); }) ? (a.Day, b.Day) : null;
    }
}

/// <summary>One month of days, Monday first.</summary>
class MonthGrid : UserControl
{
    DateTime _day, _month;
    public string Title = "";
    public DateTime Day { get => _day; set { _day = value.Date; _month = new(value.Year, value.Month, 1); Build(); } }
    public MonthGrid(DateTime day) { Day = day; Loaded += (_, _) => Build(); }

    void Build()
    {
        Button Step(string g, int by) { var b = Ui.B(Ui.Icon(g, 13), () => { _month = _month.AddMonths(by); Build(); }, "Flat"); b.Width = 40; b.Height = 36; return b; }
        var name = Ui.T(_month.ToString("MMMM yyyy"), 15, true);
        name.HorizontalAlignment = HorizontalAlignment.Center;
        var days = new System.Windows.Controls.Primitives.UniformGrid { Columns = 7, Width = 287 };
        foreach (var d in new[] { "Mo", "Tu", "We", "Th", "Fr", "Sa", "Su" }) { var t = Ui.T(d, 12, false, "FgDim"); t.HorizontalAlignment = HorizontalAlignment.Center; t.Height = 24; days.Children.Add(t); }
        var first = _month.AddDays(-(((int)_month.DayOfWeek + 6) % 7));
        for (var i = 0; i < 42; i++)
        {
            var day = first.AddDays(i);
            var b = Ui.B(Ui.T(day.Day.ToString(), 14, day == _day), () => Day = day, "Flat");
            b.Height = 36; b.Padding = new(0);
            if (day == _day) { b.Res(BackgroundProperty, "Accent"); b.Foreground = System.Windows.Media.Brushes.White; }
            else if (day.Month != _month.Month) b.Opacity = 0.35;
            days.Children.Add(b);
        }
        Content = Ui.Col(Ui.T($"{Title}: {_day:dd-MM-yyyy}", 14, false, "FgDim").Margin(4, 0, 0, 4), Ui.Grid("", "auto,*,auto", Step(Glyph.Left, -1), name.At(0, 1), Step(Glyph.Right, 1).At(0, 2)), days);
    }
}
