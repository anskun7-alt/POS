using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CornerTill.Core;

namespace CornerTill.Pos;

/// <summary>People who are waiting: find the sale by name, see what is in it, go on with it or take the money.</summary>
class OpenSalesPage : Page
{
    static Shop S => Ui.Shop;
    readonly List<OpenOrderInfo> _all = S.OpenOrders();
    readonly ListBox _list = new();
    readonly TextBox _search;
    readonly ContentControl _side = new() { Focusable = false };

    public OpenSalesPage(long select = 0)
    {
        _search = Lists.Search("Name, phone or number", () => Fill(), 420);
        _search.Height = 42;
        var head = Head($"On hold ({_all.Count})", Ui.Main.ToSale);
        if (_all.Count == 0) { Content = Ui.Grid("auto,*", "", head, Lists.Empty("Nobody is waiting.\n\nPress Hold (F9) on a sale to keep it here while you serve the next customer.").At(1)); return; }
        _list.BorderThickness = new(0);
        _list.SelectionChanged += (_, _) => Side();
        _list.MouseDoubleClick += (_, _) => { if (Chosen != null) Ui.Go(Open); };
        var sum = Ui.T($"{Ui.M(_all.Sum(o => o.Total))} in all", 14, false, "FgDim");
        var side = Ui.Panel(_side, "BgDark");
        side.Margin = new(0, 10, 10, 10); side.CornerRadius = new(8);
        Content = Ui.Grid("auto,*", "", head, Ui.Grid("", "*,440",
            Ui.Grid("auto,*", "", Ui.Grid("", "*,auto", _search, sum.Margin(20, 0, 4, 0).At(0, 1)).Margin(0, 0, 0, 10), Ui.Panel(_list).At(1)).Margin(10, 10, 10, 10), side.At(0, 1)).At(1));
        Fill(select);
        Loaded += (_, _) => _search.Focus();
    }

    OpenOrderInfo? Chosen => (_list.SelectedItem as ListBoxItem)?.Tag as OpenOrderInfo;

    internal static string Ago(DateTime t)
    {
        var m = (int)(S.Now - t).TotalMinutes;
        return m < 1 ? "just now" : m < 60 ? $"{m} min ago" : t.Date == S.Now.Date ? $"since {t:HH:mm}" : $"since {t:dd-MM HH:mm}";
    }

    void Fill(long select = 0)
    {
        if (select == 0) select = Chosen?.Id ?? 0;
        _list.Items.Clear();
        foreach (var o in _all.Where(o => o.Matches(_search.Text.Trim())).OrderByDescending(o => o.CreatedAt))
        {
            var here = o.Id == Ui.Order.Id;
            var name = Ui.T(o.Title, 17, true);
            var about = new[] { o.Note != "" && o.CustomerName != "" ? o.CustomerName : "", o.Phone, o.Title.EndsWith(o.Number) ? "" : o.Number, $"{o.Items} {(o.Items == 1 ? "item" : "items")}", S.ManyRegisters ? o.RegisterName : o.UserName, here ? "on the screen now" : "" };
            var row = Ui.Grid("", "auto,*,auto,120", Ui.Icon(o.Locked ? Glyph.Lock : Glyph.Person, 20, o.Locked ? "Warn" : null).Margin(4, 0, 16, 0),
                Ui.Col(name, Ui.T(string.Join("  ·  ", about.Where(x => x != "")), 13).Margin(0, 3, 0, 0)).At(0, 1), Ui.T(Ago(o.CreatedAt), 13).Margin(12, 0, 0, 0).At(0, 2), Ui.T(Ui.M(o.Total), 18, true).At(0, 3));
            ((FrameworkElement)row.Children[3]).HorizontalAlignment = HorizontalAlignment.Right;
            _list.Items.Add(new ListBoxItem { Content = row, Tag = o, Focusable = false, Padding = new(12, 11, 14, 11) });
        }
        _list.SelectedItem = _list.Items.OfType<ListBoxItem>().FirstOrDefault(i => ((OpenOrderInfo)i.Tag).Id == select) ?? (_list.Items.Count > 0 ? _list.Items[0] : null);
        if (_list.Items.Count == 0) _side.Content = Lists.Empty("Nobody with this name is waiting");
    }

    void Side()
    {
        if (Chosen is not { } o) { _side.Content = null; return; }
        var order = S.LoadOrder(o.Id);
        var lines = new StackPanel();
        foreach (var i in order.Items.Where(i => i.Counts))
            lines.Children.Add(Ui.Grid("", "60,*,auto", Ui.T(Ui.Q(i.Qty), 14, true), Ui.T(i.NameAndPack, 14, wrap: true).At(0, 1), Ui.T(Ui.M(Money.Times(i.Price, i.Qty)), 14).Margin(10, 0, 0, 0).At(0, 2)).Margin(0, 0, 0, 10));
        var name = Ui.T(o.Title, 21, wrap: true);
        name.FontWeight = FontWeights.SemiBold;
        var head = Ui.Col(name, Ui.T($"{o.Number}  ·  {o.CreatedAt:dd-MM-yyyy HH:mm}  ·  {o.UserName}", 13, false, "FgDim").Margin(0, 4, 0, 14), Ui.Line());
        Button Act(string glyph, string text, string key, Func<Task> go, string? style = null) { var b = Ui.B(Ui.Label(glyph, key == "" ? text : $"{text}  ({key})", 15, 16), () => Ui.Go(go), style); b.Height = 50; b.Focusable = false; return b; }
        var total = Ui.Grid("", "*,auto", Ui.T("Total", 16), Ui.T(Ui.M(o.Total), 26, true).At(0, 1)).Margin(0, 12, 0, 14);
        var small = Ui.Grid("", "*,*", Act(Glyph.Edit, "Change the name", "", Rename).Margin(0, 8, 4, 0), Act(Glyph.Trash, "Remove", "Del", Remove).Margin(4, 8, 0, 0).At(0, 1));
        _side.Content = Ui.Grid("auto,*,auto", "", head, new ScrollViewer { Content = lines, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Margin = new(0, 14, 0, 0) }.At(1),
            Ui.Col(Ui.Line(), total, Act(Glyph.Right, "Go on with this sale", "Enter", Open, "Solid"), Act(Glyph.Cash, "Take the money now", "F10", Pay, "GreenButton").Margin(0, 8, 0, 0), small).At(2)).Margin(20, 18, 20, 18);
    }

    /// <summary>Puts the chosen sale on the screen. What is on it now is first saved or dropped.</summary>
    Task<bool> Take() => Take((Chosen ?? throw new ShopException("Choose a sale first.")).Id);

    internal static async Task<bool> Take(long id)
    {
        if (id == Ui.Order.Id) return true;
        if (!await Dialogs.LeaveSale()) return false;
        Ui.Order = S.LoadOrder(id);
        return true;
    }

    async Task Open() { if (await Take()) Ui.Main.ToSale(); }

    async Task Pay()
    {
        if (!await Take()) return;
        Ui.Main.ToSale();
        Ui.Main.Sale!.Pay();
    }

    async Task Rename()
    {
        var o = Chosen!;
        var order = o.Id == Ui.Order.Id ? Ui.Order : S.LoadOrder(o.Id);
        if (await Dialogs.HoldName(order)) Ui.Main.Show(new OpenSalesPage(o.Id));
    }

    async Task Remove()
    {
        if (Chosen is not { } o) return;
        if (!await Counter.Allowed("void")) return;
        var order = S.LoadOrder(o.Id);
        order.NotLocked();
        var reason = "";
        if (S.VoidOrderNeedsReason(order))
        {
            if (await Dialogs.VoidReason($"Why is the sale of {o.Title} not needed any more?") is not { } r) return;
            reason = r;
        }
        else if (!await Ui.Confirm("Remove this sale", $"{o.Title}, {Ui.M(o.Total)}. It cannot be brought back.", "Remove", true)) return;
        S.VoidOrder(order, reason);
        if (o.Id == Ui.Order.Id) Ui.Order = S.NewOrder();
        Ui.Main.Toast($"{o.Title} removed");
        Ui.Main.Show(new OpenSalesPage());
    }

    public override bool OnKey(Key k)
    {
        switch (k)
        {
            case Key.Escape: Ui.Main.ToSale(); return true;
            case Key.Up or Key.Down when _list.Items.Count > 0:
                _list.SelectedIndex = Math.Clamp(_list.SelectedIndex + (k == Key.Down ? 1 : -1), 0, _list.Items.Count - 1);
                _list.ScrollIntoView(_list.SelectedItem);
                return true;
            case Key.Enter when Chosen != null: Ui.Go(Open); return true;
            case Key.F10 when Chosen != null: Ui.Go(Pay); return true;
            case Key.Delete when Chosen != null && _search.Text == "": Ui.Go(Remove); return true;
            default: return false;
        }
    }
}
