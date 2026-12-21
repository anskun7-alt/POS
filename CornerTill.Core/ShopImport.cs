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
    /// The stock column is used only for products that are new.
    /// </summary>
    public (int Added, int Updated) ImportProducts(List<string[]> rows) => _db.InTransaction(() =>
    {
        if (rows.Count < 2) throw new ShopException("The file has no products. The first line must be the column names.");
        int Col(params string[] names) => Array.FindIndex(rows[0], h => names.Contains(h.Trim(), StringComparer.OrdinalIgnoreCase));
        var (code, name, bar, group, unit, cost, price, stock) = (Col("Code"), Col("Name", "Product name"), Col("Barcode", "Barcodes"), Col("Group", "Product group"),
            Col("Unit", "Unit of measurement"), Col("Cost", "Cost price"), Col("Sale price", "Price"), Col("Stock", "Quantity"));
        if (name < 0 || price < 0) throw new ShopException("The file needs at least the columns \"Name\" and \"Sale price\".");
        var all = Products();
        var opening = new List<StockLine>();
        var (added, updated) = (0, 0);
        for (var n = 1; n < rows.Count; n++)
        {
            string At(int col)
            {
                var v = col < 0 || col >= rows[n].Length ? "" : rows[n][col].Trim();
                return v.Length > 1 && v[0] == '\'' && "=+-@".Contains(v[1]) ? v[1..] : v;
            }
            long Sum(int col, string what) => At(col) == "" ? 0 : Money.TryParse(At(col), out var v) ? v : throw new ShopException($"Line {n + 1}: the {what} \"{At(col)}\" is not a number.");
            if (At(bar).Contains("E+", StringComparison.OrdinalIgnoreCase))
                throw new ShopException($"Line {n + 1}: Excel shortened the barcode to {At(bar)}. Set that column to Text or Number with 0 decimals, and save again.");
            if (At(name) == "") throw new ShopException($"Line {n + 1}: the name is missing.");
            var bars = At(bar).Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries).ToList();
            var p = all.FirstOrDefault(x => At(code) != "" && x.Code == At(code)) ?? all.FirstOrDefault(x => x.Barcodes.Intersect(bars).Any());
            var isNew = p == null;
            p ??= new() { Code = At(code) == "" ? NextProductCode() : At(code) };
            p.Name = At(name);
            p.Price = Sum(price, "price");
            if (cost >= 0) p.Cost = Sum(cost, "cost");
            p.Barcodes = p.Barcodes.Union(bars).ToList();
            if (At(group) != "") p.GroupId = Groups().FirstOrDefault(g => g.Name.Equals(At(group), StringComparison.CurrentCultureIgnoreCase))?.Id ?? SaveGroup(new() { Name = At(group) });
            if (At(unit) != "")
            {
                var u = Units().FirstOrDefault(x => x.Name.Equals(At(unit), StringComparison.CurrentCultureIgnoreCase));
                if (u == null) { SaveUnit(new() { Name = At(unit) }); u = Units().First(x => x.Name.Equals(At(unit), StringComparison.CurrentCultureIgnoreCase)); }
                p.UnitId = u.Id;
                p.AllowFraction = u.AllowFraction;
            }
            try { SaveProduct(p); } catch (ShopException x) { throw new ShopException($"Line {n + 1}: {x.Message}"); }
            if (isNew) { added++; all.Add(p); } else updated++;
            if (isNew && At(stock) != "")
            {
                if (!Money.TryParseQty(At(stock), out var q) || q < 0) throw new ShopException($"Line {n + 1}: the stock \"{At(stock)}\" is not a quantity.");
                if (q > 0) opening.Add(new() { Product = p, Qty = q, Cost = p.Cost });
            }
        }
        if (opening.Count > 0) SaveStock(StockKind.InventoryCount, opening, note: "Opening stock from a file");
        return (added, updated);
    });

    /// <summary>Columns of the customer file, the same for saving and reading.</summary>
    public static readonly string[] CustomerColumns = ["Code", "Name", "Phone", "Email", "Address", "Tax number", "Discount %", "Card", "Type"];

    /// <summary>
    /// Adds the customers and suppliers of a file; one that is here already (same code, phone or card) is updated. All or nothing.
    /// Type is Customer, Supplier or Both; empty means Customer. What a customer owes is never read from a file.
    /// </summary>
    public (int Added, int Updated) ImportCustomers(List<string[]> rows) => _db.InTransaction(() =>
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
    });
}
