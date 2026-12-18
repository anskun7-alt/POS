using System.Diagnostics;
using CornerTill.Core;
using Xunit.Abstractions;

namespace CornerTill.Tests;

/// <summary>What goes wrong in a real shop: receipt numbers over the days, power cuts, a wrong clock, full disks, and months of sales.</summary>
public partial class ShopTests
{
    [Fact]
    public void Receipt_numbers_are_the_date_and_a_counter_that_starts_again_each_day()
    {
        var tea = P("Tea", 50);
        _now = new(2026, 12, 17, 23, 50, 0);
        Assert.Equal(["1712260001", "1712260002"], new[] { Pay(With((tea, 1)), _cash).Number, Pay(With((tea, 1)), _cash).Number });
        var first = _s.FindSale("1712260001")!;
        _now = new(2026, 12, 18, 0, 5, 0); // past midnight
        var next = Pay(With((tea, 2)), _cash);
        Assert.Equal("1812260001", next.Number);
        Assert.Equal(next.Id, _s.FindSale("1")!.Id); // bill 1 of today
        var back = _s.Refund(first.Id, _cash, "Damaged");
        Assert.Equal("RF-1812260001", back.Number);
        Assert.Equal("1812260002", Pay(With((tea, 1)), _cash).Number); // a refund does not use up a number
        // The barcode on the receipt finds the right bill, although every day has a number 1.
        Assert.Equal(first.Id, _s.SaleByReceiptCode(_s.ReceiptCode(first))!.Id);
        Assert.Equal(next.Id, _s.SaleByReceiptCode(_s.ReceiptCode(next))!.Id);
        // The clock was put back a day: the numbers of that day go on, none comes twice.
        _now = new(2026, 12, 17, 12, 0, 0);
        Assert.Equal("1712260003", Pay(With((tea, 1)), _cash).Number);
    }

    [Fact]
    public void Only_a_manager_changes_the_pattern_and_no_number_comes_twice()
    {
        var tea = P("Tea", 50);
        _now = new(2026, 12, 17, 10, 0, 0);
        Assert.False(_s.BillFormatChosen);
        Pay(With((tea, 1)), _cash);
        _s.SetBillFormat("ddmmyy000"); // three digits: today's count goes on
        Assert.True(_s.BillFormatChosen);
        Assert.Equal("171226002", _s.NextBill("ddmmyy000"));
        Assert.Equal("171226002", Pay(With((tea, 1)), _cash).Number);
        _s.SetBillFormat("inv-DDMMYY-000");
        Assert.Equal("INV-171226-001", Pay(With((tea, 1)), _cash).Number);
        _s.SetBillFormat("ddmmyy0000");
        Assert.Equal("1712260003", Pay(With((tea, 1)), _cash).Number);
        foreach (var wrong in new[] { "", "ddmmyy", "dd000", "ddmm000", "mm-000", "ddmmyy00", "000-000", "ddddmmyy000", "ddmmyy 000", "ddmmyy0000000000", "ABCDEFGHIJKLMNOP-ddmmyy-000" })
            Assert.Throws<ShopException>(() => _s.SetBillFormat(wrong));
        foreach (var ready in BillFormat.Ready) Assert.Equal(ready, BillFormat.Check(ready));
        // Capitals, a name glued to the date, and the first number written out all mean what they look like.
        Assert.Equal("FB-ddmmyyyy-00000", BillFormat.Check("FB-DDMMYYYY-00001"));
        Assert.Equal("FB-17122026-00001", BillFormat.Number(BillFormat.Check("FB-DDMMYYYY-00001"), new(2026, 12, 17), 1, 1));
        Assert.Equal("FBddmmyy000", BillFormat.Check("FbDdMmYy000"));
        Assert.Equal("ADD-ddmmyy-000", BillFormat.Check("add-ddmmyy-000"));
        Assert.Throws<ShopException>(() => BillFormat.Check("ddmmyyy-000"));
        _s.SignIn(Cashier, "");
        Assert.Throws<ShopException>(() => _s.SetBillFormat("ddmmyy000"));
        Assert.Equal("ddmmyy0000", _s.BillFormatNow);
    }

    [Fact]
    public void More_than_the_digits_hold_just_gets_longer()
    {
        Assert.Equal("1712261000", BillFormat.Number("ddmmyy000", new(2026, 12, 17), 1, 1000));
        Assert.Equal("2-0017", BillFormat.Number("#-0000", new(2026, 12, 17), 2, 17));
        Assert.Equal("2026-000001", BillFormat.Number("yyyy-000000", new(2026, 12, 17), 1, 1));
    }

    [Fact]
    public void After_a_power_cut_the_sale_is_still_there_but_never_a_paid_one()
    {
        var (tea, rice) = (P("Tea", 50), P("Rice", 360, weight: true));
        var who = new Customer { Name = "Ahmed" };
        _s.SaveCustomer(who);
        var o = With((tea, 2));
        o.Add(rice, 1_250, false, _now);
        o.Customer = who; o.Items[0].Discount = new(DiscountKind.Percent, 1000);
        _s.KeepDraft(o);
        var total = o.Totals.Total;
        var back = _s.TakeDraft()!;
        Assert.Equal((total, "Ahmed", 2, 1_250L), (back.Totals.Total, back.Customer!.Name, back.Items.Count, back.Items[1].Qty));
        Assert.Null(_s.TakeDraft());
        // Paid, put on hold or thrown away: nothing comes back.
        _s.KeepDraft(back); Pay(back, _cash); Assert.Null(_s.TakeDraft());
        o = With((tea, 1)); _s.KeepDraft(o); _s.SaveOrder(o); Assert.Null(_s.TakeDraft());
        // Two more items on a sale that was on hold.
        o.Add(tea, 2_000, false, _now); _s.KeepDraft(o);
        back = _s.TakeDraft()!;
        Assert.Equal((o.Id, o.Number, 3_000L), (back.Id, back.Number, back.Items.Sum(i => i.Qty)));
        Pay(back, _cash);
        Assert.Empty(_s.OpenOrders());
    }

    [Fact]
    public void A_copy_is_made_each_day_and_the_oldest_go()
    {
        var dir = Directory.CreateTempSubdirectory("till-daily-").FullName;
        try
        {
            P("Tea", 50);
            for (var d = 0; d < 33; d++) { Assert.NotNull(_s.DailyBackup(dir)); Assert.Null(_s.DailyBackup(dir)); _now = _now.AddDays(1); }
            Assert.Equal(Shop.DailyKept, Directory.GetFiles(dir).Length);
            _now = _now.AddDays(-1);
            P("Coffee", 90);
            var file = _s.DailyBackup(dir, again: true)!;
            Assert.Equal(2, Shop.ReadBackup(file).Products);
            Assert.Throws<ShopException>(() => _s.DailyBackup("Q:\\not there", true));
            _s.Set("backup.auto", false);
            Assert.Null(_s.DailyBackup(dir, true));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void A_clock_that_fell_back_is_noticed()
    {
        Assert.Null(_s.ClockIsBehind);
        Pay(With((P("Tea", 50), 1)), _cash);
        Assert.Null(_s.ClockIsBehind);
        var then = _now;
        _now = new(2020, 1, 1, 8, 0, 0);
        Assert.Equal(then, _s.ClockIsBehind);
    }

    [Fact]
    public void A_barcode_in_the_quantity_box_is_refused()
    {
        var o = With((P("Tea", 50), 1));
        Assert.Throws<ShopException>(() => o.SetQty(o.Items[0], 8_961_000_123_453));
        Assert.Throws<ShopException>(() => o.Add(_s.Products()[0], 200_000_000, false, _now));
        Assert.Equal(1_000, o.Items[0].Qty);
    }

    [Fact]
    public void Whole_rupees_leave_out_the_paisa_and_come_back_whole()
    {
        _s.Set("total.whole", true);
        var o = With((P("Tea", 55), 3), (P("Soap", 73), 1));
        o.Items[0].Discount = new(DiscountKind.Percent, 750); // 165 - 12.375
        _s.Prepare(o);
        Assert.Equal(225_00, o.Totals.Total);
        var d = Pay(o, _cash);
        Assert.Equal((225_00, 225_00), (d.Total, _s.Lines(d.Id).Sum(l => l.Total)));
        Assert.Equal(225_00, _s.Refund(d.Id, _cash, "Damaged").Total);
    }
}

public class ManyMonths(ITestOutputHelper say)
{
    /// <summary>4,000 products and half a year of sales in a real file. The books must add up, and nothing may feel slow.</summary>
    [Fact]
    public void Half_a_year_of_sales_adds_up_and_stays_quick()
    {
        var dir = Directory.CreateTempSubdirectory("till-year-").FullName;
        try
        {
            var now = new DateTime(2026, 6, 1, 9, 0, 0);
            var file = Path.Combine(dir, "shop.db");
            var s = new Shop(":memory:", () => now);
            s.SignIn(s.Users().First(u => u.IsManager), "");
            var rnd = new Random(7);
            var piece = s.Units().First(u => u.Name == "Piece").Id;
            foreach (var n in Enumerable.Range(1, 4000)) s.SaveProduct(new() { Name = $"Product {n}", Code = n.ToString(), Price = rnd.Next(10, 900) * 100, Cost = 500, UnitId = piece, Barcodes = [$"89{n:00000000000}"] });
            var all = s.Products(true);
            var cash = s.PaymentTypes()[0];
            long sold = 0, given = 0, pieces = 0;
            var numbers = new HashSet<string>();
            for (var day = 0; day < 180; day++)
            {
                for (var b = 0; b < 40; b++)
                {
                    now = now.AddMinutes(15);
                    var o = s.NewOrder();
                    for (var i = rnd.Next(1, 7); i > 0; i--) { var q = rnd.Next(1, 5); o.Add(all[rnd.Next(rnd.Next(60, all.Count))], q * 1000, false, now); pieces += q; }
                    if (b % 9 == 0) o.Discount = new(DiscountKind.Percent, 1000);
                    var d = s.Checkout(o, [new(cash, o.Totals.Total)], 0);
                    sold += d.Total;
                    Assert.True(numbers.Add(d.Number), d.Number);
                    if (b % 20 == 0) { pieces -= s.Lines(d.Id).Sum(l => l.Qty) / 1000; given += s.Refund(d.Id, cash, "Customer changed mind").Total; }
                }
                now = now.Date.AddDays(1).AddHours(9);
            }
            now = now.AddDays(-1).AddHours(8);
            s.Backup(file);
            s.Dispose();

            var slow = new List<string>();
            T Time<T>(string what, int most, Func<T> work)
            {
                work(); // the first time also reads the disk
                var w = Stopwatch.StartNew();
                var r = work();
                say.WriteLine($"{w.ElapsedMilliseconds,5} ms  {what}");
                if (w.ElapsedMilliseconds > most) slow.Add($"{what}: {w.ElapsedMilliseconds} ms");
                return r;
            }
            s = new Shop(file, () => now);
            s.SignIn(s.Users().First(u => u.IsManager), "");
            all = Time("read 4,000 products", 400, () => s.Products(true));
            Time("what sells most", 200, () => s.QuickProducts(all, 30));
            Time("scan", 60, () => ScanCode.Find(all, "8900000002000"));
            Time("one sale", 250, () => { var o = s.NewOrder(); o.Add(all[0], 1000, false, now); var d = s.Checkout(o, [new(cash, o.Totals.Total)], 0); sold += d.Total; pieces++; return d; });
            Time("put the sale on the screen aside", 100, () => { var o = s.NewOrder(); o.Add(all[0], 1000, false, now); s.KeepDraft(o); return 0; });
            Time("find a bill by its number", 200, () => s.FindBills("0107260003"));
            Time("find bills by a product", 600, () => s.FindBills("Product 77"));
            Time("stock list", 800, () => s.Stock());
            var year = new DateTime(now.Year, 1, 1);
            var docs = Time("all bills of the year", 1500, () => s.Documents(year, now));
            Time("day's bills", 200, () => s.Documents(now, now));
            Assert.Equal(sold, docs.Where(d => !d.IsRefund).Sum(d => d.Total));
            Assert.Equal(given, docs.Where(d => d.IsRefund).Sum(d => d.Total));
            Assert.Equal(-pieces * 1000, s.Stock().Sum(r => r.Qty));
            foreach (var kind in Enum.GetValues<PeriodKind>()) Time($"dashboard, {kind}", 900, () => DashboardWork(s, kind, now));
            Time("backup", 4000, () => s.DailyBackup(dir, true));
            say.WriteLine($"{new FileInfo(file).Length / 1_048_576.0:0.0} MB, {docs.Count} bills");
            s.Dispose();
            Assert.True(slow.Count == 0, string.Join("; ", slow));
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    static int DashboardWork(Shop s, PeriodKind kind, DateTime now)
    {
        var p = Period.Of(kind, now);
        s.Documents(p.From, p.To); s.SalesBefore(p); s.ProfitTotal(p.From, p.To); s.SalesPoints(p); s.Stock(); s.ByGroup(p.From, p.To); s.ByProduct(p.From, p.To); s.ByCustomer(p.From, p.To); s.Unpaid();
        return s.PeriodRows(kind, p.Step(kind == PeriodKind.Year ? -4 : -11).From, p.To).Count;
    }
}
