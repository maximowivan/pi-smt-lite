using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using PiSmtLite.App.Infrastructure;
using PiSmtLite.App.Services;
using PiSmtLite.Core.Models;
using PiSmtLite.Core.Services;

namespace PiSmtLite.App.ViewModels;

public sealed class ValuesViewModel : ObservableObject
{
    private readonly IDialogService _dialogs;
    private readonly Func<IPiSession?> _session;
    private readonly SafetyContext _safety;
    private readonly Action<string> _setStatus;

    private CancellationTokenSource? _loadCts;
    private string _pointSearch = "";
    private string _resultSummary = "";
    private PiPointSummary? _selectedPoint;
    private PiValue? _snapshot;
    private RangeOption _selectedRange;
    private int _selectedModeIndex;
    private string _customStart = "";
    private string _customEnd = "";
    private bool _isBusy;
    private string _busyText = "";
    private string _historySummary = "";
    private IReadOnlyList<PiValue> _chartValues = Array.Empty<PiValue>();
    private string _writeText = "";
    private int _writeModeIndex;
    private string _writeTime = "";
    private string _writeStatus = "";
    private bool _isWriting;

    public ValuesViewModel(IDialogService dialogs, Func<IPiSession?> sessionProvider, SafetyContext safety, Action<string> setStatus)
    {
        _dialogs = dialogs;
        _session = sessionProvider;
        _safety = safety;
        _setStatus = setStatus;
        _selectedRange = RangeOptions[2];

        _safety.Guard.Changed += (_, _) =>
        {
            OnPropertyChanged(nameof(IsWriteEnabled));
            RaiseCommandStates();
        };

        SearchPointsCommand = new AsyncRelayCommand(() => SearchPointsAsync(), () => !IsBusy, ShowError);
        LoadHistoryCommand = new AsyncRelayCommand(() => LoadPointDataAsync(SelectedPoint), () => SelectedPoint is not null && !IsBusy, ShowError);
        ExportCommand = new RelayCommand(ExportCsv, () => History.Count > 0);
        WriteCommand = new AsyncRelayCommand(WriteAsync,
            () => IsWriteEnabled && IsValueWriteAllowed && SelectedPoint is not null && !IsBusy && !IsWriting, ShowError);
    }

    public ObservableCollection<PiPointSummary> PickPoints { get; } = new();
    public ObservableCollection<PiValue> History { get; } = new();
    public ObservableCollection<RangeOption> RangeOptions { get; } = new()
    {
        new RangeOption("Последний час", TimeSpan.FromHours(1)),
        new RangeOption("8 часов", TimeSpan.FromHours(8)),
        new RangeOption("24 часа", TimeSpan.FromHours(24)),
        new RangeOption("7 дней", TimeSpan.FromDays(7)),
        new RangeOption("30 дней", TimeSpan.FromDays(30)),
        new RangeOption("Свой диапазон", null),
    };

    public ObservableCollection<string> ModeOptions { get; } = new() { "Plot (интерполяция)", "Recorded (архив)" };

    public AsyncRelayCommand SearchPointsCommand { get; }
    public AsyncRelayCommand LoadHistoryCommand { get; }
    public RelayCommand ExportCommand { get; }
    public AsyncRelayCommand WriteCommand { get; }

    public string PointSearch
    {
        get => _pointSearch;
        set => SetProperty(ref _pointSearch, value);
    }

    public string ResultSummary
    {
        get => _resultSummary;
        private set => SetProperty(ref _resultSummary, value);
    }

    public PiPointSummary? SelectedPoint
    {
        get => _selectedPoint;
        set
        {
            if (SetProperty(ref _selectedPoint, value))
            {
                OnPropertyChanged(nameof(HasPoint));
                OnPropertyChanged(nameof(PointTitle));
                OnPropertyChanged(nameof(PointSubtitle));
                OnPropertyChanged(nameof(ChartTitle));
                OnPropertyChanged(nameof(IsDigital));
                OnPropertyChanged(nameof(WriteHint));
                RaiseCommandStates();
                if (value is not null)
                {
                    WriteTime = DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss");
                    WriteText = "";
                    WriteStatus = "";
                    _ = LoadPointDataAsync(value);
                }
                else
                {
                    Snapshot = null;
                    History.Clear();
                    ChartValues = Array.Empty<PiValue>();
                }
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
                OnPropertyChanged(nameof(CurrentValueText));
                OnPropertyChanged(nameof(CurrentTimeText));
                OnPropertyChanged(nameof(CurrentGood));
            }
        }
    }

    public RangeOption SelectedRange
    {
        get => _selectedRange;
        set
        {
            if (SetProperty(ref _selectedRange, value))
            {
                OnPropertyChanged(nameof(IsCustomRange));
                if (!value.IsCustom && SelectedPoint is not null && !IsBusy)
                {
                    _ = LoadHistoryOnlyAsync();
                }
            }
        }
    }

    public bool IsCustomRange => SelectedRange.IsCustom;

    public int SelectedModeIndex
    {
        get => _selectedModeIndex;
        set
        {
            if (SetProperty(ref _selectedModeIndex, value) && SelectedPoint is not null && !IsBusy)
            {
                _ = LoadHistoryOnlyAsync();
            }
        }
    }

    public string CustomStart
    {
        get => _customStart;
        set => SetProperty(ref _customStart, value);
    }

    public string CustomEnd
    {
        get => _customEnd;
        set => SetProperty(ref _customEnd, value);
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

    public string HistorySummary
    {
        get => _historySummary;
        private set => SetProperty(ref _historySummary, value);
    }

    public IReadOnlyList<PiValue> ChartValues
    {
        get => _chartValues;
        private set => SetProperty(ref _chartValues, value);
    }

    public bool IsDigital => SelectedPoint?.IsDigital ?? false;
    public bool IsWriteEnabled => _safety.Guard.IsEnabled;

    /// <summary>False when connected to a collective secondary that does not accept value writes.</summary>
    public bool IsValueWriteAllowed => _session()?.Info.AllowValueWrites ?? true;

    public string CurrentValueText => Snapshot is null ? "—" : Snapshot.Display;
    public string CurrentTimeText => Snapshot is null ? "нет данных" : Snapshot.Timestamp.ToString("dd.MM.yyyy HH:mm:ss.fff");
    public string CurrentGood => Snapshot is null ? "" : Snapshot.IsGood ? "GOOD" : "BAD";
    public string PointTitle => SelectedPoint?.Name ?? "Точка не выбрана";
    public string PointSubtitle => SelectedPoint is null
        ? "Выберите точку слева или ищите по имени"
        : $"{SelectedPoint.PointType} · {SelectedPoint.EngUnits} · {SelectedPoint.DescriptorOrDash}";
    public string ChartTitle => SelectedPoint is null
        ? "Нет данных"
        : $"{SelectedPoint.Name}{(string.IsNullOrWhiteSpace(SelectedPoint.EngUnits) ? "" : $", {SelectedPoint.EngUnits}")}";
    public bool HasPoint => SelectedPoint is not null;

    public string WriteText
    {
        get => _writeText;
        set => SetProperty(ref _writeText, value);
    }

    public int WriteModeIndex
    {
        get => _writeModeIndex;
        set => SetProperty(ref _writeModeIndex, value);
    }

    public string WriteTime
    {
        get => _writeTime;
        set => SetProperty(ref _writeTime, value);
    }

    public string WriteStatus
    {
        get => _writeStatus;
        private set => SetProperty(ref _writeStatus, value);
    }

    public bool IsWriting
    {
        get => _isWriting;
        private set => SetProperty(ref _isWriting, value);
    }

    public string WriteHint => SelectedPoint is null
        ? ""
        : SelectedPoint.IsDigital
            ? "Значение Digital-точки (например RUN / STOP)"
            : SelectedPoint.PointType is "String" or "Timestamp"
                ? "Строковое значение"
                : "Число, например 42.5";

    public async Task InitializeAsync(IPiSession session)
    {
        PickPoints.Clear();
        History.Clear();
        ChartValues = Array.Empty<PiValue>();
        SelectedPoint = null;
        Snapshot = null;
        ResultSummary = "Загрузка…";
        PointSearch = "";
        OnPropertyChanged(nameof(IsValueWriteAllowed));
        RaiseCommandStates();
        await SearchPointsAsync().ConfigureAwait(true);
    }

    public void SelectPoint(string name)
    {
        var existing = PickPoints.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            SelectedPoint = existing;
            return;
        }

        PointSearch = name;
        _ = SearchPointsAsync(name);
    }

    private async Task SearchPointsAsync(string? exactName = null)
    {
        var session = _session();
        if (session is null)
        {
            return;
        }

        IsBusy = true;
        BusyText = "Поиск точек…";
        try
        {
            var query = new PointQuery { Text = exactName ?? PointSearch, MaxResults = 100 };
            var points = await session.QueryPointsAsync(query).ConfigureAwait(true);
            PickPoints.Clear();
            foreach (var point in points)
            {
                PickPoints.Add(point);
            }

            ResultSummary = points.Count == 0 ? "Ничего не найдено" : RussianPlural.Of(points.Count, "точка", "точки", "точек");
            if (points.Count > 0)
            {
                SelectedPoint = points[0];
            }
            else
            {
                SelectedPoint = null;
            }
        }
        finally
        {
            IsBusy = false;
            BusyText = "";
        }
    }

    private async Task LoadPointDataAsync(PiPointSummary? point)
    {
        if (point is null)
        {
            return;
        }

        var session = _session();
        if (session is null)
        {
            return;
        }

        _loadCts?.Cancel();
        var cts = new CancellationTokenSource();
        _loadCts = cts;
        IsBusy = true;
        BusyText = "Чтение значений…";

        try
        {
            var snapshot = await session.ReadSnapshotAsync(point.Name, cts.Token).ConfigureAwait(true);
            if (cts.IsCancellationRequested)
            {
                return;
            }

            Snapshot = snapshot;

            var range = ResolveRange();
            if (range is null)
            {
                return;
            }

            var mode = SelectedModeIndex == 0 ? HistoryMode.Plot : HistoryMode.Recorded;
            var stopwatch = Stopwatch.StartNew();
            var values = await session.ReadHistoryAsync(point.Name, range.Value.Start, range.Value.End, mode, 1200, cts.Token).ConfigureAwait(true);
            stopwatch.Stop();
            if (cts.IsCancellationRequested)
            {
                return;
            }

            ApplyHistory(values, range.Value, mode, stopwatch.Elapsed);
        }
        catch (OperationCanceledException)
        {
            // A different point or range was requested.
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("Не удалось прочитать значения", ex.Message);
        }
        finally
        {
            if (_loadCts == cts)
            {
                IsBusy = false;
                BusyText = "";
            }
        }
    }

    private async Task LoadHistoryOnlyAsync()
    {
        if (SelectedPoint is null)
        {
            return;
        }

        await LoadPointDataAsync(SelectedPoint).ConfigureAwait(true);
    }

    private void ApplyHistory(IReadOnlyList<PiValue> values, (DateTime Start, DateTime End) range, HistoryMode mode, TimeSpan elapsed)
    {
        History.Clear();
        foreach (var value in values)
        {
            History.Add(value);
        }

        ChartValues = values.ToList();
        HistorySummary = $"{RussianPlural.Of(values.Count, "значение", "значения", "значений")} · {mode} · {range.Start:dd.MM HH:mm}–{range.End:dd.MM HH:mm} · {elapsed.TotalMilliseconds:0} мс";
        _setStatus($"Значения {SelectedPoint?.Name}: {values.Count} точек за {elapsed.TotalMilliseconds:0} мс");
        ExportCommand.RaiseCanExecuteChanged();
    }

    private (DateTime Start, DateTime End)? ResolveRange()
    {
        if (!SelectedRange.IsCustom)
        {
            var rangeEnd = DateTime.Now;
            return (rangeEnd - SelectedRange.Duration!.Value, rangeEnd);
        }

        if (!TryParseTime(CustomStart, out var start) || !TryParseTime(CustomEnd, out var end))
        {
            _dialogs.ShowError("Свой диапазон", "Укажите начало и конец в формате дд.ММ.гггг чч:мм или чч:мм.");
            return null;
        }

        if (end <= start)
        {
            _dialogs.ShowError("Свой диапазон", "Конец диапазона должен быть позже начала.");
            return null;
        }

        return (start, end);
    }

    private static bool TryParseTime(string text, out DateTime value)
    {
        text = text.Trim();
        var formats = new[] { "dd.MM.yyyy HH:mm:ss", "dd.MM.yyyy HH:mm", "d.M.yyyy H:mm", "HH:mm:ss", "HH:mm" };
        if (DateTime.TryParseExact(text, formats, CultureInfo.CurrentCulture, DateTimeStyles.None, out value))
        {
            if (value.Year == 1)
            {
                var today = DateTime.Today;
                value = today.Add(value.TimeOfDay);
            }

            return true;
        }

        return DateTime.TryParse(text, CultureInfo.CurrentCulture, DateTimeStyles.None, out value);
    }

    private async Task WriteAsync()
    {
        var session = _session();
        if (session is null || SelectedPoint is null)
        {
            return;
        }

        if (!_safety.Guard.IsEnabled)
        {
            _dialogs.ShowError("Режим только чтения",
                "Запись выключена. Нажмите «ЧТЕНИЕ» в заголовке окна, чтобы включить режим записи.");
            return;
        }

        if (!IsValueWriteAllowed)
        {
            _dialogs.ShowError("Коллектив: запись значений недоступна",
                "Текущий узел PI Collective не принимает запись значений (обычно это secondary).\n" +
                "Атрибуты тегов и безопасность изменять можно — они реплицируются.\n" +
                "Для записи значений переподключитесь к primary (программа запрашивает primary при подключении).");
            return;
        }

        if (string.IsNullOrWhiteSpace(WriteText))
        {
            _dialogs.ShowError("Запись значения", "Введите значение.");
            return;
        }

        if (!DateTime.TryParse(WriteTime, CultureInfo.CurrentCulture, DateTimeStyles.None, out var timestamp))
        {
            _dialogs.ShowError("Запись значения", "Время записи должно быть в формате дд.ММ.гггг чч:мм:сс.");
            return;
        }

        var mode = WriteModeIndex == 0 ? WriteMode.Insert : WriteMode.Replace;
        if (!_dialogs.Confirm("Запись значения",
                $"Записать «{WriteText}» в {SelectedPoint.Name} на {timestamp:dd.MM.yyyy HH:mm:ss}?\n" +
                $"Режим: {mode}.\n\nЗначение попадёт в архив PI и не откатывается программой — его можно только перезаписать."))
        {
            return;
        }

        var pointName = SelectedPoint.Name;
        IsWriting = true;
        WriteStatus = "Запись…";
        try
        {
            await session.WriteValueAsync(pointName, WriteText, timestamp, mode).ConfigureAwait(true);
            WriteStatus = $"Записано в {DateTime.Now:HH:mm:ss}";
            _setStatus($"Значение записано: {pointName} = {WriteText}");
            _safety.Audit.Log("point.write", pointName, $"{WriteText} @ {timestamp:O}; mode={mode}");
            await LoadPointDataAsync(SelectedPoint).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            WriteStatus = "Ошибка записи";
            _safety.Audit.Log("point.write.failed", pointName, ex.Message);
            _dialogs.ShowError("Не удалось записать значение", ex.Message);
        }
        finally
        {
            IsWriting = false;
            RaiseCommandStates();
        }
    }

    private void ExportCsv()
    {
        if (SelectedPoint is null)
        {
            return;
        }

        try
        {
            var csv = CsvUtil.ExportValues(SelectedPoint.Name, History);
            var path = _dialogs.SaveFile($"pi-values-{SelectedPoint.Name.Replace(':', '-')}-{DateTime.Now:yyyyMMdd-HHmm}.csv",
                "CSV (*.csv)|*.csv", "csv");
            if (path is null)
            {
                return;
            }

            File.WriteAllText(path, csv, new UTF8Encoding(true));
            _setStatus($"Экспортировано {History.Count} значений в {Path.GetFileName(path)}");
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("Ошибка экспорта", ex.Message);
        }
    }

    private void ShowError(Exception ex)
    {
        _dialogs.ShowError("Ошибка", ex.Message);
    }

    private void RaiseCommandStates()
    {
        SearchPointsCommand.RaiseCanExecuteChanged();
        LoadHistoryCommand.RaiseCanExecuteChanged();
        ExportCommand.RaiseCanExecuteChanged();
        WriteCommand.RaiseCanExecuteChanged();
    }
}
