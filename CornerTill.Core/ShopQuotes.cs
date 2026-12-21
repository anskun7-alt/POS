using System.Text.Json;

namespace CornerTill.Core;

public enum QuoteState { Open, Expired, Sold, Cancelled }

/// <summary>An offer written for a customer: what they would get and for how much. It never changes stock or money.</summary>
public class Quote
{
    public long Id { get; set; }
    public string Number { get; set; } = "";
    public long? CustomerId { get; set; }
    public string CustomerName { get; set; } = "";
    public DateTime? ValidUntil { get; set; }
    public string Note { get; set; } = "";
    public List<OrderItem> Items { get; set; } = [];
    public Discount Discount { get; set; }
    public bool TaxFree { get; set; }
    public long Subtotal { get; set; }
    public long DiscountTotal { get; set; }
    public long Tax { get; set; }
    public long Total { get; set; }
    public string UserName { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public long? SoldId { get; set; }
    public string SoldNumber { get; set; } = "";
    public bool Cancelled { get; set; }

    public OrderTotals Totals => OrderTotals.Of(Items, Discount, TaxFree);

    public QuoteState StateOn(DateTime now) => Cancelled ? QuoteState.Cancelled : SoldId != null ? QuoteState.Sold
        : ValidUntil is { } until && until.Date < now.Date ? QuoteState.Expired : QuoteState.Open;

    public string StateText(DateTime now) => StateOn(now) switch
    {
        QuoteState.Sold => "Sold, bill " + SoldNumber, QuoteState.Cancelled => "Cancelled", QuoteState.Expired => "Expired", _ => "Open",
    };
}

public sealed partial class Shop
{
    record QuoteBody(List<OrderItem> Items, Discount Discount, bool TaxFree);

    const string QuoteSelect = "SELECT q.*, COALESCE((SELECT d.number FROM document d WHERE d.id = q.sold_id), '') AS sold_number FROM quote q ";

    static Quote ReadQuote(Db.Row r)
    {
        var body = JsonSerializer.Deserialize<QuoteBody>(r.Text("items")) ?? new([], default, false);
        return new()
        {
            Id = r.Long("id"), Number = r.Text("number"), CustomerId = r.LongOrNull("customer_id"), CustomerName = r.Text("customer_name"),
            ValidUntil = r.Text("valid_until") == "" ? null : r.Time("valid_until"), Note = r.Text("note"), Items = body.Items, Discount = body.Discount, TaxFree = body.TaxFree,
            Subtotal = r.Long("subtotal"), DiscountTotal = r.Long("discount"), Tax = r.Long("tax"), Total = r.Long("total"), UserName = r.Text("user_name"),
            CreatedAt = r.Time("created_at"), SoldId = r.LongOrNull("sold_id"), SoldNumber = r.Text("sold_number"), Cancelled = r.Bool("cancelled"),
        };
    }

    /// <summary>Writes the sale on the screen down as a quotation. The sale itself is left as it is.</summary>
    public Quote SaveQuote(Order o, DateTime? validUntil = null, string note = "") => _db.InTransaction(() =>
    {
        var items = o.Items.Where(i => i.Counts).Select(i => i.Copy(1, Now)).ToList();
        if (items.Count == 0) throw new ShopException("Add the products to the sale first, then make the quotation.");
        if (validUntil is { } until && until.Date < Now.Date) throw new ShopException("The date it is valid until has already passed.");
        var taxFree = o.TaxFree || o.Customer?.TaxExempt == true;
        var t = OrderTotals.Of(items, o.Discount, taxFree, o.Whole);
        var seq = _db.Scalar("SELECT COALESCE(MAX(seq), 0) + 1 FROM quote");
        var number = $"QT-{seq:00000}";
        var id = _db.Insert("INSERT INTO quote (number, seq, customer_id, customer_name, valid_until, note, items, subtotal, discount, tax, total, user_name, created_at) " +
            "VALUES ($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,$13)",
            number, seq, o.Customer?.Id, o.Customer?.Name ?? "", validUntil == null ? "" : Day(validUntil), note.Trim(),
            JsonSerializer.Serialize(new QuoteBody(items, o.Discount, taxFree)), t.Subtotal, t.Discount, t.Tax, t.Total, CurrentUser.Name, Now);
        return QuoteById(id)!;
    });

    public Quote? QuoteById(long id) => _db.Query(QuoteSelect + "WHERE q.id = $1", ReadQuote, id).FirstOrDefault();

    /// <summary>Quotations made between two dates, newest first; the search looks at the number, the customer and the note.</summary>
    public List<Quote> Quotes(DateTime from, DateTime to, string search = "") => _db.Query(
        QuoteSelect + "WHERE q.created_at >= $1 AND q.created_at < $2 AND ($3 = '' OR q.number LIKE $4 ESCAPE '\\' OR q.customer_name LIKE $4 ESCAPE '\\' OR q.note LIKE $4 ESCAPE '\\') ORDER BY q.id DESC",
        ReadQuote, from.Date, to.Date.AddDays(1), search.Trim(), Like(search));

    /// <summary>A quotation that will not be sold. It stays on the list.</summary>
    public void CancelQuote(long id)
    {
        var q = QuoteById(id) ?? throw new ShopException("This quotation is not here.");
        if (q.SoldId != null) throw new ShopException($"This quotation was sold on bill {q.SoldNumber}. Make a refund instead.");
        _db.Run("UPDATE quote SET cancelled = 1 WHERE id = $1", id);
    }

    /// <summary>A new sale with the quotation's products at the quoted prices. Paying it marks the quotation sold.</summary>
    public Order OrderFromQuote(long id)
    {
        var q = QuoteById(id) ?? throw new ShopException("This quotation is not here.");
        if (q.Cancelled) throw new ShopException("This quotation was cancelled.");
        if (q.SoldId != null) throw new ShopException($"This quotation was already sold on bill {q.SoldNumber}.");
        var o = NewOrder();
        foreach (var i in q.Items)
        {
            var copy = i.Copy(1, Now);
            copy.PriceTyped = true; // the quoted price holds, whatever the offers say today
            o.Items.Add(copy);
        }
        (o.Discount, o.TaxFree, o.QuoteId) = (q.Discount, q.TaxFree, q.Id);
        if (q.CustomerId is { } c) o.Customer = CustomerById(c);
        return o;
    }

    void MarkQuoteSold(Order o, long doc)
    {
        if (o.QuoteId is { } q) _db.Run("UPDATE quote SET sold_id = $2 WHERE id = $1 AND sold_id IS NULL AND cancelled = 0", q, doc);
    }
}
