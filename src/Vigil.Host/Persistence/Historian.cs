using System.Diagnostics;
using System.Threading.Channels;
using Microsoft.Data.Sqlite;
using Vigil.Core;

namespace Vigil.Host.Persistence;

public sealed record HistorianMetrics(int QueueDepth, int Capacity, long Offered, long Dropped,
    long Inserted, long Duplicates, long Failed, double LastCommitMs);

public sealed class Historian(VigilStore store, ILogger<Historian> logger) : BackgroundService
{
    private const int Capacity = 4096;
    private readonly Channel<Observation> queue = Channel.CreateBounded<Observation>(new BoundedChannelOptions(Capacity)
    {
        SingleReader = true
    });
    private long offered, dropped, inserted, duplicates, failed;
    private double lastCommit;

    public HistorianMetrics Metrics => new(queue.Reader.Count, Capacity, Interlocked.Read(ref offered),
        Interlocked.Read(ref dropped), Interlocked.Read(ref inserted), Interlocked.Read(ref duplicates),
        Interlocked.Read(ref failed), Volatile.Read(ref lastCommit));

    public void Offer(Observation observation)
    {
        Interlocked.Increment(ref offered);
        if (!queue.Writer.TryWrite(observation)) Interlocked.Increment(ref dropped);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var batch = new List<Observation>(256);
        var nextPrune = DateTimeOffset.UtcNow;
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(200));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                Drain(batch);
                if (DateTimeOffset.UtcNow < nextPrune) continue;
                try
                {
                    var removed = store.Prune(DateTimeOffset.UtcNow.AddDays(-7));
                    nextPrune = DateTimeOffset.UtcNow.AddSeconds(removed == 10000 ? 1 : 3600);
                }
                catch (SqliteException error)
                {
                    nextPrune = DateTimeOffset.UtcNow.AddMinutes(1);
                    logger.LogWarning(error, "Historian retention maintenance failed");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        finally
        {
            queue.Writer.TryComplete();
            while (queue.Reader.Count > 0) Drain(batch);
        }
    }

    private void Drain(List<Observation> batch)
    {
        batch.Clear();
        while (batch.Count < batch.Capacity && queue.Reader.TryRead(out var sample)) batch.Add(sample);
        if (batch.Count == 0) return;

        var start = Stopwatch.GetTimestamp();
        try
        {
            var written = store.StoreBatch(batch);
            Interlocked.Add(ref inserted, written);
            Interlocked.Add(ref duplicates, batch.Count - written);
            Volatile.Write(ref lastCommit, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
        catch (SqliteException error)
        {
            Interlocked.Add(ref failed, batch.Count);
            logger.LogError(error, "Historian commit failed for {Count} observations", batch.Count);
        }
    }
}
