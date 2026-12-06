using System.Net.Http.Json;
using System.Text.Json;

namespace Jarvis.Middleware.Services;

public sealed class Speech(HttpClient http, IConfiguration config)
{
    public async Task<string> Transcribe(byte[] audio, CancellationToken ct)
    {
        if (config["JARVIS_DEMO_MODE"] == "1") return "Find a backend job and prepare an application";
        var url = config["JARVIS_STT_URL"] ?? throw new InvalidOperationException("JARVIS_STT_URL is required");
        using var response = await http.PostAsync(url, new ByteArrayContent(audio) { Headers = { ContentType = new("audio/wav") } }, ct);
        response.EnsureSuccessStatusCode();
        using var json = await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken: ct);
        return json?.RootElement.GetProperty("text").GetString() ?? throw new InvalidOperationException("Empty transcript");
    }

    public async Task<byte[]?> Synthesize(string text, CancellationToken ct)
    {
        if (config["JARVIS_DEMO_MODE"] == "1" || string.IsNullOrWhiteSpace(config["JARVIS_TTS_URL"])) return null;
        using var response = await http.PostAsJsonAsync(config["JARVIS_TTS_URL"], new { text }, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(ct);
    }
}
