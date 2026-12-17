using CornerTill.Core;

namespace CornerTill.Tests;

/// <summary>Offers, price lists, deals, points, age, merging, and what happens at the counter.</summary>
public partial class ShopTests
{
    Customer C(string name, Action<Customer>? more = null)
    {
        var c = new Customer { Name = name };
        more?.Invoke(c);
        _s.SaveCustomer(c);
        return _s.Customers().First(x => x.Name == name);
    }

    void In(Product p, int qty, int cost) => _s.SaveStock(StockKind.Purchase, [new() { Product = p, Qty = qty * 1000L, Cost = cost * 100L }]);

    long Due(Order o) { _s.Prepare(o); return o.Totals.Total; }

    // ------------------------------------------------------------------ offers

    [Fact]
    public void Percent_offer_lowers_the_bill_and_is_kept_on_it()
    {
        var p = P("Cola", 100);
        _s.SaveOffer(new() { Name = "Cola week", Kind = OfferKind.Percent, Value = 1000, ProductId = p.Id });
        var o = With((p, 3), (P("Bread", 50), 1));
        Assert.Equal(32_000, Due(o));
        var d = Pay(o, _cash);
        var line = _s.Lines(d.Id).First(l => l.Name == "Cola");
        Assert.Equal(("Cola week", 3_000L, 27_000L), (line.Offer, line.Discount, line.Total));
        Assert.Equal([("Cola week", 3_000L)], _s.ByOffer(_now, _now).Select(x => (x.Name, x.Amount)));
        _s.Refund(d.Id, _cash, "Wrong", new Dictionary<long, long> { [line.Id] = 1000 });
        Assert.Equal(9_000, _s.Documents(_now, _now).First(x => x.IsRefund).Total);
    }

    [Fact]
    public void Buy_two_get_one_free_frees_the_cheapest()
    {
        var (a, b) = (P("Big juice", 200), P("Small juice", 100));
        var g = new ProductGroup { Name = "Juice" };
        g.Id = _s.SaveGroup(g);
        foreach (var p in new[] { a, b }) { p.GroupId = g.Id; _s.SaveProduct(p); }
        _s.SaveOffer(new() { Name = "2 + 1", Kind = OfferKind.BuyGetFree, Buy = 2, Free = 1, GroupId = g.Id });
        Assert.Equal(40_000, Due(With((a, 2), (b, 1))));
        Assert.Equal(20_000, Due(With((a, 1))));
        Assert.Equal(40_000, Due(With((a, 2))));
        Assert.Equal(80_000, Due(With((a, 4), (b, 2)))); // two sets, both small ones free
    }

    [Fact]
    public void Three_for_a_price_is_shared_over_the_pieces()
    {
        var p = P("Noodles", 70);
        _s.SaveOffer(new() { Name = "3 for 200", Kind = OfferKind.SetForPrice, Buy = 3, Value = 20_000, ProductId = p.Id });
        Assert.Equal(14_000, Due(With((p, 2))));
        Assert.Equal(20_000, Due(With((p, 3))));
        Assert.Equal(27_000, Due(With((p, 4))));
        Assert.Equal(40_000, Due(With((p, 6))));
    }

    [Fact]
    public void Offers_do_not_add_up_and_a_discount_by_hand_goes_first()
    {
        var p = P("Cola", 100);
        _s.SaveOffer(new() { Name = "Ten", Kind = OfferKind.Percent, Value = 1000 });
        _s.SaveOffer(new() { Name = "Twenty off", Kind = OfferKind.AmountOff, Value = 2_000, ProductId = p.Id });
        var o = With((p, 1));
        Assert.Equal((8_000, "Twenty off"), (Due(o), o.Items[0].OfferName));
        o.Items[0].Discount = new(DiscountKind.Fixed, 500);
        Assert.Equal(9_500, Due(o));
    }

    [Fact]
    public void Offer_runs_only_on_its_days_and_hours()
    {
        var o = new Offer { From = new(2026, 12, 14), To = new(2026, 12, 20), Days = 1 << 1, Start = 17 * 60, End = 20 * 60 }; // Tuesday 5 to 8
        Assert.True(o.Runs(new(2026, 12, 15, 17, 0, 0)));
        Assert.False(o.Runs(new(2026, 12, 15, 20, 0, 0)));
        Assert.False(o.Runs(new(2026, 12, 16, 18, 0, 0)));
        Assert.False(o.Runs(new(2026, 12, 22, 18, 0, 0)));
        var night = new Offer { Days = 1 << 1, Start = 22 * 60, End = 2 * 60 };
        Assert.True(night.Runs(new(2026, 12, 15, 23, 0, 0)));
        Assert.True(night.Runs(new(2026, 12, 16, 1, 0, 0)));
        Assert.False(night.Runs(new(2026, 12, 15, 1, 0, 0)));
        Assert.Throws<ShopException>(() => _s.SaveOffer(new() { Name = "None", Value = 1000, Days = 0 }));
    }

    // ------------------------------------------------------------- price lists

    [Fact]
    public void Price_list_is_for_its_customers_only()
    {
        var (a, b) = (P("Oil", 500), P("Sugar", 200));
        _s.SavePriceList(new() { Name = "Shopkeepers", Percent = 500, Prices = { [a.Id] = 45_000 } });
        var c = C("Bilal", x => x.PriceListId = _s.PriceLists()[0].Id);
        var o = With((a, 1), (b, 1));
        Assert.Equal(70_000, Due(o));
        o.Customer = c;
        Assert.Equal(64_000, Due(o));
        _s.SaveOrder(o);
        Assert.Equal(64_000, _s.LoadOrder(o.Id).Totals.Total);
        o.Customer = null;
        Assert.Equal(70_000, Due(o));
    }

    // ------------------------------------------------------------------- deals

    [Fact]
    public void A_deal_takes_its_products_off_the_shelf_and_a_return_puts_them_back()
    {
        var (bun, cola) = (P("Bun", 40), P("Cola", 100));
        In(bun, 10, 20);
        In(cola, 10, 60);
        var deal = P("Lunch deal", 150);
        deal.Parts = [new() { ProductId = bun.Id, Qty = 2000 }, new() { ProductId = cola.Id, Qty = 1000 }];
        _s.SaveProduct(deal);
        deal = _s.Products().First(p => p.Id == deal.Id);
        Assert.Equal((true, true, 10_000L), (deal.IsDeal, deal.IsService, deal.Cost));
        var d = Pay(With((deal, 3)), _cash);
        Assert.Equal((4_000, 7_000), (_s.StockOf(bun.Id), _s.StockOf(cola.Id)));
        // Changing the deal later does not change what came out that day.
        deal.Parts = [new() { ProductId = cola.Id, Qty = 1000 }];
        _s.SaveProduct(deal);
        var one = new Dictionary<long, long> { [_s.Lines(d.Id)[0].Id] = 1000 };
        _s.Refund(d.Id, _cash, "Changed their mind", one);
        Assert.Equal((6_000, 8_000), (_s.StockOf(bun.Id), _s.StockOf(cola.Id)));
        // What comes back spoiled does not go on the shelf again, and is written as lost product by product.
        var bad = _s.Refund(d.Id, _cash, "Expired", one);
        Assert.Equal((6_000, 8_000), (_s.StockOf(bun.Id), _s.StockOf(cola.Id)));
        Assert.Equal([("Bun", 2_000L), ("Cola", 1_000L)], _s.StockLines(_s.LossOfRefund(bad.Id)!.Id).Select(x => (x.Name, x.Qty)).Order());
        Assert.Throws<ShopException>(() => _s.DeleteProduct(cola));
    }

    [Fact]
    public void A_deal_is_not_sold_without_stock_when_that_is_forbidden_and_holds_no_other_deal()
    {
        var bun = P("Bun", 40);
        In(bun, 3, 20);
        var deal = P("Two buns", 70);
        deal.Parts = [new() { ProductId = bun.Id, Qty = 2000 }];
        _s.SaveProduct(deal);
        _s.Set("stock.prevent", "1");
        Assert.Throws<ShopException>(() => Pay(With((deal, 1), (bun, 2)), _cash));
        Pay(With((deal, 1), (bun, 1)), _cash);
        var other = P("Deal of deals", 100);
        other.Parts = [new() { ProductId = deal.Id }];
        Assert.Throws<ShopException>(() => _s.SaveProduct(other));
    }

    // ------------------------------------------------------------------ points

    [Fact]
    public void Points_are_earned_used_and_come_back_with_a_refund()
    {
        _s.Set("points.on", "1");
        var points = _s.PaymentTypes().First(t => t.IsPoints);
        var p = P("Rice", 1000);
        var c = C("Sana");
        var o = With((p, 5));
        o.Customer = c;
        var first = Pay(o, _cash);
        Assert.Equal(50, _s.Points(c.Id)); // a point for every 100 spent, worth 1 rupee
        Assert.Equal((50L, 0L, 50L), _s.PointsOf(first));

        o = With((p, 1));
        o.Customer = c;
        Assert.Throws<ShopException>(() => _s.Checkout(o, [new(points, 6_000), new(_cash, 94_000)]));
        var second = _s.Checkout(o, [new(points, 5_000), new(_cash, 95_000)]);
        Assert.Equal(9, _s.Points(c.Id)); // 50 used, 9 earned on the 950 in cash
        var back = _s.Refund(second.Id, _cash, "Wrong");
        Assert.Equal(95_000, _s.CashGiven(back.Id));
        Assert.Equal(50, _s.Points(c.Id));
        _s.Refund(first.Id, _cash, "Wrong", new Dictionary<long, long> { [_s.Lines(first.Id)[0].Id] = 2000 });
        Assert.Equal(30, _s.Points(c.Id));
        Assert.Equal(30, _s.PointsHistory(c.Id)[0].Left);
    }

    [Fact]
    public void Points_need_the_switch_a_customer_and_a_reason_when_changed_by_hand()
    {
        Assert.DoesNotContain(_s.PaymentTypes(), t => t.IsPoints);
        var c = C("Sana", x => x.Card = "77001");
        Assert.Equal("Sana", _s.CustomerByCard("77001")!.Name);
        Assert.Throws<ShopException>(() => C("Omar", x => x.Card = "77001"));
        Assert.Throws<ShopException>(() => _s.CorrectPoints(c.Id, 10, ""));
        _s.CorrectPoints(c.Id, 10, "Eid present");
        Assert.Equal(1_000, _s.PointsMoney(c.Id));
    }

    // ------------------------------------------------------ cost and merging

    [Fact]
    public void Average_cost_mixes_old_and_new_stock()
    {
        _s.Set("stock.averageCost", "1");
        var p = P("Milk", 200);
        In(p, 10, 100);
        In(p, 30, 120);
        Assert.Equal(11_500, _s.Products().First(x => x.Id == p.Id).Cost);
        _s.Set("stock.averageCost", "0");
        In(p, 1, 130);
        Assert.Equal(13_000, _s.Products().First(x => x.Id == p.Id).Cost);
    }

    [Fact]
    public void Two_entries_of_one_product_are_joined()
    {
        var (a, b) = (P("Pepsi 500", 100), P("Pepsi 500ml", 100));
        a.Barcodes = ["11112222"]; _s.SaveProduct(a);
        b.Barcodes = ["33334444"];
        b.Packs = [new() { UnitId = _s.Units().First(u => u.Name != "Piece" && !u.AllowFraction).Id, Contains = 24_000, Barcode = "55556666" }];
        _s.SaveProduct(b);
        In(a, 5, 60); In(b, 7, 60);
        var old = Pay(With((b, 1)), _cash);
        _s.MergeProducts(a.Id, b.Id);
        Assert.Equal((11_000, 0), (_s.StockOf(a.Id), _s.StockOf(b.Id)));
        foreach (var code in new[] { "11112222", "33334444", "55556666" }) Assert.Equal(a.Id, _s.ProductByBarcode(code)!.Id);
        Assert.DoesNotContain(_s.Products(), p => p.Id == b.Id);
        Assert.Equal("Pepsi 500ml", _s.Lines(old.Id)[0].Name);
        Assert.Throws<ShopException>(() => _s.MergeProducts(a.Id, a.Id));
    }

    // ----------------------------------------------------------- at the counter

    [Fact]
    public void Cash_notes_are_the_ones_a_customer_would_hand_over()
    {
        Assert.Equal([70_000L, 100_000L, 500_000L], CashNotes.For(65_000).Where(x => x != 65_000));
        Assert.Equal([500_000L], CashNotes.For(300_000));
        Assert.Empty(CashNotes.For(0));
    }

    [Fact]
    public void Scale_label_gives_the_product_and_the_weight()
    {
        _s.Set("scale.on", "1");
        var p = P("Apples", 300, weight: true);
        p.Code = "123"; _s.SaveProduct(p);
        var label = Ean13.WithCheck("210012301250");
        var (found, qty) = _s.Weighed(label, _s.Products())!.Value;
        Assert.Equal(("Apples", 1250L), (found.Name, qty));
        Assert.Null(_s.Weighed("8961234567890", _s.Products()));
        Assert.Throws<ShopException>(() => _s.Weighed(Ean13.WithCheck("210099901250"), _s.Products()));
    }

    [Fact]
    public void Cashiers_may_do_what_the_owner_allows()
    {
        _s.Set("cashier.discount", "0");
        Assert.True(_s.May("discount"));
        _s.SignIn(Cashier, "");
        Assert.False(_s.May("discount"));
        Assert.True(_s.May("refund"));
        Assert.Throws<ShopException>(() => _s.ManagerByPin("1234"));
        _s.LogDrawer("Change for a customer");
        Assert.Equal("Change for a customer", _s.DrawerOpenings(_now, _now)[0][2]);
    }

    [Fact]
    public void Tables_have_different_names()
    {
        _s.SaveTable(new() { Name = "Table 1", Area = "Garden" });
        Assert.Throws<ShopException>(() => _s.SaveTable(new() { Name = "TABLE 1" }));
        Assert.Single(_s.Tables(true));
    }

    [Fact]
    public void A_price_typed_by_hand_stays()
    {
        var p = P("Cloth", 100, change: true);
        _s.SaveOffer(new() { Name = "Half", Value = 5000 });
        var o = With((p, 1));
        o.SetPrice(o.Items[0], 9_000);
        Assert.Equal(9_000, Due(o));
        _s.SaveOrder(o);
        Assert.Equal(9_000, _s.LoadOrder(o.Id).Totals.Total);
    }
}
