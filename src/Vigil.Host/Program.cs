using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Localization;
using Vigil.Core;
using Vigil.Host.Application;
using Vigil.Host.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Vigil.Host.Integration;
using Vigil.Host.Persistence;

Program.Build(args).Run();

public partial class Program
{
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? setup = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            ApplicationName = typeof(Program).Assembly.GetName().Name
        });
        builder.WebHost.UseStaticWebAssets();
        setup?.Invoke(builder);
        var port = builder.Configuration.GetValue("Vigil:Port", 5188);
        builder.WebHost.ConfigureKestrel(options => options.ListenLocalhost(port));
        var data = Path.GetFullPath(builder.Configuration["Vigil:Data"] ?? "data/runtime");
        Directory.CreateDirectory(data);
        builder.Services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(data, "keys")))
            .SetApplicationName("Vigil");
        builder.Services.AddSingleton(Contract.Load(Path.Combine(AppContext.BaseDirectory, "contracts/opcua-interface-v1.json")));
        builder.Services.AddSingleton(_ => new VigilStore(Path.Combine(data, "vigil.db")));
        builder.Services.AddSingleton<ArchiveCatalog>();
        builder.Services.AddSingleton<Historian>();
        builder.Services.AddHostedService(provider => provider.GetRequiredService<Historian>());
        builder.Services.AddSingleton<InterlockClient>();
        builder.Services.AddHostedService(provider => provider.GetRequiredService<InterlockClient>());
        builder.Services.AddScoped<Supervision>();
        builder.Services.AddScoped<ArchiveReview>();
        builder.Services.AddSingleton<PasswordHasher<LocalUser>>();
        builder.Services.AddLocalization();
        builder.Services.AddRazorComponents().AddInteractiveServerComponents();
        builder.Services.AddCascadingAuthenticationState();
        builder.Services.AddScoped<AuthenticationStateProvider, CircuitIdentity>();
        builder.Services.AddScoped<BrowserApi>();
        builder.Services.AddAntiforgery(options =>
        {
            options.HeaderName = "X-Vigil-CSRF";
            options.Cookie.SameSite = SameSiteMode.Strict;
        });
        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
        {
            options.Cookie.Name = "Vigil.Session";
            options.LoginPath = "/sign-in";
            options.AccessDeniedPath = "/sign-in";
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.HttpOnly = true;
            options.ExpireTimeSpan = TimeSpan.FromHours(8);
            options.SlidingExpiration = false;
            options.Events.OnRedirectToLogin = context => ApiChallenge(context, 401);
            options.Events.OnRedirectToAccessDenied = context => ApiChallenge(context, 403);
            options.Events.OnValidatePrincipal = async context =>
            {
                var name = context.Principal?.Identity?.Name;
                var user = name is null ? null : context.HttpContext.RequestServices.GetRequiredService<VigilStore>().User(name);
                if (user is not { Enabled: true } || user.Stamp != context.Principal?.FindFirstValue("vigil:stamp"))
                {
                    context.RejectPrincipal();
                    await context.HttpContext.SignOutAsync();
                }
            };
        });
        builder.Services.AddAuthorization(options =>
        {
            foreach (var role in new[] { Roles.Operator, Roles.Engineer, Roles.Administrator })
                options.AddPolicy(role, policy => policy.RequireRole(role));
        });
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = 429;
            options.AddPolicy("login", _ => RateLimitPartition.GetFixedWindowLimiter("local-login", _ =>
                new FixedWindowRateLimiterOptions { PermitLimit = 12, Window = TimeSpan.FromMinutes(1) }));
        });

        var app = builder.Build();
        app.UseExceptionHandler(error => error.Run(context => Results.Problem().ExecuteAsync(context)));
        app.Use(async (context, next) =>
        {
            if (context.Request.Host.Host is not ("localhost" or "127.0.0.1" or "[::1]"))
            {
                context.Response.StatusCode = 400;
                return;
            }
            await next(context);
        });
        app.UseRequestLocalization(new RequestLocalizationOptions()
            .SetDefaultCulture("en").AddSupportedCultures("en", "de").AddSupportedUICultures("en", "de"));
        app.UseRateLimiter();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseAntiforgery();
        app.MapStaticAssets();
        app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

        var accounts = app.Services.GetRequiredService<VigilStore>();
        var passwordHasher = app.Services.GetRequiredService<PasswordHasher<LocalUser>>();
        var bootstrap = builder.Configuration["Vigil:BootstrapPassword"];
        if (bootstrap is not null && accounts.User("admin") is null)
        {
            if (bootstrap.Length is < 12 or > 128)
                throw new InvalidOperationException("Vigil bootstrap secret must have 12–128 characters.");
            var admin = new LocalUser("admin", "", Roles.Administrator, Guid.NewGuid().ToString("D"), true);
            accounts.CreateUser(admin with { Hash = passwordHasher.HashPassword(admin, bootstrap) }, "local-bootstrap", "startup");
        }
        else if (accounts.User("admin") is null)
            app.Logger.LogInformation("Set Vigil__BootstrapPassword for first-run local administrator creation.");

        var api = app.MapGroup("/api");
        api.MapGet("/session/token", (HttpContext context, IAntiforgery antiforgery) =>
            Results.Ok(new { token = antiforgery.GetAndStoreTokens(context).RequestToken }));
        var changes = api.MapGroup("").AddEndpointFilter(async (context, next) =>
        {
            var antiforgery = context.HttpContext.RequestServices.GetRequiredService<IAntiforgery>();
            try { await antiforgery.ValidateRequestAsync(context.HttpContext); }
            catch (AntiforgeryValidationException) { return Results.BadRequest(new { code = "csrf" }); }
            try { return await next(context); }
            catch (UnauthorizedAccessException) { return Results.Forbid(); }
            catch (ArgumentException exception) { return Results.BadRequest(new { error = exception.Message }); }
        });
        api.MapGet("/session", (ClaimsPrincipal user) => Results.Ok(new
        {
            user = user.Identity?.Name, role = user.FindFirstValue(ClaimTypes.Role),
            culture = CultureInfo.CurrentUICulture.Name
        })).RequireAuthorization();

        changes.MapPost("/session/login", async (Login request, HttpContext context, VigilStore store,
            PasswordHasher<LocalUser> hasher) =>
        {
            var name = request.Name?.Trim();
            var candidate = name is { Length: > 0 and <= 32 } ? store.User(name) : null;
            if (candidate is not { Enabled: true } || request.Password is null || request.Password.Length > 128 ||
                hasher.VerifyHashedPassword(candidate, candidate.Hash, request.Password) == PasswordVerificationResult.Failed)
            {
                store.RecordAudit("anonymous", "authentication.login", "local-session", "denied", context.TraceIdentifier);
                return Results.Unauthorized();
            }
            var principal = new ClaimsPrincipal(new ClaimsIdentity(
                [new(ClaimTypes.Name, candidate.Name), new(ClaimTypes.Role, candidate.Role), new("vigil:stamp", candidate.Stamp),
                 new("vigil:expires", DateTimeOffset.UtcNow.AddHours(8).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture))],
                CookieAuthenticationDefaults.AuthenticationScheme));
            store.RecordAudit(candidate.Name, "authentication.login", "local-session", "accepted", context.TraceIdentifier);
            await context.SignInAsync(principal);
            return Results.NoContent();
        }).RequireRateLimiting("login");

        changes.MapPost("/session/logout", async (HttpContext context, VigilStore store) =>
        {
            store.RecordAudit(context.User.Identity!.Name!, "authentication.logout", "local-session", "accepted", context.TraceIdentifier);
            await context.SignOutAsync();
            return Results.NoContent();
        }).RequireAuthorization();

        changes.MapPost("/locale/{culture}", (string culture, HttpContext context) =>
        {
            if (culture is not ("en" or "de")) return Results.BadRequest();
            context.Response.Cookies.Append(CookieRequestCultureProvider.DefaultCookieName,
                CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(culture)),
                new CookieOptions { IsEssential = true, HttpOnly = true, SameSite = SameSiteMode.Strict, MaxAge = TimeSpan.FromDays(365) });
            return Results.NoContent();
        }).RequireAuthorization();

        changes.MapPost("/users", (CreateUser request, HttpContext context, VigilStore store, PasswordHasher<LocalUser> hasher) =>
        {
            var actor = Vigil.Host.Application.Identity.Require(context.User, Roles.Administrator);
            if (request.Name is null || !Regex.IsMatch(request.Name, "^[A-Za-z0-9_.-]{1,32}$") ||
                request.Password is null || request.Password.Length is < 12 or > 128 || !Roles.Valid(request.Role))
                return Results.BadRequest();
            var user = new LocalUser(request.Name, "", request.Role, Guid.NewGuid().ToString("D"), true);
            return store.CreateUser(user with { Hash = hasher.HashPassword(user, request.Password) }, actor, context.TraceIdentifier)
                ? Results.NoContent() : Results.Conflict();
        }).RequireAuthorization(Roles.Administrator);

        var reads = api.MapGroup("").RequireAuthorization();
        reads.MapGet("/contract", (Contract contract) => Results.Ok(contract));
        reads.MapGet("/operations", (InterlockClient interlock) => Results.Ok(new
        {
            connection = interlock.Snapshot, freshness = interlock.Freshness, observationSilenceMs = interlock.ObservationSilenceMs
        }));
        reads.MapGet("/diagnostics", (InterlockClient interlock, Historian historian) => Results.Ok(new
        {
            connection = interlock.Snapshot, ingestion = historian.Metrics,
            release = Contract.Release, checksum = Contract.Sha256
        })).RequireAuthorization(Roles.Engineer);
        reads.MapGet("/audit", (VigilStore store) => store.AuditHistory()).RequireAuthorization(Roles.Engineer);

        changes.MapPost("/operations/commands/{target}", async (string target, ValueRequest request, HttpContext context,
            Supervision supervision, CancellationToken ct) =>
        {
            var result = await supervision.CommandAsync(context.User, target, request.Value, context.TraceIdentifier, ct);
            return Results.Json(result, statusCode: result.Outcome switch
            {
                WriteOutcome.Accepted => 200, WriteOutcome.InvalidPayload => 400, WriteOutcome.InvalidState => 409,
                WriteOutcome.Unavailable => 503, WriteOutcome.Rejected => 422, _ => 502
            });
        }).RequireAuthorization(policy => policy.RequireRole(Roles.Operator, Roles.Engineer));

        reads.MapGet("/alarms", (bool? active, bool? reviewed, long? before, DateTimeOffset? from,
            DateTimeOffset? to, VigilStore store) => store.Alarms(active, reviewed, before, from, to));
        changes.MapPost("/alarms/{id:long}/acknowledge", (long id, NoteRequest request, HttpContext context, Supervision supervision) =>
            supervision.Acknowledge(context.User, id, request.Note, context.TraceIdentifier)
                ? Results.NoContent() : Results.Conflict()).RequireAuthorization(Roles.Operator);
        reads.MapGet("/alarms/export", (bool? active, bool? reviewed, long? before, DateTimeOffset? from,
            DateTimeOffset? to, VigilStore store, Contract contract) =>
        {
            var rows = store.Alarms(active, reviewed, before, from, to).Select(alarm => new string?[]
            {
                alarm.Id.ToString(CultureInfo.InvariantCulture), contract.Faults.ElementAtOrDefault(alarm.Fault),
                alarm.Occurred.ToString("O"), alarm.Cleared?.ToString("O"), alarm.Reviewer,
                alarm.Acknowledged?.ToString("O"), alarm.Note, "Interlock"
            });
            return Results.File(Csv.Encode(rows.Prepend(
                ["id", "fault", "occurredUtc", "clearedUtc", "reviewer", "acknowledgedUtc", "note", "source"]).ToArray()),
                "text/csv; charset=utf-8", "vigil-alarms.csv");
        });

        reads.MapGet("/history", (string signals, DateTimeOffset from, DateTimeOffset to, int? points, bool? csv,
            Contract contract, VigilStore store, CancellationToken ct) =>
        {
            var selection = signals.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Distinct(StringComparer.Ordinal).ToArray();
            var limit = points ?? 1000;
            if (selection.Length is < 1 or > 6 || limit is < 16 or > 2000 ||
                to <= from || to - from > TimeSpan.FromDays(7)) return Results.BadRequest();
            var definitions = selection.Select(id => contract.Nodes.FirstOrDefault(node => node.Id == id)).ToArray();
            if (definitions.Any(signal => signal is null)) return Results.BadRequest();
            var series = new Dictionary<string, IReadOnlyList<Observation>>();
            foreach (var signal in definitions.OfType<Signal>())
            {
                var observations = store.ReadSignal(signal, from, to, 120001, ct);
                if (observations.Count > 120000) return Results.UnprocessableEntity(new { code = "narrow-range" });
                series.Add(signal.Id, csv == true ? observations : Series.PreserveExtrema(observations, limit, row => row.PlotValue));
            }
            if (csv != true) return Results.Ok(new
            {
                provenance = "persisted-interlock", timeBasis = "acquisition-utc", series,
                alarms = store.Alarms(from: from, to: to)
            });
            if (series.Sum(entry => entry.Value.Count) > 50000)
                return Results.UnprocessableEntity(new { code = "narrow-export-range" });
            var rows = series.Values.SelectMany(entry => entry).Select(item => new string?[]
            {
                item.Signal, item.Type, item.Value, item.Unit, item.Status.ToString("X8"), item.SourceTime?.ToString("O"),
                item.AcquiredTime.ToString("O"), item.Session.ToString(), "Interlock"
            });
            return Results.File(Csv.Encode(rows.Prepend(
                ["signal", "type", "value", "unit", "opcStatusHex", "sourceUtc", "acquiredUtc", "session", "source"]).ToArray()),
                "text/csv; charset=utf-8", "vigil-history.csv");
        });

        reads.MapGet("/archive", (ArchiveCatalog catalog, VigilStore store) => catalog.Records.Select(record => new
        {
            record.Id, record.Group, record.Equipment, record.RecordedAt, review = store.GetReview(record.Id)
        }));
        reads.MapGet("/archive/{id}", (string id, ArchiveReview reviews, VigilStore store) =>
            reviews.Find(id) is { } record
                ? Results.Ok(new { provenance = "fictional-training-archive", record, review = store.GetReview(id) })
                : Results.NotFound());
        reads.MapGet("/archive/{id}/report", (string id, ArchiveReview reviews, VigilStore store) =>
            reviews.Find(id) is { } record
                ? Results.Json(new { provenance = "fictional-training-archive", record, review = store.GetReview(id) })
                : Results.NotFound());
        changes.MapPost("/archive/{id}/review", (string id, ReviewRequest request, HttpContext context, ArchiveReview reviews) =>
            reviews.Save(context.User, id, request.Status, request.Note, context.TraceIdentifier)
                ? Results.NoContent() : Results.NotFound()).RequireAuthorization(Roles.Operator);

        reads.MapGet("/users", (VigilStore store) => store.Users()).RequireAuthorization(Roles.Administrator);
        changes.MapPost("/users/{name}/enabled", (string name, EnabledRequest request, HttpContext context, VigilStore store) =>
        {
            var actor = Vigil.Host.Application.Identity.Require(context.User, Roles.Administrator);
            return store.SetUserEnabled(name, request.Enabled, actor, context.TraceIdentifier)
                ? Results.NoContent() : Results.Conflict();
        }).RequireAuthorization(Roles.Administrator);
        reads.MapGet("/archive/events", (ArchiveReview reviews) => Results.Ok(reviews.Events()));
        changes.MapPost("/archive/{id}/events/{index:int}/acknowledge",
            (string id, int index, NoteRequest request, HttpContext context, ArchiveReview reviews) =>
                reviews.Acknowledge(context.User, id, index, request.Note, context.TraceIdentifier)
                    ? Results.NoContent() : Results.Conflict()).RequireAuthorization(Roles.Operator);

        reads.MapGet("/evidence/{name}", (string name) =>
        {
            if (name is not ("backend-60s.json" or "backend-900s.json" or "BACKEND.md" or "ACCEPTANCE.md"))
                return Results.NotFound();
            var path = Path.Combine(AppContext.BaseDirectory, "evidence", name);
            return File.Exists(path) ? Results.File(path, name.EndsWith(".json") ? "application/json" : "text/markdown", name)
                : Results.NotFound();
        }).RequireAuthorization(Roles.Engineer);
        return app;
    }

    private static Task ApiChallenge(RedirectContext<CookieAuthenticationOptions> context, int status)
    {
        if (context.Request.Path.StartsWithSegments("/api")) context.Response.StatusCode = status;
        else context.Response.Redirect(context.RedirectUri);
        return Task.CompletedTask;
    }
}
public sealed record Login(string? Name, string? Password);
public sealed record CreateUser(string Name, string Role, string Password);
public sealed record ValueRequest(JsonElement Value);
public sealed record NoteRequest(string? Note);
public sealed record ReviewRequest(string Status, string Note);
public sealed record EnabledRequest(bool Enabled);
