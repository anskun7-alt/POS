using System.IO;
using System.Printing;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CornerTill.Core;
using Microsoft.Win32;

namespace CornerTill.Pos;

/// <summary>The paper slip: black on white, as wide as the roll.</summary>
static class Receipt
{
    static Shop S => Ui.Shop;

    static TextBlock T(string text, double size = 12, bool bold = false, TextAlignment a = TextAlignment.Left) => new()
    {
        Text = text, FontSize = size, FontWeight = bold ? FontWeights.Bold : FontWeights.Normal, Foreground = Brushes.Black,
        TextWrapping = TextWrapping.Wrap, TextAlignment = a, FontFamily = new("Segoe UI"),
    };

    static Grid R(string a, string b, double size = 12, bool bold = false)
    {
        var right = T(b, size, bold, TextAlignment.Right);
        right.MaxWidth = S.Setting("receipt.width") == "58" ? 135 : 205; // a long name goes onto a second line
        return Ui.Grid("", "*,auto", T(a, size, bold), right.Margin(8, 0, 0, 0).At(0, 1));
    }

    static Border Rule() => new() { Height = 1, Background = Brushes.Black, Margin = new(0, 5, 0, 5) };

    /// <summary>The shop's own picture, chosen in My company. None until then, so a receipt never carries anybody else's sign.</summary>
    public static ImageSource? Logo()
    {
        var kept = S.Setting("shop.logo");
        if (kept is "" or "none") return null;
        try
        {
            return BitmapFrame.Create(new MemoryStream(Convert.FromBase64String(kept)), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        }
        catch (Exception x) when (x is NotSupportedException or FormatException or IOException) { return null; }
    }

    /// <summary>The same logo in pure black on white, for the receipt printer.</summary>
    static ImageSource? BlackLogo()
    {
        if (Logo() is not BitmapSource colour) return null;
        var pic = new FormatConvertedBitmap(colour, PixelFormats.Bgra32, null, 0);
        var dots = new byte[pic.PixelWidth * pic.PixelHeight * 4];
        pic.CopyPixels(dots, pic.PixelWidth * 4, 0);
        return BitmapSource.Create(pic.PixelWidth, pic.PixelHeight, 96, 96, PixelFormats.Gray8, null, BlackPicture.From(dots), pic.PixelWidth);
    }

    /// <param name="roll">True when it goes to the receipt printer.</param>
    static StackPanel Start(string? title, bool roll)
    {
        var p = new StackPanel { Width = S.Setting("receipt.width") == "58" ? 200 : 284, Background = Brushes.White };
        if ((roll && S.Flag("receipt.blackLogo") ? BlackLogo() : Logo()) is { } logo)
        {
            var shown = new Image { Source = logo, MaxHeight = 64, MaxWidth = 190, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 0, 0, 6) };
            RenderOptions.SetBitmapScalingMode(shown, BitmapScalingMode.HighQuality);
            p.Children.Add(shown);
        }
        p.Children.Add(T(S.Setting("shop.name"), 18, true, TextAlignment.Center));
        if (S.Setting("shop.branch") != "") p.Children.Add(T(S.Setting("shop.branch"), 13, true, TextAlignment.Center));
        foreach (var k in new[] { "shop.address", "shop.phone" })
            if (S.Setting(k) != "") p.Children.Add(T(S.Setting(k), 12, false, TextAlignment.Center));
        if (S.Setting("shop.tax") != "") p.Children.Add(T("Tax no. " + S.Setting("shop.tax"), 12, false, TextAlignment.Center));
        if (title != null) p.Children.Add(T(title, 15, true, TextAlignment.Center).Margin(0, 6, 0, 0));
        p.Children.Add(Rule());
        return p;
    }

    static Border End(StackPanel p) => new() { Child = p, Background = Brushes.White, Padding = new(8, 10, 8, 14), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };

    public static FrameworkElement Sale(SaleDocument d, bool roll = false, ReceiptCopy copy = ReceiptCopy.None)
    {
        var p = Start(d.IsRefund ? "REFUND RECEIPT" : "SALES RECEIPT", roll);
        if (copy != ReceiptCopy.None) p.Children.Insert(p.Children.Count - 1, T(copy == ReceiptCopy.Shop ? "SHOP COPY" : "CUSTOMER COPY", 12, true, TextAlignment.Center));
        var lines = S.Lines(d.Id);
        // What the customer signs for must be the money that really changed hands.
        string Returned()
        {
            var off = S.Tenders(d.Id).Where(x => x.Name == "Off the balance").Sum(x => x.Amount);
            var rs = S.Setting("shop.currency");
            return "I returned the products above." + (d.Total > off ? $" I received {rs} {Ui.M(d.Total - off)}." : "") + (off > 0 ? $" {rs} {Ui.M(off)} was taken off what I owe." : "");
        }
        void Add(UIElement e) => p.Children.Add(e);
        Add(R("Receipt", d.Number, 12, true));
        Add(R(d.CreatedAt.ToString("dd-MM-yyyy HH:mm"), $"Order {d.OrderNumber}"));
        if (S.Service.ShowChoice) Add(R("Type", ServiceRule.Label(d.Service)));
        if (S.ManyRegisters) Add(R("Register", d.RegisterName));
        Add(R("Cashier", d.UserName));
        if (d.CustomerName != "") Add(R("Customer", d.CustomerName));
        if (d.CustomerId is { } id && S.Customers().FirstOrDefault(c => c.Id == id)?.Phone is { Length: > 0 } phone) Add(R("Phone", phone));
        if (d.RefundOf != "" && S.FindSale(d.RefundOf) is { } bill)
        {
            Add(Rule());
            Add(R("Return from bill", bill.Number, 12, true));
            Add(R("Bought on", bill.CreatedAt.ToString("dd-MM-yyyy HH:mm")));
            Add(R("Bill total", Ui.M(bill.Total)));
            Add(R("Paid then", Ui.M(S.PlanRefund(bill.Id).PaidIn)));
        }
        Add(Rule());
        foreach (var l in lines)
        {
            Add(T(l.Name, 12.5, true));
            Add(R($"{Ui.Q(l.Qty)} {l.Unit} x {Ui.M(l.Price)}", Ui.M(l.Gross)));
            if (l.Discount > 0) Add(R("  " + (l.Offer == "" ? "Discount" : l.Offer), "-" + Ui.M(l.Discount), 11.5));
            if (l.Comment != "") Add(T("  " + l.Comment, 11));
        }
        Add(Rule());
        Add(R($"Items ({lines.Count})", Ui.M(d.BeforeDiscount)));
        Add(R("Discount", (d.Discount > 0 ? "-" : "") + Ui.M(d.Discount)));
        if (d.Tax > 0)
        {
            Add(R("Total before tax", Ui.M(d.Subtotal)));
            foreach (var t in lines.Where(l => l.Tax != 0).GroupBy(l => l.TaxRate).OrderBy(g => g.Key)) Add(R(S.TaxName(t.Key), Ui.M(t.Sum(l => l.Tax))));
        }
        else Add(R("Tax", Ui.M(0)));
        Add(R((d.IsRefund ? "REFUND " : "TOTAL ") + S.Setting("shop.currency"), Ui.M(d.Total), 17, true).Margin(0, 2, 0, 2));
        var paid = S.Tenders(d.Id);
        foreach (var t in paid) Add(R(d.IsRefund ? (t.Name == "Off the balance" ? "Taken off what was owed" : $"Given back, {t.Name}") : t.Name, Ui.M(paid.Count == 1 && !d.IsRefund ? d.Tendered : t.Amount)));
        if (!d.IsRefund && paid.Count > 1 && d.Change > 0) Add(R("Received", Ui.M(d.Tendered)));
        if (d.Change > 0) Add(R("Change", Ui.M(d.Change), 13, true));
        if (!d.IsRefund && !d.IsPaid) Add(R("Still to pay", Ui.M(d.Owed), 13, true));
        if (d.IsRefund && d.Note != "") Add(R("Reason", d.Note));
        if (S.PointsOf(d) is { } points)
        {
            Add(Rule());
            if (points.Earned > 0) Add(R(d.IsRefund ? "Points given back" : "Points earned", points.Earned.ToString()));
            if (points.Used > 0) Add(R(d.IsRefund ? "Points taken off" : "Points used", points.Used.ToString()));
            Add(R("Points left", points.Left.ToString(), 12, true));
        }
        if (copy == ReceiptCopy.Shop)
        {
            if (Shop.NeedsSignature(d))
            {
                Add(T(d.IsRefund ? Returned() : $"I received the products above and still owe {S.Setting("shop.currency")} {Ui.M(d.Owed)}.", 11.5).Margin(0, 10, 0, 0));
                foreach (var who in new[] { "Customer's signature", "Cashier's signature" })
                {
                    Add(new Border { Height = 1, Background = Brushes.Black, Margin = new(0, 34, 0, 2) });
                    Add(T(who, 11));
                }
            }
        }
        else if (S.Setting("receipt.footer") != "") Add(T(S.Setting("receipt.footer"), 12, false, TextAlignment.Center).Margin(0, 10, 0, 0));
        if (!d.IsRefund && S.Flag("receipt.barcode") && S.ReceiptCode(d) is { Length: > 0 } code)
            Add(Lists.Barcode(code, S.Setting("receipt.width") == "58" ? 1.6 : 2, 34).Margin(0, 10, 0, 0)); // scanned when something comes back
        return End(p);
    }

    /// <summary>What the kitchen has to make: big letters, no prices.</summary>
    public static FrameworkElement Kitchen(string number, Order o, List<OrderItem> items)
    {
        var p = new StackPanel { Width = S.Setting("receipt.width") == "58" ? 200 : 284, Background = Brushes.White };
        p.Children.Add(T("KITCHEN", 13, true, TextAlignment.Center));
        p.Children.Add(T(number, 26, true, TextAlignment.Center));
        if (S.Service.ShowChoice) p.Children.Add(T(ServiceRule.Label(o.Service), 16, true, TextAlignment.Center));
        p.Children.Add(R(S.Now.ToString("dd-MM-yyyy HH:mm"), S.CurrentUser.Name));
        p.Children.Add(Rule());
        var deals = S.Products(true).Where(x => x.IsDeal).ToDictionary(x => x.Id, Counter.Contents);
        foreach (var i in items)
        {
            p.Children.Add(T($"{Ui.Q(i.Qty)} x {i.NameAndPack}", 17, true).Margin(0, 3, 0, 0));
            if (deals.TryGetValue(i.ProductId, out var inside)) p.Children.Add(T("   " + inside, 13));
            if (i.Comment != "") p.Children.Add(T("   ** " + i.Comment, 14, true));
        }
        return End(p);
    }

    public static FrameworkElement Z(ZReport z, bool closed, bool roll = false)
    {
        var p = Start(closed ? $"Z REPORT {z.Number}" : "DAY SO FAR", roll);
        void Add(UIElement e) => p.Children.Add(e);
        Add(R("From", z.From.ToString("dd-MM-yyyy HH:mm")));
        Add(R(closed ? "Closed" : "Now", z.CreatedAt.ToString("dd-MM-yyyy HH:mm")));
        if (z.RegisterName != "") Add(R("Register", z.RegisterName));
        Add(R("User", z.UserName));
        Add(Rule());
        Add(R($"Sales ({z.Sales})", Ui.M(z.SalesTotal)));
        Add(R($"Refunds ({z.Refunds})", Ui.M(-z.RefundTotal)));
        Add(R("Discounts given", Ui.M(z.Discount)));
        Add(R("Tax", Ui.M(z.Tax)));
        Add(R("DAY TOTAL", Ui.M(z.Total), 16, true));
        Add(Rule());
        Add(T("Payment types", 12, true));
        foreach (var t in z.Tenders) Add(R(t.Name, Ui.M(t.Amount)));
        if (z.CreditCollected > 0) Add(R("Collected credit payments", Ui.M(z.CreditCollected)));
        Add(Rule());
        if (z.ShowsCash)
        {
            Add(R("Cash from sales", Ui.M(z.CashSales)));
            if (z.CashCollected > 0) Add(R("Credit paid in cash", Ui.M(z.CashCollected)));
            Add(R("Refunds given in cash", Ui.M(-z.CashRefunds)));
        }
        Add(R("Cash in", Ui.M(z.CashIn)));
        Add(R("Cash out", Ui.M(-z.CashOut)));
        Add(R("Cash in drawer", Ui.M(z.CashInDrawer), 14, true));
        if (z.Users.Count > 0)
        {
            Add(Rule());
            Add(T("Users", 12, true));
            foreach (var x in z.Users) Add(R($"{x.Name} ({x.Count})", Ui.M(x.Amount)));
        }
        return End(p);
    }

    /// <summary>
    /// Any list on the receipt roll: the name in bold with its last figure beside it, the rest in small print under it.
    /// A long list is cut into several papers, because a printer takes only so much at once.
    /// </summary>
    public static List<FrameworkElement> List(DataTable t, bool roll = false)
    {
        const int most = 80;
        var name = Math.Max(0, Array.FindIndex(t.Columns, c => c.Width == 0));
        var last = Array.FindLastIndex(t.Columns, c => c.Right);
        var made = new List<FrameworkElement>();
        var part = "";
        void Row(StackPanel p, string[] c)
        {
            if (t.Parts)
            {
                if (c[0] != part) { p.Children.Add(Rule()); p.Children.Add(T(part = c[0], 13, true)); }
                p.Children.Add(R(c[name], string.Join("   ", c.Where((v, i) => i > 0 && i != name && v != "")), 12));
                return;
            }
            p.Children.Add(R(c[name] == "" ? "-" : c[name], last < 0 || last == name ? "" : c[last], 12, true));
            var rest = string.Join("  ·  ", c.Select((v, i) => (v, i)).Where(x => x.i != name && x.i != last && x.v != "").Select(x => t.Columns[x.i].Right ? $"{t.Columns[x.i].Name} {x.v}" : x.v));
            if (rest != "") p.Children.Add(T(rest, 11));
            p.Children.Add(new Border { Height = 5 });
        }
        for (var at = 0; at < t.Rows.Count; at += most)
        {
            var p = at == 0 ? Start(t.Title, roll) : new StackPanel { Width = S.Setting("receipt.width") == "58" ? 200 : 284, Background = Brushes.White };
            if (at == 0)
            {
                if (t.Note != "") p.Children.Add(T(t.Note, 11));
                p.Children.Add(R("Printed", S.Now.ToString("dd-MM-yyyy HH:mm")));
                if (!t.Parts) p.Children.Add(Rule());
            }
            foreach (var r in t.Rows.Skip(at).Take(most)) Row(p, r.C);
            if (at + most >= t.Rows.Count && t.Total != null)
            {
                p.Children.Add(Rule());
                p.Children.Add(T("Total", 13, true));
                for (var i = 0; i < t.Columns.Length; i++)
                    if (t.Columns[i].Right && t.Total.ElementAtOrDefault(i) is { Length: > 0 } v) p.Children.Add(R(t.Columns[i].Name, v, 12, true));
            }
            made.Add(End(p));
        }
        return made;
    }
}

static class Printer
{
    static Shop S => Ui.Shop;

    static IEnumerable<PrintQueue> Queues() =>
        new LocalPrintServer().GetPrintQueues([EnumeratedPrintQueueTypes.Local, EnumeratedPrintQueueTypes.Connections]);

    public static List<string> Names()
    {
        try { return Queues().Select(q => q.FullName).Order().ToList(); }
        catch (PrintSystemException) { return []; }
    }

    /// <summary>The first time Windows asks which printer; after that it goes straight there.</summary>
    public static void Receipt(FrameworkElement paper)
    {
        try
        {
            var dialog = new PrintDialog();
            var name = S.Setting("receipt.printer");
            if (name != "")
                dialog.PrintQueue = Queues().FirstOrDefault(q => q.FullName == name)
                    ?? throw new ShopException($"The printer \"{name}\" was not found. Choose another one in Settings.");
            else
            {
                if (dialog.ShowDialog() != true) throw new ShopException("The receipt was not printed.");
                S.Set("receipt.printer", dialog.PrintQueue.FullName);
            }
            OnRoll(dialog, paper, "CornerTill receipt");
        }
        catch (PrintSystemException x) { throw new ShopException("The printer did not answer: " + x.Message); }
    }

    static void OnRoll(PrintDialog dialog, FrameworkElement paper, string title)
    {
        paper.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
        paper.Arrange(new(paper.DesiredSize));
        dialog.PrintTicket.PageMediaSize = new(S.Setting("receipt.width") == "58" ? 219 : 302, Math.Max(200, paper.DesiredSize.Height + 20));
        dialog.PrintVisual(paper, title);
    }

    /// <summary>Straight to one printer, without asking.</summary>
    public static void To(string printer, FrameworkElement paper, string title)
    {
        try
        {
            var queue = Queues().FirstOrDefault(q => q.FullName == printer) ?? throw new ShopException($"The printer \"{printer}\" was not found. Choose another one in Settings.");
            OnRoll(new() { PrintQueue = queue }, paper, title);
        }
        catch (PrintSystemException x) { throw new ShopException("The printer did not answer: " + x.Message); }
    }

    /// <summary>First on the screen, then on paper.</summary>
    public static void Print(DataTable t) => Ui.Go(() => Preview.Open(t));

    public static (double W, double H) A4(bool sideways) => sideways ? (1123, 794) : (794, 1123);

    /// <summary>Windows asks which printer, set to the way the pages were shown.</summary>
    public static void Send(DataTable t, bool sideways)
    {
        try
        {
            var dialog = new PrintDialog();
            dialog.PrintTicket.PageOrientation = sideways ? PageOrientation.Landscape : PageOrientation.Portrait;
            if (dialog.ShowDialog() != true) throw new ShopException("Nothing was printed.");
            dialog.PrintDocument(Pages(t, dialog.PrintableAreaWidth, dialog.PrintableAreaHeight), t.Title);
        }
        catch (PrintSystemException x) { throw new ShopException("The printer did not answer: " + x.Message); }
    }

    public static void Pdf(DataTable t) => Pdf(t, t.Sideways);

    public static void Pdf(DataTable t, bool sideways)
    {
        var d = new SaveFileDialog { FileName = Share.FileName($"{t.Title} {S.Now:dd-MM-yyyy}", ".pdf"), Filter = "PDF file (*.pdf)|*.pdf" };
        if (d.ShowDialog() != true) return;
        var (w, h) = A4(sideways);
        Pos.Pdf.Save(d.FileName, Pages(t, w, h));
        Ui.Main.Toast("Saved: " + d.FileName);
    }

    public static NumberedPages Pages(DataTable t, double width, double height)
    {
        var doc = new FlowDocument
        {
            PageWidth = width, PageHeight = height, PagePadding = new(45, 64, 45, 50), ColumnWidth = double.MaxValue,
            FontFamily = new("Segoe UI"), FontSize = 11, Foreground = Brushes.Black,
        };
        doc.Blocks.Add(new Paragraph(new Run(S.Setting("shop.name"))) { FontSize = 18, FontWeight = FontWeights.Bold, Margin = new(0) });
        doc.Blocks.Add(new Paragraph(new Run($"{t.Title}     {S.Now:dd-MM-yyyy HH:mm}")) { FontSize = 13, Margin = new(0, 2, 0, t.Note == "" ? 10 : 2) });
        if (t.Note != "") doc.Blocks.Add(new Paragraph(new Run(t.Note)) { FontSize = 11, Margin = new(0, 2, 0, 10) });
        var table = new Table { CellSpacing = 0 };
        // Exact widths: a printed table does not share its width out by itself.
        var each = (width - doc.PagePadding.Left - doc.PagePadding.Right) / t.Columns.Sum(c => c.Share);
        foreach (var c in t.Columns) table.Columns.Add(new() { Width = new(c.Share * each) });
        var group = new TableRowGroup();
        void Row(string[] cells, bool bold)
        {
            var r = new TableRow();
            for (var i = 0; i < t.Columns.Length; i++)
                r.Cells.Add(new(new Paragraph(new Run(cells.ElementAtOrDefault(i) ?? "")) { TextAlignment = t.Columns[i].Right ? TextAlignment.Right : TextAlignment.Left, Margin = new(0) })
                {
                    Padding = new(4, 3, 4, 3), BorderBrush = Brushes.Gray, BorderThickness = new(0, 0, 0, bold ? 1 : 0.4), FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
                });
            group.Rows.Add(r);
        }
        Row(t.Columns.Select(c => c.Name).ToArray(), true);
        foreach (var r in t.Rows) Row(r.C, false);
        if (t.Total != null) Row(t.Total, true);
        table.RowGroups.Add(group);
        doc.Blocks.Add(table);
        return new(doc, t);
    }

    /// <summary>A .csv file, which Excel opens.</summary>
    public static void Excel(DataTable t)
    {
        var name = $"{t.Title} {S.Now:dd-MM-yyyy}.csv";
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '-');
        var d = new SaveFileDialog { FileName = name, Filter = "Excel file (*.csv)|*.csv" };
        if (d.ShowDialog() != true) return;
        try { File.WriteAllText(d.FileName, Csv(t), new UTF8Encoding(true)); }
        catch (IOException) { throw new ShopException("The file could not be saved. Is it open in Excel?"); }
        Ui.Main.Toast("Saved: " + d.FileName);
    }

    static string Csv(DataTable t)
    {
        // A cell that starts like a formula is made plain text, so Excel never runs it.
        static string C(string s, bool number)
        {
            if (number) return s.Replace(",", "");
            if (s.Length > 0 && "=+-@\t\r".Contains(s[0])) s = "'" + s;
            return s.IndexOfAny([',', '"', '\n']) >= 0 ? $"\"{s.Replace("\"", "\"\"")}\"" : s;
        }
        var b = new StringBuilder().AppendLine(string.Join(",", t.Columns.Select(c => C(c.Name, false))));
        foreach (var r in t.Rows.Select(r => r.C).Concat(t.Total == null ? [] : [t.Total])) b.AppendLine(string.Join(",", r.Select((v, i) => C(v, t.Columns[i].Right))));
        return b.ToString();
    }
}
