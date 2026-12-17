using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using CornerTill.Core;

namespace CornerTill.Pos;

/// <summary>Shows a list as the paper it will be, before anything is printed. Every list in the app prints through here.</summary>
static class Preview
{
    const int Most = 30; // pages drawn on the screen; all of them are printed
    static readonly string[] Papers = ["Page, upright", "Page, sideways", "Receipt roll"];
    static bool _roll; // a shop with only a receipt printer keeps its choice while the app is open

    public static async Task Open(DataTable t)
    {
        if (t.Rows.Count == 0) throw new ShopException("There is nothing in this list to print.");
        var width = Math.Clamp(Ui.Main.ActualWidth - 160, 420, 1180);
        var height = Math.Max(260, Ui.Main.ActualHeight - 230);
        var (zoom, fit) = (0.0, 1.0); // zoom 0 = as wide as fits
        var shown = new ContentControl { Focusable = false, HorizontalAlignment = HorizontalAlignment.Center };
        var count = Ui.T("", 14, false, "FgDim");
        var paper = new ComboBox { ItemsSource = Papers, SelectedIndex = _roll ? 2 : t.Sideways ? 1 : 0, Width = 170, Height = 36 };
        var scroll = new ScrollViewer { Content = shown, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };

        void Draw()
        {
            var sheets = new StackPanel { Margin = new(0, 14, 0, 4) };
            void Sheet(FrameworkElement e) => sheets.Children.Add(new Border { Child = e, Background = Brushes.White, Margin = new(0, 0, 0, 14), HorizontalAlignment = HorizontalAlignment.Center });
            if (paper.SelectedIndex == 2)
            {
                foreach (var p in Receipt.List(t).Take(Most)) Sheet(p);
                fit = 1;
                count.Text = t.Rows.Count == 1 ? "1 line" : $"{t.Rows.Count} lines";
            }
            else
            {
                var (w, h) = Printer.A4(paper.SelectedIndex == 1);
                var pages = Printer.Pages(t, w, h);
                for (var i = 0; i < Math.Min(pages.PageCount, Most); i++) Sheet(new PageBox(pages.GetPage(i).Visual, w, h));
                fit = Math.Min(1, (width - 50) / w);
                count.Text = pages.PageCount == 1 ? "1 page" : pages.PageCount > Most ? $"{pages.PageCount} pages (the first {Most} are shown, all are printed)" : $"{pages.PageCount} pages";
            }
            shown.Content = sheets;
            Size();
        }
        void Size() { var z = zoom == 0 ? fit : zoom; shown.LayoutTransform = new ScaleTransform(z, z); }
        Button Zoom(string g, double by, string tip)
        {
            var b = Ui.B(Ui.Icon(g, 13), () => { zoom = Math.Clamp((zoom == 0 ? fit : zoom) * by, 0.4, 2.5); Size(); }, null, tip);
            b.MinWidth = 0; b.Width = 42; b.Height = 36; b.Focusable = false;
            return b;
        }

        paper.SelectionChanged += (_, _) => { zoom = 0; _roll = paper.SelectedIndex == 2; Draw(); scroll.ScrollToTop(); };
        Draw();
        var bar = Ui.Grid("", "auto,auto,*,auto", Ui.T("Paper", 14, false, "FgDim").Margin(0, 0, 10, 0), paper.At(0, 1), count.Margin(16, 0, 0, 0).At(0, 2),
            Ui.Row(Zoom(Glyph.Minus, 1 / 1.2, "Smaller"), Zoom(Glyph.Add, 1.2, "Bigger").Margin(6, 0, 0, 0)).At(0, 3));
        var body = Ui.Grid("auto,*", "", bar.Margin(0, 0, 0, 10), Ui.Panel(scroll, "BgDark").At(1));
        (body.Width, body.Height) = (width, height);

        Button Side(string glyph, string text, Action go)
        {
            var b = Ui.B(Ui.Label(glyph, text, 14), go);
            b.MinHeight = 40; b.Padding = new(16, 0, 16, 0); b.Margin = new(0, 0, 8, 0);
            return b;
        }
        await Ui.Main.Ask("Print view · " + t.Title, body, () =>
        {
            if (paper.SelectedIndex == 2) foreach (var p in Receipt.List(t, true)) Printer.Receipt(p);
            else Printer.Send(t, paper.SelectedIndex == 1);
            Ui.Main.Toast("Sent to the printer");
        }, "Print", cancelText: "Close", extra:
        [
            Side(Glyph.Doc, "Save as PDF", () => Printer.Pdf(t, paper.SelectedIndex == 2 ? t.Sideways : paper.SelectedIndex == 1)),
            Side(Glyph.Save, "Excel", () => Printer.Excel(t)),
        ]);
    }

    /// <summary>Holds one drawn page. The mouse goes through it, so the wheel still scrolls.</summary>
    class PageBox : FrameworkElement
    {
        readonly Visual _page;
        public PageBox(Visual page, double w, double h) { _page = page; (Width, Height) = (w, h); IsHitTestVisible = false; AddVisualChild(page); }
        protected override int VisualChildrenCount => 1;
        protected override Visual GetVisualChild(int index) => _page;
    }
}

/// <summary>Adds to every page its number, and to every page after the first the list's name and column headings.</summary>
class NumberedPages : DocumentPaginator
{
    readonly DocumentPaginator _in;
    readonly DataTable _t;
    readonly FlowDocument _doc;

    public NumberedPages(FlowDocument doc, DataTable t)
    {
        (_doc, _t, _in) = (doc, t, ((IDocumentPaginatorSource)doc).DocumentPaginator);
        _in.ComputePageCount();
    }

    public override bool IsPageCountValid => true;
    public override int PageCount => _in.PageCount;
    public override Size PageSize { get => new(_doc.PageWidth, _doc.PageHeight); set { } }
    public override IDocumentPaginatorSource? Source => null;

    public override DocumentPage GetPage(int n)
    {
        var all = new ContainerVisual();
        all.Children.Add(_in.GetPage(n).Visual);
        var (left, wide) = (_doc.PagePadding.Left, _doc.PageWidth - _doc.PagePadding.Left - _doc.PagePadding.Right);
        var extra = new DrawingVisual();
        using (var c = extra.RenderOpen())
        {
            void Text(string s, double x, double y, double w, double size, bool bold, TextAlignment a) => c.DrawText(
                new(s, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new(new("Segoe UI"), FontStyles.Normal, bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal), size, Brushes.Black, 1)
                { MaxTextWidth = Math.Max(1, w), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis, TextAlignment = a }, new(x, y));
            Text(Ui.Shop.Setting("shop.name"), left, _doc.PageHeight - 34, wide / 2, 10, false, TextAlignment.Left);
            Text($"Page {n + 1} of {PageCount}", left + wide / 2, _doc.PageHeight - 34, wide / 2, 10, false, TextAlignment.Right);
            if (n > 0)
            {
                Text(_t.Title, left, 22, wide, 11, false, TextAlignment.Left);
                var sum = _t.Columns.Sum(x => x.Share);
                var at = left;
                foreach (var col in _t.Columns)
                {
                    var w = wide * col.Share / sum;
                    Text(col.Name, at + 4, 41, w - 8, 11, true, col.Right ? TextAlignment.Right : TextAlignment.Left);
                    at += w;
                }
                c.DrawRectangle(Brushes.Gray, null, new(left, 58, wide, 1));
            }
        }
        all.Children.Add(extra);
        return new(all, PageSize, new(PageSize), new(PageSize));
    }
}
