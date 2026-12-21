using CornerTill.Core;

namespace CornerTill.Tests;

public partial class ShopTests
{
    [Fact]
    public void Tax_by_rate_puts_each_rate_on_its_own_line_and_takes_refunds_off()
    {
        var gst = Tax16();
        var low = new Tax { Name = "Low", Rate = 500 }; _s.SaveTax(low);
        var cola = P("Cola", 116, tax: gst);
        var milk = P("Milk", 105, tax: low.Id);
        var bread = P("Bread", 50);
        var sale = Pay(With((cola, 2), (milk, 1), (bread, 1)), _cash);
        _s.Refund(sale.Id, _cash, "Changed mind", new Dictionary<long, long> { [_s.Lines(sale.Id).First(l => l.Name == "Cola").Id] = 1000 });
        var rows = _s.TaxByRate(_now, _now).ToDictionary(r => r.RateText);
        Assert.Equal((10_000L, 1_600L, 11_600L, 1), (rows["16%"].Net, rows["16%"].Tax, rows["16%"].Total, rows["16%"].Bills));
        Assert.Equal((10_000L, 500L, 10_500L), (rows["5%"].Net, rows["5%"].Tax, rows["5%"].Total));
        Assert.Equal((5_000L, 0L), (rows["No tax"].Net, rows["No tax"].Tax));
        // The same tax as the bills.
        Assert.Equal(_s.Summary(_now, _now).Tax, rows.Values.Sum(r => r.Tax));
        Assert.Empty(_s.TaxByRate(_now.AddDays(1), _now.AddDays(1)));
    }

    [Fact]
    public void A_tax_free_sale_counts_under_no_tax()
    {
        var cola = P("Cola", 116, tax: Tax16());
        var o = With((cola, 1));
        o.TaxFree = true;
        Pay(o, _cash);
        var r = Assert.Single(_s.TaxByRate(_now, _now));
        Assert.Equal(("No tax", 0L), (r.RateText, r.Tax));
    }

    [Fact]
    public void Purchases_by_product_adds_up_packs_and_takes_returns_apart()
    {
        var egg = P("Egg", 30);
        egg.Packs = [new() { UnitId = _s.Units().First(u => u.Name == "Tray").Id, Contains = 12_000, Price = 30000 }]; _s.SaveProduct(egg);
        egg = _s.Products().First(p => p.Name == "Egg");
        var tea = P("Tea", 50);
        var city = Supplier("City Traders");
        var farm = Supplier("Farm");
        _s.SaveStock(StockKind.Purchase, [new() { Product = egg, Pack = egg.Packs[0], Qty = 2_000, Cost = 24_000 }], city);
        _s.SaveStock(StockKind.Purchase, [Got(egg, 6, 25), Got(tea, 10, 30)], farm);
        _s.SaveStock(StockKind.ReturnToSupplier, [Got(egg, 3, 20)], farm);
        var rows = _s.PurchasesByProduct(_now, _now).ToDictionary(r => r.Name);
        var e = rows["Egg"];
        Assert.Equal((30_000L, 63_000L, 3_000L, 6_000L, 2), (e.Bought, e.Cost, e.Returned, e.ReturnedCost, e.Papers));
        Assert.Equal(2_100, e.AverageCost); // Rs 630 for 30 eggs
        Assert.Equal("City Traders, Farm", string.Join(", ", e.Suppliers.Split(", ").Order()));
        Assert.Equal((10_000L, 30_000L, 0L), (rows["Tea"].Bought, rows["Tea"].Cost, rows["Tea"].Returned));
        Assert.Equal("Egg", _s.PurchasesByProduct(_now, _now)[0].Name); // most spent first
        Assert.Empty(_s.PurchasesByProduct(_now.AddDays(1), _now.AddDays(1)));
    }
}

public partial class ShopTests
{
    [Fact]
    public void Customers_come_in_from_a_file_and_the_same_person_is_updated()
    {
        var old = new Customer { Name = "Ali", Phone = "03001234567" }; _s.SaveCustomer(old);
        var rows = Shop.ParseCsv("Name;Phone;Discount %;Type;Card\nAli Raza;3001234567;10%;;\nCity Traders;;;Supplier;\nBilal;03111111111;;Both;C-77\n");
        Assert.Equal((2, 1), _s.ImportCustomers(rows));
        var all = _s.Customers().ToDictionary(c => c.Name);
        Assert.Equal((old.Id, "03001234567", 1000L, true), (all["Ali Raza"].Id, all["Ali Raza"].Phone, all["Ali Raza"].DiscountPercent, all["Ali Raza"].IsCustomer));
        Assert.Equal((false, true), (all["City Traders"].IsCustomer, all["City Traders"].IsSupplier));
        Assert.Equal((true, true, "C-77"), (all["Bilal"].IsCustomer, all["Bilal"].IsSupplier, all["Bilal"].Card));
        // A bad line leaves nothing behind.
        var ex = Assert.Throws<ShopException>(() => _s.ImportCustomers(Shop.ParseCsv("Name,Type\nNew one,Customer\nOther,Friend\n")));
        Assert.Contains("Line 3", ex.Message);
        Assert.DoesNotContain(_s.Customers(), c => c.Name == "New one");
        Assert.Throws<ShopException>(() => _s.ImportCustomers(Shop.ParseCsv("Phone\n0300\n")));
    }
}

public partial class ShopTests
{
    [Fact]
    public void A_product_keeps_one_picture_that_can_be_changed_or_taken_off()
    {
        var p = P("Cola", 100);
        var png = Convert.ToBase64String([0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10, 0, 0]);
        var jpg = Convert.ToBase64String([0xFF, 0xD8, 0xFF, 0xE0, 0, 0]);
        Assert.Null(_s.Picture(p.Id));
        _s.SetPicture(p.Id, png);
        _s.SetPicture(p.Id, jpg);
        Assert.Equal(jpg, _s.Picture(p.Id));
        Assert.Equal([p.Id], _s.WithPictures());
        Assert.Throws<ShopException>(() => _s.SetPicture(p.Id, Convert.ToBase64String("hello"u8.ToArray())));
        Assert.Throws<ShopException>(() => _s.SetPicture(p.Id, "not base64!"));
        Assert.Throws<ShopException>(() => _s.SetPicture(p.Id, new string('A', Shop.PictureLimit + 4)));
        Assert.Throws<ShopException>(() => _s.SetPicture(9999, jpg));
        Assert.Equal(jpg, _s.Picture(p.Id)); // refused ones change nothing
        _s.SetPicture(p.Id, null);
        Assert.Null(_s.Picture(p.Id));
        Assert.Empty(_s.WithPictures());
    }
}

public partial class ShopTests
{
    [Fact]
    public void A_quotation_keeps_its_prices_touches_nothing_and_is_marked_sold_when_paid()
    {
        var cola = P("Cola", 116, tax: Tax16());
        var tea = P("Tea", 50);
        var ali = new Customer { Name = "Ali", Phone = "03001234567" }; _s.SaveCustomer(ali);
        var o = With((cola, 2), (tea, 1));
        o.Customer = ali;
        o.Discount = new(DiscountKind.Percent, 1000);
        var q = _s.SaveQuote(o, _now.AddDays(7), "For the wedding");
        Assert.Equal(("QT-00001", "Ali", "Open"), (q.Number, q.CustomerName, q.StateText(_now)));
        Assert.Equal(o.Totals.Total, q.Total);
        Assert.Equal(q.Total, q.Totals.Total);
        Assert.Equal(0, _s.StockOf(cola.Id)); // no stock, no money
        Assert.Empty(_s.Documents(_now, _now));
        Assert.Equal("QT-00002", _s.SaveQuote(With((tea, 1))).Number);
        Assert.Equal(2, _s.Quotes(_now, _now).Count);
        Assert.Single(_s.Quotes(_now, _now, "wedding"));
        Assert.Equal(QuoteState.Expired, q.StateOn(_now.AddDays(8)));

        // The price goes up; the quotation keeps the old one.
        cola = _s.Products().First(p => p.Name == "Cola"); cola.Price = 20000; _s.SaveProduct(cola);
        var sale = _s.OrderFromQuote(q.Id);
        Assert.Equal((q.Total, "Ali"), (sale.Totals.Total, sale.Customer!.Name));
        var bill = Pay(sale, _cash);
        Assert.Equal(q.Total, bill.Total);
        var sold = _s.QuoteById(q.Id)!;
        Assert.Equal($"Sold, bill {bill.Number}", sold.StateText(_now));
        Assert.Throws<ShopException>(() => _s.OrderFromQuote(q.Id));
        Assert.Throws<ShopException>(() => _s.CancelQuote(q.Id));
    }

    [Fact]
    public void A_cancelled_or_empty_quotation_cannot_go_to_the_till()
    {
        Assert.Throws<ShopException>(() => _s.SaveQuote(_s.NewOrder()));
        var tea = P("Tea", 50);
        Assert.Throws<ShopException>(() => _s.SaveQuote(With((tea, 1)), _now.AddDays(-1)));
        var q = _s.SaveQuote(With((tea, 3)));
        _s.CancelQuote(q.Id);
        Assert.Equal("Cancelled", _s.QuoteById(q.Id)!.StateText(_now));
        Assert.Throws<ShopException>(() => _s.OrderFromQuote(q.Id));
    }
}
