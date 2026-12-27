using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

/// <summary>Bounded public web reads for the MCP host. No browser execution or private-network access.</summary>
public sealed class WebReader
{
    private const int SearchLimit = 500_000;
    private const int PageLimit = 300_000;
    private static readonly HttpClient PublicClient = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        PooledConnectionLifetime = TimeSpan.Zero,
        ConnectTimeout = TimeSpan.FromSeconds(8),
        ConnectCallback = ConnectPublic
    }) { Timeout = TimeSpan.FromSeconds(15) };
    private static readonly HttpClient SearchClient = new(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
    { Timeout = TimeSpan.FromSeconds(15) };
    private readonly HttpClient publicClient;
    private readonly HttpClient searchClient;
    private readonly string? searchUrl;
    private readonly TimeSpan timeout;

    static WebReader()
    {
        PublicClient.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; JarvisReader/1.0)");
    }

    public WebReader() : this(PublicClient, SearchClient, Environment.GetEnvironmentVariable("JARVIS_SEARCH_URL")) { }

    public WebReader(HttpClient publicClient, HttpClient searchClient, string? searchUrl, TimeSpan? timeout = null)
    {
        this.publicClient = publicClient;
        this.searchClient = searchClient;
        this.searchUrl = searchUrl;
        this.timeout = timeout ?? TimeSpan.FromSeconds(15);
    }

    public async Task<string> Search(string query, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(timeout);
        var requestToken = deadline.Token;
        if (string.IsNullOrWhiteSpace(query) || query.Length > 200) throw new ArgumentException("Search query must be 1–200 characters");
        if (!Uri.TryCreate(searchUrl, UriKind.Absolute, out var endpoint) ||
            !(endpoint.Scheme == Uri.UriSchemeHttps || endpoint.Scheme == Uri.UriSchemeHttp && endpoint.Host is "localhost" or "127.0.0.1" or "::1") ||
            endpoint.UserInfo.Length > 0 || endpoint.Fragment.Length > 0)
            throw new InvalidOperationException("JARVIS_SEARCH_URL must be an HTTPS endpoint or local HTTP endpoint");
        var separator = string.IsNullOrEmpty(endpoint.Query) ? "?" : "&";
        var target = new Uri(endpoint + separator + "q=" + Uri.EscapeDataString(query.Trim()) + "&format=json&safesearch=1");
        using var response = await searchClient.GetAsync(target, HttpCompletionOption.ResponseHeadersRead, requestToken);
        response.EnsureSuccessStatusCode();
        var searchBody = await ReadBounded(response, SearchLimit, requestToken);
        using var json = JsonDocument.Parse(searchBody.Bytes);
        if (!json.RootElement.TryGetProperty("results", out var rows) || rows.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException("Search service returned invalid JSON");
        var results = rows.EnumerateArray().Take(8).Select(row => new
        {
            title = Field(row, "title", 100),
            url = Field(row, "url", 2048),
            snippet = Field(row, "content", 280)
        }).Where(row => IsPublicUrlSyntax(row.url)).Take(5).ToArray();
        return JsonSerializer.Serialize(new { query = query.Trim(), results });
    }

    public async Task<string> Fetch(string url, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(timeout);
        var requestToken = deadline.Token;
        var target = PublicUrl(url);
        using var response = await publicClient.GetAsync(target, HttpCompletionOption.ResponseHeadersRead, requestToken);
        response.EnsureSuccessStatusCode();
        var mediaType = response.Content.Headers.ContentType?.MediaType;
        if (mediaType is not ("text/html" or "text/plain" or "application/xhtml+xml"))
            throw new InvalidOperationException("Only HTML and plain text pages are supported");
        var pageBody = await ReadBounded(response, PageLimit, requestToken, truncate: true);
        var content = Encoding.UTF8.GetString(pageBody.Bytes);
        var titleMatch = mediaType == "text/plain" ? Match.Empty : Regex.Match(content, @"(?is)<title\b[^>]*>(.*?)</title>");
        var title = titleMatch.Success ? WebUtility.HtmlDecode(Regex.Replace(titleMatch.Groups[1].Value, @"\s+", " ").Trim()) : "";
        if (title.Length > 200) title = title[..200];
        var readable = mediaType == "text/plain" ? content : HtmlText(content);
        if (readable.Length > 3_000) readable = readable[..3_000];
        return JsonSerializer.Serialize(new { url = target.ToString(), title, text = readable, truncated = pageBody.Truncated, retrievedAtUtc = DateTimeOffset.UtcNow });
    }

    public static bool IsPublicUrlSyntax(string? value)
    {
        try { _ = PublicUrl(value); return true; }
        catch (ArgumentException) { return false; }
    }

    public static Uri PublicUrl(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 2048 ||
            !Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || uri.Port != 443 ||
            uri.UserInfo.Length > 0 || uri.Host.EndsWith('.') || !uri.Host.Contains('.') || IPAddress.TryParse(uri.Host, out _))
            throw new ArgumentException("Use a public HTTPS hostname on port 443");
        return uri;
    }

    public static bool IsPublicAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var bytes = address.GetAddressBytes();
            return !address.Equals(IPAddress.IPv6Loopback) && !address.Equals(IPAddress.IPv6Any) &&
                !address.IsIPv6LinkLocal && !address.IsIPv6SiteLocal && !address.IsIPv6Multicast && (bytes[0] & 0xfe) != 0xfc;
        }
        if (address.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = address.GetAddressBytes();
        return b[0] is not (0 or 10 or 127 or 169) && b[0] < 224 &&
            !(b[0] == 100 && b[1] is >= 64 and <= 127) &&
            !(b[0] == 172 && b[1] is >= 16 and <= 31) &&
            !(b[0] == 192 && (b[1] == 168 || b[1] == 0 || b[1] == 2)) &&
            !(b[0] == 198 && (b[1] is 18 or 19 || b[1] == 51 && b[2] == 100)) &&
            !(b[0] == 203 && b[1] == 0 && b[2] == 113);
    }

    private static async ValueTask<Stream> ConnectPublic(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        var host = context.DnsEndPoint.Host;
        var addresses = await Dns.GetHostAddressesAsync(host, ct);
        foreach (var address in addresses.Where(IsPublicAddress))
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                await socket.ConnectAsync(new IPEndPoint(address, context.DnsEndPoint.Port), ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch { socket.Dispose(); }
        }
        throw new HttpRequestException("No reachable public address");
    }

    private static async Task<(byte[] Bytes, bool Truncated)> ReadBounded(HttpResponseMessage response, int limit, CancellationToken ct, bool truncate = false)
    {
        if (!truncate && response.Content.Headers.ContentLength > limit) throw new InvalidOperationException("Web response is too large");
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var output = new MemoryStream();
        var buffer = new byte[8192];
        int count;
        while ((count = await stream.ReadAsync(buffer, ct)) > 0)
        {
            if (output.Length + count > limit)
            {
                if (!truncate) throw new InvalidOperationException("Web response is too large");
                output.Write(buffer, 0, limit - (int)output.Length);
                return (output.ToArray(), true);
            }
            output.Write(buffer, 0, count);
        }
        return (output.ToArray(), false);
    }

    private static string Field(JsonElement row, string name, int limit) =>
        row.ValueKind == JsonValueKind.Object && row.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()![..Math.Min(value.GetString()!.Length, limit)] : "";

    private static string HtmlText(string html)
    {
        html = Regex.Replace(html, @"(?is)<(script|style|noscript|svg)\b[^>]*>.*?</\1>", " ");
        html = Regex.Replace(html, @"(?is)<(script|style|noscript|svg)\b[^>]*>.*$", " ");
        if (html.LastIndexOf('<') > html.LastIndexOf('>')) html = html[..html.LastIndexOf('<')];
        html = Regex.Replace(html, @"(?s)<!--.*?-->|<[^>]+>", " ");
        return Regex.Replace(WebUtility.HtmlDecode(html), @"\s+", " ").Trim();
    }
}
