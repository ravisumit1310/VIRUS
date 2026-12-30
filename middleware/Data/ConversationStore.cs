using Npgsql;

namespace Jarvis.Middleware.Data;

public sealed record ChatTurn(string Role, string Content);
public sealed record StoredTurn(long Sequence, string Role, string Content);
public sealed record ConversationView(Guid Id, string Project, string Title, IReadOnlyList<ChatTurn> Messages);
public sealed record ConversationListItem(Guid Id, string Title, DateTimeOffset UpdatedAt);
public sealed record ConversationSummary(long ThroughSequence, string Text);

public sealed class ConversationStore(NpgsqlDataSource database)
{
    public async Task Initialize(CancellationToken ct = default)
    {
        await using var command = database.CreateCommand("""
            CREATE TABLE IF NOT EXISTS jarvis_conversations (
                id uuid PRIMARY KEY, project text NOT NULL, title text NOT NULL DEFAULT 'New chat',
                created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now()
            );
            ALTER TABLE jarvis_conversations ADD COLUMN IF NOT EXISTS title text NOT NULL DEFAULT 'New chat';
            ALTER TABLE jarvis_conversations ADD COLUMN IF NOT EXISTS updated_at timestamptz NOT NULL DEFAULT now();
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
            CREATE TABLE IF NOT EXISTS jarvis_conversation_summaries (
                conversation_id uuid PRIMARY KEY REFERENCES jarvis_conversations(id) ON DELETE CASCADE,
                through_sequence bigint NOT NULL,
                summary text NOT NULL,
                updated_at timestamptz NOT NULL DEFAULT now()
            );
            CREATE INDEX IF NOT EXISTS jarvis_conversations_project_updated
                ON jarvis_conversations(project, updated_at DESC);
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
            SELECT c.title, m.role, m.content FROM jarvis_conversations c
            LEFT JOIN jarvis_messages m ON m.conversation_id = c.id
            WHERE c.id = $1 AND c.project = $2 ORDER BY m.sequence
            """);
        command.Parameters.AddWithValue(id);
        command.Parameters.AddWithValue(project);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var found = false;
        var title = "New chat";
        var messages = new List<ChatTurn>();
        while (await reader.ReadAsync(ct))
        {
            found = true;
            title = reader.GetString(0);
            if (!reader.IsDBNull(1)) messages.Add(new(reader.GetString(1), reader.GetString(2)));
        }
        return found ? new(id, project, title, messages) : null;
    }

    public async Task<IReadOnlyList<ConversationListItem>> List(string project, CancellationToken ct)
    {
        await using var command = database.CreateCommand("""
            SELECT id, title, updated_at FROM jarvis_conversations
            WHERE project = $1 ORDER BY updated_at DESC, id DESC LIMIT 50
            """);
        command.Parameters.AddWithValue(project);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var items = new List<ConversationListItem>();
        while (await reader.ReadAsync(ct))
            items.Add(new(reader.GetGuid(0), reader.GetString(1), reader.GetFieldValue<DateTimeOffset>(2)));
        return items;
    }

    public async Task<bool> Rename(string project, Guid id, string title, CancellationToken ct)
    {
        await using var command = database.CreateCommand("""
            UPDATE jarvis_conversations SET title = $3, updated_at = now()
            WHERE id = $1 AND project = $2
            """);
        command.Parameters.AddWithValue(id);
        command.Parameters.AddWithValue(project);
        command.Parameters.AddWithValue(title);
        return await command.ExecuteNonQueryAsync(ct) == 1;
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

    public async Task<ConversationSummary?> GetSummary(string project, Guid id, CancellationToken ct)
    {
        await using var command = database.CreateCommand("""
            SELECT s.through_sequence, s.summary FROM jarvis_conversation_summaries s
            JOIN jarvis_conversations c ON c.id = s.conversation_id
            WHERE c.id = $1 AND c.project = $2
            """);
        command.Parameters.AddWithValue(id);
        command.Parameters.AddWithValue(project);
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? new(reader.GetInt64(0), reader.GetString(1)) : null;
    }

    public async Task<IReadOnlyList<StoredTurn>> GetForCompaction(string project, Guid id,
        long afterSequence, long beforeSequence, int limit, CancellationToken ct)
    {
        await using var command = database.CreateCommand("""
            SELECT m.sequence, m.role, m.content FROM jarvis_messages m
            JOIN jarvis_conversations c ON c.id = m.conversation_id
            WHERE c.id = $1 AND c.project = $2 AND m.sequence > $3 AND m.sequence < $4
            ORDER BY m.sequence LIMIT $5
            """);
        command.Parameters.AddWithValue(id);
        command.Parameters.AddWithValue(project);
        command.Parameters.AddWithValue(afterSequence);
        command.Parameters.AddWithValue(beforeSequence);
        command.Parameters.AddWithValue(limit);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var turns = new List<StoredTurn>();
        while (await reader.ReadAsync(ct))
            turns.Add(new(reader.GetInt64(0), reader.GetString(1), reader.GetString(2)));
        return turns;
    }

    public async Task<bool> SaveSummary(string project, Guid id, long expectedSequence,
        ConversationSummary summary, CancellationToken ct)
    {
        await using var command = database.CreateCommand("""
            INSERT INTO jarvis_conversation_summaries(conversation_id, through_sequence, summary)
            SELECT id, $3, $4 FROM jarvis_conversations WHERE id = $1 AND project = $2
            ON CONFLICT (conversation_id) DO UPDATE SET
                through_sequence = EXCLUDED.through_sequence,
                summary = EXCLUDED.summary, updated_at = now()
            WHERE jarvis_conversation_summaries.through_sequence = $5
            RETURNING through_sequence
            """);
        command.Parameters.AddWithValue(id);
        command.Parameters.AddWithValue(project);
        command.Parameters.AddWithValue(summary.ThroughSequence);
        command.Parameters.AddWithValue(summary.Text);
        command.Parameters.AddWithValue(expectedSequence);
        return await command.ExecuteScalarAsync(ct) is not null;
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

    public async Task<string> AppendPair(string project, Guid id, string user, string assistant, CancellationToken ct)
    {
        await using var connection = await database.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using var lockCommand = new NpgsqlCommand("SELECT title FROM jarvis_conversations WHERE id = $1 AND project = $2 FOR UPDATE", connection, transaction);
        lockCommand.Parameters.AddWithValue(id);
        lockCommand.Parameters.AddWithValue(project);
        if (await lockCommand.ExecuteScalarAsync(ct) is not string title) throw new KeyNotFoundException("Conversation not found");
        if (title == "New chat")
        {
            var proposed = ConversationTitle.FromMessage(user);
            await using var rename = new NpgsqlCommand("""
                UPDATE jarvis_conversations SET title = $2
                WHERE id = $1 AND NOT EXISTS (
                    SELECT 1 FROM jarvis_messages WHERE conversation_id = $1
                )
                """, connection, transaction);
            rename.Parameters.AddWithValue(id);
            rename.Parameters.AddWithValue(proposed);
            if (await rename.ExecuteNonQueryAsync(ct) == 1) title = proposed;
        }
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
        await using var touched = new NpgsqlCommand("UPDATE jarvis_conversations SET updated_at = now() WHERE id = $1", connection, transaction);
        touched.Parameters.AddWithValue(id);
        await touched.ExecuteNonQueryAsync(ct);
        await transaction.CommitAsync(ct);
        return title;
    }
}

public static class ConversationTitle
{
    public static string FromMessage(string message)
    {
        var firstLine = message.Split('\n', 2)[0];
        var compact = string.Join(' ', firstLine.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return compact.Length == 0 ? "New chat" : compact.Length <= 64 ? compact : compact[..61] + "...";
    }
}
