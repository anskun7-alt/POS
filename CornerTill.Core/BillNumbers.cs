using System.Text.RegularExpressions;

namespace CornerTill.Core;

/// <summary>
/// How a receipt's number looks, as a pattern: dd, mm, yy or yyyy for the date, one group of zeros for the counter (as many digits
/// as zeros), # for the register. Capital letters, digits 1 to 9 and - / . stay as they are: "INV-ddmmyy-000".
/// The counter starts again at 1 whenever something in front of or behind it changes, so with a whole date it starts again every day.
/// </summary>
public static partial class BillFormat
{
    public const string Standard = "ddmmyy0000";

    /// <summary>The ones to choose from; anything else can be typed.</summary>
    public static readonly string[] Ready = [Standard, "ddmmyy000", "ddmmyy-000", "dd-mm-yy-000", "yymmdd0000", "#-ddmmyy-000", "INV-ddmmyy-000", "mmyy-00000", "yyyy-000000", "S#-yyyy-000000", "000000"];

    /// <summary>The numbers of CornerTill's first version.</summary>
    internal const string Early = "S#-yyyy-000000";

    [GeneratedRegex("yyyy|yy|mm|dd|0+|#|[A-Z1-9/.-]")] private static partial Regex Part();

    /// <summary>The pattern put right (letters that are no date become capitals), or a ShopException that says what is wrong.</summary>
    public static string Check(string pattern)
    {
        // "INV-ddmmyy", "inv-DDMMYY" and "INVDDMMYY" all mean what they look like.
        var p = Regex.Replace(pattern.Trim(), "[A-Za-z]+", m => Letters(m.Value));
        // "00001" is how people write the first number: a counter of five digits.
        p = Regex.Replace(p, "(?<![0-9])0+1(?![0-9])", m => new string('0', m.Length));
        if (p == "") throw new ShopException("Choose how the receipt number looks.");
        var parts = Part().Matches(p).Select(m => m.Value).ToList();
        if (string.Concat(parts) != p) throw new ShopException("A receipt number can have dd, mm, yy, zeros, #, letters, digits and - / . only.");
        var zeros = parts.Where(x => x[0] == '0').ToList();
        if (zeros.Count != 1) throw new ShopException("Write one group of zeros for the counter, for example 000 or 0000.");
        if (zeros[0].Length is < 3 or > 8) throw new ShopException("The counter needs 3 to 8 zeros.");
        foreach (var t in new[] { "dd", "mm" }) if (parts.Count(x => x == t) > 1) throw new ShopException($"Write {t} only once.");
        if (parts.Count(x => x[0] == 'y') > 1) throw new ShopException("Write the year only once.");
        bool day = parts.Contains("dd"), month = parts.Contains("mm"), year = parts.Any(x => x[0] == 'y');
        if (day && !month) throw new ShopException("With the day (dd) the month (mm) is needed too, or the same numbers come again next month.");
        if (month && !year) throw new ShopException("With the month (mm) the year (yy) is needed too, or the same numbers come again next year.");
        if (p.Length > 20) throw new ShopException("This is too long. Keep it under 20 letters and digits.");
        return p;
    }

    /// <summary>A run of letters: the date part (dd, mm, yy, yyyy in any case) in small letters, a name in front of it in capitals.</summary>
    static string Letters(string run)
    {
        foreach (Match y in Regex.Matches(run, "y+", RegexOptions.IgnoreCase))
            if (y.Length is 3 or > 4) throw new ShopException($"\"{y.Value}\" is not a year: write yy (26) or yyyy (2026).");
        if (Regex.IsMatch(run, "^(dd|mm|yyyy|yy)+$", RegexOptions.IgnoreCase)) return run.ToLowerInvariant();
        // "FBDDMMYYYY": a name glued to a whole date. A name on its own ("ADD", "MY") keeps its letters.
        var m = Regex.Match(run, "^([A-Za-z]+?)((?:dd|mm|yyyy|yy){2,})$", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value.ToUpperInvariant() + m.Groups[2].Value.ToLowerInvariant() : run.ToUpperInvariant();
    }

    public static string Number(string pattern, DateTime at, long register, long count) => Fill(pattern, at, register, z => count.ToString(new string('0', z)));

    /// <summary>Everything but the counter: bills with the same key count on.</summary>
    internal static string Key(string pattern, DateTime at, long register) => Fill(pattern, at, register, _ => "*");

    static string Fill(string pattern, DateTime at, long register, Func<int, string> counter) => Part().Replace(pattern, m => m.Value switch
    {
        "dd" => $"{at.Day:00}", "mm" => $"{at.Month:00}", "yy" => $"{at.Year % 100:00}", "yyyy" => $"{at.Year:0000}", "#" => register.ToString(), ['0', ..] => counter(m.Value.Length), _ => m.Value,
    });

    /// <summary>"Starts again at 1 every day" and the like.</summary>
    public static string Restarts(string pattern) => pattern.Contains("dd") ? "It starts again at 1 every day." : pattern.Contains("mm") ? "It starts again at 1 every month."
        : pattern.Contains("yy") ? "It starts again at 1 every year." : "It never starts again.";
}

public sealed partial class Shop
{
    public string BillFormatNow => Setting("bill.format");

    /// <summary>False until a manager has chosen, once, how the receipt numbers look.</summary>
    public bool BillFormatChosen => _settings.ContainsKey("bill.format");

    /// <summary>Counts for the bills from now on. Bills that are there keep their number.</summary>
    public void SetBillFormat(string pattern)
    {
        if (!CurrentUser.IsManager && Approver == "") throw new ShopException("Only a manager can change how the receipt numbers look.");
        Set("bill.format", BillFormat.Check(pattern), "How the receipt numbers look");
    }

    /// <summary>What the next bill would be called.</summary>
    public string NextBill(string pattern) => NextBill(BillFormat.Check(pattern), false, Now).Number;

    (string Number, string Key, long Count) NextBill(string pattern, bool refund, DateTime at)
    {
        if (refund) pattern = "RF-" + pattern;
        var key = BillFormat.Key(pattern, at, RegisterId);
        var n = _db.Scalar("SELECT COALESCE(MAX(bill_count), 0) + 1 FROM document WHERE bill_key = $1", key);
        // Another pattern used earlier may by chance have made the same number.
        while (_db.Scalar("SELECT COUNT(*) FROM document WHERE number = $1 COLLATE NOCASE", BillFormat.Number(pattern, at, RegisterId, n)) > 0) n++;
        return (BillFormat.Number(pattern, at, RegisterId, n), key, n);
    }
}
