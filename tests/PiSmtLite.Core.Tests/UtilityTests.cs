using PiSmtLite.Core.Models;
using PiSmtLite.Core.Services;

namespace PiSmtLite.Core.Tests;

public sealed class UtilityTests
{
    [Fact]
    public void Glob_MatchesWildcards()
    {
        var cases = new (string Text, string Pattern, bool Expected)[]
        {
            ("SINUSOID", "SINUSOID", true),
            ("SINUSOID", "sinus*", true),
            ("BA:PUMP101.RUN", "*PUMP*", true),
            ("BA:PUMP101.RUN", "BA:????101.*", true),
            ("BA:PUMP101.RUN", "BA:????102.*", false),
            ("TI:1001.TEMP", "TI:*", true),
            ("TI:1001.TEMP", "?I:*", true),
            ("TI:1001.TEMP", "FI:*", false),
        };

        foreach (var (text, pattern, expected) in cases)
        {
            Assert.Equal(expected, GlobMatcher.IsMatch(text, pattern));
        }
    }

    [Fact]
    public void Normalize_ParsesPiQuery()
    {
        var cases = new (string Input, string Mask, bool Descriptor)[]
        {
            ("abc", "abc", true),
            ("name:=FI:*", "FI:*", false),
            ("descriptor:=Расход", "Расход", true),
            ("tag:=*PUMP*", "*PUMP*", false),
        };

        foreach (var (input, mask, descriptor) in cases)
        {
            var normalized = GlobMatcher.Normalize(input);
            Assert.Equal(mask, normalized.Mask);
            Assert.Equal(descriptor, normalized.SearchDescriptor);
        }
    }

    [Fact]
    public void AttributeCatalog_ConvertsNumbersBooleansAndErrors()
    {
        var number = AttributeCatalog.Describe("CompDev");
        Assert.True(AttributeCatalog.TryConvert(number, "12,5", out var converted, out _));
        Assert.Equal(12.5, converted);

        Assert.True(AttributeCatalog.TryConvert(number, "12.5", out converted, out _));
        Assert.Equal(12.5, converted);

        var boolean = AttributeCatalog.Describe("Compressing");
        Assert.True(AttributeCatalog.TryConvert(boolean, "да", out converted, out _));
        Assert.Equal(true, converted);

        Assert.False(AttributeCatalog.TryConvert(number, "abc", out _, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void Csv_EscapesSeparatorsAndQuotes()
    {
        var csv = CsvUtil.ExportPoints(new[]
        {
            new PiPointSummary
            {
                Name = "A;B",
                Descriptor = "Тег \"тест\"",
                PointType = "Float32",
                PointClass = "classic",
                EngUnits = "м³/ч",
            },
        }, includeSnapshot: false);

        Assert.Contains("\"A;B\"", csv);
        Assert.Contains("\"Тег \"\"тест\"\"\"", csv);
        Assert.StartsWith("Name;PointType", csv);
    }

    [Fact]
    public void Csv_ExportsValuesWithTimestampAndGoodFlag()
    {
        var csv = CsvUtil.ExportValues("SINUSOID", new[]
        {
            new PiValue { Timestamp = new DateTime(2026, 1, 2, 3, 4, 5, 678), Display = "42.1", IsGood = true },
        });

        Assert.Contains("SINUSOID", csv);
        Assert.Contains("2026-01-02 03:04:05.678", csv);
        Assert.Contains("42.1;1", csv);
    }

    [Fact]
    public void AttributeCatalog_FormatsValuesInvariantly()
    {
        Assert.Equal("12.5", AttributeCatalog.FormatValue(12.5d));
        Assert.Equal("Да", AttributeCatalog.FormatValue(true));
        Assert.Equal("Нет", AttributeCatalog.FormatValue(false));
        Assert.Equal("", AttributeCatalog.FormatValue(null));
    }
}
