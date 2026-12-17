using CornerTill.Core;

namespace CornerTill.Tests;

public partial class ShopTests
{
    Customer Supplier(string name) { var c = new Customer { Name = name, IsCustomer = false, IsSupplier = true }; _s.SaveCustomer(c); return c; }
    static StockLine Got(Product p, int n, int rs = 10, DateTime? good = null) => new() { Product = p, Qty = n * 1000L, Cost = rs * 100L, Expires = good };
    long CashLeft => _s.CashNow().Sum(m => m.Amount);

    [Fact]
    public void Profit_is_the_price_without_tax_less_the_cost_of_the_day_it_was_sold()
    {
        var cola = P("Cola", 116, tax: Tax16());
        cola.Cost = 6000; _s.SaveProduct(cola);
        var tea = P("Tea", 50);
        var sale = Pay(With((cola, 3), (tea, 1)), _cash);
        // The cost goes up later: what was sold, and what comes back from it, keeps the old one.
        cola = _s.Products().First(p => p.Name == "Cola"); cola.Cost = 9000; _s.SaveProduct(cola);
        _s.Refund(sale.Id, _cash, "Changed mind", new Dictionary<long, long> { [_s.Lines(sale.Id)[0].Id] = 1000 });
        var by = _s.ProfitByProduct(_now, _now);
        var c = by.Single(x => x.Name == "Cola");
        Assert.Equal((2000L, 20000L, 12000L, 8000L, "40.0%", 0), (c.Qty, c.Sales, c.Cost, c.Earned, c.Margin, c.NoCost));
        Assert.Equal((5000L, 0L, 1), (by.Single(x => x.Name == "Tea").Sales, by.Single(x => x.Name == "Tea").Cost, by.Single(x => x.Name == "Tea").NoCost));
        Assert.Equal(13000, _s.ProfitTotal(_now, _now).Earned);
        Assert.Equal(13000, _s.ProfitByDay(_now, _now).Single().Earned);
        // The same money as the bills, less their tax.
        Assert.Equal(_s.Documents(_now, _now).Sum(d => (d.IsRefund ? -1 : 1) * (d.Total - d.Tax)), _s.ProfitTotal(_now, _now).Sales);
        Assert.Equal(0, _s.ProfitTotal(_now.AddDays(1), _now.AddDays(1)).Earned);
    }

    [Fact]
    public void Profit_of_packs_deals_and_discounts()
    {
        var egg = P("Egg", 30); egg.Cost = 2000; egg.Packs = [new() { UnitId = _s.Units().First(u => u.Name == "Tray").Id, Contains = 12_000, Price = 30000 }]; _s.SaveProduct(egg);
        var bread = P("Bread", 100); bread.Cost = 7000; _s.SaveProduct(bread);
        _s.SaveProduct(new() { Name = "Breakfast", Price = 15000, UnitId = egg.UnitId, Parts = [new() { ProductId = egg.Id, Qty = 2000 }, new() { ProductId = bread.Id, Qty = 1000 }] });
        var deal = _s.Products().First(p => p.Name == "Breakfast");
        egg = _s.Products().First(p => p.Name == "Egg");
        var o = _s.NewOrder();
        o.Add(egg, 2000, false, _now, egg.Packs[0]);
        o.Add(deal, 1000, false, _now);
        o.Discount = new(DiscountKind.Percent, 1000);
        Pay(o, _cash);
        var by = _s.ProfitByProduct(_now, _now).ToDictionary(x => x.Name);
        Assert.Equal((24_000L, 54000L, 48000L), (by["Egg"].Qty, by["Egg"].Sales, by["Egg"].Cost));
        Assert.Equal((13500L, 11000L), (by["Breakfast"].Sales, by["Breakfast"].Cost));
    }

    [Fact]
    public void A_purchase_is_owed_until_it_is_paid_and_cash_comes_out_of_the_register()
    {
        var p = P("Cola", 100);
        var city = Supplier("City Traders");
        _s.AddCash(true, 100_000, "Change");
        Assert.Throws<ShopException>(() => _s.SaveStock(StockKind.Purchase, [Got(p, 10)], settle: new(true)));
        Assert.Throws<ShopException>(() => _s.SaveStock(StockKind.Purchase, [Got(p, 10)], city, settle: new(true, Due: _now.AddDays(-1))));
        Assert.Equal(0, _s.StockOf(p.Id)); // refused papers leave nothing behind
        var d = _s.SaveStock(StockKind.Purchase, [Got(p, 10)], city, settle: new(true, Due: _now.AddDays(5)));
        Assert.Equal((10_000L, "Not paid", _now.Date.AddDays(5)), (d.Left, d.PaidText, d.Due!.Value));
        Assert.Equal(10_000, _s.SupplierDebts()[city.Id]);
        Assert.Equal(100_000, CashLeft);
        _s.PaySupplier(d.Id, _cash, 4_000);
        Assert.Equal((6_000L, "Part paid"), (_s.StockDocument(d.Id)!.Left, _s.StockDocument(d.Id)!.PaidText));
        Assert.Equal(96_000, CashLeft);
        Assert.Throws<ShopException>(() => _s.PaySupplier(d.Id, _cash, 6_001));
        Assert.Throws<ShopException>(() => _s.PaySupplier(d.Id, _credit, 100));
        _now = _now.AddDays(6);
        Assert.True(_s.UnpaidToSuppliers().Single().Overdue(_now));
        _s.PaySupplier(d.Id, _card, 6_000);
        Assert.Equal(96_000, CashLeft);
        Assert.Empty(_s.UnpaidToSuppliers());
        Assert.Throws<ShopException>(() => _s.PaySupplier(d.Id, _cash, 1));
    }

    [Fact]
    public void A_wrong_supplier_payment_is_taken_back_once_and_paid_now_is_never_owed()
    {
        var p = P("Cola", 100);
        _s.AddCash(true, 100_000, "Change");
        var d = _s.SaveStock(StockKind.Purchase, [Got(p, 10)], settle: new(false, _cash));
        Assert.Equal((0L, "Paid"), (d.Left, d.PaidText));
        Assert.Equal(90_000, CashLeft);
        _s.UndoSupplierPayment(d.Id);
        Assert.Equal((10_000L, 100_000L), (_s.StockDocument(d.Id)!.Left, CashLeft));
        Assert.Throws<ShopException>(() => _s.UndoSupplierPayment(d.Id));
        _s.PaySupplier(d.Id, null, 10_000); // from the owner's pocket
        Assert.Equal(100_000, CashLeft);
        Assert.Equal(3, _s.SupplierPayments(d.Id).Count);
        // A paper saved without asking owes nothing.
        Assert.Equal("", _s.SaveStock(StockKind.Purchase, [Got(p, 1)]).PaidText);
        Assert.Empty(_s.UnpaidToSuppliers());
    }

    [Fact]
    public void Goods_sent_back_come_off_what_is_owed_the_first_to_pay_first()
    {
        var p = P("Cola", 100);
        var city = Supplier("City Traders");
        var a = _s.SaveStock(StockKind.Purchase, [Got(p, 5)], city, settle: new(true));
        var b = _s.SaveStock(StockKind.Purchase, [Got(p, 5)], city, settle: new(true, Due: _now));
        _s.SaveStock(StockKind.ReturnToSupplier, [Got(p, 6)], city, settle: new(true));
        Assert.Equal(0, _s.StockDocument(b.Id)!.Left);
        Assert.Equal(4_000, _s.StockDocument(a.Id)!.Left);
        Assert.Equal(4_000, _s.SupplierDebts()[city.Id]);
        Assert.Equal(0, CashLeft);
        Assert.Throws<ShopException>(() => _s.UndoSupplierPayment(b.Id)); // no money moved
        // More goes back than is owed: they owe the shop, and the next purchase uses it up.
        var back = _s.SaveStock(StockKind.ReturnToSupplier, [Got(p, 4, 20)], city, settle: new(true));
        Assert.Equal(-4_000, _s.SupplierDebts()[city.Id]);
        var c = _s.SaveStock(StockKind.Purchase, [Got(p, 10)], city, settle: new(true));
        Assert.Equal((6_000L, "Settled"), (_s.StockDocument(c.Id)!.Left, _s.StockDocument(back.Id)!.PaidText));
        // Money given back in cash goes into the register.
        _s.SaveStock(StockKind.ReturnToSupplier, [Got(p, 1)], city, settle: new(false, _cash));
        Assert.Equal(1_000, CashLeft);
        Assert.Equal(6_000, _s.SupplierDebts()[city.Id]);
    }

    [Fact]
    public void Expiry_follows_what_is_left_on_the_shelf()
    {
        var p = P("Milk", 100);
        var soon = _now.Date.AddDays(3);
        _s.SaveStock(StockKind.Purchase, [Got(p, 10, good: soon)]);
        _now = _now.AddDays(1);
        _s.SaveStock(StockKind.Purchase, [Got(p, 10, good: soon.AddDays(20))]);
        Assert.Equal([10_000L, 10_000L], _s.ExpiryDates().Select(l => l.Qty));
        Pay(With((p, 4)), _cash);
        Assert.Equal((6_000L, 2), (_s.ExpiryDates()[0].Qty, _s.ExpiryDates()[0].Days));
        _now = _now.AddDays(3);
        Assert.True(_s.ExpiryDates()[0].Expired);
        _s.SaveStock(StockKind.LossAndDamage, [Got(p, 6)], loss: "Expired");
        Assert.Equal([10_000L], _s.ExpiryDates().Select(l => l.Qty));
        // Goods without a date take their place in the row; a count with a date stands for everything on the shelf.
        _now = _now.AddDays(1);
        _s.SaveStock(StockKind.Purchase, [Got(p, 5)]);
        Pay(With((p, 8)), _cash);
        Assert.Equal([2_000L], _s.ExpiryDates().Select(l => l.Qty));
        _now = _now.AddDays(1);
        _s.SaveStock(StockKind.InventoryCount, [Got(p, 7, good: soon.AddDays(60))]);
        Assert.Equal((7_000L, soon.AddDays(60)), (_s.ExpiryDates().Single().Qty, _s.ExpiryDates().Single().Expires));
        Assert.Throws<ShopException>(() => _s.SaveStock(StockKind.ReturnToSupplier, [Got(p, 1, good: soon)]));
    }

    [Theory]
    [InlineData("31-12-2026", "2026-12-31")] [InlineData("3/2/27", "2027-02-03")] [InlineData("311226", "2026-12-31")] [InlineData("31122026", "2026-12-31")]
    [InlineData("02-2027", "2027-02-28")] [InlineData("2.27", "2027-02-28")] [InlineData("2027-02-28", "")] [InlineData("31-02-2027", "")] [InlineData("milk", "")]
    public void Typed_dates(string text, string day)
    {
        Assert.Equal(day != "", TypedDate.TryParse(text, out var d));
        if (day != "") Assert.Equal(day, d.ToString("yyyy-MM-dd"));
    }

    [Fact]
    public void Reorder_says_how_many_and_from_whom()
    {
        var (a, b, c) = (P("Cola", 100), P("Chips", 50), P("Soap", 80));
        var (city, metro) = (Supplier("City Traders"), Supplier("Metro"));
        a.LowStock = 5000; a.OrderQty = 48_000; a.SupplierId = metro.Id; _s.SaveProduct(a);
        b.LowStock = 5000; _s.SaveProduct(b);
        _s.SaveStock(StockKind.Purchase, [Got(a, 10), Got(b, 12), Got(c, 10)], city);
        Assert.Empty(_s.Reorder());
        Pay(With((a, 6), (b, 8), (c, 9)), _cash);
        var list = _s.Reorder();
        Assert.Equal([("Chips", 12_000L, "City Traders", 4_000L, 8_000L), ("Cola", 48_000L, "Metro", 4_000L, 6_000L)], list.Select(x => (x.Product.Name, x.Order, x.Supplier, x.InStock, x.Sold30)));
        Assert.Equal((48_000L, metro.Id), (_s.Products().First(p => p.Name == "Cola").OrderQty, _s.Products().First(p => p.Name == "Cola").SupplierId));
    }

    [Fact]
    public void A_backup_comes_back_and_the_data_of_now_is_kept_beside_it()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"till-{Guid.NewGuid():N}");
        var (f, copy, bad) = (Path.Combine(dir, "shop.db"), Path.Combine(dir, "usb", "copy.db"), Path.Combine(dir, "bad.db"));
        Directory.CreateDirectory(Path.Combine(dir, "usb"));
        var s = new Shop(f, () => _now);
        s.Set("shop.name", "Main shop"); s.AddSampleProducts(); s.Backup(copy);
        File.SetAttributes(copy, FileAttributes.ReadOnly);
        s.Set("shop.name", "Later"); s.SaveProduct(new() { Name = "New thing", Price = 100 });
        File.WriteAllText(bad, "not a backup at all, only some words");
        Assert.Throws<ShopException>(() => s.Restore(f, bad));
        Assert.Throws<ShopException>(() => s.Restore(f, f));
        Assert.Equal("Later", s.Setting("shop.name")); // still open and unchanged
        Assert.Equal(("Main shop", 23, 0), (Shop.ReadBackup(copy).ShopName, Shop.ReadBackup(copy).Products, Shop.ReadBackup(copy).Bills));
        var (back, saved, problem) = s.Restore(f, copy);
        Assert.Null(problem);
        Assert.Equal(("Main shop", 23), (back.Setting("shop.name"), back.Products().Count));
        back.SaveProduct(new() { Name = "After", Price = 100 }); // it can be written
        Assert.Equal(("Later", 24), (Shop.ReadBackup(saved).ShopName, Shop.ReadBackup(saved).Products));
        Assert.False(File.Exists(f + ".old") || File.Exists(f + ".new"));
        // Another program holds the file: the old data stays, and the shop goes on.
        _now = _now.AddMinutes(1);
        using (new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            var (same, _, why) = back.Restore(f, copy);
            Assert.NotNull(why);
            Assert.Equal(24, same.Products().Count);
            back = same;
        }
        back.Dispose();
        File.SetAttributes(copy, FileAttributes.Normal);
        Directory.Delete(dir, true);
    }
}
