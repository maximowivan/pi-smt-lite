using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using PiSmtLite.App.Infrastructure;
using PiSmtLite.App.Services;
using PiSmtLite.Core.Models;
using PiSmtLite.Core.Services;

namespace PiSmtLite.App.ViewModels;

public sealed class BulkViewModel : ObservableObject
{
    private static readonly string[] EditableAttributes =
    {
        "Descriptor", "EngUnits", "Compressing", "Step", "Zero", "Span", "DisplayDigits",
        "ExcDev", "CompDev", "ExcMin", "ExcMax", "InstrumentTag", "SourceTag",
        "Location1", "Location2", "Location3", "Location4", "Location5",
    };

    private readonly IDialogService _dialogs;
    private readonly Func<IPiSession?> _session;
    private readonly SafetyContext _safety;
    private readonly Action<string> _setStatus;

    private CancellationTokenSource? _bulkCts;
    private int _selectedTabIndex;
    private string _searchText = "";
    private string _resultSummary = "Выполните поиск, чтобы выбрать теги";
    private bool _isBusy;
    private string _busyText = "";
    private double _progressValue;
    private string _progressText = "";
    private string _lastResult = "";
    private string _namesText = "";
    private string _prefix = "NEW:";
    private int _startNumber = 1;
    private int _endNumber = 10;
    private string _suffix = ".TELEMETRY";
    private int _digits = 4;
    private string _sourceTemplate = "";
    private string _selectedPointType = "Float32";
    private string _newDescriptor = "Создано в PI SMT Lite";
    private string _newEngUnits = "";
    private string _newSpan = "100";
    private bool _newCompressing = true;

    private bool _backupBeforeChange = true;

    public BulkViewModel(IDialogService dialogs, Func<IPiSession?> sessionProvider, SafetyContext safety, Action<string> setStatus)
    {
        _dialogs = dialogs;
        _session = sessionProvider;
        _safety = safety;
        _setStatus = setStatus;

        _safety.Guard.Changed += (_, _) =>
        {
            OnPropertyChanged(nameof(IsWriteEnabled));
            RaiseCommandStates();
        };

        foreach (var name in EditableAttributes)
        {
            Changes.Add(new BulkChangeRow(AttributeCatalog.Describe(name)));
        }

        foreach (var row in Changes)
        {
            row.PropertyChanged += OnChangeRowChanged;
        }

        SearchCommand = new AsyncRelayCommand(SearchAsync, () => !IsBusy, ShowError);
        SelectAllCommand = new RelayCommand(() => SetAllSelected(true), () => Candidates.Count > 0);
        ClearSelectionCommand = new RelayCommand(() => SetAllSelected(false), () => Candidates.Count > 0);
        ApplyCommand = new AsyncRelayCommand(ApplyAsync, CanApply, ShowError);
        CancelCommand = new RelayCommand(() => _bulkCts?.Cancel(), () => IsBusy);
        GenerateNamesCommand = new RelayCommand(GenerateNames);
        CreatePointsCommand = new AsyncRelayCommand(CreatePointsAsync, CanCreate, ShowError);
    }

    public ObservableCollection<BulkPointRow> Candidates { get; } = new();
    public ObservableCollection<BulkChangeRow> Changes { get; } = new();
    public ObservableCollection<string> LogLines { get; } = new();
    public ObservableCollection<string> PointTypes { get; } = new() { "Float32", "Float64", "Int32", "Int16", "Digital", "String" };

    public AsyncRelayCommand SearchCommand { get; }
    public RelayCommand SelectAllCommand { get; }
    public RelayCommand ClearSelectionCommand { get; }
    public AsyncRelayCommand ApplyCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand GenerateNamesCommand { get; }
    public AsyncRelayCommand CreatePointsCommand { get; }

    public int SelectedTabIndex
    {
        get => _selectedTabIndex;
        set => SetProperty(ref _selectedTabIndex, value);
    }

    public string SearchText
    {
        get => _searchText;
        set => SetProperty(ref _searchText, value);
    }

    public string ResultSummary
    {
        get => _resultSummary;
        private set => SetProperty(ref _resultSummary, value);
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

    public string BusyText
    {
        get => _busyText;
        private set => SetProperty(ref _busyText, value);
    }

    public double ProgressValue
    {
        get => _progressValue;
        private set => SetProperty(ref _progressValue, value);
    }

    public string ProgressText
    {
        get => _progressText;
        private set => SetProperty(ref _progressText, value);
    }

    public string LastResult
    {
        get => _lastResult;
        private set => SetProperty(ref _lastResult, value);
    }

    public string NamesText
    {
        get => _namesText;
        set
        {
            if (SetProperty(ref _namesText, value))
            {
                OnPropertyChanged(nameof(NamesCount));
                CreatePointsCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string Prefix
    {
        get => _prefix;
        set => SetProperty(ref _prefix, value);
    }

    public int StartNumber
    {
        get => _startNumber;
        set => SetProperty(ref _startNumber, value);
    }

    public int EndNumber
    {
        get => _endNumber;
        set => SetProperty(ref _endNumber, value);
    }

    public string Suffix
    {
        get => _suffix;
        set => SetProperty(ref _suffix, value);
    }

    public int Digits
    {
        get => _digits;
        set => SetProperty(ref _digits, value);
    }

    public string SourceTemplate
    {
        get => _sourceTemplate;
        set => SetProperty(ref _sourceTemplate, value);
    }

    public string SelectedPointType
    {
        get => _selectedPointType;
        set => SetProperty(ref _selectedPointType, value);
    }

    public string NewDescriptor
    {
        get => _newDescriptor;
        set => SetProperty(ref _newDescriptor, value);
    }

    public string NewEngUnits
    {
        get => _newEngUnits;
        set => SetProperty(ref _newEngUnits, value);
    }

    public string NewSpan
    {
        get => _newSpan;
        set => SetProperty(ref _newSpan, value);
    }

    public bool NewCompressing
    {
        get => _newCompressing;
        set => SetProperty(ref _newCompressing, value);
    }

    public int SelectedCount => Candidates.Count(c => c.IsSelected);
    public int CandidatesCount => Candidates.Count;
    public int ActiveChangesCount => Changes.Count(c => c.Enabled);
    public int NamesCount => ParseNames().Count;
    public bool IsWriteEnabled => _safety.Guard.IsEnabled;

    public bool BackupBeforeChange
    {
        get => _backupBeforeChange;
        set => SetProperty(ref _backupBeforeChange, value);
    }

    public string SelectionText => $"Выбрано {SelectedCount} из {CandidatesCount}";
    public string ChangePlanText => ActiveChangesCount == 0
        ? "Отметьте атрибуты, которые нужно изменить"
        : $"{ActiveChangesCount} атрибутов × {SelectedCount} тегов";

    public async Task InitializeAsync(IPiSession session)
    {
        Candidates.Clear();
        LogLines.Clear();
        LastResult = "";
        ResultSummary = "Выполните поиск, чтобы выбрать теги";
        ProgressValue = 0;
        ProgressText = "";
        SearchText = "";
        await SearchAsync().ConfigureAwait(true);
    }

    public void OpenWithSelection(IReadOnlyList<PiPointSummary> points)
    {
        Candidates.Clear();
        foreach (var point in points)
        {
            var row = new BulkPointRow(point) { IsSelected = true };
            row.PropertyChanged += OnPointRowChanged;
            Candidates.Add(row);
        }

        ResultSummary = $"Получено {points.Count} тегов из проводника";
        UpdateCounts();
    }

    private async Task SearchAsync()
    {
        var session = _session();
        if (session is null)
        {
            return;
        }

        IsBusy = true;
        BusyText = "Поиск тегов…";
        try
        {
            var points = await session.QueryPointsAsync(new PointQuery { Text = SearchText, MaxResults = 500 }).ConfigureAwait(true);
            Candidates.Clear();
            foreach (var point in points)
            {
                var row = new BulkPointRow(point) { IsSelected = true };
                row.PropertyChanged += OnPointRowChanged;
                Candidates.Add(row);
            }

            ResultSummary = points.Count == 0
                ? "Ничего не найдено"
                : $"{RussianPlural.Of(points.Count, "тег", "тега", "тегов")} (лимит 500) · по умолчанию выбраны все";
            UpdateCounts();
        }
        finally
        {
            IsBusy = false;
            BusyText = "";
        }
    }

    private void OnPointRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(BulkPointRow.IsSelected))
        {
            UpdateCounts();
        }
    }

    private void OnChangeRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(BulkChangeRow.Enabled) or nameof(BulkChangeRow.Value))
        {
            UpdateCounts();
        }
    }

    private void UpdateCounts()
    {
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(CandidatesCount));
        OnPropertyChanged(nameof(ActiveChangesCount));
        OnPropertyChanged(nameof(SelectionText));
        OnPropertyChanged(nameof(ChangePlanText));
        ApplyCommand.RaiseCanExecuteChanged();
        SelectAllCommand.RaiseCanExecuteChanged();
        ClearSelectionCommand.RaiseCanExecuteChanged();
    }

    private void SetAllSelected(bool selected)
    {
        foreach (var row in Candidates)
        {
            row.IsSelected = selected;
        }

        UpdateCounts();
    }

    private bool CanApply() => !IsBusy && IsWriteEnabled && SelectedCount > 0 && ActiveChangesCount > 0;

    private async Task ApplyAsync()
    {
        var session = _session();
        if (session is null)
        {
            return;
        }

        if (!_safety.Guard.IsEnabled)
        {
            _dialogs.ShowError("Режим только чтения",
                "Запись выключена. Нажмите «ЧТЕНИЕ» в заголовке окна, чтобы включить режим записи.");
            return;
        }

        var active = Changes.Where(c => c.Enabled).ToList();
        var changes = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var change in active)
        {
            if (!AttributeCatalog.TryConvert(change.Definition, change.Value, out _, out var error))
            {
                _dialogs.ShowError("Проверьте значения", $"{change.Label}: {error}");
                return;
            }

            changes[change.Name] = change.Value;
        }

        var selected = Candidates.Where(c => c.IsSelected).Select(c => c.Point).ToList();
        var dangerous = active.Where(a => AttributeCatalog.IsDangerous(a.Definition)).ToList();
        var warning = dangerous.Count == 0
            ? ""
            : "\n\nВНИМАНИЕ: затрагиваются атрибуты, влияющие на сбор данных:\n" +
              string.Join("\n", dangerous.Select(a => $"• {a.Label} — {AttributeCatalog.DangerReason(a.Definition)}"));

        if (!_dialogs.Confirm("Массовое изменение",
                $"Изменить {changes.Count} атрибутов у {selected.Count} тегов?\n\n" +
                string.Join("\n", active.Select(a => $"• {a.Label} → {a.Value}")) + warning +
                "\n\nИзменения будут записаны в PI-сервер и не откатываются программой."))
        {
            return;
        }

        if (BackupBeforeChange && selected.Count > 200 &&
            !_dialogs.Confirm("Резервная копия",
                $"Перед изменением будет снята копия атрибутов {selected.Count} тегов.\n" +
                "Это может занять время (запрос на каждый тег). Продолжить?"))
        {
            return;
        }

        _bulkCts = new CancellationTokenSource();
        IsBusy = true;
        BusyText = "Массовое изменение…";
        ProgressValue = 0;
        ProgressText = "";
        LogLines.Clear();

        try
        {
            string? backupPath = null;
            if (BackupBeforeChange)
            {
                BusyText = "Резервная копия…";
                var backupProgress = new Progress<BulkProgress>(p =>
                {
                    ProgressValue = p.Percent;
                    ProgressText = p.Total == 0 ? "Бэкап…" : $"{p.Done} / {p.Total} · {p.CurrentPoint}";
                });

                try
                {
                    backupPath = await BackupService.BackupAttributesAsync(
                        session,
                        selected.Select(p => p.Name).ToList(),
                        backupProgress,
                        _bulkCts.Token).ConfigureAwait(true);

                    LogLines.Add("Резервная копия: " + backupPath);
                    _setStatus("Резервная копия: " + Path.GetFileName(backupPath));
                    _safety.Audit.Log("backup.attributes", $"{selected.Count} points", backupPath);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _safety.Audit.Log("backup.failed", $"{selected.Count} points", ex.Message);
                    if (!_dialogs.Confirm("Бэкап не удался",
                            $"Не удалось снять резервную копию:\n{ex.Message}\n\nПродолжить массовое изменение без копии?"))
                    {
                        LastResult = "Отменено: нет резервной копии";
                        LogLines.Add(LastResult);
                        return;
                    }
                }

                ProgressValue = 0;
                ProgressText = "";
                BusyText = "Массовое изменение…";
            }

            var progress = new Progress<BulkProgress>(p =>
            {
                ProgressValue = p.Percent;
                ProgressText = p.Total == 0 ? "" : $"{p.Done} / {p.Total} · {p.CurrentPoint}";
            });

            var result = await session.BulkEditAsync(selected.Select(p => p.Name).ToList(), changes, progress, _bulkCts.Token)
                .ConfigureAwait(true);

            LastResult = result.Summary;
            LogLines.Add(result.Summary);
            _safety.Audit.Log("bulk.update",
                $"{selected.Count} points",
                $"changes={string.Join(", ", active.Select(a => $"{a.Name}={a.Value}"))}; backup={backupPath ?? "none"}");
            foreach (var error in result.Errors.Take(200))
            {
                LogLines.Add("✗ " + error);
            }

            ProgressValue = 100;
            _setStatus(result.Summary);
            // Refresh visible rows so renamed descriptors show up immediately.
            foreach (var row in Candidates)
            {
                if (row.IsSelected && changes.TryGetValue("Descriptor", out var descriptor))
                {
                    row.Point.Descriptor = descriptor ?? row.Point.Descriptor;
                }

                if (row.IsSelected && changes.TryGetValue("EngUnits", out var units))
                {
                    row.Point.EngUnits = units ?? row.Point.EngUnits;
                }
            }
        }
        catch (OperationCanceledException)
        {
            LastResult = "Операция отменена";
            LogLines.Add(LastResult);
        }
        catch (Exception ex)
        {
            LastResult = "Ошибка: " + ex.Message;
            LogLines.Add(LastResult);
            _safety.Audit.Log("bulk.update.failed", $"{selected.Count} points", ex.Message);
            _dialogs.ShowError("Массовое изменение", ex.Message);
        }
        finally
        {
            IsBusy = false;
            BusyText = "";
            _bulkCts?.Dispose();
            _bulkCts = null;
        }
    }

    private List<string> ParseNames()
    {
        return NamesText
            .Split(new[] { '\r', '\n', ';', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(500)
            .ToList();
    }

    private void GenerateNames()
    {
        var count = Math.Abs(EndNumber - StartNumber) + 1;
        if (count > 500)
        {
            _dialogs.ShowError("Генератор имён", "Максимум 500 имён за раз.");
            return;
        }

        var direction = EndNumber >= StartNumber ? 1 : -1;
        var names = new List<string>();
        for (var i = 0; i < count; i++)
        {
            names.Add($"{Prefix}{ (StartNumber + i * direction).ToString("D" + Math.Clamp(Digits, 1, 8), CultureInfo.InvariantCulture) }{Suffix}");
        }

        NamesText = string.Join(Environment.NewLine, names);
    }

    private bool CanCreate()
    {
        return !IsBusy && IsWriteEnabled && NamesCount > 0;
    }

    private async Task CreatePointsAsync()
    {
        var session = _session();
        if (session is null)
        {
            return;
        }

        if (!_safety.Guard.IsEnabled)
        {
            _dialogs.ShowError("Режим только чтения",
                "Запись выключена. Нажмите «ЧТЕНИЕ» в заголовке окна, чтобы включить режим записи.");
            return;
        }

        var names = ParseNames();
        if (names.Count == 0)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(NewSpan) && !double.TryParse(NewSpan.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out _))
        {
            _dialogs.ShowError("Создание точек", "Span должен быть числом.");
            return;
        }

        var attributes = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["PointType"] = SelectedPointType,
            ["Descriptor"] = NewDescriptor,
            ["EngUnits"] = NewEngUnits,
            ["Compressing"] = NewCompressing ? "Да" : "Нет",
        };

        if (!string.IsNullOrWhiteSpace(NewSpan))
        {
            attributes["Span"] = NewSpan;
        }

        if (!_dialogs.Confirm("Создание точек",
                $"Создать {names.Count} точек на сервере?\n\nПервые: {string.Join(", ", names.Take(3))}" +
                (names.Count > 3 ? "…" : "")))
        {
            return;
        }

        _bulkCts = new CancellationTokenSource();
        IsBusy = true;
        BusyText = "Создание точек…";
        ProgressValue = 0;
        ProgressText = "";
        LogLines.Clear();

        try
        {
            var progress = new Progress<BulkProgress>(p =>
            {
                ProgressValue = p.Percent;
                ProgressText = p.Total == 0 ? "" : $"{p.Done} / {p.Total} · {p.CurrentPoint}";
            });

            var result = await session.BulkCreateAsync(new BulkCreateRequest
            {
                Names = names,
                Attributes = attributes,
                SourceTemplate = string.IsNullOrWhiteSpace(SourceTemplate) ? null : SourceTemplate.Trim(),
            }, progress, _bulkCts.Token).ConfigureAwait(true);

            LastResult = $"Создано: {result.Created.Count}, ошибок: {result.Failed.Count}";
            LogLines.Add(LastResult);
            _safety.Audit.Log("points.create", $"{result.Created.Count} points",
                $"names={string.Join(", ", result.Created.Take(50))}; failed={result.Failed.Count}; template={SourceTemplate}");
            foreach (var name in result.Created.Take(100))
            {
                LogLines.Add("✓ " + name);
            }

            foreach (var error in result.Errors.Take(200))
            {
                LogLines.Add("✗ " + error);
            }

            ProgressValue = 100;
            _setStatus(LastResult);
        }
        catch (OperationCanceledException)
        {
            LastResult = "Создание отменено";
            LogLines.Add(LastResult);
        }
        catch (Exception ex)
        {
            LastResult = "Ошибка: " + ex.Message;
            LogLines.Add(LastResult);
            _safety.Audit.Log("points.create.failed", SourceTemplate, ex.Message);
            _dialogs.ShowError("Создание точек", ex.Message);
        }
        finally
        {
            IsBusy = false;
            BusyText = "";
            _bulkCts?.Dispose();
            _bulkCts = null;
        }
    }

    private void ShowError(Exception ex)
    {
        _dialogs.ShowError("Массовые операции", ex.Message);
    }

    private void RaiseCommandStates()
    {
        SearchCommand.RaiseCanExecuteChanged();
        ApplyCommand.RaiseCanExecuteChanged();
        CancelCommand.RaiseCanExecuteChanged();
        CreatePointsCommand.RaiseCanExecuteChanged();
        SelectAllCommand.RaiseCanExecuteChanged();
        ClearSelectionCommand.RaiseCanExecuteChanged();
    }
}
