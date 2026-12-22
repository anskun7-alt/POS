using System.Windows;
using System.Windows.Controls;

namespace CornerTill.Pos;

/// <summary>Simple, classic or product tiles: each person may change at any time, also in the middle of a sale.</summary>
static class LayoutChoice
{
    public static readonly (string Key, string Name, string What)[] All =
    [
        ("easy", "Simple", "Few big buttons, your own quick buttons and cash notes. The rest is under More."),
        ("standard", "Classic", "The full old-style till: every button at once, payment types on the right."),
        ("visual", "Product tiles", "For touch: the order on the left, groups and products as coloured tiles."),
    ];

    public static async Task Ask()
    {
        var now = Ui.Shop.Layout;
        var picked = now;
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        Button? first = null;
        foreach (var (key, name, what) in All)
        {
            var title = Ui.T(name, 17, true);
            var state = Ui.T(key == now ? "In use now" : "", 12, true, "Success");
            var text = Ui.T(what, 13, false, "FgDim", true);
            text.VerticalAlignment = VerticalAlignment.Top;
            var b = Ui.B(Ui.Grid("auto,auto,*", "", Picture(key).At(), Ui.Grid("", "*,auto", title, state.At(0, 1)).Margin(0, 12, 0, 6).At(1), text.At(2)), () => { picked = key; Ui.Main.Finish(); });
            (b.Width, b.Height, b.Padding, b.Margin) = (268, 250, new(14), new(row.Children.Count == 0 ? 0 : 12, 0, 0, 0));
            b.HorizontalContentAlignment = HorizontalAlignment.Stretch; b.VerticalContentAlignment = VerticalAlignment.Stretch;
            if (key == now) { b.Res(Control.BorderBrushProperty, "Success"); b.BorderThickness = new(2); first = b; }
            row.Children.Add(b);
        }
        var body = Ui.Col(row, Ui.T("The sale on the screen stays as it is. Only your own screen changes; each cashier has their own choice.", 13, false, "FgDim").Margin(0, 14, 0, 0));
        if (!await Ui.Main.Ask("Which sale screen do you like?", body, () => { }, "Keep it as it is", focus: first, cancelText: null) || picked == now) return;
        Ui.Shop.Layout = picked;
        Ui.Main.ToSale();
        // The other screen is shown first, so the question is about something that can be seen.
        if (picked != Classic && !await Sure(All.First(x => x.Key == picked).Name, "This is your screen now, with the sale as it was."))
        {
            Ui.Shop.Layout = Classic;
            Ui.Main.ToSale();
            Ui.Main.Toast("Back to the Classic screen.");
            return;
        }
        Ui.Main.Toast($"Layout: {All.First(x => x.Key == picked).Name}. Press Layout to change it again.");
    }

    /// <summary>The till starts with this one. Any other screen is somebody's own choice, and is asked about once it is chosen.</summary>
    public const string Classic = "standard";

    static Task<bool> Sure(string name, string what) => Ui.Main.Ask($"Keep the {name} screen?",
        Ui.T($"{what}\n\nThe till normally uses the Classic screen. Are you sure you want to keep {name}?", 16, wrap: true), () => { }, $"Keep {name}", cancelText: "Back to Classic");

    /// <summary>A manager chooses the screen every cashier starts with (Settings). Anything but Classic is asked about, and it is written down.</summary>
    public static async Task ForAll(System.Windows.Controls.ComboBox box)
    {
        var s = Ui.Shop;
        var (was, picked) = (s.Layout, All[box.SelectedIndex].Key);
        if (picked == was) return;
        if (picked != Classic && !await Sure(All[box.SelectedIndex].Name, "Every cashier will start with this screen, and each one's own choice is forgotten."))
        {
            box.SelectedIndex = Array.FindIndex(All, x => x.Key == was);
            return;
        }
        s.SetForAll("layout", picked);
        s.Note("Settings", "Sale screen for everybody", $"{All.First(x => x.Key == was).Name} → {All[box.SelectedIndex].Name}");
        Ui.Main.Toast("Every cashier now starts with this screen");
    }

    /// <summary>A small drawing of the screen.</summary>
    static FrameworkElement Picture(string key)
    {
        static Border Box(string colour, double h = double.NaN) => new Border { Height = h, CornerRadius = new(2), Margin = new(1.5) }.Res(Border.BackgroundProperty, colour);
        static UIElement Tiles(int cols, int count, double h, params string[] colours)
        {
            var g = new System.Windows.Controls.Primitives.UniformGrid { Columns = cols, VerticalAlignment = VerticalAlignment.Top };
            for (var i = 0; i < count; i++) g.Children.Add(Box(colours[i % colours.Length], h));
            return g;
        }
        static UIElement Lines(int n) { var s = new StackPanel(); for (var i = 0; i < n; i++) s.Children.Add(Box("TileBg", 7)); return s; }
        var inside = key switch
        {
            "easy" => Ui.Grid("12,*", "3*,2*", Box("TileBg").At(0, 0, 1, 2), Lines(5).At(1), Ui.Col(Tiles(4, 4, 11, "TileBg"), Tiles(3, 6, 13, "Accent"), Box("Green", 18), Tiles(4, 4, 10, "TileBg")).At(1, 1)),
            "standard" => Ui.Grid("12,*", "3*,2*", Box("TileBg").At(0, 0, 1, 2), Lines(5).At(1), Ui.Col(Tiles(4, 4, 12, "TileBg"), Box("TileBg", 10), Box("TileBg", 10), Box("TileBg", 10), Tiles(4, 8, 8, "TileBg"), Box("Green", 12)).At(1, 1)),
            _ => Ui.Grid("16,*", "2*,3*", Tiles(9, 9, 12, "TileBg").At(0, 0, 1, 2), Lines(6).At(1), Tiles(4, 16, 17, "Accent", "Green", "TileBg").At(1, 1)),
        };
        var p = Ui.Panel(inside, "BgDark", pad: 4);
        p.CornerRadius = new(5);
        p.Height = 116;
        return p;
    }
}
