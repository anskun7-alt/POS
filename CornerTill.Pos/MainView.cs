using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using CornerTill.Core;

namespace CornerTill.Pos;

/// <summary>A full-window screen.</summary>
abstract class Page : UserControl
{
    public virtual bool OnKey(Key k) { if (k != Key.Escape) return false; Ui.Main.ToSale(); return true; }
    public virtual void OnText(TextCompositionEventArgs e) { }
    /// <summary>True when this screen does something with a scanned code, wherever the typing cursor is.</summary>
    public virtual bool TakesScans => false;
    public virtual void OnScan(string code) { }

    /// <summary>The dark strip with a back arrow and the screen's name.</summary>
    protected static FrameworkElement Head(string title, Action back, params UIElement[] right)
    {
        var g = Ui.Grid("", "auto,auto,*,auto,auto", Ui.B(Ui.Icon(Glyph.Back, 16), back, "Flat", "Back (Esc)").At(), Ui.T(title, 16, true).Margin(6, 0, 20, 0).At(0, 1), Ui.Row(right).At(0, 3), Ui.ThemeButton().At(0, 4));
        g.Height = 50;
        var b = Ui.Panel(g, "BgDark");
        b.BorderThickness = new(0, 0, 0, 1);
        return b;
    }
}

/// <summary>Holds the screen, the menu on the right, dialogs in the middle, and messages.</summary>
class MainView : UserControl
{
    readonly ContentControl _page = new() { Focusable = false };
    readonly Grid _dialogs = new();
    readonly Grid _menu = new() { Visibility = Visibility.Collapsed };
    readonly StackPanel _toasts = new() { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Width = 360, Margin = new(0, 75, 10, 0) };
    readonly TouchKeyboard _keys = new() { Visibility = Visibility.Collapsed };
    readonly List<Shown> _open = [];
    readonly ContentControl _tour = new() { Focusable = false, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch, Visibility = Visibility.Collapsed };

    /// <summary>The tour that is running, on top of everything.</summary>
    public Tour? Tour { get => _tour.Content as Tour; set { _tour.Content = value; _tour.Visibility = value == null ? Visibility.Collapsed : Visibility.Visible; } }

    /// <summary>How long the last scan took, in thousandths of a second.</summary>
    public int ScanTook { get; set; }
    record Shown(FrameworkElement Root, TaskCompletionSource<bool> Done, Action Ok, IInputElement? Before, Button Accept) { public Action<string>? Scan { get; set; } public Action? Enter { get; set; } }

    public SalePage? Sale { get; private set; }
    public Page? Current => _page.Content as Page;

    public MainView()
    {
        this.Res(BackgroundProperty, "Bg").Res(ForegroundProperty, "Fg");
        FontFamily = new("Segoe UI");
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        Content = Ui.Grid("*,auto", "", _page.At(), _menu.At(), _dialogs.At(), _toasts.At(), _tour.At(0, 0, 2), _keys.At(1));
        Focusable = false;
    }

    public void Start()
    {
        if (Ui.Shop.TryAutoSignIn()) NewSale(); else Show(new LoginPage());
    }

    public void NewSale()
    {
        Ui.Order = Safeguard.FirstOrder();
        ToSale();
        if (_open.Count == 0) Ui.Go(async () => { await Safeguard.CheckClock(); await BillFormatChoice.FirstTime(); await Counter.StartingCash(); await Tour.Offer(); });
    }

    /// <summary>Products and settings may have changed meanwhile, so the screen is made afresh.</summary>
    public void ToSale() => Show(Sale = new SalePage());

    public void Show(Page p)
    {
        InPlace.Open?.Close(true);
        CloseMenu();
        // What a manager allowed was for the screen it was typed on. The settings are made afresh when the look changes, and stay open.
        if (p is not SettingsPage) { Counter.Release(); SettingsPage.Lock(); }
        _page.Content = p;
    }

    public void ToggleKeyboard() => _keys.Visibility = _keys.IsVisible ? Visibility.Collapsed : Visibility.Visible;

    // ------------------------------------------------------------------- menu

    public void OpenMenu()
    {
        _menu.Children.Clear();
        var shade = new Border { Background = Brushes.Black, Opacity = 0.45 };
        shade.MouseDown += (_, _) => CloseMenu();
        var panel = new MenuPanel { Width = 320, HorizontalAlignment = HorizontalAlignment.Right, RenderTransform = new TranslateTransform() };
        _menu.Children.Add(shade);
        _menu.Children.Add(panel);
        _menu.Visibility = Visibility.Visible;
        if (IsLoaded)
            panel.RenderTransform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(320, 0, TimeSpan.FromMilliseconds(160)) { EasingFunction = new QuadraticEase() });
    }

    public void CloseMenu() { _menu.Visibility = Visibility.Collapsed; _menu.Children.Clear(); }

    // ---------------------------------------------------------------- dialogs

    /// <summary>
    /// Shows <paramref name="body"/> on a card in the middle. <paramref name="ok"/> may refuse with a
    /// ShopException, and the dialog then stays open.
    /// </summary>
    public Task<bool> Ask(string title, FrameworkElement body, Action ok, string okText = "OK", bool danger = false, UIElement? focus = null,
        string? cancelText = "Cancel", params UIElement[] extra)
    {
        var done = new TaskCompletionSource<bool>();
        Shown shown = null!;
        void Accept() { if (shown.Accept.IsEnabled && Ui.Try(ok)) Close(shown, true); }
        // The key that does the same stands on the button, but only where it really does.
        var enter = focus is null or TextBox { AcceptsReturn: false };
        static object Face(string text, string key)
        {
            if (key == "") return Ui.T(text, 15);
            var k = Ui.T(key, 11);
            k.Opacity = 0.7;
            return Ui.Row(Ui.T(text, 15), k.Margin(10, 2, 0, 0));
        }
        var accept = Ui.B(Face(okText, enter ? "Enter" : ""), Accept, danger ? "RedButton" : "Solid");
        accept.MinHeight = 44; accept.MinWidth = 130;
        var left = Ui.Row(extra);
        var right = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(24, 0, 0, 0) };
        if (cancelText != null) { var no = Ui.B(Face(cancelText, "Esc"), () => Close(shown, false)); no.MinWidth = 120; no.MinHeight = 44; no.Margin = new(0, 0, 8, 0); right.Children.Add(no); }
        right.Children.Add(accept);

        var name = Ui.T(title, 19);
        name.FontWeight = FontWeights.SemiBold;
        Button Corner(string glyph, double size, Action go, string tip) { var c = Ui.B(Ui.Icon(glyph, size), go, "Flat", tip); c.Focusable = false; c.Height = 38; c.MinWidth = 44; return c; }
        var head = new Border { Child = Ui.Grid("", "*,auto,auto", name, Corner(Glyph.Keyboard, 19, ToggleKeyboard, "On-screen keyboard").At(0, 1), Corner(Glyph.X, 13, () => Close(shown, false), "Close (Esc)").At(0, 2)), Padding = new(24, 10, 10, 10), BorderThickness = new(0, 0, 0, 1), CornerRadius = new(11, 11, 0, 0) }
            .Res(Border.BackgroundProperty, "BgDark").Res(Border.BorderBrushProperty, "LineSoft");
        var foot = new Border { Child = Ui.Grid("", "*,auto", left, right.At(0, 1)), Padding = new(24, 14, 24, 14), BorderThickness = new(0, 1, 0, 0), CornerRadius = new(0, 0, 11, 11) }
            .Res(Border.BackgroundProperty, "BgDark").Res(Border.BorderBrushProperty, "LineSoft");
        var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Padding = new(24, 20, 24, 20) };
        var card = Ui.Panel(Ui.Grid("auto,*,auto", "", head.At(), scroll.At(1), foot.At(2)), "Bg");
        card.CornerRadius = new(12);
        card.MinWidth = 400;
        card.HorizontalAlignment = HorizontalAlignment.Center;
        card.VerticalAlignment = VerticalAlignment.Center;
        card.Margin = new(16);
        // A window made for a wide screen is drawn smaller on a narrow one: an amount must never fall off the edge.
        if (body is not TextBlock && ActualWidth > 0)
        {
            body.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            var need = body.DesiredSize.Width + 48 + 64;
            if (need > ActualWidth) { var k = Math.Max(0.6, ActualWidth / need); card.LayoutTransform = new ScaleTransform(k, k); }
        }
        var root = new Grid();
        root.Children.Add(new Border { Background = Brushes.Black, Opacity = 0.6 });
        root.Children.Add(card);
        KeyboardNavigation.SetTabNavigation(root, KeyboardNavigationMode.Cycle);
        shown = new(root, done, Accept, Keyboard.FocusedElement, accept);
        _open.Add(shown);
        _dialogs.Children.Add(root);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => { var f = focus ?? accept; f.Focus(); (f as TextBox)?.SelectAll(); });
        if (focus is TextBox tb) tb.SelectAll();
        return done.Task;
    }

    /// <summary>The dialog that was just opened does this with a scanned code.</summary>
    public void TakeScans(Action<string> take, Action? enter = null) { if (_open.Count > 0) (_open[^1].Scan, _open[^1].Enter) = (take, enter); }

    void Close(Shown s, bool result)
    {
        if (!_open.Remove(s)) return;
        _dialogs.Children.Remove(s.Root);
        s.Before?.Focus();
        s.Done.TrySetResult(result);
        if (_open.Count == 0) Counter.EndWhenDone();
    }

    /// <summary>The main button of the dialog that was just opened, so it can stay off until there is something to do.</summary>
    public Button? TopButton => _open.Count > 0 ? _open[^1].Accept : null;

    /// <summary>Same as pressing the dialog's main button.</summary>
    public void Press() { if (_open.Count > 0) _open[^1].Ok(); }
    /// <summary>Closes the top dialog as "done" without its main button.</summary>
    public void Finish(bool result = true) { if (_open.Count > 0) Close(_open[^1], result); }
    public bool HasDialog => _open.Count > 0;

    // ------------------------------------------------------------------- keys

    public bool OnKey(Key k)
    {
        if (Tour is { } tour) return tour.OnKey(k);
        if (_open.Count > 0)
        {
            if (k == Key.Enter && _open[^1].Enter is { } enter && Keyboard.FocusedElement is TextBox) { Ui.Try(enter); return true; }
            if (k == Key.Escape) { Close(_open[^1], false); return true; }
            if (k == Key.Enter && Keyboard.FocusedElement is not (Button or TextBox { AcceptsReturn: true } or ComboBox or ComboBoxItem)) { Press(); return true; }
            return k is >= Key.F1 and <= Key.F12;
        }
        if (_menu.IsVisible) { if (k == Key.Escape) CloseMenu(); return k == Key.Escape; }
        if (InPlace.Open is { } typing && Current is not SalePage) return typing.OnKey(k);
        var handled = false;
        Ui.Try(() => handled = Current?.OnKey(k) == true);
        return handled;
    }

    public void OnText(TextCompositionEventArgs e) { if (Tour != null) e.Handled = true; else if (_open.Count > 0 || _menu.IsVisible) return; else if (InPlace.Open is { } typing) typing.OnText(e); else Current?.OnText(e); }

    // ---------------------------------------------------------------- scanner

    (TextBox Box, string Text, int Caret)? _before;

    /// <summary>What stood in the box before a scanner may have typed into it.</summary>
    public void Remember() { _earlier = _before; _before = Keyboard.FocusedElement is TextBox b ? (b, b.Text, b.CaretIndex) : null; }
    (TextBox Box, string Text, int Caret)? _earlier;

    /// <summary>The scanner paused after its first digits: they are part of the code and leave the box too.</summary>
    public void BeganEarlier() => _before = _earlier ?? _before;

    void PutBack()
    {
        if (_before is not var (b, text, caret)) return;
        _before = null;
        b.Text = text;
        b.CaretIndex = Math.Min(caret, text.Length);
    }

    /// <summary>
    /// A whole code came from a scanner. It goes where it makes sense, not where the typing cursor happens to be: never into an
    /// amount, and its Enter never presses a button. False = the box it was typed into keeps it, and Enter does its work.
    /// </summary>
    public bool Scan(string code)
    {
        if (Tour != null) return true;
        if (_open.Count > 0)
        {
            if (_open[^1].Scan is { } take) { PutBack(); Ui.Try(() => take(ScanCode.Clean(code))); return true; }
            if (Keyboard.FocusedElement is TextBox { TextAlignment: not TextAlignment.Right } box) return !box.AcceptsReturn;
            PutBack();
            Toast("This window takes no barcode. Close it first (Esc), then scan.", "Danger");
            return true;
        }
        if (_menu.IsVisible) CloseMenu();
        if (Current is { TakesScans: true } page) { PutBack(); Ui.Try(() => page.OnScan(ScanCode.Clean(code))); return true; }
        if (Keyboard.FocusedElement is TextBox { TextAlignment: not TextAlignment.Right }) return false;
        PutBack();
        if (Current is not LoginPage) Toast("Go to the sale screen (Esc) to scan products.", "Danger");
        return true;
    }

    // --------------------------------------------------------------- messages

    public void Toast(string text, string color = "Success")
    {
        var t = Ui.T(text, 14, wrap: true);
        var b = Ui.Panel(t, "BgDark", pad: 14);
        b.BorderThickness = new(5, 1, 1, 1);
        b.Res(Border.BorderBrushProperty, color);
        b.Margin = new(0, 0, 0, 8);
        b.MouseDown += (_, _) => _toasts.Children.Remove(b);
        if (_toasts.Children.Count > 2) _toasts.Children.RemoveAt(0);
        _toasts.Children.Add(b);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(color == "Danger" ? 6 : 3.5) };
        timer.Tick += (_, _) => { timer.Stop(); _toasts.Children.Remove(b); };
        timer.Start();
    }

    public void ClearToasts() => _toasts.Children.Clear();
}

/// <summary>Opens from the button at the top right.</summary>
class MenuPanel : UserControl
{
    public MenuPanel()
    {
        var m = Ui.Main;
        var list = new StackPanel();
        // A cashier works in Management too: adding is free there, a change asks for a manager where the shop wants it, a delete always.
        list.Children.Add(Item(Glyph.Box, "Management", () => m.Show(new ManagementPage())));
        list.Children.Add(Ui.Line().Margin(0, 5, 0, 5));
        list.Children.Add(Item(Glyph.History, "View sales history", () => m.Show(new HistoryPage())));
        list.Children.Add(Item(Glyph.Doc, "Sales on hold  (F5)", () => m.Show(new OpenSalesPage())));
        list.Children.Add(Item(Glyph.Cash, "Cash In / Out", () => { m.CloseMenu(); Ui.Go(Dialogs.CashInOut); }));
        list.Children.Add(Item(Glyph.Search, "Price check", () => { m.ToSale(); Ui.Go(() => m.Sale!.PriceCheck()); }));
        if (Ui.Shop.Flag("drawer.on")) list.Children.Add(Item(Glyph.Drawer, "Open drawer", () => { m.CloseMenu(); Ui.Go(Counter.OpenDrawer); }));
        list.Children.Add(Item(Glyph.People, "Credit payments", () => m.Show(new CreditPage())));
        list.Children.Add(Item(Glyph.Clock, "End of day", () => m.Show(new EndOfDayPage())));
        list.Children.Add(Ui.Grid("", "auto,*", Ui.T("User", 14, false, "FgDim").Margin(10, 5, 8, 5), Ui.Line().Margin(0, 0, 10, 0).At(0, 1)));
        list.Children.Add(Item(Glyph.Layout, "Change the layout", () => { m.ToSale(); Ui.Go(LayoutChoice.Ask); }));
        list.Children.Add(Item(Glyph.Help, "Help and guides  (F1)", () => m.Show(new HelpPage())));
        list.Children.Add(Item(Glyph.Scan, "Test the scanner", () => { m.CloseMenu(); Ui.Go(ScannerTest.Open); }));
        list.Children.Add(Item(Glyph.Person, "User info", () => { m.CloseMenu(); Ui.Go(Dialogs.UserInfo); }));
        list.Children.Add(Item(Glyph.Out, "Sign out", () => Ui.Go(async () =>
        {
            m.CloseMenu();
            if (Ui.Order.NewItems > 0 && !await Ui.Confirm("Sign out", "This sale has items that are not saved. They will be lost.", "Sign out", true)) return;
            Ui.Shop.SignOut();
            Ui.Order = new();
            m.Show(new LoginPage());
        })));
        var day = Ui.T(Ui.Shop.Now.ToString("dd-MM-yyyy") + (Ui.Shop.ManyRegisters ? "  ·  " + Ui.Shop.Register.Name : ""), 18, true, "FgDim");
        day.HorizontalAlignment = HorizontalAlignment.Center;
        var foot = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Margin = new(15) };
        foot.Children.Add(Foot(Glyph.Settings, "Settings", () => m.Show(new SettingsPage())));
        // Says what one touch does now: the window is read each time the menu opens.
        var full = (Window.GetWindow(m) as MainWindow)?.IsFullScreen == true;
        foot.Children.Add(Foot(full ? Glyph.Window : Glyph.Full, full ? "Exit full screen" : "Full screen", () => { m.CloseMenu(); (Window.GetWindow(m) as MainWindow)?.ToggleFullScreen(); }));
        foot.Children.Add(Foot(Glyph.Power, "Exit", () => Window.GetWindow(m)?.Close()));
        var head = Ui.Grid("", "*,auto", Ui.T(Ui.Shop.CurrentUser.Name, 17, wrap: true).Margin(12, 4, 0, 4), Ui.B(Ui.Icon(Glyph.X, 14), m.CloseMenu, "Flat", "Close").At(0, 1));
        head.MinHeight = 54;
        var body = Ui.Panel(Ui.Grid("auto,*,auto,auto,auto", "", head, new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }.At(1),
            day.Margin(0, 5, 0, 10).At(2), Ui.Line().At(3), foot.At(4)), "Bg");
        body.BorderThickness = new(1, 0, 0, 0);
        Content = body;
    }

    static Button Item(string glyph, string text, Action go)
    {
        var icon = Ui.Icon(glyph, 18);
        return Ui.B(Ui.Grid("", "40,*", icon, Ui.T(text).At(0, 1)), go, "Menu");
    }

    static Button Foot(string glyph, string text, Action go)
    {
        var t = Ui.T(text, 12);
        t.HorizontalAlignment = HorizontalAlignment.Center;
        return Ui.B(Ui.Col(Ui.Icon(glyph, 24).Margin(0, 0, 0, 6), t), go, "Flat");
    }
}

class LoginPage : Page
{
    public LoginPage()
    {
        var list = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 900, Margin = new(0, 24, 0, 0) };
        foreach (var u in Ui.Shop.Users(true))
        {
            var name = Ui.T(u.Name, 16, true, wrap: true);
            name.TextAlignment = TextAlignment.Center;
            name.HorizontalAlignment = HorizontalAlignment.Center;
            var level = Ui.T(u.LevelText, 12, false, "FgDim");
            level.HorizontalAlignment = HorizontalAlignment.Center;
            var b = Ui.B(Ui.Col(Ui.Icon(Glyph.Person, 40).Margin(0, 0, 0, 10), name, level), () => Ui.Go(() => SignIn(u)));
            b.Width = 200; b.Height = 170; b.Margin = new(6);
            list.Children.Add(b);
        }
        var shop = Ui.Title(Ui.Shop.Setting("shop.name"));
        shop.FontSize = 38;
        shop.HorizontalAlignment = HorizontalAlignment.Center;
        var info = Ui.T("Choose your name to sign in", 15, false, "FgDim");
        info.HorizontalAlignment = HorizontalAlignment.Center;
        var col = Ui.Col(shop, info, list);
        if (Ui.Shop.ManagerWithoutPin)
        {
            var warn = Ui.T("The manager has no PIN yet, so anyone can open the shop as manager. Set one in Management, Users & security.", 13, false, "FgDim");
            warn.HorizontalAlignment = HorizontalAlignment.Center;
            col.Children.Add(warn.Margin(0, 20, 0, 0));
        }
        col.VerticalAlignment = VerticalAlignment.Center;
        var look = Ui.ThemeButton().Margin(0, 8, 8, 0);
        look.Height = 44; look.HorizontalAlignment = HorizontalAlignment.Right; look.VerticalAlignment = VerticalAlignment.Top;
        Content = Ui.Grid("", "", col, look);
    }

    static async Task SignIn(User u)
    {
        var pin = u.HasPin ? await Ui.Number($"PIN for {u.Name}", "", secret: true) : "";
        if (pin == null) return;
        Ui.Shop.SignIn(u, pin);
        Ui.Main.NewSale();
    }

    public override bool OnKey(Key k) => false;
}