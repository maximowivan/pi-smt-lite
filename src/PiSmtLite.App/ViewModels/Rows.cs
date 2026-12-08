using System.Globalization;
using PiSmtLite.Core.Models;
using PiSmtLite.Core.Services;

namespace PiSmtLite.App.ViewModels;

/// <summary>One editable attribute row inside the point details panel.</summary>
public sealed class AttributeRow : Infrastructure.ObservableObject
{
    private string _value = "";
    private bool _boolValue;
    private bool _isModified;
    private string? _validationError;

    public AttributeRow(AttributeDefinition definition, object? rawValue)
    {
        Definition = definition;
        Reset(rawValue);
    }

    public AttributeDefinition Definition { get; }
    public string Name => Definition.Name;
    public string Label => Definition.Label;
    public string Group => Definition.Group;
    public string? Description => Definition.Description;
    public int GroupOrder => Definition.Group switch
    {
        "Основные" => 0,
        "Сжатие и сбор" => 1,
        "Шкала и точность" => 2,
        "Метаданные" => 3,
        _ => 4,
    };
    public bool IsEditable => Definition.Editable;
    public AttributeKind Kind => Definition.Kind;
    public bool IsBoolean => Kind == AttributeKind.Boolean;
    public bool IsNumeric => Kind is AttributeKind.Integer or AttributeKind.Number;
    public bool IsTextEditor => IsEditable && !IsBoolean;
    public bool IsReadOnlyText => !IsEditable && !IsBoolean;

    public string Value
    {
        get => _value;
        set
        {
            if (_value == value)
            {
                return;
            }

            _value = value;
            OnPropertyChanged();
            UpdateBoolFromValue();
            Validate();
            UpdateModified();
        }
    }

    public bool BoolValue
    {
        get => _boolValue;
        set
        {
            if (_boolValue == value)
            {
                return;
            }

            _boolValue = value;
            OnPropertyChanged();
            Value = value ? "Да" : "Нет";
        }
    }

    public bool IsModified
    {
        get => _isModified;
        private set => SetProperty(ref _isModified, value);
    }

    public string? ValidationError
    {
        get => _validationError;
        private set
        {
            if (SetProperty(ref _validationError, value))
            {
                OnPropertyChanged(nameof(HasValidationError));
            }
        }
    }

    public bool HasValidationError => !string.IsNullOrEmpty(ValidationError);

    public void Reset(object? rawValue)
    {
        OriginalText = AttributeCatalog.FormatValue(rawValue);
        _value = OriginalText;
        _boolValue = rawValue is bool b
            ? b
            : string.Equals(OriginalText, "Да", StringComparison.OrdinalIgnoreCase) ||
              string.Equals(OriginalText, "true", StringComparison.OrdinalIgnoreCase);
        _isModified = false;
        ValidationError = null;
        OnPropertyChanged(nameof(Value));
        OnPropertyChanged(nameof(BoolValue));
        OnPropertyChanged(nameof(IsModified));
    }

    private void UpdateBoolFromValue()
    {
        if (!IsBoolean)
        {
            return;
        }

        var flag = string.Equals(_value, "Да", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(_value, "true", StringComparison.OrdinalIgnoreCase) ||
                   _value == "1";
        if (flag != _boolValue)
        {
            _boolValue = flag;
            OnPropertyChanged(nameof(BoolValue));
        }
    }

    private void Validate()
    {
        if (!IsEditable)
        {
            ValidationError = null;
            return;
        }

        if (AttributeCatalog.TryConvert(Definition, _value, out _, out var error))
        {
            ValidationError = null;
        }
        else
        {
            ValidationError = error;
        }
    }

    private void UpdateModified()
    {
        IsModified = !string.Equals(_value, OriginalText, StringComparison.Ordinal);
    }

    public string OriginalText { get; private set; } = "";
}

/// <summary>Attribute checkbox inside bulk edit plans.</summary>
public sealed class BulkChangeRow : Infrastructure.ObservableObject
{
    private bool _enabled;
    private string _value = "";
    private bool _boolValue;

    public BulkChangeRow(AttributeDefinition definition)
    {
        Definition = definition;
    }

    public AttributeDefinition Definition { get; }
    public string Name => Definition.Name;
    public string Label => Definition.Label;
    public string Group => Definition.Group;
    public bool IsBoolean => Definition.Kind == AttributeKind.Boolean;

    public bool Enabled
    {
        get => _enabled;
        set => SetProperty(ref _enabled, value);
    }

    public string Value
    {
        get => _value;
        set
        {
            if (SetProperty(ref _value, value))
            {
                if (IsBoolean)
                {
                    var flag = string.Equals(value, "Да", StringComparison.OrdinalIgnoreCase);
                    if (flag != _boolValue)
                    {
                        _boolValue = flag;
                        OnPropertyChanged(nameof(BoolValue));
                    }
                }
            }
        }
    }

    public bool BoolValue
    {
        get => _boolValue;
        set
        {
            if (SetProperty(ref _boolValue, value))
            {
                _value = value ? "Да" : "Нет";
                OnPropertyChanged(nameof(Value));
            }
        }
    }

    public string Hint => Definition.Description ?? "";
}

public sealed class BulkPointRow : Infrastructure.ObservableObject
{
    private bool _isSelected = true;

    public BulkPointRow(PiPointSummary point)
    {
        Point = point;
    }

    public PiPointSummary Point { get; }

    public string Name => Point.Name;
    public string PointType => Point.PointType;
    public string Descriptor => Point.Descriptor;
    public string EngUnits => Point.EngUnits;

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }
}

public readonly record struct RangeOption(string Label, TimeSpan? Duration)
{
    public bool IsCustom => Duration is null;
    public override string ToString() => Label;
}
