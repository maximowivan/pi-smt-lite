using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Data;
using PiSmtLite.App.Infrastructure;
using PiSmtLite.App.Services;
using PiSmtLite.Core.Models;
using PiSmtLite.Core.Services;

namespace PiSmtLite.App.ViewModels;

public sealed class TagsViewModel : ObservableObject
{
    private readonly IDialogService _dialogs;
    private readonly Func<IPiSession?> _session;
    private readonly SafetyContext _safety;
    private readonly Action<string> _setStatus;
    private readonly Action<string> _openValues;
    private readonly Action<IReadOnlyList<PiPointSummary>> _openBulk;

    private const string AllClasses = "Все классы";
    private const string AllTypes = "Все типы";

    private CancellationTokenSource? _searchCts;
    private CancellationTokenSource? _detailsCts;
    private string _searchText = "";
    private string _sourcePrefix = "";
    private string? _classFilter = AllClasses;
    private string? _typeFilter = AllTypes;
    private string _resultSummary = "Поиск ещё не выполнялся";
    private string _attributeFilter = "";
    private bool _isBusy;
    private bool _isLoadingDetails;
    private bool _isSaving;
    private string _busyText = "";
    private PiPointSummary? _selectedPoint;
    private PiPointDetails? _details;
    private PiValue? _snapshot;
    private string _detailsStatus = "";
    private IReadOnlyList<PiPointSummary> _selectedPoints = Array.Empty<PiPointSummary>();

    public TagsViewModel(
        IDialogService dialogs,
        Func<IPiSession?> sessionProvider,
        SafetyContext safety,
        Action<string> setStatus,
        Action<string> openValues,
        Action<IReadOnlyList<PiPointSummary>> openBulk)
    {
        _dialogs = dialogs;
        _session = sessionProvider;
        _safety = safety;
        _setStatus = setStatus;
        _openValues = openValues;
        _openBulk = openBulk;

        _safety.Guard.Changed += (_, _) =>
        {
            OnPropertyChanged(nameof(IsWriteEnabled));
            RaiseCommandStates();
        };

        Attributes.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasAttributes));

        AttributesView = CollectionViewSource.GetDefaultView(Attributes);
        AttributesView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(AttributeRow.Group)));
        AttributesView.SortDescriptions.Add(new SortDescription(nameof(AttributeRow.GroupOrder), ListSortDirection.Ascending));
        AttributesView.SortDescriptions.Add(new SortDescription(nameof(AttributeRow.Label), ListSortDirection.Ascending));
        AttributesView.Filter = FilterAttribute;

        SearchCommand = new AsyncRelayCommand(SearchAsync, () => !IsBusy, ShowError);
        LoadSnapshotsCommand = new AsyncRelayCommand(LoadSnapshotsAsync, () => !IsBusy && Points.Count > 0, ShowError);
        SaveCommand = new AsyncRelayCommand(SaveAsync, () => IsWriteEnabled && HasDetails && IsDirty && !IsSaving && !IsBusy, ShowError);
        RevertCommand = new RelayCommand(RevertChanges, () => IsDirty);
        ExportCommand = new RelayCommand(ExportCsv, () => Points.Count > 0);
        CopyNameCommand = new RelayCommand(CopyName, () => SelectedPoint is not null);
        OpenValuesCommand = new RelayCommand(() =>
        {
            if (SelectedPoint is not null)
            {
                _openValues(SelectedPoint.Name);
            }
        }, () => SelectedPoint is not null);
        BulkCommand = new RelayCommand(() => _openBulk(SelectedPoints.Count > 0 ? SelectedPoints : Points), () => Points.Count > 0);
        ClearFiltersCommand = new RelayCommand(() =>
        {
            SearchText = "";
            SourcePrefix = "";
            ClassFilter = AllClasses;
            TypeFilter = AllTypes;
            AttributeFilter = "";
            _ = SearchAsync();
        });
        RefreshCommand = new AsyncRelayCommand(SearchAsync, () => !IsBusy, ShowError);
    }

    public ObservableCollection<PiPointSummary> Points { get; } = new();
    public ObservableCollection<AttributeRow> Attributes { get; } = new();
    public ICollectionView AttributesView { get; }
    public ObservableCollection<string> Classes { get; } = new() { AllClasses, "classic", "base", "advanced" };
    public ObservableCollection<string> Types { get; } = new() { AllTypes, "Float32", "Float64", "Int32", "Int16", "Digital", "String", "Timestamp", "Blob" };

    public AsyncRelayCommand SearchCommand { get; }
    public AsyncRelayCommand RefreshCommand { get; }
    public AsyncRelayCommand LoadSnapshotsCommand { get; }
    public AsyncRelayCommand SaveCommand { get; }
    public RelayCommand RevertCommand { get; }
    public RelayCommand ExportCommand { get; }
    public RelayCommand CopyNameCommand { get; }
    public RelayCommand OpenValuesCommand { get; }
    public RelayCommand BulkCommand { get; }
    public RelayCommand ClearFiltersCommand { get; }

    public string SearchText
    {
        get => _searchText;
        set => SetProperty(ref _searchText, value);
    }

    public string SourcePrefix
    {
        get => _sourcePrefix;
        set => SetProperty(ref _sourcePrefix, value);
    }

    public string? ClassFilter
    {
        get => _classFilter;
        set => SetProperty(ref _classFilter, value);
    }

    public string? TypeFilter
    {
        get => _typeFilter;
        set => SetProperty(ref _typeFilter, value);
    }

    public string ResultSummary
    {
        get => _resultSummary;
        private set => SetProperty(ref _resultSummary, value);
    }

    public string AttributeFilter
    {
        get => _attributeFilter;
        set
        {
            if (SetProperty(ref _attributeFilter, value))
            {
                AttributesView.Refresh();
            }
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                RaiseCommandStates();
            }
        }
    }

    public bool IsLoadingDetails
    {
        get => _isLoadingDetails;
        private set => SetProperty(ref _isLoadingDetails, value);
    }

    public bool IsSaving
    {
        get => _isSaving;
        private set
        {
            if (SetProperty(ref _isSaving, value))
            {
                RaiseCommandStates();
            }
        }
    }

    public string BusyText
    {
        get => _busyText;
        private set => SetProperty(ref _busyText, value);
    }

    public PiPointSummary? SelectedPoint
    {
        get => _selectedPoint;
        private set
        {
            if (SetProperty(ref _selectedPoint, value))
            {
                OnPropertyChanged(nameof(HasDetails));
                OnPropertyChanged(nameof(SelectedPointTitle));
                OnPropertyChanged(nameof(SelectedPointSubtitle));
                OnPropertyChanged(nameof(SelectionSummary));
                RaiseCommandStates();
                if (value is not null)
                {
                    _ = LoadDetailsAsync(value);
                }
                else
                {
                    ClearDetails();
                }
            }
        }
    }

    public PiPointDetails? Details
    {
        get => _details;
        private set
        {
            if (SetProperty(ref _details, value))
            {
                OnPropertyChanged(nameof(HasDetails));
                OnPropertyChanged(nameof(SelectedPointTitle));
                OnPropertyChanged(nameof(SelectedPointSubtitle));
            }
        }
    }

    public PiValue? Snapshot
    {
        get => _snapshot;
        private set
        {
            if (SetProperty(ref _snapshot, value))
            {
                OnPropertyChanged(nameof(SnapshotText));
                OnPropertyChanged(nameof(SnapshotTimeText));
                OnPropertyChanged(nameof(SnapshotBadge));
            }
        }
    }

    public string SnapshotText => Snapshot is null ? "—" : $"{Snapshot.Display} {SelectedPoint?.EngUnits}".Trim();
    public string SnapshotTimeText => Snapshot is null ? "" : Snapshot.Timestamp.ToString("dd.MM.yyyy HH:mm:ss");
    public string SnapshotBadge => Snapshot is null ? "" : Snapshot.IsGood ? "GOOD" : "BAD";

    public string DetailsStatus
    {
        get => _detailsStatus;
        private set => SetProperty(ref _detailsStatus, value);
    }

    public IReadOnlyList<PiPointSummary> SelectedPoints
    {
        get => _selectedPoints;
        private set
        {
            if (SetProperty(ref _selectedPoints, value))
            {
                OnPropertyChanged(nameof(HasSelection));
                OnPropertyChanged(nameof(SelectionSummary));
                RaiseCommandStates();
            }
        }
    }

    public bool HasSelection => SelectedPoints.Count > 0;
    public bool HasDetails => Details is not null;
    public bool HasAttributes => Attributes.Count > 0;
    public bool IsWriteEnabled => _safety.Guard.IsEnabled;
    public bool IsDirty => Attributes.Any(a => a.IsModified);
    public string SelectionSummary => SelectedPoints.Count <= 1
        ? (SelectedPoint is null ? "Тег не выбран" : "")
        : $"Выбрано тегов: {SelectedPoints.Count}";

    public string SelectedPointTitle => SelectedPoint?.Name ?? Details?.Name ?? "Тег не выбран";
    public string SelectedPointSubtitle => Details is null
        ? "Выберите тег в списке, чтобы увидеть атрибуты"
        : $"{Details.PointType} · {Details.PointClass} · ID {Details.Id}";

    public async Task InitializeAsync(IPiSession session)
    {
        ClearAll();
        ResultSummary = "Загрузка тегов…";
        await SearchAsync().ConfigureAwait(true);
    }

    public void ClearAll()
    {
        _searchCts?.Cancel();
        _detailsCts?.Cancel();
        Points.Clear();
        Attributes.Clear();
        Details = null;
        SelectedPoint = null;
        Snapshot = null;
        SelectedPoints = Array.Empty<PiPointSummary>();
        ResultSummary = "Поиск ещё не выполнялся";
        DetailsStatus = "";
    }

    public void SetSelection(IReadOnlyList<PiPointSummary> points)
    {
        SelectedPoints = points;
        if (points.Count == 1)
        {
            SelectedPoint = points[0];
        }
        else
        {
            SelectedPoint = null;
        }
    }

    private async Task SearchAsync()
    {
        var session = _session();
        if (session is null)
        {
            return;
        }

        _searchCts?.Cancel();
        var cts = new CancellationTokenSource();
        _searchCts = cts;
        IsBusy = true;
        BusyText = "Поиск тегов…";
        var stopwatch = Stopwatch.StartNew();

        try
        {
            var query = new PointQuery
            {
                Text = SearchText,
                Source = string.IsNullOrWhiteSpace(SourcePrefix) ? null : SourcePrefix.Trim(),
                PointClass = string.IsNullOrWhiteSpace(ClassFilter) || ClassFilter == AllClasses ? null : ClassFilter,
                PointType = string.IsNullOrWhiteSpace(TypeFilter) || TypeFilter == AllTypes ? null : TypeFilter,
                MaxResults = 2000,
            };

            var points = await session.QueryPointsAsync(query, cts.Token).ConfigureAwait(true);
            if (cts.IsCancellationRequested)
            {
                return;
            }

            stopwatch.Stop();
            Points.Clear();
            foreach (var point in points)
            {
                Points.Add(point);
            }

            ResultSummary = points.Count == 0
                ? "Ничего не найдено"
                : $"{RussianPlural.Of(points.Count, "тег", "тега", "тегов")} за {stopwatch.Elapsed.TotalMilliseconds:0} мс" +
                  (points.Count >= 2000 ? " · лимит 2000" : "");

            _setStatus($"Теги: {points.Count} записей, {stopwatch.Elapsed.TotalMilliseconds:0} мс");
            SelectedPoints = Array.Empty<PiPointSummary>();
            SelectedPoint = null;
            RaiseCommandStates();
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer search.
        }
        finally
        {
            if (_searchCts == cts)
            {
                IsBusy = false;
                BusyText = "";
            }
        }
    }

    private async Task LoadDetailsAsync(PiPointSummary point)
    {
        var session = _session();
        if (session is null)
        {
            return;
        }

        _detailsCts?.Cancel();
        var cts = new CancellationTokenSource();
        _detailsCts = cts;
        IsLoadingDetails = true;
        DetailsStatus = $"Загрузка атрибутов {point.Name}…";

        try
        {
            var details = await session.LoadDetailsAsync(point.Name, cts.Token).ConfigureAwait(true);
            if (cts.IsCancellationRequested)
            {
                return;
            }

            ApplyDetails(details);
            Snapshot = null;

            try
            {
                Snapshot = await session.ReadSnapshotAsync(point.Name, cts.Token).ConfigureAwait(true);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                DetailsStatus = $"{Attributes.Count} атрибутов · снимок недоступен: {ex.Message}";
            }

            RaiseCommandStates();
        }
        catch (OperationCanceledException)
        {
            // Selection changed.
        }
        catch (Exception ex)
        {
            DetailsStatus = "Не удалось загрузить атрибуты";
            _dialogs.ShowError("Ошибка чтения тега", ex.Message);
        }
        finally
        {
            if (_detailsCts == cts)
            {
                IsLoadingDetails = false;
            }
        }
    }

    private void ApplyDetails(PiPointDetails details)
    {
        foreach (var row in Attributes)
        {
            row.PropertyChanged -= OnAttributeChanged;
        }

        Attributes.Clear();
        Details = details;
        foreach (var definition in details.Definitions)
        {
            details.Values.TryGetValue(definition.Name, out var raw);
            var row = new AttributeRow(definition, raw);
            row.PropertyChanged += OnAttributeChanged;
            Attributes.Add(row);
        }

        AttributesView.Refresh();
        DetailsStatus = $"{RussianPlural.Of(Attributes.Count, "атрибут", "атрибута", "атрибутов")} · {details.Name}";
        OnPropertyChanged(nameof(IsDirty));
        RaiseCommandStates();
    }

    private void OnAttributeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AttributeRow.IsModified) or nameof(AttributeRow.Value) or nameof(AttributeRow.ValidationError))
        {
            OnPropertyChanged(nameof(IsDirty));
            RaiseCommandStates();
        }
    }

    private bool FilterAttribute(object item)
    {
        if (string.IsNullOrWhiteSpace(AttributeFilter))
        {
            return true;
        }

        return item is AttributeRow row &&
               (row.Label.Contains(AttributeFilter, StringComparison.OrdinalIgnoreCase) ||
                row.Name.Contains(AttributeFilter, StringComparison.OrdinalIgnoreCase) ||
                row.Group.Contains(AttributeFilter, StringComparison.OrdinalIgnoreCase));
    }

    private async Task SaveAsync()
    {
        var session = _session();
        if (session is null || Details is null)
        {
            return;
        }

        if (!_safety.Guard.IsEnabled)
        {
            _dialogs.ShowError("Режим только чтения",
                "Запись выключена. Нажмите «ЧТЕНИЕ» в заголовке окна, чтобы включить режим записи для этого сервера.");
            return;
        }

        var invalid = Attributes.FirstOrDefault(a => a.HasValidationError);
        if (invalid is not null)
        {
            _dialogs.ShowError("Проверьте значение", $"{invalid.Label}: {invalid.ValidationError}");
            return;
        }

        var changes = Attributes.Where(a => a.IsModified)
            .ToDictionary(a => a.Name, a => (string?)a.Value, StringComparer.OrdinalIgnoreCase);
        if (changes.Count == 0)
        {
            return;
        }

        var dangerous = Attributes.Where(a => a.IsModified && AttributeCatalog.IsDangerous(a.Definition)).ToList();
        if (dangerous.Count > 0 &&
            !_dialogs.Confirm("Опасные изменения",
                "Вы меняете атрибуты, влияющие на сбор данных:\n\n" +
                string.Join("\n", dangerous.Select(a => $"• {a.Label}: {a.OriginalText} → {a.Value} — {AttributeCatalog.DangerReason(a.Definition)}")) +
                "\n\nЭто может остановить регистрацию значений в архиве. Продолжить?"))
        {
            return;
        }

        var auditDetails = string.Join("; ",
            Attributes.Where(a => a.IsModified).Select(a => $"{a.Name}: {a.OriginalText} → {a.Value}"));
        var pointName = Details.Name;

        IsSaving = true;
        try
        {
            await session.SaveAttributesAsync(pointName, changes).ConfigureAwait(true);
            _setStatus($"Сохранено атрибутов: {changes.Count} · {pointName}");
            _safety.Audit.Log("point.update", pointName, auditDetails);

            var refreshed = await session.LoadDetailsAsync(pointName).ConfigureAwait(true);
            ApplyDetails(refreshed);

            if (SelectedPoint is not null)
            {
                SelectedPoint.Descriptor = refreshed.GetString("Descriptor") ?? SelectedPoint.Descriptor;
                SelectedPoint.EngUnits = refreshed.GetString("EngUnits") ?? SelectedPoint.EngUnits;
            }

            RaiseCommandStates();
        }
        catch (Exception ex)
        {
            _safety.Audit.Log("point.update.failed", pointName, ex.Message);
            _dialogs.ShowError("Не удалось сохранить", ex.Message);
        }
        finally
        {
            IsSaving = false;
        }
    }

    private void RevertChanges()
    {
        foreach (var row in Attributes.ToList())
        {
            row.Reset(row.OriginalText);
        }

        OnPropertyChanged(nameof(IsDirty));
        RaiseCommandStates();
    }

    private async Task LoadSnapshotsAsync()
    {
        var session = _session();
        if (session is null)
        {
            return;
        }

        var targets = SelectedPoints.Count > 0 ? SelectedPoints.ToList() : Points.Take(300).ToList();
        if (targets.Count == 0)
        {
            return;
        }

        IsBusy = true;
        try
        {
            for (var i = 0; i < targets.Count; i++)
            {
                BusyText = $"Снимки: {i + 1} / {targets.Count}";
                try
                {
                    var value = await session.ReadSnapshotAsync(targets[i].Name).ConfigureAwait(true);
                    targets[i].SnapshotValue = value.Display;
                    targets[i].SnapshotTime = value.Timestamp.ToString("dd.MM.yyyy HH:mm:ss");
                    targets[i].SnapshotGood = value.IsGood;
                    targets[i].SnapshotLoaded = true;
                }
                catch
                {
                    targets[i].SnapshotValue = "ошибка";
                    targets[i].SnapshotLoaded = true;
                    targets[i].SnapshotGood = false;
                }
            }

            _setStatus($"Снимки получены для {targets.Count} тегов");
        }
        finally
        {
            IsBusy = false;
            BusyText = "";
        }
    }

    private void ExportCsv()
    {
        try
        {
            var rows = SelectedPoints.Count > 0 ? SelectedPoints : Points.ToList();
            var csv = CsvUtil.ExportPoints(rows, includeSnapshot: true);
            var path = _dialogs.SaveFile($"pi-points-{DateTime.Now:yyyyMMdd-HHmm}.csv", "CSV (*.csv)|*.csv", "csv");
            if (path is null)
            {
                return;
            }

            File.WriteAllText(path, csv, new UTF8Encoding(true));
            _setStatus($"Экспортировано {rows.Count} тегов в {Path.GetFileName(path)}");
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("Ошибка экспорта", ex.Message);
        }
    }

    private void CopyName()
    {
        if (SelectedPoint is null)
        {
            return;
        }

        try
        {
            Clipboard.SetText(SelectedPoint.Name);
            _setStatus($"Скопировано: {SelectedPoint.Name}");
        }
        catch
        {
            // Clipboard can be locked by another process.
        }
    }

    private void ClearDetails()
    {
        _detailsCts?.Cancel();
        Attributes.Clear();
        Details = null;
        Snapshot = null;
        DetailsStatus = "";
        OnPropertyChanged(nameof(IsDirty));
        RaiseCommandStates();
    }

    private void ShowError(Exception ex)
    {
        _dialogs.ShowError("Ошибка", ex.Message);
    }

    private void RaiseCommandStates()
    {
        SearchCommand.RaiseCanExecuteChanged();
        RefreshCommand.RaiseCanExecuteChanged();
        LoadSnapshotsCommand.RaiseCanExecuteChanged();
        SaveCommand.RaiseCanExecuteChanged();
        RevertCommand.RaiseCanExecuteChanged();
        ExportCommand.RaiseCanExecuteChanged();
        CopyNameCommand.RaiseCanExecuteChanged();
        OpenValuesCommand.RaiseCanExecuteChanged();
        BulkCommand.RaiseCanExecuteChanged();
    }
}
