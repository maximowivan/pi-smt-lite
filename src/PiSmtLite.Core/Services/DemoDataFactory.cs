using System.Globalization;
using PiSmtLite.Core.Models;

namespace PiSmtLite.Core.Services;

/// <summary>Realistic synthetic PI Data Archive used for offline development and demos.</summary>
internal static class DemoDataFactory
{
    public static readonly string[] AttributeNames =
    {
        "Descriptor", "PointType", "PointClass", "EngUnits", "DigitalSet",
        "Compressing", "Step", "Zero", "Span", "DisplayDigits", "ConversionFactor",
        "ExcDev", "ExcDevPercent", "ExcMin", "ExcMax", "CompDev", "CompDevPercent", "CompMin", "CompMax",
        "Scan", "Shutdown", "InstrumentTag", "SourceTag", "Location1", "Location2", "Location3",
        "Location4", "Location5", "CreationDate", "Creator", "Changer", "ChangeDate", "Future",
    };

    private sealed record SourceProfile(
        string Source,
        string Caption,
        string Signal,
        string Units,
        double Base,
        double Span,
        double PeriodMinutes,
        string Type,
        string[]? DigitalStates,
        int Count);

    private static readonly SourceProfile[] Profiles =
    {
        new("FI", "Расход", "FLOW", "м³/ч", 120, 250, 60, "Float32", null, 140),
        new("TI", "Температура", "TEMP", "°C", 78, 140, 120, "Float32", null, 150),
        new("PI", "Давление", "PRESS", "бар", 6.2, 12, 45, "Float32", null, 130),
        new("LI", "Уровень", "LEVEL", "%", 54, 100, 180, "Float32", null, 120),
        new("SI", "Скорость", "SPEED", "об/мин", 1480, 400, 90, "Float32", null, 80),
        new("EI", "Электро", "POWER", "кВт", 410, 800, 30, "Float64", null, 100),
        new("XI", "Вибрация", "VIB", "мм/с", 2.4, 8, 15, "Float32", null, 90),
        new("AI", "Анализ", "CONC", "ppm", 180, 400, 240, "Float64", null, 60),
        new("PU", "Насос", "RUN", "", 0, 0, 40, "Digital", new[] { "RUN", "STOP", "FAULT" }, 70),
        new("VA", "Клапан", "POS", "%", 48, 100, 75, "Float32", null, 60),
        new("CNT", "Счётчик", "TOTAL", "шт", 125000, 5000, 600, "Int32", null, 40),
    };

    public static DemoDataset Create(int seed = 42)
    {
        var random = new Random(seed);
        var points = new Dictionary<string, DemoPoint>(StringComparer.OrdinalIgnoreCase);
        var now = DateTime.Now;

        AddClassic(random, points);

        foreach (var profile in Profiles)
        {
            for (var i = 0; i < profile.Count; i++)
            {
                var area = 1000 + random.Next(0, 7) * 100;
                var number = area + i;
                var name = $"{profile.Source}:{number}.{profile.Signal}";
                if (points.ContainsKey(name))
                {
                    name = $"{profile.Source}:{number + 1}.{profile.Signal}";
                }

                var point = BuildPoint(random, profile, name, i, now);
                points[name] = point;
            }
        }

        // A few string and alarm-flavoured points.
        for (var i = 0; i < 12; i++)
        {
            var name = $"ALM:{(i + 1) * 100}.MSG";
            var point = new DemoPoint
            {
                Name = name,
                Id = points.Count + 1,
                PointType = "String",
                PointClass = "base",
                Attributes = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase),
                PeriodMinutes = 1440,
                BaseValue = 0,
                Amplitude = 0,
                Phase = 0,
                DigitalStates = Array.Empty<string>(),
            };
            FillAttributes(point, random, "Сообщение системы сигнализации", "", 0, 0, 3, "технолог");
            points[name] = point;
        }

        var ordered = points.Values.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
        return new DemoDataset(ordered);
    }

    private static void AddClassic(Random random, Dictionary<string, DemoPoint> points)
    {
        foreach (var (name, type, units, baseValue, span, period) in new[]
                 {
                     ("SINUSOID", "Float32", "", 50.0, 100.0, 60.0),
                     ("CDT158", "Float32", "°C", 22.0, 60.0, 120.0),
                 })
        {
            var point = new DemoPoint
            {
                Name = name,
                Id = points.Count + 1,
                PointType = type,
                PointClass = "classic",
                Attributes = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase),
                PeriodMinutes = period,
                BaseValue = baseValue,
                Amplitude = span * 0.35,
                Phase = random.NextDouble() * Math.PI * 2,
                DigitalStates = Array.Empty<string>(),
            };
            FillAttributes(point, random, name == "SINUSOID" ? "Классическая синусоида PI" : "Температура на выходе реактора", units, 0, span, 2, "piadmin");
            points[name] = point;
        }
    }

    private static DemoPoint BuildPoint(Random random, SourceProfile profile, string name, int index, DateTime now)
    {
        var attributes = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        var point = new DemoPoint
        {
            Name = name,
            Id = index + 1,
            PointType = profile.Type,
            PointClass = random.Next(0, 10) switch
            {
                < 6 => "classic",
                < 9 => "base",
                _ => "advanced",
            },
            Attributes = attributes,
            PeriodMinutes = profile.PeriodMinutes * (0.7 + random.NextDouble() * 0.6),
            BaseValue = profile.Base * (0.85 + random.NextDouble() * 0.3),
            Amplitude = profile.Span * (0.08 + random.NextDouble() * 0.12),
            Phase = random.NextDouble() * Math.PI * 2,
            DigitalStates = profile.DigitalStates ?? Array.Empty<string>(),
        };

        var descriptor = profile.Type == "Digital"
            ? $"{profile.Caption} насосного агрегата {name.Split(':')[1].Split('.')[0]}"
            : $"{profile.Caption} — установка {name.Split(':')[1].Split('.')[0]}";

        FillAttributes(point, random, descriptor, profile.Units, 0, profile.Span, 2, "piadmin");
        attributes["InstrumentTag"] = $"{profile.Source}{1000 + index}";
        attributes["SourceTag"] = $"{profile.Source}.{index}";
        attributes["Location1"] = $"Площадка {1 + index % 3}";
        attributes["Location2"] = $"Цех {1 + index % 5}";
        attributes["Location3"] = profile.Source == "PU" ? $"Насосная {1 + index % 2}" : $"Установка {1000 + (index % 7) * 100}";
        attributes["DigitalSet"] = profile.Type == "Digital" ? "states" : "";

        if (profile.Type == "Digital")
        {
            attributes["Span"] = 0.0;
            attributes["DisplayDigits"] = 0;
        }

        if (profile.Type == "Int32")
        {
            attributes["DisplayDigits"] = 0;
            attributes["Compressing"] = false;
        }

        return point;
    }

    private static void FillAttributes(
        DemoPoint point,
        Random random,
        string descriptor,
        string units,
        double zero,
        double span,
        int digits,
        string creator)
    {
        var created = DateTime.Now.AddDays(-random.Next(30, 900));
        var attributes = point.Attributes;
        attributes["Descriptor"] = descriptor;
        attributes["PointType"] = point.PointType;
        attributes["PointClass"] = point.PointClass;
        attributes["EngUnits"] = units;
        attributes["Zero"] = zero;
        attributes["Span"] = span;
        attributes["DisplayDigits"] = digits;
        attributes["ConversionFactor"] = 1.0;
        attributes["Compressing"] = point.PointType != "Int32" && random.NextDouble() > 0.15;
        attributes["Step"] = false;
        attributes["ExcDev"] = Math.Max(0.01, Math.Round(span * 0.005, 4));
        attributes["ExcDevPercent"] = 0.5;
        attributes["ExcMin"] = 0;
        attributes["ExcMax"] = 0;
        attributes["CompDev"] = Math.Max(0.01, Math.Round(span * 0.01, 4));
        attributes["CompDevPercent"] = 1.0;
        attributes["CompMin"] = 0;
        attributes["CompMax"] = 0;
        attributes["Scan"] = true;
        attributes["Shutdown"] = false;
        attributes["InstrumentTag"] = "";
        attributes["SourceTag"] = "";
        attributes["Location1"] = "";
        attributes["Location2"] = "";
        attributes["Location3"] = "";
        attributes["Location4"] = "";
        attributes["Location5"] = "";
        attributes["CreationDate"] = created.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture);
        attributes["Creator"] = creator;
        attributes["Changer"] = creator;
        attributes["ChangeDate"] = created.AddDays(random.Next(0, 200)).ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture);
        attributes["Future"] = false;
        attributes["DigitalSet"] = "";
    }

    internal static string FormatNumber(double value, int digits)
    {
        digits = Math.Clamp(digits, 0, 10);
        return value.ToString("F" + digits, CultureInfo.InvariantCulture);
    }
}

internal sealed class DemoDataset
{
    public DemoDataset(IReadOnlyList<DemoPoint> points)
    {
        Points = points;
    }

    public IReadOnlyList<DemoPoint> Points { get; }
}

internal sealed class DemoPoint
{
    public required string Name { get; init; }
    public required int Id { get; set; }
    public required string PointType { get; init; }
    public required string PointClass { get; set; }
    public required Dictionary<string, object?> Attributes { get; init; }
    public double PeriodMinutes { get; init; }
    public double BaseValue { get; init; }
    public double Amplitude { get; init; }
    public double Phase { get; init; }
    public string[] DigitalStates { get; init; } = Array.Empty<string>();

    /// <summary>Interactive writes made against the demo archive, newest last.</summary>
    public SortedList<DateTime, object?> Written { get; } = new();

    public int DisplayDigits
    {
        get
        {
            var value = Attributes.TryGetValue("DisplayDigits", out var raw) ? raw : null;
            return value is IConvertible convertible ? Convert.ToInt32(convertible, CultureInfo.InvariantCulture) : 2;
        }
    }

    public string Units => Attributes.TryGetValue("EngUnits", out var units) ? units?.ToString() ?? "" : "";

    public double ValueAt(DateTime time)
    {
        var minutes = (time - new DateTime(2020, 1, 1)).TotalMinutes;
        var x = 2 * Math.PI * minutes / Math.Max(1, PeriodMinutes) + Phase;
        var noise = Amplitude * (0.04 * Math.Sin(x * 7.3 + 1.1) + 0.02 * Math.Sin(x * 19.1 + 2.7));
        return BaseValue + Amplitude * Math.Sin(x) + noise;
    }

    public string DigitalStateAt(DateTime time)
    {
        if (DigitalStates.Length == 0)
        {
            return "";
        }

        var minutes = (time - new DateTime(2020, 1, 1)).TotalMinutes;
        var slot = (int)Math.Floor(minutes / Math.Max(5, PeriodMinutes / 3));
        // Deterministic pseudo random walk so the state does not flip every screen refresh.
        var hash = (slot * 2654435761L) & 0x7FFFFFFF;
        var roll = hash % 100;
        return roll switch
        {
            < 78 => DigitalStates[0],
            < 94 => DigitalStates[1],
            _ => DigitalStates[Math.Min(2, DigitalStates.Length - 1)],
        };
    }

    public string FormatValue(DateTime time)
    {
        return PointType switch
        {
            "Digital" => DigitalStateAt(time),
            "Int32" or "Int16" => ((long)Math.Round(ValueAt(time))).ToString(CultureInfo.InvariantCulture),
            "String" => BaseValue > 0 ? "OK" : "NO_DATA",
            "Timestamp" => time.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture),
            _ => DemoDataFactory.FormatNumber(ValueAt(time), DisplayDigits),
        };
    }

    public object RawValue(DateTime time)
    {
        return PointType switch
        {
            "Digital" => DigitalStateAt(time),
            "Int32" or "Int16" => (long)Math.Round(ValueAt(time)),
            "String" => BaseValue > 0 ? "OK" : "NO_DATA",
            "Timestamp" => time,
            _ => ValueAt(time),
        };
    }
}
