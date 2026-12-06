using System.Security.Cryptography;
using System.Text;

namespace Jarvis.Middleware.Models;

public sealed class Approval
{
    public string Id { get; init; } = Guid.NewGuid().ToString();
    public string Name { get; init; } = "demo.submit";
    public string Summary { get; init; } = "";
    public string Hash { get; set; } = "";
    public string ComputeHash() => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{Name}\n{Summary}"))).ToLowerInvariant();
}
