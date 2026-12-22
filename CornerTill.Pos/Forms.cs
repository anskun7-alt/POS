using System.Windows;
using System.Windows.Controls;
using CornerTill.Core;

namespace CornerTill.Pos;

/// <summary>Add / edit windows for everything kept in lists. Each returns true when it was saved.</summary>
static partial class Forms
{
    static Shop S => Ui.Shop;
    static string Rs(long paisa) => (paisa / 100m).ToString("0.##");
    static long Amount(TextBox b, string what) => b.Text.Trim() == "" ? 0 : Money.TryParse(b.Text, out var v) ? v : throw new ShopException($"Enter a valid {what}.");

    /// <summary>Two fields beside each other.</summary>
    static FrameworkElement Two(FrameworkElement a, FrameworkElement b) => Ui.Grid("", "*,20,*", a, b.At(0, 2));

    static readonly string[] Colours = ["", "#1F6F8B", "#4C6FA5", "#6A4C93", "#B5532A", "#B8860B", "#2E7D5B", "#558B2F", "#8A3B4A", "#5F6B73"];

    static (FrameworkElement, Func<string>) ColourPick(string now)
    {
        var row = new WrapPanel();
        var picks = Colours.Append(now).Distinct().Select(c => new RadioButton { Width = 44, Height = 36, GroupName = "colour", IsChecked = c == now, Tag = c, Margin = new(0, 0, 4, 4), Content = new Border { Width = 22, Height = 18, Background = Ui.Colour(c) } }).ToList();
        picks.ForEach(p => row.Children.Add(p));
        return (row, () => (string)picks.First(p => p.IsChecked == true).Tag);
    }

    // ---------------------------------------------------------------- product

    /// <summary>The packs of one product: what it is, how many are inside, its price and its barcode.</summary>
    sealed class PackRows : StackPanel
    {
        const string Cols = "115,8,18,60,8,56,8,80,8,*,42";
        readonly List<(ComboBox Kind, TextBox Size, TextBox Price, TextBox Code, FrameworkElement Row)> _rows = [];
        readonly StackPanel _list = new();
        readonly List<Unit> _units;
        readonly Func<string> _single;
        readonly TextBlock _heads;

        public PackRows(Product p, Func<string> single)
        {
            _single = single;
            _units = S.Units().Where(u => u.Enabled || p.Packs.Any(k => k.UnitId == u.Id)).ToList();
            _heads = Ui.T("", 13, false, "FgDim", true);
            var add = Ui.B(Ui.Label(Glyph.Add, "Add a pack", 14), () => Add(new()));
            add.HorizontalAlignment = HorizontalAlignment.Left; add.Height = 38; add.Margin = new(0, 10, 0, 0);
            Children.Add(_heads.Margin(0, 10, 0, 10));
            static TextBlock H(string t, int c) { var h = Ui.T(t, 12, false, "FgDim"); if (c is 3 or 7) h.HorizontalAlignment = HorizontalAlignment.Right; return h.At(0, c); }
            Children.Add(Ui.Grid("", Cols, H("Pack", 0), H("Holds", 3), H("Price", 7), H("Barcode", 9)).Margin(0, 0, 0, 4));
            Children.Add(_list);
            Children.Add(add);
            Children.Add(Ui.T("Leave the price empty to charge as many times the single price. Scanning the pack's barcode sells or receives the whole pack; the stock moves by what is inside.", 13, false, "FgDim", true).Margin(0, 14, 0, 0));
            foreach (var k in p.Packs) Add(k);
            Named();
        }

        /// <summary>The single unit's name is read from the first tab, so it follows a change there.</summary>
        public void Named()
        {
            var one = _single() == "" ? "single" : _single();
            _heads.Text = $"The stock is counted in {one}. Say here how many {one} are in this product's carton, box or tray. Every product has its own sizes.";
            foreach (var r in _rows) ((TextBlock)((Grid)r.Row).Children[3]).Text = one;
        }

        void Add(ProductPack k)
        {
            var kind = Ui.Pick(_units, u => u.Id == k.UnitId || (k.UnitId == 0 && u.Name == "Carton"), 115);
            TextBox Box(string text, string hint) { var b = Ui.Box(text, hint); b.TextAlignment = TextAlignment.Right; return b; }
            var size = Box(k.Contains == 0 ? "" : Ui.Q(k.Contains).Replace(",", ""), "48");
            var price = Box(k.Price == 0 ? "" : Rs(k.Price), "Price");
            var code = Ui.Box(k.Barcode, "Scan its barcode");
            var one = Ui.T("", 13);
            one.TextTrimming = TextTrimming.CharacterEllipsis;
            var equals = Ui.T("=", 16, true);
            var row = Ui.Grid("", Cols, kind, equals.At(0, 2), size.At(0, 3), one.At(0, 5), price.At(0, 7), code.At(0, 9));
            row.Children.Add(Ui.B(Ui.Icon(Glyph.X, 12), () => { _list.Children.Remove(row); _rows.RemoveAll(r => r.Row == row); }, "Flat", "Remove this pack").At(0, 10));
            row.Margin = new(0, 0, 0, 8);
            _list.Children.Add(row);
            _rows.Add((kind, size, price, code, row));
            Named();
        }

        /// <summary>The scan belongs to the pack whose barcode box is being filled in.</summary>
        public bool Scanned(string code)
        {
            if (_rows.FirstOrDefault(r => r.Code.IsKeyboardFocused).Code is not { } box) return false;
            box.Text = code;
            return true;
        }

        public List<ProductPack> Read() => _rows.Select(r => new ProductPack
        {
            UnitId = (r.Kind.SelectedItem as Unit)?.Id ?? 0, UnitName = (r.Kind.SelectedItem as Unit)?.Name ?? "",
            Contains = Money.TryParseQty(r.Size.Text, out var q) ? q : 0, Price = Amount(r.Price, "pack price"), Barcode = r.Code.Text.Trim(),
        }).ToList();
    }

    /// <param name="note">Said above the form: why it opened, when the till opened it by itself.</param>
    public static async Task<bool> Product(Product p, string note = "")
    {
        var isNew = p.Id == 0;
        // A fresh one: what is typed here and then cancelled must not stay in the list behind it.
        if (!isNew) p = S.Products().FirstOrDefault(x => x.Id == p.Id) ?? throw new ShopException("This product is not on the list any more.");
        var name = Ui.Box(p.Name, "Product name");
        var code = Ui.Box(p.Code);
        var bars = Ui.Box(string.Join("\n", p.Barcodes), "Scan here. One barcode on each line.");
        bars.AcceptsReturn = true; bars.Height = 66; bars.VerticalContentAlignment = VerticalAlignment.Top;
        var gen = Ui.B("Generate barcode", () => bars.Text = (bars.Text.Trim() + "\n" + S.NewBarcode()).Trim());
        gen.Margin = new(0, 6, 0, 0); gen.HorizontalAlignment = HorizontalAlignment.Left; gen.Height = 34;
        var units = S.Units().Where(u => u.Enabled || u.Id == p.UnitId).ToList(); // one that was switched off stays on the products that have it
        var unit = Ui.Pick(units, u => u.Id == p.UnitId || (isNew && p.UnitId == null && u.Name == "Piece"), double.NaN);
        var packs = new PackRows(p, () => (unit.SelectedItem as Unit)?.Name ?? "");
        unit.SelectionChanged += (_, _) => packs.Named();
        var groups = new List<ProductGroup> { new() { Name = "(no group)" } };
        groups.AddRange(S.Groups());
        var group = Ui.Pick(groups, g => g.Id == (p.GroupId ?? 0), double.NaN);
        foreach (var c in new[] { unit, group }) c.HorizontalAlignment = HorizontalAlignment.Stretch;
        var on = Ui.Switch("Active (can be sold)", p.Enabled);
        var defQty = Ui.Switch("Default quantity (off = ask for the quantity each time)", p.UseDefaultQuantity);
        var service = Ui.Switch("Service (not using stock)", p.IsService);
        var quick = Ui.Switch("Quick button for every cashier who has not chosen their own", p.Favourite);
        var age = Ui.Box(p.MinAge == 0 ? "" : p.MinAge.ToString(), "Anybody", 120);
        var parts = new PartRows(p);
        var about = Ui.Box(p.Description);
        about.AcceptsReturn = true; about.Height = 56; about.VerticalContentAlignment = VerticalAlignment.Top;

        var cost = Ui.Box(Rs(p.Cost)); var markup = Ui.Box(""); var price = Ui.Box(Rs(p.Price));
        foreach (var b in new[] { cost, markup, price }) { b.TextAlignment = TextAlignment.Right; b.FontSize = 17; }
        var incl = Ui.Switch("Price includes tax", p.TaxIncluded);
        var change = Ui.Switch("Price change allowed on the sale screen", p.PriceChangeAllowed);
        var taxes = S.Taxes().Where(t => t.Enabled || p.TaxIds.Contains(t.Id)).Select(t => (Tax: t, Box: Ui.Switch(t.ToString(), p.TaxIds.Contains(t.Id)))).ToList();
        var final = Ui.T("", 15, true, "Accent");
        var busy = false;
        void Show(bool fromMarkup)
        {
            if (busy || !Money.TryParse(cost.Text == "" ? "0" : cost.Text, out var c)) return;
            busy = true;
            if (fromMarkup && c > 0 && decimal.TryParse(markup.Text, out var m)) price.Text = Rs(Money.Round(c * (100m + m) / 100m));
            if (Money.TryParse(price.Text == "" ? "0" : price.Text, out var v))
            {
                if (!fromMarkup) markup.Text = c > 0 ? ((v - c) * 100m / c).ToString("0.##") : "";
                var rate = taxes.Where(t => t.Box.IsChecked == true).Sum(t => t.Tax.Rate);
                final.Text = $"Customer pays {Ui.M(new Product { Price = v, TaxIncluded = incl.IsChecked == true, TaxRate = rate }.PriceWithTax)}     Profit {Ui.M(v - c)}";
            }
            busy = false;
        }
        cost.TextChanged += (_, _) => Show(false); price.TextChanged += (_, _) => Show(false); markup.TextChanged += (_, _) => Show(true);
        incl.Click += (_, _) => Show(false); taxes.ForEach(t => t.Box.Click += (_, _) => Show(false));
        Show(false);

        var low = Ui.Box(p.LowStock == 0 ? "" : Ui.Q(p.LowStock), "No warning", 200);
        var opening = Ui.Box("", "0", 200);
        var again = Ui.Box(p.OrderQty == 0 ? "" : Ui.Q(p.OrderQty), "As last time", 200);
        var sellers = new List<Customer> { new() { Name = "(whoever it came from last time)" } };
        sellers.AddRange(S.Customers().Where(c => c.IsSupplier || c.Id == p.SupplierId));
        var seller = Ui.Pick(sellers, c => c.Id == (p.SupplierId ?? 0), 360);
        var (colour, colourOf) = ColourPick(p.Color);
        var comments = Ui.Box(string.Join("\n", p.Comments), "One on each line, for example: No ice");
        comments.AcceptsReturn = true; comments.Height = 120; comments.VerticalContentAlignment = VerticalAlignment.Top;

        var taxCol = Ui.Col(taxes.Select(t => (UIElement)t.Box).ToArray());
        if (taxes.Count == 0) taxCol.Children.Add(Ui.T("No tax rates yet. Add one here, for example GST 18%. Every product can then use it.", 13, false, "FgDim", true));
        var addTax = Ui.B(Ui.Label(Glyph.Add, "New tax rate", 14), () => Ui.Go(async () =>
        {
            if (!await Tax(new())) return;
            if (taxes.Count == 0) taxCol.Children.Clear();
            foreach (var t in S.Taxes(true).Where(t => taxes.All(x => x.Tax.Id != t.Id)))
            {
                var box = Ui.Switch(t.ToString(), true);
                box.Click += (_, _) => Show(false);
                taxes.Add((t, box));
                taxCol.Children.Add(box);
            }
            Show(false);
        }));
        addTax.HorizontalAlignment = HorizontalAlignment.Left; addTax.Height = 36; addTax.Margin = new(0, 8, 0, 0);
        var left = Ui.Col(Ui.Field("Name", name), Two(Ui.Field("Code", code), Ui.Field("Unit (the smallest you sell)", unit)), isNew ? Ui.Field("Sale price", price) : new StackPanel(), Ui.Field("Barcodes", Ui.Col(bars, gen)), Ui.Field("Group", group), on, quick, defQty, service, Ui.Field("Description", about));
        var tax = Ui.Col(Two(Ui.Field("Cost", cost), Ui.Field("Markup %", markup)), isNew ? new StackPanel() : Ui.Field("Sale price", price), final.Margin(0, 10, 0, 6), incl, change, Ui.Field("Taxes on this product", taxCol), addTax);
        var stock = Ui.Col(Ui.T(isNew ? "" : $"In stock now: {p.StockText(S.StockOf(p.Id))}", 17, true).Margin(0, 10, 0, 0), Ui.Field("Warn when this many or fewer are left", low), Ui.Field("Then buy this many", again), Ui.Field("From this supplier", seller));
        if (isNew) stock.Children.Add(Ui.Field("On the shelf right now (opening stock)", opening));
        stock.Children.Add(Ui.T("After this, stock changes only through purchases, sales, returns, losses and counts.", 13, false, "FgDim", true).Margin(0, 12, 0, 0));
        // The picture: kept here until Save, so Cancel changes nothing.
        string? picture = isNew ? null : S.Picture(p.Id);
        var pictureChanged = false;
        var shown = new System.Windows.Controls.Image { Width = 120, Height = 120, Stretch = System.Windows.Media.Stretch.Uniform, Source = Pictures.From(picture) };
        var noPicture = Ui.T("No picture", 13, false, "FgDim");
        noPicture.HorizontalAlignment = HorizontalAlignment.Center; noPicture.VerticalAlignment = VerticalAlignment.Center;
        Button removePicture = null!;
        removePicture = Ui.B(Ui.Label(Glyph.Trash, "Remove", 14), () => { picture = null; pictureChanged = true; ShowPicture(); });
        void ShowPicture() { shown.Source = Pictures.From(picture); noPicture.Visibility = picture == null ? Visibility.Visible : Visibility.Collapsed; removePicture.IsEnabled = picture != null; }
        var choosePicture = Ui.B(Ui.Label(Glyph.Add, "Choose picture", 14), () =>
        {
            var d = new Microsoft.Win32.OpenFileDialog { Filter = "Pictures (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg" };
            if (d.ShowDialog() != true) return;
            picture = Pictures.Shrink(d.FileName); pictureChanged = true; ShowPicture();
        });
        foreach (var b in new[] { choosePicture, removePicture }) { b.Height = 36; b.Margin = new(0, 0, 0, 8); b.HorizontalAlignment = HorizontalAlignment.Left; }
        ShowPicture();
        var pictureBox = Ui.Grid("", "130,*", Ui.Grid("", "", shown, noPicture), Ui.Col(choosePicture, removePicture, Ui.T("Shown on its tile in the Product tiles layout.", 12, false, "FgDim", true)).At(0, 1));
        var more = Ui.Col(Ui.Field("Picture", pictureBox), Ui.Field("Only for customers of this age or older (the cashier is asked to check)", age), Ui.Field("Ready-made comments for this product", comments), Ui.Field("Colour of its button", colour));
        var body = Tabs(590, 470, ("Details", left), ("Price & tax", tax), ("Packs", packs), ("Deal", parts), ("Stock", stock), ("More", more));
        if (note != "")
        {
            var said = Ui.T(note, 14, false, "Accent", true);
            said.Width = 590; said.Margin = new(0, 0, 0, 10);
            body = Ui.Col(said, body);
        }

        var warned = "";
        var (wasDeal, hadPrice) = (p.IsDeal, isNew || p.Price > 0); // as it was, however often Save is pressed
        var asked = Ui.Main.Ask(isNew ? "New product" : "Edit product", body, () =>
        {
            var q = opening.Text.Trim() == "" ? 0 : Money.TryParseQty(opening.Text, out var v) && v >= 0 ? v : throw new ShopException("Enter a valid opening stock.");
            p.Name = name.Text; p.Code = code.Text;
            p.Barcodes = bars.Text.Split(['\n', '\r', ' ', ','], StringSplitOptions.RemoveEmptyEntries).ToList();
            p.UnitId = (unit.SelectedItem as Unit)?.Id;
            p.AllowFraction = (unit.SelectedItem as Unit)?.AllowFraction == true;
            p.UnitName = (unit.SelectedItem as Unit)?.Name ?? "";
            p.Packs = packs.Read();
            p.Parts = parts.Read();
            p.Favourite = quick.IsChecked == true;
            p.MinAge = age.Text.Trim() == "" ? 0 : int.TryParse(age.Text, out var years) && years is >= 0 and <= 99 ? years : throw new ShopException("Enter the age as a number, for example 18.");
            p.GroupId = group.SelectedItem is ProductGroup { Id: > 0 } g ? g.Id : null;
            p.Enabled = on.IsChecked == true; p.UseDefaultQuantity = defQty.IsChecked == true; p.IsService = service.IsChecked == true && !(wasDeal && p.Parts.Count == 0);
            p.Description = about.Text;
            p.Cost = Amount(cost, "cost"); p.Price = Amount(price, "sale price");
            p.TaxIncluded = incl.IsChecked == true; p.PriceChangeAllowed = change.IsChecked == true;
            if (hadPrice && p.Price == 0 && p.Enabled && !p.PriceChangeAllowed && p.Name.Trim() != "") throw new ShopException("Enter the sale price. Without it the product would be sold for 0.");
            if (isNew && warned != p.Name && S.SameName(p.Name) is { } same)
            {
                warned = p.Name;
                throw new ShopException($"{same.Name} (code {same.Code}) is on your list already. Is it the same product? Press Cancel. If this is another one, press Save again.");
            }
            p.TaxIds = taxes.Where(t => t.Box.IsChecked == true).Select(t => t.Tax.Id).ToList();
            p.LowStock = low.Text.Trim() == "" ? 0 : Money.TryParseQty(low.Text, out var l) && l >= 0 ? l : throw new ShopException("Enter a valid quantity for the stock warning.");
            p.OrderQty = again.Text.Trim() == "" ? 0 : Money.TryParseQty(again.Text, out var more) && more >= 0 ? more : throw new ShopException("Enter a valid quantity to buy.");
            if (!p.AllowFraction && p.OrderQty % Money.One != 0) throw new ShopException("This product is counted in whole numbers only.");
            p.SupplierId = seller.SelectedItem is Customer { Id: > 0 } from ? from.Id : null;
            p.Comments = comments.Text.Split('\n').ToList();
            p.Color = colourOf();
            if (q > 0 && p.IsDeal) throw new ShopException("A deal has no stock of its own. Leave the opening stock empty.");
            if (q > 0 && !p.AllowFraction && q % Money.One != 0) throw new ShopException("This product is counted in whole numbers only.");
            S.SaveProduct(p);
            if (pictureChanged) { S.SetPicture(p.Id, picture); Pictures.Changed(p.Id); }
            if (q > 0 && !p.IsService) S.SaveStock(StockKind.InventoryCount, [new() { Product = p, Qty = q, Cost = p.Cost }], note: "Opening stock");
        }, "Save", focus: name);
        // Wherever the cursor is, a scan is this product's barcode and not its name.
        Ui.Main.TakeScans(raw =>
        {
            var scanned = ScanCode.ToKeep(raw);
            if (packs.Scanned(scanned)) return;
            if (ScanCode.Find(S.Products(), raw) is var (other, _) && other.Id != p.Id) throw new ShopException($"{other.Name} already has this barcode.");
            if (bars.Text.Split('\n').Any(x => x.Trim() == scanned)) return;
            bars.Text = (bars.Text.Trim() + "\n" + scanned).Trim();
            Ui.Main.Toast("Barcode added: " + scanned);
        });
        return await asked;
    }

    static FrameworkElement Tabs(double width, double height, params (string Name, FrameworkElement Body)[] tabs)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var view = new ScrollViewer { Content = tabs[0].Body, Height = height, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Padding = new(0, 0, 8, 0) };
        foreach (var (name, body) in tabs)
        {
            var r = new RadioButton { Content = Ui.T(name, 14), GroupName = "tabs", IsChecked = body == tabs[0].Body, Height = 40, Padding = new(14, 0, 14, 0) };
            r.Checked += (_, _) => view.Content = body;
            row.Children.Add(r);
        }
        var col = Ui.Col(row, view.Margin(0, 6, 0, 0));
        col.Width = width;
        return col;
    }

    // ------------------------------------------------------------------ group

    public static async Task<bool> Group(ProductGroup g)
    {
        var name = Ui.Box(g.Name, "Group name", 420);
        var parents = new List<ProductGroup> { new() { Name = "(main group)" } };
        parents.AddRange(S.Groups().Where(x => x.Id != g.Id));
        var parent = Ui.Pick(parents, x => x.Id == (g.ParentId ?? 0), 420);
        var (colour, colourOf) = ColourPick(g.Color);
        var kitchen = Ui.Switch("The kitchen makes these (printed on the kitchen ticket)", g.Kitchen);
        var body = Ui.Col(Ui.Field("Name", name), Ui.Field("Inside", parent), Ui.Field("Colour", colour));
        if (S.Setting("kitchen.printer") != "") body.Children.Add(kitchen);
        return await Ui.Main.Ask(g.Id == 0 ? "New group" : "Edit group", body, () =>
        {
            var next = new ProductGroup { Kitchen = kitchen.IsChecked == true, Id = g.Id, Name = name.Text, ParentId = parent.SelectedItem is ProductGroup { Id: > 0 } p ? p.Id : null, Color = colourOf() };
            g.Id = S.SaveGroup(next);
        }, "Save", focus: name);
    }

    // --------------------------------------------------------------- customer

    public static async Task<bool> Customer(Customer c)
    {
        var name = Ui.Box(c.Name, "Name");
        var phone = Ui.Box(c.Phone, "03001234567");
        var code = Ui.Box(c.Code); var tax = Ui.Box(c.TaxNumber); var mail = Ui.Box(c.Email); var address = Ui.Box(c.Address);
        var discount = Ui.Box(c.DiscountPercent == 0 ? "" : Rs(c.DiscountPercent), "0");
        var isCustomer = Ui.Switch("Customer", c.IsCustomer);
        var isSupplier = Ui.Switch("Supplier", c.IsSupplier);
        var free = Ui.Switch("Tax exempt", c.TaxExempt);
        var on = Ui.Switch("Active", c.Enabled);
        var lists = S.PriceLists().Prepend(new() { Name = "Normal prices" }).ToList();
        var prices = Ui.Pick(lists, l => l.Id == (c.PriceListId ?? 0), double.NaN);
        prices.HorizontalAlignment = HorizontalAlignment.Stretch;
        var card = Ui.Box(c.Card, "Scan the card");
        var body = Ui.Col(Two(Ui.Field("Name", name), Ui.Field("Phone", phone)), Two(Ui.Field("Prices", prices), Ui.Field("Loyalty card", card)), Two(Ui.Field("Code", code), Ui.Field("Tax number", tax)), Two(Ui.Field("Email", mail), Ui.Field("Discount %", discount)),
            Ui.Field("Address", address), Two(isCustomer, isSupplier).Margin(0, 8, 0, 0), Two(free, on));
        body.Width = 560;
        return await Ui.Main.Ask(c.Id == 0 ? c.IsSupplier && !c.IsCustomer ? "New supplier" : "New customer" : "Edit customer", body, () =>
        {
            var next = new Customer
            {
                PriceListId = prices.SelectedItem is PriceList { Id: > 0 } own ? own.Id : null, Card = card.Text.Trim(),
                Id = c.Id, Name = name.Text, Phone = phone.Text, Code = code.Text, TaxNumber = tax.Text, Email = mail.Text, Address = address.Text, DiscountPercent = Amount(discount, "discount"),
                IsCustomer = isCustomer.IsChecked == true, IsSupplier = isSupplier.IsChecked == true, TaxExempt = free.IsChecked == true, Enabled = on.IsChecked == true,
            };
            if (next is { IsCustomer: false, IsSupplier: false }) throw new ShopException("Choose customer, supplier or both.");
            c.Id = S.SaveCustomer(next);
            (c.PriceListId, c.Card) = (next.PriceListId, next.Card);
            (c.Name, c.Phone, c.Code, c.TaxNumber, c.Email, c.Address, c.DiscountPercent, c.IsCustomer, c.IsSupplier, c.TaxExempt, c.Enabled) =
                (next.Name, next.Phone, next.Code, next.TaxNumber, next.Email, next.Address, next.DiscountPercent, next.IsCustomer, next.IsSupplier, next.TaxExempt, next.Enabled);
        }, "Save", focus: name);
    }

    // ------------------------------------------------------------ small lists

    public static async Task<bool> User(User u)
    {
        var name = Ui.Box(u.Name, "Name", 420);
        var level = new ComboBox { ItemsSource = new[] { "Cashier: sells only", "Manager: everything" }, SelectedIndex = (int)u.Level, Width = 420, HorizontalAlignment = HorizontalAlignment.Left };
        var pin = new PasswordBox { Width = 420, Height = 38, HorizontalAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Center, Padding = new(8, 0, 8, 0), FontSize = 16 };
        pin.Res(Control.BackgroundProperty, "BgDark").Res(Control.ForegroundProperty, "Fg").Res(Control.BorderBrushProperty, "Line");
        var clear = Ui.Switch("Remove the PIN", false);
        var on = Ui.Switch("Active (can sign in)", u.Enabled);
        var body = Ui.Col(Ui.Field("Name", name), Ui.Field("Access", level), Ui.Field(u.HasPin ? "New PIN (leave empty to keep the old one)" : "PIN, at least 4 digits (empty = no PIN)", pin));
        if (u.HasPin) body.Children.Add(clear);
        body.Children.Add(on);
        return await Ui.Main.Ask(u.Id == 0 ? "New user" : "Edit user", body, () =>
        {
            var next = new User { Id = u.Id, Name = name.Text, Level = (AccessLevel)level.SelectedIndex, HasPin = u.HasPin, Enabled = on.IsChecked == true };
            u.Id = S.SaveUser(next, clear.IsChecked == true ? "" : pin.Password == "" ? null : pin.Password);
        }, "Save", focus: name);
    }

    public static async Task<bool> Register(Register r)
    {
        var name = Ui.Box(r.Name, "For example Front counter", 420);
        var on = Ui.Switch("Active", r.Enabled);
        var body = Ui.Col(Ui.Field("Name", name), Ui.T(r.Id == 0 ? "The register gets the next number. Two tills never give the same receipt number." : $"Register number {r.Id}. It can be part of the receipt number: Settings, Receipt & printer.", 13, false, "FgDim", true).Margin(0, 8, 0, 6), on);
        body.MaxWidth = 420;
        return await Ui.Main.Ask(r.Id == 0 ? "New register" : "Edit register", body, () =>
        {
            var next = new Register { Id = r.Id, Name = name.Text, Enabled = on.IsChecked == true };
            S.SaveRegister(next);
            r.Id = next.Id;
        }, "Save", focus: name);
    }

    public static async Task<bool> PaymentType(PaymentType p)
    {
        var name = Ui.Box(p.Name, "Name", 420);
        var on = Ui.Switch("Active", p.Enabled);
        var quick = Ui.Switch("Quick payment (F12 pays with it)", p.Quick);
        var cust = Ui.Switch("Customer required", p.CustomerRequired);
        var change = Ui.Switch("Change allowed (cash)", p.ChangeAllowed);
        var paid = Ui.Switch("Mark the sale as paid (off = sale on credit)", p.MarkAsPaid);
        // A sale on credit always needs a customer, so that switch is not free then.
        void Credit() { cust.IsEnabled = paid.IsChecked == true; if (!cust.IsEnabled) cust.IsChecked = true; }
        paid.Click += (_, _) => Credit();
        Credit();
        return await Ui.Main.Ask(p.Id == 0 ? "New payment type" : "Edit payment type", Ui.Col(Ui.Field("Name", name), on, quick, cust, change, paid),
            () => S.SavePaymentType(new()
            {
                Id = p.Id, Code = p.Code, Position = p.Position, Name = name.Text, Enabled = on.IsChecked == true, Quick = quick.IsChecked == true,
                CustomerRequired = cust.IsChecked == true, ChangeAllowed = change.IsChecked == true, MarkAsPaid = paid.IsChecked == true,
            }), "Save", focus: name);
    }

    public static async Task<bool> Tax(Tax t)
    {
        var name = Ui.Box(t.Name, "For example GST", 420);
        var code = Ui.Box(t.Code, "", 200);
        var rate = Ui.Box(t.Id == 0 ? "" : Rs(t.Rate), "For example 18", 200);
        var on = Ui.Switch("Active", t.Enabled);
        return await Ui.Main.Ask(t.Id == 0 ? "New tax rate" : "Edit tax rate", Ui.Col(Ui.Field("Name", name), Ui.Field("Code", code), Ui.Field("Rate %", rate), on),
            () => S.SaveTax(new() { Id = t.Id, Name = name.Text, Code = code.Text, Rate = Amount(rate, "rate"), Enabled = on.IsChecked == true }), "Save", focus: name);
    }

    public static async Task<bool> Unit(Unit u)
    {
        var name = Ui.Box(u.Name, "For example Packet", 420);
        var part = Ui.Switch("Can be sold in parts, like 1.5 kg", u.AllowFraction);
        var on = Ui.Switch("Active", u.Enabled);
        return await Ui.Main.Ask(u.Id == 0 ? "New unit" : "Edit unit", Ui.Col(Ui.Field("Name", name), part, on),
            () => S.SaveUnit(new() { Id = u.Id, Name = name.Text, AllowFraction = part.IsChecked == true, Enabled = on.IsChecked == true }), "Save", focus: name);
    }

    public static async Task<bool> VoidReason(VoidReason v)
    {
        var name = Ui.Box(v.Name, "Reason", 420);
        return await Ui.Main.Ask(v.Id == 0 ? "New void reason" : "Edit void reason", Ui.Field("Reason", name), () => S.SaveVoidReason(new() { Id = v.Id, Name = name.Text }), "Save", focus: name);
    }
}
