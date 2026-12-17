namespace CornerTill.Core;

/// <summary>
/// A colour logo made for a receipt printer, which can only print a dot or leave it white.
/// The picture is split into dark and light at the point that separates it best. When most of it is dark
/// (a light sign on a coloured square) the two are swapped, so the sign is black and the square stays white paper.
/// </summary>
public static class BlackPicture
{
    /// <param name="bgra">Blue, green, red, alpha for every dot.</param>
    /// <returns>One byte a dot: 0 = black, 255 = white.</returns>
    public static byte[] From(byte[] bgra)
    {
        var n = bgra.Length / 4;
        var light = new byte[n];
        var count = new long[256];
        long shown = 0, sum = 0;
        for (var i = 0; i < n; i++)
        {
            light[i] = (byte)((bgra[i * 4] * 114 + bgra[i * 4 + 1] * 587 + bgra[i * 4 + 2] * 299) / 1000);
            if (bgra[i * 4 + 3] < 128) continue; // see-through is paper
            count[light[i]]++; shown++; sum += light[i];
        }
        // Otsu: the split with the largest difference between the dark and the light part.
        var (split, best, dark, darkSum) = (127, -1.0, 0L, 0L);
        for (var v = 0; v < 255; v++)
        {
            dark += count[v]; darkSum += v * count[v];
            if (dark == 0 || dark == shown) continue;
            var apart = (double)darkSum / dark - (double)(sum - darkSum) / (shown - dark);
            var score = (double)dark * (shown - dark) * apart * apart;
            if (score > best) (best, split) = (score, v);
        }
        long darkDots = 0;
        for (var v = 0; v <= split; v++) darkDots += count[v];
        var swap = best > 0 && darkDots * 2 > shown;
        var result = new byte[n];
        for (var i = 0; i < n; i++) result[i] = bgra[i * 4 + 3] >= 128 && light[i] <= split != swap ? (byte)0 : (byte)255;
        return result;
    }
}