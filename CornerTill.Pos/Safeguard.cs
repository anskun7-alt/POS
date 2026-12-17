using System.IO;
using System.Windows.Threading;
using CornerTill.Core;

namespace CornerTill.Pos;

/// <summary>Keeps the sale on the screen safe from a power cut, makes the daily copy and looks at the clock.</summary>
static class Safeguard
{
    static Shop S => Ui.Shop;
    static DispatcherTimer? _timer;
    static bool _started;

    // ------------------------------------------------ the sale on the screen

    /// <summary>The sale changed: it is written down a moment later, when nothing else is going on.</summary>
    public static void Changed()
    {
        if (_timer == null)
        {
            _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
            _timer.Tick += (_, _) => { _timer.Stop(); Ui.Try(() => S.KeepDraft(Ui.Order)); };
        }
        _timer.Stop();
        _timer.Start();
    }

    /// <summary>The sale is being finished: from here on it must not be written down any more.</summary>
    public static void Stop() => _timer?.Stop();

    // -------------------------------------------------------------- the start

    /// <summary>Once after the program starts: the sale that was open when the power went off, or an empty one.</summary>
    public static Order FirstOrder()
    {
        if (_started) return S.NewOrder();
        _started = true;
        if (S.TakeDraft() is not { } o) return S.NewOrder();
        Ui.Main.Toast("The program was closed in the middle of this sale. It is back.");
        return o;
    }

    public static async Task CheckClock()
    {
        if (_clockSeen || S.ClockIsBehind is not { } last) return;
        _clockSeen = true;
        await Ui.Confirm("Is the date right?", $"This computer says it is {S.Now:dd-MM-yyyy HH:mm}, but the last receipt was made on {last:dd-MM-yyyy HH:mm}.\n\nPut the date and time right in Windows before you sell, or the receipts and reports go under the wrong day.", "I have looked");
    }
    static bool _clockSeen;

    // --------------------------------------------------------- the daily copy

    public static string Folder => S.Setting("backup.folder") is { Length: > 0 } f ? f : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "CornerTill backups");

    /// <summary>At the start (the first one of the day) and again when the program is closed. A missing USB stick never stops the shop.</summary>
    public static string? Copy(bool again)
    {
        try { S.DailyBackup(Folder, again); return null; } catch (ShopException x) { return x.Message; }
    }
}
