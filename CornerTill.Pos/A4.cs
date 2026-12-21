using System.IO;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using CornerTill.Core;
using Microsoft.Win32;

namespace CornerTill.Pos;

/// <summary>One line on an A4 paper.</summary>
record A4Line(string Code, string Name, string Qty, string Price, string Discount, string Total);

/// <summary>What an A4 invoice or quotation shows. The same paper serves both.</summary>
class A4Doc
{
    public string Title { get; init; } = "";
    public string Number { get; init; } = "";
    /// <summary>Under the title on the right: invoice number, date, valid until…</summary>
    public List<(string Label, string Value)> Facts { get; } = [];
    public string CustomerName { get; init; } = "";
    public Customer? Customer { get; init; }
    public List<A4Line> Lines { get; } = [];
    public List<(string Label, string Value, bool Bold)> Sums { get; } = [];
    public string Note { get; init; } = "";
    public string Footer { get; init; } = "";
    /// <summary>A word stamped beside the title: PAID, CANCELLED…</summary>
    public string Stamp { get; init; } = "";
}

/// <summary>Invoices and quotations on A4: printed, kept as PDF, or sent on WhatsApp.</summary>
static class A4
{
    static Shop S => Ui.Shop;
    const double W = 794, H = 1123, Pad = 48, RowH = 24;
    static readonly Brush Ink = Brushes.Black, Soft = new SolidColorBrush(Color.FromRgb(0x5A, 0x5A, 0x5A)), Band = new SolidColorBrush(Color.FromRgb(0xEE, 0xEE, 0xEE));
    // Code, product, quantity, price, discount, total.
    static readonly double[] Cols = [70, 0, 100, 95, 85, 105];

    static TextBlock T(string text, double size = 11, bool bold = false, Brush? fg = null, TextAlignment a = TextAlignment.Left) => new()
    {
        Text = text, FontSize = size, FontWeight = bold ? FontWeights.Bold : FontWeights.Normal, Foreground = fg ?? Ink, TextAlignment = a,
        FontFamily = new("Segoe UI"), TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap,
    };

    static TextBlock Wrap(string text, double size = 11, Brush? fg = null) { var t = T(text, size, false, fg); t.TextWrapping = TextWrapping.Wrap; return t; }

    // ---------------------------------------------------------------- what is on it

    public static A4Doc Invoice(SaleDocument d)
    {
        var lines = S.Lines(d.Id);
        var customer = d.CustomerId is { } id ? S.CustomerById(id) : null;
        var doc = new A4Doc
        {
            Title = d.IsRefund ? "CREDIT NOTE" : "INVOICE", Number = d.Number, CustomerName = d.CustomerName, Customer = customer,
            Stamp = d.IsRefund ? "" : d.IsPaid ? "PAID" : "NOT PAID",
            Note = d.IsRefund ? (d.RefundOf == "" ? "" : $"Goods returned from bill {d.RefundOf}. ") + (d.Note == "" ? "" : "Reason: " + d.Note) : "",
            Footer = S.Setting("receipt.footer"),
        };
        doc.Facts.Add((d.IsRefund ? "Credit note no." : "Invoice no.", d.Number));
        doc.Facts.Add(("Date", d.CreatedAt.ToString("dd-MM-yyyy HH:mm")));
        doc.Facts.Add(("Order", d.OrderNumber));
        doc.Facts.Add(("Cashier", d.UserName));
        foreach (var l in lines)
            doc.Lines.Add(new(l.Code, l.NameAndPack + (l.Comment == "" ? "" : $" ({l.Comment})"), $"{Ui.Q(l.Qty)} {l.Unit}", Ui.M(l.Price), l.Discount > 0 ? "-" + Ui.M(l.Discount) : "", Ui.M(l.Total)));
        var rs = S.Setting("shop.currency");
        doc.Sums.Add(("Total of items", Ui.M(d.BeforeDiscount), false));
        if (d.Discount > 0) doc.Sums.Add(("Discount", "-" + Ui.M(d.Discount), false));
        if (d.Tax != 0)
        {
            doc.Sums.Add(("Total before tax", Ui.M(d.Subtotal), false));
            foreach (var g in lines.Where(l => l.Tax != 0).GroupBy(l => l.TaxRate).OrderBy(g => g.Key)) doc.Sums.Add((S.TaxName(g.Key), Ui.M(g.Sum(l => l.Tax)), false));
        }
        doc.Sums.Add(((d.IsRefund ? "Refund " : "Total ") + rs, Ui.M(d.Total), true));
        foreach (var t in S.Tenders(d.Id)) doc.Sums.Add((d.IsRefund ? "Given back, " + t.Name : "Paid, " + t.Name, Ui.M(t.Amount), false));
        if (!d.IsRefund && !d.IsPaid) doc.Sums.Add(("Still to pay " + rs, Ui.M(d.Owed), true));
        return doc;
    }

    public static A4Doc Quotation(Quote q)
    {
        var state = q.StateOn(S.Now);
        var doc = new A4Doc
        {
            Title = "QUOTATION", Number = q.Number, CustomerName = q.CustomerName, Customer = q.CustomerId is { } id ? S.CustomerById(id) : null,
            Stamp = state switch { QuoteState.Cancelled => "CANCELLED", QuoteState.Sold => "SOLD", QuoteState.Expired => "EXPIRED", _ => "" },
            Note = q.Note,
            Footer = "This is a quotation, not a bill. " + (q.ValidUntil is { } until ? $"These prices hold until {until:dd-MM-yyyy}." : "Prices may change; ask before buying."),
        };
        doc.Facts.Add(("Quotation no.", q.Number));
        doc.Facts.Add(("Date", q.CreatedAt.ToString("dd-MM-yyyy")));
        if (q.ValidUntil is { } v) doc.Facts.Add(("Valid until", v.ToString("dd-MM-yyyy")));
        doc.Facts.Add(("Prepared by", q.UserName));
        var t = q.Totals;
        foreach (var l in t.Lines)
            doc.Lines.Add(new(l.Item.Code, l.Item.NameAndPack + (l.Item.Comment == "" ? "" : $" ({l.Item.Comment})"), $"{Ui.Q(l.Item.Qty)} {l.Item.Unit}", Ui.M(l.Item.Price),
                l.Discount > 0 ? "-" + Ui.M(l.Discount) : "", Ui.M(l.Total)));
        doc.Sums.Add(("Total of items", Ui.M(t.BeforeDiscount), false));
        if (t.Discount > 0) doc.Sums.Add(("Discount", "-" + Ui.M(t.Discount), false));
        if (t.Tax != 0)
        {
            doc.Sums.Add(("Total before tax", Ui.M(t.Subtotal), false));
            foreach (var g in t.Lines.Where(l => l.Tax != 0).GroupBy(l => l.Item.TaxRate).OrderBy(g => g.Key)) doc.Sums.Add((S.TaxName(g.Key), Ui.M(g.Sum(l => l.Tax)), false));
        }
        doc.Sums.Add(("Total " + S.Setting("shop.currency"), Ui.M(t.Total), true));
        return doc;
    }

    // ---------------------------------------------------------------- the pages

    /// <summary>The pages, each 794 × 1123 (A4 at 96 dots per inch). The totals come after the last line.</summary>
    public static List<FrameworkElement> Pages(A4Doc d)
    {
        var totalsH = 40 + d.Sums.Count * 22 + (d.Note == "" ? 0 : 50) + (d.Footer == "" ? 0 : 40) + 30;
        var firstCap = (int)((H - 2 * Pad - 270 - 40) / RowH);
        var nextCap = (int)((H - 2 * Pad - 80 - 40) / RowH);
        var chunks = new List<List<A4Line>>();
        var left = d.Lines.ToList();
        do
        {
            var cap = chunks.Count == 0 ? firstCap : nextCap;
            var withTotals = cap - (int)Math.Ceiling(totalsH / RowH);
            if (left.Count <= withTotals) { chunks.Add(left); left = []; break; }
            var take = Math.Min(cap, left.Count);
            // Keep at least one line beside the totals.
            if (take == left.Count) take = Math.Max(1, take - 1);
            chunks.Add(left.Take(take).ToList());
            left = left.Skip(take).ToList();
        } while (left.Count > 0);
        var pages = new List<FrameworkElement>();
        for (var i = 0; i < chunks.Count; i++) pages.Add(Page(d, chunks[i], i, chunks.Count));
        return pages;
    }

    static FrameworkElement Page(A4Doc d, List<A4Line> lines, int index, int count)
    {
        var p = new StackPanel { Width = W - 2 * Pad };
        if (index == 0) p.Children.Add(Head(d)); else p.Children.Add(Ui.Grid("", "*,auto", T($"{S.Setting("shop.name")} · {d.Title.ToLowerInvariant()} {d.Number}", 12, true), T("continued", 11, false, Soft).At(0, 1)).Margin(0, 0, 0, 14));
        p.Children.Add(Row(["Code", "Product", "Quantity", "Price", "Discount", "Total"], true));
        var n = 0;
        foreach (var l in lines) p.Children.Add(Row([l.Code, l.Name, l.Qty, l.Price, l.Discount, l.Total], false, n++ % 2 == 1));
        if (index == count - 1) p.Children.Add(Sums(d));
        var foot = T(count > 1 ? $"Page {index + 1} of {count}" : "", 10, false, Soft, TextAlignment.Right);
        var page = new Grid { Width = W, Height = H, Background = Brushes.White };
        page.Children.Add(new Border { Padding = new(Pad), Child = p });
        foot.VerticalAlignment = VerticalAlignment.Bottom; foot.Margin = new(Pad, 0, Pad, 24);
        page.Children.Add(foot);
        return page;
    }

    static FrameworkElement Head(A4Doc d)
    {
        var shop = new StackPanel();
        if (Receipt.Logo() is { } logo)
        {
            var img = new Image { Source = logo, MaxHeight = 70, MaxWidth = 200, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, Margin = new(0, 0, 0, 8) };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            shop.Children.Add(img);
        }
        shop.Children.Add(T(S.Setting("shop.name"), 18, true));
        foreach (var k in new[] { "shop.branch", "shop.address", "shop.phone" })
            if (S.Setting(k) != "") shop.Children.Add(T(S.Setting(k), 11, false, Soft));
        if (S.Setting("shop.tax") != "") shop.Children.Add(T("Tax no. " + S.Setting("shop.tax"), 11, false, Soft));

        var right = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right };
        var title = T(d.Title, 24, true, null, TextAlignment.Right);
        right.Children.Add(title);
        if (d.Stamp != "")
            right.Children.Add(new Border
            {
                BorderBrush = Ink, BorderThickness = new(1.5), Padding = new(8, 1, 8, 1), Margin = new(0, 2, 0, 6), HorizontalAlignment = HorizontalAlignment.Right,
                Child = T(d.Stamp, 11, true),
            });
        var facts = new Grid { Margin = new(0, 4, 0, 0) };
        facts.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        facts.ColumnDefinitions.Add(new() { Width = new(130) });
        foreach (var (label, value) in d.Facts)
        {
            facts.RowDefinitions.Add(new() { Height = GridLength.Auto });
            var r = facts.RowDefinitions.Count - 1;
            facts.Children.Add(T(label, 11, false, Soft).Margin(0, 0, 12, 1).At(r));
            facts.Children.Add(T(value, 11, true, null, TextAlignment.Right).At(r, 1));
        }
        right.Children.Add(facts);

        var to = new StackPanel { Margin = new(0, 22, 0, 18) };
        to.Children.Add(T(d.Title == "QUOTATION" ? "FOR" : "BILL TO", 10, true, Soft));
        var c = d.Customer;
        to.Children.Add(T(d.CustomerName == "" ? "Walk-in customer" : d.CustomerName, 14, true).Margin(0, 2, 0, 0));
        if (c != null)
        {
            foreach (var s in new[] { c.Address, c.Phone, c.Email }) if (s != "") to.Children.Add(T(s, 11, false, Soft));
            if (c.TaxNumber != "") to.Children.Add(T("Tax no. " + c.TaxNumber, 11, false, Soft));
        }
        var top = Ui.Grid("", "*,auto", shop, right.At(0, 1));
        return Ui.Col(top, new Border { Height = 2, Background = Ink, Margin = new(0, 14, 0, 0) }, to);
    }

    static FrameworkElement Row(string[] cells, bool head, bool band = false)
    {
        var g = new Grid { Height = RowH, Background = head ? Band : band ? new SolidColorBrush(Color.FromRgb(0xF7, 0xF7, 0xF7)) : Brushes.Transparent };
        for (var i = 0; i < Cols.Length; i++)
        {
            g.ColumnDefinitions.Add(new() { Width = Cols[i] == 0 ? new(1, GridUnitType.Star) : new(Cols[i]) });
            var t = T(cells[i], 11, head, null, i >= 2 ? TextAlignment.Right : TextAlignment.Left);
            t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new(6, 0, 6, 0);
            g.Children.Add(t.At(0, i));
        }
        return head ? new Border { Child = g, BorderBrush = Ink, BorderThickness = new(0, 0, 0, 1) } : g;
    }

    static FrameworkElement Sums(A4Doc d)
    {
        var box = new StackPanel { Width = 300, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 14, 0, 0) };
        foreach (var (label, value, bold) in d.Sums)
        {
            var r = Ui.Grid("", "*,auto", T(label, bold ? 13 : 11, bold), T(value, bold ? 13 : 11, bold, null, TextAlignment.Right).At(0, 1)).Margin(0, 3, 0, 3);
            box.Children.Add(bold ? new Border { Child = r, BorderBrush = Ink, BorderThickness = new(0, 1, 0, 0), Padding = new(0, 3, 0, 0), Margin = new(0, 3, 0, 0) } : r);
        }
        var all = Ui.Col(new Border { Height = 1, Background = Ink }, box);
        if (d.Note != "") all.Children.Add(Ui.Col(T("Note", 10, true, Soft), Wrap(d.Note, 11)).Margin(0, 18, 0, 0));
        if (d.Footer != "") all.Children.Add(Wrap(d.Footer, 11, Soft).Margin(0, 18, 0, 0));
        return all;
    }

    // ---------------------------------------------------------------- what can be done with it

    public static void Print(A4Doc d)
    {
        try
        {
            var dialog = new PrintDialog();
            dialog.PrintTicket.PageOrientation = PageOrientation.Portrait;
            dialog.PrintTicket.PageMediaSize = new(PageMediaSizeName.ISOA4);
            if (dialog.ShowDialog() != true) return;
            var doc = new FixedDocument();
            doc.DocumentPaginator.PageSize = new(W, H);
            foreach (var page in Pages(d))
            {
                var fixedPage = new FixedPage { Width = W, Height = H };
                fixedPage.Children.Add(page);
                doc.Pages.Add(new PageContent { Child = fixedPage });
            }
            dialog.PrintDocument(doc.DocumentPaginator, $"{d.Title} {d.Number}");
            Ui.Main.Toast("Sent to the printer");
        }
        catch (PrintSystemException x) { throw new ShopException("The printer did not answer: " + x.Message); }
    }

    static string Name(A4Doc d) => Share.FileName($"{(d.Title == "QUOTATION" ? "Quotation" : d.Title == "INVOICE" ? "Invoice" : "Credit note")} {d.Number}", ".pdf");

    public static void SavePdf(A4Doc d)
    {
        var f = new SaveFileDialog { FileName = Name(d), Filter = "PDF file (*.pdf)|*.pdf" };
        if (f.ShowDialog() != true) return;
        Pdf.Save(f.FileName, Pages(d));
        Ui.Main.Toast("Saved: " + f.FileName);
    }

    /// <summary>For WhatsApp: kept in Documents\CornerTill receipts.</summary>
    public static string KeepPdf(A4Doc d)
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "CornerTill receipts");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, Name(d));
        Pdf.Save(file, Pages(d));
        return file;
    }

    /// <summary>The paper on the screen, smaller, with Print, PDF and WhatsApp beside it.</summary>
    public static async Task Show(A4Doc d, string? phone = null)
    {
        var pages = Ui.Col([.. Pages(d).Select(p => (UIElement)new Border { Child = p, BorderBrush = Brushes.Gray, BorderThickness = new(1), Margin = new(0, 0, 0, 12) })]);
        var view = new ScrollViewer
        {
            Content = new Viewbox { Child = pages, Width = W * 0.62, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Top },
            Height = 560, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false,
        };
        var side = new StackPanel { Width = 220, Margin = new(20, 0, 0, 0) };
        void Add(string glyph, string text, Action go)
        {
            var b = Ui.B(Ui.Label(glyph, text, 15), go);
            b.Height = 46; b.Margin = new(0, 0, 0, 8); b.HorizontalContentAlignment = HorizontalAlignment.Left; b.Padding = new(16, 0, 16, 0);
            side.Children.Add(b);
        }
        Add(Glyph.Save, "Save as PDF", () => SavePdf(d));
        Add(Glyph.Chat, "Send on WhatsApp", () => Ui.Go(() => WhatsApp(d, phone ?? d.Customer?.Phone ?? "")));
        side.Children.Add(Ui.T("A4 paper, for an office printer. The receipt printer still prints the small receipt.", 12, false, "FgDim", true).Margin(0, 8, 0, 0));
        await Ui.Main.Ask($"{(d.Title == "QUOTATION" ? "Quotation" : d.Title == "INVOICE" ? "Invoice" : "Credit note")} {d.Number}", Ui.Grid("", "auto,auto", view, side.At(0, 1)), () => Print(d), "Print on A4", cancelText: "Close");
    }

    static async Task WhatsApp(A4Doc d, string known)
    {
        if (await Ui.Number("Send on WhatsApp", known, d.CustomerName == "" ? "The customer's mobile number, for example 03001234567" : $"Mobile number of {d.CustomerName}") is not { } typed) return;
        var to = Phone.International(typed);
        if (to == "") throw new ShopException("Enter a full mobile number, for example 03001234567.");
        var file = KeepPdf(d);
        var total = d.Sums.LastOrDefault(s => s.Bold).Value;
        var text = $"{S.Setting("shop.name")}\n{(d.Title == "QUOTATION" ? "Quotation" : "Invoice")}: {d.Number}\nTotal: {S.Setting("shop.currency")} {total}";
        await Share.OpenChat(to, text, file);
    }
}
