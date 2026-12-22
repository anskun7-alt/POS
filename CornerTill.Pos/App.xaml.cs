using System.IO;
using System.Windows;
using System.Windows.Threading;
using CornerTill.Core;

namespace CornerTill.Pos;

public partial class App : Application
{
    public static string DataFile => Environment.GetEnvironmentVariable("CORNERTILL_DATA") is { Length: > 0 } f ? f
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CornerTill", "POS", "cornertill.db");

    /// <summary>Set by tools\Shots, which draws the screens without starting the program.</summary>
    internal static bool StylesOnly;

    Mutex? _one;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (StylesOnly) return;
        // "CornerTill.exe --check": opens nothing and touches no shop data; the exit code says whether this copy can run.
        if (e.Args.Contains("--check")) { Shutdown(Check()); return; }
        DispatcherUnhandledException += (_, a) => { a.Handled = true; Log(a.Exception); Ui.Error(a.Exception); };
        _one = new Mutex(true, "CornerTillPos", out var first);
        if (!first)
        {
            MessageBox.Show("CornerTill is already open.", "CornerTill");
            Shutdown();
            return;
        }
        (string Text, bool Bad)? products = null;
        try
        {
            // One program for one shop: its name, logo and earlier data come from the file beside the program.
            var folder = AppContext.BaseDirectory;
            var start = ShopStart.Read(folder);
            start?.CopyData(DataFile);
            Ui.Shop = new Shop(DataFile);
            if (start != null) Ui.Shop.SetUp(start, folder);
            // Its product list too. A mistake in that file must never keep the shop closed: it is said, and the till opens.
            try
            {
                if (start != null && Ui.Shop.AddStartProducts(start, folder) is (var added, var updated, var samples))
                    products = ($"{start.Products}: {added} products added, {updated} updated" + (samples > 0 ? $". The {samples} sample products were taken off the list." : "."), false);
            }
            catch (ShopException x) { products = ($"{start!.Products} was not read. {x.Message}", true); }
        }
        catch (Exception x)
        {
            Log(x);
            MessageBox.Show("The shop's data could not be opened.\n\n" + x.Message + "\n\nA copy of every day is in the folder \"CornerTill backups\" in Documents, unless another folder was chosen.", "CornerTill", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
            return;
        }
        ApplyTheme(Ui.Shop.Setting("theme"));
        MainWindow = new MainWindow();
        MainWindow.Show();
        if (Safeguard.Copy(false) is { } problem) Ui.Main.Toast(problem + " Choose another folder in Settings, Data & backup.", "Danger");
        if (products is var (text, bad)) Ui.Main.Toast(text, bad ? "Danger" : "Success");
    }

    static int Check()
    {
        try
        {
            Ui.Shop = new Shop(":memory:");
            Ui.Shop.SignIn(Ui.Shop.Users().First(u => u.IsManager), "");
            Ui.Shop.SetMine("tour.done", "1");
            ApplyTheme("light");
            ApplyTheme("dark");
            var m = Ui.Main = new MainView();
            m.Start();
            foreach (var page in new Page[] { new SettingsPage("General"), new ManagementPage("Dashboard"), new ManagementPage("Products"), new ManagementPage("Audit trail"), new HelpPage(), new OpenSalesPage() })
            {
                m.Show(page);
                m.Measure(new(1366, 768));
                m.Arrange(new(0, 0, 1366, 768));
            }
            // The look is switched in a window (never shown): an open screen has to follow at once, both ways.
            var w = new Window { Content = m };
            System.Windows.Media.Color Back() => ((System.Windows.Media.SolidColorBrush)m.Background).Color;
            var dark = Back();
            SwitchTheme(); var light = Back();
            SwitchTheme();
            if (light == dark || Back() != dark) throw new InvalidOperationException("The screen did not follow the new look.");
            w.Content = null;
            return 0;
        }
        catch (Exception x) { Console.Error.WriteLine(x); return 1; }
    }

    /// <summary>
    /// Rows do not take the typing cursor away from the scan box, but Windows then never selects the row under the mouse.
    /// So every list selects it here.
    /// </summary>
    static App() => EventManager.RegisterClassHandler(typeof(System.Windows.Controls.ListBoxItem), UIElement.PreviewMouseLeftButtonDownEvent,
        new System.Windows.Input.MouseButtonEventHandler((row, _) => { if (row is System.Windows.Controls.ListBoxItem { Focusable: false, IsEnabled: true } r) r.IsSelected = true; }));

    public static void ApplyTheme(string name) => Current.Resources.MergedDictionaries[0] =
        new ResourceDictionary { Source = new Uri($"/CornerTill;component/Theme/{(name == "light" ? "Light" : "Dark")}.xaml", UriKind.Relative) };

    public static bool IsLight => Ui.Shop.Setting("theme") == "light";

    /// <summary>Dark to light and back, from any screen. Nothing is made afresh, so the sale on the screen stays as it is.</summary>
    public static void SwitchTheme()
    {
        Ui.Shop.Set("theme", IsLight ? "dark" : "light");
        ApplyTheme(Ui.Shop.Setting("theme"));
        if (Ui.Main.Current is SettingsPage) Ui.Main.Show(new SettingsPage()); // its drop-down shows the choice too
    }

    static void Log(Exception x)
    {
        try { File.AppendAllText(Path.Combine(Path.GetDirectoryName(DataFile)!, "errors.log"), $"{DateTime.Now:s} {x}\r\n"); } catch (IOException) { }
    }

    protected override void OnExit(ExitEventArgs e) { Ui.Shop?.Dispose(); base.OnExit(e); }
}