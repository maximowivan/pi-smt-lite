using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using PiSmtLite.App.Infrastructure;
using PiSmtLite.App.Services;
using PiSmtLite.AfSdk;
using PiSmtLite.Core.Models;
using PiSmtLite.Core.Services;

namespace PiSmtLite.App.ViewModels;

public sealed class NavItem
{
    public required string Key { get; init; }
    public required string Title { get; init; }
    public required string Subtitle { get; init; }
    public required string Glyph { get; init; }
    public required object Page { get; init; }
}

public sealed record PaletteItem(string Title, string Subtitle, string Kind, string? TagName = null, string? PageKey = null)
{
    public string Badge => Kind switch
    {
        "page" => "РАЗДЕЛ",
        "tag" => "ТЕГ",
        _ => "PI",
    };
}

public sealed class MainViewModel : ObservableObject, IAsyncDisposable
{
    private readonly IDialogService _dialogs;
    private readonly SafetyContext _safety = new();
    private readonly TagsViewModel _tags;
    private readonly ValuesViewModel _values;
    private readonly SecurityViewModel _security;
    private readonly BulkViewModel _bulk;

    private IPiSession? _session;
    private bool _securityInitialized;
    private bool _bulkInitialized;
    private NavItem? _selectedNav;
    private object? _currentPage;
    private bool _isPaletteOpen;
    private string _paletteQuery = "";
    private PaletteItem? _selectedPaletteItem;
    private int _paletteSelectedIndex;
    private string _statusMessage = "Готово";
    private string _serverName = "—";
    private string _serverVersion = "—";
    private string _serverMeta = "";
    private string _serverDescription = "";
    private string _currentUser = "";
    private bool _isDemo = true;
    private bool _isDark = true;
    private bool _isConnecting;
    private string _connectionStatus = "";

    private CancellationTokenSource? _paletteCts;
    private CancellationTokenSource? _connectCts;

    public MainViewModel(IDialogService dialogs)
    {
        _dialogs = dialogs;
        _tags = new TagsViewModel(dialogs, () => _session, _safety, SetStatus, OpenValues, OpenBulk);
        _values = new ValuesViewModel(dialogs, () => _session, _safety, SetStatus);
        _security = new SecurityViewModel(dialogs, () => _session, _safety, SetStatus);
        _bulk = new BulkViewModel(dialogs, () => _session, _safety, SetStatus);

        _safety.Guard.Changed += (_, _) =>
        {
            OnPropertyChanged(nameof(IsWriteEnabled));
            OnPropertyChanged(nameof(WriteModeText));
            OnPropertyChanged(nameof(WriteModeTip));
        };

        NavigationItems = new ObservableCollection<NavItem>
        {
            new() { Key = "tags", Title = "Теги", Subtitle = "Поиск и атрибуты", Glyph = "\uE8A5", Page = _tags },
            new() { Key = "values", Title = "Значения", Subtitle = "Тренды и запись", Glyph = "\uE9D9", Page = _values },
            new() { Key = "security", Title = "Безопасность", Subtitle = "Идентичности и маппинги", Glyph = "\uE72E", Page = _security },
            new() { Key = "bulk", Title = "Массовые операции", Subtitle = "Пакетные изменения", Glyph = "\uE8F1", Page = _bulk },
        };

        SelectedNav = NavigationItems[0];

        ConnectCommand = new AsyncRelayCommand(ConnectAsync, () => !IsConnecting, ShowError);
        OpenPaletteCommand = new RelayCommand(OpenPalette);
        ClosePaletteCommand = new RelayCommand(() => IsPaletteOpen = false);
        ExecutePaletteCommand = new RelayCommand(ExecutePalette, () => SelectedPaletteItem is not null);
        ToggleThemeCommand = new RelayCommand(() => IsDark = !IsDark);
        ToggleWriteModeCommand = new RelayCommand(ToggleWriteMode, () => !IsConnecting);
        SelectFirstPaletteItemCommand = new RelayCommand(() => PaletteSelectedIndex = 0);
    }

    public ObservableCollection<NavItem> NavigationItems { get; }
    public ObservableCollection<PaletteItem> PaletteItems { get; } = new();

    public AsyncRelayCommand ConnectCommand { get; }
    public RelayCommand OpenPaletteCommand { get; }
    public RelayCommand ClosePaletteCommand { get; }
    public RelayCommand ExecutePaletteCommand { get; }
    public RelayCommand ToggleThemeCommand { get; }
    public RelayCommand ToggleWriteModeCommand { get; }
    public RelayCommand SelectFirstPaletteItemCommand { get; }

    public bool IsWriteEnabled => _safety.Guard.IsEnabled;
    public string WriteModeText => IsWriteEnabled ? "ЗАПИСЬ" : "ЧТЕНИЕ";
    public string AuditPath => _safety.Audit.FilePath;

    public string WriteModeTip => IsWriteEnabled
        ? "Запись разрешена. Нажмите, чтобы вернуться в режим только чтения.\n\nАудит: " + AuditPath
        : "Только чтение: изменяющие действия заблокированы.\nНажмите, чтобы разрешить запись" +
          (IsDemo ? " (демо)." : " в LIVE-сервер (потребуется подтверждение).") +
          "\n\nАудит: " + AuditPath;

    public NavItem? SelectedNav
    {
        get => _selectedNav;
        set
        {
            if (SetProperty(ref _selectedNav, value) && value is not null)
            {
                CurrentPage = value.Page;
                EnsurePageInitialized(value.Key);
            }
        }
    }

    public object? CurrentPage
    {
        get => _currentPage;
        private set => SetProperty(ref _currentPage, value);
    }

    public bool IsPaletteOpen
    {
        get => _isPaletteOpen;
        private set
        {
            if (SetProperty(ref _isPaletteOpen, value))
            {
                if (!value)
                {
                    _paletteCts?.Cancel();
                }
            }
        }
    }

    public string PaletteQuery
    {
        get => _paletteQuery;
        set
        {
            if (SetProperty(ref _paletteQuery, value))
            {
                PaletteSelectedIndex = 0;
                _ = RefreshPaletteAsync(value);
            }
        }
    }

    public PaletteItem? SelectedPaletteItem
    {
        get => _selectedPaletteItem;
        set
        {
            if (SetProperty(ref _selectedPaletteItem, value))
            {
                ExecutePaletteCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public int PaletteSelectedIndex
    {
        get => _paletteSelectedIndex;
        set => SetProperty(ref _paletteSelectedIndex, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public string ServerName
    {
        get => _serverName;
        private set => SetProperty(ref _serverName, value);
    }

    public string ServerVersion
    {
        get => _serverVersion;
        private set => SetProperty(ref _serverVersion, value);
    }

    public string ServerMeta
    {
        get => _serverMeta;
        private set => SetProperty(ref _serverMeta, value);
    }

    public string ServerDescription
    {
        get => _serverDescription;
        private set => SetProperty(ref _serverDescription, value);
    }

    public string CurrentUser
    {
        get => _currentUser;
        private set => SetProperty(ref _currentUser, value);
    }

    public bool IsDemo
    {
        get => _isDemo;
        private set
        {
            if (SetProperty(ref _isDemo, value))
            {
                OnPropertyChanged(nameof(ConnectionBadge));
            }
        }
    }

    public bool IsDark
    {
        get => _isDark;
        set
        {
            if (SetProperty(ref _isDark, value))
            {
                App.ApplyTheme(value);
            }
        }
    }

    public bool IsConnecting
    {
        get => _isConnecting;
        private set
        {
            if (SetProperty(ref _isConnecting, value))
            {
                ConnectCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string ConnectionStatus
    {
        get => _connectionStatus;
        private set => SetProperty(ref _connectionStatus, value);
    }

    public string ConnectionBadge => IsDemo ? "DEMO" : "LIVE";

    public async Task InitializeAsync()
    {
        await UseSessionAsync(new DemoPiSession()).ConfigureAwait(true);
    }

    private async Task ConnectAsync()
    {
        var request = _dialogs.ShowConnectDialog();
        if (request is null)
        {
            return;
        }

        if (request.Demo)
        {
            await UseSessionAsync(new DemoPiSession()).ConfigureAwait(true);
            return;
        }

        if (string.IsNullOrWhiteSpace(request.ServerName))
        {
            _dialogs.ShowError("Подключение", "Укажите имя PI Data Archive.");
            return;
        }

        _connectCts?.Cancel();
        var cts = new CancellationTokenSource();
        _connectCts = cts;
        IsConnecting = true;
        ConnectionStatus = $"Подключение к {request.ServerName}…";

        var session = new AfSdkSession(request.ServerName!, request.UserName, request.Password, request.AuthMode);
        try
        {
            var stopwatch = Stopwatch.StartNew();
            await session.ConnectAsync(cts.Token).ConfigureAwait(true);
            stopwatch.Stop();
            await UseSessionAsync(session).ConfigureAwait(true);
            ConnectionStatus = $"Подключено за {stopwatch.Elapsed.TotalSeconds:0.0} с";
        }
        catch (OperationCanceledException)
        {
            await session.DisposeAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            await session.DisposeAsync().ConfigureAwait(true);
            ConnectionStatus = "Ошибка подключения";
            _dialogs.ShowError("Не удалось подключиться", ex.Message);
        }
        finally
        {
            IsConnecting = false;
        }
    }

    public async Task UseSessionAsync(IPiSession session)
    {
        var previous = _session;
        _session = session;
        _securityInitialized = false;
        _bulkInitialized = false;

        try
        {
            if (!session.IsConnected)
            {
                await session.ConnectAsync().ConfigureAwait(true);
            }

            var info = session.Info;
            ServerName = info.Name;
            ServerVersion = info.VersionText;
            ServerDescription = info.Description;
            CurrentUser = info.CurrentUser ?? "";
            IsDemo = info.IsDemo;
            _safety.Guard.SetContext(!info.IsDemo);
            _safety.Audit.ServerName = info.Name;
            _safety.Audit.UserName = info.CurrentUser ?? "";
            _safety.Audit.Log("session.connect", info.Name, $"mode={info.ConnectionMode}; write={_safety.Guard.IsEnabled}");
            var collectiveText = info.CollectiveSummary is { } summary ? $" · {summary}" : "";
            ServerMeta = (info.PointCount is { } count
                ? $"{RussianPlural.Of((int)Math.Min(count, int.MaxValue), "тег", "тега", "тегов")} · {info.ConnectionMode} · {info.ServerTime:dd.MM.yyyy HH:mm}"
                : $"{info.ConnectionMode} · {info.ServerTime:dd.MM.yyyy HH:mm}") + collectiveText;
            StatusMessage = $"Подключено: {info.Name} ({info.ConnectionMode}) · " +
                            (_safety.Guard.IsEnabled ? "запись разрешена" : "режим только чтения");
            if (info.CollectiveSummary is { } collective)
            {
                StatusMessage += $" · {collective}";
            }

            if (_safety.Audit.LastError is { } auditError)
            {
                StatusMessage += " · аудит недоступен: " + auditError;
            }

            OnPropertyChanged(nameof(WriteModeText));
            OnPropertyChanged(nameof(WriteModeTip));

            await _tags.InitializeAsync(session).ConfigureAwait(true);
            await _values.InitializeAsync(session).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("Не удалось инициализировать сессию", ex.Message);
        }

        if (previous is not null && !ReferenceEquals(previous, session))
        {
            try
            {
                await previous.DisposeAsync().ConfigureAwait(true);
            }
            catch
            {
                // Old session is gone anyway.
            }
        }
    }

    private void EnsurePageInitialized(string key)
    {
        if (_session is null)
        {
            return;
        }

        if (key == "security" && !_securityInitialized)
        {
            _securityInitialized = true;
            _ = InitializeSecurityAsync();
        }
        else if (key == "bulk" && !_bulkInitialized)
        {
            _bulkInitialized = true;
            _ = InitializeBulkAsync();
        }
    }

    private async Task InitializeSecurityAsync()
    {
        try
        {
            if (_session is not null)
            {
                await _security.InitializeAsync(_session).ConfigureAwait(true);
            }
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("Безопасность", ex.Message);
        }
    }

    private async Task InitializeBulkAsync()
    {
        try
        {
            if (_session is not null)
            {
                await _bulk.InitializeAsync(_session).ConfigureAwait(true);
            }
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("Массовые операции", ex.Message);
        }
    }

    private void OpenValues(string pointName)
    {
        NavigateTo("values");
        _values.SelectPoint(pointName);
    }

    private void OpenBulk(IReadOnlyList<PiPointSummary> points)
    {
        NavigateTo("bulk");
        _bulk.OpenWithSelection(points);
    }

    private void NavigateTo(string key)
    {
        var nav = NavigationItems.FirstOrDefault(n => n.Key == key);
        if (nav is not null)
        {
            SelectedNav = nav;
        }
    }

    public void NavigateToPage(string key) => NavigateTo(key);

    private void OpenPalette()
    {
        PaletteQuery = "";
        PaletteItems.Clear();
        foreach (var nav in NavigationItems)
        {
            PaletteItems.Add(new PaletteItem(nav.Title, nav.Subtitle, "page", PageKey: nav.Key));
        }

        SelectedPaletteItem = PaletteItems.FirstOrDefault();
        IsPaletteOpen = true;
    }

    private async Task RefreshPaletteAsync(string query)
    {
        _paletteCts?.Cancel();
        var cts = new CancellationTokenSource();
        _paletteCts = cts;

        var items = new List<PaletteItem>();
        foreach (var nav in NavigationItems.Where(n =>
                     string.IsNullOrWhiteSpace(query) ||
                     n.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                     n.Subtitle.Contains(query, StringComparison.OrdinalIgnoreCase)))
        {
            items.Add(new PaletteItem(nav.Title, nav.Subtitle, "page", PageKey: nav.Key));
        }

        if (!string.IsNullOrWhiteSpace(query) && query.Trim().Length >= 1 && _session is not null)
        {
            try
            {
                await Task.Delay(220, cts.Token).ConfigureAwait(true);
                var points = await _session.QueryPointsAsync(new PointQuery { Text = query.Trim(), MaxResults = 8 }, cts.Token)
                    .ConfigureAwait(true);
                foreach (var point in points)
                {
                    items.Add(new PaletteItem(point.Name, point.Descriptor, "tag", TagName: point.Name));
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch
            {
                // Palette search is best effort.
            }
        }

        if (cts.IsCancellationRequested)
        {
            return;
        }

        PaletteItems.Clear();
        foreach (var item in items)
        {
            PaletteItems.Add(item);
        }

        SelectedPaletteItem = PaletteItems.FirstOrDefault();
        PaletteSelectedIndex = 0;
    }

    private void ExecutePalette()
    {
        var item = SelectedPaletteItem ?? PaletteItems.FirstOrDefault();
        if (item is null)
        {
            return;
        }

        IsPaletteOpen = false;
        if (item.Kind == "tag" && item.TagName is not null)
        {
            OpenValues(item.TagName);
        }
        else if (item.PageKey is not null)
        {
            NavigateTo(item.PageKey);
        }
    }

    private void ToggleWriteMode()
    {
        if (_safety.Guard.IsEnabled)
        {
            _safety.Guard.SetEnabled(false);
            _safety.Audit.Log("mode.readonly", ServerName, "write disabled by user");
            StatusMessage = "Режим только чтения — изменения заблокированы";
            return;
        }

        if (!IsDemo)
        {
            if (!_dialogs.Confirm("Включить запись в LIVE-сервер?",
                    $"Сервер: {ServerName}\nПользователь: {(string.IsNullOrWhiteSpace(CurrentUser) ? "неизвестен" : CurrentUser)}\n\n" +
                    "Все изменения (атрибуты тегов, значения, создание точек, идентичности и mapping) " +
                    "будут реально применены в PI Data Archive и не откатываются программой.\n\n" +
                    "Действия записываются в аудит-лог. Включайте запись только если понимаете последствия."))
            {
                return;
            }
        }

        _safety.Guard.SetEnabled(true);
        _safety.Audit.Log("mode.write", ServerName, IsDemo ? "demo write enabled" : "live write enabled by user");
        StatusMessage = IsDemo ? "Запись разрешена (демо)" : "Запись разрешена — будьте внимательны";
    }

    private void SetStatus(string message) => StatusMessage = message;

    private void ShowError(Exception ex) => _dialogs.ShowError("Ошибка", ex.Message);

    public async ValueTask DisposeAsync()
    {
        _connectCts?.Cancel();
        _paletteCts?.Cancel();
        _safety.Audit.Dispose();
        if (_session is not null)
        {
            await _session.DisposeAsync().ConfigureAwait(false);
            _session = null;
        }
    }
}
