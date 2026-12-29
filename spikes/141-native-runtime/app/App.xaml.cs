using Microsoft.UI.Xaml;
namespace Kbx10Spike;
public partial class App : Application
{
    private Window? _window;
    public App()
    {
        InitializeComponent();
        // Record why the app died; do not mark it handled and carry on in an unknown state.
        UnhandledException += (_, e) => Record(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Record(e.ExceptionObject);
    }
    private static void Record(object error)
    {
        try { File.AppendAllText(Path.Combine(Windows.Storage.ApplicationData.Current.LocalFolder.Path, "crash.txt"), $"{DateTimeOffset.Now:O} {error}\n"); } catch (IOException) { }
    }
    protected override void OnLaunched(LaunchActivatedEventArgs args) { _window = new MainWindow(); _window.Activate(); }
}
