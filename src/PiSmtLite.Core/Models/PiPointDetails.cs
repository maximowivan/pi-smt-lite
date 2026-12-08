namespace PiSmtLite.Core.Models;

/// <summary>Full point record with attributes loaded for the editor panel.</summary>
public sealed class PiPointDetails
{
    public required string Name { get; init; }
    public int Id { get; init; }
    public string PointType { get; init; } = "";
    public string PointClass { get; init; } = "";
    public required IReadOnlyList<AttributeDefinition> Definitions { get; init; }
    public required IReadOnlyDictionary<string, object?> Values { get; init; }

    public string? GetString(string name)
    {
        foreach (var pair in Values)
        {
            if (string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase))
            {
                return pair.Value?.ToString();
            }
        }

        return null;
    }
}
