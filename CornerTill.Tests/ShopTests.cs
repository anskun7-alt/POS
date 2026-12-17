using CornerTill.Core;

namespace CornerTill.Tests;

public partial class ShopTests : IDisposable
{
    DateTime _now = new(2026, 12, 15, 12, 0, 0);
    readonly Shop _s;
    readonly PaymentType _cash, _card, _credit;

    public ShopTests()
    {
        _s = new Shop(":memory:", () => _now);
        _s.SignIn(Owner, "");
        var types = _s.PaymentTypes();
        (_cash, _card, _credit) = (types[0], types[1], types[3]);
    }

    public void Dispose() => _s.Dispose();

    User Owner => _s.Users().First(u => u.IsManager);
    User Cashier => _s.Users().First(u => !u.IsManager);

    Product P(string name, int rs, bool weight = false, long? tax = null, bool included = true, bool change = false)
    {
        _s.SaveProduct(new()
        {
            Name = name, Price = rs * 100L, TaxIds = tax is { } t ? [t] : [], TaxIncluded = included, PriceChangeAllowed = change,
            UnitId = _s.Units().First(u => u.Name == (weight ? "Kg" : "Piece")).Id,
        });
        return _s.Products().First(p => p.Name == name);
    }

    long Tax16() { var t = new Tax { Name = "GST", Rate = 1600 }; _s.SaveTax(t); return t.Id; }

    Order With(params (Product P, long Qty)[] items)
    {
        var o = _s.NewOrder();
        foreach (var (p, q) in items) o.Add(p, q * 1000, false, _now);
        return o;
    }

    SaleDocument Pay(Order o, PaymentType t, long tendered = 0) => _s.Checkout(o, [new(t, o.Totals.Total)], tendered);

    [Fact]
    public void Dine_in_is_off_and_the_choice_shows_only_when_both_are_on()
    {
        Assert.True(_s.Service.TakeawayOn);
        Assert.False(_s.Service.DineInOn);
        Assert.False(_s.Service.ShowChoice);
        _s.SetService(ServiceType.DineIn, true);
        Assert.True(_s.Service.ShowChoice);
        _s.SetService(ServiceType.Takeaway, false);
        Assert.False(_s.Service.ShowChoice);
        Assert.Equal(ServiceType.DineIn, _s.NewOrder().Service);
        Assert.Throws<ShopException>(() => _s.SetService(ServiceType.DineIn, false));
    }

    [Fact]
    public void Sale_with_change_gets_a_number_and_lines()
    {
        var d = Pay(With((P("Zinger", 450), 1), (P("Fries", 180), 2)), _cash, 100_000);
        Assert.Equal($"{_now:ddMMyy}0001", d.Number);
        Assert.Equal("1", d.OrderNumber);
        Assert.Equal(81_000, d.Total);
        Assert.Equal(19_000, d.Change);
        Assert.True(d.IsPaid);
        Assert.Equal(2, _s.Lines(d.Id).Count);
        Assert.Equal($"{_now:ddMMyy}0002", Pay(With((P("Tea", 50), 1)), _card).Number);
    }

    [Fact]
    public void Change_only_for_types_that_allow_it()
    {
        Assert.Throws<ShopException>(() => Pay(With((P("Zinger", 450), 1)), _card, 50_000));
        Assert.Empty(_s.Documents(_now, _now));
    }

    [Fact]
    public void Tax_included_and_on_top()
    {
        var t = Tax16();
        var incl = With((P("A", 116, tax: t), 1)).Totals;
        Assert.Equal((11_600, 1_600, 10_000), (incl.Total, incl.Tax, incl.Subtotal));
        var top = With((P("B", 100, tax: t, included: false), 1)).Totals;
        Assert.Equal((11_600, 1_600), (top.Total, top.Tax));
        var o = With((P("C", 116, tax: t), 1));
        o.TaxFree = true;
        Assert.Equal((10_000, 0), (o.Totals.Total, o.Totals.Tax));
    }

    [Fact]
    public void Cart_discount_is_shared_and_adds_up()
    {
        var o = With((P("A", 100), 1), (P("B", 100), 1), (P("C", 100), 1));
        o.Discount = new(DiscountKind.Fixed, 10_000);
        var t = o.Totals;
        Assert.Equal(20_000, t.Total);
        Assert.Equal(20_000, t.Lines.Sum(l => l.Total));
        o.Items[0].Discount = new(DiscountKind.Percent, 5000);
        o.Discount = new(DiscountKind.Percent, 1000);
        Assert.Equal(22_500, o.Totals.Total);
        Assert.Equal(7_500, o.Totals.Discount);
        o.Discount = new(DiscountKind.Fixed, 99_999_900);
        Assert.Equal(0, o.Totals.Total);
    }

    [Fact]
    public void Saved_rounds_lock_items_and_can_be_repeated()
    {
        var p = P("Seekh", 120);
        var o = With((p, 2));
        _s.SaveOrder(o);
        Assert.Equal(("1", 0), (o.Number, o.NewItems));
        Assert.Throws<ShopException>(() => o.SetQty(o.Items[0], 5000));
        o.Add(p, 1000, false, _now);
        Assert.Equal(2, o.Items.Count);
        Assert.Equal(2, o.Items[1].Round);
        _s.SaveOrder(o);
        o.RepeatRound(_now);
        Assert.Equal((3, 1000L), (o.Items[2].Round, o.Items[2].Qty));
        var again = _s.LoadOrder(o.Id);
        Assert.Equal(2, again.Items.Count);
        Assert.Equal(36_000, again.Totals.Total);
    }

    [Fact]
    public void Voiding_a_saved_item_needs_a_reason_and_keeps_a_record()
    {
        var o = With((P("A", 100), 1), (P("B", 200), 1));
        _s.VoidItem(o, o.Items[0], "");
        Assert.Single(o.Items);
        _s.SaveOrder(o);
        Assert.Throws<ShopException>(() => _s.VoidItem(o, o.Items[0], ""));
        _s.VoidItem(o, o.Items[0], "Out of stock");
        Assert.Equal(0, o.Totals.Total);
        Assert.Equal(ItemState.Voided, _s.LoadOrder(o.Id).Items[0].State);
        Assert.Single(_s.Voids(_now, _now));
        Assert.Throws<ShopException>(() => Pay(o, _cash));
        _s.VoidOrder(o, "Out of stock");
        Assert.Empty(_s.OpenOrders());
    }

    [Fact]
    public void Locked_sale_refuses_changes_until_unlocked()
    {
        var p = P("A", 100);
        var o = With((p, 1));
        _s.SetLocked(o, true);
        Assert.True(_s.LoadOrder(o.Id).Locked);
        Assert.Throws<ShopException>(() => o.Add(p, 1000, false, _now));
        Assert.Throws<ShopException>(() => _s.VoidOrder(o, "x"));
        _s.SetLocked(o, false);
        o.Add(p, 1000, false, _now);
    }

    [Fact]
    public void Paying_one_round_leaves_the_rest_open()
    {
        var p = P("A", 100);
        var o = With((p, 1));
        _s.SaveOrder(o);
        o.Add(p, 2000, false, _now);
        _s.SaveOrder(o);
        Assert.Equal(10_000, _s.Checkout(o, [new(_cash, 10_000)], rounds: [1]).Total);
        Assert.Equal(20_000, _s.OpenOrders().Single().Total);
        Assert.Equal(20_000, Pay(_s.LoadOrder(o.Id), _cash).Total);
        Assert.Empty(_s.OpenOrders());
    }

    [Fact]
    public void Transfer_moves_items_to_a_new_order()
    {
        var o = With((P("A", 100), 1), (P("B", 200), 1));
        _s.SaveOrder(o);
        var to = _s.Transfer(o, [o.Items[1]], null);
        Assert.Equal((10_000, 20_000), (_s.LoadOrder(o.Id).Totals.Total, _s.LoadOrder(to.Id).Totals.Total));
        _s.Transfer(o, [o.Items[0]], to.Id);
        Assert.Equal(30_000, _s.OpenOrders().Single().Total);
    }

    [Fact]
    public void Split_payment_must_add_up()
    {
        var o = With((P("A", 100), 1));
        Assert.Throws<ShopException>(() => _s.Checkout(o, [new(_cash, 5_000), new(_card, 4_000)]));
        var d = _s.Checkout(o, [new(_cash, 5_000), new(_card, 5_000)]);
        Assert.Equal("Cash + Card", d.Payments);
    }

    [Fact]
    public void Credit_needs_a_customer_and_can_be_collected()
    {
        var p = P("A", 100);
        Assert.Throws<ShopException>(() => Pay(With((p, 1)), _credit));
        var c = new Customer { Name = "Bilal" };
        _s.SaveCustomer(c);
        var o = With((p, 3));
        o.Customer = c;
        var d = Pay(o, _credit);
        Assert.Equal(30_000, _s.Owed(c.Id));
        Assert.Throws<ShopException>(() => _s.CollectCredit(d.Id, _cash, 30_001));
        _s.CollectCredit(d.Id, _cash, 10_000);
        Assert.Equal(20_000, _s.Owed(c.Id));
        // Refund of one: cancels debt, no money leaves the drawer.
        _s.Refund(d.Id, _cash, "Cold", new Dictionary<long, long> { [_s.Lines(d.Id)[0].Id] = 1000 });
        Assert.Equal(10_000, _s.Owed(c.Id));
        Assert.Equal(10_000, _s.PreviewDay().CashInDrawer);
    }

    [Fact]
    public void Refund_in_parts_never_exceeds_the_sale()
    {
        var o = With((P("A", 100), 3));
        o.Discount = new(DiscountKind.Fixed, 100);
        var d = Pay(o, _cash);
        var line = _s.Lines(d.Id)[0].Id;
        var one = new Dictionary<long, long> { [line] = 1000 };
        var parts = _s.Refund(d.Id, _cash, "Cold", one).Total + _s.Refund(d.Id, _cash, "Cold", one).Total;
        parts += _s.Refund(d.Id, _cash, "Cold").Total;
        Assert.Equal(d.Total, parts);
        Assert.Throws<ShopException>(() => _s.Refund(d.Id, _cash, "Cold"));
        Assert.Equal(0, _s.PreviewDay().Total);
        Assert.Equal(d.Id, _s.FindSale("1")!.Id);
    }

    [Fact]
    public void End_of_day_closes_once_and_restarts_order_numbers()
    {
        Assert.Throws<ShopException>(() => _s.CloseDay());
        _s.AddCash(true, 100_000, "Float");
        _s.AddCash(false, 20_000, "Milk");
        var p = P("A", 100);
        Pay(With((p, 1)), _cash, 50_000);
        Pay(With((p, 2)), _card);
        var open = With((p, 1));
        _s.SaveOrder(open);
        Assert.Throws<ShopException>(() => _s.CloseDay());
        _s.VoidOrder(open, "Mistake");
        var z = _s.CloseDay();
        Assert.Equal((1, 30_000, 90_000), (z.Number, z.Total, z.CashInDrawer));
        Assert.Equal(["Cash", "Card"], z.Tenders.Select(t => t.Name));
        Assert.Throws<ShopException>(() => _s.CloseDay());
        var d = Pay(With((p, 1)), _cash);
        Assert.Equal(("1", $"{_now:ddMMyy}0003"), (d.OrderNumber, d.Number));
        Assert.Equal(z.CashInDrawer, _s.ZReports().Single().CashInDrawer);
    }

    [Fact]
    public void Weight_goes_in_fractions_pieces_do_not()
    {
        var o = With((P("Karahi", 1800, weight: true), 1), (P("Naan", 30), 1));
        o.SetQty(o.Items[0], 1500);
        Assert.Equal(270_000, o.Items[0].Total);
        Assert.Throws<ShopException>(() => o.SetQty(o.Items[1], 1500));
        Assert.Throws<ShopException>(() => o.SetPrice(o.Items[1], 100));
    }

    [Fact]
    public void Codes_barcodes_groups_and_deletes()
    {
        var a = P("A", 100);
        a.Barcodes = ["123"]; a.Code = "7";
        _s.SaveProduct(a);
        Assert.Equal("8", _s.NextProductCode());
        Assert.Equal(a.Id, _s.ProductByBarcode("123")!.Id);
        Assert.Throws<ShopException>(() => _s.SaveProduct(new() { Name = "B", Barcodes = ["123"] }));
        Assert.Throws<ShopException>(() => _s.SaveProduct(new() { Name = "B", Code = "7" }));
        Assert.Single(_s.Products());
        var g = new ProductGroup { Name = "G" };
        _s.SaveGroup(g);
        a.GroupId = g.Id;
        _s.SaveProduct(a);
        Assert.Throws<ShopException>(() => _s.DeleteGroup(g));
        var inner = new ProductGroup { Name = "Inner", ParentId = g.Id };
        _s.SaveGroup(inner);
        g.ParentId = inner.Id;
        Assert.Throws<ShopException>(() => _s.SaveGroup(g));
        var d = Pay(With((a, 1)), _cash);
        _s.DeleteProduct(a);
        Assert.Empty(_s.Products());
        Assert.Equal("A", _s.Lines(d.Id)[0].Name);
    }

    [Fact]
    public void Users_and_pins()
    {
        Assert.False(_s.TryAutoSignIn()); // the owner and the cashier choose who they are
        Assert.True(_s.ManagerWithoutPin);
        var off = Cashier; off.Enabled = false; _s.SaveUser(off, null);
        Assert.True(_s.TryAutoSignIn());
        var admin = Owner;
        _s.SaveUser(admin, "1234");
        Assert.False(_s.TryAutoSignIn());
        Assert.Throws<ShopException>(() => _s.SignIn(admin, "1111"));
        _s.SignIn(admin, "1234");
        Assert.Throws<ShopException>(() => _s.SaveUser(new() { Name = "Ali" }, "12"));
        Assert.False(_s.ManagerWithoutPin);
        admin.Enabled = false;
        Assert.Throws<ShopException>(() => _s.SaveUser(admin, null));
    }

    [Fact]
    public void A_renamed_cashier_stays_one_person()
    {
        Assert.Equal("Manager", Owner.Name);
        var p = P("Milk", 100);
        _s.SignIn(Cashier, "");
        var first = Pay(With((p, 1)), _cash);
        _s.SignIn(Owner, "");
        var c = Cashier; c.Name = "Ali Raza"; _s.SaveUser(c, null);
        _s.SignIn(Cashier, "");
        Assert.Equal("Ali Raza", Pay(With((p, 2)), _cash).UserName);
        Assert.Equal("Cashier", _s.Document(first.Id)!.UserName); // the old bill is not rewritten
        var row = _s.ByUser(_now, _now).Single();
        Assert.Equal(("Ali Raza", 30_000L, 2), (row.Name, row.Amount, row.Count));
        Assert.Equal("Ali Raza", _s.PreviewDay().Users.Single().Name);
        c.Name = Owner.Name;
        Assert.Throws<ShopException>(() => _s.SaveUser(c, null));
    }

    [Fact]
    public void Reports_count_refunds_as_minus()
    {
        _s.AddSampleProducts();
        var p = _s.Products().First(x => x.Name == "Potato chips 40 g");
        var d = Pay(With((p, 3)), _cash);
        _s.Refund(d.Id, _cash, "Cold", new Dictionary<long, long> { [_s.Lines(d.Id)[0].Id] = 1000 });
        var row = _s.ByProduct(_now, _now).Single();
        Assert.Equal((12_000, 2000), (row.Amount, row.Qty));
        Assert.Equal("Snacks", _s.ByGroup(_now, _now).Single().Name);
        Assert.Equal(12_000, _s.ByDay(_now, _now).Single().Amount);
        Assert.Equal(12_000, _s.ByPayment(_now, _now).Single().Amount);
        Assert.Equal("12", _s.ByMonth(2026).Single().Name);
    }

    [Fact]
    public void A_cash_refund_comes_out_of_the_register_and_is_listed()
    {
        var p = P("Yogurt", 180);
        _s.AddCash(true, 100_000, "Float");
        var a = Pay(With((p, 6)), _cash);
        var b = Pay(With((p, 1)), _card);
        var back = _s.Refund(a.Id, _cash, "Spoiled");
        var other = _s.Refund(b.Id, _card, "Spoiled");
        Assert.Equal((108_000L, 0L), (_s.CashGiven(back.Id), _s.CashGiven(other.Id)));
        var moves = _s.CashNow();
        Assert.Equal([100_000, -108_000, 108_000], moves.OrderByDescending(m => m.Kind).Select(m => m.Amount));
        Assert.Equal(("Refund", back.Number, "Spoiled"), moves.Where(m => m.Amount < 0).Select(m => (m.KindText, m.Number, m.Reason)).Single());
        var z = _s.PreviewDay();
        Assert.Equal((100_000L, 108_000L, 108_000L), (z.CashInDrawer, z.CashSales, z.CashRefunds));
        Assert.True(z.ShowsCash);
        Assert.Equal(z.CashInDrawer, moves[^1].Left);
        _s.CloseDay();
        Assert.Empty(_s.CashNow());
        Assert.Equal(3, _s.CashMoves(_now, _now).Count);
    }

    [Fact]
    public void Cash_list_agrees_with_the_drawer_when_credit_is_collected_and_refunded()
    {
        var c = new Customer { Name = "Bilal" };
        _s.SaveCustomer(c);
        var o = With((P("A", 100), 3));
        o.Customer = c;
        var d = Pay(o, _credit);
        _s.CollectCredit(d.Id, _cash, 10_000);
        var back = _s.Refund(d.Id, _cash, "Cold"); // 200 off the debt, 100 in cash
        Assert.Equal(10_000, _s.CashGiven(back.Id));
        Assert.Equal((0L, 10_000L, 10_000L), (_s.PreviewDay().CashInDrawer, _s.PreviewDay().CashCollected, _s.PreviewDay().CashRefunds));
        Assert.Equal(0, _s.CashNow()[^1].Left);
    }

    [Fact]
    public void Day_summary_counts_customers_and_stock_of_that_day()
    {
        var p = P("Cola", 80);
        var c = new Customer { Name = "Ahmed" };
        _s.SaveCustomer(c);
        _s.SaveStock(StockKind.Purchase, [L(p, 24, 6_600)]);
        for (var i = 0; i < 2; i++) { var o = With((p, 1)); o.Customer = c; Pay(o, _cash); }
        var walkIn = Pay(With((p, 2)), _card);
        _now = _now.AddDays(1);
        Pay(With((p, 5)), _cash);
        _s.Refund(walkIn.Id, _cash, "Warm");
        var first = _s.Summary(_now.AddDays(-1), _now.AddDays(-1));
        Assert.Equal((3, 1, 2, 1, 32_000L, 0), (first.Bills, first.People, first.WithName, first.NoName, first.Net, first.Refunds));
        var second = _s.Summary(_now, _now);
        Assert.Equal((1, 1, 24_000L, 24_000L), (second.Bills, second.Refunds, second.Net, second.CashChange));
        Assert.Equal([(3, 1, 1, 0), (1, 0, 1, 1)], _s.CustomersByDay(_now.AddDays(-1), _now).Select(x => (x.Bills, x.People, x.NoName, x.Refunds)));
        Assert.Equal((20_000L, 17_000L), (_s.Stock(_now.AddDays(-1)).Single(r => r.Product.Id == p.Id).Qty, _s.Stock().Single(r => r.Product.Id == p.Id).Qty));
    }

    static StockLine L(Product p, long qty, long cost = 0) => new() { Product = p, Qty = qty * 1000, Cost = cost };

    [Fact]
    public void Stock_is_what_came_in_minus_what_went_out()
    {
        var p = P("Cola", 80);
        var supplier = new Customer { Name = "Distributor", IsCustomer = false, IsSupplier = true };
        _s.SaveCustomer(supplier);
        var bill = _s.SaveStock(StockKind.Purchase, [L(p, 24, 6_600)], supplier, "INV-9");
        Assert.Equal(("PU1-2026-00001", 158_400), (bill.Number, bill.Total));
        Assert.Equal(6_600, _s.Products()[0].Cost);
        _now = _now.AddDays(1);
        var sale = Pay(With((p, 5)), _cash);
        _s.Refund(sale.Id, _cash, "Wrong one", new Dictionary<long, long> { [_s.Lines(sale.Id)[0].Id] = 1000 });
        Assert.Throws<ShopException>(() => _s.SaveStock(StockKind.LossAndDamage, [L(p, 2)]));
        _s.SaveStock(StockKind.LossAndDamage, [L(p, 2)], note: "Broken");
        _s.SaveStock(StockKind.ReturnToSupplier, [L(p, 3)], supplier);
        Assert.Equal(15_000, _s.StockOf(p.Id));
        _now = _now.AddMinutes(1);
        _s.SaveStock(StockKind.InventoryCount, [L(p, 14)]);
        Assert.Equal(14_000, _s.StockOf(p.Id));
        var flow = _s.StockInOut(_now, _now).Single();
        Assert.Equal(new StockFlow("", "Cola", "Piece", 24_000, -3_000, 5_000, 1_000, 2_000, -1_000, 14_000), flow);
        // The stock page: every product by its id, also one that never moved.
        var still = P("Soap", 50);
        var flows = _s.StockFlows(_now, _now);
        Assert.Equal(flow, flows[p.Id]);
        Assert.Equal((0L, 0L, 0L), (flows[still.Id].In, flows[still.Id].Sold, flows[still.Id].Closing));
        _s.DeleteProduct(still);
        Assert.Equal(_s.Stock().Select(r => r.Product.Id), _s.StockFlows(_now, _now).Keys);
        var moves = _s.StockHistory(p.Id, _now, _now);
        Assert.Equal((StockKind.InventoryCount, 14_000), (moves[0].Kind, moves[0].InStock));
        Assert.Equal(14_000, _s.Stock().Single().Qty);
        Assert.Equal(4, _s.StockDocuments(_now.AddDays(-1), _now).Count);
    }

    [Fact]
    public void Bad_returns_stay_out_of_stock_and_join_what_the_shop_finds()
    {
        var p = P("Yogurt", 80);
        _s.SaveStock(StockKind.Purchase, [L(p, 24, 6_000)]);
        var line = new Func<SaleDocument, long>(d => _s.Lines(d.Id)[0].Id);
        var sale = Pay(With((p, 8)), _cash);
        Assert.Equal(16_000, _s.StockOf(p.Id));
        var bad = _s.Refund(sale.Id, _cash, "It was spoiled", new Dictionary<long, long> { [line(sale)] = 3_000 });
        Assert.Equal(16_000, _s.StockOf(p.Id));
        var paper = _s.LossOfRefund(bad.Id)!;
        Assert.Equal(("Spoiled", bad.Number, 18_000L), (paper.Loss, paper.Refund, paper.Total));
        // What the cashier chose wins over the words.
        var good = _s.Refund(sale.Id, _cash, "Damaged box only", new Dictionary<long, long> { [line(sale)] = 1_000 }, "");
        Assert.Null(_s.LossOfRefund(good.Id));
        Assert.Equal(17_000, _s.StockOf(p.Id));
        _s.Refund(sale.Id, _cash, "Opened at home", new Dictionary<long, long> { [line(sale)] = 1_000 }, "Damaged");
        _s.SaveStock(StockKind.LossAndDamage, [L(p, 2, 6_000)], loss: "Spoiled");
        Assert.Throws<ShopException>(() => _s.SaveStock(StockKind.LossAndDamage, [L(p, 2)], loss: "Other"));
        Assert.Throws<ShopException>(() => _s.SaveStock(StockKind.LossAndDamage, [L(p, 2)], loss: "Eaten"));
        Assert.Equal(15_000, _s.StockOf(p.Id));
        Assert.Equal([new("Spoiled", "", "Yogurt", "Piece", 2_000, 3_000, 30_000), new("Damaged", "", "Yogurt", "Piece", 0, 1_000, 6_000)], _s.LostStock(_now, _now));
        Assert.Equal([bad.Number, _s.Documents(_now, _now).First(d => d.Note == "Opened at home").Number, ""], _s.LostItems(_now, _now).Select(i => i.Refund));
        Assert.Equal(24_000 - 8_000 + 5_000 - 6_000, _s.StockInOut(_now, _now).Single().Closing);
        Assert.Empty(_s.OldBadReturns());
    }

    [Fact]
    public void A_bad_carton_leaves_the_stock_in_singles()
    {
        var p = P("Toffee", 5);
        p.Packs.Add(new() { UnitId = _s.Units().First(u => u.Name == "Carton").Id, Contains = 48_000, Price = 20_000 });
        _s.SaveProduct(p);
        p = _s.Products().Single();
        _s.SaveStock(StockKind.Purchase, [new() { Product = p, Qty = 96_000, Cost = 400 }]);
        var o = _s.NewOrder(); o.Add(p, 1_000, false, _now, p.Packs[0]);
        _s.Refund(Pay(o, _cash).Id, _cash, "Expired");
        Assert.Equal(48_000, _s.StockOf(p.Id));
        Assert.Equal(new LostStock("Expired", "", "Toffee", "Piece", 0, 48_000, 19_200), _s.LostStock(_now, _now).Single());
    }

    [Fact]
    public void Bad_returns_from_before_are_settled_once()
    {
        var p = P("Yogurt", 80);
        _s.SaveStock(StockKind.Purchase, [L(p, 10)]);
        // As the older program left them: the reason says spoiled, the goods are back in stock.
        var one = _s.Refund(Pay(With((p, 2)), _cash).Id, _cash, "Spoiled", loss: "");
        var two = _s.Refund(Pay(With((p, 1)), _cash).Id, _cash, "Expired", loss: "");
        _s.Refund(Pay(With((p, 1)), _cash).Id, _cash, "Wrong item");
        Assert.Empty(_s.OldBadReturns());
        _s.Set("loss.oldUntil", "99");
        Assert.Equal([one.Id, two.Id], _s.OldBadReturns().Select(d => d.Id));
        _s.SettleOldReturn(one.Id, "Spoiled");
        _s.SettleOldReturn(two.Id, null);
        Assert.Equal(8_000, _s.StockOf(p.Id));
        Assert.Empty(_s.OldBadReturns());
        Assert.Throws<ShopException>(() => _s.SettleOldReturn(one.Id, "Spoiled"));
    }

    [Fact]
    public void Selling_more_than_the_shelf_holds_is_stopped_only_when_asked()
    {
        var p = P("Cola", 80);
        _s.SaveStock(StockKind.Purchase, [L(p, 2)]);
        Pay(With((p, 3)), _cash);
        Assert.Equal(-1000, _s.StockOf(p.Id));
        _s.Set("stock.prevent", true);
        Assert.Throws<ShopException>(() => Pay(With((p, 1)), _cash));
        p.IsService = true;
        _s.SaveProduct(p);
        Pay(With((p, 1)), _cash);
        Assert.Empty(_s.Stock());
    }

    [Fact]
    public void Each_customer_has_their_own_list()
    {
        var (cola, chips) = (P("Cola", 80), P("Chips", 60));
        var (a, b) = (new Customer { Name = "Ayesha" }, new Customer { Name = "Bilal" });
        _s.SaveCustomer(a); _s.SaveCustomer(b);
        SaleDocument Buy(Customer? c, params (Product, long)[] items) { var o = With(items); o.Customer = c; return Pay(o, _cash); }
        Buy(a, (cola, 2), (chips, 1));
        var second = Buy(a, (cola, 1));
        Buy(b, (chips, 4));
        Buy(null, (chips, 1));
        _s.Refund(second.Id, _cash, "Warm");
        Assert.Equal(3, _s.CustomerDocuments(a.Id).Count);
        Assert.Equal(4, _s.CustomerItems(a.Id).Count);
        Assert.Equal([new("Cola", 16_000, 2000, 3), new("Chips", 6_000, 1000, 1)], _s.CustomerProducts(a.Id));
        Assert.Equal("Chips", _s.CustomerItems(b.Id).Single().Name);
    }

    [Fact]
    public void Data_is_still_there_after_a_restart()
    {
        var f = Path.Combine(Path.GetTempPath(), $"till-{Guid.NewGuid():N}", "shop.db");
        using (var s = new Shop(f)) { s.Set("shop.name", "Corner shop"); s.AddSampleProducts(); s.Backup(f + ".copy"); }
        using (var s = new Shop(f)) { Assert.Equal("Corner shop", s.Setting("shop.name")); Assert.Equal(23, s.Products().Count); }
        using (var s = new Shop(f + ".copy")) Assert.Equal(23, s.Products().Count);
        Directory.Delete(Path.GetDirectoryName(f)!, true);
    }

    [Fact]
    public void A_product_file_adds_new_goods_updates_known_ones_and_is_all_or_nothing()
    {
        P("Tea", 100);
        var rows = Shop.ParseCsv("\uFEFFCode,Name,Barcode,Group,Unit,Cost,Sale price,Stock\r\n77,\"Biscuits, large\",5901234123457,Snacks,Packet,\"1,050.50\",1200,12\r\n,Soap,,,,40,55,\r\n");
        Assert.Equal((2, 0), _s.ImportProducts(rows));
        var b = _s.ProductByBarcode("5901234123457")!;
        Assert.Equal(("Biscuits, large", 105050L, 120000L, "Packet", "Snacks"), (b.Name, b.Cost, b.Price, b.UnitName, b.GroupName));
        Assert.Equal(12000, _s.StockOf(b.Id));
        // The same file again: no twins, and the stock is not added twice.
        rows[1][6] = "1300";
        rows[2][0] = _s.Products().First(p => p.Name == "Soap").Code;
        Assert.Equal((0, 2), _s.ImportProducts(rows));
        Assert.Equal(130000, _s.ProductByBarcode("5901234123457")!.Price);
        Assert.Equal(12000, _s.StockOf(b.Id));
        var bad = Shop.ParseCsv("Name;Sale price\nGood;10\nBad;abc\n");
        Assert.Contains("Line 3", Assert.Throws<ShopException>(() => _s.ImportProducts(bad)).Message);
        Assert.DoesNotContain(_s.Products(), p => p.Name == "Good");
        Assert.Throws<ShopException>(() => _s.ImportProducts(Shop.ParseCsv("Name,Barcode,Sale price\nX,5.90123E+12,10")));
    }

    [Fact]
    public void Barcode_bars_match_a_known_number()
    {
        Assert.Equal("10100010110100111011001100100110111101001110101010110011011011001000010101110010011101000100101", Ean13.Bars("5901234123457"));
        Assert.Null(Ean13.Bars("5901234123458"));
        Assert.Null(Ean13.Bars("77"));
        Assert.Equal(95, Ean13.Bars(_s.NewBarcode())!.Length);
    }

    [Fact]
    public void Each_register_has_its_own_numbers_cash_and_day()
    {
        _s.SetBillFormat("S#-yyyy-000000");
        var tea = P("Tea", 50);
        Assert.False(_s.ManyRegisters);
        Pay(With((tea, 2)), _cash);
        var two = new Register { Name = "Back counter" };
        _s.SaveRegister(two);
        Assert.Throws<ShopException>(() => _s.SaveRegister(new() { Name = "back COUNTER" }));

        // The first till's day has to be closed before this computer becomes the second one.
        Assert.Throws<ShopException>(() => _s.UseRegister(two));
        Assert.Equal(1, _s.CloseDay().Number);
        _s.UseRegister(two);
        Assert.Equal("Back counter", _s.Register.Name);
        Assert.Throws<ShopException>(() => _s.SaveRegister(new() { Id = two.Id, Name = "Back counter", Enabled = false }));

        var sale = Pay(With((tea, 3)), _cash);
        Assert.Equal(("S2-2026-000001", "1", "Back counter"), (sale.Number, sale.OrderNumber, sale.RegisterName));
        Assert.Equal(sale.Id, _s.FindSale("1")!.Id);
        Assert.Equal("S1-2026-000001", _s.FindSale("s1-2026-000001")!.Number);
        _s.AddCash(true, 1_000, "change");
        var day = _s.CloseDay();
        Assert.Equal((1L, 15_000L, 16_000L, "Back counter"), (day.Number, day.Total, day.CashInDrawer, day.RegisterName));
        Assert.Equal(2, _s.ZReports().Count);
        Assert.Single(_s.Documents(_now, _now, "", two.Id));
        Assert.Equal(2, _s.Documents(_now, _now).Count);
        Assert.Equal([("Back counter", 15_000L), ("Register 1", 10_000L)], _s.ByRegister(_now, _now).Select(x => (x.Name, x.Amount)));
        Assert.Equal(-5_000, _s.StockOf(tea.Id)); // one shop, one stock
    }

    [Fact]
    public void A_sale_saved_on_one_register_can_be_paid_on_another()
    {
        var two = new Register { Name = "Register 2" };
        _s.SaveRegister(two);
        _s.UseRegister(two);
        var o = With((P("Tea", 50), 1));
        _s.SaveOrder(o);
        Assert.Throws<ShopException>(() => _s.UseRegister(_s.Registers()[0]));
        Assert.Equal("Register 2", _s.OpenOrders().Single().RegisterName);
        Pay(_s.LoadOrder(o.Id), _cash);
        Assert.Empty(_s.OpenOrders());
    }

    ProductPack Pack(string unit, int size, int rs = 0, string code = "") =>
        new() { UnitId = _s.Units().First(u => u.Name == unit).Id, Contains = size * 1000L, Price = rs * 100L, Barcode = code };

    Product WithPacks(string name, int rs, params ProductPack[] packs)
    {
        var p = P(name, rs);
        p.Packs = [.. packs];
        _s.SaveProduct(p);
        return _s.Products().First(x => x.Name == name);
    }

    [Fact]
    public void A_carton_means_what_its_own_product_says()
    {
        var toffee = WithPacks("Toffee", 5, Pack("Carton", 48, 220, "111111"), Pack("Carton", 24));
        var ghee = WithPacks("Ghee", 600, Pack("Carton", 12, 7_000, "222222"));
        Assert.Equal(["Carton of 24", "Carton of 48"], toffee.Packs.Select(k => k.Label));

        // Three cartons of each come in; the stock is in single pieces and the cost is for one piece.
        var (t48, g12) = (toffee.PackByBarcode("111111")!, _s.ProductByBarcode("222222")!.PackByBarcode("222222")!);
        _s.SaveStock(StockKind.Purchase, [new() { Product = toffee, Pack = t48, Qty = 3_000, Cost = 19_200 }, new() { Product = ghee, Pack = g12, Qty = 3_000, Cost = 660_000 }]);
        Assert.Equal((144_000, 36_000), (_s.StockOf(toffee.Id), _s.StockOf(ghee.Id)));
        toffee = _s.Products().First(x => x.Id == toffee.Id);
        Assert.Equal(400, toffee.Cost);
        Assert.Equal("144 Piece = 3 Carton of 48", toffee.StockText(144_000));
        Assert.Equal("101 Piece = 2 Carton of 48 + 5", toffee.StockText(101_000));

        // One carton and two loose ones are two lines, with two prices.
        var o = _s.NewOrder();
        o.Add(toffee, 1_000, false, _now, t48);
        o.Add(toffee, 2_000, false, _now);
        o.Add(toffee, 1_000, false, _now, t48);
        o.Add(toffee, 1_000, false, _now, toffee.Packs[0]);
        Assert.Equal([44_000L, 1_000L, 12_000L], o.Items.Select(i => i.Total)); // the 24 has no price of its own: 24 x 5
        var d = Pay(o, _cash);
        Assert.Equal(144_000 - 96_000 - 2_000 - 24_000, _s.StockOf(toffee.Id));
        Assert.Equal(122_000, _s.ByProduct(_now, _now).Single().Qty);
        Assert.Equal(["Carton of 48", "Piece", "Carton of 24"], _s.Lines(d.Id).Select(l => l.Unit));

        // A carton brought back puts all 48 on the shelf again.
        _s.Refund(d.Id, _cash, "Wrong item", new Dictionary<long, long> { [_s.Lines(d.Id)[0].Id] = 1_000 });
        Assert.Equal(70_000, _s.StockOf(toffee.Id));
        Assert.All(_s.StockHistory(toffee.Id, _now, _now), m => Assert.Equal(400, m.Cost));
    }

    [Fact]
    public void Pack_sizes_changed_later_do_not_touch_old_sales_and_saved_sales_keep_the_pack()
    {
        var p = WithPacks("Toffee", 5, Pack("Carton", 48));
        var o = _s.NewOrder();
        o.Add(p, 1_000, false, _now, p.Packs[0]);
        _s.SaveOrder(o);
        p.Packs[0].Contains = 60_000;
        _s.SaveProduct(p);
        var again = _s.LoadOrder(o.Id);
        Assert.Equal(("Carton of 48", 48_000L), (again.Items[0].Unit, again.Items[0].Singles));
        Pay(again, _cash);
        Assert.Equal(-48_000, _s.StockOf(p.Id));
    }

    [Fact]
    public void Packs_are_checked()
    {
        Assert.Throws<ShopException>(() => WithPacks("A", 5, Pack("Carton", 1)));
        Assert.Throws<ShopException>(() => WithPacks("B", 5, Pack("Carton", 12), Pack("Carton", 12)));
        WithPacks("C", 5, Pack("Carton", 12, 0, "333333"));
        Assert.Throws<ShopException>(() => WithPacks("D", 5, Pack("Box", 12, 0, "333333")));
        var c = _s.Products().First(x => x.Name == "C");
        c.Barcodes = ["333333"];
        Assert.Throws<ShopException>(() => _s.SaveProduct(c));
        c = _s.Products().First(x => x.Name == "C");
        var o = _s.NewOrder();
        Assert.Throws<ShopException>(() => o.Add(c, 1_500, false, _now, c.Packs[0]));
        var item = o.Add(c, 2_000, false, _now);
        Assert.Equal(12_000, o.SetPack(item, c, c.Packs[0]).Total);
        _s.Set("stock.prevent", true);
        _s.SaveStock(StockKind.InventoryCount, [new() { Product = c, Qty = 23_000 }]);
        Assert.Throws<ShopException>(() => Pay(o, _cash)); // 2 x 12 is more than 23

        // Counted in pieces; turning 23 pieces into 23 boxes is refused.
        c.UnitId = _s.Units().First(u => u.Name == "Box").Id;
        Assert.Throws<ShopException>(() => _s.SaveProduct(c));
    }

    [Fact]
    public void A_refund_shows_the_bill_what_was_paid_and_what_is_owed_back()
    {
        var gst = new Tax { Name = "GST", Rate = 1800 };
        _s.SaveTax(gst);
        var cola = P("Cola", 118);
        cola.TaxIncluded = true; cola.TaxIds = [_s.Taxes()[0].Id];
        _s.SaveProduct(cola);
        cola = _s.Products().First(x => x.Name == "Cola");
        var o = _s.NewOrder();
        o.Add(cola, 10_000, false, _now);
        o.Items[0].Discount = new(DiscountKind.Percent, 1000);
        var d = Pay(o, _cash);
        var line = _s.Lines(d.Id).Single();
        Assert.Equal((118_000L, 11_800L, 106_200L, 1800L), (line.Gross, line.Discount, line.Total, line.TaxRate));
        Assert.Equal("GST 18%", _s.TaxName(line.TaxRate));

        // The price has gone up since; the customer gets back what they paid then.
        cola.Price = 50_000;
        _s.SaveProduct(cola);
        var plan = _s.PlanRefund(d.Id, new Dictionary<long, long> { [line.Id] = 2_000 });
        Assert.Equal((106_200L, 0L, 21_240L, 0L, 21_240L), (plan.PaidIn, plan.ReturnedBefore, plan.Total, plan.OffBalance, plan.GiveBack));
        Assert.Empty(_s.PlanRefund(d.Id, new Dictionary<long, long>()).Lines);
        Assert.Throws<ShopException>(() => _s.Refund(d.Id, _cash, "Warm", new Dictionary<long, long>()));
        var r = _s.Refund(d.Id, _cash, "Warm", new Dictionary<long, long> { [line.Id] = 2_000 });
        Assert.Equal(1800, _s.Lines(r.Id).Single().TaxRate);
        Assert.Equal([new("Cash", 21_240)], _s.Tenders(r.Id));
        plan = _s.PlanRefund(d.Id);
        Assert.Equal((21_240L, 84_960L), (plan.ReturnedBefore, plan.GiveBack));
        Assert.Equal(8_000, plan.Lines.Single().Qty);
    }

    [Fact]
    public void Bills_are_found_by_number_barcode_customer_phone_or_product()
    {
        var cola = P("Cola", 100);
        var ali = new Customer { Name = "Ali", Phone = "0300-1234567" };
        _s.SaveCustomer(ali);
        var o = _s.NewOrder(); o.Add(cola, 1_000, false, _now); o.Customer = _s.Customers()[0];
        var first = Pay(o, _cash);
        o = _s.NewOrder(); o.Add(P("Chips", 50), 1_000, false, _now);
        var second = Pay(o, _cash);
        var code = _s.ReceiptCode(second);
        Assert.True(Ean13.IsValid(code));
        Assert.Equal(second.Id, _s.FindSale(code)!.Id);
        Assert.Null(_s.SaleByReceiptCode("5901234123457"));
        foreach (var (what, id) in new[] { ("1", first.Id), (first.Number, first.Id), (code, second.Id), ("ali", first.Id), ("1234", first.Id), ("chip", second.Id) })
            Assert.Equal(id, _s.FindBills(what).Single().Sale.Id);
        Assert.Equal([second.Id, first.Id], _s.FindBills("").Select(b => b.Sale.Id));
        Assert.Equal("1 Cola", _s.FindBills("1").Single().Items);
    }

    [Theory]
    [InlineData("0300-1234567", "923001234567")]
    [InlineData("+92 300 1234567", "923001234567")]
    [InlineData("3001234567", "923001234567")]
    [InlineData("00971501234567", "971501234567")]
    [InlineData("12", "")]
    public void Phone_numbers_are_written_the_way_whatsapp_wants(string typed, string expected) => Assert.Equal(expected, Phone.International(typed));

    [Fact]
    public void A_logo_becomes_a_black_sign_on_white_paper()
    {
        // blue, green, red, alpha
        byte[] purple = [128, 32, 80, 255], gold = [48, 176, 224, 255], white = [255, 255, 255, 255], clear = [0, 0, 0, 0], black = [0, 0, 0, 255];
        byte[] Of(params byte[][] dots) => BlackPicture.From(dots.SelectMany(x => x).ToArray());
        Assert.Equal([255, 255, 255, 255, 0, 0], Of(clear, purple, purple, purple, gold, white)); // light sign on a dark square: swapped
        Assert.Equal([255, 255, 255, 0], Of(white, white, clear, black));                        // dark sign on white: kept
        Assert.Equal([0, 0, 255], Of(black, black, clear));                                      // one colour only
    }

    [Fact]
    public void The_shop_keeps_a_signed_copy_of_refunds_and_credit_sales()
    {
        var o = _s.NewOrder(); o.Add(P("Cola", 100), 2_000, false, _now);
        var paid = Pay(o, _cash);
        Assert.Equal([ReceiptCopy.None], _s.ReceiptCopies(paid));
        Assert.False(Shop.NeedsSignature(paid));
        _s.Set("receipt.shopCopy.sale", true);
        Assert.Equal([ReceiptCopy.Customer, ReceiptCopy.Shop], _s.ReceiptCopies(paid));
        var back = _s.Refund(paid.Id, _cash, "Warm");
        Assert.Equal([ReceiptCopy.Customer, ReceiptCopy.Shop], _s.ReceiptCopies(back));
        Assert.True(Shop.NeedsSignature(back));

        _s.SaveCustomer(new() { Name = "Ali" });
        o = _s.NewOrder(); o.Customer = _s.Customers()[0]; o.Add(_s.Products()[0], 1_000, false, _now);
        var owed = Pay(o, _s.PaymentTypes().First(p => !p.MarkAsPaid));
        Assert.True(Shop.NeedsSignature(owed));
        Assert.Equal(2, _s.ReceiptCopies(owed).Count);
        _s.Set("receipt.shopCopy.credit", false);
        Assert.Equal([ReceiptCopy.None], _s.ReceiptCopies(owed));
    }
}