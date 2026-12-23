namespace Vigil.Core;

// These readings are deterministic document-review fixtures, independent of parcel telemetry.
public sealed record ArchiveReading(DateTimeOffset RecordedAt, string Signal, int? Reading, string Quality);
public sealed record ArchiveEvent(DateTimeOffset RecordedAt, string Severity, string Description);
public sealed record ArchiveRecord(string Id, string Group, string Equipment, DateTimeOffset RecordedAt,
    IReadOnlyList<ArchiveReading> Readings, IReadOnlyList<ArchiveEvent> Events);

public sealed class ArchiveCatalog
{
    private readonly IReadOnlyList<ArchiveRecord> records = Array.AsReadOnly(
        Enumerable.Range(1, 8).Select(Create).ToArray());

    public IReadOnlyList<ArchiveRecord> Records => records;

    private static ArchiveRecord Create(int index)
    {
        var start = new DateTimeOffset(2025, 9, index + 8, 8, 0, 0, TimeSpan.Zero);
        var readings = Enumerable.Range(0, 48).SelectMany(i => new[]
        {
            new ArchiveReading(start.AddMinutes(5 * i), "Recorder channel A",
                i == 21 ? null : 50 + (17 * i + 11 * index) % 13, i == 21 ? "Missing" : "Recorded"),
            new ArchiveReading(start.AddMinutes(5 * i), "Recorder channel B",
                35 + (11 * i + 7 * index) % 9, i == 22 ? "Uncertain" : "Recorded")
        }).ToArray();
        ArchiveEvent[] events =
        [
            new(start.AddMinutes(105), "Warning", "Observation missing from the archived record."),
            new(start.AddMinutes(110), "Advisory", "Recorder marked one observation uncertain.")
        ];
        return new($"AR-25-{index:000}", index <= 4 ? "Archive series A" : "Archive series B",
            $"Training unit {(index % 2) + 1:00}", start, Array.AsReadOnly(readings), Array.AsReadOnly(events));
    }
}
