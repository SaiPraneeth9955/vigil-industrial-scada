using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server;
using Microsoft.JSInterop;
using Vigil.Core;
using Vigil.Host.Persistence;

namespace Vigil.Host.Components;

public sealed class UiText
{
    public static string Time(DateTimeOffset? time) => time?.UtcDateTime.ToString("G", CultureInfo.CurrentCulture) ?? "—";
    public static string Clock(DateTimeOffset? time) => time?.UtcDateTime.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) ?? "—";

    public static string Value(Observation? sample) => sample?.Value is not { } value ? "—" :
        sample.Type is "Float" or "Double" && double.TryParse(value, CultureInfo.InvariantCulture, out var number)
            ? number.ToString("0.##", CultureInfo.CurrentCulture) : value;
}

public sealed record BrowserResponse(int Status, JsonElement Data)
{
    public bool Ok => Status is >= 200 and < 300;
}

public sealed class BrowserApi(IJSRuntime js)
{
    public ValueTask<BrowserResponse> Post(string path, object? body = null) =>
        js.InvokeAsync<BrowserResponse>("vigil.post", path, body);

    public ValueTask<bool> Download(string path, string title) =>
        js.InvokeAsync<bool>("vigil.download", path, title);
}

public sealed class CircuitIdentity(ILoggerFactory logger, VigilStore store)
    : RevalidatingServerAuthenticationStateProvider(logger)
{
    protected override TimeSpan RevalidationInterval => TimeSpan.FromSeconds(15);

    protected override Task<bool> ValidateAuthenticationStateAsync(AuthenticationState state, CancellationToken ct)
    {
        var name = state.User.Identity?.Name;
        var valid = name is not null && store.User(name) is { Enabled: true } record &&
            record.Stamp == state.User.FindFirst("vigil:stamp")?.Value &&
            long.TryParse(state.User.FindFirst("vigil:expires")?.Value, CultureInfo.InvariantCulture, out var expires) &&
            DateTimeOffset.UtcNow.ToUnixTimeSeconds() < expires;

        return Task.FromResult(valid);
    }
}
