using Jarvis.Middleware.Data;
using Jarvis.Middleware.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

static class ProviderChecks
{
    public static async Task Run(Store store)
    {
        var dir = Directory.CreateTempSubdirectory();
        var previous = Environment.GetEnvironmentVariable("CREDENTIALS_DIRECTORY");
        try
        {
            Environment.SetEnvironmentVariable("CREDENTIALS_DIRECTORY", dir.FullName);
            File.WriteAllText(Path.Combine(dir.FullName, "nim"), "test-only");
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
            {
                ["JARVIS_MODEL_URLS"] = "http://local",
                ["Providers:nim:Enabled"] = "true",
                ["Providers:nim:Protocol"] = "openai-chat",
                ["Providers:nim:Endpoint"] = "https://test.invalid/v1/chat/completions",
                ["CredentialOrigins:nim"] = "https://test.invalid",
                ["Providers:nim:Model"] = "test",
                ["Providers:nim:Projects:0"] = "a",
                ["Providers:nim:RequestsPerMinute"] = "1"
            }).Build();
            var local = new ModelPool(new HttpClient(new Handler(async request =>
            {
                var body = await request.Content!.ReadFromJsonAsync<JsonElement>();
                if (body.GetProperty("tools").GetArrayLength() != 4 || request.Headers.Authorization != null)
                    throw new Exception("Unexpected local request");
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { message = new {
                    content = """{"action":"approval","name":"demo.submit","arguments":{"summary":"Staging check"}}"""
                } }) };
            })), config);
            int calls = 0;
            var factory = new Factory(new Handler(request =>
            {
                calls++;
                if (request.Headers.Authorization?.ToString() != "Bearer test-only" || request.RequestUri!.Host != "test.invalid")
                    throw new Exception("Bad cloud authorization");
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
                    Content = JsonContent.Create(new { choices = new[] { new { message = new { content = "ok" } } } })
                });
            }));
            var router = new ProviderRouter(local, factory, config);
            var engine = new TaskEngine(store, router, new McpTools(config));
            var proposalRequests = 0;
            var retryLocal = new ModelPool(new HttpClient(new Handler(async request =>
            {
                proposalRequests++;
                var body = await request.Content!.ReadFromJsonAsync<JsonElement>();
                var prompt = body.GetProperty("messages")[0].GetProperty("content").GetString()!;
                if (proposalRequests == 2 && !prompt.Contains("Previous reply had an invalid schema"))
                    throw new Exception("Missing proposal correction on retry");
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { message = new {
                    content = proposalRequests == 1 ? """{"action":"finish","text":"private transcript"}""" :
                        """{"action":"answer","text":"Done"}"""
                } }) };
            })), config);
            var proposalLog = new CaptureLogger<TaskEngine>();
            var retryEngine = new TaskEngine(store, new ProviderRouter(retryLocal, factory, config), new McpTools(config), proposalLog);
            var recovered = await retryEngine.CreateAndRun("a", "test", default);
            if (recovered.Status != "completed" || recovered.Answer != "Done" || proposalRequests != 2)
                throw new Exception("Invalid proposal did not recover after one retry");
            if (!proposalLog.Lines.Any(line => line.Contains("action=unsupported")) ||
                !proposalLog.Lines.Any(line => line.Contains("accepted after retry")) ||
                proposalLog.Lines.Any(line => line.Contains("private transcript")))
                throw new Exception("Proposal diagnostics were missing or exposed model content");
            var failedRequests = 0;
            var invalidLocal = new ModelPool(new HttpClient(new Handler(_ =>
            {
                failedRequests++;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { message = new {
                    content = """{"action":"finish","text":"private transcript"}"""
                } }) });
            })), config);
            var invalidEngine = new TaskEngine(store, new ProviderRouter(invalidLocal, factory, config), new McpTools(config));
            var failed = await invalidEngine.CreateAndRun("a", "test", default);
            if (failed.Status != "failed" || failed.Answer != "Invalid model proposal" || failedRequests != 2)
                throw new Exception("Invalid proposal exceeded retry limit");
            var task = await engine.CreateAndRun("a", "test", default);
            if (task.Status != "awaiting_approval" || task.Approval == null) throw new Exception("Missing approval");
            var approval = task.Approval;
            await Reject(() => engine.Approve("b", task.Id, approval.Id, approval.Hash, "approve", default));
            await Reject(() => engine.Approve("a", task.Id, approval.Id, "wrong", "approve", default));
            if ((await engine.Approve("a", task.Id, approval.Id, approval.Hash, "deny", default)).Status != "cancelled")
                throw new Exception("Denial failed");
            await Reject(() => engine.Approve("a", task.Id, approval.Id, approval.Hash, "approve", default));
            if (Environment.GetEnvironmentVariable("CHECK_MCP_DLL") is { } dll)
            {
                config["JARVIS_MCP_DLL"] = dll;
                var pending = await engine.CreateAndRun("a", "test", default);
                var grant = pending.Approval!;
                var done = await engine.Approve("a", pending.Id, grant.Id, grant.Hash, "approve", default);
                if (done.Status != "completed" || done.Receipt == null) throw new Exception("Approved demo failed");
                await Reject(() => engine.Approve("a", pending.Id, grant.Id, grant.Hash, "approve", default));
                try
                {
                    await new McpTools(config).Call("web.fetch", new Dictionary<string, object?> { ["url"] = "http://example.com" }, default);
                    throw new Exception("Invalid web URL was accepted");
                }
                catch (McpToolException ex) when (ex.Code == "WEB_INVALID_URL") { }
            }
            await Reject(() => router.Ask("b", "test", true, false, default));
            if (calls != 0 || (await router.Ask("a", "test", true, false, default)).Answer != "ok")
                throw new Exception("Cloud routing failed");
            await Reject(() => router.Ask("a", "test", true, true, default));
            if (calls != 1) throw new Exception("Shared budget failed");
            config["CredentialOrigins:nim"] = "https://other.invalid";
            await Reject(() => Task.FromResult(new ProviderRouter(local, factory, config)));
            Console.WriteLine("Approval, routing, origin and shared budget passed.");
        }
        finally
        {
            Environment.SetEnvironmentVariable("CREDENTIALS_DIRECTORY", previous);
            dir.Delete(true);
        }
    }

    static async Task Reject(Func<Task> call)
    {
        try { await call(); throw new Exception("Expected rejection"); }
        catch (InvalidOperationException) { }
    }

    sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, false);
    }
}

sealed class CaptureLogger<T> : ILogger<T>
{
    public List<string> Lines { get; } = [];
    public IDisposable BeginScope<TState>(TState state) where TState : notnull => NullScope.Instance;
    public bool IsEnabled(LogLevel logLevel) => true;
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter) => Lines.Add(formatter(state, exception));

    private sealed class NullScope : IDisposable
    {
        public static readonly NullScope Instance = new();
        public void Dispose() { }
    }
}
