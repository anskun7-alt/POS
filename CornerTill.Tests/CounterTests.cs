using CornerTill.Core;

namespace CornerTill.Tests;

/// <summary>Scanning, refunds end to end, held sales, each cashier's own choices and the figures by day, week, month and year.</summary>
public partial class ShopTests
{
    [Theory]
    [InlineData("8961000123453")]
    [InlineData("8961000123453\r")]
    [InlineData("]E08961000123453")] // the scanner says first what kind of code it read
    [InlineData("۸۹۶۱۰۰۰۱۲۳۴۵۳")] // Windows was set to Urdu
    [InlineData("0108961000123453172712311012AB")] // GS1: number, expiry date, batch
    [InlineData("(01)08961000123453(17)271231")]
    [InlineData("https://shop.example/01/08961000123453?x=1")] // GS1 web address in a QR code
    [InlineData("08961000123453")]
    public void Every_way_a_scanner_sends_a_number_finds_the_product(string sent)
    {
        var p = P("Biscuits", 50);
        p.Barcodes = ["8961000123453"];
        _s.SaveProduct(p);
        Assert.Equal(p.Id, ScanCode.Find(_s.Products(true), sent)!.Value.Product.Id);
        Assert.Equal(p.Id, _s.ProductByBarcode(sent)!.Id);
    }

    [Fact]
    public void Qr_text_american_codes_codes_and_packs_are_found_too()
    {
        var (a, b, c) = (P("Jam", 100), P("Tea", 200), P("Soap", 40));
        a.Barcodes = ["JAM-Strawberry/500g"]; b.Barcodes = ["036000291452"]; c.Code = "77";
        c.Packs = [new() { UnitId = _s.Units().First(u => u.Name == "Carton").Id, Contains = 24 * Money.One, Price = 90_000, Barcode = "6281006482906" }];
        foreach (var p in new[] { a, b, c }) _s.SaveProduct(p);
        var all = _s.Products(true);
        (string Name, string Pack)? Of(string s) => ScanCode.Find(all, s) is { } f ? (f.Product.Name, f.Pack?.UnitName ?? "") : null;
        Assert.Equal(("Jam", ""), Of("jam-strawberry/500G"));
        Assert.Equal(("Tea", ""), Of("0036000291452")); // 12 digits sent as 13
        Assert.Equal(("Soap", "Carton"), Of("6281006482906"));
        Assert.Equal(("Soap", ""), Of("77"));
        Assert.Null(Of("4006381333931"));
        Assert.Null(Of("  "));
        Assert.Equal("08961000123453", ScanCode.ToKeep("https://x.example/01/08961000123453"));
        Assert.Equal("Hello", ScanCode.ToKeep("Hello"));
    }

    [Fact]
    public void A_scanner_is_told_from_a_person_by_its_speed()
    {
        var w = new ScanWatch();
        var t = 1000;
        void Type(string s, int gap) { foreach (var c in s) { t += gap; w.Key(t); w.Text(c.ToString()); } }
        Type("8961000123453", 8);
        Assert.Equal("8961000123453", w.End(t + 8));
        Type("8961000123453", 140);
        Assert.Null(w.End(t + 140));
        // Somebody types a letter and then scans: only the scan counts.
        Type("c", 10); t += 400; Type("12345678", 20);
        Assert.Equal("12345678", w.End(t + 20));
        // A short number and a quick Enter is still a person.
        Type("12", 30);
        Assert.Null(w.End(t + 30));
        // No Enter at the end.
        Type("8961000123453", 8);
        Assert.Equal("8961000123453", w.Silence());
        Type("1234", 8);
        Assert.Null(w.Silence());
        // A key held down is not a scanner.
        for (var i = 0; i < 12; i++) { t += 30; w.Key(t, i > 0); w.Text("1"); }
        Assert.Null(w.End(t + 30));
    }

    /// <summary>One bill with everything on it: a piece with tax, a pack, a weight, a line discount, a cart discount, paid in two ways.</summary>
    [Fact]
    public void A_mixed_bill_comes_back_piece_by_piece_to_the_last_paisa()
    {
        _s.SaveTax(new() { Name = "GST", Rate = 1700 });
        var tax = _s.Taxes()[0].Id;
        var cola = P("Cola", 85, tax: tax, included: false);
        var soap = P("Soap", 40);
        soap.Packs = [new() { UnitId = _s.Units().First(u => u.Name == "Carton").Id, Contains = 24 * Money.One, Price = 91_000 }];
        _s.SaveProduct(soap); soap = _s.Products().First(p => p.Id == soap.Id);
        var sugar = P("Sugar", 151, weight: true);
        _s.SaveStock(StockKind.Purchase, [new() { Product = cola, Qty = 20_000 }, new() { Product = soap, Qty = 100_000 }, new() { Product = sugar, Qty = 10_000 }]);
        var before = new[] { cola, soap, sugar }.Select(p => _s.StockOf(p.Id)).ToList();
        var o = _s.NewOrder();
        o.Add(cola, 3_000, false, _now); o.Add(soap, 1_000, false, _now, soap.Packs[0]); o.Add(sugar, 1_250, false, _now);
        o.Items[0].Discount = new(DiscountKind.Percent, 750);
        o.Discount = new(DiscountKind.Fixed, 3_333);
        var total = o.Totals.Total;
        var d = _s.Checkout(o, [new(_cash, total - 50_000), new(_card, 50_000)], 0);
        var lines = _s.Lines(d.Id);
        long back = 0, backTax = 0;
        foreach (var part in new Dictionary<long, long>[] { new() { [lines[0].Id] = 1_000 }, new() { [lines[2].Id] = 333, [lines[0].Id] = 1_000 }, new() { [lines[1].Id] = 1_000 } })
        {
            var r = _s.Refund(d.Id, _cash, "Wrong item", part);
            (back, backTax) = (back + r.Total, backTax + r.Tax);
        }
        Assert.Throws<ShopException>(() => _s.Refund(d.Id, _cash, "Wrong item", new Dictionary<long, long> { [lines[0].Id] = 2_000 }));
        var last = _s.Refund(d.Id, _cash, "Wrong item");
        Assert.Equal((d.Total, d.Tax), (back + last.Total, backTax + last.Tax));
        Assert.Equal(before, new[] { cola, soap, sugar }.Select(p => _s.StockOf(p.Id)));
        Assert.Equal((0L, 0L), (_s.SalesBetween(_now.Date, _now.Date.AddDays(1)).Net, _s.ProfitTotal(_now, _now).Sales));
        Assert.Throws<ShopException>(() => _s.Refund(d.Id, _cash, "Again"));
        Assert.Throws<ShopException>(() => _s.Refund(last.Id, _cash, "Refund of a refund"));
        // The whole bill was given back in cash, though part of it had come in by card.
        Assert.Equal(-50_000, _s.PreviewDay().CashInDrawer);
    }

    [Fact]
    public void A_refund_needs_a_reason_and_a_way_to_pay()
    {
        var d = Pay(With((P("Cola", 100), 2)), _cash);
        Assert.Throws<ShopException>(() => _s.Refund(d.Id, _cash, " "));
        Assert.Throws<ShopException>(() => _s.Refund(d.Id, _credit, "Warm"));
        Assert.Throws<ShopException>(() => _s.Refund(d.Id, _cash, "Warm", new Dictionary<long, long> { [_s.Lines(d.Id)[0].Id] = -1_000 }));
        Assert.DoesNotContain(_s.Documents(_now, _now), x => x.IsRefund);
        // Yesterday's bill comes back today: today's figures go down, yesterday's stay.
        _now = _now.AddDays(1);
        _s.Refund(d.Id, _cash, "Warm");
        Assert.Equal((20_000L, -20_000L), (_s.SalesBetween(_now.Date.AddDays(-1), _now.Date).Net, _s.SalesBetween(_now.Date, _now.Date.AddDays(1)).Net));
    }

    [Fact]
    public void A_sale_on_hold_keeps_the_name_it_was_given()
    {
        var o = With((P("Cola", 100), 2));
        _s.SetNote(o, " Man with the blue car ");
        _s.SaveOrder(o);
        var waiting = _s.OpenOrders().Single();
        Assert.Equal(("Man with the blue car", true, false), (waiting.Title, waiting.Matches("BLUE"), waiting.Matches("red")));
        _s.SetNote(o, "Ali");
        Assert.Equal("Ali", _s.LoadOrder(o.Id).Note);
        _s.SetNote(o, "");
        Assert.Equal($"Sale {o.Number}", _s.OpenOrders().Single().Title);
        Assert.Throws<ShopException>(() => _s.SetNote(o, new string('x', 61)));
    }

    [Fact]
    public void Each_cashier_has_their_own_buttons_and_layout()
    {
        var (a, b, c) = (P("Cola", 100), P("Chips", 50), P("Bread", 90));
        List<string> Names() => _s.QuickProducts(_s.Products(true), 9).List.Select(p => p.Name).ToList();
        Pay(With((b, 1)), _cash);
        Assert.Equal(["Chips"], Names()); // what sells most
        _s.SetQuick([c.Id, a.Id, c.Id]);
        Assert.Equal(["Bread", "Cola"], Names());
        _s.Layout = "visual";
        _s.SignIn(Cashier, "");
        Assert.Equal(["Chips"], Names());
        Assert.Equal("easy", _s.Layout);
        _s.SetQuick([a.Id]);
        _s.SignIn(Owner, "");
        Assert.Equal(["Bread", "Cola"], Names());
        Assert.Equal("visual", _s.Layout);
        // One that is no longer sold leaves the buttons; none left = back to what sells most.
        _s.DeleteProduct(c);
        Assert.Equal(["Cola"], Names());
        _s.SetQuick([]);
        Assert.Equal(["Chips"], Names());
        _s.SetForAll("quick.list", $"{b.Id},{a.Id}");
        _s.SignIn(Cashier, "");
        Assert.Equal(["Chips", "Cola"], Names());
    }

    [Fact]
    public void Periods_start_on_monday_and_are_compared_up_to_the_same_moment()
    {
        _now = new(2026, 12, 16, 12, 0, 0); // a Wednesday
        Assert.Equal((new DateTime(2026, 12, 14), new DateTime(2026, 12, 20)), (Period.Of(PeriodKind.Week, _now).From, Period.Of(PeriodKind.Week, _now).To));
        Assert.Equal(new DateTime(2026, 12, 14), Period.Of(PeriodKind.Week, new(2026, 12, 20)).From);
        Assert.Equal((31, 28), ((Period.Of(PeriodKind.Month, _now).Until - Period.Of(PeriodKind.Month, _now).From).Days, Period.Of(PeriodKind.Month, new(2027, 3, 31)).Step(-1).To.Day));
        Assert.Equal(("Today", "Yesterday", "This week", "Last month", "This year", "2024"), (Period.Of(PeriodKind.Day, _now).Name(_now), Period.Of(PeriodKind.Day, _now.AddDays(-1)).Name(_now),
            Period.Of(PeriodKind.Week, _now).Name(_now), Period.Of(PeriodKind.Month, _now.AddMonths(-1)).Name(_now), Period.Of(PeriodKind.Year, _now).Name(_now), Period.Of(PeriodKind.Year, new(2024, 5, 5)).Name(_now)));

        var cola = P("Cola", 100);
        var today = _now;
        void Sell(DateTime at, int n) { _now = at; Pay(With((cola, n)), _cash); }
        Sell(today.AddDays(-7).AddHours(-1), 1);      // last week, before noon on Wednesday
        Sell(today.AddDays(-7).AddHours(3), 4);       // last week, later that day
        Sell(today.AddDays(-2), 2);
        Sell(today.AddHours(-1), 3);
        _now = today;
        _s.Refund(_s.Documents(today, today).First().Id, _cash, "Warm", new Dictionary<long, long> { [_s.Lines(_s.Documents(today, today).First().Id)[0].Id] = 1_000 });
        var week = Period.Of(PeriodKind.Week, today);
        Assert.Equal((40_000L, 2), _s.SalesBetween(week.From, week.Until));
        Assert.Equal((10_000L, 1), _s.SalesBefore(week));
        var points = _s.SalesPoints(week);
        Assert.Equal(["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"], points.Select(p => p.Name));
        Assert.Equal((20_000L, 20_000L, 50_000L), (points[0].Now, points[2].Now, points[2].Before));
        foreach (var kind in Enum.GetValues<PeriodKind>()) Assert.Equal(_s.SalesBetween(Period.Of(kind, today).From, Period.Of(kind, today).Until).Net, _s.SalesPoints(Period.Of(kind, today)).Sum(p => p.Now));
        var rows = _s.PeriodRows(PeriodKind.Week, today.AddDays(-20), today);
        Assert.Equal([(2, 50_000L, 10_000L, 40_000L), (2, 50_000L, 0L, 50_000L)], rows.Select(r => (r.Bills, r.Sales, r.Returned, r.Net)));
        Assert.Equal(90_000, _s.PeriodRows(PeriodKind.Year, today.AddDays(-20), today).Single().Net);
    }

    [Fact]
    public void One_program_becomes_one_shop_once()
    {
        var dir = Directory.CreateTempSubdirectory("till-start-").FullName;
        try
        {
            Assert.Null(ShopStart.Read(dir));
            var old = Path.Combine(dir, "old.db");
            using (var s = new Shop(old)) { s.AddSampleProducts(); s.Set("shop.name", "Before"); }
            var stamp = File.GetLastWriteTimeUtc(old);
            File.WriteAllBytes(Path.Combine(dir, "logo.png"), [1, 2, 3]);
            File.WriteAllText(Path.Combine(dir, "shop.json"), $$"""{ "name": "Blue Shop", "manager": "Sara", "billFormat": "BS-ddmmyy-000", "logo": "logo.png", "startFrom": "{{old.Replace("\\", "\\\\")}}" }""");
            var start = ShopStart.Read(dir)!;
            var data = Path.Combine(dir, "new", "shop.db");
            Assert.True(start.CopyData(data));
            Assert.False(start.CopyData(data)); // there is data now: never again
            using (var s = new Shop(data, () => _now))
            {
                Assert.True(s.SetUp(start, dir));
                Assert.Equal(("Blue Shop", "BS-ddmmyy-000", "AQID", "Sara"), (s.Setting("shop.name"), s.BillFormatNow, s.Setting("shop.logo"), s.Users().First(u => u.IsManager).Name));
                Assert.NotEmpty(s.Products());
                s.SignIn(s.Users().First(u => u.IsManager), "");
                var o = s.NewOrder(); o.Add(s.Products()[0], 1_000, false, _now);
                Assert.Equal($"BS-{_now:ddMMyy}-001", s.Checkout(o, [new(s.PaymentTypes()[0], o.Totals.Total)], o.Totals.Total).Number);
                s.Set("shop.name", "Renamed by hand");
                Assert.False(s.SetUp(start, dir));
                Assert.Equal("Renamed by hand", s.Setting("shop.name"));
            }
            Assert.Equal(stamp, File.GetLastWriteTimeUtc(old));
            File.WriteAllText(Path.Combine(dir, "shop.json"), "{ oops");
            Assert.Throws<ShopException>(() => ShopStart.Read(dir));
        }
        finally { Directory.Delete(dir, true); }
    }
}
