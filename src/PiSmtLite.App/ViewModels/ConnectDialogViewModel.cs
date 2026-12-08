using System.Collections.ObjectModel;
using PiSmtLite.App.Infrastructure;
using PiSmtLite.App.Services;
using PiSmtLite.AfSdk;

namespace PiSmtLite.App.ViewModels;

public sealed class ConnectDialogViewModel : ObservableObject
{
    private string _serverName = "";
    private string _userName = "";
    private string _password = "";
    private bool _useCredentials;
    private string _selectedAuthMode = "Windows";
    private bool _isBusy;
    private string _status = "Укажите сервер PI Data Archive или откройте демо-режим.";

    public ConnectDialogViewModel()
    {
        RefreshCommand = new AsyncRelayCommand(RefreshAsync, () => !IsBusy);
        Servers = new ObservableCollection<string>();
        _ = RefreshAsync();
    }

    /// <summary>Collective connections are opened with AFConnectionPreference.PreferPrimary, so value writes target a writable member.</summary>
    public string CollectiveHint => "Для PI Collective программа подключается с приоритетом primary, чтобы запись значений была доступна.";

    public ObservableCollection<string> Servers { get; }
    public ObservableCollection<string> AuthModes { get; } = new() { "Windows", "PI" };
    public AsyncRelayCommand RefreshCommand { get; }

    public string ServerName
    {
        get => _serverName;
        set => SetProperty(ref _serverName, value);
    }

    public string UserName
    {
        get => _userName;
        set => SetProperty(ref _userName, value);
    }

    public string Password
    {
        get => _password;
        set => SetProperty(ref _password, value);
    }

    public bool UseCredentials
    {
        get => _useCredentials;
        set => SetProperty(ref _useCredentials, value);
    }

    public string SelectedAuthMode
    {
        get => _selectedAuthMode;
        set => SetProperty(ref _selectedAuthMode, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                RefreshCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string Status
    {
        get => _status;
        private set => SetProperty(ref _status, value);
    }

    public bool IsValid => !string.IsNullOrWhiteSpace(ServerName);

    public ConnectRequest? BuildRequest(bool demo)
    {
        if (demo)
        {
            return new ConnectRequest(true);
        }

        if (!IsValid)
        {
            return null;
        }

        return new ConnectRequest(
            false,
            ServerName.Trim(),
            UseCredentials && !string.IsNullOrWhiteSpace(UserName) ? UserName.Trim() : null,
            UseCredentials && !string.IsNullOrWhiteSpace(Password) ? Password : null,
            SelectedAuthMode);
    }

    private async Task RefreshAsync()
    {
        IsBusy = true;
        Status = "Поиск PI Data Archive в сети и реестре…";
        try
        {
            var servers = await AfSdkSession.DiscoverServersAsync().ConfigureAwait(true);
            Servers.Clear();
            foreach (var server in servers)
            {
                Servers.Add(server);
            }

            if (Servers.Count > 0 && string.IsNullOrWhiteSpace(ServerName))
            {
                ServerName = Servers[0];
            }

            Status = Servers.Count == 0
                ? "Серверы не найдены. Введите имя вручную — оно будет добавлено при подключении."
                : $"Найдено серверов: {Servers.Count}. Если нужного нет — введите имя вручную.";
        }
        catch (Exception ex)
        {
            Status = "Список серверов недоступен: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
