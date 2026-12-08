namespace PiSmtLite.App.Services;

/// <summary>
/// Global write switch. LIVE PI connections start in read-only mode; demo starts with writes enabled.
/// Every mutating command must check <see cref="IsEnabled"/>.
/// </summary>
public sealed class WriteGuard
{
    public bool IsEnabled { get; private set; }
    public bool IsLive { get; private set; }

    public event EventHandler? Changed;

    public void SetContext(bool isLive)
    {
        var wasLive = IsLive;
        IsLive = isLive;
        // Reconnecting to a live archive always drops back to safe read-only mode.
        var enabled = !isLive;
        if (enabled == IsEnabled && wasLive == isLive)
        {
            return;
        }

        IsEnabled = enabled;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void SetEnabled(bool enabled)
    {
        if (IsEnabled == enabled)
        {
            return;
        }

        IsEnabled = enabled;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>Bundles the write switch and the audit trail for all pages.</summary>
public sealed class SafetyContext
{
    public WriteGuard Guard { get; } = new();
    public AuditTrail Audit { get; } = new();
}
