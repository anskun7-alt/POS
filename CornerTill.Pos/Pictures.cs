using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CornerTill.Core;

namespace CornerTill.Pos;

/// <summary>Product pictures: shrunk once when chosen, read from the shop's data and kept in memory while the program runs.</summary>
static class Pictures
{
    static readonly Dictionary<long, ImageSource?> _seen = [];
    static HashSet<long>? _with;

    /// <summary>A file made small: at most this many dots on its longest side, as JPG (photos) in base64.</summary>
    public static string Shrink(string file, int longest = 320)
    {
        try
        {
            using var f = File.OpenRead(file);
            var all = BitmapDecoder.Create(f, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
            BitmapSource pic = all.Frames.MaxBy(x => x.PixelWidth)!;
            var by = Math.Min(1, (double)longest / Math.Max(pic.PixelWidth, pic.PixelHeight));
            if (by < 1) pic = new TransformedBitmap(pic, new ScaleTransform(by, by));
            // A JPG has no see-through parts: put a picture with them on white.
            if (pic.Format != PixelFormats.Bgr24 && pic.Format != PixelFormats.Bgr32)
            {
                var draw = new DrawingVisual();
                using (var c = draw.RenderOpen()) { c.DrawRectangle(Brushes.White, null, new(0, 0, pic.PixelWidth, pic.PixelHeight)); c.DrawImage(pic, new(0, 0, pic.PixelWidth, pic.PixelHeight)); }
                var flat = new RenderTargetBitmap(pic.PixelWidth, pic.PixelHeight, 96, 96, PixelFormats.Pbgra32);
                flat.Render(draw);
                pic = flat;
            }
            var jpg = new JpegBitmapEncoder { QualityLevel = 82 };
            jpg.Frames.Add(BitmapFrame.Create(pic));
            using var to = new MemoryStream();
            jpg.Save(to);
            return Convert.ToBase64String(to.ToArray());
        }
        catch (Exception x) when (x is NotSupportedException or IOException or ArgumentException or UnauthorizedAccessException or InvalidOperationException)
        {
            throw new ShopException("This file is not a picture that can be used. Choose a PNG or JPG.");
        }
    }

    public static ImageSource? From(string? base64)
    {
        if (string.IsNullOrEmpty(base64)) return null;
        try
        {
            var pic = BitmapFrame.Create(new MemoryStream(Convert.FromBase64String(base64)), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            pic.Freeze();
            return pic;
        }
        catch (Exception x) when (x is NotSupportedException or FormatException or ArgumentException) { return null; }
    }

    /// <summary>The product's picture, or null. Asks the data file only for products that have one.</summary>
    public static ImageSource? Of(long productId)
    {
        _with ??= Ui.Shop.WithPictures();
        if (!_with.Contains(productId)) return null;
        if (!_seen.TryGetValue(productId, out var pic)) _seen[productId] = pic = From(Ui.Shop.Picture(productId));
        return pic;
    }

    /// <summary>After a picture was put on or taken off.</summary>
    public static void Changed(long productId) { _seen.Remove(productId); _with = null; }
}
