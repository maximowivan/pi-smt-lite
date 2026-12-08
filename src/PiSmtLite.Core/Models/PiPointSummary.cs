using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace PiSmtLite.Core.Models;

/// <summary>Lightweight point row shown in lists.</summary>
public sealed class PiPointSummary : INotifyPropertyChanged
{
    private string _descriptor = "";
    private string _engUnits = "";
    private string? _snapshotValue;
    private string? _snapshotTime;
    private bool _snapshotGood;
    private bool _snapshotLoaded;

    public required string Name { get; init; }
    public int Id { get; init; }
    public string PointType { get; init; } = "Float32";
    public string PointClass { get; init; } = "classic";
    public string InstrumentTag { get; init; } = "";
    public string SourceTag { get; init; } = "";

    public string Descriptor
    {
        get => _descriptor;
        set
        {
            if (_descriptor == value)
            {
                return;
            }

            _descriptor = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DisplayName));
            OnPropertyChanged(nameof(DescriptorOrDash));
        }
    }

    public string EngUnits
    {
        get => _engUnits;
        set
        {
            if (_engUnits == value)
            {
                return;
            }

            _engUnits = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SnapshotWithUnits));
            OnPropertyChanged(nameof(DescriptorOrDash));
        }
    }

    // Snapshot values are loaded on demand.
    public string? SnapshotValue
    {
        get => _snapshotValue;
        set
        {
            if (_snapshotValue == value)
            {
                return;
            }

            _snapshotValue = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SnapshotWithUnits));
            OnPropertyChanged(nameof(ValueOrDash));
        }
    }

    public string? SnapshotTime
    {
        get => _snapshotTime;
        set
        {
            if (_snapshotTime == value)
            {
                return;
            }

            _snapshotTime = value;
            OnPropertyChanged();
        }
    }

    public bool SnapshotGood
    {
        get => _snapshotGood;
        set
        {
            if (_snapshotGood == value)
            {
                return;
            }

            _snapshotGood = value;
            OnPropertyChanged();
        }
    }

    public bool SnapshotLoaded
    {
        get => _snapshotLoaded;
        set
        {
            if (_snapshotLoaded == value)
            {
                return;
            }

            _snapshotLoaded = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ValueOrDash));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public bool IsDigital => string.Equals(PointType, "Digital", StringComparison.OrdinalIgnoreCase);

    /// <summary>Source prefix before the colon, e.g. "BA" for "BA:PUMP101.RUN".</summary>
    public string Source => Name.Contains(':') ? Name[..Name.IndexOf(':')] : "";

    public string DisplayName => string.IsNullOrWhiteSpace(Descriptor) ? Name : $"{Name} — {Descriptor}";

    public string DescriptorOrDash => string.IsNullOrWhiteSpace(Descriptor) ? "—" : Descriptor;

    public string ValueOrDash => SnapshotLoaded ? (SnapshotValue ?? "—") : "—";

    public string SnapshotWithUnits => string.IsNullOrWhiteSpace(SnapshotValue) ? "—" : $"{SnapshotValue} {EngUnits}".Trim();

    public PiPointSummary CloneWithDescriptor(string descriptor, string engUnits)
    {
        return new PiPointSummary
        {
            Name = Name,
            Id = Id,
            PointType = PointType,
            PointClass = PointClass,
            InstrumentTag = InstrumentTag,
            SourceTag = SourceTag,
            Descriptor = descriptor,
            EngUnits = engUnits,
            SnapshotValue = SnapshotValue,
            SnapshotTime = SnapshotTime,
            SnapshotGood = SnapshotGood,
            SnapshotLoaded = SnapshotLoaded,
        };
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
