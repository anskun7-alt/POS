using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CornerTill.Core;

namespace CornerTill.Pos;

/// <summary>F10: the items on the left, payment types in the middle, the money on the right.</summary>
class PaymentPage : Page
{
    static Shop S => Ui.Shop;
    static Order O => Ui.Order;
    readonly TextBox _paid = new() { FontSize = 30, FontWeight = FontWeights.Bold, TextAlignment = TextAlignment.Right, BorderThickness = new(0, 0, 0, 1), Height = 54 };
    readonly ContentControl _left = new() { Focusable = false }, _customer = new() { Focusable = false }, _notes = new() { Focusable = false, Margin = new(10, 10, 0, 5) };
    readonly TextBlock _total = Ui.T("", 26, true, "Accent"), _change = Ui.T("", 30, true, "Success"), _balance = Ui.T("", 26, true, "Danger");
    readonly FrameworkElement _changeRow, _balanceRow;
    HashSet<int>? _rounds;

    public PaymentPage()
    {
        static FrameworkElement Line(string label, FrameworkElement value)
        {
            value.HorizontalAlignment = HorizontalAlignment.Stretch;
            if (value is TextBlock t) t.TextAlignment = TextAlignment.Right;
            return Ui.Grid("", "auto,*", Ui.T(label, 16, true).Margin(10, 10, 20, 10), value.At(0, 1));
        }
        static Button Act(string glyph, string text, Action go)
        {
            var b = Ui.B(Ui.Label(glyph, text, 14), go);
            b.Height = 46; b.MinWidth = 100; b.Margin = new(5, 0, 0, 0);
            return b;
        }
        var cancel = Ui.B(Ui.Label(Glyph.X, "Cancel", 14), Ui.Main.ToSale, null, "Esc");
        cancel.Height = 46; cancel.MinWidth = 120;
        cancel.Res(BorderBrushProperty, "Red");
        var acts = Ui.Grid("", "auto,*,auto", cancel, Ui.Row(
            Act(Glyph.Percent, "Taxes", () => { O.TaxFree = !O.TaxFree; Ui.Main.Toast(O.TaxFree ? "Taxes removed from all products" : "Taxes reset to default"); Refresh(); }),
            Act(Glyph.Tag, "Discount", () => Ui.Go(async () => { if (await Dialogs.Discount(O, null)) Refresh(); })),
            Act(Glyph.Repeat, "Rounds", () => Ui.Go(Rounds)),
            Act(Glyph.Person, "Customer", () => Ui.Go(async () => { if (await Dialogs.ChooseCustomer(O)) Refresh(); }))).At(0, 2));
        acts.Margin = new(5);

        var types = new StackPanel { Margin = new(10, 0, 10, 10) };
        foreach (var t in S.PaymentTypes(true)) types.Children.Add(Type(TypeIcon(t), t.Name, t.Shortcut, 60, () => Ui.Go(() => Pay(t))));
        types.Children.Add(Type(Glyph.Copy, "Two ways (split payment)", "", 50, () => Ui.Go(() => Split())).Margin(0, 10, 0, 0));

        _changeRow = Line("Change:", _change);
        _balanceRow = Line("Still to pay:", _balance);
        _paid.TextChanged += (_, _) => Sums();
        // The keypad sits right under Paid, where the amount is typed; Enter on the pad is not needed, the payment types pay.
        var pad = new NumPad(() => _paid, null, 62) { HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 6, 0, 6) };
        var sums = Ui.Col(Line("To pay:", _total), Line("Paid:", _paid), pad, _changeRow, _balanceRow, _notes, _customer);
        sums.Margin = new(0, 0, 15, 0);
        var money = Ui.Grid("auto,*", "", Ui.Title("Payment"), Scroll(sums).At(1));
        var mid = Ui.Grid("auto,auto,*", "", Ui.Title("Payment type"), Ui.T("Choose how the customer pays; one touch closes the sale.", 13, false, "FgDim").Margin(12, 0, 10, 8).At(1), Scroll(types).At(2));

        var show = Ui.Switch("Show receipt", S.Flag("payment.showItems"), on => { S.Set("payment.showItems", on); _left.Visibility = on ? Visibility.Visible : Visibility.Collapsed; });
        show.VerticalAlignment = VerticalAlignment.Center;
        show.Margin = new(0, 0, 12, 0);
        var head = Ui.Panel(Ui.Grid("", "*,auto", Ui.Title(O.Number == "" ? "Payment" : $"Payment · Sale {O.Number}"), show.At(0, 1)));
        head.BorderThickness = new(0, 0, 0, 1);
        _left.Visibility = show.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        Content = Ui.Grid("auto,*", "auto,*", head.At(0, 0, 1, 2), _left.At(1), Ui.Grid("auto,*", "*,*", acts.At(0, 0, 1, 2), mid.At(1), money.At(1, 1)).At(1, 1));
        Refresh();
        Loaded += (_, _) => { _paid.Focus(); _paid.SelectAll(); };
    }

    /// <summary>Cash, card, online or bank transfer, and credit each have their own sign.</summary>
    public static string TypeIcon(PaymentType t) => t.ChangeAllowed ? Glyph.Cash : !t.MarkAsPaid ? Glyph.People
        : t.Name.Contains("online", StringComparison.OrdinalIgnoreCase) || t.Name.Contains("bank", StringComparison.OrdinalIgnoreCase) || t.Name.Contains("transfer", StringComparison.OrdinalIgnoreCase) ? Glyph.Online : Glyph.Card;

    static ScrollViewer Scroll(UIElement e) => new() { Content = e, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };

    static Button Type(string glyph, string name, string key, double height, Action go)
    {
        var b = Ui.B(Ui.Grid("", "40,*,auto", Ui.Icon(glyph, 20), Ui.T(name, 17).At(0, 1), Ui.T(key, 12, true, "FgDim").At(0, 2)), go);
        b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        b.Height = height;
        b.Margin = new(0, 0, 0, 5);
        return b;
    }

    static PaymentType Default => S.QuickPayment ?? S.PaymentTypes(true)[0];
    List<OrderItem> Items => O.Items.Where(i => _rounds == null || _rounds.Contains(i.Round)).ToList();
    OrderTotals Totals => OrderTotals.Of(Items, O.Discount, O.TaxFree || O.Customer?.TaxExempt == true, O.Whole);

    void Refresh()
    {
        S.Prepare(O, Items);
        var t = Totals;
        CustomerScreen.Show(O);
        _notes.Content = Counter.CashType is { } cash ? Counter.Notes(t.Total, v => Ui.Go(() => Pay(cash, v)), 52) : null;
        _left.Content = Receipt(t);
        _total.Text = Ui.M(t.Total);
        _paid.Text = (t.Total / 100m).ToString("0.00");
        _paid.SelectAll();
        _customer.Content = null;
        if (O.Customer is { } c)
        {
            var info = Ui.Col(Ui.T(c.Name, 19), Ui.T(c.Phone == "" ? "---" : c.Phone, 14).Margin(0, 4, 0, 0));
            if (S.Owed(c.Id) is > 0 and var owed) info.Children.Add(Ui.T($"Outstanding balance: {Ui.M(owed)}", 14, true, "Danger").Margin(0, 4, 0, 0));
            if (S.PointsOn) info.Children.Add(Ui.T($"{S.Points(c.Id)} points, worth {Ui.M(S.PointsMoney(c.Id))}", 14, true, "Success").Margin(0, 4, 0, 0));
            var box = Ui.Panel(info, "Bg", pad: 10).Res(Border.BorderBrushProperty, "Accent");
            box.BorderThickness = new(4, 0, 0, 0);
            _customer.Content = box.Margin(10, 10, 0, 10);
        }
        Sums();
    }

    readonly TextBlock _rPaid = Ui.T("", 14, true), _rChange = Ui.T("", 14, true);
    TextBlock _rChangeLabel = Ui.T("Change", 14, true);

    /// <summary>What the receipt will say, kept up to date while the amount is typed: items, discount, tax, total, paid and change.</summary>
    FrameworkElement Receipt(OrderTotals t)
    {
        static Grid R(string label, TextBlock value, double size = 13, bool bold = false, string? brush = null)
        {
            var l = Ui.T(label, size, bold);
            if (brush != null) { l.Res(TextBlock.ForegroundProperty, brush); value.Res(TextBlock.ForegroundProperty, brush); }
            value.HorizontalAlignment = HorizontalAlignment.Right;
            return Ui.Grid("", "*,auto", l, value.At(0, 1)).Margin(0, 2, 0, 2);
        }
        var paper = new StackPanel();
        var name = Ui.T(S.Setting("shop.name"), 17, true);
        name.HorizontalAlignment = HorizontalAlignment.Center; name.TextAlignment = TextAlignment.Center; name.TextWrapping = TextWrapping.Wrap;
        var when = Ui.T(S.Now.ToString("dd-MM-yyyy  HH:mm") + (O.Customer is { } c ? $"\n{c.Name}" : ""), 12, false, "FgDim");
        when.HorizontalAlignment = HorizontalAlignment.Center; when.TextAlignment = TextAlignment.Center;
        paper.Children.Add(name); paper.Children.Add(when.Margin(0, 2, 0, 0));
        paper.Children.Add(Ui.Line().Margin(0, 8, 0, 8));
        foreach (var l in t.Lines)
        {
            var sub = $"{Ui.Q(l.Item.Qty)} x {Ui.M(l.Item.Price)}" + (l.Discount > 0 ? $"   −{Ui.M(l.Discount)}" : "");
            var item = Ui.T(l.Item.NameAndPack, 13, true); item.TextWrapping = TextWrapping.Wrap;
            paper.Children.Add(Ui.Grid("", "*,auto", Ui.Col(item, Ui.T(sub, 12, false, "FgDim")), Ui.T(Ui.M(l.Total), 13, true).Margin(8, 0, 0, 0).At(0, 1)).Margin(0, 0, 0, 6));
        }
        if (t.Lines.Count == 0) paper.Children.Add(Ui.T("No items", 13, false, "FgDim"));
        paper.Children.Add(Ui.Line().Margin(0, 4, 0, 6));
        if (t.Discount > 0)
        {
            paper.Children.Add(R("Items", Ui.T(Ui.M(t.BeforeDiscount), 13)));
            paper.Children.Add(R("Discount", Ui.T("−" + Ui.M(t.Discount), 13), brush: "Success"));
        }
        if (t.Tax != 0) { paper.Children.Add(R("Before tax", Ui.T(Ui.M(t.Subtotal), 13))); paper.Children.Add(R("Tax", Ui.T(Ui.M(t.Tax), 13))); }
        paper.Children.Add(R("Total", Ui.T(Ui.M(t.Total), 18, true), 16, true));
        paper.Children.Add(Ui.Line().Margin(0, 6, 0, 6));
        paper.Children.Add(R("Paid", _rPaid, 14, true));
        _rChangeLabel = Ui.T("Change", 14, true);
        var change = Ui.Grid("", "*,auto", _rChangeLabel, _rChange.At(0, 1)).Margin(0, 2, 0, 2);
        _rChange.HorizontalAlignment = HorizontalAlignment.Right;
        paper.Children.Add(change);
        var footer = S.Setting("receipt.footer");
        if (footer != "") { var f = Ui.T(footer, 12, false, "FgDim"); f.TextAlignment = TextAlignment.Center; f.HorizontalAlignment = HorizontalAlignment.Center; f.TextWrapping = TextWrapping.Wrap; paper.Children.Add(f.Margin(0, 12, 0, 0)); }
        // A sheet of paper on the side: the receipt as the customer will get it.
        var sheet = Ui.Panel(paper, "TileBg", pad: 14).Res(Border.BorderBrushProperty, "Line");
        sheet.BorderThickness = new(1);
        sheet.Margin = new(12);
        var head = Ui.T("Receipt preview", 13, true, "FgDim").Margin(14, 10, 0, 0);
        var panel = Ui.Panel(Ui.Grid("auto,*", "", head, Scroll(sheet).At(1)), "Bg");
        panel.BorderThickness = new(0, 0, 1, 0);
        panel.Width = 330;
        return panel;
    }

    void Sums()
    {
        var ok = Money.TryParse(_paid.Text, out var paid);
        var left = paid - Totals.Total;
        _changeRow.Visibility = ok && left > 0 ? Visibility.Visible : Visibility.Collapsed;
        _balanceRow.Visibility = ok && left < 0 ? Visibility.Visible : Visibility.Collapsed;
        _change.Text = _balance.Text = Ui.M(left);
        _rPaid.Text = ok ? Ui.M(paid) : "";
        _rChangeLabel.Text = ok && left < 0 ? "Still to pay" : "Change";
        _rChange.Text = ok ? Ui.M(Math.Abs(left)) : "";
        _rChange.Res(TextBlock.ForegroundProperty, ok && left < 0 ? "Danger" : "Success");
    }

    /// <param name="given">The note the customer hands over; null = what is typed under Paid.</param>
    async Task Pay(PaymentType type, long? given = null)
    {
        if (type.CustomerRequired && O.Customer == null) { if (!await Dialogs.ChooseCustomer(O)) return; Refresh(); }
        var total = Totals.Total;
        // Not enough points for all of it: the rest is paid another way.
        if (type.IsPoints && S.PointsMoney(O.Customer!.Id) is var worth && worth < total)
        {
            if (worth == 0) throw new ShopException($"{O.Customer.Name} has no points yet.");
            await Split(type, worth);
            return;
        }
        var paid = !type.MarkAsPaid || type.IsPoints ? total : given ?? Ui.Amount(_paid.Text);
        if (paid < total) throw new ShopException($"The paid amount is {Ui.M(total - paid)} short. To pay in two ways, for example cash and card, choose Two ways.");
        await Sell([new(type, total)], paid);
    }

    async Task Sell(List<PaymentPart> parts, long paid)
    {
        var (order, number) = (O, O.Number);
        await Counter.Sell(order, parts, paid, _rounds);
        // A part was paid: the rest stays open under View open sales.
        if (order.Id != 0 && S.OpenOrders().Any(x => x.Id == order.Id)) Ui.Main.Toast($"The other rounds of sale {number} are still open.");
    }

    async Task Split(PaymentType? first = null, long most = 0)
    {
        var types = S.PaymentTypes(true);
        var boxes = types.Select(_ => Ui.Box("0", width: 160)).ToList();
        var total = Totals.Total;
        var left = Ui.T("", 22, true);
        var now = boxes[0];
        long Of(TextBox b) => b.Text.Trim() == "" ? 0 : Ui.Amount(b.Text);
        void Show()
        {
            try
            {
                var r = total - boxes.Sum(Of);
                left.Text = r == 0 ? "Paid in full" : r > 0 ? $"{Ui.M(r)} left to pay" : $"{Ui.M(-r)} too much";
                left.Res(TextBlock.ForegroundProperty, r == 0 ? "Success" : "Danger");
            }
            catch (ShopException) { left.Text = "Enter valid amounts"; }
        }
        var rows = new StackPanel { Width = 420 };
        for (var n = 0; n < types.Count; n++)
        {
            var b = boxes[n];
            b.TextAlignment = TextAlignment.Right; b.FontSize = 18;
            b.TextChanged += (_, _) => Show();
            b.GotKeyboardFocus += (_, _) => { now = b; b.SelectAll(); };
            var rest = Ui.B("Rest", () => { b.Text = "0"; b.Text = (Math.Max(0, total - boxes.Sum(Of)) / 100m).ToString("0.##"); });
            rest.Margin = new(6, 0, 0, 0);
            rows.Children.Add(Ui.Grid("", "*,auto,auto", Ui.T(types[n].Name, 16), b.At(0, 1), rest.At(0, 2)).Margin(0, 0, 0, 8));
        }
        if (types.FindIndex(t => t.Id == first?.Id) is >= 0 and var at)
        {
            boxes[at].Text = (most / 100m).ToString("0.##");
            if (types.FindIndex(t => t.ChangeAllowed) is >= 0 and var cash) boxes[cash].Text = ((total - most) / 100m).ToString("0.##");
        }
        Show();
        var body = Ui.Row(Ui.Col(Ui.T($"Total: {Ui.M(total)}", 18, true).Margin(0, 0, 0, 12), rows, left), new NumPad(() => now, null).Margin(30, 0, 0, 0));
        List<PaymentPart> parts = [];
        if (await Ui.Main.Ask("Two ways of paying", body, () =>
            {
                parts = types.Select((t, n) => new PaymentPart(t, Of(boxes[n]))).Where(p => p.Amount != 0).ToList();
                if (parts.Sum(p => p.Amount) != total) throw new ShopException(left.Text + ". The amounts must add up to the total.");
            }, "Pay", focus: boxes[0]))
            await Sell(parts, 0);
    }

    async Task Rounds()
    {
        if (O.Rounds.Count() < 2) throw new ShopException("This sale has one round only.");
        var picks = O.Rounds.Select(r => (Round: r, Box: Ui.Switch($"Round {r}:  {Ui.M(O.Items.Where(i => i.Round == r).Sum(i => i.Total))}", _rounds?.Contains(r) != false))).ToList();
        if (!await Ui.Main.Ask("Select round for payment", Ui.Col(picks.Select(p => (UIElement)p.Box).ToArray()),
                () => { if (picks.All(p => p.Box.IsChecked != true)) throw new ShopException("Choose at least one round."); })) return;
        _rounds = picks.All(p => p.Box.IsChecked == true) ? null : picks.Where(p => p.Box.IsChecked == true).Select(p => p.Round).ToHashSet();
        Refresh();
    }

    public override bool TakesScans => true;

    /// <summary>"And one more of these, please": back to the sale with it.</summary>
    public override void OnScan(string code) { Ui.Main.ToSale(); Ui.Main.Sale!.OnScan(code); }

    public override bool OnKey(Key k)
    {
        switch (k)
        {
            case Key.Escape: Ui.Main.ToSale(); return true;
            case Key.Enter when Keyboard.FocusedElement is Button: return false;
            case Key.Enter or Key.F10 or Key.F12: Ui.Go(() => Pay(Default)); return true;
            default: return false;
        }
    }
}
