using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Jarvis.Middleware.Services;

public sealed class McpTools(IConfiguration config, ILogger<McpTools>? logger = null)
{
    public bool WebSearchAvailable => !string.IsNullOrWhiteSpace(config["JARVIS_SEARCH_URL"]);

    public async Task<JsonElement> Call(string name, Dictionary<string, object?> arguments, CancellationToken ct)
    {
        var dll = config["JARVIS_MCP_DLL"] ?? throw new InvalidOperationException("JARVIS_MCP_DLL is required");
        var transport = new StdioClientTransport(new StdioClientTransportOptions { Name = "Jarvis tools", Command = "dotnet", Arguments = [dll] });
        await using var client = await McpClient.CreateAsync(transport, cancellationToken: ct);
        var result = await client.CallToolAsync(name, arguments, cancellationToken: ct);
        if (result.IsError == true)
        {
            var detail = result.Content.OfType<TextContentBlock>().FirstOrDefault()?.Text ?? "MCP_ERROR";
            logger?.LogWarning("MCP tool {Tool} returned error {Detail}", name, detail);
            var code = Regex.IsMatch(detail, @"\AWEB_(?:HTTP_[1-5][0-9]{2}|TIMEOUT|INVALID_URL|UNSUPPORTED_RESPONSE)\z")
                ? detail : "MCP_ERROR";
            throw new McpToolException(name, code);
        }
        var text = result.Content.OfType<TextContentBlock>().FirstOrDefault()?.Text ?? throw new InvalidOperationException("MCP tool returned no text");
        try { return JsonSerializer.Deserialize<JsonElement>(text); }
        catch (JsonException ex) { throw new InvalidOperationException("MCP tool returned invalid JSON", ex); }
    }
}

public sealed class McpToolException(string tool, string code) : InvalidOperationException($"{tool} failed: {code}")
{
    public string Tool { get; } = tool;
    public string Code { get; } = code;
}
