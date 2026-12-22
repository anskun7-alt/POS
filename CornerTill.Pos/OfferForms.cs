using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using CornerTill.Core;

namespace CornerTill.Pos;

/// <summary>The forms for offers, price lists, tables, and what is inside a deal.</summary>
static partial class Forms
{
    /// <summary>The products in a deal, with how many of each.</summary>
    sealed class PartRows : StackPanel
    {
        readonly StackPanel _list = new();
        readonly List<(ProductPart Part, TextBox Qty)> _rows = [];
        readonly TextBlock _sum = Ui.T("", 14, true);

        public PartRows(Product p)
        {
            Children.Add(Ui.T("For something like \"Burger + drink\" at one price. Selling it takes the products below off the stock. The deal has no stock of its own. Leave it empty for a normal product.", 13, false, "FgDim", true).Margin(0, 4, 0, 12));
            Children.Add(_list);
            var add = Ui.B(Ui.Label(Glyph.Add, "Add a product", 14), () => Ui.Go(async () =>
            {
                if (await Counter.PickProduct("What is in the deal?", x => !x.IsDeal && x.Id != p.Id) is not { } x) return;
                if (_rows.Any(r => r.Part.ProductId == x.Id)) throw new ShopException($"{x.Name} is in the deal already. Change its quantity.");
                Add(new() { ProductId = x.Id, Name = x.Name, Unit = x.UnitName, AllowFraction = x.AllowFraction, Cost = x.Cost });
            }));
            add.HorizontalAlignment = HorizontalAlignment.Left; add.Height = 38;
            Children.Add(add.Margin(0, 6, 0, 10));
            Children.Add(_sum);
            foreach (var x in p.Parts) Add(x);
        }

        void Add(ProductPart x)
        {
            var qty = Ui.Box(Ui.Q(x.Qty));
            qty.TextAlignment = TextAlignment.Right;
            qty.TextChanged += (_, _) => Sum();
            var row = Ui.Grid("", "*,90,90,42", Ui.T(x.Name, 15, true), qty.At(0, 1), Ui.T(x.Unit, 13, false, "FgDim").Margin(8, 0, 0, 0).At(0, 2));
            var entry = (x, qty);
            row.Children.Add(Ui.B(Ui.Icon(Glyph.X, 12), () => { _list.Children.Remove(row); _rows.Remove(entry); Sum(); }, "Flat", "Take it out").At(0, 3));
            _list.Children.Add(row.Margin(0, 0, 0, 8));
            _rows.Add(entry);
            Sum();
        }

        void Sum() => _sum.Text = _rows.Count == 0 ? "" : $"Costs the shop {Ui.M(_rows.Sum(r => Money.TryParseQty(r.Qty.Text, out var q) ? Money.Times(r.Part.Cost, q) : 0))}";

        public List<ProductPart> Read() => _rows.Select(r => new ProductPart
        {
            ProductId = r.Part.ProductId, Name = r.Part.Name, Unit = r.Part.Unit, AllowFraction = r.Part.AllowFraction, Cost = r.Part.Cost,
            Qty = Money.TryParseQty(r.Qty.Text, out var q) ? q : throw new ShopException($"Enter how many {r.Part.Name} are in the deal."),
        }).ToList();
    }

    // ------------------------------------------------------------------ offers

    static DateTime? DayOf(TextBox b, string what) => b.Text.Trim() == "" ? null
        : DateTime.TryParseExact(b.Text.Trim().Replace('/', '-').Replace('.', '-'), ["dd-MM-yyyy", "d-M-yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : throw new ShopException($"Write the {what} as day-month-year, for example 25-12-2026.");

    static int ClockOf(TextBox b) => b.Text.Trim() == "" ? 0
        : TimeOnly.TryParseExact(b.Text.Trim(), ["HH:mm", "H:mm", "%H", "HH"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t.Hour * 60 + t.Minute : throw new ShopException("Write the hours like 17:00.");

    static int Whole(TextBox b, string what) => int.TryParse(b.Text.Trim(), out var n) && n is > 0 and < 1000 ? n : throw new ShopException($"Enter {what}.");

    public static async Task<bool> Offer(Offer o)
    {
        var name = Ui.Box(o.Name, "For example Weekend 10% off", 520);
        var kinds = new[] { "Percent off", "Amount off each one", "Buy some, get some free", "Several for one price" };
        var kind = new ComboBox { ItemsSource = kinds, SelectedIndex = (int)o.Kind, Width = 250, HorizontalAlignment = HorizontalAlignment.Left };
        var value = Ui.Box(o.Value == 0 ? "" : Rs(o.Value), "", 120);
        var buy = Ui.Box(o.Buy.ToString(), "", 80);
        var free = Ui.Box(o.Free.ToString(), "", 80);
        var how = new ContentControl { Focusable = false };
        void How()
        {
            foreach (var b in new[] { value, buy, free }) (b.Parent as Panel)?.Children.Remove(b);
            how.Content = kind.SelectedIndex switch
            {
                0 => Ui.Field("Percent", value), 1 => Ui.Field("Amount off", value),
                2 => Ui.Row(Ui.Field("Buy", buy).Margin(0, 0, 14, 0), Ui.Field("Get free", free)),
                _ => Ui.Row(Ui.Field("How many", buy).Margin(0, 0, 14, 0), Ui.Field("Price for all of them", value)),
            };
        }
        kind.SelectionChanged += (_, _) => How();
        How();

        var (product, group) = (o.ProductId, o.GroupId);
        var forWhat = Ui.T(o.ForText, 15, true);
        Button For(string text, Func<Task> go) { var b = Ui.B(text, () => Ui.Go(go)); b.Height = 36; b.Margin = new(0, 0, 8, 0); return b; }
        var who = Ui.Col(forWhat.Margin(0, 0, 0, 8), Ui.Row(
            For("Everything", () => { (product, group, forWhat.Text) = (null, null, "Everything"); return Task.CompletedTask; }),
            For("One product", async () => { if (await Counter.PickProduct("Offer on which product?") is { } p) (product, group, forWhat.Text) = (p.Id, null, p.Name); }),
            For("A product group", async () =>
            {
                var groups = S.Groups();
                if (groups.Count == 0) throw new ShopException("There are no product groups yet.");
                var pick = Ui.Pick(groups, g => g.Id == group, 360);
                if (pick.SelectedItem == null) pick.SelectedIndex = 0;
                if (await Ui.Main.Ask("Offer on which group?", pick, () => { }) && pick.SelectedItem is ProductGroup g) (product, group, forWhat.Text) = (null, g.Id, "Group: " + g.Name);
            })));

        var from = Ui.Box(o.From?.ToString("dd-MM-yyyy") ?? "", "At once", 130);
        var to = Ui.Box(o.To?.ToString("dd-MM-yyyy") ?? "", "No end", 130);
        static string Clock(int m) => $"{m / 60:00}:{m % 60:00}";
        var start = Ui.Box(o.Start == o.End ? "" : Clock(o.Start), "All day", 100);
        var end = Ui.Box(o.Start == o.End ? "" : Clock(o.End), "All day", 100);
        var days = Core.Offer.DayNames.Select((d, n) => new ToggleButton { Content = Ui.T(d, 13), IsChecked = (o.Days >> n & 1) == 1, Width = 54, Height = 36, Margin = new(0, 0, 5, 0) }).ToList();
        foreach (var d in days)
        {
            void Paint() => d.Res(Control.BackgroundProperty, d.IsChecked == true ? "Accent" : "BgDark");
            d.Res(Control.ForegroundProperty, "Fg").Res(Control.BorderBrushProperty, "Line");
            d.Template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse("<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ToggleButton'><Border Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='1'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border></ControlTemplate>");
            d.Click += (_, _) => Paint();
            Paint();
        }
        var on = Ui.Switch("Active", o.Enabled);
        var body = Ui.Col(Ui.Field("Name (printed on the receipt)", name), Ui.Row(Ui.Field("What the customer gets", kind).Margin(0, 0, 20, 0), how), Ui.Field("For", who),
            Ui.Row(Ui.Field("First day", from).Margin(0, 0, 14, 0), Ui.Field("Last day", to).Margin(0, 0, 14, 0), Ui.Field("From hour", start).Margin(0, 0, 14, 0), Ui.Field("To hour", end)),
            Ui.Field("On these days", Ui.Row([.. days])), on.Margin(0, 12, 0, 0),
            Ui.T("The till gives the best running offer by itself. Offers are not added together, and a discount typed by the cashier takes the offer's place.", 13, false, "FgDim", true).Margin(0, 8, 0, 0));
        body.Width = 580;
        return await Ui.Main.Ask(o.Id == 0 ? "New offer" : "Edit offer", body, () =>
        {
            var k = (OfferKind)kind.SelectedIndex;
            var (a, b) = (ClockOf(start), ClockOf(end));
            if ((start.Text.Trim() == "") != (end.Text.Trim() == "")) throw new ShopException("Write both hours, or leave both empty for all day.");
            if (start.Text.Trim() != "" && a == b) throw new ShopException("The two hours are the same. Leave both empty for all day.");
            S.SaveOffer(new()
            {
                Id = o.Id, Name = name.Text, Kind = k, Value = k == OfferKind.BuyGetFree ? 0 : Amount(value, "number"),
                Buy = k >= OfferKind.BuyGetFree ? Whole(buy, "how many are bought") : 2, Free = k == OfferKind.BuyGetFree ? Whole(free, "how many are free") : 1,
                ProductId = product, GroupId = group, From = DayOf(from, "first day"), To = DayOf(to, "last day"), Days = days.Select((d, n) => d.IsChecked == true ? 1 << n : 0).Sum(), Start = a, End = b, Enabled = on.IsChecked == true,
            });
        }, "Save", focus: name);
    }

    // ------------------------------------------------------------- price lists

    public static async Task<bool> PriceList(PriceList l)
    {
        var name = Ui.Box(l.Name, "For example Shopkeepers");
        var percent = Ui.Box(l.Percent == 0 ? "" : Rs(l.Percent), "0");
        var on = Ui.Switch("Active", l.Enabled);
        var list = new StackPanel();
        var rows = new List<(long Id, string Name, TextBox Price)>();
        void Add(Product p, long price)
        {
            var box = Ui.Box(Rs(price));
            box.TextAlignment = TextAlignment.Right;
            var normal = Ui.T(Ui.M(p.PriceWithTax), 14, false, "FgDim").Margin(0, 0, 14, 0);
            normal.HorizontalAlignment = HorizontalAlignment.Right;
            var row = Ui.Grid("", "*,120,120,42", Ui.T(p.Name, 14, true), normal.At(0, 1), box.At(0, 2));
            var entry = (p.Id, p.Name, box);
            row.Children.Add(Ui.B(Ui.Icon(Glyph.X, 12), () => { list.Children.Remove(row); rows.Remove(entry); }, "Flat", "Back to the normal price").At(0, 3));
            list.Children.Insert(0, row.Margin(0, 0, 0, 6));
            rows.Add(entry);
        }
        foreach (var p in S.Products().Where(p => l.Prices.ContainsKey(p.Id)).Reverse()) Add(p, l.Prices[p.Id]);
        var add = Ui.B(Ui.Label(Glyph.Add, "Own price for a product", 14), () => Ui.Go(async () =>
        {
            if (await Counter.PickProduct("Own price for which product?", p => rows.All(r => r.Id != p.Id)) is { } p) Add(p, p.PriceWithTax);
        }));
        add.HorizontalAlignment = HorizontalAlignment.Left; add.Height = 38;
        static TextBlock Head(string t, double right) { var h = Ui.T(t, 12, false, "FgDim").Margin(0, 0, right, 4); h.HorizontalAlignment = HorizontalAlignment.Right; return h; }
        var body = Ui.Col(Two(Ui.Field("Name", name), Ui.Field("Percent off every product", percent)), on, add.Margin(0, 8, 0, 10),
            Ui.Grid("", "*,120,120,60", Head("Normal price", 14).At(0, 1), Head("Their price", 0).At(0, 2)),
            new ScrollViewer { Content = list, Height = 260, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Padding = new(0, 0, 8, 0) },
            Ui.T("Give the list to a customer under Customers & suppliers. Their prices come up by themselves when they are chosen on a sale.", 13, false, "FgDim", true).Margin(0, 8, 0, 0));
        body.Width = 600;
        return await Ui.Main.Ask(l.Id == 0 ? "New price list" : "Edit price list", body, () => S.SavePriceList(new()
        {
            Id = l.Id, Name = name.Text, Percent = Amount(percent, "percent"), Enabled = on.IsChecked == true,
            Prices = rows.ToDictionary(r => r.Id, r => r.Price.Text.Trim() != "" && Money.TryParse(r.Price.Text, out var v) ? v : throw new ShopException($"Enter a price for {r.Name}.")),
        }), "Save", focus: name);
    }

    public static async Task<bool> Table(DiningTable t)
    {
        var name = Ui.Box(t.Name, "For example Table 4", 420);
        var area = Ui.Box(t.Area, "For example Garden (may be empty)", 420);
        var on = Ui.Switch("Active", t.Enabled);
        return await Ui.Main.Ask(t.Id == 0 ? "New table" : "Edit table", Ui.Col(Ui.Field("Name", name), Ui.Field("Part of the shop", area), on),
            () => S.SaveTable(new() { Id = t.Id, Name = name.Text, Area = area.Text, Enabled = on.IsChecked == true }), "Save", focus: name);
    }

    /// <summary>Points added or taken off by hand, always with a reason.</summary>
    public static async Task<bool> Points(Customer c)
    {
        var change = Ui.Box("", "50, or -50 to take off", 420);
        var why = Ui.Box("", "Why?", 420);
        return await Ui.Main.Ask("Points of " + c.Name, Ui.Col(Ui.T($"{S.Points(c.Id)} points now", 18, true), Ui.Field("Add", change), Ui.Field("Reason", why)),
            () => S.CorrectPoints(c.Id, long.TryParse(change.Text.Trim(), out var n) ? n : throw new ShopException("Enter a whole number."), why.Text), "Save", focus: change);
    }
}
