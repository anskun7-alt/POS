using System.Text;
using System.Text.RegularExpressions;

namespace CornerTill.Core;

/// <summary>What a barcode or QR scanner sends, made into something a product can be found by.</summary>
public static partial class ScanCode
{
    [GeneratedRegex(@"^\][A-Za-z]\d")] private static partial Regex Mark();          // some scanners say first what kind of code it was: ]C1, ]E0, ]Q3
    [GeneratedRegex(@"(?:^|/)01/(\d{14})(?:[/?#]|$)")] private static partial Regex Link(); // GS1 web address in a QR code
    [GeneratedRegex(@"^\(?01\)?(\d{14})")] private static partial Regex Element();   // GS1 code: 01 and then the product's number

    /// <summary>No invisible signs, and 0-9 also when the keyboard is set to Urdu or Arabic.</summary>
    public static string Clean(string raw)
    {
        var s = new StringBuilder();
        foreach (var c in raw)
            if (c is >= '۰' and <= '۹') s.Append((char)('0' + (c - '۰')));
            else if (c is >= '٠' and <= '٩') s.Append((char)('0' + (c - '٠')));
            else if (!char.IsControl(c)) s.Append(c);
        return Mark().Replace(s.ToString().Trim(), "");
    }

    /// <summary>The code as it is first, then the other ways the same number is written.</summary>
    public static List<string> Ways(string raw)
    {
        var code = Clean(raw);
        var all = new List<string> { code };
        void Add(string s) { if (s != "" && !all.Contains(s)) all.Add(s); }
        void Number(string n)
        {
            Add(n);
            // 12 digits (America), 13 and 14 are one number with zeros in front.
            if (n.Length == 12) Add("0" + n);
            if (n.Length == 14 && n[0] == '0') { Add(n[1..]); n = n[1..]; }
            if (n.Length == 13 && n[0] == '0') Add(n[1..]);
        }
        if (code.All(char.IsAsciiDigit) && code.Length is 12 or 13 or 14) Number(code);
        else if (Link().Match(code) is { Success: true } link) Number(link.Groups[1].Value);
        else if (code.Length >= 16 && Element().Match(code) is { Success: true } e) Number(e.Groups[1].Value);
        return all;
    }

    /// <summary>The product with this barcode, or with this code; the pack when the barcode is the pack's own.</summary>
    public static (Product Product, ProductPack? Pack)? Find(IReadOnlyCollection<Product> products, string raw)
    {
        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        var ways = Ways(raw);
        if (ways[0] == "") return null;
        foreach (var w in ways)
        {
            foreach (var p in products) if (p.Packs.FirstOrDefault(k => k.Barcode != "" && Same(k.Barcode, w)) is { } pack) return (p, pack);
            if (products.FirstOrDefault(p => p.Barcodes.Any(b => Same(b, w))) is { } one) return (one, null);
        }
        return products.FirstOrDefault(p => Same(p.Code, ways[0])) is { } coded ? (coded, null) : null;
    }

    /// <summary>What to keep as the barcode of a new product.</summary>
    public static string ToKeep(string raw)
    {
        var ways = Ways(raw);
        return ways.Count > 1 && !ways[0].All(char.IsAsciiDigit) ? ways[1] : ways[0];
    }

    public static string Kind(string raw)
    {
        var c = Clean(raw);
        return c.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? "QR code with a web address"
            : Ean13.IsValid(c) ? "Barcode with 13 digits (EAN-13)" : c.Length == 12 && c.All(char.IsAsciiDigit) ? "Barcode with 12 digits (UPC)" : c.Length == 8 && c.All(char.IsAsciiDigit) ? "Short barcode (EAN-8)"
            : c.All(char.IsAsciiDigit) ? "Numbers" : "Text (QR code or Code 128)";
    }
}

/// <summary>
/// A scanner is a very fast keyboard. This tells its typing from a person's, so a scan never lands in the wrong box and its
/// Enter never presses a button.
/// </summary>
public sealed class ScanWatch
{
    /// <summary>Thousandths of a second between two keys. People are slower, scanners faster.</summary>
    public const int Gap = 50;
    public const int Least = 5;
    readonly StringBuilder _text = new();
    int _last, _first;

    public int Took { get; private set; }

    public void Key(int at, bool held = false)
    {
        Fresh = held || _text.Length == 0 || at - _last > Gap;
        if (Fresh) { _text.Clear(); _first = at; }
        _last = at;
    }

    /// <summary>The last key started something new: the moment to remember what the box held before.</summary>
    public bool Fresh { get; private set; }

    public void Text(string s) => _text.Append(s);

    /// <summary>Nothing more came and there was no Enter: a scanner that is set to send none. Only long codes, so a fast typist is never mistaken for one.</summary>
    public string? Silence()
    {
        var code = _text.ToString();
        if (code.Trim().Length < 8) return null;
        _text.Clear();
        return code;
    }

    /// <summary>Enter or Tab was pressed: the code when a scanner did it, null when it was a person.</summary>
    public string? End(int at)
    {
        var code = _text.ToString();
        var fast = at - _last <= Gap * 2;
        _text.Clear();
        Took = at - _first;
        return fast && code.Trim().Length >= Least ? code : null;
    }
}
