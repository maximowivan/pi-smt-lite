using System.Globalization;
using System.Text;
using PiSmtLite.Core.Models;

namespace PiSmtLite.Core.Services;

/// <summary>CSV export helpers (Excel friendly: ';' separator, UTF-8 BOM).</summary>
public static class CsvUtil
{
    public const char Separator = ';';

    public static string ExportPoints(IEnumerable<PiPointSummary> points, bool includeSnapshot)
    {
        var builder = new StringBuilder();
        var headers = new List<string> { "Name", "PointType", "PointClass", "Descriptor", "EngUnits", "InstrumentTag", "SourceTag", "Source" };
        if (includeSnapshot)
        {
            headers.Add("Snapshot");
            headers.Add("SnapshotTime");
        }

        AppendRow(builder, headers);

        foreach (var point in points)
        {
            var row = new List<string?>
            {
                point.Name,
                point.PointType,
                point.PointClass,
                point.Descriptor,
                point.EngUnits,
                point.InstrumentTag,
                point.SourceTag,
                point.Source,
            };

            if (includeSnapshot)
            {
                row.Add(point.SnapshotValue);
                row.Add(point.SnapshotTime);
            }

            AppendRow(builder, row);
        }

        return builder.ToString();
    }

    public static string ExportValues(string pointName, IEnumerable<PiValue> values)
    {
        var builder = new StringBuilder();
        builder.AppendLine($"Точка{Separator}{Escape(pointName)}");
        AppendRow(builder, new[] { "Timestamp", "Value", "Good" });
        foreach (var value in values)
        {
            AppendRow(builder, new[]
            {
                value.Timestamp.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture),
                value.Display,
                value.IsGood ? "1" : "0",
            });
        }

        return builder.ToString();
    }

    public static string ExportAttributes(IEnumerable<PiPointDetails> points)
    {
        var builder = new StringBuilder();
        var definitions = points.SelectMany(p => p.Definitions).GroupBy(d => d.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
        var header = new List<string> { "Name", "PointType", "PointClass" };
        header.AddRange(definitions.Select(d => d.Name));
        AppendRow(builder, header);

        foreach (var point in points)
        {
            var row = new List<string?> { point.Name, point.PointType, point.PointClass };
            foreach (var definition in definitions)
            {
                row.Add(point.GetString(definition.Name));
            }

            AppendRow(builder, row);
        }

        return builder.ToString();
    }

    private static void AppendRow(StringBuilder builder, IEnumerable<string?> cells)
    {
        builder.AppendLine(string.Join(Separator, cells.Select(Escape)));
    }

    public static string Escape(string? value)
    {
        value ??= "";
        if (value.IndexOfAny(new[] { Separator, '"', '\n', '\r' }) >= 0)
        {
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }

        return value;
    }
}
