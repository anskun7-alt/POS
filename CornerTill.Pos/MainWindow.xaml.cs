using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using CornerTill.Core;

namespace CornerTill.Pos;

public partial class MainWindow : Window
{
    bool _sure;
    readonly ScanWatch _scanner = new();
    readonly DispatcherTimer _quiet = new() { Interval = TimeSpan.FromMilliseconds(140) };

    public MainWindow()
    {
        InitializeComponent();
        Content = Ui.Main = new MainView();
        Ui.Main.Start();
        Hover.Watch(this);
        PreviewKeyDown += Keys;
        PreviewTextInput += (_, e) => { _scanner.Text(e.Text); _quiet.Stop(); _quiet.Start(); Ui.Main.OnText(e); };
        // A scanner that sends no Enter after the code.
        _quiet.Tick += (_, _) => { _quiet.Stop(); if (Ui.Main is { HasDialog: false, Current: SalePage } && _scanner.Silence() is { } code) Scanned(code); };
        Loaded += (_, _) => { if (!CustomerScreen.Apply(this)) Ui.Main.Toast("The customer screen is switched on, but Windows sees no second screen.", "Danger"); };
    }

    bool Scanned(string code) { Ui.Main.ScanTook = _scanner.Took; if (_scanner.Joined) Ui.Main.BeganEarlier(); return Ui.Main.Scan(code); }

    void Keys(object sender, KeyEventArgs e)
    {
        var k = e.Key == Key.System ? e.SystemKey : e.Key;
        if (k is Key.Enter or Key.Tab)
        {
            _quiet.Stop();
            if (_scanner.End(e.Timestamp) is { } code && Scanned(code)) { e.Handled = true; return; }
        }
        else
        {
            _scanner.Key(e.Timestamp, e.IsRepeat);
            if (_scanner.Fresh) Ui.Main.Remember();
        }
        e.Handled = Ui.Main.OnKey(k);
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        InPlace.Open?.Close(true);
        if (_sure || Ui.Order.NewItems == 0) { Safeguard.Stop(); Ui.Try(Ui.Shop.DropDraft); Safeguard.Copy(true); return; }
        e.Cancel = true;
        await Task.Yield();
        if (!await Ui.Confirm("Exit application", "This sale has items that are not saved. They will be lost.", "Exit", true)) return;
        _sure = true;
        Close();
    }

    /// <summary>True while the window covers the whole screen without its frame.</summary>
    public bool IsFullScreen => WindowStyle == WindowStyle.None;

    public void ToggleFullScreen()
    {
        var full = WindowStyle != WindowStyle.None;
        WindowState = WindowState.Normal;
        WindowStyle = full ? WindowStyle.None : WindowStyle.SingleBorderWindow;
        WindowState = full ? WindowState.Maximized : WindowState.Normal;
    }
}