using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Jarvis.Middleware.Data;

namespace Jarvis.Middleware.Services;

public sealed record ModelReply(string Answer, string Provider, string Model);
public sealed class CapacityException() : InvalidOperationException("Provider busy");

public sealed class RequestBudget(int rpm)
{
    private readonly Queue<long> starts = new();
    private long blockedUntil;

    public void Start()
    {
        lock (starts)
        {
            var now = Environment.TickCount64;
            while (starts.TryPeek(out var first) && now - first >= 60000) starts.Dequeue();
            if (now < blockedUntil || rpm > 0 && starts.Count >= rpm) throw new CapacityException();
            if (rpm > 0) starts.Enqueue(now);
        }
    }

    public void Pause(TimeSpan delay)
    {
        lock (starts) blockedUntil = Math.Max(blockedUntil, Environment.TickCount64 + (long)delay.TotalMilliseconds);
    }
}

public sealed class ProviderRouter
{
    public int AgentContextTokens { get; }
    private readonly ModelPool local;
    private readonly Dictionary<string, Cloud> providers = new();
    private readonly string largeTask;

    public ProviderRouter(ModelPool local, IHttpClientFactory factory, IConfiguration config)
    {
        this.local = local;
        AgentContextTokens = Math.Max(1024, config.GetValue("JARVIS_MODEL_CONTEXT", 2048));
        largeTask = config["Routes:LargeTask"] ?? "nim";
        foreach (var section in config.GetSection("Providers").GetChildren())
        {
            if (!section.GetValue<bool>("Enabled")) continue;
            var credential = section["Credential"] ?? section.Key;
            if (!System.Text.RegularExpressions.Regex.IsMatch(credential, @"\A[a-zA-Z0-9_-]+\z") ||
                section.Key == "ollama" || section["Protocol"] != "openai-chat" ||
                !Uri.TryCreate(section["Endpoint"], UriKind.Absolute, out var endpoint) ||
                endpoint.Scheme != "https" || endpoint.UserInfo + endpoint.Query + endpoint.Fragment != "" ||
                endpoint.GetLeftPart(UriPartial.Authority) != config[$"CredentialOrigins:{credential}"])
                throw new InvalidOperationException($"Invalid provider or credential origin: {section.Key}");
            var directory = Environment.GetEnvironmentVariable("CREDENTIALS_DIRECTORY")
                ?? throw new InvalidOperationException("Missing systemd credentials");
            var key = File.ReadAllText(Path.Combine(directory, credential)).Trim();
            if (string.IsNullOrWhiteSpace(key) || key.Any(char.IsWhiteSpace) || string.IsNullOrWhiteSpace(section["Model"]))
                throw new InvalidOperationException($"Missing model or invalid key: {section.Key}");
            providers.Add(section.Key, new Cloud(factory, section, endpoint, key));
        }
    }

    public bool Allowed(string project, bool large) =>
        !large || providers.TryGetValue(largeTask, out var cloud) && cloud.Projects.Contains(project);

    public async Task<ModelReply> Ask(string project, string message, bool large, bool agent, CancellationToken ct, IReadOnlyList<ChatTurn>? history = null)
    {
        if (!large) return new(await local.Chat(message, ct, agent, history), "ollama", local.Model);
        if (!Allowed(project, large)) throw new InvalidOperationException("Cloud route denied");
        var provider = providers[largeTask];
        return new(await provider.Send(message, agent, ct, history), largeTask, provider.Model);
    }

    private sealed class Cloud(IHttpClientFactory factory, IConfigurationSection settings, Uri endpoint, string key)
    {
        public readonly string Model = settings["Model"]!;
        public readonly string[] Projects = settings.GetSection("Projects").Get<string[]>() ?? [];
        private readonly SemaphoreSlim slots = new(Limit(settings, "MaxConcurrent", 1, 128));
        private readonly RequestBudget budget = new(Limit(settings, "RequestsPerMinute", 5, 100000));
        private readonly int timeout = Limit(settings, "TimeoutSeconds", 120, 1800);
        private readonly int tokens = Limit(settings, "MaxOutputTokens", 2048, 1000000);
        private readonly bool jsonMode = settings.GetValue("JsonMode", true);

        private static int Limit(IConfiguration section, string name, int fallback, int max)
        {
            int value = section.GetValue(name, fallback);
            return value > 0 && value <= max ? value : throw new InvalidOperationException($"Invalid {name}");
        }

        public async Task<string> Send(string message, bool agent, CancellationToken ct, IReadOnlyList<ChatTurn>? history = null)
        {
            if (!await slots.WaitAsync(0, ct)) throw new CapacityException();
            try
            {
                budget.Start();
                using var client = factory.CreateClient("models");
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                deadline.CancelAfter(TimeSpan.FromSeconds(timeout));
                var body = new Dictionary<string, object> {
                    ["model"] = Model, ["max_tokens"] = tokens, ["stream"] = false,
                    ["messages"] = history == null ? [new ChatTurn("user", message)] : history.Concat([new ChatTurn("user", message)]).ToArray()
                };
                if (agent && jsonMode) body["response_format"] = new { type = "json_object" };
                using var request = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = JsonContent.Create(body) };
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
                using var response = await client.SendAsync(request, deadline.Token);
                if (response.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    var retry = response.Headers.RetryAfter;
                    budget.Pause(retry?.Delta ?? retry?.Date - DateTimeOffset.UtcNow ?? TimeSpan.FromMinutes(1));
                    throw new CapacityException();
                }
                response.EnsureSuccessStatusCode();
                using var doc = await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken: deadline.Token);
                if (doc?.RootElement.TryGetProperty("choices", out var choices) == true &&
                    choices.GetArrayLength() > 0 && choices[0].TryGetProperty("message", out var msg) &&
                    msg.TryGetProperty("content", out var content) && content.GetString() is { Length: > 0 } answer)
                    return answer;
                throw new InvalidOperationException("Invalid provider response");
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new HttpRequestException("Model timeout");
            }
            finally { slots.Release(); }
        }
    }
}
