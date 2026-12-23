using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;

namespace Vigil.Core;

public sealed record Observation(Guid Session, string Signal, string Type, string? Unit,
    string? Value, DateTimeOffset? SourceTime, DateTimeOffset AcquiredTime, uint Status,
    bool MeasurementStatus)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool ArrivedOutOfOrder { get; init; }

    public double? PlotValue => (Status & 0xC0000000) != 0 ? null : Type == "Boolean"
        ? Value switch { "true" => 1, "false" => 0, _ => null }
        : double.TryParse(Value, CultureInfo.InvariantCulture, out var number) ? number : null;
}

public enum LinkState { Waiting, Connecting, Online, Retrying, Stopped }

public sealed record LinkSnapshot(LinkState State, Guid? Session, DateTimeOffset ChangedAt,
    double? PublishingMs, double? MaxSamplingMs, int ValidatedNodes, int Attempts,
    string? Detail, ImmutableDictionary<string, Observation> Signals)
{
    public string Provenance => State == LinkState.Online ? "live" : Signals.Count == 0 ? "unavailable" : "cached";
}

public enum WriteOutcome { Accepted, InvalidPayload, InvalidState, Unavailable, Rejected, Ambiguous }

public sealed record WriteResult(WriteOutcome Outcome, uint? Status = null, double? RoundTripMs = null);

public sealed record ParcelWrite(string Target, object Value)
{
    public static ParcelWrite? Parse(Contract contract, string target, JsonElement value)
    {
        var signal = contract.Nodes.FirstOrDefault(node => node.Id == target && node.Access == "rw");
        if (signal?.Range is not [var min, var max] || value.ValueKind != JsonValueKind.Number)
            return null;

        if (target == "SpeedTarget" && value.TryGetDouble(out var speed) && speed >= min && speed <= max)
            return new(target, (float)speed);

        if (target is "Command" or "Injection" && value.TryGetInt32(out var code) &&
            code >= min && code <= max)
            return new(target, code);

        return null;
    }
}

public static class Series
{
    public static IReadOnlyList<T> PreserveExtrema<T>(IReadOnlyList<T> rows, int budget, Func<T, double?> value)
    {
        if (budget < 5) throw new ArgumentOutOfRangeException(nameof(budget));
        if (rows.Count <= budget) return rows;

        var result = new List<T>(budget) { rows[0] };
        var buckets = (budget - 2) / 3;
        if (buckets == 0) return [rows[0], rows[^1]];
        for (var index = 0; index < buckets; index++)
        {
            var start = 1 + (int)((long)index * (rows.Count - 2) / buckets);
            var end = 1 + (int)((long)(index + 1) * (rows.Count - 2) / buckets);
            int minIndex = -1, maxIndex = -1, gapIndex = -1;
            double min = double.PositiveInfinity, max = double.NegativeInfinity;
            for (var i = start; i < end; i++)
            {
                if (value(rows[i]) is not { } reading)
                {
                    if (gapIndex < 0) gapIndex = i;
                    continue;
                }
                if (reading < min) { min = reading; minIndex = i; }
                if (reading > max) { max = reading; maxIndex = i; }
            }
            foreach (var i in new[] { minIndex, maxIndex, gapIndex }.Where(i => i >= 0).Distinct().Order())
                result.Add(rows[i]);
        }
        result.Add(rows[^1]);
        return result;
    }
}
