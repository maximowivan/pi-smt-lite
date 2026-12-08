using PiSmtLite.Core.Models;

namespace PiSmtLite.Core.Services;

public enum HistoryMode
{
    /// <summary>Raw archived values exactly as recorded (compressed).</summary>
    Recorded,

    /// <summary>Interpolated plot values — smooth line for charts.</summary>
    Plot,
}

public enum WriteMode
{
    Insert,
    Replace,
}

/// <summary>Abstraction over a PI Data Archive connection. Implemented by AF SDK and demo backends.</summary>
public interface IPiSession : IAsyncDisposable
{
    bool IsConnected { get; }
    ServerInfo Info { get; }

    Task ConnectAsync(CancellationToken cancellationToken = default);
    Task DisconnectAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<string>> GetAttributeNamesAsync(CancellationToken cancellationToken = default);

    /// <summary>Find points matching the query text and client-side filters.</summary>
    Task<IReadOnlyList<PiPointSummary>> QueryPointsAsync(PointQuery query, CancellationToken cancellationToken = default);

    Task<PiPointDetails> LoadDetailsAsync(string pointName, CancellationToken cancellationToken = default);

    /// <summary>Save changed attribute values for a single point. Throws on validation/server failure.</summary>
    Task SaveAttributesAsync(string pointName, IReadOnlyDictionary<string, string?> values, CancellationToken cancellationToken = default);

    Task<PiValue> ReadSnapshotAsync(string pointName, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PiValue>> ReadHistoryAsync(
        string pointName,
        DateTime start,
        DateTime end,
        HistoryMode mode,
        int maxPoints,
        CancellationToken cancellationToken = default);

    Task WriteValueAsync(
        string pointName,
        string value,
        DateTime timestamp,
        WriteMode mode,
        CancellationToken cancellationToken = default);

    Task<SecuritySnapshot> LoadSecurityAsync(CancellationToken cancellationToken = default);
    Task CreateIdentityAsync(string name, string type, CancellationToken cancellationToken = default);
    Task DeleteIdentityAsync(string name, CancellationToken cancellationToken = default);
    Task SetIdentityEnabledAsync(string name, bool enabled, CancellationToken cancellationToken = default);
    Task AddIdentityMemberAsync(string identityName, string memberName, CancellationToken cancellationToken = default);
    Task RemoveIdentityMemberAsync(string identityName, string memberName, CancellationToken cancellationToken = default);

    Task CreateMappingAsync(string name, string principal, string identity, string type, CancellationToken cancellationToken = default);
    Task DeleteMappingAsync(string name, CancellationToken cancellationToken = default);
    Task SetMappingEnabledAsync(string name, bool enabled, CancellationToken cancellationToken = default);

    Task<BulkEditResult> BulkEditAsync(
        IReadOnlyList<string> pointNames,
        IReadOnlyDictionary<string, string?> changes,
        IProgress<BulkProgress>? progress = null,
        CancellationToken cancellationToken = default);

    Task<BulkCreateResult> BulkCreateAsync(
        BulkCreateRequest request,
        IProgress<BulkProgress>? progress = null,
        CancellationToken cancellationToken = default);
}
