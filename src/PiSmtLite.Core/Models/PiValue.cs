namespace PiSmtLite.Core.Models;

/// <summary>One timestamped PI value, already formatted for display.</summary>
public sealed class PiValue
{
    public DateTime Timestamp { get; init; }
    public string Display { get; init; } = "";
    public object? Raw { get; init; }
    public bool IsGood { get; init; } = true;

    public string TimestampText => Timestamp.ToString("dd.MM.yyyy HH:mm:ss.fff");

    public string QualityText => IsGood ? "OK" : "BAD";
}
