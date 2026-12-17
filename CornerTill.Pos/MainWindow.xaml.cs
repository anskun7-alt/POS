using System.ComponentModel;
using System.Windows;
using System.Windows.Input;

namespace CornerTill.Pos;

public partial class MainWindow : Window
{
    bool _sure;

    public MainWindow()
    {
        InitializeComponent();
        Content = Ui.Main = new MainView();
        Ui.Main.Start();
        PreviewKeyDown += (_, e) => e.Handled = Ui.Main.OnKey(e.Key == Key.System ? e.SystemKey : e.Key);
        PreviewTextInput += (_, e) => Ui.Main.OnText(e);
        Loaded += (_, _) => { if (!CustomerScreen.Apply(this)) Ui.Main.Toast("The customer screen is switched on, but Windows sees no second screen.", "Danger"); };
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_sure || Ui.Order.NewItems == 0) return;
        e.Cancel = true;
        await Task.Yield();
        if (!await Ui.Confirm("Exit application", "This sale has items that are not saved. They will be lost.", "Exit", true)) return;
        _sure = true;
        Close();
    }

    public void ToggleFullScreen()
    {
        var full = WindowStyle != WindowStyle.None;
        WindowState = WindowState.Normal;
        WindowStyle = full ? WindowStyle.None : WindowStyle.SingleBorderWindow;
        WindowState = full ? WindowState.Maximized : WindowState.Normal;
    }
}