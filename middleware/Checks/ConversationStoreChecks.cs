using Jarvis.Middleware.Data;
using Jarvis.Middleware.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using System.Net;
using System.Net.Http.Json;

static class ConversationStoreChecks
{
    public static async Task Run(string connectionString)
    {
        var schema = "jarvis_check_" + Guid.NewGuid().ToString("N");
        await using var admin = new NpgsqlConnection(connectionString);
        await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE SCHEMA {schema}", admin))
            await create.ExecuteNonQueryAsync();
        try
        {
            var settings = new NpgsqlConnectionStringBuilder(connectionString) { SearchPath = schema };
            await using var database = NpgsqlDataSource.Create(settings.ConnectionString);
            // An old installation has this table without the title and updated_at columns.
            await using (var oldTable = database.CreateCommand("""
                CREATE TABLE jarvis_conversations (
                    id uuid PRIMARY KEY, project text NOT NULL,
                    created_at timestamptz NOT NULL DEFAULT now()
                )
                """))
                await oldTable.ExecuteNonQueryAsync();
            var store = new ConversationStore(database);
            await store.Initialize();
            var id = await store.Create("ben", default);
            for (var i = 0; i < 5; i++)
            {
                var title = await store.AppendPair("ben", id, i == 0 ? "Plan a trip" : $"Step {i}",
                    $"Reply {i}", default);
                Check(title == "Plan a trip", "first message title remains stable");
            }
            var view = await store.Get("ben", id, default);
            Check(view is { Title: "Plan a trip" } && view.Messages.Count == 10, "migrated chat and transcript");
            Check((await store.List("ben", default)).Single().Title == "Plan a trip", "named chat list");
            Check(await store.Get("other", id, default) is null &&
                (await store.List("other", default)).Count == 0, "project isolation");
            var recent = await store.GetRecent("ben", id, 20, default);
            Check(recent is { Count: 10 }, "recent turn query");
            var older = await store.GetForCompaction("ben", id, 0, recent![^1].Sequence + 1, 8, default);
            Check(older.Count == 8, "bounded compaction input");
            var summary = new ConversationSummary(older[^1].Sequence, "The user plans a trip.");
            Check(await store.SaveSummary("ben", id, 0, summary, default), "summary stored");
            Check((await store.GetSummary("ben", id, default)) == summary, "summary read back");
            Check(!await store.SaveSummary("ben", id, 0, summary, default), "stale summary update denied");
            Check(await store.Rename("ben", id, "Holiday", default) &&
                (await store.Get("ben", id, default))?.Title == "Holiday", "manual rename");
            Check(await store.Rename("ben", id, "New chat", default) &&
                await store.AppendPair("ben", id, "Do not change the title", "Okay", default) == "New chat",
                "manual New chat title remains stable");
            Check(!await store.Rename("other", id, "Wrong", default), "cross-project rename denied");
            await CheckCompaction(store);
            Console.WriteLine("PostgreSQL conversation migration, titles, isolation, and summaries passed.");
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP SCHEMA {schema} CASCADE", admin);
            await drop.ExecuteNonQueryAsync();
        }
    }

    private static async Task CheckCompaction(ConversationStore store)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["JARVIS_MODEL_URLS"] = "http://local:11434",
            ["JARVIS_MODEL_CONTEXT"] = "2048"
        }).Build();
        var services = new ServiceCollection().AddSingleton(store).BuildServiceProvider();
        var summaries = 0;
        var local = new ModelPool(new HttpClient(new Stub(async request =>
        {
            var body = await request.Content!.ReadFromJsonAsync<System.Text.Json.JsonElement>();
            var prompt = body.GetProperty("messages")[0].GetProperty("content").GetString()!;
            var compacting = prompt.StartsWith("Summarize this conversation", StringComparison.Ordinal);
            if (compacting) summaries++;
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { message = new {
                content = compacting ? "The user planned a trip." : "Current answer"
            } }) };
        })), config);
        var router = new ProviderRouter(local, new NoCloudFactory(), config);
        var service = new ConversationService(router, services, new ConversationContextBuilder(config),
            new ConversationCompactor(router), NullLogger<ConversationService>.Instance);
        var id = await store.Create("ben", default);
        for (var i = 0; i < 14; i++)
            await store.AppendPair("ben", id, $"Old request {i}", $"Old reply {i}", default);
        var reply = await service.Run("ben", "Next step", false, id, default);
        Check(reply.Answer == "Current answer" && summaries == 1 &&
            (await store.GetSummary("ben", id, default))?.Text == "The user planned a trip.",
            "chat reply and automatic compaction");

        var failingLocal = new ModelPool(new HttpClient(new Stub(async request =>
        {
            var body = await request.Content!.ReadFromJsonAsync<System.Text.Json.JsonElement>();
            var prompt = body.GetProperty("messages")[0].GetProperty("content").GetString()!;
            if (prompt.StartsWith("Summarize this conversation", StringComparison.Ordinal))
                throw new HttpRequestException("Summary provider unavailable");
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { message = new { content = "Saved answer" } }) };
        })), config);
        var failingRouter = new ProviderRouter(failingLocal, new NoCloudFactory(), config);
        var failingService = new ConversationService(failingRouter, services, new ConversationContextBuilder(config),
            new ConversationCompactor(failingRouter), NullLogger<ConversationService>.Instance);
        var other = await store.Create("ben", default);
        for (var i = 0; i < 14; i++)
            await store.AppendPair("ben", other, $"Old request {i}", $"Old reply {i}", default);
        var saved = await failingService.Run("ben", "Next step", false, other, default);
        Check(saved.Answer == "Saved answer" &&
            (await store.Get("ben", other, default))?.Messages[^1].Content == "Saved answer",
            "summary failure preserves saved chat reply");
    }

    private static void Check(bool value, string name)
    {
        if (!value) throw new Exception($"Conversation store check failed: {name}");
    }

    private sealed class Stub(Func<HttpRequestMessage, Task<HttpResponseMessage>> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => reply(request);
    }

    private sealed class NoCloudFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => throw new InvalidOperationException("No cloud model configured");
    }
}
