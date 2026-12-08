namespace PiSmtLite.Core.Models;

/// <summary>One attribute change inside a bulk edit plan.</summary>
public sealed class BulkEditChange
{
    public required AttributeDefinition Definition { get; init; }
    public required string? NewValue { get; init; }
}

public sealed class BulkProgress
{
    public int Done { get; init; }
    public int Total { get; init; }
    public string CurrentPoint { get; init; } = "";

    public double Percent => Total <= 0 ? 0 : Done * 100.0 / Total;
}

public sealed class BulkEditResult
{
    public int Total { get; init; }
    public int Succeeded { get; init; }
    public int Failed { get; init; }
    public IReadOnlyList<string> Errors { get; init; } = Array.Empty<string>();
    public TimeSpan Duration { get; init; }

    public string Summary => Failed == 0
        ? $"Готово: {Succeeded} из {Total} тегов обновлено за {Duration.TotalSeconds:0.0} с"
        : $"Обновлено {Succeeded} из {Total}, ошибок: {Failed}, за {Duration.TotalSeconds:0.0} с";
}

public sealed class BulkCreateRequest
{
    public required IReadOnlyList<string> Names { get; init; }
    public required IReadOnlyDictionary<string, string?> Attributes { get; init; }
    public string? SourceTemplate { get; init; }
}

public sealed class BulkCreateResult
{
    public IReadOnlyList<string> Created { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Failed { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Errors { get; init; } = Array.Empty<string>();
}
