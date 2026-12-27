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
        Reject("{\"action\":\"tool\",\"name\":\"web.search\",\"arguments\":{\"query\":\"\"}}");
        Reject("{\"action\":\"tool\",\"name\":\"web.fetch\",\"arguments\":{\"url\":\"https://example.com\",\"extra\":1}}");
        Check(Proposal.Parse("{\"action\":\"tool\",\"name\":\"web.search\",\"arguments\":{\"query\":\"weather today\"}}").GetProperty("name").GetString() == "web.search", "search proposal");
        Check(!Proposal.Prompt("weather", [], false).Contains("\"name\":\"web.search\""), "search hidden without service");
        Check(Proposal.Prompt("weather", [], true).Contains("\"name\":\"web.search\""), "search shown with service");
    }

    private static void Reject(string raw)
    {
        try { Proposal.Parse(raw); throw new Exception("Invalid proposal accepted"); }
        catch (ArgumentException) { }
    }

    private static void Check(bool value, string name) { if (!value) throw new Exception($"Failed: {name}"); }

    private sealed class Stub(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(reply(request));
    }
}
