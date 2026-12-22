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
        Copy = "\uE8C8", Minus = "\uE738", Percent = "\uE94C", Star2 = "\uE735", Up = "\uE74A", Layout = "\uE8A9", Help = "\uE897", Phone = "\uE717", Out = "\uF3B1", Cancelled = "\uE733", Back2 = "\uE750", Save = "\uE74E", Chat = "\uE8BD", Sun = "\uE706", Moon = "\uE708",
        Window = "\uE73F", Rename = "\uE8AC", Grip = "\uE784", Online = "\uE774", Drawer = "\uE838";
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
        b.Click += (_, _) => { if (InPlace.Open?.Close(true) != false) Try(click); }; // a figure that is still being typed counts first
        return b;
    }

    /// <summary>Switches between the dark and the light look. It names the look that one touch gives.</summary>
    public static Button ThemeButton(bool tall = false)
    {
        Button b = null!;
        FrameworkElement Face() => (tall, App.IsLight) switch
        {
            (true, var light) => Stacked(light ? Glyph.Moon : Glyph.Sun, light ? "Dark" : "Light"), (_, true) => Label(Glyph.Moon, "Dark", 14, 17), _ => Label(Glyph.Sun, "Light", 14, 17),
        };
        b = B(Face(), () => { App.SwitchTheme(); b.Content = Face(); }, "Flat", "Switch between the dark and the light look");
        b.Focusable = false; // the scan box keeps the typing cursor
        return b;
    }

    /// <summary>The symbol above its name, for a narrow place.</summary>
    public static FrameworkElement Stacked(string glyph, string text)
    {
        var name = T(text, 12);
        name.HorizontalAlignment = HorizontalAlignment.Center;
        return Col(Icon(glyph, 18).Margin(0, 0, 0, 5), name);
    }

    /// <summary>The tall button with the symbol above its name.</summary>
    public static Button Big(string glyph, string text, Action click, string? tip = null)
    {
        var name = T(text, 13);
        name.HorizontalAlignment = HorizontalAlignment.Center;
        name.MaxWidth = 150;
        return B(Col(Icon(glyph, 19).Margin(0, 2, 0, 5), name), click, "Big", tip);
    }

    /// <summary>The line between two panels that can be dragged. The width chosen is kept by the screen that uses it.</summary>
    public static System.Windows.Controls.GridSplitter Splitter() => new() { Style = (Style)Application.Current.Resources["Splitter"] };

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

    /// <summary>
    /// Asks for one number. null = cancelled. The keyboard is enough; the number pad opens only when somebody wants it.
    /// </summary>
    /// <param name="ready">Numbers to choose with one touch. Beside them come − and +, and the up and down keys work too.</param>
    /// <param name="live">What the typed number means, for example "3 × 80.00 = 240.00".</param>
    public static async Task<string?> Number(string title, string start, string note = "", bool secret = false, string[]? ready = null, Func<string, string>? live = null)
    {
        var box = Box(start);
        box.FontSize = 32; box.FontWeight = FontWeights.Bold; box.Height = 64;
        box.TextAlignment = TextAlignment.Right; // also says: no barcodes in here
        NoMinus(box);
        FrameworkElement shown = box;
        if (secret)
        {
            var dots = T("", 30, true);
            dots.HorizontalAlignment = HorizontalAlignment.Center;
            box.TextChanged += (_, _) => dots.Text = new string('\u25CF', box.Text.Length);
            box.Opacity = 0;
            shown = Grid("", "", Panel(dots), box);
        }
        var body = Col();
        body.Width = 336;
        if (note != "") body.Children.Add(T(note, 15, false, "FgDim", true).Margin(0, 0, 0, 12));
        if (ready != null)
        {
            void Put(string text) { box.Text = text; box.Focus(); box.SelectAll(); }
            void Step(int by) { var q = (Money.TryParseQty(box.Text, out var v) ? v : 0) + by * Money.One; if (q > 0) Put(Q(q).Replace(",", "")); }
            Button Side(string glyph, int by) { var b = B(Icon(glyph, 16), () => Step(by), null, by > 0 ? "One more (up key)" : "One less (down key)"); b.Width = 64; b.Height = 64; b.Focusable = false; return b; }
            box.PreviewKeyDown += (_, e) => { if (e.Key is System.Windows.Input.Key.Up or System.Windows.Input.Key.Down) { Step(e.Key == System.Windows.Input.Key.Up ? 1 : -1); e.Handled = true; } };
            box.TextAlignment = TextAlignment.Right;
            shown = Grid("", "auto,*,auto", Side(Glyph.Minus, -1), box.Margin(8, 0, 8, 0).At(0, 1), Side(Glyph.Add, 1).At(0, 2));
            body.Children.Add(shown);
            var chips = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4, Margin = new(0, 10, -6, 0) };
            foreach (var r in ready) { var b = B(T(r, 16), () => Put(r)); b.Height = 42; b.Margin = new(0, 0, 6, 6); b.Focusable = false; chips.Children.Add(b); }
            body.Children.Add(chips);
        }
        else body.Children.Add(shown);
        if (live != null)
        {
            var says = T("", 17, true, "Success");
            says.HorizontalAlignment = HorizontalAlignment.Right;
            void Say() => says.Text = live(box.Text);
            box.TextChanged += (_, _) => Say();
            Say();
            body.Children.Add(says.Margin(0, 8, 0, 0));
        }
        body.Children.Add(new NumPad(() => box, null, 72).Margin(0, 12, 0, 0));
        var ok = await Main.Ask(title, body, () => { }, "OK", focus: box);
        return ok ? box.Text : null;
    }

    /// <summary>Amounts and quantities here are never below zero, so the minus sign cannot even be typed.</summary>
    public static void NoMinus(TextBox box) => box.PreviewTextInput += (_, e) => { if (e.Text.Contains('-')) e.Handled = true; };

    public static long Amount(string text) => Money.TryParse(text, out var v) ? v : throw new ShopException("Enter a valid amount.");
}

/// <summary>
/// Number pad for a touch screen, or for the day the keyboard is broken: digits, minus, point, and delete / clear / enter down
/// the side. It stays closed behind a small button, and each person's choice is remembered.
/// </summary>
class NumPad : StackPanel
{
    /// <param name="enter">A big Enter key, for a screen with no OK button of its own; null = none, OK does that job.</param>
    /// <param name="minus">Only where a figure below zero makes sense.</param>
    public NumPad(Func<TextBox> box, Action? enter, double key = 60, bool minus = false)
    {
        HorizontalAlignment = HorizontalAlignment.Left;
        var keys = new Keys(box, enter, key, minus);
        Button flip = null!;
        bool Open() => Ui.Shop.Mine("pad.show") == "1";
        void Show() { keys.Visibility = Open() ? Visibility.Visible : Visibility.Collapsed; flip.Content = Ui.Label(Glyph.Keyboard, Open() ? "Hide the number pad" : "Number pad", 13, 15); }
        flip = Ui.B("", () => { Ui.Shop.SetMine("pad.show", Open() ? "0" : "1"); Show(); box().Focus(); }, "Flat", "For a touch screen, or when the keyboard does not work");
        flip.Focusable = false; flip.Height = 34; flip.HorizontalAlignment = HorizontalAlignment.Left; flip.Padding = new(6, 0, 10, 0);
        Show();
        Children.Add(flip);
        Children.Add(keys.Margin(0, 6, -5, 0));
    }
}

class Keys : Grid
{
    public Keys(Func<TextBox> box, Action? enter, double key, bool minus)
    {
        for (var i = 0; i < 4; i++) { RowDefinitions.Add(new() { Height = new(key - 12) }); ColumnDefinitions.Add(new() { Width = new(key + (i == 3 ? 12 : 6)) }); }
        for (var n = 1; n <= 9; n++) Digit(n.ToString(), (n - 1) / 3, (n - 1) % 3);
        if (minus) { Digit("-", 3, 0); Digit("0", 3, 1); } else Digit("0", 3, 0, 2);
        Digit(".", 3, 2);
        var span = enter == null ? 2 : 1;
        Children.Add(Ui.B(Ui.Icon(Glyph.Back2, 18), () =>
        {
            var b = box();
            if (b.SelectionLength > 0) b.SelectedText = "";
            else if (b.Text.Length > 0) b.Text = b.Text[..^1];
            b.CaretIndex = b.Text.Length;
        }, "Key").At(0, 3, span));
        Children.Add(Ui.B("C", () => box().Clear(), "Key").At(span, 3, span));
        if (enter != null) Children.Add(Ui.B(Ui.Icon("\uE751", 22), enter, "Key").At(2, 3, 2).Res(Control.BackgroundProperty, "Accent"));

        void Digit(string d, int r, int c, int cols = 1) => Children.Add(Ui.B(Ui.T(d, 24, true), () =>
        {
            var b = box();
            if (d == "-") { b.Text = b.Text.StartsWith('-') ? b.Text[1..] : "-" + b.Text; b.CaretIndex = b.Text.Length; return; }
            if (b.SelectionLength > 0) b.SelectedText = d; else b.Text += d;
            b.SelectionLength = 0;
            b.CaretIndex = b.Text.Length;
        }, "Key").At(r, c, 1, cols));
    }
}

/// <summary>
/// On-screen keys for a touch screen, laid out like a real keyboard and as wide as the screen allows. They type into the box
/// that has the cursor; with no box chosen the letters go to the screen itself, which on the sale screen is the search box.
/// Shift is for one capital letter, a second touch keeps capitals on. Delete goes on deleting while it is held down.
/// </summary>
class TouchKeyboard : Border
{
    enum Capitals { Off, Once, On }
    const double High = 54;
    static readonly string[] LetterRows = ["qwertyuiop", "asdfghjkl", "zxcvbnm"], SignRows = ["@#%&*()+=/", ":;'\"!?_\\|", "<>[]{}~"];
    Capitals _caps;
    bool _signs;

    public TouchKeyboard()
    {
        this.Res(BackgroundProperty, "BgDark").Res(BorderBrushProperty, "Line");
        BorderThickness = new(0, 1, 0, 0);
        Padding = new(10, 10, 5, 5);
        Build();
    }

    void Build()
    {
        var rows = new StackPanel { MaxWidth = 1080 };
        var lines = _signs ? SignRows : LetterRows;
        (UIElement?, double) Sign(char c) => (Letter(c), 1);
        rows.Children.Add(Line([.. "1234567890".Select(Sign), (Held(Ui.Icon(Glyph.Back2, 20), Delete, "Delete (hold it down to go on)"), 1.6)]));
        rows.Children.Add(Line([.. lines[0].Select(Sign), (Key(Ui.T("Clear", 15, true), Clear, "Empties the box"), 1.6)]));
        rows.Children.Add(Line([(null, 0.5), .. lines[1].Select(Sign), (Key(Ui.Row(Ui.Icon("\uE751", 20).Margin(0, 0, 8, 0), Ui.T("Enter", 15, true)), Enter, accent: true), 2.1)]));
        var shift = Key(Ui.T(_caps == Capitals.On ? "CAPS" : "Shift", 15, true), () => { _caps = _caps switch { Capitals.Off => Capitals.Once, Capitals.Once => Capitals.On, _ => Capitals.Off }; Build(); },
            "One capital letter. Touch it again to keep capitals on.", _caps != Capitals.Off);
        shift.IsEnabled = !_signs;
        rows.Children.Add(Line([(shift, 1.6), .. lines[2].Select(Sign), .. ",.-".Select(Sign)]));
        rows.Children.Add(Line([
            (Key(Ui.T(_signs ? "abc" : "#+=", 15, true), () => { _signs = !_signs; Build(); }, _signs ? "Letters" : "Signs"), 1.6), (_signs ? Letter('$') : Letter('@'), 1),
            (Key(Ui.T("space", 14, false, "FgDim"), () => Type(" ")), 5), (Key(Ui.Icon(Glyph.Left, 16), () => Move(-1), "Cursor to the left"), 1), (Key(Ui.Icon(Glyph.Right, 16), () => Move(1), "Cursor to the right"), 1),
            (Key(Ui.Row(Ui.Icon(Glyph.Down, 14).Margin(0, 0, 8, 0), Ui.T("Hide", 15, true)), () => Ui.Main.ToggleKeyboard(), "Close the keyboard"), 2)]));
        Child = rows;
    }

    /// <summary>The keys of one line, each as wide as its share. null = an empty place.</summary>
    static Grid Line((UIElement? Key, double Wide)[] keys)
    {
        var g = new Grid();
        foreach (var (key, wide) in keys)
        {
            g.ColumnDefinitions.Add(new() { Width = new(wide, GridUnitType.Star) });
            if (key != null) g.Children.Add(key.At(0, g.ColumnDefinitions.Count - 1));
        }
        return g;
    }

    static Button Key(object face, Action go, string? tip = null, bool accent = false)
    {
        var b = Ui.B(face, go, "Key", tip);
        b.Height = High;
        return accent ? b.Res(Control.BackgroundProperty, "Accent") : b;
    }

    Button Letter(char c)
    {
        var shown = _caps == Capitals.Off || _signs ? c : char.ToUpper(c);
        return Key(Ui.T(shown.ToString(), 21, true), () =>
        {
            Type(shown.ToString());
            if (_caps == Capitals.Once && char.IsLetter(c)) { _caps = Capitals.Off; Build(); }
        });
    }

    /// <summary>Does its work when it is touched, and again and again while the finger stays on it.</summary>
    static Button Held(object face, Action go, string tip)
    {
        var b = Key(face, () => { }, tip);
        var again = new System.Windows.Threading.DispatcherTimer();
        again.Tick += (_, _) => { again.Interval = TimeSpan.FromMilliseconds(55); go(); };
        b.PreviewMouseLeftButtonDown += (_, _) => { Ui.Try(go); again.Interval = TimeSpan.FromMilliseconds(420); again.Start(); };
        b.PreviewMouseLeftButtonUp += (_, _) => again.Stop();
        b.MouseLeave += (_, _) => again.Stop();
        b.LostMouseCapture += (_, _) => again.Stop();
        b.IsVisibleChanged += (_, _) => again.Stop();
        return b;
    }

    static TextBox? Box => System.Windows.Input.Keyboard.FocusedElement as TextBox is { IsReadOnly: false } b ? b : null;

    static void Type(string s)
    {
        if (Box is not { } b)
        {
            // No box has the cursor: the screen gets the letter, as it would from a real keyboard.
            Ui.Main.OnText(new(System.Windows.Input.InputManager.Current.PrimaryKeyboardDevice, new System.Windows.Input.TextComposition(System.Windows.Input.InputManager.Current, Ui.Main, s)) { RoutedEvent = System.Windows.Input.TextCompositionManager.TextInputEvent });
            return;
        }
        // A box for a figure takes figures only, as it does from the number pad.
        if (b.TextAlignment == TextAlignment.Right && !(char.IsAsciiDigit(s[0]) || s == ".")) return;
        if (b.MaxLength > 0 && b.Text.Length - b.SelectionLength + s.Length > b.MaxLength) return;
        b.SelectedText = s;
        b.CaretIndex = b.SelectionStart + s.Length;
        b.SelectionLength = 0;
    }

    static void Delete()
    {
        if (Box is not { } b) return;
        if (b.SelectionLength > 0) b.SelectedText = "";
        else if (b.CaretIndex > 0) { var i = b.CaretIndex; b.Text = b.Text.Remove(i - 1, 1); b.CaretIndex = i - 1; }
    }

    static void Clear() { if (Box is { } b) b.Clear(); }

    static void Move(int by) { if (Box is { } b) { b.SelectionLength = 0; b.CaretIndex = Math.Clamp(b.CaretIndex + by, 0, b.Text.Length); } }

    /// <summary>A new line where the box takes several lines; everywhere else what Enter does on a real keyboard.</summary>
    static void Enter()
    {
        if (Box is { AcceptsReturn: true } b) { b.SelectedText = Environment.NewLine; b.CaretIndex = b.SelectionStart + Environment.NewLine.Length; b.SelectionLength = 0; }
        else Ui.Main.OnKey(System.Windows.Input.Key.Enter);
    }
}