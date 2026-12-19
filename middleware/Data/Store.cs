using Microsoft.Data.Sqlite;
using System.Text.Json;
using Jarvis.Middleware.Models;

namespace Jarvis.Middleware.Data;

public sealed class Store
{
    private readonly string _connectionString;
    private readonly object _gate = new();

    public Store(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = path }.ToString();
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = "CREATE TABLE IF NOT EXISTS tasks(id TEXT PRIMARY KEY, state TEXT NOT NULL); CREATE TABLE IF NOT EXISTS events(task_id TEXT, sequence INTEGER PRIMARY KEY AUTOINCREMENT, kind TEXT NOT NULL); CREATE TABLE IF NOT EXISTS devices(project TEXT PRIMARY KEY, thumbprint TEXT NOT NULL); CREATE TABLE IF NOT EXISTS device_members(project TEXT NOT NULL, thumbprint TEXT NOT NULL, PRIMARY KEY(project,thumbprint)); INSERT OR IGNORE INTO device_members(project,thumbprint) SELECT project,thumbprint FROM devices; DROP TABLE devices; CREATE TABLE IF NOT EXISTS device_events(project TEXT NOT NULL, thumbprint TEXT NOT NULL, action TEXT NOT NULL, occurred_utc TEXT NOT NULL);";
        command.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connectionString);
        db.Open();
        return db;
    }

    public TaskState Create(string project, string objective)
    {
        var state = new TaskState(Guid.NewGuid().ToString(), project, objective);
        Save(state, "received");
        return state;
    }

    public void ApproveDevice(string project, string thumbprint)
    {
        if (!ValidProject(project) || !ValidThumbprint(thumbprint)) throw new ArgumentException("Invalid project or certificate thumbprint");
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO device_members(project,thumbprint) VALUES($project,$thumbprint)";
        command.Parameters.AddWithValue("$project", project);
        command.Parameters.AddWithValue("$thumbprint", thumbprint.ToUpperInvariant());
        command.ExecuteNonQuery();
        RecordDeviceEvent(db, transaction, project, thumbprint, "approved");
        transaction.Commit();
    }

    public void RevokeDevice(string project, string? thumbprint = null)
    {
        if (!ValidProject(project) || thumbprint != null && !ValidThumbprint(thumbprint)) throw new ArgumentException("Invalid project or thumbprint");
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var lookup = db.CreateCommand();
        lookup.Transaction = transaction;
        lookup.CommandText = "SELECT thumbprint FROM device_members WHERE project=$project" + (thumbprint == null ? " LIMIT 1" : " AND thumbprint=$thumbprint");
        if (thumbprint != null) lookup.Parameters.AddWithValue("$thumbprint", thumbprint);
        lookup.Parameters.AddWithValue("$project", project);
        var revokedThumbprint = lookup.ExecuteScalar() as string;
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "DELETE FROM device_members WHERE project=$project" + (thumbprint == null ? "" : " AND thumbprint=$thumbprint");
        if (thumbprint != null) command.Parameters.AddWithValue("$thumbprint", thumbprint);
        command.Parameters.AddWithValue("$project", project);
        command.ExecuteNonQuery();
        if (revokedThumbprint is not null) RecordDeviceEvent(db, transaction, project, revokedThumbprint, "revoked");
        transaction.Commit();
    }

    public bool DeviceAllowed(string project, string thumbprint)
    {
        if (!ValidProject(project) || !ValidThumbprint(thumbprint)) return false;
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT 1 FROM device_members WHERE project=$project AND thumbprint=$thumbprint";
        command.Parameters.AddWithValue("$thumbprint", thumbprint.ToUpperInvariant());
        command.Parameters.AddWithValue("$project", project);
        return command.ExecuteScalar() != null;
    }

    public bool AnyDeviceAllowed(string thumbprint)
    {
        if (!ValidThumbprint(thumbprint)) return false;
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT 1 FROM device_members WHERE thumbprint=$thumbprint LIMIT 1";
        command.Parameters.AddWithValue("$thumbprint", thumbprint.ToUpperInvariant());
        return command.ExecuteScalar() is not null;
    }

    private static bool ValidProject(string value) => value.Length is > 0 and <= 64 && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
    private static bool ValidThumbprint(string value) => value.Length == 64 && value.All(Uri.IsHexDigit);

    private static void RecordDeviceEvent(SqliteConnection db, SqliteTransaction transaction, string project, string thumbprint, string action)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO device_events(project,thumbprint,action,occurred_utc) VALUES($project,$thumbprint,$action,$time)";
        command.Parameters.AddWithValue("$project", project);
        command.Parameters.AddWithValue("$thumbprint", thumbprint.ToUpperInvariant());
        command.Parameters.AddWithValue("$action", action);
        command.Parameters.AddWithValue("$time", DateTimeOffset.UtcNow.ToString("O"));
        command.ExecuteNonQuery();
    }

    public TaskState? Get(string id)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT state FROM tasks WHERE id=$id";
        command.Parameters.AddWithValue("$id", id);
        var raw = command.ExecuteScalar() as string;
        return raw is null ? null : JsonSerializer.Deserialize<TaskState>(raw);
    }

    public IReadOnlyList<object> Events(string id)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT sequence, kind FROM events WHERE task_id=$id ORDER BY sequence";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        var events = new List<object>();
        while (reader.Read()) events.Add(new { sequence = reader.GetInt64(0), kind = reader.GetString(1) });
        return events;
    }

    public void Save(TaskState state, string kind)
    {
        lock (_gate)
        {
            using var db = Open();
            using var transaction = db.BeginTransaction();
            using var task = db.CreateCommand();
            task.Transaction = transaction;
            task.CommandText = "INSERT INTO tasks(id,state) VALUES($id,$state) ON CONFLICT(id) DO UPDATE SET state=excluded.state";
            task.Parameters.AddWithValue("$id", state.Id);
            task.Parameters.AddWithValue("$state", JsonSerializer.Serialize(state));
            task.ExecuteNonQuery();
            using var evt = db.CreateCommand();
            evt.Transaction = transaction;
            evt.CommandText = "INSERT INTO events(task_id,kind) VALUES($id,$kind)";
            evt.Parameters.AddWithValue("$id", state.Id);
            evt.Parameters.AddWithValue("$kind", kind);
            evt.ExecuteNonQuery();
            transaction.Commit();
        }
    }

    public TaskState ClaimApproval(string id, string approvalId, string hash, bool approved)
    {
        lock (_gate)
        {
            var state = Get(id) ?? throw new InvalidOperationException("Task not found");
            if (state.Status != "awaiting_approval" || state.Approval?.Id != approvalId || state.Approval.Hash != hash || state.Approval.ComputeHash() != hash)
                throw new InvalidOperationException("Approval does not match the pending action");
            state.Status = approved ? "executing" : "cancelled";
            Save(state, approved ? "approval_granted" : "approval_denied");
            return state;
        }
    }
}
