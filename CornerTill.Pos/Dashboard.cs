using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using CornerTill.Core;

namespace CornerTill.Pos;

/// <summary>How the shop is doing: by day, week, month or year, always beside the period before it.</summary>
class DashboardView : UserControl
{
    static Shop S => Ui.Shop;
    static PeriodKind _kind = PeriodKind.Day;
    Period _p = Period.Of(_kind, S.Now);
    readonly StackPanel _tabs = new() { Orientation = Orientation.Horizontal };
    readonly ContentControl _nav = new() { Focusable = false }, _body = new() { Focusable = false };
    readonly ScrollViewer _scroll;

    public DashboardView()
    {
        foreach (var (kind, name) in new[] { (PeriodKind.Day, "Day"), (PeriodKind.Week, "Week"), (PeriodKind.Month, "Month"), (PeriodKind.Year, "Year") })
        {
            var r = new RadioButton { Content = Ui.T(name, 15), GroupName = "dashboard", IsChecked = kind == _kind, Padding = new(20, 9, 20, 9) };
            r.Checked += (_, _) => Go(new Period(_kind = kind, default) with { From = Period.Of(kind, _p.Holds(S.Now) ? S.Now : _p.From).From });
            _tabs.Children.Add(r);
        }
        var bar = Ui.Panel(Ui.Grid("", "auto,*", _tabs, _nav.At(0, 1)));
        bar.Uid = "dashboard";
        bar.BorderThickness = new(0, 0, 0, 1); bar.Padding = new(8, 0, 12, 0);
        Content = Ui.Grid("auto,*", "", bar, (_scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = _body }).At(1));
        Draw();
    }

    internal void Go(Period p)
    {
        var other = p.Kind != _p.Kind;
        _p = p;
        if (other) foreach (RadioButton r in _tabs.Children) if (((TextBlock)r.Content).Text == p.Kind.ToString()) r.IsChecked = true;
        _kind = p.Kind;
        Draw();
        _scroll.ScrollToTop();
    }

    static FrameworkElement Fact(string name, string value, FrameworkElement? under = null, string? colour = null, string? glyph = null, string tile = "Accent")
    {
        var text = Ui.Col(Ui.T(name, 13, false, "FgDim"), Ui.T(value, 22, true, colour).Margin(0, 3, 0, 3), under ?? Ui.T(" ", 12));
        var inside = glyph == null ? (FrameworkElement)text : Ui.Grid("", "*,auto", text, DashboardCharts.IconTile(glyph, colour ?? tile).At(0, 1));
        var p = Ui.Panel(inside, pad: 14);
        p.CornerRadius = new(8); p.Margin = new(0, 0, 10, 10);
        return p;
    }

    /// <summary>More or less than the period before: an arrow and a word, not only a colour.</summary>
    FrameworkElement Change(long now, long before)
    {
        if (before <= 0) return Ui.T(now == 0 ? " " : "None before", 12, false, "FgDim");
        var part = (now - before) * 100m / before;
        if (Math.Abs(part) < 0.5m) return Ui.T("Same as before", 12, false, "FgDim");
        var up = part > 0;
        var t = Ui.T($"{Math.Abs(part):0}% {(up ? "more" : "less")} than before", 12, false, "FgDim");
        return Ui.Row(Ui.Icon(up ? Glyph.Up : Glyph.Down, 11, up ? "Success" : "Danger").Margin(0, 1, 5, 0), t);
    }

    void Draw()
    {
        var (f, t) = (_p.From, _p.To > S.Now ? S.Now.Date : _p.To);
        Button Step(string glyph, int by, string tip) { var b = Ui.B(Ui.Icon(glyph, 13), () => Go(_p.Step(by)), "Flat", tip); b.Width = 42; b.Height = 36; b.Focusable = false; return b; }
        var next = Step(Glyph.Right, 1, "Later");
        next.IsEnabled = _p.Until <= S.Now;
        var name = _p.Name(S.Now);
        var title = Ui.T(name == _p.Dates ? name : $"{name}, {_p.Dates}", 15, true);
        title.MinWidth = 250; title.TextAlignment = TextAlignment.Center;
        var nav = Ui.Row(Step(Glyph.Left, -1, "Earlier"), title, next);
        nav.HorizontalAlignment = HorizontalAlignment.Right;
        if (!_p.Holds(S.Now)) nav.Children.Insert(0, Ui.B(Ui.T("Back to now", 13), () => Go(Period.Of(_p.Kind, S.Now)), "Flat"));
        _nav.Content = nav;

        var docs = S.Documents(f, t);
        var bills = docs.Count(d => !d.IsRefund);
        var sales = docs.Where(d => !d.IsRefund).Sum(d => d.Total);
        var returned = docs.Where(d => d.IsRefund).Sum(d => d.Total);
        var before = S.SalesBefore(_p);
        var profit = S.ProfitTotal(f, t);
        var facts = new UniformGrid { Columns = 5, Margin = new(0, 0, 0, 0) };
        facts.Children.Add(Fact("Sales after refunds", Ui.M(sales - returned), Change(sales - returned, before.Net), glyph: Glyph.Cash));
        facts.Children.Add(Fact("Bills", bills.ToString(), Change(bills, before.Bills), glyph: Glyph.Doc));
        facts.Children.Add(Fact("Average bill", bills == 0 ? "---" : Ui.M(sales / bills), glyph: Glyph.Chart));
        facts.Children.Add(Fact("Given back", Ui.M(returned), Ui.T(docs.Count - bills is var n && n == 0 ? "No refunds" : n == 1 ? "1 refund" : $"{n} refunds", 12, false, "FgDim"), glyph: Glyph.Refund, tile: "Warn"));
        facts.Children.Add(Fact("Earned", Ui.M(profit.Earned), Ui.T("After cost and tax", 12, false, "FgDim"), profit.Earned < 0 ? "Danger" : null, Glyph.Up, "Success"));

        var points = S.SalesPoints(_p);
        var by = _p.Kind switch { PeriodKind.Day => "hour by hour", PeriodKind.Year => "month by month", _ => "day by day" };
        var chart = Lists.Card($"Sales {by}", Lists.Compare(points, name, char.ToUpper(_p.BeforeName[0]) + _p.BeforeName[1..]));

        var low = S.Stock().Where(r => r.IsLow && r.Product.Enabled).OrderBy(r => r.Qty).ToList();
        var debts = S.UnpaidToSuppliers();
        var late = debts.Any(d => d.Overdue(S.Now));
        var bad = S.ExpiryDates().Count(l => l.Days <= Shop.ExpirySoonDays);
        var today = new UniformGrid { Columns = 4 };
        today.Children.Add(Fact("Customers owe you", Ui.M(S.Unpaid().Sum(d => d.Owed)), Ui.T("Today", 12, false, "FgDim"), glyph: Glyph.People, tile: "Warn"));
        today.Children.Add(Fact("You owe suppliers", Ui.M(debts.Sum(d => d.Left)), Ui.T(late ? "Some of it is late" : "Today", 12, false, late ? "Danger" : "FgDim"), glyph: Glyph.Transfer, tile: "Warn"));
        today.Children.Add(Fact("Low or out of stock", low.Count.ToString(), Ui.T("Products, today", 12, false, "FgDim"), low.Count > 0 ? "Danger" : null, Glyph.Box, "Success"));
        today.Children.Add(Fact("Expired or nearly", bad.ToString(), Ui.T($"Within {Shop.ExpirySoonDays} days", 12, false, "FgDim"), bad > 0 ? "Danger" : null, Glyph.Calendar, "Success"));

        var lowList = new StackPanel();
        foreach (var r in low.Take(9)) lowList.Children.Add(Ui.Grid("", "*,auto", Ui.T(r.Product.Name, 13), Ui.T($"{Ui.Q(r.Qty)} {r.Product.UnitName}", 13, true, "Danger").At(0, 1)).Margin(0, 0, 0, 9));
        if (low.Count == 0) lowList.Children.Add(Lists.Empty("Everything is well stocked"));
        var note = Ui.T($"\"Before\" is {_p.BeforeName}{(_p.Holds(S.Now) ? ", up to the same time" : "")}: {Ui.M(before.Net)} from {before.Bills} {(before.Bills == 1 ? "bill" : "bills")}.", 13, false, "FgDim").Margin(2, 0, 0, 12);
        if (before.Bills == 0) note.Visibility = Visibility.Collapsed;
        // How they paid, when they came, and eat in or take away: pictures, each with its figures beside it.
        var service = S.ByService(f, t);
        var pictures = Ui.Grid("", "*,*", Lists.Card("How customers paid", DashboardCharts.Ring(S.ByPayment(f, t), "No payments in this period")),
            Lists.Card("Busiest hours", DashboardCharts.Hours(S.ByHour(f, t))).At(0, 1));
        var parts = service.Count(x => x.Amount > 0) > 1 ? Lists.Card("Dine in and takeaway", DashboardCharts.Ring(service, "")) : null;
        _body.Content = Ui.Col(facts, note, chart, pictures, parts ?? new Border(), today, Rows(),
            Ui.Grid("", "*,*", Lists.Card("Top products", Lists.Bars(S.ByProduct(f, t))), Lists.Card("Top product groups", Lists.Bars(S.ByGroup(f, t))).At(0, 1)),
            Ui.Grid("", "*,*", Lists.Card("Top customers", Lists.Bars(S.ByCustomer(f, t).Where(x => x.Name != "(no customer)").ToList())), Lists.Card("Low or out of stock", lowList).At(0, 1))).Margin(12, 12, 2, 12);
    }

    /// <summary>The last days, weeks, months or years under each other; a press opens one.</summary>
    FrameworkElement Rows()
    {
        var (count, name) = _p.Kind switch { PeriodKind.Day => (14, "Day by day"), PeriodKind.Week => (12, "Week by week"), PeriodKind.Month => (12, "Month by month"), _ => (10, "Year by year") };
        var rows = S.PeriodRows(_p.Kind, _p.Step(1 - count).From, _p.To).ToDictionary(r => r.Period.From);
        var first = S.FirstSale;
        var list = new StackPanel();
        static Grid Line(string a, string b, string c, string d, string e, string g, bool head, bool now, FrameworkElement? bar = null)
        {
            var r = Ui.Grid("", "*,140,90,130,120,130,130");
            if (bar != null) r.Children.Add(bar.Margin(12, 0, 4, 0).At(0, 1));
            foreach (var (x, i) in new[] { a, b, c, d, e, g }.Select((x, i) => (x, i)))
            {
                var t = Ui.T(x, 13.5, !head && (now || i == 4), head ? "FgDim" : null);
                t.HorizontalAlignment = i == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right;
                r.Children.Add(t.At(0, i == 0 ? 0 : i + 1));
            }
            return r;
        }
        var most = Math.Max(1, rows.Values.Max(x => (long?)x.Net) ?? 1);
        list.Children.Add(Line("", "Bills", "Sales", "Given back", "After refunds", "Earned", true, false).Margin(10, 0, 10, 6));
        for (var p = _p; p.From > _p.Step(-count).From && p.Until > first; p = p.Step(-1))
        {
            var at = p;
            var r = rows.GetValueOrDefault(p.From) ?? new(p, 0, 0, 0, 0);
            var title = p.Name(S.Now) is var n && n != p.Dates ? $"{n}, {p.Dates}" : n;
            var b = Ui.B(Line(title, r.Bills == 0 ? "-" : r.Bills.ToString(), Ui.M(r.Sales), r.Returned == 0 ? "-" : Ui.M(r.Returned), Ui.M(r.Net), Ui.M(r.Earned), false, p == _p, DashboardCharts.RowBar(r.Net, most, p == _p)), () => Go(at), "Flat");
            b.HorizontalContentAlignment = HorizontalAlignment.Stretch; b.Padding = new(10, 0, 10, 0); b.Height = 36; b.Focusable = false;
            list.Children.Add(b);
        }
        return Lists.Card(name, list);
    }
}
