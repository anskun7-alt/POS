using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using CornerTill.Core;

namespace CornerTill.Pos;

/// <summary>Management › Quotations: every quotation, with what can be done with the chosen one.</summary>
class QuotesView : UserControl
{
    static Shop S => Ui.Shop;
    readonly Span _span = Span.Month;
    readonly TextBox _search;
    readonly ContentControl _list = new() { Focusable = false }, _side = new() { Focusable = false };
    DataTable _table = null!;

    public QuotesView()
    {
        _search = Lists.Search("Number, customer or note", Load, 260);
        Content = Ui.Grid("auto,auto,*", "*,340",
            Lists.Tools((Glyph.Refresh, "Refresh", Load), ("", "", () => { }), (Glyph.Print, "Print list", () => Printer.Print(_table)), (Glyph.Save, "Excel", () => Printer.Excel(_table))).At(0, 0, 1, 2),
            Ui.Row(Lists.Period(_span, Load), _search).Margin(8, 8, 8, 8).At(1, 0, 1, 2), _list.At(2), _side.At(2, 1));
        Load();
    }

    void Load() => Load(0);

    void Load(long select)
    {
        _side.Content = null;
        _table = new("Quotations", new("Number", 100), new("Date", 90), new("Customer"), new("Valid until", 95), new("State", 150), new("Total", 100, true));
        var list = S.Quotes(_span.From, _span.To, _search.Text);
        foreach (var q in list)
            _table.Add(q, q.Number, q.CreatedAt.ToString("dd-MM-yyyy"), q.CustomerName == "" ? "(no customer)" : q.CustomerName, q.ValidUntil?.ToString("dd-MM-yyyy") ?? "", q.StateText(S.Now), Ui.M(q.Total));
        var g = Lists.View(_table, x => { if (x is Quote q) Ui.Go(() => A4.Show(A4.Quotation(q))); });
        g.SelectionChanged += (_, _) => Side(g.Picked<Quote>());
        _list.Content = list.Count == 0 ? Lists.Empty("No quotations in this period. On the sale screen, add the products, then More › Quotation.") : g;
        if (list.Count > 0) g.SelectedIndex = Math.Max(0, list.FindIndex(q => q.Id == select));
    }

    void Side(Quote? q)
    {
        if (q == null) { _side.Content = null; return; }
        var state = q.StateOn(S.Now);
        var col = new StackPanel { Margin = new(14) };
        col.Children.Add(Ui.T($"Quotation {q.Number}", 18, true));
        col.Children.Add(Ui.T($"{q.CreatedAt:dd-MM-yyyy HH:mm} · {q.UserName}" + (q.CustomerName == "" ? "" : " · " + q.CustomerName), 13, false, "FgDim", true).Margin(0, 3, 0, 6));
        col.Children.Add(Ui.T(q.StateText(S.Now) + (q.ValidUntil is { } v ? $" · valid until {v:dd-MM-yyyy}" : ""), 14, true).Margin(0, 0, 0, 10));
        if (q.Note != "") col.Children.Add(Ui.T(q.Note, 13, false, null, true).Margin(0, 0, 0, 10));
        col.Children.Add(Ui.Grid("", "*,auto", Ui.T("Total", 16, true), Ui.T(Ui.M(q.Total), 16, true).At(0, 1)).Margin(0, 0, 0, 14));
        // The buttons first: a long quotation must not push them out of sight.
        Button B(string glyph, string text, Action go, bool on = true)
        {
            var b = Ui.B(Ui.Label(glyph, text, 14), go);
            b.Height = 42; b.Margin = new(0, 0, 0, 8); b.HorizontalContentAlignment = HorizontalAlignment.Left; b.Padding = new(14, 0, 14, 0); b.IsEnabled = on;
            col.Children.Add(b);
            return b;
        }
        B(Glyph.Doc, "Show, print or send", () => Ui.Go(() => A4.Show(A4.Quotation(q))));
        B(Glyph.Right, "Open on the till", () => Ui.Go(() => ToTill(q)), state is QuoteState.Open or QuoteState.Expired);
        B(Glyph.X, "Cancel quotation", () => Ui.Go(() => Cancel(q)), state is QuoteState.Open or QuoteState.Expired);
        if (state == QuoteState.Expired) col.Children.Add(Ui.T("Its date has passed. On the till it still has the quoted prices; check them first.", 12, false, "FgDim", true));
        col.Children.Add(Ui.T($"{q.Items.Count} items", 13, true, "FgDim").Margin(0, 12, 0, 8));
        foreach (var l in q.Totals.Lines)
            col.Children.Add(Ui.Grid("", "*,auto", Ui.Col(Ui.T(l.Item.NameAndPack, 14, true), Ui.T($"{Ui.Q(l.Item.Qty)} {l.Item.Unit} x {Ui.M(l.Item.Price)}", 12, false, "FgDim")),
                Ui.T(Ui.M(l.Total), 14, true).Margin(8, 0, 0, 0).At(0, 1)).Margin(0, 0, 0, 8));
        _side.Content = new ScrollViewer { Content = col, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    }

    static async Task ToTill(Quote q)
    {
        if (!await Dialogs.LeaveSale()) return;
        Ui.Order = S.OrderFromQuote(q.Id);
        Ui.Main.ToSale();
        Ui.Main.Toast($"Quotation {q.Number} is on the sale. Paying it marks the quotation sold.");
    }

    async Task Cancel(Quote q)
    {
        if (!await Ui.Confirm("Cancel quotation", $"Cancel {q.Number}? It stays on the list as cancelled and can no longer go to the till.", "Cancel it")) return;
        S.CancelQuote(q.Id);
        Load(q.Id);
    }

    /// <summary>The sale screen's "Quotation": the sale on the screen is written down, and stays on the screen.</summary>
    public static async Task FromSale(Order o)
    {
        if (!o.HasItems) throw new ShopException("Add the products to the sale first.");
        var until = Ui.Box(S.Now.AddDays(7).ToString("dd-MM-yyyy"), "dd-mm-yyyy, or empty", 200);
        var note = Ui.Box("", "For example: delivery on Friday");
        note.AcceptsReturn = true; note.Height = 60; note.VerticalContentAlignment = VerticalAlignment.Top;
        Quote? made = null;
        var body = Ui.Col(
            Ui.T($"{o.Items.Count(i => i.Counts)} items, {Ui.M(o.Totals.Total)}" + (o.Customer == null ? ". No customer chosen; the paper says Walk-in customer." : $" for {o.Customer.Name}."), 15, false, null, true),
            Ui.Field("Valid until", until), Ui.Field("Note on the quotation", note),
            Ui.T("Nothing is taken from stock and no money is recorded. The sale stays on the screen.", 13, false, "FgDim", true).Margin(0, 10, 0, 0));
        body.Width = 440;
        if (!await Ui.Main.Ask("Make a quotation", body, () =>
        {
            DateTime? date = null;
            if (until.Text.Trim() != "")
                date = DateTime.TryParseExact(until.Text.Trim(), ["dd-MM-yyyy", "d-M-yyyy", "dd/MM/yyyy", "d/M/yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                    ? d : throw new ShopException("Write the date as day-month-year, for example 25-12-2026.");
            made = S.SaveQuote(o, date, note.Text);
        }, "Save quotation", focus: note)) return;
        if (made != null) await A4.Show(A4.Quotation(made), o.Customer?.Phone);
    }
}
