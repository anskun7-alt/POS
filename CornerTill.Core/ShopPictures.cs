namespace CornerTill.Core;

public sealed partial class Shop
{
    /// <summary>The longest a picture may be as text: about 300 KB of picture. The screens shrink it well below this first.</summary>
    public const int PictureLimit = 400_000;

    /// <summary>The product's picture as base64 (PNG or JPG), or null.</summary>
    public string? Picture(long productId) =>
        _db.Query("SELECT data FROM product_picture WHERE product_id = $1", r => r.Text("data"), productId).FirstOrDefault();

    /// <summary>Products that have a picture.</summary>
    public HashSet<long> WithPictures() => [.. _db.Query("SELECT product_id FROM product_picture", r => r.Long("product_id"))];

    /// <summary>Puts a picture on a product, or takes it off with null.</summary>
    public void SetPicture(long productId, string? base64)
    {
        if (_db.Scalar("SELECT COUNT(*) FROM product WHERE id = $1", productId) == 0) throw new ShopException("Save the product first.");
        if (base64 == null) { _db.Run("DELETE FROM product_picture WHERE product_id = $1", productId); return; }
        if (base64.Length > PictureLimit) throw new ShopException("This picture is too big. Choose a smaller one.");
        byte[] bytes;
        try { bytes = Convert.FromBase64String(base64); } catch (FormatException) { throw new ShopException("This is not a picture."); }
        var png = bytes.Length > 8 && bytes[0] == 0x89 && bytes[1] == 'P' && bytes[2] == 'N' && bytes[3] == 'G';
        var jpg = bytes.Length > 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF;
        if (!png && !jpg) throw new ShopException("Choose a PNG or JPG picture.");
        _db.Run("INSERT INTO product_picture (product_id, data, updated_at) VALUES ($1, $2, $3) ON CONFLICT(product_id) DO UPDATE SET data = $2, updated_at = $3", productId, base64, Now);
    }
}
