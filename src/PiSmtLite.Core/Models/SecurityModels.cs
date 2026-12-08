namespace PiSmtLite.Core.Models;

public sealed class PiIdentityInfo
{
    public required string Name { get; init; }
    public long Id { get; init; }
    public string Type { get; init; } = "PIIdentity";
    public bool Enabled { get; init; }
    public string Description { get; init; } = "";
    public IReadOnlyList<string> Members { get; init; } = Array.Empty<string>();
}

public sealed class PiMappingInfo
{
    public required string Name { get; init; }
    public string Principal { get; init; } = "";
    public string Identity { get; init; } = "";
    public string Type { get; init; } = "Windows";
    public bool Enabled { get; init; }
    public string Description { get; init; } = "";
}

public sealed class PiDatabaseSecurityInfo
{
    public required string Name { get; init; }
    public string SecurityString { get; init; } = "";
}

public sealed class SecuritySnapshot
{
    public IReadOnlyList<PiIdentityInfo> Identities { get; init; } = Array.Empty<PiIdentityInfo>();
    public IReadOnlyList<PiMappingInfo> Mappings { get; init; } = Array.Empty<PiMappingInfo>();
    public IReadOnlyList<PiDatabaseSecurityInfo> DatabaseSecurity { get; init; } = Array.Empty<PiDatabaseSecurityInfo>();
}
