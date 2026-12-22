using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CornerTill.Core;

namespace CornerTill.Pos;

/// <summary>
/// A barcode that is on no product. Most often the product is on the list already and only its barcode was never saved, so that
/// is asked first: choose it once, and the till knows the barcode from then on. A new product is the second way.
/// </summary>
static class UnknownBarcode
{
    static Shop S => Ui.Shop;

    /// <param name="stock">For a stock paper: products that are switched off count too, services do not.</param>
    /// <returns>The product as it is now, or null when it was cancelled.</returns>
    public static async Task<Product?> Ask(string code, bool stock = false)
    {
        var all = S.Products(!stock).Where(p => !stock || !p.IsService).ToList();
        var near = ScanCode.Near(all, code);
        Product? found = null;
        var isNew = false;

        var head = Ui.T("", 15, wrap: true);
        var box = Ui.Box("", "Type a part of its name, or its code");
        box.Height = 44; box.FontSize = 16;
        var hint = Ui.T("", 13, false, "FgDim", true);
        var list = new ListBox { Height = 300, Focusable = false };
        void Fill()
        {
            list.Items.Clear();
            var q = box.Text.Trim();
            // Nothing typed yet: what the scanner may have read only half of, else what has no barcode at all.
            var show = q != "" ? all.Where(p => p.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) || p.Code == q) : near.Count > 0 ? near : all.Where(p => !p.AllBarcodes.Any());
            foreach (var p in show.Take(60))
                list.Items.Add(new ListBoxItem { Tag = p, Focusable = false, Content = Ui.Grid("", "*,auto,100", Ui.T(p.Name, 15, true), Ui.T(p.AllBarcodes.Any() ? "" : "no barcode yet", 12, false, "FgDim").Margin(10, 0, 10, 0).At(0, 1), Price(p)) });
            // Only what somebody typed is chosen by itself: a late Enter from the scanner must never pick a product.
            if (q != "" && list.Items.Count > 0) list.SelectedIndex = 0;
            hint.Text = q != "" ? list.Items.Count == 0 ? "Nothing found. Is it new? Press New product." : "" : near.Count > 0 ? "The scanner may have read only a part of the barcode. Scan it again, or choose:" : "Products without a barcode:";
        }
        static TextBlock Price(Product p) { var t = Ui.T(Ui.M(p.PriceWithTax), 14); t.HorizontalAlignment = HorizontalAlignment.Right; return t.At(0, 2); }
        void Say() => head.Text = $"No product has the barcode {code} yet. Is it one of your products? Choose it, and its barcode is remembered.";
        box.TextChanged += (_, _) => Fill();
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Up or Key.Down) || list.Items.Count == 0) return;
            list.SelectedIndex = Math.Clamp(list.SelectedIndex + (e.Key == Key.Up ? -1 : 1), 0, list.Items.Count - 1);
            list.ScrollIntoView(list.SelectedItem);
            e.Handled = true;
        };
        list.MouseDoubleClick += (_, _) => { if (list.SelectedItem != null) Ui.Main.Press(); };
        Say(); Fill();

        var body = Ui.Col(head.Margin(0, 0, 0, 12), box, hint.Margin(0, 10, 0, 6), list);
        body.Width = 620;
        var add = Ui.B(Ui.Label(Glyph.Add, "New product", 15), () => { isNew = true; Ui.Main.Finish(); });
        add.MinHeight = 44;
        var asked = Ui.Main.Ask("Which product is this?", body, () => { if (list.SelectedItem == null) throw new ShopException("Choose the product first, or press New product."); }, "This is it", focus: box, extra: add);
        Ui.Main.TakeScans(raw =>
        {
            // Scanned again, and this time the whole barcode was read.
            if (ScanCode.Find(all, raw) is var (p, _)) { found = p; code = raw; Ui.Main.Finish(); return; }
            code = raw;
            near = ScanCode.Near(all, code);
            Say(); Fill();
        });
        if (!await asked) return null;
        if (found != null) return found;

        var keep = ScanCode.ToKeep(code);
        if (isNew)
        {
            var made = new Product { Code = S.NextProductCode(), Barcodes = [keep] };
            return await Forms.Product(made) ? Fresh(made.Id) : null;
        }
        var chosen = (Product)((ListBoxItem)list.SelectedItem!).Tag;
        // Half a barcode is not a barcode: the product is right, but this is not saved on it.
        if (near.Any(p => p.Id == chosen.Id)) return chosen;
        await Remember(chosen, keep);
        return Fresh(chosen.Id);
    }

    /// <summary>A change to a product, so a cashier needs a manager for it. Without one the product is still sold; it is asked again next time.</summary>
    static async Task Remember(Product p, string code)
    {
        try
        {
            if (!await Counter.Allowed("product")) { Ui.Main.Toast($"The barcode was not saved on {p.Name}: a manager must allow it."); return; }
            S.AddBarcode(p.Id, code);
            Ui.Main.Toast($"{p.Name} now has the barcode {code}");
        }
        catch (ShopException x) { Ui.Main.Toast($"The barcode was not saved. {x.Message}", "Danger"); }
    }

    static Product Fresh(long id) => S.Products().First(p => p.Id == id);
}
