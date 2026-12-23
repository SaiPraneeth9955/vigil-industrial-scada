using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

namespace Vigil.Tests;

public sealed partial class HostTests
{
    [Fact]
    public async Task HttpEnforcesAuthenticationRolesAntiforgeryAndArchiveBoundaries()
    {
        await using var fixture = await HostFixture.Start();
        using var session = fixture.NewSession();
        Assert.Equal(HttpStatusCode.Unauthorized, (await session.GetAsync("/api/operations")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await session.PostAsJsonAsync("/api/session/login", new { Name = "x", Password = "x" })).StatusCode);
        await fixture.Login(session, "admin");
        using var adminCommand = await session.PostAsJsonAsync("/api/operations/commands/Command", new { Value = 1 });
        Assert.Equal(HttpStatusCode.Forbidden, adminCommand.StatusCode);
        await fixture.Create(session, "viewer", "Viewer");
        await fixture.Create(session, "operator", "Operator");

        using var viewer = fixture.NewSession();
        await fixture.Login(viewer, "viewer");
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync("/api/archive/AR-25-001")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync("/api/diagnostics")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await viewer.PostAsJsonAsync("/api/operations/commands/Command", new { Value = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await viewer.PostAsJsonAsync("/api/archive/AR-25-001/review", new { Status = "Reviewed", Note = "note" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await viewer.PostAsync("/api/locale/de", null)).StatusCode);
        var info = await viewer.GetFromJsonAsync<JsonElement>("/api/session");
        Assert.Equal("de", info.GetProperty("culture").GetString());

        using var operatorClient = fixture.NewSession();
        await fixture.Login(operatorClient, "operator");
        Assert.Equal(HttpStatusCode.Forbidden,
            (await operatorClient.PostAsJsonAsync("/api/operations/commands/Injection", new { Value = 4 })).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed,
            (await operatorClient.PostAsJsonAsync("/api/archive/AR-25-001/command", new { Value = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await operatorClient.PostAsJsonAsync("/api/archive/AR-25-001/review", new { Status = "Reviewed", Note = "checked" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await operatorClient.PostAsJsonAsync(
            "/api/archive/AR-25-001/events/0/acknowledge", new { Note = "checked" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await operatorClient.PostAsJsonAsync(
            "/api/archive/AR-25-001/events/0/acknowledge", new { Note = "second reviewer" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await session.PostAsJsonAsync("/api/users/viewer/enabled", new { Enabled = false })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await viewer.GetAsync("/api/archive")).StatusCode);
    }

    [WireFact]
    public async Task WireReadsAllNodesPersistsDataAndObservesAuthoritativeWrites()
    {
        await using var daemon = DaemonProcess.FromEnvironment();
        await using var fixture = await HostFixture.Start();
        using var admin = fixture.NewSession();
        await fixture.Login(admin, "admin");
        await fixture.Create(admin, "operator", "Operator");
        await fixture.Create(admin, "engineer", "Engineer");
        using var operatorClient = fixture.NewSession();
        await fixture.Login(operatorClient, "operator");
        using var engineer = fixture.NewSession();
        await fixture.Login(engineer, "engineer");
        if (daemon is not null)
        {
            await Wait(async () => (await Snapshot(engineer)).GetProperty("state").GetInt32() == 3);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await Write(operatorClient, "Command", 1)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await engineer.GetAsync("/api/archive/AR-25-001")).StatusCode);
            await daemon.Start();
        }
        await Wait(async () => (await Snapshot(engineer)).GetProperty("state").GetInt32() == 2);
        var online = await Snapshot(engineer);
        Assert.Equal(24, online.GetProperty("validatedNodes").GetInt32());
        Assert.True(online.GetProperty("publishingMs").GetDouble() > 0);
        Assert.Equal(24, online.GetProperty("signals").EnumerateObject().Count());
        Assert.Equal("0", Signal(online, "State"));
        Assert.Equal(HttpStatusCode.BadRequest, (await Write(operatorClient, "SpeedTarget", 4)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Write(operatorClient, "Command", 2)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Write(operatorClient, "Command", 1)).StatusCode);
        await Wait(async () => Signal(await Snapshot(engineer), "State") == "1");
        Assert.Equal(HttpStatusCode.OK, (await Write(operatorClient, "Command", 2)).StatusCode);
        await Wait(async () => Signal(await Snapshot(engineer), "State") == "2");
        await Wait(async () => double.Parse(Signal(await Snapshot(engineer), "Speed"),
            System.Globalization.CultureInfo.InvariantCulture) > 0.2);

        // Injection 3 freezes the measured source timestamp; diagnostic quality travels separately.
        Assert.Equal(HttpStatusCode.OK, (await Write(engineer, "Injection", 3)).StatusCode);
        await Wait(async () =>
        {
            var result = await engineer.GetFromJsonAsync<JsonElement>("/api/operations");
            return result.GetProperty("freshness").TryGetProperty("Speed", out var status) &&
                status.GetString() == "source-time-frozen";
        });
        Assert.Equal(HttpStatusCode.OK, (await Write(engineer, "Injection", 0)).StatusCode);
        await Wait(async () =>
        {
            var result = await engineer.GetFromJsonAsync<JsonElement>("/api/alarms");
            return result.GetArrayLength() > 0;
        });
        var alarms = await engineer.GetFromJsonAsync<JsonElement>("/api/alarms");
        var alarmId = alarms[0].GetProperty("id").GetInt64();
        var acknowledgment = await operatorClient.PostAsJsonAsync($"/api/alarms/{alarmId}/acknowledge", new { Note = "Wire review" });
        Assert.Equal(HttpStatusCode.NoContent, acknowledgment.StatusCode);

        var now = DateTimeOffset.UtcNow;
        var range = $"from={Uri.EscapeDataString(now.AddMinutes(-2).ToString("O"))}&to={Uri.EscapeDataString(now.AddMinutes(1).ToString("O"))}";
        var history = await engineer.GetFromJsonAsync<JsonElement>($"/api/history?signals=Speed&{range}");
        Assert.True(history.GetProperty("series").GetProperty("Speed").GetArrayLength() > 1);
        var csv = await engineer.GetStringAsync($"/api/history?signals=Speed&{range}&csv=true");
        Assert.Contains("\"Speed\"", csv);
        var audit = await engineer.GetFromJsonAsync<JsonElement>("/api/audit");
        Assert.Contains(audit.EnumerateArray(), row => row.GetProperty("action").GetString() == "parcel.write.outcome" &&
            row.GetProperty("outcome").GetString()!.StartsWith("Accepted", StringComparison.Ordinal));

        if (daemon is not null)
        {
            await daemon.Stop();
            await Wait(async () => (await Snapshot(engineer)).GetProperty("provenance").GetString() == "cached");
            await daemon.Start();
            await Wait(async () =>
            {
                var replacement = await Snapshot(engineer);
                return replacement.GetProperty("state").GetInt32() == 2 &&
                    replacement.GetProperty("session").GetString() != online.GetProperty("session").GetString();
            });
            Assert.Equal("0", Signal(await Snapshot(engineer), "State"));
        }

        await fixture.Restart();
        Assert.Equal(HttpStatusCode.OK, (await engineer.GetAsync("/api/session")).StatusCode);
        var persisted = await engineer.GetFromJsonAsync<JsonElement>($"/api/history?signals=Speed&{range}");
        Assert.Contains(persisted.GetProperty("series").GetProperty("Speed").EnumerateArray(),
            sample => sample.GetProperty("session").GetString() == online.GetProperty("session").GetString());
    }

    private static async Task Wait(Func<Task<bool>> condition)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(14));
        while (!await condition()) await Task.Delay(150, stop.Token);
    }

    private static Task<HttpResponseMessage> Write(HttpClient client, string node, int value) =>
        client.PostAsJsonAsync("/api/operations/commands/" + node, new { Value = value });

    private static string Signal(JsonElement snapshot, string id) =>
        snapshot.GetProperty("signals").GetProperty(id).GetProperty("value").GetString() ?? "";

    private static async Task<JsonElement> Snapshot(HttpClient client)
    {
        var data = await client.GetFromJsonAsync<JsonElement>("/api/diagnostics");
        return data.GetProperty("connection").Clone();
    }

    private sealed class WireFactAttribute : FactAttribute
    {
        public WireFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("VIGIL_WIRE_TEST") != "1")
                Skip = "Requires a freshly started pinned Interlock daemon with Idle equipment.";
        }
    }

    private sealed class HostFixture(WebApplication initial, Func<WebApplication> build, Uri url, string folder, string password) : IAsyncDisposable
    {
        private WebApplication app = initial;

        public async Task Restart()
        {
            await app.StopAsync();
            await app.DisposeAsync();
            app = build();
            await app.StartAsync();
        }

        public static async Task<HostFixture> Start()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            var folder = Path.Combine(Path.GetTempPath(), "vigil-host-test-" + Guid.NewGuid());
            var password = "Local-" + Guid.NewGuid().ToString("N");
            WebApplication Build() => Program.Build([], builder =>
            {
                builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Vigil:Port"] = port.ToString(), ["Vigil:Data"] = folder,
                    ["Vigil:BootstrapPassword"] = password
                });
            });
            var app = Build();
            await app.StartAsync();
            return new(app, Build, new Uri($"http://127.0.0.1:{port}"), folder, password);
        }

        public HttpClient NewSession() => new(new HttpClientHandler { UseCookies = true, AllowAutoRedirect = false })
        {
            BaseAddress = url
        };

        public async Task Login(HttpClient session, string name)
        {
            await SetToken(session);
            using var response = await session.PostAsJsonAsync("/api/session/login", new { Name = name, Password = password });
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            await SetToken(session);
        }

        public async Task Create(HttpClient session, string name, string role)
        {
            using var response = await session.PostAsJsonAsync("/api/users", new { Name = name, Role = role, Password = password });
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }

        private static async Task SetToken(HttpClient client)
        {
            var token = await client.GetFromJsonAsync<JsonElement>("/api/session/token");
            client.DefaultRequestHeaders.Remove("X-Vigil-CSRF");
            client.DefaultRequestHeaders.Add("X-Vigil-CSRF", token.GetProperty("token").GetString());
        }

        public async ValueTask DisposeAsync()
        {
            await app.StopAsync();
            await app.DisposeAsync();
            var connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = Path.Combine(folder, "vigil.db"),
                DefaultTimeout = 3
            }.ToString();
            using var pool = new SqliteConnection(connectionString);
            SqliteConnection.ClearPool(pool);
            Directory.Delete(folder, recursive: true);
        }
    }

    private sealed class DaemonProcess(string executable, string? distribution) : IAsyncDisposable
    {
        private Process? process;
        private int? linuxPid;

        public static DaemonProcess? FromEnvironment() =>
            Environment.GetEnvironmentVariable("VIGIL_WIRE_DAEMON_EXE") is { Length: > 0 } path
                ? new(path, Environment.GetEnvironmentVariable("VIGIL_WIRE_DAEMON_WSL"))
                : null;

        public async Task Start()
        {
            var options = new ProcessStartInfo(distribution is null ? executable : "wsl.exe")
            {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true
            };
            if (distribution is not null)
                foreach (var arg in new[] { "-d", distribution, "--exec", "sh", "-c", "echo $$; exec \"$1\"", "vigil-daemon", executable })
                    options.ArgumentList.Add(arg);
            process = Process.Start(options) ?? throw new InvalidOperationException("Interlock did not start.");
            if (distribution is not null)
                linuxPid = int.Parse((await process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(8)))!);
            _ = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
        }

        public async Task Stop()
        {
            if (process is null) return;
            if (!process.HasExited)
            {
                if (distribution is not null && linuxPid is { } ownedPid)
                {
                    var options = new ProcessStartInfo("wsl.exe") { UseShellExecute = false, CreateNoWindow = true };
                    foreach (var arg in new[] { "-d", distribution, "--exec", "kill", "-TERM", ownedPid.ToString() })
                        options.ArgumentList.Add(arg);
                    using var shutdown = Process.Start(options)!;
                    await shutdown.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
                    Assert.Equal(0, shutdown.ExitCode);
                }
                else process.Kill();
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
            }
            process.Dispose();
            process = null;
            linuxPid = null;
        }

        public async ValueTask DisposeAsync() => await Stop();
    }
}
