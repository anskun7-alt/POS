using System.Windows;
using System.Windows.Controls;
using CornerTill.Core;

namespace CornerTill.Pos;

/// <summary>How the receipt numbers look: a list to choose from, or the shop's own pattern, with the next number shown.</summary>
class BillFormatChoice : StackPanel
{
    static Shop S => Ui.Shop;
    const string Own = "My own…";
    readonly ComboBox _list;
    readonly TextBox _own = Ui.Box("", "For example INV-ddmmyy-000", 420);
    readonly FrameworkElement _typed;
    readonly TextBlock _next = Ui.T("", 30, true, "Accent"), _says = Ui.T("", 14, false, "FgDim", true);

    public event Action? Changed;
    public string Text => _list.SelectedIndex == BillFormat.Ready.Length ? _own.Text.Trim() : BillFormat.Ready[_list.SelectedIndex];

    public BillFormatChoice()
    {
        var now = S.BillFormatNow;
        var at = Array.IndexOf(BillFormat.Ready, now);
        _list = new ComboBox { Width = 420, HorizontalAlignment = HorizontalAlignment.Left, ItemsSource = BillFormat.Ready.Select(f => $"{BillFormat.Number(f, S.Now, S.RegisterId, 1)}     ({f})").Append(Own).ToList(), SelectedIndex = at < 0 ? BillFormat.Ready.Length : at };
        _own.HorizontalAlignment = HorizontalAlignment.Left;
        if (at < 0) _own.Text = now;
        _typed = Ui.Col(Ui.Field("Your own pattern", _own),
            Ui.T("dd = day, mm = month, yy or yyyy = year, 000 = the counter with 3 digits (3 to 8 zeros), # = the register's number. Other letters and - / . stay as you type them.", 13, false, "FgDim", true).Margin(0, 6, 0, 0));
        Children.Add(Ui.Field("Receipt numbers look like this", _list));
        Children.Add(_typed);
        Children.Add(Ui.T("The next receipt", 13, false, "FgDim").Margin(0, 16, 0, 2));
        _next.HorizontalAlignment = HorizontalAlignment.Left;
        Children.Add(_next);
        Children.Add(_says.Margin(0, 4, 0, 0));
        _list.SelectionChanged += (_, _) => { Show(); if (_typed.IsVisible) _own.Focus(); Changed?.Invoke(); };
        _own.TextChanged += (_, _) => { Show(); Changed?.Invoke(); };
        Show();
    }

    void Show()
    {
        _typed.Visibility = _list.SelectedIndex == BillFormat.Ready.Length ? Visibility.Visible : Visibility.Collapsed;
        try { _next.Text = S.NextBill(Text); _says.Text = BillFormat.Restarts(BillFormat.Check(Text)) + " Receipts that are already there keep their number."; _says.Res(TextBlock.ForegroundProperty, "FgDim"); }
        catch (ShopException x) { _next.Text = "–"; _says.Text = x.Message; _says.Res(TextBlock.ForegroundProperty, "Danger"); }
    }

    /// <summary>Asked once, when a manager first signs in. Closing it keeps the usual way: the date and a counter.</summary>
    public static async Task FirstTime()
    {
        if (S.BillFormatChosen || !S.CurrentUser.IsManager) return;
        var choice = new BillFormatChoice { Width = 520 };
        var body = Ui.Col(Ui.T("Choose how the number on every receipt looks. Only a manager can change it later: Settings, Receipt & printer.", 15, wrap: true).Margin(0, 0, 0, 10), choice);
        body.Width = 520;
        if (!await Ui.Main.Ask("Receipt numbers", body, () => S.SetBillFormat(choice.Text), "Use this", cancelText: null)) S.SetBillFormat(BillFormat.Standard);
    }

    /// <summary>The same in Settings, with a button that saves it.</summary>
    public static FrameworkElement Setting()
    {
        var choice = new BillFormatChoice();
        Button save = null!;
        save = Ui.B("Save the new number", () => Ui.Go(async () =>
        {
            var next = S.NextBill(choice.Text);
            if (!await Ui.Confirm("Receipt numbers", $"The next receipt will be\n\n{next}\n\nReceipts that are already there keep their number.", "Change it")) return;
            S.SetBillFormat(choice.Text);
            save.IsEnabled = false;
            Ui.Main.Toast($"The next receipt is {next}");
        }), "Solid");
        save.HorizontalAlignment = HorizontalAlignment.Left; save.Height = 40; save.IsEnabled = false;
        choice.Changed += () => save.IsEnabled = choice.Text != S.BillFormatNow;
        return Ui.Col(choice, save.Margin(0, 12, 0, 0));
    }
}
