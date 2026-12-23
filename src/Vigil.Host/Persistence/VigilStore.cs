using System.Diagnostics;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Vigil.Core;

namespace Vigil.Host.Persistence;

public sealed record Alarm(long Id, Guid Session, int Fault, DateTimeOffset Occurred,
    DateTimeOffset? Cleared, string? Reviewer, DateTimeOffset? Acknowledged, string? Note);
public sealed record Audit(string Id, string Actor, string Action, string Target,
    DateTimeOffset Time, string Outcome, string Correlation);
public sealed record Review(string RecordId, string Status, string Note, string Actor, DateTimeOffset Time);
public sealed record ArchiveAcknowledgment(string RecordId, int Event, string Actor, DateTimeOffset Time, string? Note);
public sealed record UserSummary(string Name, string Role, bool Enabled);
public sealed record LocalUser(string Name, string Hash, string Role, string Stamp, bool Enabled);

public sealed class VigilStore
{
    private readonly string connectionString;

    public VigilStore(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        connectionString = new SqliteConnectionStringBuilder { DataSource = path, DefaultTimeout = 3 }.ToString();
        using var connection = Open();
        using var schema = Sql(connection, null, """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS observation (
                id INTEGER PRIMARY KEY, session TEXT NOT NULL, signal TEXT NOT NULL,
                type TEXT NOT NULL, unit TEXT, value TEXT, source_ms INTEGER,
                acquired_ms INTEGER NOT NULL, status INTEGER NOT NULL, measurement INTEGER NOT NULL,
                identity TEXT NOT NULL UNIQUE
            );
            CREATE INDEX IF NOT EXISTS ix_observation_query ON observation(signal, acquired_ms, id);
            CREATE INDEX IF NOT EXISTS ix_observation_retention ON observation(acquired_ms);
            CREATE TABLE IF NOT EXISTS alarm (
                id INTEGER PRIMARY KEY, session TEXT NOT NULL, fault INTEGER NOT NULL,
                occurred INTEGER NOT NULL, cleared INTEGER, reviewer TEXT, acknowledged INTEGER, note TEXT
            );
            CREATE UNIQUE INDEX IF NOT EXISTS ix_active_fault ON alarm(fault) WHERE cleared IS NULL;
            CREATE TABLE IF NOT EXISTS audit (
                id TEXT PRIMARY KEY, actor TEXT NOT NULL, action TEXT NOT NULL, target TEXT NOT NULL,
                time INTEGER NOT NULL, outcome TEXT NOT NULL, correlation TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS review (
                record TEXT PRIMARY KEY, status TEXT NOT NULL, note TEXT NOT NULL,
                actor TEXT NOT NULL, time INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS archive_ack (
                record TEXT NOT NULL, event INTEGER NOT NULL, actor TEXT NOT NULL,
                time INTEGER NOT NULL, note TEXT, PRIMARY KEY(record,event)
            );
            CREATE TABLE IF NOT EXISTS local_user (
                name TEXT PRIMARY KEY COLLATE NOCASE, hash TEXT NOT NULL, role TEXT NOT NULL,
                stamp TEXT NOT NULL, enabled INTEGER NOT NULL
            );
            """);
        schema.ExecuteNonQuery();
    }

    public int StoreBatch(IReadOnlyList<Observation> batch)
    {
        using var connection = Open();
        using var tx = connection.BeginTransaction();
        using var command = Sql(connection, tx, """
            INSERT INTO observation(session,signal,type,unit,value,source_ms,acquired_ms,status,measurement,identity)
            VALUES($session,$signal,$type,$unit,$value,$source,$arrival,$status,$measurement,$identity)
            ON CONFLICT(identity) DO NOTHING
            """, ("session", null), ("signal", null), ("type", null), ("unit", null), ("value", null),
            ("source", null), ("arrival", null), ("status", null), ("measurement", null), ("identity", null));
        command.Prepare();
        var inserted = 0;
        foreach (var sample in batch)
        {
            var acquired = sample.AcquiredTime.ToUnixTimeMilliseconds();
            command.Parameters["$session"].Value = sample.Session.ToString("D");
            command.Parameters["$signal"].Value = sample.Signal;
            command.Parameters["$type"].Value = sample.Type;
            command.Parameters["$unit"].Value = Db(sample.Unit);
            command.Parameters["$value"].Value = Db(sample.Value);
            command.Parameters["$source"].Value = Db(sample.SourceTime?.ToUnixTimeMilliseconds());
            command.Parameters["$arrival"].Value = acquired;
            command.Parameters["$status"].Value = (long)sample.Status;
            command.Parameters["$measurement"].Value = sample.MeasurementStatus;
            command.Parameters["$identity"].Value = JsonSerializer.Serialize(new
            {
                sample.Session, sample.Signal, Timestamp = sample.SourceTime ?? sample.AcquiredTime,
                sample.Status, sample.Value
            });
            var written = command.ExecuteNonQuery();
            inserted += written;
            if (written != 0 && !sample.ArrivedOutOfOrder && sample.Signal == "Fault" && sample.Status < 0x40000000 &&
                int.TryParse(sample.Value, out var fault) && fault is >= 0 and <= 7)
                ObserveFault(connection, tx, sample.Session, fault, acquired);
        }
        tx.Commit();
        return inserted;
    }

    private static void ObserveFault(SqliteConnection connection, SqliteTransaction tx, Guid session, int fault, long occurred)
    {
        using var clear = Sql(connection, tx, """
            UPDATE alarm SET cleared=$time WHERE cleared IS NULL AND fault<>$fault AND occurred<=$time;
            """, ("time", occurred), ("fault", fault));
        clear.ExecuteNonQuery();
        if (fault == 0) return;
        using var raise = Sql(connection, tx, """
            INSERT INTO alarm(session,fault,occurred)
            SELECT $session,$fault,$time WHERE NOT EXISTS (SELECT 1 FROM alarm WHERE occurred>$time)
            ON CONFLICT DO NOTHING
            """, ("session", session.ToString("D")), ("fault", fault), ("time", occurred));
        raise.ExecuteNonQuery();
    }

    public int Prune(DateTimeOffset before)
    {
        using var connection = Open();
        using var command = Sql(connection, null, """
            DELETE FROM observation WHERE id IN (
                SELECT id FROM observation WHERE acquired_ms<$before ORDER BY acquired_ms LIMIT 10000
            )
            """, ("before", before.ToUnixTimeMilliseconds()));
        return command.ExecuteNonQuery();
    }

    public IReadOnlyList<Observation> ReadSignal(Signal signal, DateTimeOffset from,
        DateTimeOffset to, int rowLimit, CancellationToken ct)
    {
        using var connection = Open();
        using var command = Sql(connection, null, """
            SELECT session,signal,type,unit,value,source_ms,acquired_ms,status,measurement
            FROM observation WHERE signal=$signal AND acquired_ms BETWEEN $from AND $to
            ORDER BY acquired_ms,id LIMIT $limit
            """, ("signal", signal.Id), ("from", from.ToUnixTimeMilliseconds()),
            ("to", to.ToUnixTimeMilliseconds()), ("limit", rowLimit));
        using var reader = command.ExecuteReader();
        var observations = new List<Observation>();
        while (reader.Read())
        {
            ct.ThrowIfCancellationRequested();
            observations.Add(new(Guid.Parse(reader.GetString(0)), reader.GetString(1), reader.GetString(2),
                StringOrNull(reader, 3), StringOrNull(reader, 4), TimeOrNull(reader, 5),
                Time(reader, 6), checked((uint)reader.GetInt64(7)), reader.GetBoolean(8)));
        }
        return observations;
    }

    public IReadOnlyList<Alarm> Alarms(bool? active = null, bool? reviewed = null, long? before = null,
        DateTimeOffset? from = null, DateTimeOffset? to = null)
    {
        using var connection = Open();
        using var query = Sql(connection, null, """
            SELECT id,session,fault,occurred,cleared,reviewer,acknowledged,note FROM alarm
            WHERE ($active IS NULL OR (cleared IS NULL)=$active)
              AND ($reviewed IS NULL OR (acknowledged IS NOT NULL)=$reviewed)
              AND ($before IS NULL OR id<$before)
              AND ($from IS NULL OR occurred>=$from) AND ($to IS NULL OR occurred<=$to)
            ORDER BY id DESC LIMIT 500
            """, ("active", active), ("reviewed", reviewed), ("before", before),
            ("from", from?.ToUnixTimeMilliseconds()), ("to", to?.ToUnixTimeMilliseconds()));
        using var reader = query.ExecuteReader();
        var alarms = new List<Alarm>();
        while (reader.Read())
            alarms.Add(new(reader.GetInt64(0), Guid.Parse(reader.GetString(1)), reader.GetInt32(2),
                Time(reader, 3), TimeOrNull(reader, 4), StringOrNull(reader, 5),
                TimeOrNull(reader, 6), StringOrNull(reader, 7)));
        return alarms;
    }

    public bool Acknowledge(long id, string actor, string? note, string correlation)
    {
        using var connection = Open();
        using var tx = connection.BeginTransaction();
        using var update = Sql(connection, tx, """
            UPDATE alarm SET reviewer=$actor, acknowledged=$time, note=$note
            WHERE id=$id AND acknowledged IS NULL
            """, ("actor", actor), ("time", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()),
            ("note", note), ("id", id));
        var changed = update.ExecuteNonQuery() == 1;
        InsertAudit(connection, tx, actor, "alarm.acknowledge", id.ToString(),
            changed ? "recorded" : "missing-or-reviewed", correlation);
        tx.Commit();
        return changed;
    }

    public Review? GetReview(string id)
    {
        using var connection = Open();
        using var query = Sql(connection, null,
            "SELECT record,status,note,actor,time FROM review WHERE record=$id", ("id", id));
        using var reader = query.ExecuteReader();
        return reader.Read() ? new(reader.GetString(0), reader.GetString(1), reader.GetString(2),
            reader.GetString(3), Time(reader, 4)) : null;
    }

    public void SaveReview(string id, string status, string note, string actor, string correlation)
    {
        using var connection = Open();
        using var tx = connection.BeginTransaction();
        using var upsert = Sql(connection, tx, """
            INSERT INTO review VALUES($id,$status,$note,$actor,$time)
            ON CONFLICT(record) DO UPDATE SET status=excluded.status,note=excluded.note,
                actor=excluded.actor,time=excluded.time
            """, ("id", id), ("status", status), ("note", note), ("actor", actor),
            ("time", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
        upsert.ExecuteNonQuery();
        InsertAudit(connection, tx, actor, "archive.review", id, status, correlation);
        tx.Commit();
    }

    public IReadOnlyList<ArchiveAcknowledgment> ArchiveAcknowledgments()
    {
        using var connection = Open();
        using var query = Sql(connection, null, "SELECT record,event,actor,time,note FROM archive_ack");
        using var reader = query.ExecuteReader();
        var results = new List<ArchiveAcknowledgment>();
        while (reader.Read())
            results.Add(new(reader.GetString(0), reader.GetInt32(1), reader.GetString(2),
                Time(reader, 3), StringOrNull(reader, 4)));
        return results;
    }

    public bool AcknowledgeArchive(string record, int eventIndex, string actor, string? note, string correlation)
    {
        using var connection = Open();
        using var tx = connection.BeginTransaction();
        using var insert = Sql(connection, tx, """
            INSERT INTO archive_ack VALUES($record,$event,$actor,$time,$note) ON CONFLICT DO NOTHING
            """, ("record", record), ("event", eventIndex), ("actor", actor),
            ("time", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()), ("note", note));
        var changed = insert.ExecuteNonQuery() == 1;
        InsertAudit(connection, tx, actor, "archive.acknowledge", $"{record}/{eventIndex}",
            changed ? "recorded" : "already-reviewed", correlation);
        tx.Commit();
        return changed;
    }

    public IReadOnlyList<UserSummary> Users()
    {
        using var connection = Open();
        using var query = Sql(connection, null, "SELECT name,role,enabled FROM local_user ORDER BY name LIMIT 501");
        using var reader = query.ExecuteReader();
        var users = new List<UserSummary>();
        while (reader.Read()) users.Add(new(reader.GetString(0), reader.GetString(1), reader.GetBoolean(2)));
        return users;
    }

    public bool SetUserEnabled(string name, bool enabled, string actor, string correlation)
    {
        using var connection = Open();
        using var tx = connection.BeginTransaction();
        using var update = Sql(connection, tx, """
            UPDATE local_user SET enabled=$enabled,stamp=$stamp
            WHERE name=$name AND enabled<>$enabled AND
                ($enabled OR role<>'Administrator' OR EXISTS(
                    SELECT 1 FROM local_user WHERE role='Administrator' AND enabled AND name<>$name))
            """, ("enabled", enabled), ("stamp", Guid.NewGuid().ToString("D")), ("name", name));
        var changed = update.ExecuteNonQuery() == 1;
        InsertAudit(connection, tx, actor, "user.enabled", name,
            changed ? (enabled ? "enabled" : "disabled") : "unchanged", correlation);
        tx.Commit();
        return changed;
    }

    public LocalUser? User(string name)
    {
        using var connection = Open();
        using var query = Sql(connection, null, """
            SELECT name,hash,role,stamp,enabled FROM local_user WHERE name=$name
            """, ("name", name));
        using var reader = query.ExecuteReader();
        return reader.Read() ? new(reader.GetString(0), reader.GetString(1), reader.GetString(2),
            reader.GetString(3), reader.GetBoolean(4)) : null;
    }

    public bool CreateUser(LocalUser user, string actor, string correlation)
    {
        using var connection = Open();
        using var tx = connection.BeginTransaction();
        using var insert = Sql(connection, tx, """
            INSERT INTO local_user VALUES($name,$hash,$role,$stamp,$enabled) ON CONFLICT(name) DO NOTHING
            """, ("name", user.Name), ("hash", user.Hash), ("role", user.Role),
            ("stamp", user.Stamp), ("enabled", user.Enabled));
        var created = insert.ExecuteNonQuery() == 1;
        InsertAudit(connection, tx, actor, "user.create", user.Name, created ? user.Role : "duplicate", correlation);
        tx.Commit();
        return created;
    }

    public void RecordAudit(string actor, string action, string target, string outcome, string correlation)
    {
        using var connection = Open();
        InsertAudit(connection, null, actor, action, target, outcome, correlation);
    }

    public IReadOnlyList<Audit> AuditHistory()
    {
        using var connection = Open();
        using var query = Sql(connection, null, """
            SELECT id,actor,action,target,time,outcome,correlation FROM audit ORDER BY rowid DESC LIMIT 500
            """);
        using var reader = query.ExecuteReader();
        var entries = new List<Audit>();
        while (reader.Read())
            entries.Add(new(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
                Time(reader, 4), reader.GetString(5), reader.GetString(6)));
        return entries;
    }

    private static void InsertAudit(SqliteConnection connection, SqliteTransaction? tx, string actor,
        string action, string target, string outcome, string correlation)
    {
        using var command = Sql(connection, tx, "INSERT INTO audit VALUES($id,$actor,$action,$target,$time,$outcome,$correlation)",
            ("id", Guid.NewGuid().ToString("D")), ("actor", actor), ("action", action), ("target", target),
            ("time", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()), ("outcome", outcome), ("correlation", correlation));
        command.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(connectionString);
        try { connection.Open(); return connection; }
        catch { connection.Dispose(); throw; }
    }

    private static SqliteCommand Sql(SqliteConnection connection, SqliteTransaction? tx,
        string sql, params (string Name, object? Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue("$" + name, Db(value));
        return command;
    }

    private static object Db(object? value) => value ?? DBNull.Value;
    private static string? StringOrNull(SqliteDataReader reader, int column) =>
        reader.IsDBNull(column) ? null : reader.GetString(column);
    private static DateTimeOffset Time(SqliteDataReader reader, int column) =>
        DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(column));
    private static DateTimeOffset? TimeOrNull(SqliteDataReader reader, int column) =>
        reader.IsDBNull(column) ? null : Time(reader, column);
}
