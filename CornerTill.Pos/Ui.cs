using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using CornerTill.Core;

namespace CornerTill.Pos;

/// <summary>Symbols from the icon font that comes with Windows.</summary>
static class Glyph
{
    public const string More = "\uE712";
    public const string Search = "\uE721", Person = "\uE77B", Transfer = "\uE8AB", Tag = "\uE8EC", Edit = "\uE70F", Comment = "\uE90A",
        Add = "\uE710", Refund = "\uE7A7", Menu = "\uE700", Trash = "\uE74D", X = "\uE711", Lock = "\uE72E", Unlock = "\uE785", Repeat = "\uE8EE",
        Home = "\uE80F", Left = "\uE76B", Right = "\uE76C", First = "\uE892", Last = "\uE893", Back = "\uE72B", Keyboard = "\uE765", Settings = "\uE713",
        Full = "\uE740", Power = "\uE7E8", Card = "\uE8C7", History = "\uE81C", Doc = "\uE8A5", Print = "\uE749", Down = "\uE74B", Box = "\uE7B8",
        Bag = "\uE7BF", Dine = "\uED56", Folder = "\uEC50", NewFolder = "\uE8F4", Chart = "\uE9D9", Ok = "\uE73E", People = "\uE716", Calendar = "\uE787",
        Scan = "\uE8FE", Font = "\uE8D2", Hash = "\uE8EF", Star = "\uE734", Refresh = "\uE72C", Clock = "\uE823", Cash = "cash", Shop = "\uE719",
        Copy = "\uE8C8", Minus = "\uE738", Percent = "\uE94C", Out = "\uF3B1", Cancelled = "\uE733", Back2 = "\uE750", Save = "\uE74E", Chat = "\uE8BD", Sun = "\uE706", Moon = "\uE708";
}

/// <summary>Small helpers so every screen is built from the same parts.</summary>
static class Ui
{
    public static Shop Shop = null!;
    public static MainView Main = null!;
    /// <summary>The sale on the screen; stays while other screens are open.</summary>
    public static Order Order = new();

    public static string M(long paisa) => Money.Format(paisa);
    public static string Q(long qty) => Money.FormatQty(qty);

    // ------------------------------------------------------------------ parts

    public static T Res<T>(this T e, DependencyProperty p, string key) where T : FrameworkElement { e.SetResourceReference(p, key); return e; }
    public static T At<T>(this T e, int row = 0, int col = 0, int rowSpan = 1, int colSpan = 1) where T : UIElement
    {
        e.SetValue(System.Windows.Controls.Grid.RowProperty, row); e.SetValue(System.Windows.Controls.Grid.ColumnProperty, col);
        e.SetValue(System.Windows.Controls.Grid.RowSpanProperty, rowSpan); e.SetValue(System.Windows.Controls.Grid.ColumnSpanProperty, colSpan);
        return e;
    }
    public static T Dock<T>(this T e, Dock d) where T : UIElement { DockPanel.SetDock(e, d); return e; }
    public static T Margin<T>(this T e, double l, double t, double r, double b) where T : FrameworkElement { e.Margin = new(l, t, r, b); return e; }

    public static TextBlock T(string text, double size = 14, bool bold = false, string? color = null, bool wrap = false)
    {
        var t = new TextBlock
        {
            Text = text, FontSize = size, FontWeight = bold ? FontWeights.Bold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
        };
        return color == null ? t : t.Res(TextBlock.ForegroundProperty, color);
    }

    public static TextBlock Title(string text) { var t = T(text, 21); t.FontFamily = new("Segoe UI Light"); t.Margin = new(10, 8, 10, 8); return t; }

    public static TextBlock Icon(string glyph, double size = 16, string? color = null)
    {
        // Windows has no banknote symbol: cash is the shop's own currency sign.
        if (glyph == Glyph.Cash) { var c = T(Shop.Setting("shop.currency"), size * 0.85, true, color); c.HorizontalAlignment = HorizontalAlignment.Center; return c; }
        var t = T(glyph, size, false, color);
        t.FontFamily = (FontFamily)Application.Current.Resources["IconFont"];
        t.HorizontalAlignment = HorizontalAlignment.Center;
        return t;
    }

    public static StackPanel Row(params UIElement[] items) => Stack(Orientation.Horizontal, items);
    public static StackPanel Col(params UIElement[] items) => Stack(Orientation.Vertical, items);
    static StackPanel Stack(Orientation o, UIElement[] items)
    {
        var s = new StackPanel { Orientation = o };
        foreach (var i in items) s.Children.Add(i);
        return s;
    }

    /// <summary>Sizes: "*", "2*", "auto" or pixels, rows and columns parted by commas.</summary>
    public static Grid Grid(string rows, string cols, params UIElement[] items)
    {
        var g = new Grid();
        var c = new GridLengthConverter();
        if (rows != "") foreach (var r in rows.Split(',')) g.RowDefinitions.Add(new() { Height = (GridLength)c.ConvertFromInvariantString(r)! });
        if (cols != "") foreach (var r in cols.Split(',')) g.ColumnDefinitions.Add(new() { Width = (GridLength)c.ConvertFromInvariantString(r)! });
        foreach (var i in items) g.Children.Add(i);
        return g;
    }

    public static Border Panel(UIElement child, string bg = "BgDark", double line = 1, double pad = 0)
    {
        var b = new Border { Child = child, BorderThickness = new(line), Padding = new(pad) };
        return b.Res(Border.BackgroundProperty, bg).Res(Border.BorderBrushProperty, "Line");
    }

    public static Border Line() => new Border { Height = 1, SnapsToDevicePixels = true }.Res(Border.BackgroundProperty, "Line");

    public static FrameworkElement Label(string? glyph, string text, double size = 13, double icon = 15) => glyph == null ? T(text, size)
        : Row(Icon(glyph, icon).Margin(0, 1, text == "" ? 0 : 9, 0), T(text, size));

    public static Button B(object content, Action click, string? style = null, string? tip = null)
    {
        var b = new Button { Content = content is string s ? T(s, 14) : content, ToolTip = tip };
        if (style != null) b.Style = (Style)Application.Current.Resources[style];
        b.Click += (_, _) => Try(click);
        return b;
    }

    /// <summary>Switches between the dark and the light look. It names the look that one touch gives.</summary>
    public static Button ThemeButton()
    {
        Button b = null!;
        FrameworkElement Face() => App.IsLight ? Label(Glyph.Moon, "Dark", 14, 17) : Label(Glyph.Sun, "Light", 14, 17);
        b = B(Face(), () => { App.SwitchTheme(); b.Content = Face(); }, "Flat", "Switch between the dark and the light look");
        b.Focusable = false; // the scan box keeps the typing cursor
        return b;
    }

    /// <summary>The tall button with the symbol above its name.</summary>
    public static Button Big(string glyph, string text, Action click, string? tip = null)
    {
        var name = T(text, 13);
        name.HorizontalAlignment = HorizontalAlignment.Center;
        name.MaxWidth = 150;
        return B(Col(Icon(glyph, 19).Margin(0, 2, 0, 5), name), click, "Big", tip);
    }

    public static TextBox Box(string text = "", string hint = "", double width = double.NaN) => new()
    {
        Text = text, Tag = hint, Width = width, HorizontalAlignment = double.IsNaN(width) ? HorizontalAlignment.Stretch : HorizontalAlignment.Left,
    };

    public static CheckBox Switch(string text, bool on, Action<bool>? changed = null)
    {
        var c = new CheckBox { Content = T(text), IsChecked = on, Margin = new(0, 6, 0, 6), HorizontalAlignment = HorizontalAlignment.Left };
        if (changed != null) c.Click += (_, _) => { var v = c.IsChecked == true; if (!Try(() => changed(v))) c.IsChecked = !v; };
        return c;
    }

    public static ComboBox Pick<TItem>(IEnumerable<TItem> items, Func<TItem, bool> chosen, double width = 300)
    {
        var list = items.ToList();
        return new() { ItemsSource = list, SelectedItem = list.FirstOrDefault(chosen), Width = width, HorizontalAlignment = HorizontalAlignment.Left };
    }

    public static FrameworkElement Field(string label, UIElement input) => Col(T(label, 13, false, "FgDim").Margin(0, 8, 0, 4), input);

    public static DataGrid Table(params (string Header, string Path, double Width, bool Right)[] cols)
    {
        var g = new DataGrid();
        foreach (var c in cols)
        {
            var col = new DataGridTextColumn
            {
                Header = c.Header, Binding = new Binding(c.Path), Width = c.Width <= 0 ? new DataGridLength(c.Width == 0 ? 1 : -c.Width, DataGridLengthUnitType.Star) : c.Width,
            };
            col.MinWidth = c.Width <= 0 ? 140 : c.Width * 0.95; // a wide list scrolls sideways instead of cutting every column short
            var style = new Style(typeof(TextBlock));
            style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
            if (c.Right)
            {
                style.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Right));
                col.HeaderStyle = (Style)Application.Current.Resources["HeaderRight"];
            }
            if (c.Header == "User") style.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, new Binding(c.Path))); // a long name is cut short
            col.ElementStyle = style;
            g.Columns.Add(col);
        }
        return g;
    }

    public static Brush Colour(string hex, string fallback = "TileBg")
    {
        try { if (hex != "") return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); } catch (FormatException) { }
        return (Brush)Application.Current.FindResource(fallback);
    }

    // --------------------------------------------------------------- messages

    /// <summary>Runs it; a refusal becomes a message on the screen. True when it went through.</summary>
    public static bool Try(Action work)
    {
        try { work(); return true; }
        catch (ShopException x) { Main.Toast(x.Message, "Danger"); return false; }
    }

    public static void Error(Exception x) => Main?.Toast(x is ShopException ? x.Message : "Something went wrong: " + x.Message, "Danger");

    /// <summary>For steps that ask something on the way.</summary>
    public static async void Go(Func<Task> work)
    {
        try { await work(); } catch (ShopException x) { Main.Toast(x.Message, "Danger"); }
    }

    public static Task<bool> Confirm(string title, string text, string ok = "Yes", bool danger = false)
    {
        var t = T(text, 16, wrap: true);
        t.MaxWidth = 620;
        return Main.Ask(title, t, () => { }, ok, danger);
    }

    /// <summary>The number pad in a dialog. null = cancelled.</summary>
    public static async Task<string?> Number(string title, string start, string note = "", bool secret = false)
    {
        var box = Box(start);
        box.FontSize = 30; box.FontWeight = FontWeights.Bold; box.TextAlignment = TextAlignment.Right; box.Height = 56;
        FrameworkElement shown = box;
        if (secret)
        {
            var dots = T("", 30, true);
            dots.HorizontalAlignment = HorizontalAlignment.Center;
            box.TextChanged += (_, _) => dots.Text = new string('\u25CF', box.Text.Length);
            box.Opacity = 0;
            shown = Grid("", "", Panel(dots), box);
        }
        var body = Col(shown, new NumPad(() => box, () => Main.Press()).Margin(0, 10, -5, 0));
        if (note != "") body.Children.Insert(0, T(note, 14, false, "FgDim", true).Margin(0, 0, 0, 8));
        body.Width = 265;
        var ok = await Main.Ask(title, body, () => { }, "OK", focus: box);
        return ok ? box.Text : null;
    }

    public static long Amount(string text) => Money.TryParse(text, out var v) ? v : throw new ShopException("Enter a valid amount.");
}

/// <summary>Number pad: digits, minus, point, and delete / clear / enter down the side.</summary>
class NumPad : Grid
{
    public NumPad(Func<TextBox> box, Action enter, double key = 60)
    {
        for (var i = 0; i < 4; i++) { RowDefinitions.Add(new() { Height = new(key) }); ColumnDefinitions.Add(new() { Width = new(key + (i == 3 ? 12 : 6)) }); }
        HorizontalAlignment = HorizontalAlignment.Left;
        for (var n = 1; n <= 9; n++) Digit(n.ToString(), (n - 1) / 3, (n - 1) % 3);
        Digit("-", 3, 0); Digit("0", 3, 1); Digit(".", 3, 2);
        Children.Add(Ui.B(Ui.Icon(Glyph.Back2, 18), () =>
        {
            var b = box();
            if (b.SelectionLength > 0) b.SelectedText = "";
            else if (b.Text.Length > 0) b.Text = b.Text[..^1];
            b.CaretIndex = b.Text.Length;
        }, "Key").At(0, 3));
        Children.Add(Ui.B("C", () => box().Clear(), "Key").At(1, 3));
        var go = Ui.B(Ui.Icon("\uE751", 22), enter, "Key").At(2, 3, 2);
        Children.Add(go.Res(Control.BackgroundProperty, "Accent"));

        void Digit(string d, int r, int c) => Children.Add(Ui.B(Ui.T(d, 24, true), () =>
        {
            var b = box();
            if (d == "-") { b.Text = b.Text.StartsWith('-') ? b.Text[1..] : "-" + b.Text; b.CaretIndex = b.Text.Length; return; }
            if (b.SelectionLength > 0) b.SelectedText = d; else b.Text += d;
            b.SelectionLength = 0;
            b.CaretIndex = b.Text.Length;
        }, "Key").At(r, c));
    }
}

/// <summary>On-screen letters for touch screens. Types into whatever box has the cursor.</summary>
class TouchKeyboard : Border
{
    bool _caps;
    public TouchKeyboard()
    {
        this.Res(BackgroundProperty, "BgDark").Res(BorderBrushProperty, "Line");
        BorderThickness = new(0, 1, 0, 0);
        Padding = new(10, 10, 5, 5);
        Build();
    }

    void Build()
    {
        var rows = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var line in new[] { "1234567890", "qwertyuiop", "asdfghjkl-", "zxcvbnm,.@" })
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var c in line) { var s = (_caps ? char.ToUpper(c) : c).ToString(); row.Children.Add(K(s, () => Type(s))); }
            rows.Children.Add(row);
        }
        var last = new StackPanel { Orientation = Orientation.Horizontal };
        last.Children.Add(K(_caps ? "abc" : "ABC", () => { _caps = !_caps; Build(); }, 110));
        last.Children.Add(K(" ", () => Type(" "), 380));
        last.Children.Add(K("Delete", () => { if (Box is { } b) { if (b.SelectionLength > 0) b.SelectedText = ""; else if (b.CaretIndex > 0) { var i = b.CaretIndex; b.Text = b.Text.Remove(i - 1, 1); b.CaretIndex = i - 1; } } }, 110));
        last.Children.Add(K("Hide", () => Ui.Main.ToggleKeyboard(), 110));
        rows.Children.Add(last);
        Child = rows;
    }

    static TextBox? Box => System.Windows.Input.Keyboard.FocusedElement as TextBox;
    static Button K(string t, Action a, double w = 68) { var b = Ui.B(Ui.T(t, 18, true), a, "Key"); b.Width = w; b.Height = 46; return b; }
    static void Type(string s) { if (Box is not { } b) return; b.SelectedText = s; b.CaretIndex = b.SelectionStart + s.Length; b.SelectionLength = 0; }
}