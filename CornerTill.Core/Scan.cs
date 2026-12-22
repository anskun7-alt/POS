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
            if (FirstLost(n) is { } all13) Add(all13);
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
        if (products.FirstOrDefault(p => Same(p.Code, ways[0])) is { } coded) return (coded, null);
        // Last: Excel and some scanners drop the zeros in front of a long number.
        if (Bare(ways[0]) is not { } bare) return null;
        foreach (var p in products) if (p.Packs.FirstOrDefault(k => Bare(k.Barcode) == bare) is { } pack) return (p, pack);
        return products.FirstOrDefault(p => p.Barcodes.Any(b => Bare(b) == bare)) is { } zeros ? (zeros, null) : null;
    }

    /// <summary>A long number without the zeros in front; null for anything else.</summary>
    internal static string? Bare(string code) => code.Length >= 8 && code.All(char.IsAsciiDigit) && code.TrimStart('0') is { Length: >= 8 } n ? n : null;

    /// <summary>The products a badly read code may belong to: only its beginning or end arrived, or two scans ran together.</summary>
    public static List<Product> Near(IEnumerable<Product> products, string raw)
    {
        var code = Clean(raw);
        if (code.Length < 5 || !code.All(char.IsAsciiDigit)) return [];
        return products.Where(p => p.AllBarcodes.Any(b => b.Length >= 8 && (b.StartsWith(code, StringComparison.Ordinal) || b.EndsWith(code, StringComparison.Ordinal) || code.StartsWith(b, StringComparison.Ordinal) || code.EndsWith(b, StringComparison.Ordinal)))).Take(12).ToList();
    }

    /// <summary>
    /// 12 digits whose check digit is wrong: the first of 13 never arrived (some scanners send it too early or too late).
    /// The check digit says which one it was; only one digit fits. Null when nothing is missing.
    /// </summary>
    public static string? FirstLost(string code) => code.Length != 12 || !code.All(char.IsAsciiDigit) || Ean13.IsValid("0" + code) ? null
        : Enumerable.Range(1, 9).Select(d => d + code).First(Ean13.IsValid);

    /// <summary>A number of 8, 12, 13 or 14 digits whose check digit is right.</summary>
    public static bool IsWhole(string code) => code.Length is 8 or 12 or 13 or 14 && code.All(char.IsAsciiDigit) && code.Reverse().Select((c, i) => (c - '0') * (i % 2 == 0 ? 1 : 3)).Sum() % 10 == 0;

    /// <summary>What to keep as the barcode of a new product.</summary>
    public static string ToKeep(string raw)
    {
        var ways = Ways(raw);
        if (FirstLost(ways[0]) is { } full) return full;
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
    /// <summary>A scanner may hesitate this long once, most often after its first digit.</summary>
    public const int Pause = 500;
    readonly StringBuilder _text = new();
    string _earlier = "";
    bool _held;
    int _last, _first, _run;

    public int Took { get; private set; }

    public void Key(int at, bool held = false)
    {
        Fresh = _text.Length == 0 || at - _last > Gap;
        if (Fresh) { _earlier = _text.Length > 0 && at - _last <= Pause ? _text.ToString() : ""; _text.Clear(); _first = at; _held = false; _run = 0; }
        _run = held ? _run + 1 : 0;
        _held |= _run >= 5;
        _last = at;
    }

    /// <summary>The last key started something new: the moment to remember what the box held before.</summary>
    public bool Fresh { get; private set; }

    public void Text(string s) => _text.Append(s);

    /// <summary>The last code was put together from two parts, so it began one Fresh earlier.</summary>
    public bool Joined { get; private set; }

    /// <summary>The scanner paused in the middle: both parts are one barcode when only together they make a right one.</summary>
    string Take()
    {
        var code = _text.ToString();
        // A key held down repeats as fast as a scanner types. (A scanner's 00 may look held too, so not every held key is one.)
        if (_held && !ScanCode.IsWhole(code.Trim())) code = "";
        Joined = !ScanCode.IsWhole(code.Trim()) && ScanCode.IsWhole((_earlier + code).Trim());
        if (Joined) code = _earlier + code;
        _text.Clear();
        _earlier = "";
        return code;
    }

    /// <summary>Nothing more came and there was no Enter: a scanner that is set to send none. Only long codes, so a fast typist is never mistaken for one.</summary>
    public string? Silence()
    {
        if (_text.ToString().Trim().Length < 8) return null;
        return Take() is { Length: > 0 } code ? code : null;
    }

    /// <summary>Enter or Tab was pressed: the code when a scanner did it, null when it was a person.</summary>
    public string? End(int at)
    {
        var fast = at - _last <= Gap * 2 && _text.ToString().Trim().Length >= Least;
        var code = Take();
        Took = at - _first;
        return fast && code != "" ? code : null;
    }
}
