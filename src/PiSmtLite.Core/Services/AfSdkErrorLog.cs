using System.Text;

namespace PiSmtLite.Core.Services;

/// <summary>
/// Writes AF SDK failures (with the full exception stack and loaded assembly list) to a local
/// file so a machine-specific problem can be diagnosed without a debugger.
/// Never blocks the caller: writing happens on a background thread.
/// </summary>
public static class AfSdkErrorLog
{
    private static readonly object Sync = new();

    public static string FilePath { get; } = ResolvePath();

    public static void Write(string context, Exception exception)
    {
        var text = BuildText(context, exception);
        _ = Task.Run(() =>
        {
            try
            {
                lock (Sync)
                {
                    var dir = Path.GetDirectoryName(FilePath);
                    if (!string.IsNullOrEmpty(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }

                    File.AppendAllText(FilePath, text + Environment.NewLine, new UTF8Encoding(false));
                }
            }
            catch
            {
                // Diagnostics must never break the application.
            }
        });
    }

    private static string BuildText(string context, Exception exception)
    {
        var builder = new StringBuilder();
        builder.AppendLine($"[{DateTimeOffset.Now:O}] {context}");
        builder.AppendLine(exception.ToString());
        try
        {
            builder.AppendLine("Assemblies:");
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies()
                         .Where(a =>
                         {
                             var name = a.GetName().Name ?? "";
                             return name.Contains("OSIsoft", StringComparison.OrdinalIgnoreCase) ||
                                    name.Contains("AccessControl", StringComparison.OrdinalIgnoreCase) ||
                                    name.Contains("Windows", StringComparison.OrdinalIgnoreCase);
                         })
                         .OrderBy(a => a.GetName().Name, StringComparer.OrdinalIgnoreCase))
            {
                builder.AppendLine($"  {assembly.FullName} @ {SafeLocation(assembly)}");
            }
        }
        catch
        {
            // Assembly list is optional.
        }

        builder.AppendLine(new string('-', 80));
        return builder.ToString();
    }

    private static string SafeLocation(System.Reflection.Assembly assembly)
    {
        try
        {
            return assembly.Location;
        }
        catch
        {
            return "<dynamic>";
        }
    }

    private static string ResolvePath()
    {
        var candidates = new[]
        {
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "PiSmtLite",
                "af-sdk-error.log"),
            Path.Combine(AppContext.BaseDirectory, "logs", "af-sdk-error.log"),
            Path.Combine(Path.GetTempPath(), "PiSmtLite", "af-sdk-error.log"),
        };

        foreach (var candidate in candidates)
        {
            try
            {
                var dir = Path.GetDirectoryName(candidate);
                if (string.IsNullOrEmpty(dir))
                {
                    continue;
                }

                Directory.CreateDirectory(dir);
                using var probe = new FileStream(candidate, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                return candidate;
            }
            catch
            {
                // Try the next location.
            }
        }

        return Path.Combine(Path.GetTempPath(), "PiSmtLite-af-sdk-error.log");
    }
}
