using CornerTill.Core;
using Microsoft.Data.Sqlite;

namespace CornerTill.Tests;

/// <summary>
/// A new shop in an empty file: two days of buying, selling, returns, credit, losses and counting, with the program closed and
/// opened again in between. Every figure the program shows is compared with one worked out by hand in the comments here, and at the
/// end the file itself is read without the program to see that the books inside it add up.
/// </summary>
public sealed class FromScratchTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("till-scratch-").FullName;
    DateTime _now = new(2026, 12, 21, 9, 0, 0); // a Monday
    Shop _s = null!;

    string Data => Path.Combine(_dir, "shop.db");

    public void Dispose()
    {
        _s?.Dispose();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    /// <summary>The program is closed and started again: only what is in the file is left.</summary>
    void Reopen()
    {
        _s?.Dispose();
        _s = new Shop(Data, () => _now);
        _s.SignIn(_s.Users().First(u => u.IsManager), "");
    }

    void At(int hour, int minute) => _now = _now.Date.AddHours(hour).AddMinutes(minute);
    Product P(string name) => _s.Products().First(p => p.Name == name);
    Customer C(string name) => _s.Customers().First(c => c.Name == name);
    PaymentType T(string code) => _s.PaymentTypes().First(t => t.Code == code);
    long StockOf(string name) => _s.StockOf(P(name).Id);
    (long Tea, long Cola, long Rice, long Soap) Shelf => (StockOf("Tea"), StockOf("Cola"), StockOf("Rice"), StockOf("Soap"));

    Order Sale(params (string Name, long Qty)[] items)
    {
        var o = _s.NewOrder();
        foreach (var (name, qty) in items) o.Add(P(name), qty, false, _now);
        return o;
    }

    static (long Before, long Discount, long Subtotal, long Tax, long Total) Sums(SaleDocument d) => (d.BeforeDiscount, d.Discount, d.Subtotal, d.Tax, d.Total);
    static Dictionary<string, long> Map(IEnumerable<NameAmount> list) => list.ToDictionary(x => x.Name, x => x.Amount);
    static Dictionary<string, long> D(params (string Name, long Amount)[] rows) => rows.ToDictionary(x => x.Name, x => x.Amount);

    [Fact]
    public void Two_days_from_an_empty_file_and_every_figure_is_right()
    {
        Reopen();
        Assert.Empty(_s.Products());
        Assert.Empty(_s.Stock());
        Assert.Empty(_s.Documents(_now.AddYears(-1), _now));
        var (day1, day2) = (_now.Date, _now.Date.AddDays(1));

        // ------------------------------------------------------------ setting the shop up
        var gst = new Tax { Name = "GST", Rate = 1600 };
        _s.SaveTax(gst);
        long Unit(string name) => _s.Units().First(u => u.Name == name).Id;
        long Group(string name) => _s.SaveGroup(new() { Name = name });
        _s.SaveProduct(new() { Name = "Tea", Code = "1", Price = 50_00, Cost = 30_00, UnitId = Unit("Piece"), GroupId = Group("Hot drinks"), LowStock = 90_000, Barcodes = ["8961000000011"] });
        _s.SaveProduct(new()
        {
            Name = "Cola", Code = "2", Price = 80_00, Cost = 60_00, UnitId = Unit("Bottle"), GroupId = Group("Cold drinks"), TaxIds = [gst.Id],
            Packs = [new() { UnitId = Unit("Carton"), Contains = 24_000, Price = 1840_00, Barcode = "8961000000028" }],
        });
        _s.SaveProduct(new() { Name = "Rice", Code = "3", Price = 360_00, Cost = 300_00, UnitId = Unit("Kg"), GroupId = Group("Grocery") });
        // Rs 100 before tax: the customer pays 116.
        _s.SaveProduct(new() { Name = "Soap", Code = "4", Price = 100_00, Cost = 70_00, UnitId = Unit("Piece"), GroupId = Group("Household"), TaxIds = [gst.Id], TaxIncluded = false });
        _s.SaveProduct(new() { Name = "Delivery", Code = "5", Price = 150_00, IsService = true });
        _s.SaveProduct(new() { Name = "Tea and cola", Code = "6", Price = 120_00, UnitId = Unit("Piece"), Parts = [new() { ProductId = P("Tea").Id }, new() { ProductId = P("Cola").Id }] });
        _s.SaveCustomer(new() { Name = "Ahmed", Phone = "03001234567" });
        _s.SaveCustomer(new() { Name = "Bilal", TaxExempt = true });
        _s.SaveCustomer(new() { Name = "Metro", IsCustomer = false, IsSupplier = true });
        _s.Set("shop.name", "Corner shop");

        Reopen(); // everything typed so far must come back from the file
        Assert.Equal("Corner shop", _s.Setting("shop.name"));
        var cola = P("Cola");
        Assert.Equal((1600L, true, 80_00L, "GST"), (cola.TaxRate, cola.TaxIncluded, cola.PriceWithTax, cola.TaxText));
        Assert.Equal((24_000L, 1840_00L, "8961000000028", "Carton of 24"), (cola.Packs[0].Contains, cola.Packs[0].Price, cola.Packs[0].Barcode, cola.Packs[0].Label));
        Assert.Equal((116_00L, 100_00L, false), (P("Soap").PriceWithTax, P("Soap").PriceBeforeTax, P("Soap").TaxIncluded));
        Assert.True(P("Rice").AllowFraction);
        Assert.Equal((2, 90_00L, true), (P("Tea and cola").Parts.Count, P("Tea and cola").Cost, P("Tea and cola").IsService));
        Assert.Equal("Tea", _s.ProductByBarcode("8961000000011")!.Name);
        Assert.Equal("Cola", _s.ProductByBarcode("8961000000028")!.Name);
        Assert.True(C("Bilal").TaxExempt);
        Assert.Equal((false, true), (C("Metro").IsCustomer, C("Metro").IsSupplier));
        var (cash, card, credit) = (T("CASH"), T("CARD"), T("CREDIT"));
        var owner = _s.Users().First(u => u.IsManager);
        var cashier = _s.Users().First(u => !u.IsManager);

        // ---------------------------------------------------------------- day 1: goods come in
        // Tea 100 x 30 = 3,000 · Cola 5 cartons x 1,440 = 7,200 · Rice 50 kg x 300 = 15,000 · Soap 40 x 70 = 2,800 → 28,000, to pay by the 28th.
        var bought = _s.SaveStock(StockKind.Purchase,
        [
            new() { Product = P("Tea"), Qty = 100_000, Cost = 30_00 }, new() { Product = cola, Pack = cola.Packs[0], Qty = 5_000, Cost = 1440_00 },
            new() { Product = P("Rice"), Qty = 50_000, Cost = 300_00 }, new() { Product = P("Soap"), Qty = 40_000, Cost = 70_00 },
        ], C("Metro"), "INV-771", settle: new(true, null, day1.AddDays(7)));
        Assert.Equal((28_000_00L, 28_000_00L, 0L), (bought.Total, bought.Billed, bought.PaidAmount));
        Assert.Equal((100_000L, 120_000L, 50_000L, 40_000L), Shelf);
        Assert.Equal(60_00, P("Cola").Cost); // a carton at 1,440 is 60 a bottle

        At(9, 5);
        _s.AddCash(true, 500_00, "Float");

        // S1: 2 tea (100) + 1.25 kg rice (450) = 550, cash, a 1,000 note.
        At(9, 10);
        var o = Sale(("Tea", 2_000), ("Rice", 1_250));
        var s1 = _s.Checkout(o, [new(cash, o.Totals.Total)], 1000_00);
        Assert.Equal((550_00L, 550_00L, 0L, 1000_00L, 450_00L, "2112260001"), (s1.Total, s1.Subtotal, s1.Tax, s1.Tendered, s1.Change, s1.Number));

        // S2: a carton of cola (1,840) + 3 bottles (240) = 2,080 by card. Tax inside: 1,840 − 1,586.21 = 253.79 and 240 − 206.90 = 33.10.
        At(9, 20);
        o = Sale(("Cola", 3_000));
        o.Add(cola, 1_000, false, _now, cola.Packs[0]);
        var s2 = _s.Checkout(o, [new(card, o.Totals.Total)]);
        Assert.Equal((2080_00L, 0L, 1793_11L, 286_89L, 2080_00L), Sums(s2));
        Assert.Equal(2, _s.Lines(s2.Id).Count);

        // S3: 2 soap at 116 = 232, 10% off the bill = 23.20 → 208.80; tax inside 208.80 − 180 = 28.80.
        At(9, 30);
        o = Sale(("Soap", 2_000));
        o.Discount = new(DiscountKind.Percent, 1000);
        var s3 = _s.Checkout(o, [new(cash, o.Totals.Total)]);
        Assert.Equal((232_00L, 23_20L, 180_00L, 28_80L, 208_80L), Sums(s3));

        // S4: Ahmed takes 5 tea (250), one deal (120) and delivery (150) = 520: 200 in cash, 320 on credit.
        At(9, 40);
        o = Sale(("Tea", 5_000), ("Tea and cola", 1_000), ("Delivery", 1_000));
        Assert.Throws<ShopException>(() => _s.Checkout(o, [new(cash, 200_00), new(credit, 320_00)])); // credit needs a name
        o.Customer = C("Ahmed");
        var s4 = _s.Checkout(o, [new(cash, 200_00), new(credit, 320_00)]);
        Assert.Equal((520_00L, 200_00L, 320_00L, false), (s4.Total, s4.Paid, s4.Owed, s4.IsPaid));
        Assert.Equal(320_00, _s.Owed(C("Ahmed").Id));

        // S5 (cashier): Bilal pays no tax: 2 cola 160 → 137.93.
        _s.SignIn(cashier, "");
        At(9, 50);
        o = Sale(("Cola", 2_000));
        o.Customer = C("Bilal");
        var s5 = _s.Checkout(o, [new(cash, o.Totals.Total)]);
        Assert.Equal((137_93L, 0L, 137_93L, 0L, 137_93L), Sums(s5));

        // S6 (cashier): 3 tea 150, 20% off the line = 120, then Rs 20 off the bill = 100, card.
        At(10, 0);
        o = Sale(("Tea", 3_000));
        o.Items[0].Discount = new(DiscountKind.Percent, 2000);
        o.Discount = new(DiscountKind.Fixed, 20_00);
        var s6 = _s.Checkout(o, [new(card, o.Totals.Total)]);
        Assert.Equal((150_00L, 50_00L, 100_00L, 0L, 100_00L), Sums(s6));
        Assert.Equal("Cashier", s6.UserName);
        _s.SignIn(owner, "");

        Assert.Equal((89_000L, 90_000L, 48_750L, 38_000L), Shelf);

        // On hold: 2 tea wait. Nothing leaves the shelf, and it is still there after the program was closed.
        At(10, 10);
        var hold = Sale(("Tea", 2_000));
        _s.SetNote(hold, "Blue car");
        _s.SaveOrder(hold);
        Reopen();
        Assert.Equal((89_000L, 90_000L, 48_750L, 38_000L), Shelf);
        var waiting = Assert.Single(_s.OpenOrders());
        Assert.Equal(("Blue car", 100_00L, 1), (waiting.Title, waiting.Total, waiting.Items));
        (cash, card, credit) = (T("CASH"), T("CARD"), T("CREDIT"));
        // S7: half a kilo of rice (180) is added and it is paid: 280 from a 500 note.
        o = _s.LoadOrder(waiting.Id);
        o.Add(P("Rice"), 500, false, _now);
        var s7 = _s.Checkout(o, [new(cash, o.Totals.Total)], 500_00);
        Assert.Equal((280_00L, 220_00L, "2112260007"), (s7.Total, s7.Change, s7.Number));
        Assert.Empty(_s.OpenOrders());

        // A sale on hold that is thrown away: no bill, no stock, one line in the list of voids.
        At(10, 20);
        var gone = Sale(("Soap", 4_000));
        _s.SaveOrder(gone);
        _s.VoidOrder(gone, "Entered by mistake");
        Assert.Empty(_s.OpenOrders());

        // The power goes off with 2 kg of rice on the screen: the sale comes back, nothing was sold.
        var screen = Sale(("Rice", 2_000));
        _s.KeepDraft(screen);
        Reopen();
        var back = _s.TakeDraft()!;
        Assert.Equal((720_00L, 2_000L), (back.Totals.Total, back.Items[0].Qty));
        (cash, card, credit) = (T("CASH"), T("CARD"), T("CREDIT"));
        Assert.Equal((87_000L, 90_000L, 48_250L, 38_000L), Shelf);

        // R1: one tea of S1 comes back and can be sold again: 50 in cash.
        At(10, 30);
        var r1 = _s.Refund(s1.Id, cash, "Customer changed mind", new Dictionary<long, long> { [_s.Lines(s1.Id)[0].Id] = 1_000 });
        Assert.Equal((50_00L, "RF-2112260001", true), (r1.Total, r1.Number, r1.IsRefund));
        Assert.Equal(88_000, StockOf("Tea"));

        // R2: one soap of S3 comes back damaged: half the bill, 104.40 (tax 14.40). It does not go back on the shelf.
        At(10, 40);
        var r2 = _s.Refund(s3.Id, cash, "Damaged", new Dictionary<long, long> { [_s.Lines(s3.Id)[0].Id] = 1_000 });
        Assert.Equal((116_00L, 11_60L, 90_00L, 14_40L, 104_40L), Sums(r2));
        Assert.Equal(38_000, StockOf("Soap"));
        Assert.Equal(("Damaged", 70_00L), (_s.LossOfRefund(r2.Id)!.Loss, _s.LossOfRefund(r2.Id)!.Total));

        // R3: Ahmed brings back 2 of his 5 tea: 100 comes off what he owes, no money moves.
        At(10, 50);
        var r3 = _s.Refund(s4.Id, cash, "Customer changed mind", new Dictionary<long, long> { [_s.Lines(s4.Id)[0].Id] = 2_000 });
        Assert.Equal((100_00L, 0L), (r3.Total, _s.CashGiven(r3.Id)));
        Assert.Equal(220_00, _s.Owed(C("Ahmed").Id));
        Assert.Equal(90_000, StockOf("Tea"));

        // Ahmed pays 120 of it in cash.
        At(11, 0);
        Assert.Throws<ShopException>(() => _s.CollectCredit(s4.Id, cash, 220_01));
        _s.CollectCredit(s4.Id, cash, 120_00);
        Assert.Equal(100_00, _s.Owed(C("Ahmed").Id));

        At(11, 10);
        _s.AddCash(false, 300_00, "To the bank");

        // 2 tea are found expired.
        At(11, 20);
        var lost = _s.SaveStock(StockKind.LossAndDamage, [new() { Product = P("Tea"), Qty = 2_000, Cost = 30_00 }], loss: "Expired");
        Assert.Equal(60_00, lost.Total);

        // One carton of cola goes back to Metro: 1,440 comes off the bill.
        At(11, 30);
        cola = P("Cola");
        var sent = _s.SaveStock(StockKind.ReturnToSupplier, [new() { Product = cola, Pack = cola.Packs[0], Qty = 1_000, Cost = 1440_00 }], C("Metro"), settle: new(true));
        Assert.Equal((-1440_00L, 0L), (sent.Billed, sent.Left));

        // The rice is weighed: 47 kg are there, the books said 48.25.
        At(11, 40);
        _s.SaveStock(StockKind.InventoryCount, [new() { Product = P("Rice"), Qty = 47_000, Cost = 300_00 }]);

        // 1,000 from the drawer to Metro.
        At(11, 50);
        _s.PaySupplier(bought.Id, cash, 1000_00);
        Assert.Throws<ShopException>(() => _s.PaySupplier(bought.Id, cash, 25_560_01));

        // A quotation for Ahmed, 5 soap: nothing leaves the shelf.
        o = Sale(("Soap", 5_000));
        o.Customer = C("Ahmed");
        var quote = _s.SaveQuote(o, day1.AddDays(7));
        Assert.Equal((580_00L, 80_00L), (quote.Total, quote.Tax));

        // ------------------------------------------------------------- day 1: the shelf
        // Tea 100 − 2 − 5 − 1 (deal) − 3 − 2 + 1 + 2 − 2 = 88 · Cola 120 − 27 − 1 (deal) − 2 − 24 = 66 · Rice 50 − 1.25 − 0.5 − 1.25 = 47 · Soap 40 − 2 + 1 − 1 = 38
        Assert.Equal((88_000L, 66_000L, 47_000L, 38_000L), Shelf);
        var rows = _s.Stock().ToDictionary(r => r.Product.Name);
        Assert.Equal(new[] { "Cola", "Rice", "Soap", "Tea" }, rows.Keys.Order().ToArray()); // the service and the deal have no stock
        Assert.Equal((88_000L, 2640_00L, 4400_00L, true), (rows["Tea"].Qty, rows["Tea"].CostTotal, rows["Tea"].ValueTotal, rows["Tea"].IsLow));
        Assert.Equal((66_000L, 3960_00L, 5280_00L, false), (rows["Cola"].Qty, rows["Cola"].CostTotal, rows["Cola"].ValueTotal, rows["Cola"].IsLow));
        Assert.Equal("66 Bottle = 2 Carton of 24 + 18", P("Cola").StockText(66_000));
        Assert.Contains(_s.Reorder(), r => r.Product.Name == "Tea" && r.InStock == 88_000 && r.Order == 100_000 && r.Supplier == "Metro");
        var flow = _s.StockInOut(day1, day1).ToDictionary(f => f.Name);
        Assert.Equal(new StockFlow("1", "Tea", "Piece", 0, 100_000, 13_000, 3_000, 2_000, 0, 88_000), flow["Tea"]);
        Assert.Equal(new StockFlow("2", "Cola", "Bottle", 0, 96_000, 30_000, 0, 0, 0, 66_000), flow["Cola"]);
        Assert.Equal(new StockFlow("3", "Rice", "Kg", 0, 50_000, 1_750, 0, 0, -1_250, 47_000), flow["Rice"]);
        Assert.Equal(new StockFlow("4", "Soap", "Piece", 0, 40_000, 2_000, 1_000, 1_000, 0, 38_000), flow["Soap"]);
        foreach (var f in flow.Values) Assert.Equal(f.Closing, f.Opening + f.In + f.Returned - f.Sold - f.Lost + f.Counted);
        var history = _s.StockHistory(P("Tea").Id, day1, day1);
        Assert.Equal((9, 88_000L, 100_000L), (history.Count, history[0].InStock, history[^1].InStock));
        Assert.Equal(88_000, history.Sum(m => m.Change));
        var lostList = _s.LostStock(day1, day1);
        Assert.Equal(new[] { ("Expired", "Tea", 2_000L, 0L, 60_00L), ("Damaged", "Soap", 0L, 1_000L, 70_00L) }, lostList.Select(l => (l.Reason, l.Name, l.Found, l.Returned, l.Value)).ToArray());
        Assert.Equal(130_00, _s.LostCost(day1, day1));

        // ------------------------------------------------------------- day 1: the money
        // Sales 550 + 2,080 + 208.80 + 520 + 137.93 + 100 + 280 = 3,876.73 · returned 50 + 104.40 + 100 = 254.40 · net 3,622.33
        var docs = _s.Documents(day1, day1);
        Assert.Equal((7, 3), (docs.Count(d => !d.IsRefund), docs.Count(d => d.IsRefund)));
        var sum = _s.Summary(day1, day1);
        Assert.Equal((7, 2, 2, 5), (sum.Bills, sum.People, sum.WithName, sum.NoName));
        Assert.Equal((3876_73L, 254_40L, 3622_33L, 3), (sum.Sales, sum.RefundTotal, sum.Net, sum.Refunds));
        Assert.Equal((61_60L, 301_29L, 120_00L), (sum.Discount, sum.Tax, sum.CreditCollected)); // discount 23.20 + 50 − 11.60; tax 286.89 + 28.80 − 14.40
        // Drawer: float 500 + cash sales 550 + 208.80 + 200 + 137.93 + 280 − refunds 50 + 104.40 + Ahmed 120 − bank 300 − Metro 1,000 = 542.33
        Assert.Equal((1376_73L, 154_40L, 120_00L, 500_00L, 1300_00L, 542_33L), (sum.CashSales, sum.CashRefunds, sum.CashCollected, sum.CashIn, sum.CashOut, sum.CashChange));
        Assert.Equal(542_33, _s.CashNow()[^1].Left);

        var byProduct = _s.ByProduct(day1, day1);
        Assert.Equal(D(("Tea", 400_00), ("Cola", 2217_93), ("Rice", 630_00), ("Soap", 104_40), ("Tea and cola", 120_00), ("Delivery", 150_00)), Map(byProduct));
        Assert.Equal((9_000L, 29_000L, 1_750L, 1_000L), (byProduct.First(x => x.Name == "Tea").Qty, byProduct.First(x => x.Name == "Cola").Qty, byProduct.First(x => x.Name == "Rice").Qty, byProduct.First(x => x.Name == "Soap").Qty));
        Assert.Equal(D(("Hot drinks", 400_00), ("Cold drinks", 2217_93), ("Grocery", 630_00), ("Household", 104_40), ("(no group)", 270_00)), Map(_s.ByGroup(day1, day1)));
        Assert.Equal(D(("Manager", 3384_40), ("Cashier", 237_93)), Map(_s.ByUser(day1, day1)));
        Assert.Equal(D(("(no customer)", 3064_40), ("Ahmed", 420_00), ("Bilal", 137_93)), Map(_s.ByCustomer(day1, day1)));
        Assert.Equal(3622_33, _s.ByDay(day1, day1).Single().Amount);
        Assert.Equal(3622_33, _s.ByHour(day1, day1).Sum(x => x.Amount));
        // However it is cut, it is the same money.
        foreach (var cut in new[] { byProduct, _s.ByGroup(day1, day1), _s.ByUser(day1, day1), _s.ByCustomer(day1, day1), _s.ByService(day1, day1), _s.ByPayment(day1, day1) })
            Assert.Equal(3622_33, cut.Sum(x => x.Amount));
        // Cash 1,376.73 − 154.40 · card 2,080 + 100 · credit 320 − the 100 that came off it again
        Assert.Equal(D(("Cash", 1222_33), ("Card", 2180_00), ("Credit", 220_00)), Map(_s.ByPayment(day1, day1)));

        // Tax at 16%: cola 253.79 + 33.10, soap 28.80 − 14.40 = 301.29 on 1,883.11 · everything else has none.
        Assert.Equal(new[] { new TaxAtRate(1600, false, 1883_11, 301_29, 2184_40, 2), new TaxAtRate(0, false, 1437_93, 0, 1437_93, 5) }, _s.TaxByRate(day1, day1));

        // Earned: sold without tax 3,321.04, what it cost 2,695 → 626.04. Delivery has no cost price.
        var profit = _s.ProfitTotal(day1, day1);
        Assert.Equal((3321_04L, 2695_00L, 626_04L, 1), (profit.Sales, profit.Cost, profit.Earned, profit.NoCost));
        var earned = _s.ProfitByProduct(day1, day1).ToDictionary(x => x.Name);
        Assert.Equal((400_00L, 270_00L), (earned["Tea"].Sales, earned["Tea"].Cost)); // 12 sold less 3 back = 9 tea at 30; S6's discounts are in the 400
        Assert.Equal((1931_04L, 1740_00L), (earned["Cola"].Sales, earned["Cola"].Cost)); // carton 1,440 + 5 bottles 300
        Assert.Equal((120_00L, 90_00L), (earned["Tea and cola"].Sales, earned["Tea and cola"].Cost));

        // What is owed, both ways.
        Assert.Equal((s4.Id, 100_00L), (_s.Unpaid().Single().Id, _s.Unpaid().Single().Owed));
        var debt = _s.UnpaidToSuppliers().Single();
        Assert.Equal((bought.Id, 28_000_00L, 2440_00L, 25_560_00L), (debt.Id, debt.Billed, debt.PaidAmount, debt.Left));
        Assert.Equal(25_560_00, _s.SupplierDebts()[C("Metro").Id]);
        var buy = _s.PurchasesByProduct(day1, day1).ToDictionary(x => x.Name);
        Assert.Equal((120_000L, 7200_00L, 24_000L, 1440_00L, 96_000L, 5760_00L, 60_00L), (buy["Cola"].Bought, buy["Cola"].Cost, buy["Cola"].Returned, buy["Cola"].ReturnedCost, buy["Cola"].NetQty, buy["Cola"].NetCost, buy["Cola"].AverageCost));
        Assert.Equal(28_000_00, buy.Values.Sum(x => x.Cost));
        Assert.Single(_s.Voids(day1, day1)); // the 4 soap that were thrown away

        // ---------------------------------------------------------- day 1: closing the day
        At(21, 0);
        var late = Sale(("Soap", 1_000));
        _s.SaveOrder(late);
        Assert.Throws<ShopException>(() => _s.CloseDay()); // a sale is still on hold
        _s.VoidOrder(late, "Entered by mistake");
        var z = _s.CloseDay();
        Assert.Equal((1L, 7, 3, 3876_73L, 254_40L, 3622_33L), (z.Number, z.Sales, z.Refunds, z.SalesTotal, z.RefundTotal, z.Total));
        Assert.Equal((61_60L, 301_29L, 500_00L, 1300_00L, 120_00L, 542_33L), (z.Discount, z.Tax, z.CashIn, z.CashOut, z.CreditCollected, z.CashInDrawer));
        Assert.Equal((1376_73L, 154_40L, 120_00L, true), (z.CashSales, z.CashRefunds, z.CashCollected, z.ShowsCash));
        Assert.Equal(D(("Cash", 1222_33), ("Card", 2180_00), ("Credit", 220_00)), Map(z.Tenders));
        Assert.Equal(z.Total, z.Tenders.Sum(t => t.Amount));
        Assert.Equal(D(("Manager", 3384_40), ("Cashier", 237_93)), Map(z.Users));
        Assert.Equal(2, _s.Voids(day1, day1).Count);
        Assert.Throws<ShopException>(() => _s.CloseDay()); // nothing left to close
        _s.SaveUser(cashier, "4321");

        // ------------------------------------------------------------------------ day 2
        _now = day2.AddHours(9);
        Reopen();
        (cash, card, credit) = (T("CASH"), T("CARD"), T("CREDIT"));
        var kept = Assert.Single(_s.ZReports());
        Assert.Equal((z.Number, z.Total, z.Tax, z.CashInDrawer, z.Tenders.Count), (kept.Number, kept.Total, kept.Tax, kept.CashInDrawer, kept.Tenders.Count));
        var open = _s.PreviewDay();
        Assert.Equal((2L, 0, 0, 0L, 0L), (open.Number, open.Sales, open.Refunds, open.Total, open.CashInDrawer));
        Assert.Empty(_s.CashNow());
        cashier = _s.Users().First(u => !u.IsManager);
        Assert.Throws<ShopException>(() => _s.SignIn(cashier, "0000"));
        _s.SignIn(cashier, "4321");
        _s.SignIn(_s.Users().First(u => u.IsManager), "");
        Assert.Equal((88_000L, 66_000L, 47_000L, 38_000L), Shelf);

        // 50 tea at the new price of 36, paid in cash that is not the drawer's.
        var more = _s.SaveStock(StockKind.Purchase, [new() { Product = P("Tea"), Qty = 50_000, Cost = 36_00 }], C("Metro"), settle: new(false));
        Assert.Equal((1800_00L, 0L, 36_00L), (more.Billed, more.Left, P("Tea").Cost));

        // S8: 10 tea, 500 cash.
        At(9, 30);
        o = Sale(("Tea", 10_000));
        var s8 = _s.Checkout(o, [new(cash, o.Totals.Total)]);
        Assert.Equal((500_00L, "2212260001"), (s8.Total, s8.Number));

        // S9: Ahmed takes what was quoted, by card: 5 soap 580, tax 80.
        At(10, 0);
        o = _s.OrderFromQuote(quote.Id);
        var s9 = _s.Checkout(o, [new(card, o.Totals.Total)]);
        Assert.Equal((580_00L, 80_00L, "Ahmed"), (s9.Total, s9.Tax, s9.CustomerName));
        Assert.Equal(QuoteState.Sold, _s.QuoteById(quote.Id)!.StateOn(_now));
        Assert.Throws<ShopException>(() => _s.OrderFromQuote(quote.Id));

        // R4: yesterday's carton of cola comes back, to the card. 24 bottles are on the shelf again.
        At(10, 30);
        var cartonLine = _s.Lines(s2.Id).Single(l => l.Contains == 24_000);
        var r4 = _s.Refund(s2.Id, card, "Customer changed mind", new Dictionary<long, long> { [cartonLine.Id] = 1_000 });
        Assert.Equal((1840_00L, 253_79L, "RF-2212260001"), (r4.Total, r4.Tax, r4.Number));
        Assert.Throws<ShopException>(() => _s.Refund(s2.Id, card, "Again", new Dictionary<long, long> { [cartonLine.Id] = 1_000 }));

        // Ahmed pays the last 100 by card.
        _s.CollectCredit(s4.Id, card, 100_00);
        Assert.Empty(_s.Unpaid());
        Assert.Equal(0, _s.Owed(C("Ahmed").Id));

        // Tea 88 + 50 − 10 = 128 · Cola 66 + 24 = 90 · Rice 47 · Soap 38 − 5 = 33
        Assert.Equal((128_000L, 90_000L, 47_000L, 33_000L), Shelf);
        var then = _s.Stock(day1).ToDictionary(r => r.Product.Name, r => r.Qty); // what was there when yesterday ended
        Assert.Equal((88_000L, 66_000L, 47_000L, 38_000L), (then["Tea"], then["Cola"], then["Rice"], then["Soap"]));
        rows = _s.Stock().ToDictionary(r => r.Product.Name);
        Assert.Equal((4608_00L, 5400_00L, 14_100_00L, 2310_00L), (rows["Tea"].CostTotal, rows["Cola"].CostTotal, rows["Rice"].CostTotal, rows["Soap"].CostTotal));
        flow = _s.StockInOut(day2, day2).ToDictionary(f => f.Name);
        Assert.Equal(new StockFlow("1", "Tea", "Piece", 88_000, 50_000, 10_000, 0, 0, 0, 128_000), flow["Tea"]);
        Assert.Equal(new StockFlow("2", "Cola", "Bottle", 66_000, 0, 0, 24_000, 0, 0, 90_000), flow["Cola"]);
        Assert.Equal(new StockFlow("4", "Soap", "Piece", 38_000, 0, 5_000, 0, 0, 0, 33_000), flow["Soap"]);
        Assert.False(flow.ContainsKey("Rice")); // it did not move today
        history = _s.StockHistory(P("Tea").Id, day1, day2);
        Assert.Equal((11, 128_000L, 100_000L), (history.Count, history[0].InStock, history[^1].InStock));

        // The shop does not sell what it does not have, when the owner says so: 90 cola are there.
        _s.Set("stock.prevent", true);
        cola = P("Cola");
        var many = Sale(("Cola", 18_000));
        many.Add(cola, 3_000, false, _now, cola.Packs[0]); // 3 cartons + 18 = 90
        _s.CheckStock(many.Items);
        many.Add(cola, 1_000, false, _now); // one more bottle
        Assert.Contains("90 of Cola", Assert.Throws<ShopException>(() => _s.CheckStock(many.Items)).Message);
        Assert.Contains("of Cola", Assert.Throws<ShopException>(() => _s.CheckStock(Sale(("Tea and cola", 91_000)).Items)).Message); // a deal needs what is in it
        _s.CheckStock(Sale(("Delivery", 500_000)).Items); // a service is never short
        Assert.Throws<ShopException>(() => _s.Checkout(Sale(("Soap", 34_000)), [new(cash, 34 * 116_00)]));
        Assert.Equal(33_000, StockOf("Soap"));
        _s.Set("stock.prevent", false);

        // Day 2 alone: sales 500 + 580, back 1,840.
        var z2 = _s.PreviewDay();
        Assert.Equal((2, 1, 1080_00L, 1840_00L, -760_00L, -173_79L, 500_00L, 100_00L), (z2.Sales, z2.Refunds, z2.SalesTotal, z2.RefundTotal, z2.Total, z2.Tax, z2.CashInDrawer, z2.CreditCollected));
        Assert.Equal(D(("Cash", 500_00), ("Card", -1260_00)), Map(z2.Tenders));
        profit = _s.ProfitTotal(day2, day2);
        Assert.Equal((-586_21L, -730_00L), (profit.Sales, profit.Cost)); // 500 + 500 − 1,586.21 · 360 + 350 − 1,440 (the cost of the day it was sold)
        z2 = _s.CloseDay();
        Assert.Equal(2, z2.Number);

        // Both days together.
        sum = _s.Summary(day1, day2);
        Assert.Equal((9, 4956_73L, 2094_40L, 2862_33L, 127_50L, 61_60L, 220_00L), (sum.Bills, sum.Sales, sum.RefundTotal, sum.Net, sum.Tax, sum.Discount, sum.CreditCollected));
        Assert.Equal((1876_73L, 154_40L, 120_00L, 500_00L, 1300_00L), (sum.CashSales, sum.CashRefunds, sum.CashCollected, sum.CashIn, sum.CashOut));
        var periods = _s.PeriodRows(PeriodKind.Day, day1, day2);
        Assert.Equal(new[] { (day2, 2, 1080_00L, 1840_00L, 143_79L), (day1, 7, 3876_73L, 254_40L, 626_04L) }, periods.Select(p => (p.Period.From, p.Bills, p.Sales, p.Returned, p.Earned)).ToArray());
        Assert.Equal((2862_33L, 9), _s.SalesBetween(day1, day2.AddDays(1)));
        var ahmed = _s.CustomerItems(C("Ahmed").Id);
        Assert.Equal(1000_00, ahmed.Sum(i => i.Total)); // 520 − 100 + 580

        // ------------------------------------------------------- the file, without the program
        var copy = Path.Combine(_dir, "copy.db");
        _s.Backup(copy);
        Assert.Equal(new BackupInfo("Corner shop", 6, 9, r4.CreatedAt), Shop.ReadBackup(copy));
        _s.Dispose();
        foreach (var file in new[] { Data, copy })
        {
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Pooling = false }.ToString());
            db.Open();
            object? One(string sql) { using var q = db.CreateCommand(); q.CommandText = sql; return q.ExecuteScalar(); }
            long Count(string sql) => Convert.ToInt64(One("SELECT COUNT(*) FROM " + sql));
            Assert.Equal("ok", One("PRAGMA integrity_check"));
            Assert.Equal(0, Count("pragma_foreign_key_check"));
            Assert.Equal((13L, 18L, 0L), (Count("document"), Count("document_item"), Count("pos_order")));
            // Every bill: its lines add up to it, and so does how it was paid.
            Assert.Equal(0, Count("document d WHERE total <> (SELECT SUM(total) FROM document_item i WHERE i.document_id = d.id)"));
            Assert.Equal(0, Count("document d WHERE tax <> (SELECT SUM(tax) FROM document_item i WHERE i.document_id = d.id)"));
            Assert.Equal(0, Count("document WHERE subtotal + tax <> total OR before_discount - discount <> total"));
            Assert.Equal(0, Count("document d WHERE total <> (SELECT SUM(amount) FROM payment p WHERE p.document_id = d.id AND (p.collected = 0 OR d.is_refund = 1))"));
            Assert.Equal(0, Count("document d WHERE is_refund = 0 AND total < (SELECT SUM(amount) FROM payment p WHERE p.document_id = d.id AND p.is_paid = 1)")); // nobody paid more than the bill
            Assert.Equal(0, Count($"document_item i JOIN document d ON d.id = i.document_id WHERE d.id <> {s5.Id} AND CAST(ROUND(i.price * i.qty / 1000.0) AS INTEGER) - i.discount <> i.total"));
            Assert.Equal(0, Count("document WHERE z_id IS NULL") + Count("payment WHERE z_id IS NULL") + Count("cash_entry WHERE z_id IS NULL"));
            // Every stock paper: its lines add up to it.
            Assert.Equal(0, Count("stock_doc d WHERE total <> (SELECT SUM(total) FROM stock_doc_item i WHERE i.doc_id = d.id)"));
            // The delivery and the deal are in the list of moves too, but they are not things on a shelf.
            Assert.Equal(128_000 + 90_000 + 47_000 + 33_000, Convert.ToInt64(One("SELECT SUM(m.change) FROM stock_move m JOIN product p ON p.id = m.product_id WHERE p.is_service = 0")));
            Assert.Equal(25_560_00, Convert.ToInt64(One("SELECT SUM(billed) - (SELECT SUM(amount) FROM supplier_payment) FROM stock_doc")));
        }
    }
}
