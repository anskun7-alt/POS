using CornerTill.Core;
using Microsoft.Data.Sqlite;
using Xunit.Abstractions;

namespace CornerTill.Tests;

/// <summary>
/// Weeks of a shop in any order a real one could go: sales with packs, deals, weights, discounts and credit, sales on hold, returns
/// good and bad, goods in and out, counts, suppliers paid and unpaid, cash in and out, two tills, days closed, the program stopped
/// and started. Beside it the books are kept by hand (shelf, drawer, who owes what), and after every single step the program
/// must say the same as the hand-kept books, in every list and report.
/// </summary>
public sealed class RandomDaysTests(ITestOutputHelper say) : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("till-random-").FullName;
    DateTime _now = new(2026, 11, 2, 9, 0, 0);
    readonly DateTime _first = new(2026, 11, 1);
    Shop _s = null!;
    Random _r = null!;
    bool _whole;

    // What the shop sells, as it was typed in.
    record Good(long Id, string Name, long Rate, bool Stocked, bool Fraction, (long Id, long Qty)[] Parts);
    readonly Dictionary<long, Good> _goods = [];
    readonly Dictionary<(long Product, long Contains), long> _price = [];
    Dictionary<long, Product> _products = [];
    List<Customer> _customers = [], _suppliers = [];
    PaymentType _cash = null!, _card = null!, _bank = null!, _credit = null!;

    // The books kept by hand.
    readonly Dictionary<long, long> _shelf = [], _owes = [], _saleOwed = [];
    readonly Dictionary<long, (long Total, long Tax, long BackTotal, long BackTax, long? Customer)> _bills = [];
    readonly HashSet<long> _allBack = [], _taxFree = [], _paidPapers = [];
    readonly HashSet<string> _numbers = [];
    long _drawer, _debt, _net, _dayNet;
    int _closed, _sales, _refunds, _restarts;

    string Data => Path.Combine(_dir, "shop.db");

    public void Dispose()
    {
        _s?.Dispose();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    static long Round(decimal d) => (long)Math.Round(d, MidpointRounding.AwayFromZero);

    void Open()
    {
        _s?.Dispose();
        _s = new Shop(Data, () => _now);
        _s.SignIn(_s.Users().First(u => u.IsManager), "");
        _products = _s.Products().ToDictionary(p => p.Id);
        _customers = _s.Customers().Where(c => c.IsCustomer).ToList();
        _suppliers = _s.Customers().Where(c => c.IsSupplier).ToList();
        PaymentType T(string code) => _s.PaymentTypes().First(t => t.Code == code);
        (_cash, _card, _bank, _credit) = (T("CASH"), T("CARD"), T("BANK"), T("CREDIT"));
    }

    void SetUp()
    {
        Open();
        _s.Set("total.whole", _whole);
        var (gst, low) = (new Tax { Name = "GST", Rate = 1600 }, new Tax { Name = "Reduced", Rate = 500 });
        _s.SaveTax(gst); _s.SaveTax(low);
        long Unit(string name) => _s.Units().First(u => u.Name == name).Id;
        var groups = new[] { "Drinks", "Grocery", "Household" }.ToDictionary(n => n, n => _s.SaveGroup(new() { Name = n }));
        long Add(Product p, long rate, long price, params (long Contains, long Price)[] packs)
        {
            var id = _s.SaveProduct(p);
            var saved = _s.Products().First(x => x.Id == id);
            _goods[id] = new(id, p.Name, rate, !saved.IsService, saved.AllowFraction, p.Parts.Select(x => (x.ProductId, x.Qty)).ToArray());
            _price[(id, 1000)] = price;
            foreach (var k in packs) _price[(id, k.Contains)] = k.Price;
            if (!saved.IsService) _shelf[id] = 0;
            return id;
        }
        var tea = Add(new() { Name = "Tea", Code = "1", Price = 50_00, Cost = 30_00, UnitId = Unit("Piece"), GroupId = groups["Drinks"], PriceChangeAllowed = true }, 0, 50_00);
        var cola = Add(new()
        {
            Name = "Cola", Code = "2", Price = 80_00, Cost = 60_00, UnitId = Unit("Bottle"), GroupId = groups["Drinks"], TaxIds = [gst.Id],
            Packs = [new() { UnitId = Unit("Carton"), Contains = 24_000, Price = 1840_00 }, new() { UnitId = Unit("Tray"), Contains = 12_000 }], // a tray costs 12 bottles
        }, 1600, 80_00, (24_000, 1840_00), (12_000, 960_00));
        var rice = Add(new() { Name = "Rice", Code = "3", Price = 360_00, Cost = 300_00, UnitId = Unit("Kg"), GroupId = groups["Grocery"], Packs = [new() { UnitId = Unit("Sack"), Contains = 25_000, Price = 8500_00 }] }, 0, 360_00, (25_000, 8500_00));
        Add(new() { Name = "Soap", Code = "4", Price = 100_00, Cost = 70_00, UnitId = Unit("Piece"), GroupId = groups["Household"], TaxIds = [gst.Id], TaxIncluded = false }, 1600, 116_00);
        var milk = Add(new() { Name = "Milk", Code = "5", Price = 290_00, Cost = 262_00, UnitId = Unit("Pack"), GroupId = groups["Grocery"], TaxIds = [low.Id] }, 500, 290_00);
        Add(new() { Name = "Sugar", Code = "6", Price = 147_50, Cost = 138_00, UnitId = Unit("Kg"), GroupId = groups["Grocery"], TaxIds = [gst.Id], TaxIncluded = false }, 1600, 171_10); // 147.50 + 16%
        Add(new() { Name = "Delivery", Code = "7", Price = 150_00, IsService = true, TaxIds = [gst.Id] }, 1600, 150_00);
        Add(new() { Name = "Tea and cola", Code = "8", Price = 120_00, UnitId = Unit("Piece"), Parts = [new() { ProductId = tea }, new() { ProductId = cola }] }, 0, 120_00);
        Add(new() { Name = "Breakfast", Code = "9", Price = 250_00, UnitId = Unit("Piece"), TaxIds = [low.Id], Parts = [new() { ProductId = tea, Qty = 2_000 }, new() { ProductId = rice, Qty = 500 }, new() { ProductId = milk }] }, 500, 250_00);
        foreach (var name in new[] { "Ahmed", "Bilal", "Sana" }) _owes[_s.SaveCustomer(new() { Name = name, TaxExempt = name == "Bilal" })] = 0;
        foreach (var name in new[] { "Metro", "Imtiaz" }) _s.SaveCustomer(new() { Name = name, IsCustomer = false, IsSupplier = true });
        _s.SaveRegister(new() { Name = "Register 2" });
        Open();
    }

    // -------------------------------------------------------------------- selling

    Order RandomOrder()
    {
        var o = _s.NewOrder();
        var goods = _goods.Values.ToList();
        for (var n = _r.Next(1, 6); n > 0; n--)
        {
            var g = goods[_r.Next(goods.Count)];
            var p = _products[g.Id];
            var pack = p.Packs.Count > 0 && _r.Next(3) == 0 ? p.Packs[_r.Next(p.Packs.Count)] : null;
            var qty = pack != null ? _r.Next(1, 4) * 1000L : g.Fraction ? _r.Next(1, 4000) : _r.Next(1, 7) * 1000L;
            var item = o.Add(p, qty, _r.Next(8) == 0, _now, pack);
            if (_r.Next(6) == 0) item.Discount = _r.Next(2) == 0 ? new(DiscountKind.Percent, _r.Next(1, 51) * 100) : new(DiscountKind.Fixed, _r.Next(1, 40) * 50);
            else if (item.PriceChangeAllowed && _r.Next(6) == 0) o.SetPrice(item, _r.Next(30, 70) * 100);
        }
        switch (_r.Next(6))
        {
            case 0: o.Discount = new(DiscountKind.Percent, _r.Next(1, 31) * 50); break;
            case 1: o.Discount = new(DiscountKind.Fixed, _r.Next(1, 100) * 100); break;
        }
        if (_r.Next(3) == 0) o.Customer = _customers[_r.Next(_customers.Count)];
        if (_r.Next(15) == 0) o.TaxFree = true;
        return o;
    }

    static bool Free(Order o) => o.TaxFree || o.Customer?.TaxExempt == true;

    /// <summary>What these items have to cost, worked out from the price list above and nothing else.</summary>
    long Expect(Order o, List<OrderItem> items)
    {
        long sum = 0;
        foreach (var i in items)
        {
            var price = i.PriceTyped ? i.Price : _price[(i.ProductId, i.Contains)];
            Assert.Equal(price, i.Price);
            var gross = Round(price * (decimal)i.Qty / 1000m);
            var off = i.Discount.Kind switch { DiscountKind.Percent => Round(gross * (decimal)i.Discount.Value / 10000m), DiscountKind.Fixed => i.Discount.Value, _ => 0 };
            var line = gross - Math.Clamp(off, 0, gross);
            sum += Free(o) ? Round(line * 10000m / (10000m + _goods[i.ProductId].Rate)) : line;
        }
        var cart = o.Discount.Kind switch { DiscountKind.Percent => Round(sum * (decimal)o.Discount.Value / 10000m), DiscountKind.Fixed => o.Discount.Value, _ => 0 };
        var total = sum - Math.Clamp(cart, 0, sum);
        return _whole ? total - total % 100 : total;
    }

    void Move(long product, long change)
    {
        var g = _goods[product];
        foreach (var part in g.Parts) Move(part.Id, change * part.Qty / 1000);
        if (g.Stocked) _shelf[product] += change;
    }

    void Pay(Order o, ICollection<int>? rounds = null)
    {
        _s.Prepare(o);
        var items = o.Items.Where(i => i.Counts && (rounds == null || rounds.Contains(i.Round))).ToList();
        var total = Expect(o, items);
        if (rounds == null) Assert.Equal(total, o.Totals.Total); // what the screen shows
        var customer = o.Customer?.Id;
        var how = total == 0 ? 0 : _r.Next(customer != null ? 6 : 4);
        var parts = new List<PaymentPart>();
        long tendered = 0, inCash = 0, onCredit = 0;
        if (how == 3 && total < 300) how = 0;
        if (how == 0) { parts.Add(new(_cash, total)); inCash = total; }
        else if (how == 1) { parts.Add(new(_cash, total)); inCash = total; tendered = CashNotes.For(total).FirstOrDefault(total); }
        else if (how == 2) parts.Add(new(_card, total));
        else if (how == 3) { inCash = total / 3; parts.Add(new(_cash, inCash)); parts.Add(new(_bank, total - inCash)); }
        else if (how == 4 && total >= 400) { inCash = total / 4; onCredit = total - inCash; parts.Add(new(_cash, inCash)); parts.Add(new(_credit, onCredit)); }
        else { onCredit = total; parts.Add(new(_credit, total)); }
        var sold = items.Select(i => (i.ProductId, i.Contains, i.Qty)).ToList();
        var free = Free(o);

        var d = _s.Checkout(o, parts, tendered, rounds);

        Assert.True(_numbers.Add(d.Number), "bill number twice: " + d.Number);
        Assert.Equal((total, Math.Max(0, tendered - total), total - onCredit), (d.Total, d.Change, d.Paid));
        var lines = _s.Lines(d.Id);
        Assert.Equal(sold.Count, lines.Count);
        Assert.Equal((d.Total, d.Tax), (lines.Sum(l => l.Total), lines.Sum(l => l.Tax)));
        Assert.Equal((d.Total, d.Total), (d.Subtotal + d.Tax, d.BeforeDiscount - d.Discount));
        foreach (var l in lines) Assert.Equal(free ? 0 : l.Total - Round(l.Total * 10000m / (10000m + _goods[l.ProductId!.Value].Rate)), l.Tax);
        foreach (var (id, contains, qty) in sold) Move(id, -(qty * contains / 1000));
        _drawer += inCash;
        if (onCredit > 0) { _owes[customer!.Value] += onCredit; _saleOwed[d.Id] = onCredit; }
        _net += total; _dayNet += total;
        _bills[d.Id] = (d.Total, d.Tax, 0, 0, customer);
        if (free) _taxFree.Add(d.Id);
        _sales++;
    }

    void Hold()
    {
        var o = RandomOrder();
        _s.SaveOrder(o);
    }

    void Resume()
    {
        var open = _s.OpenOrders();
        if (open.Count == 0) return;
        var o = _s.LoadOrder(open[_r.Next(open.Count)].Id);
        if (!o.HasItems) { _s.VoidOrder(o, "Entered by mistake"); return; }
        switch (_r.Next(6))
        {
            case 0: _s.VoidOrder(o, "Customer changed mind"); break;
            case 1: // one item goes to a sale of its own
                _s.Transfer(o, [o.Items.First(i => i.Counts)], null);
                break;
            case 2: // one saved item is struck out, the rest waits on
                _s.VoidItem(o, o.Items.First(i => i.Counts), "Out of stock");
                break;
            case 3 when o.Discount.Kind != DiscountKind.Fixed: // more is ordered, and only the first round is paid
                o.Add(_products[_goods.Keys.First()], 1_000, false, _now);
                _s.SaveOrder(o);
                Pay(o, [o.Rounds.First()]);
                break;
            default: // something more, then all of it is paid
                if (_r.Next(2) == 0) { var g = _goods.Values.ElementAt(_r.Next(_goods.Count)); o.Add(_products[g.Id], g.Fraction ? _r.Next(1, 3000) : 1_000, false, _now); }
                Pay(o);
                break;
        }
    }

    // --------------------------------------------------------------------- returns

    void Refund()
    {
        var left = _bills.Keys.Where(id => !_allBack.Contains(id)).ToList();
        if (left.Count == 0) return;
        var sale = left[_r.Next(left.Count)];
        var lines = _s.Lines(sale).Where(l => l.Left > 0).ToList();
        var all = _r.Next(3) == 0;
        var back = new Dictionary<long, long>();
        foreach (var l in lines)
        {
            if (!all && back.Count > 0 && _r.Next(2) == 0) continue;
            var whole = l.Contains != 1000 || !_goods[l.ProductId!.Value].Fraction;
            back[l.Id] = all ? l.Left : whole ? _r.Next(1, (int)(l.Left / 1000) + 1) * 1000L : _r.Next(1, (int)l.Left + 1);
        }
        var reason = _r.Next(10) < 7 ? "Customer changed mind" : new[] { "Damaged", "Expired", "Spoiled" }[_r.Next(3)];
        var payOut = _r.Next(2) == 0 ? _cash : _card;

        var r = _s.Refund(sale, payOut, reason, back);

        Assert.True(_numbers.Add(r.Number), "refund number twice: " + r.Number);
        var bill = _bills[sale];
        var off = Math.Min(_saleOwed.GetValueOrDefault(sale), r.Total); // what is still owed is cancelled first
        if (off > 0) { _saleOwed[sale] -= off; _owes[bill.Customer!.Value] -= off; }
        var given = r.Total - off;
        if (payOut == _cash) _drawer -= given;
        Assert.Equal(payOut == _cash ? given : 0, _s.CashGiven(r.Id));
        var rl = _s.Lines(r.Id);
        Assert.Equal((r.Total, r.Tax, back.Count), (rl.Sum(l => l.Total), rl.Sum(l => l.Tax), rl.Count));
        _net -= r.Total; _dayNet -= r.Total;
        // Good ones are on the shelf again; bad ones never.
        if (reason == "Customer changed mind") foreach (var l in lines) if (back.TryGetValue(l.Id, out var q)) Move(l.ProductId!.Value, q * l.Contains / 1000);
        bill = bill with { BackTotal = bill.BackTotal + r.Total, BackTax = bill.BackTax + r.Tax };
        _bills[sale] = bill;
        Assert.True(bill.BackTotal <= bill.Total, "more came back than was sold");
        if (_s.Lines(sale).All(l => l.Left == 0))
        {
            Assert.Equal((bill.Total, bill.Tax), (bill.BackTotal, bill.BackTax)); // all of it back = all of the money, to the paisa
            _allBack.Add(sale);
        }
        _refunds++;
    }

    void Collect()
    {
        var owing = _saleOwed.Where(x => x.Value > 0).Select(x => x.Key).ToList();
        if (owing.Count == 0) return;
        var sale = owing[_r.Next(owing.Count)];
        var amount = _r.Next(3) == 0 ? _saleOwed[sale] : _r.NextInt64(1, _saleOwed[sale] + 1);
        var type = _r.Next(2) == 0 ? _cash : _bank;
        Assert.Throws<ShopException>(() => _s.CollectCredit(sale, _cash, _saleOwed[sale] + 1));
        _s.CollectCredit(sale, type, amount);
        _saleOwed[sale] -= amount;
        _owes[_bills[sale].Customer!.Value] -= amount;
        if (type == _cash) _drawer += amount;
    }

    // ----------------------------------------------------------------------- stock

    StockLine RandomLine(bool packs = true)
    {
        var stocked = _goods.Values.Where(g => g.Stocked).ToList();
        var g = stocked[_r.Next(stocked.Count)];
        var p = _products[g.Id];
        var pack = packs && p.Packs.Count > 0 && _r.Next(2) == 0 ? p.Packs[_r.Next(p.Packs.Count)] : null;
        var qty = pack != null ? _r.Next(1, 5) * 1000L : g.Fraction ? _r.Next(200, 30_000) : _r.Next(1, 40) * 1000L;
        var one = Math.Max(1, p.Cost + _r.Next(-300, 400));
        return new() { Product = p, Pack = pack, Qty = qty, Cost = pack == null ? one : Round(one * (decimal)pack.Contains / 1000m) };
    }

    static long Singles(StockLine l) => l.Qty * (l.Pack?.Contains ?? 1000) / 1000;
    static long Worth(IEnumerable<StockLine> lines) => lines.Sum(l => Round(l.Cost * (decimal)l.Qty / 1000m));

    void Purchase()
    {
        var lines = Enumerable.Range(0, _r.Next(1, 4)).Select(_ => RandomLine()).DistinctBy(l => l.Product.Id).ToList();
        var total = Worth(lines);
        var supplier = _suppliers[_r.Next(_suppliers.Count)];
        var how = _r.Next(5);
        var settle = how switch { 0 => null, 1 => new Settle(true, null, _r.Next(2) == 0 ? _now.AddDays(7) : null), 2 => new Settle(false, _cash), 3 => new Settle(false, _card), _ => new Settle(false) };
        var d = _s.SaveStock(StockKind.Purchase, lines, how == 0 && _r.Next(2) == 0 ? null : supplier, "INV", settle: settle);
        Assert.Equal(total, d.Total);
        foreach (var l in lines) _shelf[l.Product.Id] += Singles(l);
        if (how == 1) _debt += total;
        if (how == 2) _drawer -= total;
        _products = _s.Products().ToDictionary(p => p.Id); // the cost price follows what was paid
    }

    void Lose()
    {
        var l = RandomLine();
        var reason = LossReason.All[_r.Next(LossReason.All.Length)];
        _s.SaveStock(StockKind.LossAndDamage, [l], note: reason == "Other" ? "Fell off the shelf" : "", loss: reason);
        _shelf[l.Product.Id] -= Singles(l);
    }

    void Count()
    {
        var l = RandomLine(packs: false);
        if (_r.Next(6) == 0) l.Qty = 0;
        _s.SaveStock(StockKind.InventoryCount, [l]);
        _shelf[l.Product.Id] = l.Qty; // whatever the books said, this is what is there
    }

    void SendBack()
    {
        var l = RandomLine();
        var total = Worth([l]);
        var how = _r.Next(4);
        var settle = how switch { 0 => null, 1 => new Settle(true), 2 => new Settle(false, _cash), _ => new Settle(false) };
        _s.SaveStock(StockKind.ReturnToSupplier, [l], _suppliers[_r.Next(_suppliers.Count)], settle: settle);
        _shelf[l.Product.Id] -= Singles(l);
        if (how == 1) _debt -= total;
        if (how == 2) _drawer += total; // the supplier hands the money back over the counter
    }

    void PaySupplier()
    {
        var open = _s.UnpaidToSuppliers();
        if (open.Count == 0) return;
        var d = open[_r.Next(open.Count)];
        var most = Math.Abs(d.Left);
        var amount = _r.Next(3) == 0 ? most : _r.NextInt64(1, most + 1);
        var type = _r.Next(3) switch { 0 => _cash, 1 => _bank, _ => null };
        Assert.Throws<ShopException>(() => _s.PaySupplier(d.Id, _cash, most + 1));
        _s.PaySupplier(d.Id, type, amount);
        var sign = d.Left > 0 ? 1 : -1; // on goods sent back the money comes in
        _debt -= sign * amount;
        if (type == _cash) _drawer -= sign * amount;
        _paidPapers.Add(d.Id);
    }

    void TakePaymentBack()
    {
        foreach (var paper in _paidPapers.OrderBy(_ => _r.Next()))
        {
            if (_s.SupplierPayments(paper).LastOrDefault(p => p.CanUndo) is not { } last) continue;
            _s.UndoSupplierPayment(paper);
            _debt += last.Amount;
            if (last.FromRegister) _drawer += last.Amount;
            return;
        }
    }

    // --------------------------------------------------------------------- the day

    void CloseDay()
    {
        foreach (var waiting in _s.OpenOrders()) // nobody goes home with sales on hold
        {
            var o = _s.LoadOrder(waiting.Id);
            if (o.HasItems && _r.Next(2) == 0) Pay(o); else _s.VoidOrder(o, "Entered by mistake");
        }
        var z = _s.PreviewDay();
        if (z.Sales + z.Refunds == 0 && z.CashIn + z.CashOut + z.CreditCollected == 0) { Assert.Throws<ShopException>(() => _s.CloseDay()); return; }
        z = _s.CloseDay();
        Assert.Equal((_drawer, _dayNet), (z.CashInDrawer, z.Total));
        Assert.True(z.ShowsCash);
        Assert.Equal(z.Total, z.Tenders.Sum(t => t.Amount));
        Assert.Equal(z.Total, z.Users.Sum(u => u.Amount));
        (_drawer, _dayNet) = (0, 0);
        _closed++;
        if (_r.Next(2) == 0) _s.UseRegister(_s.Registers().First(g => !g.IsThis)); // tomorrow this computer is the other till
        if (_r.Next(2) == 0) _now = _now.Date.AddDays(1).AddHours(9);
    }

    /// <summary>The program against the hand-kept books, everywhere a figure is shown.</summary>
    void Check()
    {
        foreach (var (id, qty) in _shelf) Assert.True(qty == _s.StockOf(id), $"{_goods[id].Name}: by hand {qty}, the program says {_s.StockOf(id)}");
        Assert.Equal(_shelf, _s.Stock().ToDictionary(r => r.Product.Id, r => r.Qty));
        var flows = _s.StockFlows(_first, _now);
        foreach (var (id, f) in flows)
        {
            Assert.Equal(_shelf[id], f.Closing);
            Assert.Equal(f.Closing, f.Opening + f.In + f.Returned - f.Sold - f.Lost + f.Counted);
        }

        var z = _s.PreviewDay();
        Assert.Equal((_drawer, _dayNet), (z.CashInDrawer, z.Total));
        Assert.True(z.ShowsCash);
        Assert.Equal(z.Total, z.Tenders.Sum(t => t.Amount));
        Assert.Equal(_drawer, _s.CashNow().LastOrDefault()?.Left ?? 0);

        foreach (var (customer, owed) in _owes) Assert.Equal(owed, _s.Owed(customer));
        Assert.Equal(_owes.Values.Sum(), _s.Unpaid().Sum(d => d.Owed));
        Assert.Equal(_debt, _s.UnpaidToSuppliers().Sum(d => d.Left));

        var sum = _s.Summary(_first, _now);
        Assert.Equal((_net, _sales, _refunds), (sum.Net, sum.Bills, sum.Refunds));
        foreach (var cut in new[] { _s.ByProduct(_first, _now), _s.ByGroup(_first, _now), _s.ByPayment(_first, _now), _s.ByUser(_first, _now), _s.ByCustomer(_first, _now), _s.ByRegister(_first, _now), _s.ByDay(_first, _now), _s.ByHour(_first, _now) })
            Assert.Equal(_net, cut.Sum(x => x.Amount));
        var tax = _s.TaxByRate(_first, _now);
        Assert.Equal((_net, sum.Tax), (tax.Sum(t => t.Total), tax.Sum(t => t.Tax)));
        Assert.All(tax, t => Assert.False(t.Unknown));
        Assert.Equal(_net - sum.Tax, _s.ProfitTotal(_first, _now).Sales);
        Assert.Equal(_net, _s.PeriodRows(PeriodKind.Day, _first, _now).Sum(p => p.Net));
        Assert.Equal(_net, _s.CustomersByDay(_first, _now).Sum(d => d.Sales - d.RefundTotal));
    }

    /// <summary>Eight shops every time. For a longer look: set CORNERTILL_SEEDS to "from-to" (say 100-160) and run the tests.</summary>
    public static IEnumerable<object[]> Seeds()
    {
        var (from, to) = (1, 8);
        if (Environment.GetEnvironmentVariable("CORNERTILL_SEEDS")?.Split('-') is [var a, var b] && int.TryParse(a, out var x) && int.TryParse(b, out var y)) (from, to) = (x, y);
        for (var seed = from; seed <= to; seed++) yield return [seed];
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Whatever_the_shop_does_the_program_and_the_hand_kept_books_agree(int seed)
    {
        _r = new Random(seed);
        _whole = seed % 2 == 0; // every other shop leaves the paisa out
        SetUp();
        // The first delivery, so that there is something to sell.
        foreach (var g in _goods.Values.Where(g => g.Stocked))
        {
            var p = _products[g.Id];
            _s.SaveStock(StockKind.Purchase, [new() { Product = p, Qty = 200_000, Cost = p.Cost }], _suppliers[0]);
            _shelf[g.Id] += 200_000;
        }
        Check();

        for (var step = 0; step < 320; step++)
        {
            _now = _now.AddMinutes(_r.Next(1, 25));
            var dice = _r.Next(100);
            var what = dice switch
            {
                < 34 => "sale", < 40 => "hold", < 47 => "resume", < 59 => "refund", < 64 => "collect", < 70 => "purchase", < 74 => "loss", < 77 => "count",
                < 80 => "send back", < 86 => "pay supplier", < 88 => "take payment back", < 92 => "cash", < 95 => "close day", < 98 => "restart", _ => "next day",
            };
            try
            {
                switch (what)
                {
                    case "sale": Pay(RandomOrder()); break;
                    case "hold": Hold(); break;
                    case "resume": Resume(); break;
                    case "refund": Refund(); break;
                    case "collect": Collect(); break;
                    case "purchase": Purchase(); break;
                    case "loss": Lose(); break;
                    case "count": Count(); break;
                    case "send back": SendBack(); break;
                    case "pay supplier": PaySupplier(); break;
                    case "take payment back": TakePaymentBack(); break;
                    case "cash": { var (isIn, amount) = (_r.Next(2) == 0, _r.Next(1, 500) * 100L); _s.AddCash(isIn, amount, "Petty cash"); _drawer += isIn ? amount : -amount; break; }
                    case "close day": CloseDay(); break;
                    case "restart": Open(); _restarts++; break;
                    default: _now = _now.Date.AddDays(1).AddHours(9); break;
                }
                Check();
            }
            catch (Exception x) when (x is not Xunit.Sdk.XunitException || !x.Message.StartsWith("step "))
            {
                throw new Xunit.Sdk.XunitException($"step {step} ({what}), seed {seed}: {x.GetType().Name}: {x.Message}\n{x.StackTrace}");
            }
        }

        CloseDay();
        Open();
        Check();
        say.WriteLine($"seed {seed}: {_sales} sales, {_refunds} refunds, {_closed} days closed, {_restarts} restarts, net {Money.Format(_net)}, {_bills.Count(b => _allBack.Contains(b.Key))} bills fully returned");
        Assert.True(_sales > 60 && _refunds > 15 && _closed > 2);

        // The file without the program.
        _s.Dispose();
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Data, Pooling = false }.ToString());
        db.Open();
        object? One(string sql) { using var q = db.CreateCommand(); q.CommandText = sql; return q.ExecuteScalar(); }
        long Rows(string sql) => Convert.ToInt64(One("SELECT COUNT(*) FROM " + sql));
        var free = _taxFree.Count == 0 ? "0" : string.Join(",", _taxFree);
        Assert.Equal("ok", One("PRAGMA integrity_check"));
        Assert.Equal(0, Rows("pragma_foreign_key_check"));
        Assert.Equal(0, Rows("document d WHERE total <> (SELECT SUM(total) FROM document_item i WHERE i.document_id = d.id)"));
        Assert.Equal(0, Rows("document d WHERE tax <> (SELECT SUM(tax) FROM document_item i WHERE i.document_id = d.id)"));
        Assert.Equal(0, Rows("document WHERE subtotal + tax <> total OR before_discount - discount <> total OR total < 0 OR tax < 0 OR discount < 0"));
        Assert.Equal(0, Rows("document d WHERE total <> (SELECT SUM(amount) FROM payment p WHERE p.document_id = d.id AND (p.collected = 0 OR d.is_refund = 1))"));
        Assert.Equal(0, Rows("document d WHERE is_refund = 0 AND total < (SELECT SUM(amount) FROM payment p WHERE p.document_id = d.id AND p.is_paid = 1)"));
        Assert.Equal(0, Rows("document d WHERE is_refund = 0 AND total < (SELECT COALESCE(SUM(total), 0) FROM document r WHERE r.refund_of = d.id)"));
        Assert.Equal(0, Rows("document_item i WHERE qty < (SELECT COALESCE(SUM(qty), 0) FROM document_item r WHERE r.refund_of = i.id)"));
        Assert.Equal(0, Rows($"document_item i JOIN document d ON d.id = i.document_id WHERE d.is_refund = 0 AND d.id NOT IN ({free}) AND CAST(ROUND(i.price * i.qty / 1000.0) AS INTEGER) - i.discount <> i.total"));
        Assert.Equal(0, Rows("stock_doc d WHERE total <> (SELECT SUM(total) FROM stock_doc_item i WHERE i.doc_id = d.id)"));
        Assert.Equal(0, Rows("document WHERE z_id IS NULL") + Rows("payment WHERE z_id IS NULL") + Rows("cash_entry WHERE z_id IS NULL") + Rows("pos_order"));
        Assert.Equal(_numbers.Count, Rows("document"));
        Assert.Equal(_shelf.Values.Sum(), Convert.ToInt64(One("SELECT SUM(m.change) FROM stock_move m JOIN product p ON p.id = m.product_id WHERE p.is_service = 0")));
    }
}
