using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CornerTill.Core;

namespace CornerTill.Pos;

/// <summary>One stop of the tour. Where: names of controls (their Uid, or the words on a button), the first one that is on the screen counts.</summary>
record TourStep(string Title, string Text, string Where = "", Func<Page>? Open = null);

/// <summary>
/// Shows a new person round on the real screen: everything goes dark except the part that is explained. Nothing is sold or saved.
/// </summary>
class Tour : Grid
{
    static Shop S => Ui.Shop;
    readonly IReadOnlyList<TourStep> _steps;
    readonly TaskCompletionSource _done = new();
    int _at = -1;

    static Page Sale() { Ui.Main.ToSale(); return Ui.Main.Sale!; }

    static readonly TourStep[] Cashier =
    [
        new("Welcome", "This is the sale screen. Everything a customer buys is added here.\n\nThis takes about two minutes. Nothing you see now is saved.", Open: Sale),
        new("1. Add products", "Scan the barcode. You do not have to click anywhere first.\n\nNo scanner? Type part of the name and press Enter.", "scan"),
        new("2. Your quick buttons", "Things you need all the time have a button here. Press Change to choose them yourself from your stock, and to put them in your own order.\n\nThe first nine also have a key: Ctrl + 1 to Ctrl + 9.", "quick|Quick buttons"),
        new("3. How many?", "Press + or − on the keyboard for one more or one less of the last item.\n\nFor 5 of the next product: type 5 and then *, then scan it.\n\nMade a mistake? Choose the item and press Del.", "item|Quantity"),
        new("4. The customer pays", "Press a cash note to finish the sale and see the change, or press Pay (F10) for a card, credit or two ways of paying.", "pay|Payment|Pay"),
        new("5. Somebody forgot their money", "Hold (F9) keeps the sale while you serve the next person. You can give it a name.\n\nF5 shows everybody who is waiting.", "hold|Save sale|Save"),
        new("6. Who is buying?", "Choose a customer here for credit, points or their own prices. If the person is new, press New customer in that window: a name is enough.", "Customer"),
        new("7. Something comes back", "Press Refund and scan the receipt. You choose which items come back and how the money is returned.", "Refund"),
        new("8. Everything else", "The menu has the sales history, cash in and out, credit payments and the end of the day.\n\nThe number pad and the on-screen keyboard stay closed until you press their small button.", "menu"),
        new("9. Like another screen better?", "Layout changes between Simple, Classic and Product tiles. Light or Dark is beside it. Your choice is yours only.", "Layout"),
    ];

    static readonly TourStep[] Manager =
    [
        new("Your products", "Everything you sell. New product asks for a name and a price; then scan its barcode.\n\nYou can also scan an unknown barcode on the sale screen: it offers to add it.", "New product", () => new ManagementPage("Products")),
        new("Change a product", "Choose it in the list and press Edit product, or double-click it: price, the colour of its button, packs, tax, when to warn about low stock.", "Edit product"),
        new("Goods came in", "Press Purchase, scan what arrived, type how many and what they cost. The stock goes up by itself.", "Purchase", () => new ManagementPage("Documents")),
        new("How much is left?", "Stock shows what is on the shelf. Quick inventory corrects one product after counting it.", "Quick inventory", () => new ManagementPage("Stock")),
        new("Customers and suppliers", "New customer adds a person. Choose somebody to see what they bought and what they owe.", "New customer", () => new ManagementPage("Customers & suppliers")),
        new("How is the shop doing?", "Choose Day, Week, Month or Year here. Every figure is compared with the period before.\n\nReporting has lists to print or to open in Excel.", "dashboard", () => new ManagementPage("Dashboard")),
        new("Your shop's name", "Name, address, phone and logo are printed on every receipt. Fill them in here first.", "", () => new ManagementPage("My company")),
        new("Who may do what", "Give each cashier a name and a PIN, and set one for yourself. Without a PIN anybody can open the shop as you.", "New user|New", () => new ManagementPage("Users & security")),
    ];

    static readonly TourStep Last = new("That is all", "Press F1 at any time for the guides, the list of keys, the scanner test and this tour.", Open: Sale);

    /// <summary>Asked once for each person, after the first sign-in.</summary>
    public static async Task Offer()
    {
        if (S.Mine("tour.done") == "1" || Ui.Main.HasDialog) return;
        S.SetMine("tour.done", "1");
        var text = Ui.T($"Hello {S.CurrentUser.Name}. Shall I show you how it works?\n\nIt takes about {(S.CurrentUser.IsManager ? "three minutes" : "two minutes")}, on the real screen. You can stop at any time, and start it again from Help (F1).", 16, wrap: true);
        text.Width = 520;
        if (await Ui.Main.Ask("Welcome to CornerTill", text, () => { }, "Show me round", cancelText: "Not now")) await Run(S.CurrentUser.IsManager);
    }

    public static async Task Run(bool manager)
    {
        Ui.Main.CloseMenu();
        var t = new Tour([.. Cashier, .. manager ? Manager : [], Last]);
        Ui.Main.Tour = t;
        t.Go(1);
        await t._done.Task;
        Ui.Main.Tour = null;
        Ui.Main.ToSale();
    }

    Tour(IReadOnlyList<TourStep> steps) { _steps = steps; SizeChanged += (_, _) => Draw(); }

    public int Count => _steps.Count;
    public void Go(int by)
    {
        var to = _at + by;
        if (to < 0) return;
        if (to >= _steps.Count) { _done.TrySetResult(); return; }
        // Going back: the screen of the step before may be one or more steps further back.
        var open = _steps[to].Open ?? (by < 0 ? _steps.Take(to).LastOrDefault(s => s.Open != null)?.Open : null);
        _at = to;
        if (open != null && open() is var page && page is not SalePage) Ui.Main.Show(page);
        Children.Clear();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Draw);
    }

    public bool OnKey(Key k)
    {
        if (k == Key.Escape) _done.TrySetResult();
        else if (k is Key.Enter or Key.Right or Key.Space) Go(1);
        else if (k is Key.Left or Key.Back) Go(-1);
        return true;
    }

    static FrameworkElement? Seek(DependencyObject o, string name)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
        {
            var c = VisualTreeHelper.GetChild(o, i);
            if (c is FrameworkElement { IsVisible: false, Visibility: not Visibility.Visible }) continue;
            if (c is FrameworkElement f && f.ActualWidth > 0 && (f.Uid == name || f is Button && Says(f, name))) return f;
            if (Seek(c, name) is { } found) return found;
        }
        return null;
    }

    static bool Says(DependencyObject o, string text)
    {
        if (o is TextBlock t && (t.Text == text || t.Text.StartsWith(text + " ("))) return true;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) if (Says(VisualTreeHelper.GetChild(o, i), text)) return true;
        return false;
    }

    void Draw()
    {
        if (_at < 0 || _at >= _steps.Count || ActualWidth < 10) return;
        Children.Clear();
        var step = _steps[_at];
        Rect? spot = null;
        if (step.Where != "" && Ui.Main.Current is { } page && step.Where.Split('|').Select(w => Seek(page, w)).FirstOrDefault(f => f != null) is { } target)
        {
            var r = target.TransformToAncestor(Ui.Main).TransformBounds(new(0, 0, target.ActualWidth, target.ActualHeight));
            r.Inflate(6, 6);
            r.Intersect(new(4, 4, ActualWidth - 8, ActualHeight - 8));
            if (!r.IsEmpty) spot = r;
        }
        Geometry all = new RectangleGeometry(new(0, 0, ActualWidth, ActualHeight));
        if (spot is { } hole) all = new CombinedGeometry(GeometryCombineMode.Exclude, all, new RectangleGeometry(hole, 8, 8));
        Children.Add(new System.Windows.Shapes.Path { Data = all, Fill = Brushes.Black, Opacity = 0.68 });
        // The screen behind is only to look at.
        Children.Add(new Border { Background = Brushes.Transparent });
        if (spot is { } s)
            Children.Add(new Border { Width = s.Width, Height = s.Height, Margin = new(s.X, s.Y, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, CornerRadius = new(8), BorderThickness = new(3) }.Res(Border.BorderBrushProperty, "Warn"));

        var title = Ui.T(step.Title, 19, wrap: true);
        title.FontWeight = FontWeights.SemiBold;
        var dots = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        for (var i = 0; i < _steps.Count; i++) dots.Children.Add(new Border { Width = i == _at ? 14 : 6, Height = 6, CornerRadius = new(3), Margin = new(0, 0, 4, 0) }.Res(Border.BackgroundProperty, i == _at ? "Accent" : "Line"));
        Button B(string text, Action go, string? style = null) { var b = Ui.B(Ui.T(text, 14), go, style); b.MinHeight = 40; b.MinWidth = 76; b.Margin = new(6, 0, 0, 0); b.Focusable = false; return b; }
        var buttons = Ui.Row(_at == 0 ? new Border() : B("Back", () => Go(-1)), B(_at == _steps.Count - 1 ? "Start selling" : "Next", () => Go(1), "Solid"));
        var skip = B("Stop", () => _done.TrySetResult(), "Flat");
        skip.Margin = new(-12, 0, 0, 0);
        var card = Ui.Panel(Ui.Col(title, Ui.T(step.Text, 15, wrap: true).Margin(0, 10, 0, 18), dots.Margin(0, 0, 0, 14), Ui.Grid("", "auto,*,auto", _at == _steps.Count - 1 ? new Border() : skip, buttons.At(0, 2))), "BgDark", pad: 20);
        card.CornerRadius = new(12); card.Width = 400; card.HorizontalAlignment = HorizontalAlignment.Left; card.VerticalAlignment = VerticalAlignment.Top;
        card.Measure(new(400, ActualHeight));
        var (w, h) = (400.0, card.DesiredSize.Height);
        double x = (ActualWidth - w) / 2, y = (ActualHeight - h) / 2;
        if (spot is { } p)
        {
            // Beside it where there is room, else under or above it.
            var (cx, cy) = (p.X + p.Width / 2 - w / 2, p.Y + p.Height / 2 - h / 2);
            (x, y) = p.X - w - 16 > 8 ? (p.X - w - 16, cy) : p.Right + w + 16 < ActualWidth - 8 ? (p.Right + 16, cy) : p.Bottom + h + 16 < ActualHeight - 8 ? (cx, p.Bottom + 16) : (cx, p.Y - h - 16);
        }
        card.Margin = new(Math.Clamp(x, 8, Math.Max(8, ActualWidth - w - 8)), Math.Clamp(y, 8, Math.Max(8, ActualHeight - h - 8)), 0, 0);
        Children.Add(card);
    }
}
