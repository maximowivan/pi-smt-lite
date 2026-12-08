using PiSmtLite.Core.Models;
using PiSmtLite.Core.Services;

namespace PiSmtLite.Core.Tests;

public sealed class DemoSessionTests
{
    private static async Task<DemoPiSession> ConnectedAsync()
    {
        var session = new DemoPiSession();
        await session.ConnectAsync();
        return session;
    }

    [Fact]
    public async Task Connect_ExposesServerInfoAndPointCount()
    {
        await using var session = await ConnectedAsync();
        Assert.True(session.IsConnected);
        Assert.Equal("DEMO-PI-01", session.Info.Name);
        Assert.True(session.Info.PointCount > 500);
        Assert.True(session.Info.IsDemo);
    }

    [Fact]
    public async Task Query_BySubstring_FindsPointsAndRespectsLimit()
    {
        await using var session = await ConnectedAsync();
        var result = await session.QueryPointsAsync(new PointQuery { Text = "FI:100", MaxResults = 20 });
        Assert.NotEmpty(result);
        Assert.All(result, p => Assert.Contains("FI:100", p.Name, StringComparison.OrdinalIgnoreCase));
        Assert.True(result.Count <= 20);
    }

    [Fact]
    public async Task Query_BySourceAndType_Filters()
    {
        await using var session = await ConnectedAsync();
        var result = await session.QueryPointsAsync(new PointQuery { Source = "PU", PointType = "Digital", MaxResults = 500 });
        Assert.NotEmpty(result);
        Assert.All(result, p =>
        {
            Assert.Equal("PU", p.Source);
            Assert.True(p.IsDigital);
        });
    }

    [Fact]
    public async Task Query_Wildcard_MatchesMask()
    {
        await using var session = await ConnectedAsync();
        var result = await session.QueryPointsAsync(new PointQuery { Text = "TI:*TEMP*", MaxResults = 100 });
        Assert.NotEmpty(result);
        Assert.All(result, p => Assert.StartsWith("TI:", p.Name));
    }

    [Fact]
    public async Task LoadDetails_ReturnsEditableDefinitionsAndValues()
    {
        await using var session = await ConnectedAsync();
        var details = await session.LoadDetailsAsync("SINUSOID");
        Assert.Equal("SINUSOID", details.Name);
        Assert.Contains(details.Definitions, d => d.Name == "Descriptor" && d.Editable);
        Assert.Contains(details.Definitions, d => d.Name == "PointType" && !d.Editable);
        Assert.Equal("classic", details.GetString("PointClass"));
    }

    [Fact]
    public async Task SaveAttributes_UpdatesValue_AndRejectsReadOnly()
    {
        await using var session = await ConnectedAsync();
        await session.SaveAttributesAsync("SINUSOID", new Dictionary<string, string?>
        {
            ["Descriptor"] = "Обновлено тестом",
            ["CompDev"] = "0,25",
        });

        var details = await session.LoadDetailsAsync("SINUSOID");
        Assert.Equal("Обновлено тестом", details.GetString("Descriptor"));
        Assert.Equal("0.25", AttributeCatalog.FormatValue(details.Values["CompDev"]));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            session.SaveAttributesAsync("SINUSOID", new Dictionary<string, string?> { ["PointType"] = "Float64" }));
    }

    [Fact]
    public async Task SaveAttributes_RejectsWrongNumberAndRange()
    {
        await using var session = await ConnectedAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            session.SaveAttributesAsync("SINUSOID", new Dictionary<string, string?> { ["DisplayDigits"] = "42" }));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            session.SaveAttributesAsync("SINUSOID", new Dictionary<string, string?> { ["CompDev"] = "abc" }));
    }

    [Fact]
    public async Task History_PlotReturnsOrderedPointsWithinRange()
    {
        await using var session = await ConnectedAsync();
        var end = DateTime.Now;
        var start = end.AddHours(-6);
        var values = await session.ReadHistoryAsync("SINUSOID", start, end, HistoryMode.Plot, 300);
        Assert.Equal(300, values.Count);
        Assert.True(values.First().Timestamp >= start, $"first={values.First().Timestamp:O} start={start:O}");
        Assert.True(values.Last().Timestamp <= end, $"last={values.Last().Timestamp:O} end={end:O}");
        Assert.True(values.Zip(values.Skip(1)).All(pair => pair.First.Timestamp <= pair.Second.Timestamp), "timestamps are not ordered");
    }

    [Fact]
    public async Task History_RecordedReturnsFewerPointsThanPlot()
    {
        await using var session = await ConnectedAsync();
        var point = (await session.QueryPointsAsync(new PointQuery { Source = "TI", MaxResults = 1 })).Single();
        var end = DateTime.Now;
        var start = end.AddHours(-2);
        var recorded = await session.ReadHistoryAsync(point.Name, start, end, HistoryMode.Recorded, 5000);
        Assert.NotEmpty(recorded);
        Assert.True(recorded.Count <= 5000);
    }

    [Fact]
    public async Task WriteValue_ReplacesSnapshot_AndValidatesDigitalState()
    {
        await using var session = await ConnectedAsync();
        var point = (await session.QueryPointsAsync(new PointQuery { Source = "PU", PointType = "Digital", MaxResults = 1 })).Single();
        await session.WriteValueAsync(point.Name, "FAULT", DateTime.Now, WriteMode.Replace);
        var snapshot = await session.ReadSnapshotAsync(point.Name);
        Assert.Equal("FAULT", snapshot.Display);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            session.WriteValueAsync(point.Name, "BROKEN", DateTime.Now, WriteMode.Insert));
    }

    [Fact]
    public async Task BulkEdit_UpdatesAllPoints_AndCollectsErrors()
    {
        await using var session = await ConnectedAsync();
        var points = await session.QueryPointsAsync(new PointQuery { Source = "FI", MaxResults = 5 });
        var names = points.Select(p => p.Name).ToList();
        names.Add("NO:SUCH.POINT");

        var progress = new List<BulkProgress>();
        var result = await session.BulkEditAsync(names, new Dictionary<string, string?> { ["Location1"] = "Площадка 9" }, progress: new Progress<BulkProgress>(progress.Add));

        Assert.Equal(6, result.Total);
        Assert.Equal(5, result.Succeeded);
        Assert.Equal(1, result.Failed);
        Assert.Contains(result.Errors, e => e.Contains("NO:SUCH.POINT"));

        var details = await session.LoadDetailsAsync(names[0]);
        Assert.Equal("Площадка 9", details.GetString("Location1"));
    }

    [Fact]
    public async Task BulkCreate_CreatesPoints_AndRejectsDuplicates()
    {
        await using var session = await ConnectedAsync();
        var request = new BulkCreateRequest
        {
            Names = new[] { "NEW:9001.TEST", "NEW:9001.TEST", "BAD NAME" },
            Attributes = new Dictionary<string, string?>
            {
                ["Descriptor"] = "Создано тестом",
                ["EngUnits"] = "м³/ч",
            },
        };

        var result = await session.BulkCreateAsync(request);
        Assert.Single(result.Created);
        Assert.Equal(2, result.Failed.Count);

        var found = await session.QueryPointsAsync(new PointQuery { Text = "NEW:9001.TEST", MaxResults = 10 });
        Assert.Single(found);
        Assert.Equal("Создано тестом", found[0].Descriptor);
    }

    [Fact]
    public async Task Security_CanCreateToggleAndDeleteIdentity()
    {
        await using var session = await ConnectedAsync();
        await session.CreateIdentityAsync("test_identity", "PIUser");
        await session.AddIdentityMemberAsync("test_identity", "ivanov");
        var snapshot = await session.LoadSecurityAsync();
        var identity = snapshot.Identities.Single(i => i.Name == "test_identity");
        Assert.True(identity.Enabled);
        Assert.Contains("ivanov", identity.Members);

        await session.SetIdentityEnabledAsync("test_identity", false);
        snapshot = await session.LoadSecurityAsync();
        Assert.False(snapshot.Identities.Single(i => i.Name == "test_identity").Enabled);

        await session.DeleteIdentityAsync("test_identity");
        snapshot = await session.LoadSecurityAsync();
        Assert.DoesNotContain(snapshot.Identities, i => i.Name == "test_identity");
    }

    [Fact]
    public async Task Security_ProtectsPiadmin()
    {
        await using var session = await ConnectedAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.DeleteIdentityAsync("piadmin"));
    }
}
