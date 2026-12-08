namespace PiSmtLite.Core.Models;

/// <summary>Connection metadata for the active PI Data Archive.</summary>
public sealed class ServerInfo
{
    public required string Name { get; init; }
    public string Version { get; init; } = "";
    public string Description { get; init; } = "";
    public DateTime? ServerTime { get; init; }
    public long? PointCount { get; init; }
    public string ConnectionMode { get; init; } = "Demo";
    public string? CurrentUser { get; init; }
    public bool IsDemo => ConnectionMode == "Demo";

    // PI Collective details (empty for a standalone server and for demo).
    public bool IsCollective { get; init; }
    public string? CollectiveMemberName { get; init; }
    public string? CollectiveRole { get; init; }
    public int CollectiveMemberCount { get; init; }
    public bool CollectiveAllowsValueWrites { get; init; } = true;
    public IReadOnlyList<string> CollectiveMembers { get; init; } = Array.Empty<string>();

    /// <summary>Value writes are allowed on a standalone server and on a collective member that accepts writes (usually primary).</summary>
    public bool AllowValueWrites => !IsCollective || CollectiveAllowsValueWrites;

    public string VersionText => string.IsNullOrWhiteSpace(Version) ? "unknown" : Version;

    public string? CollectiveSummary => !IsCollective
        ? null
        : $"коллектив: узел {CollectiveMemberName} ({CollectiveRole}), узлов {CollectiveMemberCount}" +
          (CollectiveAllowsValueWrites ? "" : ", запись значений запрещена");
}
