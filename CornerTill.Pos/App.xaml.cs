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
        try { Ui.Shop = new Shop(DataFile); }
        catch (Exception x)
        {
            Log(x);
            MessageBox.Show("The shop's data could not be opened.\n\n" + x.Message, "CornerTill", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
            return;
        }
        ApplyTheme(Ui.Shop.Setting("theme"));
        MainWindow = new MainWindow();
        MainWindow.Show();
    }

    static int Check()
    {
        try
        {
            Ui.Shop = new Shop(":memory:");
            Ui.Shop.SignIn(Ui.Shop.Users().First(u => u.IsManager), "");
            ApplyTheme("light");
            ApplyTheme("dark");
            var m = Ui.Main = new MainView();
            m.Start();
            foreach (var page in new Page[] { new SettingsPage("General"), new ManagementPage("Dashboard"), new ManagementPage("Products") })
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