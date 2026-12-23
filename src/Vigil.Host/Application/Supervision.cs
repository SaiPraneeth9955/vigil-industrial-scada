using System.Security.Claims;
using System.Text.Json;
using Vigil.Core;
using Vigil.Host.Integration;
using Vigil.Host.Persistence;

namespace Vigil.Host.Application;

public static class Roles
{
    public const string Viewer = "Viewer";
    public const string Operator = "Operator";
    public const string Engineer = "Engineer";
    public const string Administrator = "Administrator";
    public static bool Valid(string role) => role is Viewer or Operator or Engineer or Administrator;
}

public sealed class Supervision(Contract contract, InterlockClient client, VigilStore store)
{
    public async Task<WriteResult> CommandAsync(ClaimsPrincipal user, string target, JsonElement value,
        string correlation, CancellationToken ct)
    {
        var actor = Identity.Require(user, target == "Injection" ? Roles.Engineer : Roles.Operator);
        var request = ParcelWrite.Parse(contract, target, value);
        var auditTarget = request is null ? "invalid-command"
            : request.Target + "=" + request.Value;
        store.RecordAudit(actor, "parcel.write.request", auditTarget, "attempted", correlation);
        var result = request is null ? new WriteResult(WriteOutcome.InvalidPayload) : await client.WriteAsync(request, ct);
        var outcome = result.Status is { } status ? $"{result.Outcome} (0x{status:X8})" : result.Outcome.ToString();
        store.RecordAudit(actor, "parcel.write.outcome", auditTarget, outcome, correlation);
        return result;
    }

    public bool Acknowledge(ClaimsPrincipal user, long id, string? note, string correlation)
    {
        var actor = Identity.Require(user, Roles.Operator);
        if (note is { Length: > 500 }) throw new ArgumentException("Review note exceeds 500 characters.");
        return store.Acknowledge(id, actor, note, correlation);
    }
}

// This application service depends on archival data and review storage only.
public sealed record ArchiveJournalEvent(string Id, int Event, ArchiveEvent Occurrence, ArchiveAcknowledgment? Review);
public sealed class ArchiveReview(ArchiveCatalog catalog, VigilStore store)
{
    public ArchiveRecord? Find(string id) => catalog.Records.FirstOrDefault(record => record.Id == id);

    public IEnumerable<ArchiveJournalEvent> Events()
    {
        var reviewed = store.ArchiveAcknowledgments().ToLookup(item => (item.RecordId, item.Event));
        return catalog.Records.SelectMany(record => record.Events.Select((item, index) =>
            new ArchiveJournalEvent(record.Id, index, item, reviewed[(record.Id, index)].SingleOrDefault())));
    }

    public bool Acknowledge(ClaimsPrincipal user, string recordId, int index, string? note, string correlation)
    {
        var actor = Identity.Require(user, Roles.Operator);
        if (Find(recordId) is not { } record || index < 0 || index >= record.Events.Count ||
            note is { Length: > 500 })
            throw new ArgumentException("Provide an existing archive event and a note of up to 500 characters.");
        return store.AcknowledgeArchive(recordId, index, actor, note, correlation);
    }

    public bool Save(ClaimsPrincipal user, string recordId, string status, string note, string correlation)
    {
        var actor = Identity.Require(user, Roles.Operator);
        if (Find(recordId) is null) return false;
        if (status is not ("Reviewed" or "Needs follow-up") || note is null || note.Length > 500)
            throw new ArgumentException("Choose a review status and supply at most 500 characters.");
        store.SaveReview(recordId, status, note, actor, correlation);
        return true;
    }
}

public static class Identity
{
    public static string Require(ClaimsPrincipal user, string role) =>
        user.Identity is { IsAuthenticated: true, Name: { } name } && user.IsInRole(role)
            ? name : throw new UnauthorizedAccessException();
}
