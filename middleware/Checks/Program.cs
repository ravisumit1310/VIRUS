using Jarvis.Middleware.Data;
using Jarvis.Middleware.Services;
using Microsoft.Extensions.Configuration;
using System.Net;
using System.Text;

var dbPath = Path.Combine(Path.GetTempPath(), $"jarvis-check-{Guid.NewGuid()}.db");
try
{
    var store = new Store(dbPath);
    var fingerprint = new string('A', 64);
    store.ApproveDevice("jarvis", fingerprint);
    Check(store.DeviceAllowed("jarvis", fingerprint), "approved device");
    Check(!store.DeviceAllowed("another", fingerprint), "project isolation");
    Check(!store.DeviceAllowed("jarvis", new string('B', 64)), "other device denied");
    store.ApproveDevice("jarvis", new string('B', 64));
    Check(store.DeviceAllowed("jarvis", new string('B', 64)), "second device allowed");
    store.RevokeDevice("jarvis");
    Check(!store.DeviceAllowed("jarvis", fingerprint), "revoke");

    var requests = new List<string>();
    var failover = new ModelPool(new HttpClient(new Handler(async request =>
    {
        requests.Add(request.RequestUri!.Host);
        return request.RequestUri.Host == "first" ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : GoodResponse();
    })), Config("http://first:11434,http://second:11434"));
    Check(await failover.Chat("test", CancellationToken.None) == "ok", "failover answer");
    Check(requests.SequenceEqual(["first", "second"]), "failover order");

    var active = 0;
    var maximum = 0;
    var serialized = new ModelPool(new HttpClient(new Handler(async request =>
    {
        var now = Interlocked.Increment(ref active);
        maximum = Math.Max(maximum, now);
        await Task.Delay(80);
        Interlocked.Decrement(ref active);
        return GoodResponse();
    })), Config("http://single:11434"));
    await Task.WhenAll(serialized.Chat("one", CancellationToken.None), serialized.Chat("two", CancellationToken.None));
    Check(maximum == 1, "per-worker concurrency");
    var nativeTools = new ModelPool(new HttpClient(new Handler(async request =>
    {
        using var payload = System.Text.Json.JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
        Check(payload.RootElement.GetProperty("tools").GetArrayLength() == 4, "native tool definitions");
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"message\":{\"content\":\"\",\"tool_calls\":[{\"function\":{\"name\":\"demo.submit\",\"arguments\":{\"summary\":\"draft\"}}}]}}", Encoding.UTF8, "application/json") };
    })), Config("http://single:11434"));
    var nativeProposal = Jarvis.Flow.Proposal.Parse(await nativeTools.Chat("draft", CancellationToken.None, agent: true));
    Check(nativeProposal.GetProperty("action").GetString() == "approval", "native write proposal requires approval");
    var searchConfig = Config("http://single:11434");
    searchConfig["JARVIS_SEARCH_URL"] = "http://127.0.0.1:8080/search";
    var searchModel = new ModelPool(new HttpClient(new Handler(async request =>
    {
        using var payload = System.Text.Json.JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
        Check(payload.RootElement.GetProperty("tools").GetArrayLength() == 5, "search tool advertised when configured");
        return GoodResponse();
    })), searchConfig);
    await searchModel.Chat("search", CancellationToken.None, agent: true);
    try
    {
        Jarvis.Flow.Proposal.Parse("{\"action\":\"tool\",\"name\":\"system.shell\",\"arguments\":{}}");
        throw new Exception("Unauthorized tool was accepted");
    }
    catch (ArgumentException) { }
    await ProviderChecks.Run(store);
    await VisionChecks.Run();
    await SpeechChecks.Run();
    await WebChecks.Run();
    ContextChecks.Run();
    if (Environment.GetEnvironmentVariable("JARVIS_TEST_POSTGRES_URL") is { Length: > 0 } testDatabase)
        await ConversationStoreChecks.Run(testDatabase);
    Console.WriteLine("Device registry, model failover, vision, speech, web read contracts, context budget, and concurrency checks passed.");
}
finally { File.Delete(dbPath); }

static IConfiguration Config(string urls) => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
{
    ["JARVIS_MODEL_URLS"] = urls,
    ["JARVIS_MODEL_CONCURRENCY"] = "1"
}).Build();
static HttpResponseMessage GoodResponse() => new(HttpStatusCode.OK) { Content = new StringContent("{\"message\":{\"content\":\"ok\"}}", Encoding.UTF8, "application/json") };
static void Check(bool condition, string name) { if (!condition) throw new Exception($"Failed: {name}"); }

sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => respond(request);
}
