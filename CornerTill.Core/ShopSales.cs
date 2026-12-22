using System.Text.Json;

namespace CornerTill.Core;

public sealed partial class Shop
{
    // ------------------------------------------------------------- open orders

    public Order NewOrder() => new() { Service = Service.Start, UserName = CurrentUser.Name, CreatedAt = Now };

    string NextOrderNumber()
    {
        while (true)
        {
            var n = Number($"order.counter.{RegisterId}") + 1;
            Set($"order.counter.{RegisterId}", n.ToString());
            if (_db.Scalar("SELECT COUNT(*) FROM pos_order WHERE number = $1 AND register_id = $2", n.ToString(), RegisterId) == 0) return n.ToString();
        }
    }

    public void SetOrderNumber(Order o, string number)
    {
        number = Need(number, "Enter the order number.");
        if (number.Length > 20) throw new ShopException("The order number is too long.");
        if (_db.Scalar("SELECT COUNT(*) FROM pos_order WHERE number = $1 COLLATE NOCASE AND id <> $2 AND register_id = $3", number, o.Id, RegisterId) > 0)
            throw new ShopException($"Order {number} is already open. Find it under View open sales.");
        o.Number = number;
        if (o.Id != 0) _db.Run("UPDATE pos_order SET number = $2 WHERE id = $1", o.Id, number);
    }

    /// <summary>F9: the new items become a saved round and the sale can be opened again later.</summary>
    public void SaveOrder(Order o) => _db.InTransaction(() =>
    {
        if (!o.HasItems) throw new ShopException("There are no items to save.");
        var round = o.NextRound;
        if (o.Number == "") o.Number = NextOrderNumber();
        foreach (var i in o.Items.Where(i => i.State == ItemState.New)) { i.State = ItemState.Confirmed; i.Round = round; }
        WriteOrder(o);
        DropDraft();
        return 0;
    });

    void WriteOrder(Order o)
    {
        if (o.Id == 0)
            o.Id = _db.Insert("INSERT INTO pos_order (number, user_name, service, created_at, register_id) VALUES ($1,$2,$3,$4,$5)", o.Number, o.UserName, o.Service, Now, RegisterId);
        _db.Run("UPDATE pos_order SET number=$2, customer_id=$3, service=$4, discount_kind=$5, discount_value=$6, locked=$7, tax_free=$8, note=$9 WHERE id=$1",
            o.Id, o.Number, o.Customer?.Id, o.Service, o.Discount.Kind, o.Discount.Value, o.Locked, o.TaxFree, o.Note);
        _db.Run("DELETE FROM pos_order_item WHERE order_id = $1", o.Id);
        foreach (var i in o.Items)
            i.Id = _db.Insert("INSERT INTO pos_order_item (order_id, product_id, code, name, unit, allow_fraction, price_change, price, tax_rate, qty, " +
                "discount_kind, discount_value, comment, round, time, state, void_reason, contains, base_price, price_typed) VALUES ($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,$13,$14,$15,$16,$17,$18,$19,$20)",
                o.Id, i.ProductId, i.Code, i.Name, i.Unit, i.AllowFraction, i.PriceChangeAllowed, i.Price, i.TaxRate, i.Qty,
                i.Discount.Kind, i.Discount.Value, i.Comment, i.Round, i.Time, i.State, i.VoidReason, i.Contains, i.BasePrice, i.PriceTyped);
    }

    public List<OpenOrderInfo> OpenOrders() => Held("ORDER BY o.created_at");

    /// <summary>The sales that were put on hold last, without the one that is on the screen.</summary>
    public List<OpenOrderInfo> LastHeld(int most, long except = 0) => Held("WHERE o.id <> $1 ORDER BY o.created_at DESC, o.id DESC LIMIT $2", except, most);

    List<OpenOrderInfo> Held(string which, params object?[] args) => _db.Query("SELECT o.id, g.name FROM pos_order o JOIN register g ON g.id = o.register_id " + which,
        r => (Id: r.Long("id"), Register: r.Text("name")), args).Select(x =>
    {
        var o = LoadOrder(x.Id);
        return new OpenOrderInfo
        {
            Id = x.Id, RegisterName = x.Register, Number = o.Number, UserName = o.UserName, CustomerName = o.Customer?.Name ?? "", Phone = o.Customer?.Phone ?? "", Note = o.Note, CreatedAt = o.CreatedAt,
            Items = o.Items.Count(i => i.Counts), Total = o.Totals.Total, Locked = o.Locked,
        };
    }).ToList();

    public Order LoadOrder(long id)
    {
        var o = _db.Query("SELECT * FROM pos_order WHERE id = $1", r => new Order
        {
            Id = id, Number = r.Text("number"), UserName = r.Text("user_name"), Service = (ServiceType)r.Int("service"),
            Discount = new((DiscountKind)r.Int("discount_kind"), r.Long("discount_value")), Locked = r.Bool("locked"),
            TaxFree = r.Bool("tax_free"), CreatedAt = r.Time("created_at"), Note = r.Text("note"),
        }, id).FirstOrDefault() ?? throw new ShopException("This sale is no longer open.");
        var customer = _db.Scalar("SELECT customer_id FROM pos_order WHERE id = $1", id);
        if (customer != 0) o.Customer = CustomerById(customer);
        o.Items.AddRange(_db.Query("SELECT * FROM pos_order_item WHERE order_id = $1 ORDER BY id", r => new OrderItem
        {
            Id = r.Long("id"), ProductId = r.Long("product_id"), Code = r.Text("code"), Name = r.Text("name"), Unit = r.Text("unit"), Contains = r.Long("contains"),
            AllowFraction = r.Bool("allow_fraction"), PriceChangeAllowed = r.Bool("price_change"), Price = r.Long("price"), TaxRate = r.Long("tax_rate"),
            Qty = r.Long("qty"), Discount = new((DiscountKind)r.Int("discount_kind"), r.Long("discount_value")), Comment = r.Text("comment"),
            Round = r.Int("round"), Time = r.Time("time"), State = (ItemState)r.Int("state"), VoidReason = r.Text("void_reason"),
            BasePrice = r.Long("base_price"), PriceTyped = r.Bool("price_typed"),
        }, id));
        Prepare(o);
        return o;
    }

    /// <summary>The name of a sale on hold. "" = none.</summary>
    public void SetNote(Order o, string note)
    {
        note = note.Trim();
        if (note.Length > 60) throw new ShopException("Keep the name under 60 letters.");
        o.Note = note;
        if (o.Id != 0) _db.Run("UPDATE pos_order SET note = $2 WHERE id = $1", o.Id, note);
    }

    public void SetLocked(Order o, bool locked)
    {
        if (locked) { if (!o.HasItems) throw new ShopException("There are no items to lock."); if (o.NewItems > 0 || o.Id == 0) SaveOrder(o); }
        o.Locked = locked;
        if (o.Id != 0) _db.Run("UPDATE pos_order SET locked = $2 WHERE id = $1", o.Id, locked);
    }

    public bool VoidNeedsReason(OrderItem i) => i.State == ItemState.Confirmed && Flag("void.requireReason");

    /// <summary>A new item is simply taken off; a saved one stays on the order, struck through, with its reason.</summary>
    public void VoidItem(Order o, OrderItem item, string reason) => _db.InTransaction(() =>
    {
        o.NotLocked();
        if (item.State == ItemState.Voided) throw new ShopException("This item is already voided.");
        if (VoidNeedsReason(item)) reason = Need(reason, "Enter the void reason.");
        var wasNew = item.State == ItemState.New;
        if (!wasNew || Flag("void.trackNew")) LogVoid(o, item, reason);
        if (wasNew) { o.Items.Remove(item); return 0; }
        item.State = ItemState.Voided;
        item.VoidReason = reason;
        return _db.Run("UPDATE pos_order_item SET state = $2, void_reason = $3 WHERE id = $1", item.Id, item.State, reason);
    });

    void LogVoid(Order o, OrderItem i, string reason) =>
        _db.Run("INSERT INTO void_log (order_number, name, qty, amount, reason, user_name, created_at, register_id) VALUES ($1,$2,$3,$4,$5,$6,$7,$8)",
            o.Number, i.NameAndPack, i.Qty, i.Total, reason, CurrentUser.Name, Now, RegisterId);

    public bool VoidOrderNeedsReason(Order o) => o.Items.Any(i => i.Counts && VoidNeedsReason(i));

    public void VoidOrder(Order o, string reason) => _db.InTransaction(() =>
    {
        o.NotLocked();
        if (VoidOrderNeedsReason(o)) reason = Need(reason, "Enter the void reason.");
        foreach (var i in o.Items.Where(i => i.State == ItemState.Confirmed || (i.State == ItemState.New && Flag("void.trackNew")))) LogVoid(o, i, reason);
        RemoveOrder(o.Id);
        DropDraft();
        return 0;
    });

    void RemoveOrder(long id)
    {
        _db.Run("DELETE FROM pos_order_item WHERE order_id = $1", id);
        _db.Run("DELETE FROM pos_order WHERE id = $1", id);
    }

    /// <summary>Moves saved items to another open sale, or to a new one when <paramref name="target"/> is null.</summary>
    public Order Transfer(Order from, IReadOnlyCollection<OrderItem> items, long? target) => _db.InTransaction(() =>
    {
        from.NotLocked();
        var moving = from.Items.Where(i => items.Contains(i) && i.Counts).ToList();
        if (moving.Count == 0) throw new ShopException("Choose the items to move.");
        if (target == from.Id && target != 0) throw new ShopException("Choose another order.");
        var to = target is { } id ? LoadOrder(id) : NewOrder();
        to.NotLocked();
        if (from.NewItems > 0 || from.Id == 0) SaveOrder(from);
        var round = to.NextRound;
        foreach (var i in moving) { from.Items.Remove(i); i.Round = round; to.Items.Add(i); }
        if (to.Number == "") to.Number = NextOrderNumber();
        WriteOrder(to);
        if (from.HasItems) WriteOrder(from); else RemoveOrder(from.Id);
        return to;
    });

    // ------------------------------------------------------------------ payment

    /// <summary>
    /// Closes the sale: document, lines and payments are written together or not at all.
    /// With <paramref name="rounds"/> only those rounds are paid and the rest stays open.
    /// </summary>
    public SaleDocument Checkout(Order o, IReadOnlyList<PaymentPart> parts, long tendered = 0, ICollection<int>? rounds = null) => _db.InTransaction(() =>
    {
        var part = rounds != null && o.Rounds.Any(r => !rounds.Contains(r));
        if (part && o.Discount.Kind == DiscountKind.Fixed && o.Discount.IsSet)
            throw new ShopException("A fixed cart discount cannot be shared over rounds. Use a percent discount or pay the whole order.");
        if (part && (o.NewItems > 0 || o.Id == 0)) SaveOrder(o);
        var items = o.Items.Where(i => i.Counts && (!part || rounds!.Contains(i.Round))).ToList();
        if (items.Count == 0) throw new ShopException("There are no items to pay.");
        CheckStock(items);
        Prepare(o, items);
        var totals = OrderTotals.Of(items, o.Discount, o.TaxFree || o.Customer?.TaxExempt == true, o.Whole);
        if (parts.Count == 0) throw new ShopException("Choose a payment type.");
        if (parts.Any(p => p.Amount < 0 || (p.Amount == 0 && totals.Total > 0))) throw new ShopException("Every payment needs an amount.");
        if (parts.Sum(p => p.Amount) != totals.Total) throw new ShopException("The payments do not add up to the total.");
        if (parts.FirstOrDefault(p => p.Type.CustomerRequired) is { } needs && o.Customer == null)
            throw new ShopException($"Choose a customer first. \"{needs.Type.Name}\" needs one.");
        var change = Math.Max(0, tendered - totals.Total);
        if (change > 0 && !parts.Any(p => p.Type.ChangeAllowed))
            throw new ShopException($"Change is not allowed for \"{parts[0].Type.Name}\". The paid amount must equal the total.");
        if (o.Number == "") o.Number = NextOrderNumber();
        var doc = AddDocument(false, o.Number, o.Service, o.Customer?.Id, o.Customer?.Name ?? "", totals, Math.Max(tendered, totals.Total), change, null, "");
        foreach (var l in totals.Lines)
            AddLine(doc, l.Item.ProductId, l.Item.Code, l.Item.Name, l.Item.Unit, l.Item.Price, l.Item.Qty, l.Discount, l.Tax, l.Total, l.Item.Comment, null, l.Item.Contains, l.Tax == 0 ? 0 : l.Item.TaxRate, l.Item.Discount.IsSet || l.Item.OfferOff == 0 ? "" : l.Item.OfferName);
        PointsOfSale(doc, o, parts, totals.Total);
        MarkQuoteSold(o, doc);
        foreach (var p in parts) AddPayment(doc, p.Type, p.Type.Name, p.Amount, p.Type.MarkAsPaid, 0);
        if (part)
        {
            foreach (var i in items) o.Items.Remove(i);
            WriteOrder(o);
        }
        else if (o.Id != 0) RemoveOrder(o.Id);
        DropDraft();
        return Document(doc)!;
    });

    long AddDocument(bool refund, string orderNo, ServiceType service, long? customer, string customerName, OrderTotals t,
        long tendered, long change, long? refundOf, string note)
    {
        var at = Now;
        var seq = _db.Scalar("SELECT COALESCE(MAX(seq), 0) + 1 FROM document WHERE year = $1 AND is_refund = $2 AND register_id = $3", at.Year, refund, RegisterId);
        var bill = NextBill(Setting("bill.format"), refund, at);
        return _db.Insert("INSERT INTO document (is_refund, number, year, seq, order_number, service, user_name, customer_id, customer_name, " +
            "before_discount, discount, subtotal, tax, total, tendered, change_due, refund_of, note, created_at, user_id, register_id, bill_key, bill_count) " +
            "VALUES ($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,$13,$14,$15,$16,$17,$18,$19,$20,$21,$22,$23)",
            refund, bill.Number, at.Year, seq, orderNo, service, CurrentUser.Name, customer, customerName,
            t.BeforeDiscount, t.Discount, t.Subtotal, t.Tax, t.Total, tendered, change, refundOf, note, at, CurrentUser.Id, RegisterId, bill.Key, bill.Count);
    }

    void AddLine(long doc, long? product, string code, string name, string unit, long price, long qty, long discount, long tax, long total, string comment, long? of, long contains, long taxRate, string offer)
    {
        var id = _db.Insert("INSERT INTO document_item (document_id, product_id, code, name, unit, group_name, price, qty, discount, tax, total, cost, comment, refund_of, contains, tax_rate, offer) " +
            "VALUES ($1,$2,$3,$4,$5,COALESCE((SELECT g.name FROM product p JOIN product_group g ON g.id = p.group_id WHERE p.id = $2), ''), " +
            "$6,$7,$8,$9,$10,COALESCE((SELECT CAST(ROUND(SUM(c.cost * x.qty) / 1000.0) AS INTEGER) FROM product_part x JOIN product c ON c.id = x.part_id WHERE x.product_id = $2), " +
            "(SELECT CAST(ROUND(cost * $13 / 1000.0) AS INTEGER) FROM product WHERE id = $2), 0),$11,$12,$13,$14,$15)",
            doc, product, code, name, unit, price, qty, discount, tax, total, comment, of, contains, taxRate, offer);
        // What was in a deal on the day it was sold; a return brings back the same things.
        if (of == null) _db.Run("INSERT INTO document_item_part (item_id, product_id, qty, cost) SELECT $1, x.part_id, x.qty, c.cost FROM product_part x JOIN product c ON c.id = x.part_id WHERE x.product_id = $2", id, product);
        else _db.Run("INSERT INTO document_item_part (item_id, product_id, qty, cost) SELECT $1, product_id, qty, cost FROM document_item_part WHERE item_id = $2", id, of);
    }

    /// <param name="collected">0 = with the sale, 1 = a credit paid later, 2 = a refund taken off what is owed.</param>
    void AddPayment(long doc, PaymentType type, string name, long amount, bool paid, int collected) =>
        _db.Run("INSERT INTO payment (document_id, payment_type_id, name, amount, is_paid, collected, user_name, created_at, register_id) VALUES ($1,$2,$3,$4,$5,$6,$7,$8,$9)",
            doc, type.Id, name, amount, paid, collected, CurrentUser.Name, Now, RegisterId);

    // ---------------------------------------------------------------- documents

    const string DocumentSelect = "SELECT d.*, (SELECT g.name FROM register g WHERE g.id = d.register_id) AS register_name, (SELECT number FROM document o WHERE o.id = d.refund_of) AS refund_number, " +
        "COALESCE((SELECT SUM(amount) FROM payment p WHERE p.document_id = d.id AND p.is_paid = 1), 0) AS paid, " +
        "(SELECT GROUP_CONCAT(name, ' + ') FROM payment p WHERE p.document_id = d.id AND p.collected = 0) AS pay_names FROM document d ";

    static SaleDocument ReadDocument(Db.Row r) => new()
    {
        Id = r.Long("id"), IsRefund = r.Bool("is_refund"), RegisterName = r.Text("register_name"), Number = r.Text("number"), OrderNumber = r.Text("order_number"),
        Service = (ServiceType)r.Int("service"), UserName = r.Text("user_name"), CustomerId = r.LongOrNull("customer_id"),
        CustomerName = r.Text("customer_name"), BeforeDiscount = r.Long("before_discount"), Discount = r.Long("discount"),
        Subtotal = r.Long("subtotal"), Tax = r.Long("tax"), Total = r.Long("total"), Paid = r.Long("paid"), Tendered = r.Long("tendered"),
        Change = r.Long("change_due"), Payments = r.Text("pay_names"), RefundOf = r.Text("refund_number"), Note = r.Text("note"), CreatedAt = r.Time("created_at"),
    };

    public List<SaleDocument> Documents(DateTime from, DateTime to, string search = "", long register = 0) => _db.Query(DocumentSelect +
        "WHERE d.created_at >= $1 AND d.created_at < $2 AND ($5 = 0 OR d.register_id = $5) AND ($3 = '' OR d.number LIKE $4 ESCAPE '\\' OR d.order_number LIKE $4 ESCAPE '\\' " +
        "OR d.customer_name LIKE $4 ESCAPE '\\') ORDER BY d.id DESC", ReadDocument, from.Date, to.Date.AddDays(1), search.Trim(), Like(search), register);

    public SaleDocument? Document(long id) => _db.Query(DocumentSelect + "WHERE d.id = $1", ReadDocument, id).FirstOrDefault();

    /// <summary>The barcode at the foot of a receipt: 99, the till, the year, the number, a check digit.</summary>
    public string ReceiptCode(SaleDocument d)
    {
        var (till, year, seq) = _db.Query("SELECT register_id, year, seq FROM document WHERE id = $1", r => (r.Long("register_id"), r.Long("year"), r.Long("seq")), d.Id).First();
        return d.IsRefund || till > 99 || seq > 999_999 ? "" : Ean13.WithCheck($"99{till:00}{year % 100:00}{seq:000000}");
    }

    static bool IsReceiptCode(string s) => s.StartsWith("99") && Ean13.IsValid(s);

    /// <summary>A scanned receipt, or null when the code is something else.</summary>
    public SaleDocument? SaleByReceiptCode(string code) => !IsReceiptCode(code) ? null :
        _db.Query(DocumentSelect + "WHERE d.register_id = $1 AND d.year % 100 = $2 AND d.seq = $3 AND d.is_refund = 0", ReadDocument,
            long.Parse(code[2..4]), long.Parse(code[4..6]), long.Parse(code[6..12])).FirstOrDefault();

    /// <summary>For a return: the bill by its number or barcode, or by who bought it or what was bought. Newest first.</summary>
    public List<FoundBill> FindBills(string search, int most = 60)
    {
        search = search.Trim();
        var exact = search == "" ? null : FindSale(search);
        var found = exact != null ? [exact] : _db.Query(DocumentSelect + "WHERE d.is_refund = 0 AND ($1 = '' OR d.number LIKE $2 ESCAPE '\\' OR d.customer_name LIKE $2 ESCAPE '\\' " +
            "OR d.customer_id IN (SELECT id FROM customer WHERE phone LIKE $2 ESCAPE '\\') OR d.id IN (SELECT document_id FROM document_item WHERE name LIKE $2 ESCAPE '\\')) ORDER BY d.id DESC LIMIT $3",
            ReadDocument, search, Like(search), most);
        return found.Select(d => new FoundBill(d, string.Join(", ", Lines(d.Id).Select(l => $"{Money.FormatQty(l.Qty)} {l.NameAndPack}")), ReturnedOf(d.Id))).ToList();
    }

    long ReturnedOf(long sale) => _db.Scalar("SELECT COALESCE(SUM(total), 0) FROM document WHERE refund_of = $1", sale);

    /// <summary>How a bill was paid, one row for each payment. On a refund: how it was given back.</summary>
    public List<NameAmount> Tenders(long document) => _db.Query("SELECT name, amount FROM payment WHERE document_id = $1 AND (collected = 0 OR (SELECT is_refund FROM document WHERE id = $1) = 1) ORDER BY id",
        r => new NameAmount(r.Text("name"), r.Long("amount")), document);

    /// <summary>A refund and a sale on credit are signed by the customer on the shop's copy.</summary>
    public static bool NeedsSignature(SaleDocument d) => d.IsRefund || !d.IsPaid;

    /// <summary>The papers that come out when "Print" is pressed. A single paper needs no heading.</summary>
    public List<ReceiptCopy> ReceiptCopies(SaleDocument d) =>
        Flag(d.IsRefund ? "receipt.shopCopy.refund" : d.IsPaid ? "receipt.shopCopy.sale" : "receipt.shopCopy.credit") ? [ReceiptCopy.Customer, ReceiptCopy.Shop] : [ReceiptCopy.None];

    /// <summary>"GST 17%" when a tax with that rate is on the list, else just "Tax 17%".</summary>
    public string TaxName(long rate)
    {
        var percent = new Tax { Rate = rate }.RateText;
        return rate == 0 ? "Tax" : Taxes().Where(t => t.Rate == rate).ToList() is [var one] ? $"{one.Name} {percent}" : "Tax " + percent;
    }

    /// <summary>Takes the full number, the receipt's barcode, or just its counter ("12" = bill 12 of today, or of this month or year, as the numbers count).</summary>
    public SaleDocument? FindSale(string number)
    {
        number = number.Trim();
        if (IsReceiptCode(number)) return SaleByReceiptCode(number);
        if (_db.Query(DocumentSelect + "WHERE d.number = $1 COLLATE NOCASE AND d.is_refund = 0", ReadDocument, number).FirstOrDefault() is { } exact) return exact;
        if (number.Length is 0 or > 8 || !number.All(char.IsAsciiDigit)) return null;
        return _db.Query(DocumentSelect + "WHERE d.bill_key = $1 AND d.bill_count = $2 AND d.is_refund = 0", ReadDocument, BillFormat.Key(Setting("bill.format"), Now, RegisterId), long.Parse(number)).FirstOrDefault();
    }

    public List<SaleLine> Lines(long document) => _db.Query(
        "SELECT i.*, COALESCE((SELECT SUM(qty) FROM document_item r WHERE r.refund_of = i.id), 0) AS refunded FROM document_item i WHERE document_id = $1 ORDER BY id",
        r => new SaleLine
        {
            Id = r.Long("id"), ProductId = r.LongOrNull("product_id"), Code = r.Text("code"), Name = r.Text("name"), Unit = r.Text("unit"), Contains = r.Long("contains"),
            Price = r.Long("price"), Qty = r.Long("qty"), Discount = r.Long("discount"), Tax = r.Long("tax"), TaxRate = r.Long("tax_rate"), Total = r.Long("total"),
            Comment = r.Text("comment"), Offer = r.Text("offer"), Refunded = r.Long("refunded"),
        }, document);

    /// <summary>
    /// What giving back these quantities would mean (line id → how many; null = all that is left). Nothing is saved.
    /// The prices, discounts and taxes are those of the day of the sale.
    /// </summary>
    public RefundPlan PlanRefund(long sale, IReadOnlyDictionary<long, long>? quantities = null)
    {
        var doc = Document(sale) ?? throw new ShopException("The sale was not found.");
        if (doc.IsRefund) throw new ShopException("A refund cannot be refunded.");
        var back = new List<RefundLine>();
        foreach (var l in Lines(sale))
        {
            var left = l.Left;
            var q = quantities == null ? left : quantities.GetValueOrDefault(l.Id);
            if (q < 0 || q > left) throw new ShopException($"Only {Money.FormatQty(left)} of {l.Name} can be refunded.");
            if (l.Contains != Money.One && q % Money.One != 0) throw new ShopException($"A {l.Unit} comes back in whole numbers only.");
            if (q == 0) continue;
            // The last part takes what is left, so parts always add up to the sale.
            var done = _db.Query("SELECT COALESCE(SUM(total),0) AS t, COALESCE(SUM(tax),0) AS x, COALESCE(SUM(discount),0) AS d FROM document_item WHERE refund_of = $1",
                r => (T: r.Long("t"), X: r.Long("x"), D: r.Long("d")), l.Id).First();
            long Share(long whole, long used) => q == left ? whole - used : Money.Round(whole * (decimal)q / l.Qty);
            var total = Share(l.Total, done.T);
            back.Add(new(l, q, total + Share(l.Discount, done.D), Share(l.Tax, done.X), total));
        }
        return new(doc, back, _db.Scalar("SELECT COALESCE(SUM(amount), 0) FROM payment WHERE document_id = $1 AND is_paid = 1 AND collected < 2", sale), ReturnedOf(sale), PaidWithPoints(sale));
    }

    /// <summary>
    /// Gives back all that is left of a sale, or only the quantities given (line id → how many).
    /// What is still owed on the sale is cancelled first; only the rest is paid out.
    /// </summary>
    /// <param name="loss">Expired, Spoiled or Damaged: the products do not go back on the shelf. "" = they do. null = as the reason says.</param>
    public SaleDocument Refund(long sale, PaymentType payOut, string reason, IReadOnlyDictionary<long, long>? quantities = null, string? loss = null) => _db.InTransaction(() =>
    {
        var plan = PlanRefund(sale, quantities);
        var (doc, back) = (plan.Sale, plan.Lines);
        if (back.Count == 0) throw new ShopException(Lines(sale).Any(l => l.Left > 0) ? "Choose what is coming back." : "Everything on this bill was returned already.");
        reason = Need(reason, "Enter the reason for the refund.");
        var (sumTotal, tax, gross, offBalance) = (plan.Total, plan.Tax, plan.Gross, plan.OffBalance);
        var id = AddDocument(true, doc.OrderNumber, doc.Service, doc.CustomerId, doc.CustomerName,
            new(gross, gross - sumTotal, sumTotal - tax, tax, sumTotal, []), sumTotal, 0, sale, reason);
        foreach (var b in back)
            AddLine(id, b.Line.ProductId, b.Line.Code, b.Line.Name, b.Line.Unit, b.Line.Price, b.Qty, b.Gross - b.Total, b.Tax, b.Total, b.Line.Comment, b.Line.Id, b.Line.Contains, b.Line.TaxRate, b.Line.Offer);
        if (offBalance > 0)
        {
            var credit = PaymentTypes().First(p => p.Id == _db.Scalar("SELECT payment_type_id FROM payment WHERE document_id = $1 AND is_paid = 0", sale));
            AddPayment(sale, credit, "Refund " + Document(id)!.Number, offBalance, true, 2);
            AddPayment(id, credit, "Off the balance", offBalance, true, 2);
        }
        if (plan.InPoints > 0)
            AddPayment(id, new() { Id = _db.Scalar("SELECT id FROM payment_type WHERE code = $1", PointsCode) }, "Loyalty points", plan.InPoints, true, 0);
        if (plan.InMoney > 0)
        {
            if (!payOut.MarkAsPaid || payOut.IsPoints) throw new ShopException("Choose how the money is given back: cash, card or bank.");
            AddPayment(id, payOut, payOut.Name, plan.InMoney, true, 0);
        }
        PointsOfRefund(id, doc);
        if ((loss ?? LossReason.OfReturn(reason)) is { Length: > 0 } bad) LoseReturn(id, bad);
        return Document(id)!;
    });

    // ------------------------------------------------------------------- credit

    public List<SaleDocument> Unpaid(long? customer = null) => _db.Query(DocumentSelect +
        "WHERE d.is_refund = 0 AND d.total > COALESCE((SELECT SUM(amount) FROM payment p WHERE p.document_id = d.id AND p.is_paid = 1), 0) " +
        "AND ($1 IS NULL OR d.customer_id = $1) ORDER BY d.id", ReadDocument, customer);

    public long Owed(long customer) => Unpaid(customer).Sum(d => d.Owed);

    public void CollectCredit(long document, PaymentType type, long amount)
    {
        var d = Document(document) ?? throw new ShopException("The sale was not found.");
        if (!type.MarkAsPaid || type.IsPoints) throw new ShopException("Choose how the money came in: cash, card or bank.");
        if (amount <= 0) throw new ShopException("Enter the amount.");
        if (amount > d.Owed) throw new ShopException($"Only {Money.Format(d.Owed)} is owed on this sale.");
        AddPayment(document, type, type.Name, amount, true, 1);
    }

    // --------------------------------------------------------------------- cash

    public void AddCash(bool isIn, long amount, string reason)
    {
        if (amount <= 0) throw new ShopException("Enter the amount.");
        _db.Run("INSERT INTO cash_entry (is_in, amount, reason, user_name, created_at, register_id) VALUES ($1,$2,$3,$4,$5,$6)", isIn, amount, reason.Trim(), CurrentUser.Name, Now, RegisterId);
    }

    /// <summary>On this till, since its last end of day.</summary>
    public List<CashEntry> CashEntries() => _db.Query($"SELECT * FROM cash_entry WHERE z_id IS NULL AND register_id = {RegisterId} ORDER BY id DESC", r => new CashEntry
    {
        Id = r.Long("id"), IsIn = r.Bool("is_in"), Amount = r.Long("amount"), Reason = r.Text("reason"), UserName = r.Text("user_name"), CreatedAt = r.Time("created_at"),
    });

    // --------------------------------------------------------------- end of day

    /// <summary>What the Z report would say now. Nothing is saved.</summary>
    public ZReport PreviewDay()
    {
        var z = new ZReport { CreatedAt = Now, UserName = CurrentUser.Name, RegisterName = Register.Name, Number = _db.Scalar("SELECT COALESCE(MAX(seq), 0) + 1 FROM z_report WHERE register_id = $1", RegisterId) };
        (z.Sales, z.SalesTotal, z.Discount, z.Tax) = Sum(false);
        long rDiscount, rTax;
        (z.Refunds, z.RefundTotal, rDiscount, rTax) = Sum(true);
        z.Discount -= rDiscount;
        z.Tax -= rTax;
        z.CashIn = _db.Scalar($"SELECT SUM(amount) FROM cash_entry WHERE z_id IS NULL AND register_id = {RegisterId} AND is_in = 1");
        z.CashOut = _db.Scalar($"SELECT SUM(amount) FROM cash_entry WHERE z_id IS NULL AND register_id = {RegisterId} AND is_in = 0");
        z.CreditCollected = _db.Scalar($"SELECT SUM(amount) FROM payment WHERE z_id IS NULL AND register_id = {RegisterId} AND collected = 1");
        z.Tenders = _db.Query("SELECT t.name, SUM(CASE WHEN d.is_refund = 1 THEN -p.amount ELSE p.amount END) AS a, COUNT(*) AS n FROM payment p " +
            $"JOIN document d ON d.id = p.document_id JOIN payment_type t ON t.id = p.payment_type_id WHERE p.z_id IS NULL AND p.register_id = {RegisterId} AND {Tender} GROUP BY t.id ORDER BY t.position",
            r => new NameAmount(r.Text("name"), r.Long("a"), 0, r.Int("n")));
        z.Users = _db.Query($"SELECT {Seller} AS k, SUM({Sign} * d.total) AS a, COUNT(*) AS n FROM document d WHERE d.z_id IS NULL AND d.register_id = {RegisterId} GROUP BY k ORDER BY a DESC",
            r => new NameAmount(r.Text("k"), r.Long("a"), 0, r.Int("n")));
        z.CashInDrawer = z.CashIn - z.CashOut + _db.Scalar("SELECT SUM(CASE WHEN d.is_refund = 1 THEN -p.amount ELSE p.amount END) FROM payment p " +
            $"JOIN document d ON d.id = p.document_id JOIN payment_type t ON t.id = p.payment_type_id WHERE p.z_id IS NULL AND p.register_id = {RegisterId} AND p.collected < 2 AND t.change_allowed = 1");
        var cash = CashNow();
        z.CashSales = cash.Where(m => m.Kind == CashKind.Sale).Sum(m => m.Amount);
        z.CashRefunds = -cash.Where(m => m.Kind == CashKind.Refund).Sum(m => m.Amount);
        z.CashCollected = cash.Where(m => m.Kind == CashKind.Collected).Sum(m => m.Amount);
        var first = _db.Query($"SELECT MIN(created_at) AS t FROM document WHERE z_id IS NULL AND register_id = {RegisterId}", r => r.Time("t")).First();
        z.From = first == DateTime.MinValue ? Now : first;
        return z;

        (int, long, long, long) Sum(bool refund) => _db.Query($"SELECT COUNT(*) AS n, SUM(total) AS t, SUM(discount) AS d, SUM(tax) AS x FROM document WHERE z_id IS NULL AND register_id = {RegisterId} AND is_refund = $1",
            r => (r.Int("n"), r.Long("t"), r.Long("d"), r.Long("x")), refund).First();
    }

    public ZReport CloseDay() => _db.InTransaction(() =>
    {
        if (_db.Scalar("SELECT COUNT(*) FROM pos_order WHERE register_id = $1", RegisterId) is > 0 and var open)
            throw new ShopException($"{open} sale(s) are still open. Close them before closing the day.");
        var z = PreviewDay();
        if (z.Sales + z.Refunds == 0 && z.CashIn + z.CashOut + z.CreditCollected == 0) throw new ShopException("There is nothing to close yet.");
        z.Id = _db.Insert("INSERT INTO z_report (number, created_at, user_name, body, seq, register_id) VALUES ((SELECT COALESCE(MAX(number), 0) + 1 FROM z_report),$1,$2,$3,$4,$5)",
            z.CreatedAt, z.UserName, JsonSerializer.Serialize(z), z.Number, RegisterId);
        foreach (var t in new[] { "document", "payment", "cash_entry" }) _db.Run($"UPDATE {t} SET z_id = $1 WHERE z_id IS NULL AND register_id = {RegisterId}", z.Id);
        if (Flag("order.resetOnClose")) Set($"order.counter.{RegisterId}", "0");
        Note("Day", "Day closed", $"Z report {z.Number}");
        return z;
    });

    public List<ZReport> ZReports() => _db.Query("SELECT id, body FROM z_report ORDER BY id DESC", r =>
    {
        var z = JsonSerializer.Deserialize<ZReport>(r.Text("body"))!;
        z.Id = r.Long("id");
        return z;
    });

    // ------------------------------------------------------------------ reports

    const string Sign = "(CASE WHEN d.is_refund = 1 THEN -1 ELSE 1 END)";

    /// <summary>The seller under today's name. The bill itself keeps the name it was printed with.</summary>
    const string Seller = "COALESCE((SELECT u.name FROM user u WHERE u.id = d.user_id), d.user_name)";

    List<NameAmount> Group(string key, string amount, string join, DateTime from, DateTime to, string order = "a DESC", string qty = "0") => _db.Query(
        $"SELECT {key} AS k, SUM({Sign} * {amount}) AS a, SUM({Sign} * {qty}) AS q, COUNT(DISTINCT d.id) AS n FROM document d {join} " +
        $"WHERE d.created_at >= $1 AND d.created_at < $2 GROUP BY k ORDER BY {order}",
        r => new NameAmount(r.Text("k"), r.Long("a"), r.Long("q"), r.Int("n")), from.Date, to.Date.AddDays(1));

    const string Items = "JOIN document_item i ON i.document_id = d.id";
    public List<NameAmount> ByProduct(DateTime from, DateTime to) => Group("i.name", "i.total", Items, from, to, qty: "(i.qty * i.contains / 1000)");
    public List<NameAmount> ByGroup(DateTime from, DateTime to) => Group("CASE WHEN i.group_name = '' THEN '(no group)' ELSE i.group_name END", "i.total", Items, from, to, qty: "(i.qty * i.contains / 1000)");
    public List<NameAmount> ByCustomer(DateTime from, DateTime to) => Group("CASE WHEN d.customer_name = '' THEN '(no customer)' ELSE d.customer_name END", "d.total", "", from, to);
    public List<NameAmount> ByUser(DateTime from, DateTime to) => Group(Seller, "d.total", "", from, to);
    /// <summary>
    /// How a bill was paid, and how a refund was given back. A refund that came off what the customer owed is given back "on credit":
    /// without it the credit of the day would stay as high as if nothing had come back, and the payment types would not add up to the sales.
    /// </summary>
    const string Tender = "(p.collected = 0 OR (p.collected = 2 AND d.is_refund = 1))";

    /// <summary>After refunds. What came off a debt counts under the name the debt was written with.</summary>
    public List<NameAmount> ByPayment(DateTime from, DateTime to) => Group(
        "CASE WHEN p.collected = 2 THEN COALESCE((SELECT c.name FROM payment c WHERE c.document_id = d.refund_of AND c.is_paid = 0), (SELECT t.name FROM payment_type t WHERE t.id = p.payment_type_id), p.name) ELSE p.name END",
        "p.amount", $"JOIN payment p ON p.document_id = d.id AND {Tender}", from, to);
    public List<NameAmount> ByService(DateTime from, DateTime to) => Group("CASE d.service WHEN 1 THEN 'Dine in' ELSE 'Takeaway' END", "d.total", "", from, to);
    public List<NameAmount> ByDay(DateTime from, DateTime to) => Group("substr(d.created_at, 1, 10)", "d.total", "", from, to, "k");
    public List<NameAmount> ByHour(DateTime from, DateTime to) => Group("substr(d.created_at, 12, 2)", "d.total", "", from, to, "k");
    public List<NameAmount> ByMonth(int year) => Group("substr(d.created_at, 6, 2)", "d.total", "", new(year, 1, 1), new(year, 12, 31), "k");

    public List<string[]> Voids(DateTime from, DateTime to) => _db.Query("SELECT * FROM void_log WHERE created_at >= $1 AND created_at < $2 ORDER BY id DESC", r => new[]
    {
        r.Time("created_at").ToString("dd-MM-yyyy HH:mm"), r.Text("order_number"), r.Text("name"), Money.FormatQty(r.Long("qty")),
        Money.Format(r.Long("amount")), r.Text("reason"), r.Text("user_name"),
    }, from.Date, to.Date.AddDays(1));
}
