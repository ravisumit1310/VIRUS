using Npgsql;

namespace Jarvis.Middleware.Data;

public sealed record ChatTurn(string Role, string Content);
public sealed record ConversationView(Guid Id, string Project, IReadOnlyList<ChatTurn> Messages);

public sealed class ConversationStore(NpgsqlDataSource database)
{
    public async Task Initialize(CancellationToken ct = default)
    {
        await using var command = database.CreateCommand("""
            CREATE TABLE IF NOT EXISTS jarvis_conversations (
                id uuid PRIMARY KEY, project text NOT NULL, created_at timestamptz NOT NULL DEFAULT now()
            );
            CREATE TABLE IF NOT EXISTS jarvis_messages (
                conversation_id uuid NOT NULL REFERENCES jarvis_conversations(id) ON DELETE CASCADE,
                sequence bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                role text NOT NULL CHECK (role IN ('user','assistant')),
                content text NOT NULL,
                created_at timestamptz NOT NULL DEFAULT now()
            );
            CREATE INDEX IF NOT EXISTS jarvis_messages_conversation_sequence
                ON jarvis_messages(conversation_id, sequence);
            """);
        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task<Guid> Create(string project, CancellationToken ct)
    {
        var id = Guid.NewGuid();
        await using var command = database.CreateCommand("INSERT INTO jarvis_conversations(id, project) VALUES ($1, $2)");
        command.Parameters.AddWithValue(id);
        command.Parameters.AddWithValue(project);
        await command.ExecuteNonQueryAsync(ct);
        return id;
    }

    public async Task<ConversationView?> Get(string project, Guid id, CancellationToken ct)
    {
        await using var command = database.CreateCommand("""
            SELECT m.role, m.content FROM jarvis_conversations c
            LEFT JOIN jarvis_messages m ON m.conversation_id = c.id
            WHERE c.id = $1 AND c.project = $2 ORDER BY m.sequence
            """);
        command.Parameters.AddWithValue(id);
        command.Parameters.AddWithValue(project);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var found = false;
        var messages = new List<ChatTurn>();
        while (await reader.ReadAsync(ct))
        {
            found = true;
            if (!reader.IsDBNull(0)) messages.Add(new(reader.GetString(0), reader.GetString(1)));
        }
        return found ? new(id, project, messages) : null;
    }

    public async Task AppendPair(string project, Guid id, string user, string assistant, CancellationToken ct)
    {
        await using var connection = await database.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using var lockCommand = new NpgsqlCommand("SELECT id FROM jarvis_conversations WHERE id = $1 AND project = $2 FOR UPDATE", connection, transaction);
        lockCommand.Parameters.AddWithValue(id);
        lockCommand.Parameters.AddWithValue(project);
        if (await lockCommand.ExecuteScalarAsync(ct) is null) throw new KeyNotFoundException("Conversation not found");
        foreach (var turn in new[] { new ChatTurn("user", user), new ChatTurn("assistant", assistant) })
        {
            await using var insert = new NpgsqlCommand("INSERT INTO jarvis_messages(conversation_id, role, content) VALUES ($1,$2,$3)", connection, transaction);
            insert.Parameters.AddWithValue(id);
            insert.Parameters.AddWithValue(turn.Role);
            insert.Parameters.AddWithValue(turn.Content);
            await insert.ExecuteNonQueryAsync(ct);
        }
        await transaction.CommitAsync(ct);
    }
}
