using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Vigil.Tests;

public sealed partial class HostTests
{
    [BenchmarkFact]
    public async Task BackendBenchmark()
    {
        await using var daemon = DaemonProcess.FromEnvironment()
            ?? throw new InvalidOperationException("Set VIGIL_WIRE_DAEMON_EXE to the pinned Interlock binary.");
        await daemon.Start();
        await using var fixture = await HostFixture.Start();
        using var admin = fixture.NewSession();
        await fixture.Login(admin, "admin");
        await fixture.Create(admin, "operator", "Operator");
        await fixture.Create(admin, "engineer", "Engineer");
        using var operatorClient = fixture.NewSession();
        await fixture.Login(operatorClient, "operator");
        using var engineer = fixture.NewSession();
        await fixture.Login(engineer, "engineer");
        await Wait(async () => (await Snapshot(engineer)).GetProperty("state").GetInt32() == 2);
        Assert.Equal(HttpStatusCode.OK, (await Write(operatorClient, "Command", 1)).StatusCode);
        await Wait(async () => Signal(await Snapshot(engineer), "State") == "1");
        Assert.Equal(HttpStatusCode.OK, (await Write(operatorClient, "Command", 2)).StatusCode);
        await Wait(async () => Signal(await Snapshot(engineer), "State") == "2");

        var seconds = int.TryParse(Environment.GetEnvironmentVariable("VIGIL_BENCH_SECONDS"), out var duration)
            ? Math.Clamp(duration, 15, 900) : 60;
        var started = DateTimeOffset.UtcNow;
        var samples = new List<BenchmarkSample>();
        var clock = Stopwatch.StartNew();
        using var process = Process.GetCurrentProcess();
        using var pace = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (clock.Elapsed < TimeSpan.FromSeconds(seconds) && await pace.WaitForNextTickAsync())
        {
            var target = samples.Count % 2 == 0 ? 0.8 : 0.9;
            var writeStart = Stopwatch.GetTimestamp();
            using var response = await operatorClient.PostAsJsonAsync("/api/operations/commands/SpeedTarget",
                new { Value = target });
            response.EnsureSuccessStatusCode();
            var write = await response.Content.ReadFromJsonAsync<JsonElement>();
            await Wait(async () => Signal(await Snapshot(engineer), "SpeedTarget") == target.ToString(
                System.Globalization.CultureInfo.InvariantCulture));
            var observedMs = Stopwatch.GetElapsedTime(writeStart).TotalMilliseconds;

            var elapsed = Stopwatch.GetTimestamp();
            var diagnostics = await engineer.GetFromJsonAsync<JsonElement>("/api/diagnostics");
            var diagnosticsMs = Stopwatch.GetElapsedTime(elapsed).TotalMilliseconds;
            elapsed = Stopwatch.GetTimestamp();
            var range = $"from={Uri.EscapeDataString(started.ToString("O"))}&to={Uri.EscapeDataString(DateTimeOffset.UtcNow.ToString("O"))}";
            var history = await engineer.GetFromJsonAsync<JsonElement>($"/api/history?signals=Speed,Drive&points=500&{range}");
            var historyMs = Stopwatch.GetElapsedTime(elapsed).TotalMilliseconds;

            var ingestion = diagnostics.GetProperty("ingestion");
            process.Refresh();
            samples.Add(new(clock.Elapsed.TotalSeconds, write.GetProperty("roundTripMs").GetDouble(),
                observedMs, diagnosticsMs, historyMs, ingestion.GetProperty("lastCommitMs").GetDouble(),
                ingestion.GetProperty("queueDepth").GetInt32(), ingestion.GetProperty("inserted").GetInt64(),
                ingestion.GetProperty("dropped").GetInt64(), ingestion.GetProperty("failed").GetInt64(),
                history.GetProperty("series").GetProperty("Speed").GetArrayLength(), process.WorkingSet64,
                process.TotalProcessorTime.TotalMilliseconds));
        }

        var data = new
        {
            utc = started, durationSeconds = clock.Elapsed.TotalSeconds, interlockRelease = Core.Contract.Release,
            runtime = RuntimeInformation.FrameworkDescription, os = RuntimeInformation.OSDescription,
            workload = "Running simulated parcel line. Each second: target Write, poll observed target, diagnostics GET, and two-signal history query.",
            cpuScope = "Vigil runs in the xUnit test process; memory and CPU include the test runner.",
            milliseconds = "Client Stopwatch. Write-to-observed includes 150 ms polling. Sampled last commit is a gauge.",
            samples
        };
        var output = Environment.GetEnvironmentVariable("VIGIL_BENCH_OUT")!;
        File.WriteAllText(output, JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }));
        Assert.NotEmpty(samples);
    }

    private sealed record BenchmarkSample(double ElapsedSeconds, double WriteRoundTripMs, double WriteObservedMs,
        double DiagnosticsMs, double HistoryMs, double LastCommitMs, int QueueDepth, long Persisted,
        long Dropped, long Failed, int SpeedPlotRows, long TestHostWorkingSetBytes, double TestHostCpuMs);

    private sealed class BenchmarkFactAttribute : FactAttribute
    {
        public BenchmarkFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("VIGIL_BENCH_OUT")))
                Skip = "Set VIGIL_BENCH_OUT to opt in to the bounded backend benchmark.";
        }
    }
}
