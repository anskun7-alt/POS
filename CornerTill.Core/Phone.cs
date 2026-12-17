namespace CornerTill.Core;

public static class Phone
{
    /// <summary>0300-1234567 → 923001234567, the way WhatsApp wants it. "" = this is not a phone number.</summary>
    public static string International(string text, string country = "92")
    {
        var plus = text.TrimStart().StartsWith('+');
        var n = string.Concat(text.Where(char.IsAsciiDigit));
        if (n.StartsWith("00")) (n, plus) = (n[2..], true);
        if (!plus) n = n.StartsWith('0') ? country + n[1..] : n.StartsWith(country) && n.Length > 10 ? n : country + n;
        return n.Length is >= 10 and <= 15 ? n : "";
    }
}