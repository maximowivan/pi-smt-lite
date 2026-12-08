using System.IO;
using PiSmtLite.Core.Services;

namespace PiSmtLite.Core.Tests;

public sealed class SafetyTests
{
    [Fact]
    public async Task Backup_WritesAttributesCsvBeforeBulkChange()
    {
        await using var session = new DemoPiSession();
        await session.ConnectAsync();

        var directory = Path.Combine(AppContext.BaseDirectory, "backup-test-" + Guid.NewGuid().ToString("N"));
        var previous = Environment.GetEnvironmentVariable("PISMT_BACKUP_DIR");
        Environment.SetEnvironmentVariable("PISMT_BACKUP_DIR", directory);
        try
        {
            var path = await BackupService.BackupAttributesAsync(
                session,
                new[] { "SINUSOID", "CDT158" },
                null,
                CancellationToken.None);

            Assert.True(File.Exists(path));
            var text = await File.ReadAllTextAsync(path);
            Assert.Contains("SINUSOID", text);
            Assert.Contains("CDT158", text);
            Assert.Contains("Descriptor", text);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PISMT_BACKUP_DIR", previous);
            try
            {
                Directory.Delete(directory, true);
            }
            catch
            {
                // Test cleanup only.
            }
        }
    }

    [Fact]
    public void DangerousAttributes_AreDetected()
    {
        Assert.True(AttributeCatalog.IsDangerous(AttributeCatalog.Describe("Shutdown")));
        Assert.True(AttributeCatalog.IsDangerous(AttributeCatalog.Describe("Scan")));
        Assert.False(AttributeCatalog.IsDangerous(AttributeCatalog.Describe("Descriptor")));
        Assert.Contains("архив", AttributeCatalog.DangerReason(AttributeCatalog.Describe("Shutdown")));
    }

    [Fact]
    public void ServerInfo_CollectiveWritePermissions()
    {
        var standalone = new PiSmtLite.Core.Models.ServerInfo { Name = "PI-STANDALONE" };
        Assert.False(standalone.IsCollective);
        Assert.True(standalone.AllowValueWrites);
        Assert.Null(standalone.CollectiveSummary);

        var secondary = new PiSmtLite.Core.Models.ServerInfo
        {
            Name = "PI-B",
            IsCollective = true,
            CollectiveMemberName = "PI-B",
            CollectiveRole = "Secondary",
            CollectiveMemberCount = 2,
            CollectiveAllowsValueWrites = false,
        };

        Assert.True(secondary.IsCollective);
        Assert.False(secondary.AllowValueWrites);
        Assert.Contains("запись значений запрещена", secondary.CollectiveSummary);
        Assert.Contains("Secondary", secondary.CollectiveSummary);
    }
}
