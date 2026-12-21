using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace CornerTill.Core;

/// <summary>For the bad days: the power goes off in the middle of a sale, the disk breaks, the computer forgets the date.</summary>
public sealed partial class Shop
{
    // ------------------------------------------------ the sale on the screen

    string DraftKey => "draft.r" + RegisterId;

    /// <summary>Writes down the sale on the screen, so it is still there when the computer goes off before it is paid or put on hold.</summary>
    public void KeepDraft(Order o)
    {
        if (o.NewItems == 0) { DropDraft(); return; }
        var text = JsonSerializer.Serialize(new Draft(o.Id, o.Number, o.Note, o.UserName, o.Customer?.Id, o.Service, o.Discount, o.TaxFree, o.AgeChecked, o.Items, o.QuoteId));
        if (Setting(DraftKey) != text) Set(DraftKey, text);
    }

    public void DropDraft() { if (Setting(DraftKey) != "") Set(DraftKey, ""); }

    /// <summary>The sale that was on the screen when the program stopped without warning, or null.</summary>
    public Order? TakeDraft()
    {
        var text = Setting(DraftKey);
        if (text == "") return null;
        DropDraft();
        try
        {
            var d = JsonSerializer.Deserialize<Draft>(text)!;
            // A sale that was on hold goes on under its own number, unless it is gone or locked by now.
            var o = new Order { UserName = CurrentUser.Name, CreatedAt = Now, Service = d.Service, Number = "" };
            if (d.Id != 0 && _db.Scalar("SELECT COUNT(*) FROM pos_order WHERE id = $1 AND locked = 0", d.Id) > 0) { o.Id = d.Id; o.Number = d.Number; o.UserName = d.UserName; o.Items.AddRange(d.Items); }
            else o.Items.AddRange(d.Items.Where(i => i.State == ItemState.New));
            (o.Note, o.Discount, o.TaxFree, o.AgeChecked, o.QuoteId) = (d.Note, d.Discount, d.TaxFree, d.AgeChecked, d.QuoteId);
            if (d.Customer is { } c) o.Customer = CustomerById(c);
            return o.NewItems == 0 ? null : o;
        }
        catch (JsonException) { return null; }
    }

    record Draft(long Id, string Number, string Note, string UserName, long? Customer, ServiceType Service, Discount Discount, bool TaxFree, int AgeChecked, List<OrderItem> Items, long? QuoteId = null);

    // ------------------------------------------------------ a copy every day

    const string DailyName = "CornerTill daily ";
    public const int DailyKept = 30;

    /// <summary>
    /// One copy of everything for each day, the newest 30 are kept. <paramref name="again"/>: today's copy is made anew (at closing time).
    /// Gives the file, or null when there was nothing to do.
    /// </summary>
    public string? DailyBackup(string folder, bool again = false)
    {
        if (!Flag("backup.auto")) return null;
        var file = Path.Combine(folder, $"{DailyName}{Now:yyyy-MM-dd}.db");
        if (File.Exists(file) && !again) return null;
        var half = file + ".new";
        try
        {
            Directory.CreateDirectory(folder);
            File.Delete(half);
            _db.Run("VACUUM INTO $1", half);
            File.Move(half, file, true);
            foreach (var old in Directory.GetFiles(folder, DailyName + "*.db").OrderDescending(StringComparer.Ordinal).Skip(DailyKept)) File.Delete(old);
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException or SqliteException or ArgumentException or NotSupportedException)
        { throw new ShopException($"Today's backup could not be saved in {folder}: {x.Message}"); }
        return file;
    }

    /// <summary>When the newest daily copy in this folder was made.</summary>
    public static DateTime? LastDaily(string folder) => !Directory.Exists(folder) ? null : Directory.GetFiles(folder, DailyName + "*.db").Max() is { } f ? File.GetLastWriteTime(f) : null;

    // --------------------------------------------------------------- the clock

    /// <summary>
    /// The time of the last bill when that lies in the future. An old computer with an empty battery forgets the date, and every
    /// receipt and report would be filed under the wrong day.
    /// </summary>
    public DateTime? ClockIsBehind => _db.Query("SELECT MAX(created_at) AS at FROM document", r => r.Text("at")).FirstOrDefault() is { Length: > 0 } s
        && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var last) && last > Now.AddMinutes(10) ? last : null;
}
