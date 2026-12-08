namespace PiSmtLite.Core.Models;

/// <summary>How an attribute value is rendered and edited in the UI.</summary>
public enum AttributeKind
{
    Text,
    Integer,
    Number,
    Boolean,
    Enum,
}

/// <summary>Metadata describing one PI Point attribute available on a server.</summary>
public sealed record AttributeDefinition(
    string Name,
    string Label,
    AttributeKind Kind,
    bool Editable,
    string Group,
    string? Description = null,
    IReadOnlyList<string>? Options = null)
{
    public bool IsNumeric => Kind is AttributeKind.Integer or AttributeKind.Number;

    public override string ToString() => $"{Label} ({Name})";
}
