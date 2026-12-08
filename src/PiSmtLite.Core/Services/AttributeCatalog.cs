using System.Globalization;
using PiSmtLite.Core.Models;

namespace PiSmtLite.Core.Services;

/// <summary>
/// Curated knowledge about PI Point attributes: human labels, editor kind and editability.
/// Attribute names are case-insensitive; unknown attributes from a server fall back to read-only text.
/// </summary>
public static class AttributeCatalog
{
    private static readonly Dictionary<string, (string Label, AttributeKind Kind, bool Editable, string Group, string Description)> Known =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["Descriptor"] = ("Описание", AttributeKind.Text, true, "Основные", "Человекочитаемое описание тега"),
            ["PointType"] = ("Тип точки", AttributeKind.Enum, false, "Основные", "Float32, Float64, Int32, Digital, String…"),
            ["PointClass"] = ("Класс точки", AttributeKind.Text, false, "Основные", "classic / base / advanced"),
            ["EngUnits"] = ("Единицы", AttributeKind.Text, true, "Основные", "Инженерные единицы измерения"),
            ["DigitalSet"] = ("Набор состояний", AttributeKind.Text, false, "Основные", "Digital state set для Digital-точек"),
            ["Compressing"] = ("Сжатие", AttributeKind.Boolean, true, "Сжатие и сбор", "Включить сжатие архива"),
            ["Step"] = ("Ступенчатость", AttributeKind.Boolean, true, "Сжатие и сбор", "Ступенчатая функция: значение постоянно между событиями"),
            ["ExcDev"] = ("ExcDev", AttributeKind.Number, true, "Сжатие и сбор", "Абсолютное отклонение исключения"),
            ["ExcDevPercent"] = ("ExcDev, %", AttributeKind.Number, true, "Сжатие и сбор", "Отклонение исключения в процентах от Span"),
            ["ExcMin"] = ("ExcMin, с", AttributeKind.Integer, true, "Сжатие и сбор", "Минимальный интервал исключения"),
            ["ExcMax"] = ("ExcMax, с", AttributeKind.Integer, true, "Сжатие и сбор", "Максимальный интервал исключения"),
            ["CompDev"] = ("CompDev", AttributeKind.Number, true, "Сжатие и сбор", "Абсолютное отклонение сжатия"),
            ["CompDevPercent"] = ("CompDev, %", AttributeKind.Number, true, "Сжатие и сбор", "Отклонение сжатия в процентах от Span"),
            ["CompMin"] = ("CompMin, с", AttributeKind.Integer, true, "Сжатие и сбор", "Минимальный интервал сжатия"),
            ["CompMax"] = ("CompMax, с", AttributeKind.Integer, true, "Сжатие и сбор", "Максимальный интервал сжатия"),
            ["Scan"] = ("Сканирование", AttributeKind.Boolean, true, "Сжатие и сбор", "Точка опрашивается интерфейсом"),
            ["Shutdown"] = ("Остановлена", AttributeKind.Boolean, true, "Сжатие и сбор", "Запись в точку заблокирована"),
            ["Zero"] = ("Ноль шкалы", AttributeKind.Number, true, "Шкала и точность", "Нижняя граница шкалы"),
            ["Span"] = ("Диапазон шкалы", AttributeKind.Number, true, "Шкала и точность", "Span = верхняя граница − ноль"),
            ["DisplayDigits"] = ("Знаков после запятой", AttributeKind.Integer, true, "Шкала и точность", "−5…10"),
            ["ConversionFactor"] = ("Коэффициент пересчёта", AttributeKind.Number, true, "Шкала и точность", "Множитель для источника"),
            ["InstrumentTag"] = ("Тэг прибора", AttributeKind.Text, true, "Метаданные", "Ссылка на прибор/сигнал в системе сбора"),
            ["SourceTag"] = ("Тэг источника", AttributeKind.Text, true, "Метаданные", "Идентификатор в источнике данных"),
            ["Location1"] = ("Location1", AttributeKind.Text, true, "Метаданные", "Служебное поле (площадка, цех…)"),
            ["Location2"] = ("Location2", AttributeKind.Text, true, "Метаданные", "Служебное поле"),
            ["Location3"] = ("Location3", AttributeKind.Text, true, "Метаданные", "Служебное поле"),
            ["Location4"] = ("Location4", AttributeKind.Text, true, "Метаданные", "Служебное поле"),
            ["Location5"] = ("Location5", AttributeKind.Text, true, "Метаданные", "Служебное поле"),
            ["CreationDate"] = ("Создан", AttributeKind.Text, false, "Прочее", "Дата создания точки"),
            ["Creator"] = ("Создал", AttributeKind.Text, false, "Прочее", "Пользователь, создавший точку"),
            ["Changer"] = ("Изменил", AttributeKind.Text, false, "Прочее", "Пользователь, изменявший точку"),
            ["ChangeDate"] = ("Изменён", AttributeKind.Text, false, "Прочее", "Дата последнего изменения"),
            ["Future"] = ("Future", AttributeKind.Boolean, false, "Прочее", "Служебный флаг"),
        };

    public static IReadOnlyList<AttributeDefinition> Describe(IEnumerable<string> serverAttributeNames)
    {
        var result = new List<AttributeDefinition>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var name in serverAttributeNames)
        {
            if (!seen.Add(name))
            {
                continue;
            }

            result.Add(Describe(name));
        }

        return result;
    }

    public static AttributeDefinition Describe(string name)
    {
        if (Known.TryGetValue(name, out var meta))
        {
            return new AttributeDefinition(name, meta.Label, meta.Kind, meta.Editable, meta.Group, meta.Description);
        }

        return new AttributeDefinition(name, name, AttributeKind.Text, false, "Прочее");
    }

    /// <summary>Attributes shown first in the editor panel, in this order.</summary>
    public static readonly string[] PrimaryOrder =
    {
        "Descriptor", "PointType", "PointClass", "EngUnits", "DigitalSet",
        "Compressing", "Step", "Zero", "Span", "DisplayDigits",
        "ExcDev", "CompDev", "InstrumentTag", "SourceTag",
    };

    public static bool IsDangerous(AttributeDefinition definition)
    {
        return definition.Name.Equals("Scan", StringComparison.OrdinalIgnoreCase) ||
               definition.Name.Equals("Shutdown", StringComparison.OrdinalIgnoreCase);
    }

    public static string DangerReason(AttributeDefinition definition)
    {
        if (definition.Name.Equals("Scan", StringComparison.OrdinalIgnoreCase))
        {
            return "«Сканирование» = Нет останавливает сбор данных интерфейсом";
        }

        if (definition.Name.Equals("Shutdown", StringComparison.OrdinalIgnoreCase))
        {
            return "«Остановлена» = Да блокирует запись значений в архив";
        }

        return "Атрибут влияет на сбор/запись данных";
    }

    public static bool TryConvert(AttributeDefinition definition, string? text, out object? value, out string? error)
    {
        value = null;
        error = null;
        text = text?.Trim() ?? "";

        try
        {
            switch (definition.Kind)
            {
                case AttributeKind.Boolean:
                    if (text.Length == 0)
                    {
                        value = false;
                        return true;
                    }

                    if (bool.TryParse(text, out var b))
                    {
                        value = b;
                        return true;
                    }

                    if (text is "1" or "да" or "yes" or "on" or "вкл")
                    {
                        value = true;
                        return true;
                    }

                    if (text is "0" or "нет" or "no" or "off" or "выкл")
                    {
                        value = false;
                        return true;
                    }

                    error = $"«{text}» не похоже на да/нет";
                    return false;

                case AttributeKind.Integer:
                    if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i))
                    {
                        value = i;
                        return true;
                    }

                    error = $"«{text}» не целое число";
                    return false;

                case AttributeKind.Number:
                    if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ||
                        double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                    {
                        value = d;
                        return true;
                    }

                    error = $"«{text}» не число";
                    return false;

                default:
                    value = text;
                    return true;
            }
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static string FormatValue(object? value)
    {
        return value switch
        {
            null => "",
            bool b => b ? "Да" : "Нет",
            double d => d.ToString("0.######", CultureInfo.InvariantCulture),
            float f => f.ToString("0.######", CultureInfo.InvariantCulture),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? "",
        };
    }
}
