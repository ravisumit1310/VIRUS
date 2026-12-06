using System.Net.Http.Json;
using System.Text.Json;

namespace Jarvis.Middleware.Services;

public sealed class ModelPool
{
    private sealed class Worker(string url, int limit)
    {
        public string Url { get; } = url.TrimEnd('/');
        public SemaphoreSlim Permit { get; } = new(limit, limit);
        public int InFlight;
        public DateTimeOffset UnhealthyUntil;
    }

    private readonly HttpClient _http;
    private readonly IConfiguration _config;
    private readonly Worker[] _workers;

    public ModelPool(HttpClient http, IConfiguration config)
    {
        _http = http;
        _config = config;
        var urls = (config["JARVIS_MODEL_URLS"] ?? config["JARVIS_OLLAMA_URL"] ?? "")
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var limit = int.TryParse(config["JARVIS_MODEL_CONCURRENCY"], out var value) && value is > 0 and <= 32 ? value : 1;
        _workers = urls.Select(url => new Worker(url, limit)).ToArray();
    }

    public async Task<string> Chat(string message, CancellationToken ct)
    {
        if (_config["JARVIS_DEMO_MODE"] == "1")
            return message.Contains("Verified results: []")
                ? "{\"action\":\"tool\",\"name\":\"demo.jobs\",\"arguments\":{}}"
                : "{\"action\":\"approval\",\"name\":\"demo.submit\",\"arguments\":{\"summary\":\"Apply to Example Co as Backend Engineer\"}}";

        if (_workers.Length == 0) throw new InvalidOperationException("JARVIS_MODEL_URLS is required");
        Exception? lastFailure = null;
        foreach (var worker in _workers.Where(w => w.UnhealthyUntil <= DateTimeOffset.UtcNow).OrderBy(w => Volatile.Read(ref w.InFlight)))
        {
            if (!await worker.Permit.WaitAsync(TimeSpan.FromSeconds(5), ct)) continue;
            Interlocked.Increment(ref worker.InFlight);
            try
            {
                using var response = await _http.PostAsJsonAsync($"{worker.Url}/api/chat", new
                {
                    model = _config["JARVIS_TEXT_MODEL"] ?? "gemma4:e2b",
                    messages = new[] { new { role = "user", content = message } },
                    stream = false
                }, ct);
                response.EnsureSuccessStatusCode();
                using var json = await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken: ct);
                return json?.RootElement.GetProperty("message").GetProperty("content").GetString() ?? throw new InvalidOperationException("Empty model response");
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException)
            {
                worker.UnhealthyUntil = DateTimeOffset.UtcNow.AddSeconds(15);
                lastFailure = ex;
            }
            finally
            {
                Interlocked.Decrement(ref worker.InFlight);
                worker.Permit.Release();
            }
        }
        throw new InvalidOperationException("No model worker is available or capacity is full", lastFailure);
    }

    public object Snapshot() => new
    {
        workers = _workers.Length,
        available = _workers.Count(worker => worker.UnhealthyUntil <= DateTimeOffset.UtcNow),
        inFlight = _workers.Sum(worker => Volatile.Read(ref worker.InFlight))
    };
}
