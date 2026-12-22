using System.Text;

namespace CornerTill.Core;

/// <summary>The bars of a 13-digit barcode (EAN-13).</summary>
public static class Ean13
{
    static readonly string[] Left = ["0001101", "0011001", "0010011", "0111101", "0100011", "0110001", "0101111", "0111011", "0110111", "0001011"];
    static readonly string[] Order = ["LLLLLL", "LLGLGG", "LLGGLG", "LLGGGL", "LGLLGG", "LGGLLG", "LGGGLL", "LGLGLG", "LGLGGL", "LGGLGL"];

    public static bool IsValid(string s) => s.Length == 13 && s.All(char.IsAsciiDigit) && s.Select((c, i) => (c - '0') * (i % 2 == 0 ? 1 : 3)).Sum() % 10 == 0;

    public static string WithCheck(string twelve) => twelve + (10 - twelve.Select((c, i) => (c - '0') * (i % 2 == 0 ? 1 : 3)).Sum() % 10) % 10;

    /// <summary>95 ones (black) and zeros, or null when it is not a 13-digit barcode.</summary>
    public static string? Bars(string s)
    {
        if (!IsValid(s)) return null;
        static string Right(int d) => string.Concat(Left[d].Select(c => c == '1' ? '0' : '1'));
        var b = new StringBuilder("101");
        for (var i = 1; i <= 6; i++)
        {
            var d = s[i] - '0';
            b.Append(Order[s[0] - '0'][i - 1] == 'L' ? Left[d] : string.Concat(Right(d).Reverse()));
        }
        b.Append("01010");
        for (var i = 7; i <= 12; i++) b.Append(Right(s[i] - '0'));
        return b.Append("101").ToString();
    }
}

public sealed partial class Shop
{
    /// <summary>Columns of the product file, the same for saving and reading.</summary>
    public static readonly string[] ImportColumns = ["Code", "Name", "Barcode", "Group", "Unit", "Cost", "Sale price", "Stock"];

    /// <summary>Reads a .csv file, with quotes, and with , or ; between the cells.</summary>
    public static List<string[]> ParseCsv(string text)
    {
        text = text.TrimStart('﻿');
        var first = text.Split('\n')[0];
        var sep = first.Count(c => c == ';') > first.Count(c => c == ',') ? ';' : ',';
        var rows = new List<string[]>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        void EndRow() { row.Add(cell.ToString()); cell.Clear(); if (row.Any(c => c.Trim() != "")) rows.Add([.. row]); row.Clear(); }
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted) { if (c != '"') cell.Append(c); else if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; } else quoted = false; }
            else if (c == '"') quoted = true;
            else if (c == sep) { row.Add(cell.ToString()); cell.Clear(); }
            else if (c == '\n') EndRow();
            else if (c != '\r') cell.Append(c);
        }
        EndRow();
        return rows;
    }

    /// <summary>
    /// Adds the products of a file; one that is here already (same code, or same barcode) is updated. All or nothing.
    /// The stock column is used only for products that are new. The product file Aronium saves is read as it is:
    /// SKU, ProductGroup, MeasurementUnit, Tax (percent), the Is… columns with 1 and 0, and barcodes with | between them.
    /// </summary>
    /// <param name="withoutSamples">The sample goods leave the list first, so their codes are free for the real ones.</param>
    public (int Added, int Updated) ImportProducts(List<string[]> rows, bool withoutSamples = false) => _db.InTransaction(() =>
    {
        var samples = withoutSamples ? SampleProducts().Count : 0;
        var done = Quietly(() => ReadProductRows(rows, withoutSamples));
        Note("Products", "Products read from a file", $"{done.Added} added, {done.Updated} updated" + (samples > 0 ? $", {samples} sample products taken off first" : ""));
        return done;
    });

    (int Added, int Updated) ReadProductRows(List<string[]> rows, bool withoutSamples)
    {
        if (rows.Count < 2) throw new ShopException("The file has no products. The first line must be the column names.");
        int Col(params string[] names) => Array.FindIndex(rows[0], h => names.Contains(h.Trim(), StringComparer.OrdinalIgnoreCase));
        var (code, name, bar, group, unit, cost, price, stock) = (Col("Code", "SKU"), Col("Name", "Product name"), Col("Barcode", "Barcodes"), Col("Group", "Product group", "ProductGroup"),
            Col("Unit", "Unit of measurement", "MeasurementUnit"), Col("Cost", "Cost price"), Col("Sale price", "Price"), Col("Stock", "Quantity"));
        var (tax, incl, change, defQty, service, active, about) = (Col("Tax", "Tax %"), Col("Price includes tax", "IsTaxInclusivePrice"), Col("Price change allowed", "IsPriceChangeAllowed"),
            Col("Default quantity", "IsUsingDefaultQuantity"), Col("Service", "IsService"), Col("Active", "IsEnabled"), Col("Description"));
        if (name < 0 || price < 0) throw new ShopException("The file needs at least the columns \"Name\" and \"Sale price\".");
        if (withoutSamples) RemoveSampleProducts();
        // Looked up by name once, not once for every line: a shop's list has thousands of lines.
        var byCode = new Dictionary<string, Product>(StringComparer.OrdinalIgnoreCase);
        var byBar = new Dictionary<string, Product>(StringComparer.OrdinalIgnoreCase);
        void Known(Product p) { if (p.Code != "") byCode[p.Code] = p; foreach (var b in p.Barcodes) byBar[b] = p; }
        Products().ForEach(Known);
        var groups = new Dictionary<string, long>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var g in Groups()) groups.TryAdd(g.Name, g.Id);
        var units = new Dictionary<string, Unit>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var u in Units()) units.TryAdd(u.Name, u);
        var taxes = new Dictionary<long, Tax>();
        foreach (var t in Taxes()) taxes.TryAdd(t.Rate, t);
        // A line without a code gets one after the biggest code of the file, so it never takes the code of a later line.
        static string Plain(string[] row, int col) => col < 0 || col >= row.Length ? "" : row[col].Trim();
        var free = Math.Max(long.Parse(NextProductCode()), rows.Skip(1).Select(r => Plain(r, code)).Where(c => c.Length is > 0 and < 9 && c.All(char.IsAsciiDigit)).Select(long.Parse).DefaultIfEmpty(0).Max() + 1);
        var opening = new List<StockLine>();
        var (added, updated) = (0, 0);
        for (var n = 1; n < rows.Count; n++)
        {
            string At(int col)
            {
                var v = Plain(rows[n], col);
                return v.Length > 1 && v[0] == '\'' && "=+-@".Contains(v[1]) ? v[1..] : v;
            }
            long Sum(int col, string what) => At(col) == "" ? 0 : Money.TryParse(At(col), out var v) ? v : throw new ShopException($"Line {n + 1}: the {what} \"{At(col)}\" is not a number.");
            bool? Yes(int col) => At(col).ToLowerInvariant() switch
            {
                "" => null, "1" or "yes" or "y" or "true" => true, "0" or "no" or "n" or "false" => false,
                _ => throw new ShopException($"Line {n + 1}: \"{rows[0][col].Trim()}\" must be Yes or No, not \"{At(col)}\"."),
            };
            if (At(bar).Contains("E+", StringComparison.OrdinalIgnoreCase))
                throw new ShopException($"Line {n + 1}: Excel shortened the barcode to {At(bar)}. Set that column to Text or Number with 0 decimals, and save again.");
            if (At(name) == "") throw new ShopException($"Line {n + 1}: the name is missing.");
            var bars = At(bar).Split([' ', ',', ';', '|'], StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var p = At(code) != "" && byCode.TryGetValue(At(code), out var coded) ? coded : bars.Select(b => byBar.GetValueOrDefault(b)).FirstOrDefault(x => x != null);
            var isNew = p == null;
            p ??= new() { Code = At(code) == "" ? (free++).ToString() : At(code) };
            p.Name = At(name);
            p.Price = Sum(price, "price");
            if (cost >= 0) p.Cost = Sum(cost, "cost");
            p.Barcodes = p.Barcodes.Union(bars, StringComparer.OrdinalIgnoreCase).ToList();
            if (At(group) != "")
            {
                if (!groups.TryGetValue(At(group), out var g)) groups[At(group)] = g = SaveGroup(new() { Name = At(group) });
                p.GroupId = g;
            }
            if (At(unit) != "")
            {
                if (!units.TryGetValue(At(unit), out var u)) { u = new() { Name = At(unit) }; SaveUnit(u); units[u.Name] = u; }
                p.UnitId = u.Id;
                p.AllowFraction = u.AllowFraction;
            }
            if (At(tax) != "")
            {
                if (!decimal.TryParse(At(tax).TrimEnd('%').Trim(), System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out var percent) || percent is < 0 or > 100)
                    throw new ShopException($"Line {n + 1}: the tax \"{At(tax)}\" must be a percent, for example 18.");
                var rate = Money.Round(percent * 100m);
                if (rate > 0 && !taxes.TryGetValue(rate, out _))
                {
                    var made = new Tax { Name = $"Tax {percent.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}%", Rate = rate };
                    try { SaveTax(made); } catch (ShopException x) { throw new ShopException($"Line {n + 1}: {x.Message}"); }
                    taxes[rate] = made;
                }
                p.TaxIds = rate == 0 ? [] : [taxes[rate].Id];
            }
            if (Yes(incl) is { } i) p.TaxIncluded = i;
            if (Yes(change) is { } c) p.PriceChangeAllowed = c;
            if (Yes(defQty) is { } d) p.UseDefaultQuantity = d;
            if (Yes(service) is { } s) p.IsService = s;
            if (Yes(active) is { } on) p.Enabled = on;
            if (At(about) != "") p.Description = At(about);
            try { SaveProduct(p); } catch (ShopException x) { throw new ShopException($"Line {n + 1}: {x.Message}"); }
            Known(p);
            if (isNew) added++; else updated++;
            if (isNew && At(stock) != "")
            {
                if (!Money.TryParseQty(At(stock), out var q) || q < 0) throw new ShopException($"Line {n + 1}: the stock \"{At(stock)}\" is not a quantity.");
                if (q > 0) opening.Add(new() { Product = p, Qty = q, Cost = p.Cost });
            }
        }
        if (opening.Count > 0) SaveStock(StockKind.InventoryCount, opening, note: "Opening stock from a file");
        return (added, updated);
    }

    /// <summary>Columns of the customer file, the same for saving and reading.</summary>
    public static readonly string[] CustomerColumns = ["Code", "Name", "Phone", "Email", "Address", "Tax number", "Discount %", "Card", "Type"];

    /// <summary>
    /// Adds the customers and suppliers of a file; one that is here already (same code, phone or card) is updated. All or nothing.
    /// Type is Customer, Supplier or Both; empty means Customer. What a customer owes is never read from a file.
    /// </summary>
    public (int Added, int Updated) ImportCustomers(List<string[]> rows) => _db.InTransaction(() =>
    {
        var done = Quietly(() => ReadCustomerRows(rows));
        Note("Customers & suppliers", "Customers read from a file", $"{done.Added} added, {done.Updated} updated");
        return done;
    });

    (int Added, int Updated) ReadCustomerRows(List<string[]> rows)
    {
        if (rows.Count < 2) throw new ShopException("The file has no customers. The first line must be the column names.");
        int Col(params string[] names) => Array.FindIndex(rows[0], h => names.Contains(h.Trim(), StringComparer.OrdinalIgnoreCase));
        var (code, name, phone, email, address, taxNo, discount, card, type) = (Col("Code"), Col("Name", "Customer name"), Col("Phone", "Phone number", "Mobile"), Col("Email", "E-mail"),
            Col("Address"), Col("Tax number", "NTN"), Col("Discount %", "Discount"), Col("Card", "Loyalty card"), Col("Type"));
        if (name < 0) throw new ShopException("The file needs at least the column \"Name\".");
        var all = Customers();
        var (added, updated) = (0, 0);
        for (var n = 1; n < rows.Count; n++)
        {
            string At(int col)
            {
                var v = col < 0 || col >= rows[n].Length ? "" : rows[n][col].Trim();
                return v.Length > 1 && v[0] == '\'' && "=+-@".Contains(v[1]) ? v[1..] : v;
            }
            if (At(name) == "") throw new ShopException($"Line {n + 1}: the name is missing.");
            foreach (var c in new[] { phone, card })
                if (At(c).Contains("E+", StringComparison.OrdinalIgnoreCase))
                    throw new ShopException($"Line {n + 1}: Excel shortened the number to {At(c)}. Set that column to Text, and save again.");
            var tel = At(phone);
            // Excel drops the first 0 of a mobile number: 3001234567 is 03001234567.
            if (tel.Length == 10 && tel[0] == '3' && tel.All(char.IsAsciiDigit)) tel = "0" + tel;
            var c0 = all.FirstOrDefault(x => At(code) != "" && x.Code.Equals(At(code), StringComparison.OrdinalIgnoreCase))
                ?? all.FirstOrDefault(x => tel != "" && x.Phone == tel) ?? all.FirstOrDefault(x => At(card) != "" && x.Card == At(card));
            var isNew = c0 == null;
            c0 ??= new();
            c0.Name = At(name);
            if (At(code) != "") c0.Code = At(code);
            if (tel != "") c0.Phone = tel;
            if (At(email) != "") c0.Email = At(email);
            if (At(address) != "") c0.Address = At(address);
            if (At(taxNo) != "") c0.TaxNumber = At(taxNo);
            if (At(card) != "") c0.Card = At(card);
            if (At(discount) != "")
                c0.DiscountPercent = Money.TryParse(At(discount).TrimEnd('%'), out var d) ? d : throw new ShopException($"Line {n + 1}: the discount \"{At(discount)}\" is not a number.");
            switch (At(type).ToLowerInvariant())
            {
                case "": if (isNew) (c0.IsCustomer, c0.IsSupplier) = (true, false); break;
                case "customer": (c0.IsCustomer, c0.IsSupplier) = (true, false); break;
                case "supplier": (c0.IsCustomer, c0.IsSupplier) = (false, true); break;
                case "both": (c0.IsCustomer, c0.IsSupplier) = (true, true); break;
                default: throw new ShopException($"Line {n + 1}: the type \"{At(type)}\" must be Customer, Supplier or Both.");
            }
            try { SaveCustomer(c0); } catch (ShopException x) { throw new ShopException($"Line {n + 1}: {x.Message}"); }
            if (isNew) { added++; all.Add(c0); } else updated++;
        }
        return (added, updated);
    }
}
