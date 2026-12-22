using Microsoft.Data.Sqlite;

namespace CornerTill.Core;

/// <summary>What is inside a backup, so the right one is chosen.</summary>
public record BackupInfo(string ShopName, int Products, int Bills, DateTime? LastBill);

public sealed partial class Shop
{
    /// <summary>Looks into a backup without changing it. Refuses a file that is something else, is damaged or comes from a newer program.</summary>
    public static BackupInfo ReadBackup(string file)
    {
        // Read from a copy: the file may be on a USB stick that cannot be written.
        var copy = Path.Combine(Path.GetTempPath(), $"cornertill-{Guid.NewGuid():N}.db");
        try
        {
            File.Copy(file, copy);
            File.SetAttributes(copy, FileAttributes.Normal);
            using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = copy, Pooling = false }.ToString());
            c.Open();
            object? One(string sql) { using var q = c.CreateCommand(); q.CommandText = sql; return q.ExecuteScalar(); }
            var version = Convert.ToInt32(One("PRAGMA user_version"));
            if (version < 1 || Convert.ToInt32(One("SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name IN ('setting','product','document','user')")) != 4)
                throw new ShopException("This file is not a CornerTill backup.");
            if (version > Db.Version) throw new ShopException("This backup was made by a newer CornerTill. Please update the program first.");
            if (One("PRAGMA integrity_check") as string != "ok") throw new ShopException("This backup is damaged and cannot be used. Choose another one.");
            return new(One("SELECT value FROM setting WHERE key = 'shop.name'") as string ?? "My shop", Convert.ToInt32(One("SELECT COUNT(*) FROM product WHERE deleted = 0")),
                Convert.ToInt32(One("SELECT COUNT(*) FROM document WHERE is_refund = 0")), DateTime.TryParse(One("SELECT MAX(created_at) FROM document") as string, out var d) ? d : null);
        }
        catch (SqliteException) { throw new ShopException("This file is not a CornerTill backup, or it is damaged."); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { throw new ShopException("The backup could not be read: " + x.Message); }
        finally { try { File.Delete(copy); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { } }
    }

    /// <summary>
    /// Puts a backup in the place of the shop's data. A copy of what is there now is saved beside it first. This shop is closed
    /// and the one to go on with is given back; when anything goes wrong that is the old data, with the reason.
    /// </summary>
    public (Shop Shop, string Saved, string? Problem) Restore(string data, string backup)
    {
        ReadBackup(backup);
        data = Path.GetFullPath(data);
        if (string.Equals(data, Path.GetFullPath(backup), StringComparison.OrdinalIgnoreCase)) throw new ShopException("This is the data the program is using now. Choose a backup.");
        var saved = Path.Combine(Path.GetDirectoryName(data)!, $"Before restore {Now:dd-MM-yyyy HHmmss}.db");
        var (fresh, old) = (data + ".new", data + ".old");
        try
        {
            File.Copy(backup, fresh, true);
            File.SetAttributes(fresh, FileAttributes.Normal);
            File.Delete(old);
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { throw new ShopException("The backup could not be copied: " + x.Message); }
        Backup(saved);
        Dispose();
        var moved = false;
        try
        {
            File.Move(data, old);
            moved = true;
            Sides(data);
            File.Move(fresh, data);
            var shop = new Shop(data, _clock);
            shop.Note("Data", "A backup was brought back", $"{Path.GetFileName(backup)}, by {CurrentUser.Name}. What was here before is in {Path.GetFileName(saved)}");
            try { File.Delete(old); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
            return (shop, saved, null);
        }
        catch (Exception x)
        {
            if (moved) { Sides(data); File.Move(old, data, true); }
            return (new Shop(data, _clock), saved, x.Message);
        }
    }

    /// <summary>SQLite's two side files belong to the old data and must not meet the new.</summary>
    static void Sides(string data) { File.Delete(data + "-wal"); File.Delete(data + "-shm"); }
}
