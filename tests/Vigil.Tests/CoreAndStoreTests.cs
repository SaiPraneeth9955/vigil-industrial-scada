using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Vigil.Core;
using Vigil.Host.Application;
using Vigil.Host.Integration;
using Vigil.Host.Persistence;

namespace Vigil.Tests;

public sealed class CoreAndStoreTests : IDisposable
{
    private readonly string path = Path.Combine(Path.GetTempPath(), "vigil-test-" + Guid.NewGuid(), "test.db");
    private static readonly Contract Contract = Contract.Load(
        Path.Combine(AppContext.BaseDirectory, "contracts/opcua-interface-v1.json"));

    [Fact]
    public void PinnedContractUsesExactScalarRepresentations()
    {
        Assert.Equal(24, Contract.Nodes.Length);
        var tick = Assert.Single(Contract.Nodes, signal => signal.Id == "Tick");
        Assert.True(tick.Matches(ulong.MaxValue));
        Assert.False(tick.Matches(long.MaxValue));
        var speed = Assert.Single(Contract.Nodes, signal => signal.Id == "Speed");
        Assert.True(speed.Matches(1.1f));
        Assert.False(speed.Matches(1.1));
        Assert.False(speed.Matches(float.NaN));
    }

    [Theory]
    [InlineData("SpeedTarget", "0.2", true)]
    [InlineData("SpeedTarget", "1.5", true)]
    [InlineData("SpeedTarget", "1.5001", false)]
    [InlineData("Command", "2.0", false)]
    [InlineData("Command", "6", true)]
    [InlineData("Command", "7", false)]
    [InlineData("Injection", "0", true)]
    [InlineData("Speed", "0.9", false)]
    [InlineData("Archive", "1", false)]
    public void ValidatesWriteAllowlistAndPayloadTypes(string target, string data, bool valid)
    {
        using var value = JsonDocument.Parse(data);
        Assert.Equal(valid, ParcelWrite.Parse(Contract, target, value.RootElement) is not null);
    }

    [Theory]
    [InlineData("opc.tcp://192.0.2.1:4840")]
    [InlineData("opc.tcp://localhost:4840")]
    [InlineData("opc.tcp://127.0.0.1:4841")]
    public void ConfigurationRejectsEndpointsOutsideTheDemoContract(string endpoint) =>
        Assert.Throws<InvalidOperationException>(() => InterlockClient.RequireLocal(endpoint));

    [Fact]
    public void DownsamplingRetainsExtremaAndBadObservation()
    {
        var rows = Enumerable.Range(0, 200).Select(i => (i, value: (double?)i)).ToArray();
        rows[112] = (112, -1000);
        rows[114] = (114, null);
        rows[117] = (117, 8000);
        var sampled = Series.PreserveExtrema(rows, 32, row => row.value);
        Assert.True(sampled.Count <= 32);
        Assert.Contains((112, -1000d), sampled);
        Assert.Contains((114, null), sampled);
        Assert.Contains((117, 8000d), sampled);
        Assert.Equal(sampled.OrderBy(row => row.i), sampled);
    }

    [Fact]
    public void HistorianReopensAndDeduplicatesWithoutRewritingSourceTime()
    {
        var store = new VigilStore(path);
        var now = DateTimeOffset.UtcNow;
        var session = Guid.NewGuid();
        var reading = new Observation(session, "Speed", "Float", "m/s", "0.8",
            now.AddMinutes(11), now, 0, true);
        var older = reading with { AcquiredTime = now.AddSeconds(1), SourceTime = now.AddMinutes(10), Status = 0x40000000 };
        var afterReconnect = reading with { Session = Guid.NewGuid(), AcquiredTime = now.AddSeconds(2) };
        Assert.Equal(3, store.StoreBatch([reading, reading, older, afterReconnect]));
        var reopened = new VigilStore(path);
        var rows = reopened.ReadSignal(Contract.Nodes.Single(node => node.Id == "Speed"),
            now.AddSeconds(-1), now.AddSeconds(5), 10, CancellationToken.None);
        Assert.Equal(3, rows.Count);
        Assert.Equal(reading.SourceTime!.Value.ToUnixTimeMilliseconds(), rows[0].SourceTime!.Value.ToUnixTimeMilliseconds());
        Assert.True(rows[1].SourceTime < rows[0].SourceTime);
        Assert.Null(rows[1].PlotValue);
        Assert.NotEqual(rows[0].Session, rows[2].Session);
    }

    [Fact]
    public async Task ConcurrentAcknowledgmentCommitsOneReviewerAndDoesNotClearAlarm()
    {
        var store = new VigilStore(path);
        var session = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var raised = new Observation(session, "Fault", "Int32", null, "4", now, now, 0, false);
        store.StoreBatch([raised, raised]);
        var alarm = Assert.Single(store.Alarms());
        var changes = await Task.WhenAll(Enumerable.Range(0, 8).Select(index => Task.Run(() =>
            store.Acknowledge(alarm.Id, $"operator-{index}", null, $"test-{index}"))));
        Assert.Single(changes, changed => changed);
        var reviewed = Assert.Single(store.Alarms());
        Assert.NotNull(reviewed.Acknowledged);
        Assert.Null(reviewed.Cleared);
        Assert.Single(store.AuditHistory(), audit => audit.Outcome == "recorded");
        store.StoreBatch([raised with { Value = "0", SourceTime = now.AddSeconds(1), AcquiredTime = now.AddSeconds(1) }]);
        var reopened = Assert.Single(new VigilStore(path).Alarms());
        Assert.NotNull(reopened.Cleared);
        Assert.Equal(reviewed.Reviewer, reopened.Reviewer);
    }

    [Fact]
    public void FailureToAuditRollsBackReview()
    {
        var store = new VigilStore(path);
        using var sql = new SqliteConnection($"Data Source={path}");
        sql.Open();
        using var command = sql.CreateCommand();
        command.CommandText = """
            CREATE TRIGGER reject_audit BEFORE INSERT ON audit BEGIN SELECT RAISE(ABORT,'test failure'); END;
            """;
        command.ExecuteNonQuery();
        Assert.Throws<SqliteException>(() => store.SaveReview("AR-25-001", "Reviewed", "note", "operator", "request"));
        Assert.Null(store.GetReview("AR-25-001"));
    }

    [Fact]
    public void BoundedHistorianReportsOverflowBeforeConsumerStarts()
    {
        var historian = new Historian(new VigilStore(path), NullLogger<Historian>.Instance);
        var row = new Observation(Guid.NewGuid(), "Speed", "Float", "m/s", "0.3", null, DateTimeOffset.UtcNow, 0, true);
        for (var i = 0; i < historian.Metrics.Capacity + 2; i++) historian.Offer(row);
        Assert.Equal(historian.Metrics.Capacity, historian.Metrics.QueueDepth);
        Assert.Equal(2, historian.Metrics.Dropped);
        historian.Dispose();
    }

    [Fact]
    public async Task HistorianReportsWriteFailureAndDrainsRecoveredBatchOnShutdown()
    {
        var store = new VigilStore(path);
        using var sql = new SqliteConnection($"Data Source={path}");
        sql.Open();
        using var command = sql.CreateCommand();
        command.CommandText = """
            CREATE TRIGGER reject_observation BEFORE INSERT ON observation
            BEGIN SELECT RAISE(ABORT,'simulated database write failure'); END;
            """;
        command.ExecuteNonQuery();

        using var historian = new Historian(store, NullLogger<Historian>.Instance);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var reading = new Observation(Guid.NewGuid(), "Speed", "Float", "m/s", "0.3", null,
            DateTimeOffset.UtcNow, 0, true);
        await historian.StartAsync(deadline.Token);
        try
        {
            historian.Offer(reading);
            while (historian.Metrics.Failed == 0) await Task.Delay(25, deadline.Token);
            Assert.Equal(1, historian.Metrics.Failed);
            command.CommandText = "DROP TRIGGER reject_observation";
            command.ExecuteNonQuery();
            historian.Offer(reading with { Value = "0.5", AcquiredTime = DateTimeOffset.UtcNow });
        }
        finally { await historian.StopAsync(CancellationToken.None); }
        Assert.Equal(1, historian.Metrics.Inserted);
        Assert.Equal(0, historian.Metrics.QueueDepth);
    }

    [Fact]
    public void ArchiveIsDeterministicAndAnIndependentReviewSurface()
    {
        var a = new ArchiveCatalog();
        var b = new ArchiveCatalog();
        Assert.Equal(JsonSerializer.Serialize(a.Records), JsonSerializer.Serialize(b.Records));
        Assert.All(a.Records, record => Assert.Contains(record.Readings, reading => reading.Reading is null));
        Assert.DoesNotContain(typeof(ArchiveReview).GetConstructors().SelectMany(ctor => ctor.GetParameters()),
            parameter => parameter.ParameterType == typeof(InterlockClient));
    }

    [Fact]
    public void CsvQuotesUntrustedTextAndKeepsSignedMeasurements()
    {
        var csv = System.Text.Encoding.UTF8.GetString(Csv.Encode([" +SUM(A1:A2)", "=A1", "-0.5", "a,b\"c"]));
        Assert.Equal("\"' +SUM(A1:A2)\",\"'=A1\",\"-0.5\",\"a,b\"\"c\"\r\n", csv);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        var folder = Path.GetDirectoryName(path)!;
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }
}
