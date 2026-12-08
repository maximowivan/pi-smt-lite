using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace PiSmtLite.App.Services;

/// <summary>
/// Append-only JSONL audit log of every change made by the app. Writes happen on a background
/// thread, so an unavailable/locked profile directory can never freeze the UI. Falls back to
/// the application folder and then to %TEMP%.
/// </summary>
public sealed class AuditTrail : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly BlockingCollection<string> _queue = new(new ConcurrentQueue<string>());
    private readonly Task _writer;
    private readonly object _pathSync = new();

    public AuditTrail()
    {
        var custom = Environment.GetEnvironmentVariable("PISMT_AUDIT_DIR");
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var preferred = !string.IsNullOrWhiteSpace(custom)
            ? custom
            : string.IsNullOrWhiteSpace(local)
                ? Path.Combine(AppContext.BaseDirectory, "logs")
                : Path.Combine(local, "PiSmtLite");
        FilePath = Path.Combine(preferred, "audit.jsonl");
        _writer = Task.Run(WriteLoop);
        Log("audit.start", "PiSmtLite");
    }

    public string FilePath { get; private set; }
    public string ServerName { get; set; } = "";
    public string UserName { get; set; } = "";
    public string? LastError { get; private set; }

    public void Log(string action, string target, string? details = null)
    {
        try
        {
            var line = JsonSerializer.Serialize(new
            {
                ts = DateTimeOffset.Now.ToString("O"),
                server = ServerName,
                user = UserName,
                action,
                target,
                details,
            }, JsonOptions);

            _queue.Add(line);
        }
        catch (Exception ex)
        {
            // Audit must never break a user operation.
            LastError = ex.Message;
        }
    }

    private void WriteLoop()
    {
        foreach (var line in _queue.GetConsumingEnumerable())
        {
            WriteLine(line);
        }
    }

    private void WriteLine(string line)
    {
        foreach (var path in Candidates())
        {
            try
            {
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                File.AppendAllText(path, line + Environment.NewLine, new UTF8Encoding(false));
                lock (_pathSync)
                {
                    if (!string.Equals(FilePath, path, StringComparison.OrdinalIgnoreCase))
                    {
                        FilePath = path;
                    }
                }

                LastError = null;
                return;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
            }
        }
    }

    private IEnumerable<string> Candidates()
    {
        yield return FilePath;

        var appLogs = Path.Combine(AppContext.BaseDirectory, "logs", "audit.jsonl");
        if (!string.Equals(appLogs, FilePath, StringComparison.OrdinalIgnoreCase))
        {
            yield return appLogs;
        }

        var temp = Path.Combine(Path.GetTempPath(), "PiSmtLite", "audit.jsonl");
        if (!string.Equals(temp, FilePath, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(temp, appLogs, StringComparison.OrdinalIgnoreCase))
        {
            yield return temp;
        }
    }

    public void Dispose()
    {
        try
        {
            _queue.CompleteAdding();
            _writer.Wait(TimeSpan.FromSeconds(2));
        }
        catch
        {
            // Best effort on shutdown.
        }
        finally
        {
            _queue.Dispose();
        }
    }
}
