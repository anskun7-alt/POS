namespace CornerTill.Core;

public class Unit
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public bool AllowFraction { get; set; }
    public bool Enabled { get; set; } = true;
    public override string ToString() => Name;
}

public class Tax
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Code { get; set; } = "";
    /// <summary>Hundredths of a percent: 16% = 1600.</summary>
    public long Rate { get; set; }
    public bool Enabled { get; set; } = true;
    public string RateText => (Rate / 100m).ToString("0.##") + "%";
    public override string ToString() => $"{Name} ({RateText})";
}

public class ProductGroup
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public long? ParentId { get; set; }
    public string Color { get; set; } = "";
    /// <summary>Its products are printed on the kitchen ticket, when there is a kitchen printer.</summary>
    public bool Kitchen { get; set; } = true;
    public override string ToString() => Name;
}

/// <summary>
/// A bigger way one product is bought or sold. "Carton" alone says nothing: a carton of toffee may hold 48 and a carton
/// of ghee 12, so the size belongs to the product. One product can have several, also two cartons of different sizes.
/// </summary>
public class ProductPack
{
    public long UnitId { get; set; }
    public string UnitName { get; set; } = "";
    /// <summary>How many of the product's own unit are inside, thousandths.</summary>
    public long Contains { get; set; }
    /// <summary>Same kind of price as the product's. 0 = as many times the single price.</summary>
    public long Price { get; set; }
    public string Barcode { get; set; } = "";
    public string Label => $"{UnitName} of {Money.FormatQty(Contains)}";
    public override string ToString() => Label;
}

public class Product
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Code { get; set; } = "";
    public List<string> Barcodes { get; set; } = [];
    public long? GroupId { get; set; }
    public string GroupName { get; set; } = "";
    public long? UnitId { get; set; }
    public string UnitName { get; set; } = "";
    public bool AllowFraction { get; set; }
    /// <summary>As typed on the product; see <see cref="TaxIncluded"/>.</summary>
    public long Price { get; set; }
    public long Cost { get; set; }
    public bool TaxIncluded { get; set; } = true;
    public List<long> TaxIds { get; set; } = [];
    public long TaxRate { get; set; }
    public string TaxText { get; set; } = "";
    public bool PriceChangeAllowed { get; set; }
    public bool UseDefaultQuantity { get; set; } = true;
    /// <summary>Not counted in stock.</summary>
    public bool IsService { get; set; }
    /// <summary>Warn when this many (thousandths) or fewer are left. 0 = no warning.</summary>
    public long LowStock { get; set; }
    /// <summary>How many (thousandths) to buy when it is low. 0 = as many as last time.</summary>
    public long OrderQty { get; set; }
    /// <summary>Who it is bought from. Null = whoever it came from last time.</summary>
    public long? SupplierId { get; set; }
    public bool Enabled { get; set; } = true;
    public string Color { get; set; } = "";
    public string Description { get; set; } = "";
    public List<string> Comments { get; set; } = [];
    /// <summary>The cashier is asked whether the customer is this old. 0 = anybody may buy it.</summary>
    public int MinAge { get; set; }
    /// <summary>Has its own button on the sale screen.</summary>
    public bool Favourite { get; set; }
    /// <summary>The products in it, when it is a deal.</summary>
    public List<ProductPart> Parts { get; set; } = [];
    public bool IsDeal => Parts.Count > 0;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public long PriceWithTax => TaxIncluded ? Price : Money.Round(Price * (10000m + TaxRate) / 10000m);
    public long PriceBeforeTax => TaxIncluded ? Money.Round(Price * 10000m / (10000m + TaxRate)) : Price;
    public string BarcodesText => string.Join(", ", Barcodes);

    public List<ProductPack> Packs { get; set; } = [];
    public IEnumerable<string> AllBarcodes => Barcodes.Concat(Packs.Select(k => k.Barcode).Where(b => b != ""));
    public ProductPack? PackByBarcode(string code) => code == "" ? null : Packs.FirstOrDefault(k => k.Barcode == code);

    /// <summary>What the customer pays for one of this pack, or for one single when there is no pack.</summary>
    public long PriceOf(ProductPack? k) => k == null ? PriceWithTax : k.Price == 0 ? Money.Times(PriceWithTax, k.Contains)
        : TaxIncluded ? k.Price : Money.Round(k.Price * (10000m + TaxRate) / 10000m);

    /// <summary>"247 Piece = 5 Carton of 48 + 7". Counted with the biggest pack.</summary>
    public string StockText(long qty)
    {
        var s = $"{Money.FormatQty(qty)} {UnitName}".Trim();
        if (Packs.MaxBy(k => k.Contains) is not { } big || qty < big.Contains) return s;
        var rest = qty % big.Contains;
        return $"{s} = {qty / big.Contains} {big.Label}" + (rest == 0 ? "" : $" + {Money.FormatQty(rest)}");
    }
}

public class Customer
{
    public long Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string TaxNumber { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Email { get; set; } = "";
    public string Address { get; set; } = "";
    /// <summary>Hundredths of a percent.</summary>
    public long DiscountPercent { get; set; }
    public bool TaxExempt { get; set; }
    public long? PriceListId { get; set; }
    /// <summary>The number on the loyalty card.</summary>
    public string Card { get; set; } = "";
    public bool IsCustomer { get; set; } = true;
    public bool IsSupplier { get; set; }
    public bool Enabled { get; set; } = true;
    public override string ToString() => Name;
}

public class PaymentType
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Code { get; set; } = "";
    public int Position { get; set; }
    public bool Enabled { get; set; } = true;
    public bool Quick { get; set; }
    public bool CustomerRequired { get; set; }
    public bool ChangeAllowed { get; set; }
    /// <summary>Off = the customer owes it (sale on credit).</summary>
    public bool MarkAsPaid { get; set; } = true;
    public string Shortcut { get; set; } = "";
    public bool IsPoints => Code == Shop.PointsCode;
    public override string ToString() => Name;
}

public enum AccessLevel { Cashier = 0, Manager = 1 }

public class User
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public AccessLevel Level { get; set; }
    public bool HasPin { get; set; }
    public bool Enabled { get; set; } = true;
    public bool IsManager => Level == AccessLevel.Manager;
    public string LevelText => IsManager ? "Manager" : "Cashier";
    public override string ToString() => Name;
}

/// <summary>One till of the shop.</summary>
public class Register
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public bool IsThis { get; set; }
    public override string ToString() => Name;
}

public class VoidReason
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public override string ToString() => Name;
}

public record PaymentPart(PaymentType Type, long Amount);

public class SaleDocument
{
    public long Id { get; set; }
    public bool IsRefund { get; set; }
    public string RegisterName { get; set; } = "";
    public string Number { get; set; } = "";
    public string OrderNumber { get; set; } = "";
    public ServiceType Service { get; set; }
    public string UserName { get; set; } = "";
    public long? CustomerId { get; set; }
    public string CustomerName { get; set; } = "";
    public long BeforeDiscount { get; set; }
    public long Discount { get; set; }
    public long Subtotal { get; set; }
    public long Tax { get; set; }
    public long Total { get; set; }
    public long Paid { get; set; }
    public long Tendered { get; set; }
    public long Change { get; set; }
    public string Payments { get; set; } = "";
    public string RefundOf { get; set; } = "";
    public string Note { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public long Owed => Total - Paid;
    public bool IsPaid => Owed == 0;
    public string KindText => IsRefund ? "Refund" : "Sale";
    public string StatusText => IsPaid ? "Paid" : "Unpaid";
}

public class SaleLine
{
    public long Id { get; set; }
    public long? ProductId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Unit { get; set; } = "";
    /// <summary>How many singles are in one of these, thousandths. 1000 = it is a single.</summary>
    public long Contains { get; set; } = Money.One;
    public long Price { get; set; }
    public long Qty { get; set; }
    public long Discount { get; set; }
    public long Tax { get; set; }
    /// <summary>Hundredths of a percent, as it was on the day of the sale.</summary>
    public long TaxRate { get; set; }
    public long Total { get; set; }
    public string Comment { get; set; } = "";
    /// <summary>The offer behind the discount.</summary>
    public string Offer { get; set; } = "";
    /// <summary>How many were already given back.</summary>
    public long Refunded { get; set; }
    public long Left => Qty - Refunded;
    /// <summary>Before the discount.</summary>
    public long Gross => Total + Discount;
    public string NameAndPack => Contains == Money.One ? Name : $"{Name} · {Unit}";
}

public record RefundLine(SaleLine Line, long Qty, long Gross, long Tax, long Total);

/// <summary>
/// A bill with what is coming back from it: what the customer paid then, what they still owe, and what the shop owes them now.
/// </summary>
public record RefundPlan(SaleDocument Sale, IReadOnlyList<RefundLine> Lines, long PaidIn, long ReturnedBefore, long PaidWithPoints = 0)
{
    public long Total => Lines.Sum(l => l.Total);
    public long Tax => Lines.Sum(l => l.Tax);
    public long Gross => Lines.Sum(l => l.Gross);
    /// <summary>Unpaid credit is cancelled first.</summary>
    public long OffBalance => Math.Min(Sale.Owed, Total);
    public long GiveBack => Total - OffBalance;
    /// <summary>What was paid with points comes back as points, never as money.</summary>
    public long InPoints => Math.Min(PaidWithPoints, GiveBack);
    public long InMoney => GiveBack - InPoints;
}

/// <summary>Who keeps the paper. The shop's one is signed and filed when money or a debt is involved.</summary>
public enum ReceiptCopy { None, Customer, Shop }

/// <summary>One bill in the "find the receipt" list.</summary>
public record FoundBill(SaleDocument Sale, string Items, long Returned);

public class CashEntry
{
    public long Id { get; set; }
    public bool IsIn { get; set; }
    public long Amount { get; set; }
    public string Reason { get; set; } = "";
    public string UserName { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

public record NameAmount(string Name, long Amount, long Qty = 0, int Count = 0);

public class ZReport
{
    public long Id { get; set; }
    public long Number { get; set; }
    public string RegisterName { get; set; } = "";
    public DateTime From { get; set; }
    public DateTime CreatedAt { get; set; }
    public string UserName { get; set; } = "";
    public int Sales { get; set; }
    public int Refunds { get; set; }
    public long SalesTotal { get; set; }
    public long RefundTotal { get; set; }
    public long Discount { get; set; }
    public long Tax { get; set; }
    public long CashIn { get; set; }
    public long CashOut { get; set; }
    public long CashInDrawer { get; set; }
    public long CreditCollected { get; set; }
    /// <summary>Where the cash in the drawer came from and went. Zero on reports closed before these were kept.</summary>
    public long CashSales { get; set; }
    public long CashRefunds { get; set; }
    public long CashCollected { get; set; }
    public bool ShowsCash => CashSales - CashRefunds + CashCollected + CashIn - CashOut == CashInDrawer;
    public List<NameAmount> Tenders { get; set; } = [];
    public List<NameAmount> Users { get; set; } = [];
    public long Total => SalesTotal - RefundTotal;
}

public class OpenOrderInfo
{
    public long Id { get; set; }
    public string Number { get; set; } = "";
    public string UserName { get; set; } = "";
    public string CustomerName { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Note { get; set; } = "";
    /// <summary>The name a cashier would call out.</summary>
    public string Title => Note != "" ? Note : CustomerName != "" ? CustomerName : Number.All(char.IsAsciiDigit) ? $"Sale {Number}" : Number;
    public bool Matches(string q) => q == "" || new[] { Note, CustomerName, Phone, Number, UserName }.Any(x => x.Contains(q, StringComparison.CurrentCultureIgnoreCase));
    public DateTime CreatedAt { get; set; }
    public string RegisterName { get; set; } = "";
    public int Items { get; set; }
    public long Total { get; set; }
    public bool Locked { get; set; }
}

public enum StockKind { Purchase = 1, LossAndDamage = 2, InventoryCount = 3, ReturnToSupplier = 4, Sale = 10, CustomerReturn = 11 }

/// <summary>One line typed on a stock paper. Quantity and cost are of the pack when there is one. Cost is for one, paisa.</summary>
public class StockLine
{
    public required Product Product { get; init; }
    public ProductPack? Pack { get; set; }
    /// <summary>In the product's own unit: 3 cartons of 48 = 144.</summary>
    public long Singles => Pack == null ? Qty : Money.Times(Pack.Contains, Qty);
    public long Qty { get; set; } = Money.One;
    public long Cost { get; set; }
    /// <summary>The day they go bad; on a purchase or a count.</summary>
    public DateTime? Expires { get; set; }
    public long Total => Money.Times(Cost, Qty);
}

public class StockDocument
{
    public long Id { get; set; }
    public StockKind Kind { get; set; }
    public string Number { get; set; } = "";
    public long? SupplierId { get; set; }
    public string SupplierName { get; set; } = "";
    public string Reference { get; set; } = "";
    public string Note { get; set; } = "";
    /// <summary>Only on a loss: Expired, Spoiled, Damaged, Missing or Other.</summary>
    public string Loss { get; set; } = "";
    /// <summary>The number of the refund these goods came back with.</summary>
    public string Refund { get; set; } = "";
    public long Total { get; set; }
    public string UserName { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public static string Label(StockKind k) => k switch
    {
        StockKind.Purchase => "Purchase", StockKind.LossAndDamage => "Loss and damage", StockKind.InventoryCount => "Inventory count",
        StockKind.ReturnToSupplier => "Return to supplier", StockKind.Sale => "Sale", _ => "Customer return",
    };
    public string KindText => Label(Kind);

    /// <summary>What has to be paid to the supplier; minus on goods sent back. 0 = it was never asked (older papers).</summary>
    public long Billed { get; set; }
    public long PaidAmount { get; set; }
    /// <summary>Minus = the supplier still has to give money back.</summary>
    public long Left => Billed - PaidAmount;
    public DateTime? Due { get; set; }
    public bool Overdue(DateTime now) => Left > 0 && Due < now.Date;
    public string PaidText => Billed == 0 ? "" : Left == 0 ? (Billed > 0 ? "Paid" : "Settled") : PaidAmount == 0 ? "Not paid" : "Part paid";
}

/// <summary>Why goods cannot be sold any more. One list for what the shop finds and what customers bring back.</summary>
public static class LossReason
{
    public static readonly string[] All = ["Expired", "Spoiled", "Damaged", "Missing", "Other"];
    /// <summary>The ones goods can come back with.</summary>
    public static readonly string[] OfReturns = ["Expired", "Spoiled", "Damaged"];

    /// <summary>The reason a person's own words name; "" when the goods can be sold again.</summary>
    public static string OfReturn(string text)
    {
        bool Says(params string[] words) => words.Any(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));
        return Says("expir", "out of date") ? "Expired" : Says("spoil", "rotten", "gone bad", "went bad") ? "Spoiled" : Says("damag", "broke", "leak") ? "Damaged" : "";
    }
}

/// <summary>One product on one loss paper. Refund is empty when the shop found it itself. Quantity is in singles.</summary>
public record LostItem(DateTime At, string Number, string Reason, long ProductId, string Code, string Name, string Unit, long Qty, long Value, long? RefundId, string Refund, string Customer, string Note, string User);

/// <summary>All of one product lost for one reason, wherever it was found.</summary>
public record LostStock(string Reason, string Code, string Name, string Unit, long Found, long Returned, long Value)
{
    public long Qty => Found + Returned;
}

public record StockDocLine(string Code, string Name, string Unit, long Qty, long Change, long Cost, long Total, DateTime? Expires);

public class StockRow
{
    public required Product Product { get; init; }
    public long Qty { get; init; }
    public long CostTotal => Qty > 0 ? Money.Times(Product.Cost, Qty) : 0;
    public long ValueTotal => Qty > 0 ? Money.Times(Product.PriceWithTax, Qty) : 0;
    public bool IsLow => Qty <= 0 || (Product.LowStock > 0 && Qty <= Product.LowStock);
}

public record StockMove(DateTime At, StockKind Kind, string Number, string Party, long Change, long InStock, long Cost)
{
    public string KindText => StockDocument.Label(Kind);
}

/// <summary>Opening + In + Returned − Sold − Lost ± Counted = Closing.</summary>
public record StockFlow(string Code, string Name, string Unit, long Opening, long In, long Sold, long Returned, long Lost, long Counted, long Closing);

public record CustomerItem(DateTime At, string Number, string Name, string Unit, long Qty, long Price, long Total, bool IsRefund, long Singles)
{
    public string NameAndPack => Singles == Qty ? Name : $"{Name} · {Unit}";
}