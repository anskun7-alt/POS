using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CornerTill.Core;
using Microsoft.Win32;

namespace CornerTill.Pos;

/// <summary>A small PDF writer: every page is the picture of what would be printed, so it looks exactly the same in any language.</summary>
static class Pdf
{
    const double Scale = 2.5; // 240 dots per inch

    static BitmapSource Draw(Visual v, double w, double h)
    {
        var b = new RenderTargetBitmap((int)(w * Scale), (int)(h * Scale), 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
        var white = new DrawingVisual();
        using (var c = white.RenderOpen()) c.DrawRectangle(Brushes.White, null, new(0, 0, w, h));
        b.Render(white);
        b.Render(v);
        return new FormatConvertedBitmap(b, PixelFormats.Rgb24, null, 0);
    }

    public static void Save(string path, FrameworkElement paper)
    {
        paper.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
        paper.Arrange(new(paper.DesiredSize));
        paper.UpdateLayout();
        Write(path, [(Draw(paper, paper.ActualWidth, paper.ActualHeight), paper.ActualWidth, paper.ActualHeight)]);
    }

    /// <summary>Pages that are already laid out at their full size, one PDF page each.</summary>
    public static void Save(string path, IReadOnlyList<FrameworkElement> pages)
    {
        foreach (var p in pages) { p.Measure(new(p.Width, p.Height)); p.Arrange(new(0, 0, p.Width, p.Height)); p.UpdateLayout(); }
        Write(path, pages.Select(p => (Draw(p, p.Width, p.Height), p.Width, p.Height)));
    }

    public static void Save(string path, DocumentPaginator pages)
    {
        var (w, h) = (pages.PageSize.Width, pages.PageSize.Height);
        Write(path, Enumerable.Range(0, pages.PageCount).Select(i => (Draw(pages.GetPage(i).Visual, w, h), w, h)));
    }

    static void Write(string path, IEnumerable<(BitmapSource Picture, double W, double H)> pages)
    {
        var file = new MemoryStream();
        var at = new List<long> { 0, 0 }; // objects 1 (catalog) and 2 (page list) are written last
        void Text(string s) => file.Write(Encoding.ASCII.GetBytes(s));
        int Object(string head, byte[]? data = null)
        {
            at.Add(file.Position);
            Text($"{at.Count} 0 obj\n{head}\n");
            if (data != null) { Text("stream\n"); file.Write(data); Text("\nendstream\n"); }
            Text("endobj\n");
            return at.Count;
        }
        Text("%PDF-1.4\n");
        var kids = new List<int>();
        foreach (var (pic, w, h) in pages)
        {
            var stride = pic.PixelWidth * 3;
            var raw = new byte[stride * pic.PixelHeight];
            pic.CopyPixels(raw, stride, 0);
            var packed = new MemoryStream();
            using (var z = new ZLibStream(packed, CompressionLevel.Optimal, true)) z.Write(raw);
            var image = Object($"<< /Type /XObject /Subtype /Image /Width {pic.PixelWidth} /Height {pic.PixelHeight} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode /Length {packed.Length} >>", packed.ToArray());
            var size = FormattableString.Invariant($"{w * 0.75:0.##} 0 0 {h * 0.75:0.##}");
            var draw = Encoding.ASCII.GetBytes($"q {size} 0 0 cm /P Do Q");
            var content = Object($"<< /Length {draw.Length} >>", draw);
            kids.Add(Object(FormattableString.Invariant($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {w * 0.75:0.##} {h * 0.75:0.##}] /Resources << /XObject << /P {image} 0 R >> >> /Contents {content} 0 R >>")));
        }
        at[0] = file.Position;
        Text("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
        at[1] = file.Position;
        Text($"2 0 obj\n<< /Type /Pages /Count {kids.Count} /Kids [{string.Join(" ", kids.Select(k => k + " 0 R"))}] >>\nendobj\n");
        var table = file.Position;
        Text($"xref\n0 {at.Count + 1}\n0000000000 65535 f \n" + string.Concat(at.Select(p => $"{p:0000000000} 00000 n \n")));
        Text($"trailer\n<< /Size {at.Count + 1} /Root 1 0 R >>\nstartxref\n{table}\n%%EOF\n");
        try { File.WriteAllBytes(path, file.ToArray()); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { throw new ShopException("The PDF could not be saved. Is it open in another program?"); }
    }
}

/// <summary>What can be done with a bill: print it, keep it as a PDF, send it on WhatsApp.</summary>
static class Share
{
    static Shop S => Ui.Shop;

    public static string FileName(string name, string ending)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '-');
        return name + ending;
    }

    /// <summary>Each copy is its own print, so the printer cuts between them.</summary>
    public static void Print(SaleDocument d)
    {
        var copies = S.ReceiptCopies(d);
        foreach (var c in copies) Printer.Receipt(Receipt.Sale(d, true, c));
        Ui.Main.Toast(copies.Count == 1 ? "Receipt sent to the printer" : "2 receipts sent to the printer: one for the customer, one for the shop");
    }

    public static void PrintShopCopy(SaleDocument d)
    {
        Printer.Receipt(Receipt.Sale(d, true, ReceiptCopy.Shop));
        Ui.Main.Toast("Shop copy sent to the printer");
    }

    public static string PrintText(SaleDocument d) => S.ReceiptCopies(d).Count == 1 ? "Print receipt" : "Print 2 copies";

    public static void SavePdf(SaleDocument d)
    {
        var f = new SaveFileDialog { FileName = FileName(d.Number, ".pdf"), Filter = "PDF file (*.pdf)|*.pdf" };
        if (f.ShowDialog() != true) return;
        Pdf.Save(f.FileName, Receipt.Sale(d));
        Ui.Main.Toast("Saved: " + f.FileName);
    }

    public static string Message(SaleDocument d)
    {
        var rs = S.Setting("shop.currency");
        var s = $"{S.Setting("shop.name")}\n{(d.IsRefund ? "Refund" : "Receipt")}: {d.Number}\nDate: {d.CreatedAt:dd-MM-yyyy}\nTotal: {rs} {Ui.M(d.Total)}";
        if (!d.IsRefund && !d.IsPaid) s += $"\nStill to pay: {rs} {Ui.M(d.Owed)}";
        return s + (S.Setting("receipt.footer") == "" ? "" : "\n" + S.Setting("receipt.footer"));
    }

    /// <summary>Opens the customer's chat with the message written and the PDF copied. The person at the till looks at it and presses Send.</summary>
    public static async Task WhatsApp(SaleDocument d)
    {
        var known = d.CustomerId is { } id ? S.Customers().FirstOrDefault(c => c.Id == id)?.Phone ?? "" : "";
        if (await Ui.Number("Send on WhatsApp", known, d.CustomerName == "" ? "The customer's mobile number, for example 03001234567" : $"Mobile number of {d.CustomerName}") is not { } typed) return;
        var to = Phone.International(typed);
        if (to == "") throw new ShopException("Enter a full mobile number, for example 03001234567.");
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "CornerTill receipts");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, FileName(d.Number, ".pdf"));
        Pdf.Save(file, Receipt.Sale(d));
        await OpenChat(to, Message(d), file);
    }

    /// <summary>The chat opens with the message written; the PDF is on the clipboard for Ctrl + V. Nothing is sent without the person at the till.</summary>
    public static async Task OpenChat(string to, string message, string file)
    {
        try { Clipboard.SetFileDropList([file]); }
        catch (System.Runtime.InteropServices.COMException) { throw new ShopException("Another program is holding the clipboard. Try again."); }
        var text = Uri.EscapeDataString(message);
        using (var app = Registry.ClassesRoot.OpenSubKey("whatsapp"))
            Process.Start(new ProcessStartInfo(app != null ? $"whatsapp://send?phone={to}&text={text}" : $"https://wa.me/{to}?text={text}") { UseShellExecute = true });
        await Ui.Main.Ask("Send on WhatsApp", Ui.Col(
            Ui.T($"The chat with +{to} is opening with the message already written.", 16, wrap: true),
            Ui.T("1.  Press Ctrl + V in the chat. The PDF is attached.", 16, true, wrap: true).Margin(0, 14, 0, 0),
            Ui.T("2.  Press Enter to send it.", 16, true, wrap: true).Margin(0, 6, 0, 0),
            Ui.T("The PDF is also kept here: " + file, 13, false, "FgDim", true).Margin(0, 14, 0, 0)), () => { }, "Done", cancelText: null);
    }
}