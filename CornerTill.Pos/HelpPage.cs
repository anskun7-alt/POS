using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using CornerTill.Core;

namespace CornerTill.Pos;

/// <summary>The guides (the same texts as in docs\guide), the tour and the scanner test.</summary>
partial class HelpPage : Page
{
    static int _last;

    static readonly (string File, string Name, string Glyph)[] Guides =
    [
        ("1-first-day", "The first day", Glyph.Home), ("2-selling", "Selling", Glyph.Bag), ("3-keys", "Keys", Glyph.Keyboard), ("4-scanner", "Barcode and QR scanner", Glyph.Scan),
        ("5-products-and-stock", "Products and stock", Glyph.Box), ("6-customers", "Customers and credit", Glyph.People), ("7-reports", "Reports and end of day", Glyph.Chart), ("8-when-something-is-wrong", "When something is wrong", Glyph.Help),
    ];

    readonly ContentControl _body = new() { Focusable = false };

    public HelpPage(string start = "")
    {
        var tabs = new StackPanel { Width = 250 };
        var at = Math.Max(0, start == "" ? _last : Array.FindIndex(Guides, g => g.File == start));
        for (var i = 0; i < Guides.Length; i++)
        {
            var (n, g) = (i, Guides[i]);
            var r = new RadioButton { Content = Ui.Label(g.Glyph, g.Name, 14, 17), GroupName = "help", Style = (Style)Application.Current.Resources["SideTab"] };
            r.Checked += (_, _) => { _last = n; _body.Content = new ScrollViewer { Content = Draw(Text(g.File)), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = true, FocusVisualStyle = null }; };
            tabs.Children.Add(r);
            if (i == at) r.IsChecked = true;
        }
        static Button Do(string glyph, string text, Func<Task> go) { var b = Ui.B(Ui.Label(glyph, text, 14, 16), () => Ui.Go(go)); b.Height = 46; b.Margin = new(12, 0, 12, 8); b.HorizontalContentAlignment = HorizontalAlignment.Left; return b; }
        var foot = Ui.Col(Do(Glyph.Right, "Show me round", () => Tour.Run(Ui.Shop.CurrentUser.IsManager)), Do(Glyph.Scan, "Test the scanner", ScannerTest.Open));
        var side = Ui.Panel(Ui.Grid("*,auto", "", tabs, foot.Margin(0, 0, 0, 6).At(1)));
        side.BorderThickness = new(0, 0, 1, 0);
        Content = Ui.Grid("auto,*", "auto,*", Head("Help", Ui.Main.ToSale).At(0, 0, 1, 2), side.At(1), _body.At(1, 1));
    }

    public override bool OnKey(Key k) { if (k != Key.Escape) return false; Ui.Main.ToSale(); return true; }

    static string Text(string file)
    {
        using var s = typeof(HelpPage).Assembly.GetManifestResourceStream($"guide/{file}.md") ?? throw new ShopException("This guide is missing.");
        return new StreamReader(s).ReadToEnd();
    }

    [GeneratedRegex(@"\*\*(.+?)\*\*|`(.+?)`")]
    private static partial Regex Marks();

    static TextBlock Rich(string text, double size, double width = 760)
    {
        var t = Ui.T("", size, wrap: true);
        t.LineHeight = size * 1.5; t.MaxWidth = width; t.HorizontalAlignment = HorizontalAlignment.Left;
        var from = 0;
        foreach (Match m in Marks().Matches(text))
        {
            t.Inlines.Add(new Run(text[from..m.Index]));
            if (m.Groups[1].Success) t.Inlines.Add(new Run(m.Groups[1].Value) { FontWeight = FontWeights.SemiBold });
            else t.Inlines.Add(new InlineUIContainer(KeyCap(m.Groups[2].Value, size)) { BaselineAlignment = BaselineAlignment.Center });
            from = m.Index + m.Length;
        }
        t.Inlines.Add(new Run(text[from..]));
        return t;
    }

    /// <summary>A key of the keyboard.</summary>
    static Border KeyCap(string text, double size)
    {
        var b = Ui.Panel(Ui.T(text, size - 1, true), "TileBg");
        b.CornerRadius = new(4); b.Padding = new(7, 1, 7, 2); b.Margin = new(1, 0, 1, 0);
        return b;
    }

    /// <summary>Only what the guides use: headings, lists, numbered steps, tables and notes.</summary>
    static StackPanel Draw(string md)
    {
        var page = new StackPanel { Margin = new(36, 24, 36, 40) };
        Grid? table = null;
        foreach (var raw in md.Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim();
            if (!line.StartsWith('|')) table = null;
            if (line == "" || line.StartsWith("![")) continue;
            if (line.StartsWith("# ")) { var t = Ui.T(line[2..], 27, wrap: true); t.FontWeight = FontWeights.SemiBold; page.Children.Add(t.Margin(0, 0, 0, 10)); }
            else if (line.StartsWith("## ")) { var t = Ui.T(line[3..], 18, wrap: true); t.FontWeight = FontWeights.SemiBold; page.Children.Add(t.Margin(0, 22, 0, 8)); }
            else if (line.StartsWith("> "))
            {
                var note = Ui.Panel(Rich(line[2..], 15, 700), "BgDark", pad: 14);
                note.BorderThickness = new(4, 0, 0, 0); note.Res(Border.BorderBrushProperty, "Warn"); note.CornerRadius = new(4); note.HorizontalAlignment = HorizontalAlignment.Left;
                page.Children.Add(note.Margin(0, 8, 0, 10));
            }
            else if (line.StartsWith("- ") || Regex.IsMatch(line, @"^\d+\. "))
            {
                var dot = line.IndexOf(' ');
                var mark = Ui.T(line[0] == '-' ? "•" : line[..dot], 15, true, "FgDim");
                mark.VerticalAlignment = VerticalAlignment.Top; mark.LineHeight = 22.5;
                page.Children.Add(Ui.Grid("", "28,*", mark, Rich(line[(dot + 1)..], 15, 730).At(0, 1)).Margin(4, 0, 0, 6));
            }
            else if (line.StartsWith('|'))
            {
                var cells = line.Trim('|').Split('|').Select(c => c.Trim()).ToArray();
                if (cells.All(c => c.Trim('-', ':') == "")) continue;
                var head = table == null;
                if (table == null)
                {
                    table = new Grid { HorizontalAlignment = HorizontalAlignment.Left, Width = 760, Margin = new(0, 4, 0, 10) };
                    for (var i = 0; i < cells.Length; i++) table.ColumnDefinitions.Add(new() { Width = new(i == 0 && cells.Length == 2 ? 210 : 1, i == 0 && cells.Length == 2 ? GridUnitType.Pixel : GridUnitType.Star) });
                    page.Children.Add(table);
                }
                var row = table.RowDefinitions.Count;
                table.RowDefinitions.Add(new() { Height = GridLength.Auto });
                var rule = Ui.Line(); rule.VerticalAlignment = VerticalAlignment.Bottom;
                for (var i = 0; i < cells.Length; i++) table.Children.Add((head ? Ui.T(cells[i], 13, false, "FgDim") : Rich(cells[i], 15)).Margin(0, 7, 14, 7).At(row, i));
                table.Children.Add(rule.At(row, 0, 1, cells.Length));
            }
            else page.Children.Add(Rich(line, 15).Margin(0, 0, 0, 10));
        }
        return page;
    }
}

/// <summary>What does the scanner really send? Nothing is sold here.</summary>
static class ScannerTest
{
    public static async Task Open()
    {
        var box = Ui.Box("", "Scan here");
        box.FontSize = 18; box.Height = 48;
        var answer = new ContentControl { Focusable = false, Margin = new(0, 18, 0, 0), MinHeight = 250 };
        void Say(string raw, int took)
        {
            var code = ScanCode.Clean(raw);
            box.Text = code;
            box.SelectAll();
            if (code == "") return;
            var rows = Ui.Col();
            void Row(string a, string b, string? colour = null) => rows.Children.Add(Ui.Grid("", "170,*", Ui.T(a, 14, false, "FgDim"), Ui.T(b, 15, true, colour, true).At(0, 1)).Margin(0, 0, 0, 12));
            Row("What came", code);
            Row("What it is", ScanCode.Kind(raw));
            Row("Scanner", took >= 0 ? $"Works. {code.Length} characters in {took / 1000m:0.00} seconds." : "This came as slowly as typing. Scanning on the sale screen still works.", took >= 0 ? "Success" : "Warn");
            var found = ScanCode.Find(Ui.Shop.Products(), code);
            Row("In your shop", found is var (p, pack) ? $"{p.Name}{(pack == null ? "" : ", " + pack.Label)}, {Ui.M(pack == null ? p.PriceWithTax : p.PriceOf(pack))}"
                : Ui.Shop.CustomerByCard(code) is { } c ? $"Loyalty card of {c.Name}" : Ui.Shop.SaleByReceiptCode(code) is { } bill ? $"Receipt {bill.Number}" : "No product has this code yet. Scan it on the sale screen to add it.", found == null ? "Warn" : "Success");
            answer.Content = rows;
        }
        answer.Content = Ui.T("Nothing happens when you scan? Then:\n\n1.  Pull the scanner's plug out and put it in again, and wait for its beep.\n2.  Open Notepad and scan. If nothing appears there either, the scanner, its cable or its own settings are the cause.\n3.  Scan \"Restore factory defaults\", then \"USB keyboard\", from the scanner's own booklet.", 14, false, "FgDim", true);
        var body = Ui.Col(Ui.T("Scan any product, QR code or receipt. This only shows what the scanner sends; nothing is sold.", 15, false, "FgDim", true).Margin(0, 0, 0, 14), box, answer);
        body.Width = 600;
        var asked = Ui.Main.Ask("Test the scanner", body, () => { }, "Close", focus: box, cancelText: null);
        Ui.Main.TakeScans(code => Say(code, Ui.Main.ScanTook), () => Say(box.Text, -1));
        await asked;
    }
}
