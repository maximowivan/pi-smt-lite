using System.Windows;
using System.Windows.Threading;
using PiSmtLite.App.Services;
using PiSmtLite.App.ViewModels;

namespace PiSmtLite.App;

public partial class App : Application
{
    public static bool IsDarkTheme { get; private set; } = true;

    public static void ApplyTheme(bool dark)
    {
        if (Current is null)
        {
            return;
        }

        var dictionary = new ResourceDictionary
        {
            Source = new Uri(dark ? "Themes/Dark.xaml" : "Themes/Light.xaml", UriKind.Relative),
        };

        var merged = Current.Resources.MergedDictionaries;
        if (merged.Count > 0)
        {
            merged[0] = dictionary;
        }
        else
        {
            merged.Add(dictionary);
        }

        IsDarkTheme = dark;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += OnDispatcherUnhandledException;

        // Must run before any AF SDK call: legacy PI SDK installs break AF SDK 3.2.1 on .NET 8
        // when %ProgramData%\OSIsoft\AF is missing.
        AfSdkCompatibility.Prepare();

        var dialogs = new DialogService();
        var viewModel = new MainViewModel(dialogs);
        var window = new MainWindow
        {
            DataContext = viewModel,
        };

        MainWindow = window;
        window.Show();
        _ = viewModel.InitializeAsync();
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(
            "Произошла непредвиденная ошибка:\n\n" + e.Exception.Message,
            "PI SMT Lite",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }
}
