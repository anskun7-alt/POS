using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using CornerTill.Core;

namespace CornerTill.Pos;

/// <summary>What the customer sees on the second screen: the items, the total, and the change after paying.</summary>
class CustomerView : UserControl
{
    static Shop S => Ui.Shop;

    public CustomerView()
    {
        this.Res(BackgroundProperty, "BgDark").Res(ForegroundProperty, "Fg");
        FontFamily = new("Segoe UI");
        Focusable = false;
        IsHitTestVisible = false;
        Show(Ui.Order);
    }

    static TextBlock Mid(TextBlock t) { t.HorizontalAlignment = HorizontalAlignment.Center; t.TextAlignment = TextAlignment.Center; return t; }

    static void Middle(StackPanel col) => col.VerticalAlignment = VerticalAlignment.Center;

    static StackPanel ShopName()
    {
        var col = new StackPanel();
        if (Receipt.Logo() is { } logo) col.Children.Add(new Image { Source = logo, MaxHeight = 130, MaxWidth = 320, Stretch = Stretch.Uniform, Margin = new(0, 0, 0, 18) });
        col.Children.Add(Mid(Ui.T(S.Setting("shop.name"), 40, true, wrap: true)));
        return col;
    }

    public void Show(Order o)
    {
        if (!o.HasItems)
        {
            var hello = ShopName();
            hello.Children.Add(Mid(Ui.T("Welcome", 26, false, "FgDim")).Margin(0, 8, 0, 0));
            foreach (var x in S.OfferList(true).Where(x => x.Runs(S.Now)).Take(4)) hello.Children.Add(Mid(Ui.T($"{x.Name}: {x.What}", 24, true, "Success")).Margin(0, 14, 0, 0));
            Middle(hello);
            Content = hello;
            return;
        }
        var t = o.Totals;
        var list = new StackPanel();
        // The newest items are at the end, so the last ones are always seen.
        foreach (var l in t.Lines.Skip(Math.Max(0, t.Lines.Count - 9)))
        {
            var sum = Ui.T(Ui.M(l.Item.Total), 24, true).Margin(16, 0, 0, 0).At(0, 2);
            var name = Ui.Col(Ui.T(l.Item.NameAndPack, 23), Ui.T($"{Ui.Q(l.Item.Qty)} x {Ui.M(l.Item.Price)}" + (l.Item.ItemDiscount > 0 ? $"     {(l.Item.OfferName == "" ? "Discount" : l.Item.OfferName)} −{Ui.M(l.Item.ItemDiscount)}" : ""), 15, false, l.Item.ItemDiscount > 0 ? "Success" : "FgDim"));
            var row = new Border { Child = Ui.Grid("", "*,auto,auto", name, sum), BorderThickness = new(0, 0, 0, 1), Padding = new(0, 9, 0, 9) }.Res(Border.BorderBrushProperty, "Line");
            list.Children.Add(row);
        }
        list.VerticalAlignment = VerticalAlignment.Bottom;
        var right = ShopName();
        if (t.Discount > 0) right.Children.Add(Mid(Ui.T($"You save {Ui.M(t.Discount)}", 26, true, "Success")).Margin(0, 40, 0, 0));
        right.Children.Add(Mid(Ui.T("To pay", 24, false, "FgDim")).Margin(0, 40, 0, 0));
        right.Children.Add(Fit(Ui.T($"{S.Setting("shop.currency")} {Ui.M(t.Total)}", 72, true, "Accent")));
        if (S.PointsOn && o.Customer is { } c) right.Children.Add(Mid(Ui.T($"{c.Name}: {S.Points(c.Id)} points", 22)).Margin(0, 24, 0, 0));
        Middle(right);
        var side = new Border { Child = right, Padding = new(30) }.Res(Border.BackgroundProperty, "Bg");
        Content = Ui.Grid("", "3*,2*", new Border { Child = list, Padding = new(40, 20, 40, 30), ClipToBounds = true }, side.At(0, 1));
    }

    /// <summary>A long amount gets smaller instead of being cut.</summary>
    static Viewbox Fit(TextBlock t) => new() { Child = t, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Center };

    public void Done(SaleDocument d)
    {
        var col = ShopName();
        col.Children.Add(Mid(Ui.T("Thank you!", 46, true, "Success")).Margin(0, 26, 0, 10));
        col.Children.Add(Mid(Ui.T($"Total {Ui.M(d.Total)}", 26, false, "FgDim")));
        if (d.Change > 0)
        {
            col.Children.Add(Mid(Ui.T("Your change", 24)).Margin(0, 30, 0, 0));
            col.Children.Add(Fit(Ui.T($"{S.Setting("shop.currency")} {Ui.M(d.Change)}", 80, true, "Accent")));
        }
        if (S.PointsOf(d) is { } p) col.Children.Add(Mid(Ui.T($"+{p.Earned} points. You have {p.Left}.", 22)).Margin(0, 24, 0, 0));
        Middle(col);
        Content = col;
    }
}

/// <summary>Puts the customer's view on the screen the till itself is not on.</summary>
static class CustomerScreen
{
    static Window? _window;
    static CustomerView? _view;
    /// <summary>The thank-you stays until the next item is added.</summary>
    static bool _thanks;

    public static void Show(Order o) { if (_view == null || (_thanks && !o.HasItems)) return; _thanks = false; _view.Show(o); }
    public static void Done(SaleDocument d) { if (_view == null) return; _thanks = true; _view.Done(d); }

    /// <summary>Opens or closes it as Settings say. False when it is wanted but there is only one screen.</summary>
    public static bool Apply(Window? till)
    {
        _window?.Close();
        (_window, _view, _thanks) = (null, null, false);
        if (!Ui.Shop.Flag("device.customerScreen")) return true;
        if (till == null || Other(till) is not { } r) return false;
        _view = new();
        _window = new() { Content = _view, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Focusable = false, Owner = till, Title = "CornerTill customer screen", WindowStartupLocation = WindowStartupLocation.Manual };
        var handle = new WindowInteropHelper(_window).EnsureHandle();
        SetWindowPos(handle, IntPtr.Zero, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, 0x0014); // keeps its place in the pile, takes no focus
        _window.Show();
        return true;
    }

    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
    delegate bool Each(IntPtr monitor, IntPtr dc, ref Rect r, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, Each each, IntPtr data);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr window, int flags);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int w, int h, int flags);

    static Rect? Other(Window till)
    {
        var mine = MonitorFromWindow(new WindowInteropHelper(till).Handle, 2);
        Rect? found = null;
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr m, IntPtr _, ref Rect r, IntPtr _) => { if (m != mine) found ??= r; return true; }, IntPtr.Zero);
        return found;
    }
}
