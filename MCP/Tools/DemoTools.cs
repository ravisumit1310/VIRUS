using ModelContextProtocol.Server;
using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

[McpServerToolType]
public class DemoTools
{
    [McpServerTool(Name = "system.health"), Description("Read local demo health status")]
    public static string Health() => "{\"status\":\"ok\",\"source\":\"local-demo\"}";

    [McpServerTool(Name = "demo.jobs"), Description("Read a sample job listing")]
    public static string Jobs() => "{\"jobs\":[{\"id\":\"sample-1\",\"company\":\"Example Co\",\"role\":\"Backend Engineer\",\"source\":\"demo-fixture\"}]}";

    [McpServerTool(Name = "demo.submit"), Description("Record a simulated application; never sends externally")]
    public static string Submit(string summary, string idempotencyKey)
    {
        if (string.IsNullOrWhiteSpace(summary) || summary.Length > 2000)
            throw new ArgumentException("Submission summary is required");
        var receipt = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(idempotencyKey)))[..16].ToLowerInvariant();
        return JsonSerializer.Serialize(new { status = "simulated", receipt });
    }
}
