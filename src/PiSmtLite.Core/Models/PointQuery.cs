namespace PiSmtLite.Core.Models;

/// <summary>Point search criteria. Text supports plain substrings and rich PI queries.</summary>
public sealed class PointQuery
{
    public string Text { get; init; } = "";
    public bool SearchNameAndDescriptor { get; init; } = true;
    public string? Source { get; init; }
    public string? PointClass { get; init; }
    public string? PointType { get; init; }
    public int MaxResults { get; init; } = 2000;

    public bool HasClientFilters =>
        !string.IsNullOrWhiteSpace(Source) ||
        !string.IsNullOrWhiteSpace(PointClass) ||
        !string.IsNullOrWhiteSpace(PointType);

    public PointQuery WithText(string text) => new()
    {
        Text = text,
        SearchNameAndDescriptor = SearchNameAndDescriptor,
        Source = Source,
        PointClass = PointClass,
        PointType = PointType,
        MaxResults = MaxResults,
    };
}
