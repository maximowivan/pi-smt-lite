using System.IO;
using System.Windows;
using Microsoft.Win32;
using PiSmtLite.App.Services;

namespace PiSmtLite.App;

public sealed class DialogService : IDialogService
{
    private Window? ActiveWindow => Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive)
                                    ?? Application.Current?.MainWindow;

    public void ShowError(string title, string message)
    {
        MessageBox.Show(ActiveWindow, message, title, MessageBoxButton.OK, MessageBoxImage.Error);
    }

    public void ShowInfo(string title, string message)
    {
        MessageBox.Show(ActiveWindow, message, title, MessageBoxButton.OK, MessageBoxImage.Information);
    }

    public bool Confirm(string title, string message)
    {
        return MessageBox.Show(ActiveWindow, message, title, MessageBoxButton.YesNo, MessageBoxImage.Question,
            MessageBoxResult.No) == MessageBoxResult.Yes;
    }

    public string? SaveFile(string suggestedName, string filter, string defaultExtension)
    {
        var dialog = new SaveFileDialog
        {
            FileName = suggestedName,
            Filter = filter,
            DefaultExt = defaultExtension,
            AddExtension = true,
            OverwritePrompt = true,
        };

        return dialog.ShowDialog(ActiveWindow) == true ? dialog.FileName : null;
    }

    public ConnectRequest? ShowConnectDialog()
    {
        var dialog = new ConnectDialog
        {
            Owner = ActiveWindow,
        };

        return dialog.ShowDialog() == true ? dialog.Request : null;
    }
}
