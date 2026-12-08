using System.IO;
using System.Text;
using PiSmtLite.Core.Models;

namespace PiSmtLite.Core.Services;

/// <summary>Local CSV snapshots of attributes taken before bulk changes.</summary>
public static class BackupService
{
    public static string ResolveBackupDirectory()
    {
        if (Environment.GetEnvironmentVariable("PISMT_BACKUP_DIR") is { Length: > 0 } custom)
        {
            return custom;
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PiSmtLite",
            "backups");
    }

    /// <summary>
    /// Reads current attributes of every point and writes them to a timestamped CSV.
    /// Returns the snapshot file path.
    /// </summary>
    public static async Task<string> BackupAttributesAsync(
        IPiSession session,
        IReadOnlyList<string> pointNames,
        IProgress<BulkProgress>? progress,
        CancellationToken cancellationToken)
    {
        var details = new List<PiPointDetails>(pointNames.Count);
        for (var i = 0; i < pointNames.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(new BulkProgress
            {
                Done = i,
                Total = pointNames.Count,
                CurrentPoint = "Бэкап: " + pointNames[i],
            });

            details.Add(await session.LoadDetailsAsync(pointNames[i], cancellationToken).ConfigureAwait(false));
        }

        var directory = ResolveBackupDirectory();
        Directory.CreateDirectory(directory);
        var fileName = $"attributes-{DateTime.Now:yyyyMMdd-HHmmss}-{pointNames.Count}.csv";
        var path = Path.Combine(directory, fileName);
        var csv = CsvUtil.ExportAttributes(details);
        await File.WriteAllTextAsync(path, csv, new UTF8Encoding(true), cancellationToken).ConfigureAwait(false);
        return path;
    }
}
