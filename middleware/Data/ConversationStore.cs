using Npgsql;

namespace Jarvis.Middleware.Data;

public sealed record ChatTurn(string Role, string Content);
public sealed record StoredTurn(long Sequence, string Role, string Content);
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
            CREATE INDEX IF NOT EXISTS jarvis_messages_search
                ON jarvis_messages USING gin (to_tsvector('simple', content));
            CREATE TABLE IF NOT EXISTS jarvis_project_facts (
                project text NOT NULL,
                fact_key text NOT NULL,
                fact_value text NOT NULL,
                updated_at timestamptz NOT NULL DEFAULT now(),
                PRIMARY KEY (project, fact_key)
            );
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

    // The chat path reads a bounded set. GET /chat/{id} still returns the full transcript.
    public async Task<IReadOnlyList<StoredTurn>?> GetRecent(string project, Guid id, int limit, CancellationToken ct)
    {
        await using var command = database.CreateCommand("""
            SELECT m.sequence, m.role, m.content FROM jarvis_conversations c
            LEFT JOIN LATERAL (
                SELECT sequence, role, content FROM jarvis_messages
                WHERE conversation_id = c.id ORDER BY sequence DESC LIMIT $3
            ) m ON true
            WHERE c.id = $1 AND c.project = $2 ORDER BY m.sequence DESC
            """);
        command.Parameters.AddWithValue(id);
        command.Parameters.AddWithValue(project);
        command.Parameters.AddWithValue(limit);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var found = false;
        var turns = new List<StoredTurn>();
        while (await reader.ReadAsync(ct))
        {
            found = true;
            if (!reader.IsDBNull(0)) turns.Add(new(reader.GetInt64(0), reader.GetString(1), reader.GetString(2)));
        }
        turns.Reverse();
        return found ? turns : null;
    }

    public async Task<IReadOnlyList<ChatTurn>> SearchOlder(string project, Guid id, string query, long beforeSequence, int limit, CancellationToken ct)
    {
        await using var command = database.CreateCommand("""
            SELECT m.role,
                   ts_headline('simple', m.content, plainto_tsquery('simple', $3),
                               'MaxWords=35, MinWords=10, HighlightAll=false, StartSel=<<, StopSel=>>')
            FROM jarvis_messages m JOIN jarvis_conversations c ON c.id = m.conversation_id
            WHERE c.id = $1 AND c.project = $2 AND m.sequence < $4
              AND to_tsvector('simple', m.content) @@ plainto_tsquery('simple', $3)
            ORDER BY ts_rank(to_tsvector('simple', m.content), plainto_tsquery('simple', $3)) DESC,
                     m.sequence DESC LIMIT $5
            """);
        command.Parameters.AddWithValue(id);
        command.Parameters.AddWithValue(project);
        command.Parameters.AddWithValue(query);
        command.Parameters.AddWithValue(beforeSequence);
        command.Parameters.AddWithValue(limit);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var turns = new List<ChatTurn>();
        while (await reader.ReadAsync(ct)) turns.Add(new(reader.GetString(0), reader.GetString(1)));
        return turns;
    }

    public async Task<string?> GetUserName(string project, CancellationToken ct)
    {
        await using var command = database.CreateCommand("SELECT fact_value FROM jarvis_project_facts WHERE project = $1 AND fact_key = 'user_name'");
        command.Parameters.AddWithValue(project);
        if (await command.ExecuteScalarAsync(ct) is string name) return name;

        // Existing conversations predate the fact table. Read explicit introductions
        // from the user's messages so an app update does not require a new chat.
        await using var older = database.CreateCommand("""
            SELECT m.content FROM jarvis_messages m
            JOIN jarvis_conversations c ON c.id = m.conversation_id
            WHERE c.project = $1 AND m.role = 'user'
              AND m.content ~* '^[[:space:]]*(my name is|i am)[[:space:]]+'
            ORDER BY m.sequence DESC LIMIT 200
            """);
        older.Parameters.AddWithValue(project);
        await using var reader = await older.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            if (Services.PersonalFactExtractor.Name(reader.GetString(0)) is { } found)
                return found;
        }
        return null;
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
        if (Services.PersonalFactExtractor.Name(user) is { } name)
        {
            await using var fact = new NpgsqlCommand("""
                INSERT INTO jarvis_project_facts(project, fact_key, fact_value)
                VALUES ($1, 'user_name', $2)
                ON CONFLICT (project, fact_key) DO UPDATE
                SET fact_value = EXCLUDED.fact_value, updated_at = now()
                """, connection, transaction);
            fact.Parameters.AddWithValue(project);
            fact.Parameters.AddWithValue(name);
            await fact.ExecuteNonQueryAsync(ct);
        }
        await transaction.CommitAsync(ct);
    }
}
