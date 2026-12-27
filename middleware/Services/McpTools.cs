using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using System.Text.Json;

namespace Jarvis.Middleware.Services;

public sealed class McpTools(IConfiguration config)
{
    public bool WebSearchAvailable => !string.IsNullOrWhiteSpace(config["JARVIS_SEARCH_URL"]);

    public async Task<JsonElement> Call(string name, Dictionary<string, object?> arguments, CancellationToken ct)
    {
        var dll = config["JARVIS_MCP_DLL"] ?? throw new InvalidOperationException("JARVIS_MCP_DLL is required");
        var transport = new StdioClientTransport(new StdioClientTransportOptions { Name = "Jarvis tools", Command = "dotnet", Arguments = [dll] });
        await using var client = await McpClient.CreateAsync(transport, cancellationToken: ct);
        var result = await client.CallToolAsync(name, arguments, cancellationToken: ct);
        if (result.IsError == true) throw new InvalidOperationException("MCP tool failed");
        var text = result.Content.OfType<TextContentBlock>().FirstOrDefault()?.Text ?? throw new InvalidOperationException("MCP tool returned no text");
        try { return JsonSerializer.Deserialize<JsonElement>(text); }
        catch (JsonException ex) { throw new InvalidOperationException("MCP tool returned invalid JSON", ex); }
    }
}
