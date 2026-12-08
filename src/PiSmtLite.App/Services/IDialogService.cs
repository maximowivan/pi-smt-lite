using PiSmtLite.Core.Models;

namespace PiSmtLite.App.Services;

public sealed record ConnectRequest(
    bool Demo,
    string? ServerName = null,
    string? UserName = null,
    string? Password = null,
    string AuthMode = "Windows");

public interface IDialogService
{
    void ShowError(string title, string message);
    void ShowInfo(string title, string message);
    bool Confirm(string title, string message);

    /// <summary>Returns the chosen file path or null.</summary>
    string? SaveFile(string suggestedName, string filter, string defaultExtension);

    ConnectRequest? ShowConnectDialog();
}
