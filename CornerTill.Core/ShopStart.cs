using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace CornerTill.Core;

/// <summary>
/// "shop.json" beside the program: one program, set up for one shop. It is read once, when the program first starts for that shop,
/// and everything in it can be changed afterwards in the program.
/// </summary>
public class ShopStart
{
    public string Name { get; set; } = "";
    public string Branch { get; set; } = "";
    public string Address { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Manager { get; set; } = "";
    /// <summary>How the receipt numbers look, for example "ddmmyy0000". Left out: the manager chooses at the first start.</summary>
    public string BillFormat { get; set; } = "";
    /// <summary>A picture beside the file.</summary>
    public string Logo { get; set; } = "";
    /// <summary>Data of an earlier program to go on with, copied when this one has none yet.</summary>
    public string StartFrom { get; set; } = "";
    /// <summary>The shop's product list, a .csv file beside this one; see <see cref="Shop.AddStartProducts"/>.</summary>
    public string Products { get; set; } = "";

    public const string FileName = "shop.json";

    public static ShopStart? Read(string folder)
    {
        var file = Path.Combine(folder, FileName);
        if (!File.Exists(file)) return null;
        try
        {
            var s = JsonSerializer.Deserialize<ShopStart>(File.ReadAllText(file), new JsonSerializerOptions { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            return s ?? throw new ShopException("It is empty.");
        }
        catch (Exception x) when (x is JsonException or IOException or UnauthorizedAccessException or ShopException) { throw new ShopException($"{FileName} beside the program cannot be read. {x.Message}"); }
    }

    /// <summary>Only when there is no data yet. The earlier data is copied, never moved or changed.</summary>
    public bool CopyData(string data)
    {
        var old = Environment.ExpandEnvironmentVariables(StartFrom);
        if (old == "" || File.Exists(data) || !File.Exists(old)) return false;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(data))!);
        // Opened only as a copy, with SQLite's side file that holds the newest sales, so the earlier data is not even touched.
        var copy = Path.Combine(Path.GetTempPath(), $"cornertill-{Guid.NewGuid():N}.db");
        try
        {
            File.Copy(old, copy);
            if (File.Exists(old + "-wal")) File.Copy(old + "-wal", copy + "-wal");
            using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = copy, Pooling = false }.ToString());
            c.Open();
            using var q = c.CreateCommand();
            q.CommandText = "PRAGMA integrity_check";
            if (q.ExecuteScalar() as string != "ok") throw new ShopException("The earlier data could not be copied. Close the earlier program and start again.");
            q.CommandText = "VACUUM INTO $1";
            q.Parameters.AddWithValue("$1", data);
            q.ExecuteNonQuery();
        }
        catch (SqliteException x) { File.Delete(data); throw new ShopException("The earlier data could not be copied: " + x.Message); }
        finally { foreach (var f in new[] { copy, copy + "-wal", copy + "-shm" }) try { File.Delete(f); } catch (IOException) { } }
        return true;
    }
}

public sealed partial class Shop
{
    /// <summary>Puts the shop's name, logo and the rest in, once. False when it was done before.</summary>
    public bool SetUp(ShopStart s, string folder)
    {
        if (s.Name == "" || Setting("shop.setup") == s.Name) return false;
        void Put(string key, string value) { if (value != "") Set(key, value); }
        Put("shop.name", s.Name); Put("shop.branch", s.Branch); Put("shop.address", s.Address); Put("shop.phone", s.Phone); if (s.BillFormat != "") Set("bill.format", Core.BillFormat.Check(s.BillFormat));
        if (s.Logo != "" && File.Exists(Path.Combine(folder, s.Logo))) Set("shop.logo", Convert.ToBase64String(File.ReadAllBytes(Path.Combine(folder, s.Logo))));
        if (s.Manager != "" && Users().FirstOrDefault(u => u.IsManager && u.Name == OwnerName) is { } boss) { boss.Name = s.Manager; SaveUser(boss, null); }
        Set("shop.setup", s.Name);
        return true;
    }

    /// <summary>
    /// Reads the shop's product file, once for each version of the file. The sample goods make way for it; products that are
    /// here already (same code or barcode) are updated, never added twice. All or nothing. Null when there was nothing to read.
    /// </summary>
    public (int Added, int Updated, int Samples)? AddStartProducts(ShopStart s, string folder)
    {
        var file = s.Products == "" ? "" : Path.Combine(folder, s.Products);
        if (file == "" || !File.Exists(file)) return null;
        byte[] bytes;
        try { bytes = File.ReadAllBytes(file); } catch (IOException) { throw new ShopException("The file could not be read. Is it open in Excel?"); }
        var mark = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        if (Setting("shop.products") == mark) return null;
        var done = _db.InTransaction(() =>
        {
            var samples = RemoveSampleProducts();
            var (added, updated) = ImportProducts(ParseCsv(System.Text.Encoding.UTF8.GetString(bytes)));
            return (added, updated, samples);
        });
        Set("shop.products", mark);
        return done;
    }
}
