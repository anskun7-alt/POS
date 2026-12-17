using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CornerTill.Core;

namespace CornerTill.Pos;

/// <summary>
/// A figure in a list that is changed where it stands: it becomes a box, Enter (or clicking elsewhere) keeps the new figure and Esc
/// keeps the old one. Only one is open at a time.
/// </summary>
class InPlace
{
    public static InPlace? Open { get; private set; }

    readonly ContentControl _cell;
    readonly object _was;
    readonly string _start;
    readonly Action<string> _save;
    readonly Func<string, int, string>? _step;
    public TextBox Box { get; }

    /// <param name="step">What the up and down keys and + and − do with the text; null = nothing.</param>
    public InPlace(ContentControl cell, string start, double width, Action<string> save, Func<string, int, string>? step = null)
    {
        Open?.Close(true);
        (_cell, _was, _start, _save, _step) = (cell, cell.Content, start, save, step);
        Box = Ui.Box(start, "", width);
        Box.Height = 36; Box.FontSize = 16; Box.FontWeight = FontWeights.SemiBold; Box.Padding = new(6, 0, 6, 0);
        Box.TextAlignment = TextAlignment.Right; // also says: no barcodes in here
        Box.HorizontalAlignment = HorizontalAlignment.Right;
        Box.LostKeyboardFocus += (_, e) => { if (e.NewFocus != null) Close(true); };
        cell.Content = Box;
        Open = this;
        Box.Loaded += (_, _) => { Box.Focus(); Box.SelectAll(); };
        Box.Focus(); Box.SelectAll();
    }

    /// <summary>Keeps or drops what was typed. False = it was refused, and the old figure is back.</summary>
    public bool Close(bool keep)
    {
        if (Open != this) return true;
        Open = null;
        _cell.Content = _was;
        return !keep || Box.Text.Trim() == _start || Ui.Try(() => _save(Box.Text.Trim()));
    }

    /// <summary>The screen's keys come here first while a figure is being typed. False = the key is the box's own.</summary>
    public bool OnKey(Key k)
    {
        switch (k)
        {
            case Key.Enter: Close(true); return true;
            case Key.Escape: Close(false); return true;
            case Key.Up or Key.Down when _step != null: Step(k == Key.Up ? 1 : -1); return true;
            default: return false;
        }
    }

    public void OnText(TextCompositionEventArgs e)
    {
        if (e.Text is "+" or "-" && _step != null) { Step(e.Text == "+" ? 1 : -1); e.Handled = true; }
        else if (e.Text.Any(c => !char.IsAsciiDigit(c) && c is not ('.' or ','))) e.Handled = true;
    }

    void Step(int by) { Box.Text = _step!(Box.Text, by); Box.SelectAll(); }

    public static string OneMore(string text, int by) => Math.Max(0, (Money.TryParseQty(text, out var q) ? q : 0) + by * Money.One) is var n ? Ui.Q(n).Replace(",", "") : text;
}
