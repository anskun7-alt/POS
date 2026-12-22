using System.Windows;
using System.Windows.Controls;
using CornerTill.Core;

namespace CornerTill.Pos;

/// <summary>Money between the shop and its suppliers.</summary>
static class SupplierMoney
{
    static Shop S => Ui.Shop;

    /// <summary>One way to pay. No type = cash that is not from the register.</summary>
    public record Way(string Text, PaymentType? Type, bool Later = false) { public override string ToString() => Text; }

    public static List<Way> Ways(string before = "") =>
        [.. S.PaymentTypes(true).Where(p => p.MarkAsPaid && !p.IsPoints).Select(p => new Way(before + (p.ChangeAllowed ? p.Name + " from the register" : p.Name), p)), new(before + "Cash, not from the register", null)];

    public static string Due(StockDocument d) => d.Due is not { } day ? "" : $"{day:dd-MM-yyyy}{(d.Overdue(S.Now) ? " late" : "")}";

    /// <summary>The same list for the Documents screen, where the panel beside it says the rest.</summary>
    public static DataTable OwedShort(string search)
    {
        var t = new DataTable("Not paid yet", new("Supplier"), new("Number", 125), new("Date", 90), new("Pay by", 120), new("Total", 95, true), new("Left to pay", 105, true)) { Dated = true };
        bool Has(string s) => s.Contains(search.Trim(), StringComparison.CurrentCultureIgnoreCase);
        var docs = S.UnpaidToSuppliers().Where(d => Has(d.SupplierName) || Has(d.Number) || Has(d.Reference)).ToList();
        foreach (var d in docs) t.Add(d, d.SupplierName == "" ? "(no supplier)" : d.SupplierName, d.Number, d.CreatedAt.ToString("dd-MM-yyyy"), Due(d), Ui.M(d.Billed), Ui.M(d.Left));
        t.Total = ["Total", "", "", "", Ui.M(docs.Sum(d => d.Billed)), Ui.M(docs.Sum(d => d.Left))];
        return t;
    }

    /// <summary>Everything bought from one supplier and sent back to them, with what was paid.</summary>
    public static DataTable Of(Customer c, List<StockDocument> docs)
    {
        var t = new DataTable($"Purchases from {c.Name}", new("Number", 130), new("Date", 95), new("What"), new("Their bill", 95), new("Total", 95, true), new("Paid", 80), new("Left to pay", 100, true)) { Dated = true };
        foreach (var d in docs) t.Add(d, d.Number, d.CreatedAt.ToString("dd-MM-yyyy"), d.KindText, d.Reference, Ui.M(d.Kind == StockKind.Purchase ? d.Total : -d.Total), d.PaidText, d.Left == 0 ? "" : Ui.M(d.Left));
        t.Total = ["Total", "", "", "", Ui.M(docs.Sum(d => d.Kind == StockKind.Purchase ? d.Total : -d.Total)), "", Ui.M(docs.Sum(d => d.Left))];
        return t;
    }

    public static DataTable Owed()
    {
        var t = new DataTable("Money owed to suppliers", new("Supplier"), new("Paper", 120), new("Date", 95), new("Their bill", 95), new("Pay by", 125), new("Total", 95, true), new("Paid", 95, true), new("Left to pay", 105, true))
            { Dated = true, Note = "Everything not paid until now, whatever dates are chosen. Minus means the supplier has to give money back. Purchases from before this list was made are not in it." };
        var docs = S.UnpaidToSuppliers();
        foreach (var d in docs) t.Add(d, d.SupplierName == "" ? "(no supplier)" : d.SupplierName, d.Number, d.CreatedAt.ToString("dd-MM-yyyy"), d.Reference, Due(d), Ui.M(d.Billed), Ui.M(d.PaidAmount), Ui.M(d.Left));
        t.Total = ["Total", "", "", "", "", Ui.M(docs.Sum(d => d.Billed)), Ui.M(docs.Sum(d => d.PaidAmount)), Ui.M(docs.Sum(d => d.Left))];
        return t;
    }

    public static async Task<bool> Pay(StockDocument d)
    {
        if (!await Counter.Allowed("stock")) return false;
        var back = d.Left < 0;
        var amount = Ui.Box((Math.Abs(d.Left) / 100m).ToString("0.##"));
        amount.FontSize = 30; amount.FontWeight = FontWeights.Bold; amount.TextAlignment = TextAlignment.Right; amount.Height = 56;
        var way = new ComboBox { ItemsSource = Ways(), SelectedIndex = 0, MinWidth = 420, HorizontalAlignment = HorizontalAlignment.Stretch };
        var body = Ui.Col(Ui.T($"{(d.SupplierName == "" ? d.KindText : d.SupplierName)} · {d.Number}", 15, true),
            Ui.T($"{(back ? "They still have to give back" : "Left to pay")} {Ui.M(Math.Abs(d.Left))}", 14, false, "Danger").Margin(0, 2, 0, 6),
            Ui.Field(back ? "How did the money come back?" : "How is it paid?", way), Ui.Field("Amount", amount), new NumPad(() => amount, null).Margin(0, 10, 0, 0));
        if (!await Ui.Main.Ask(back ? "Money from a supplier" : "Pay a supplier", body, () => S.PaySupplier(d.Id, ((Way)way.SelectedItem).Type, Ui.Amount(amount.Text)), "Save", focus: amount)) return false;
        if (((Way)way.SelectedItem).Type?.ChangeAllowed == true) Counter.Drawer();
        Ui.Main.Toast("Payment saved");
        return true;
    }

    public static async Task<bool> Undo(StockDocument d)
    {
        var last = S.SupplierPayments(d.Id).Last(p => p.CanUndo);
        if (!await Counter.Allowed("stock")) return false;
        if (!await Ui.Confirm("Take back a payment", $"{Ui.M(Math.Abs(last.Amount))} ({last.Name}) on {d.Number} was written by mistake?\n\n{(last.FromRegister ? "The register's cash is put right too. " : "")}Both lines stay on the list.", "Take it back", true)) return false;
        S.UndoSupplierPayment(d.Id);
        Ui.Main.Toast("Payment taken back");
        return true;
    }

    /// <summary>What was paid on a purchase and the buttons to pay it, for the panel beside the list.</summary>
    public static FrameworkElement? About(StockDocument d, Action done)
    {
        if (d.Billed == 0) return null;
        var col = new StackPanel { Margin = new(0, 8, 0, 0) };
        col.Children.Add(Ui.Line().Margin(0, 0, 0, 10));
        void Line(string a, string b, string? colour = null, bool bold = false) => col.Children.Add(Ui.Grid("", "*,auto", Ui.T(a, 13, bold, bold ? null : "FgDim", true), Ui.T(b, 14, true, colour).Margin(8, 0, 0, 0).At(0, 1)).Margin(0, 0, 0, 7));
        foreach (var p in S.SupplierPayments(d.Id)) Line($"{p.At:dd-MM-yyyy}  {p.Name}", Ui.M(p.Amount));
        if (d.Left == 0) Line(d.PaidText, Ui.M(d.Billed), "Success", true);
        else Line(d.Left > 0 ? "Left to pay" : "They still have to give back", Ui.M(Math.Abs(d.Left)), "Danger", true);
        if (d.Left > 0 && d.Due != null) Line("Pay by", Due(d), d.Overdue(S.Now) ? "Danger" : null);
        if (d.Left != 0)
        {
            var pay = Ui.B(Ui.Label(Glyph.Cash, d.Left > 0 ? "Pay the supplier" : "Money came back", 14), () => Ui.Go(async () => { if (await Pay(d)) done(); }), "GreenButton");
            pay.Height = 42;
            col.Children.Add(pay.Margin(0, 6, 0, 0));
        }
        if (S.SupplierPayments(d.Id).Any(p => p.CanUndo))
        {
            var undo = Ui.B("Last payment was a mistake", () => Ui.Go(async () => { if (await Undo(d)) done(); }));
            undo.Height = 36;
            col.Children.Add(undo.Margin(0, 6, 0, 0));
        }
        return col;
    }
}

/// <summary>Reports about buying: what goes bad, what to buy, and what was earned.</summary>
static class BuyingReports
{
    static Shop S => Ui.Shop;

    public static string DaysText(int days) => days < -1 ? $"Expired {-days} days ago" : days == -1 ? "Expired yesterday" : days == 0 ? "Last day today" : days == 1 ? "1 day left" : $"{days} days left";

    public static DataTable Expiry()
    {
        var d = new DataTable("Expiry dates", new("Expires", 95), new("State", 150), new("Code", 60), new("Product"), new("Still here", 85, true), new("Unit", 70), new("Cost value", 100, true), new("Came in", 95), new("Supplier", 130))
        {
            Dated = true,
            Note = "Goods in stock that were given a date on a purchase or a count, whatever dates are chosen. What came in first counts as sold first, so look at the shelf too.",
        };
        var lots = S.ExpiryDates();
        foreach (var l in lots) d.Add(l, l.Expires.ToString("dd-MM-yyyy"), DaysText(l.Days), l.Product.Code, l.Product.Name, Ui.Q(l.Qty), l.Product.UnitName, Ui.M(l.Value), l.Received.ToString("dd-MM-yyyy"), l.Supplier);
        d.Total = ["Total", "", "", "", "", "", Ui.M(lots.Sum(l => l.Value)), "", ""];
        return d;
    }

    public static DataTable ToBuy()
    {
        var d = new DataTable($"What to buy {S.Now:dd-MM-yyyy}", new("Supplier", 125), new("Code", 55), new("Product"), new("In stock", 75, true), new("Sold, 30 days", 105, true), new("Buy", 55, true), new("In packs", 145), new("Cost price", 80, true), new("Total", 90, true))
            { Dated = true, Note = "Products at their warning or run out. How many and from whom are set on the product (Stock); otherwise it is what was bought last time." };
        var list = S.Reorder();
        foreach (var r in list)
            d.Add(r, r.Supplier == "" ? "(no supplier)" : r.Supplier, r.Product.Code, r.Product.Name, Ui.Q(r.InStock), Ui.Q(r.Sold30), r.Order == 0 ? "?" : Ui.Q(r.Order), Packs(r.Product, r.Order), Ui.M(r.Product.Cost), Ui.M(r.Value));
        d.Total = ["Total", "", "", "", "", "", "", "", Ui.M(list.Sum(r => r.Value))];
        return d;
    }

    static string Packs(Product p, long qty) { var t = p.StockText(qty); var at = t.IndexOf('='); return at < 0 ? p.UnitName : t[(at + 2)..]; }

    public static DataTable Profit(string title, string first, List<ProfitLine> list, DateTime f, DateTime t)
    {
        var all = S.ProfitTotal(f, t);
        var lost = S.LostCost(f, t);
        var none = list.Count(x => x.NoCost > 0);
        var d = new DataTable(title, new(first), new("Quantity", 90, true), new("Sales without tax", 130, true), new("What it cost", 120, true), new("Earned", 120, true), new("Margin", 80, true))
        {
            Note = (lost > 0 ? $"Expired, damaged and missing goods cost {Ui.M(lost)}, so {Ui.M(all.Earned - lost)} is left after them. " : "") + "Rent, salaries and other expenses are not taken off."
                + (none > 0 ? $" {(all.NoCost == 1 ? "1 line was" : all.NoCost + " lines were")} sold with no cost price saved; there the whole price counts as earned." : ""),
        };
        foreach (var x in list) d.Add(x, x.Name, Ui.Q(x.Qty), Ui.M(x.Sales), x.NoCost > 0 && x.Cost == 0 ? "no cost saved" : Ui.M(x.Cost), Ui.M(x.Earned), x.Margin);
        d.Total = ["Total", Ui.Q(all.Qty), Ui.M(all.Sales), Ui.M(all.Cost), Ui.M(all.Earned), all.Margin];
        return d;
    }
}
