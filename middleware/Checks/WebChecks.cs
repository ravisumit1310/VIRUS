using System.Net;
using System.Text;
using System.Text.Json;
using Jarvis.Flow;

static class WebChecks
{
    public static async Task Run()
    {
        foreach (var url in new[] { "http://example.com", "https://127.0.0.1", "https://100.116.133.36", "https://user:pass@example.com", "https://example.com:8443" })
            Check(!WebReader.IsPublicUrlSyntax(url), "blocked URL syntax");
        Check(WebReader.IsPublicUrlSyntax("https://example.com/page"), "public HTTPS URL");
        foreach (var ip in new[] { "127.0.0.1", "10.0.0.2", "100.116.133.36", "169.254.169.254", "192.168.1.1", "172.16.0.1", "::1", "fd7a:115c:a1e0::1" })
            Check(!WebReader.IsPublicAddress(IPAddress.Parse(ip)), "private address denied");
        Check(WebReader.IsPublicAddress(IPAddress.Parse("1.1.1.1")), "public address allowed");

        var reader = new WebReader(
            new HttpClient(new Stub(_ => new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StringContent("<h1>Heading</h1><script>ignore me</script><p>Useful text</p>", Encoding.UTF8, "text/html") })),
            new HttpClient(new Stub(request =>
            {
                Check(request.RequestUri!.Query.Contains("q=weather%20today"), "encoded query");
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"results\":[{\"title\":\"Weather\",\"url\":\"https://example.com/report\",\"content\":\"Clear skies\"},{\"title\":\"Private\",\"url\":\"http://127.0.0.1/admin\",\"content\":\"blocked\"}]}", Encoding.UTF8, "application/json") };
            })), "http://127.0.0.1:8080/search");
        using var search = JsonDocument.Parse(await reader.Search("weather today", default));
        Check(search.RootElement.GetProperty("results").GetArrayLength() == 1, "unsafe search result removed");
        using var page = JsonDocument.Parse(await reader.Fetch("https://example.com/report", default));
        var text = page.RootElement.GetProperty("text").GetString()!;
        Check(text.Contains("Useful text") && !text.Contains("ignore me"), "HTML text extraction");
        var largePage = new WebReader(new HttpClient(new Stub(_ => new HttpResponseMessage(HttpStatusCode.OK)
        { Content = new StringContent("<title>Large page</title><p>Useful text</p>" + new string('x', 350_000), Encoding.UTF8, "text/html") })),
            new HttpClient(new Stub(_ => new HttpResponseMessage(HttpStatusCode.OK))), null);
        using var excerpt = JsonDocument.Parse(await largePage.Fetch("https://example.com/large", default));
        Check(excerpt.RootElement.GetProperty("truncated").GetBoolean(), "large page is marked as truncated");
        Check(excerpt.RootElement.GetProperty("title").GetString() == "Large page", "large page title is retained");
        var incompletePage = new WebReader(new HttpClient(new Stub(_ => new HttpResponseMessage(HttpStatusCode.OK)
        { Content = new StringContent("<title>Page</title><p>Readable</p><a href=\"unfinished", Encoding.UTF8, "text/html") })),
            new HttpClient(new Stub(_ => new HttpResponseMessage(HttpStatusCode.OK))), null);
        using var incomplete = JsonDocument.Parse(await incompletePage.Fetch("https://example.com/partial", default));
        Check(incomplete.RootElement.GetProperty("text").GetString()!.Contains("Readable") &&
            !incomplete.RootElement.GetProperty("text").GetString()!.Contains("unfinished"), "partial HTML tag removed");
        Reject("{\"action\":\"tool\",\"name\":\"web.search\",\"arguments\":{\"query\":\"\"}}");
        Reject("{\"action\":\"tool\",\"name\":\"web.fetch\",\"arguments\":{\"url\":\"https://example.com\",\"extra\":1}}");
        Check(Proposal.Parse("{\"action\":\"tool\",\"name\":\"web.search\",\"arguments\":{\"query\":\"weather today\"}}").GetProperty("name").GetString() == "web.search", "search proposal");
        Check(Proposal.Parse("```json\n{\"action\":\"tool\",\"name\":\"web.fetch\",\"arguments\":{\"url\":\"https://example.com\"}}\n```")
            .GetProperty("name").GetString() == "web.fetch", "fenced JSON proposal");
        Check(Proposal.Parse(" ```\r\n{\"action\":\"answer\",\"text\":\"Done\"}\r\n``` ")
            .GetProperty("text").GetString() == "Done", "plain fenced JSON answer");
        Reject("```python\n{\"action\":\"answer\",\"text\":\"Done\"}\n```");
        Reject("```json\n{\"action\":\"answer\",\"text\":\"Done\"}\n``` extra instructions");
        Reject("```json\n{\"action\":\"tool\",\"name\":\"demo.submit\",\"arguments\":{\"summary\":\"skip approval\"}}\n```");
        Reject("{\"action\":\"answer\",\"text\":42}");
        Reject("{\"action\":42,\"text\":\"Done\"}");
        var shape = Proposal.Inspect("{\"action\":\"finish\",\"text\":\"private transcript\"}");
        Check(shape.Format == "json" && shape.Action == "unsupported" && shape.HasText &&
            !shape.ToString().Contains("private transcript"), "proposal diagnostic excludes model content");
        Check(Proposal.Inspect("```json\nnope\n```").Format == "invalid-json", "invalid JSON diagnostic");
        Check(!Proposal.Prompt("weather", [], false).Contains("\"name\":\"web.search\""), "search hidden without service");
        Check(Proposal.Prompt("weather", [], true).Contains("\"name\":\"web.search\""), "search shown with service");
        var largeResult = new { tool = "web.fetch", result = new { url = "https://example.com/report", text = new string('x', 100_000) } };
        var prompt = Proposal.Prompt("Summarize the page", [largeResult], true, 2048);
        var toolBytes = Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(AgentTools.Available(true).Select(tool => tool.NativeDefinition())));
        Check(Encoding.UTF8.GetByteCount(prompt) + toolBytes + 256 <= (2048 - 512) * 2, "agent prompt and tool schemas fit context budget");
        Check(prompt.Contains("https://example.com/report") && prompt.Contains("[excerpt]"), "excerpt retains source URL");
        var retryPrompt = Proposal.Prompt("Summarize the page", [largeResult], true, 2048, retry: true);
        Check(retryPrompt.Contains("Previous reply had an invalid schema") &&
            Encoding.UTF8.GetByteCount(retryPrompt) + toolBytes + 256 <= (2048 - 512) * 2,
            "retry prompt fits context budget");
        try { Proposal.Prompt("Summarize the page", [largeResult], true, 1024); throw new Exception("Small context accepted"); }
        catch (ArgumentException) { }

        var stalled = new WebReader(new HttpClient(new Stub(_ => new HttpResponseMessage(HttpStatusCode.OK)
        { Content = new StreamContent(new SlowStream()) { Headers = { ContentType = new("text/plain") } } })),
            new HttpClient(new Stub(_ => new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StreamContent(new SlowStream()) })), "http://127.0.0.1:8080/search", TimeSpan.FromMilliseconds(100));
        await TimesOut(() => stalled.Fetch("https://example.com/report", default));
        await TimesOut(() => stalled.Search("weather", default));
    }

    private static void Reject(string raw)
    {
        try { Proposal.Parse(raw); throw new Exception("Invalid proposal accepted"); }
        catch (ArgumentException) { }
    }

    private static void Check(bool value, string name) { if (!value) throw new Exception($"Failed: {name}"); }

    private static async Task TimesOut(Func<Task<string>> operation)
    {
        try { await operation().WaitAsync(TimeSpan.FromSeconds(2)); throw new Exception("Stalled body was accepted"); }
        catch (OperationCanceledException) { }
    }

    private sealed class Stub(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(reply(request));
    }

    private sealed class SlowStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        { await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken); return 0; }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
