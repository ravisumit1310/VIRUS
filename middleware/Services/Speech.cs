using System.Net.Http.Json;
using System.Text.Json;
using System.Net.Http.Headers;

namespace Jarvis.Middleware.Services;

public sealed class Speech(HttpClient http, IConfiguration config)
{
    public async Task<string> Transcribe(byte[] audio, CancellationToken ct)
    {
        if (config["JARVIS_DEMO_MODE"] == "1") return "Find a backend job and prepare an application";
        var url = config["JARVIS_STT_URL"];
        if (string.IsNullOrWhiteSpace(url)) throw new InvalidOperationException("JARVIS_STT_URL is required");
        using var content = CreateTranscriptionContent(audio);
        using var response = await http.PostAsync(url, content, ct);
        response.EnsureSuccessStatusCode();
        using var json = await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken: ct);
        if (json?.RootElement.TryGetProperty("text", out var value) != true || value.GetString() is not { } text || string.IsNullOrWhiteSpace(text))
            throw new InvalidOperationException("Empty transcript");
        return text.Trim();
    }

    private HttpContent CreateTranscriptionContent(byte[] audio)
    {
        if (config["JARVIS_STT_PROVIDER"] != "ollama")
            return new ByteArrayContent(audio) { Headers = { ContentType = new MediaTypeHeaderValue("audio/wav") } };
        var model = config["JARVIS_STT_MODEL"] ?? config["JARVIS_TEXT_MODEL"];
        if (string.IsNullOrWhiteSpace(model)) throw new InvalidOperationException("JARVIS_STT_MODEL is required");
        var form = new MultipartFormDataContent();
        form.Add(new StringContent(model), "model");
        form.Add(new StringContent("json"), "response_format");
        var file = new ByteArrayContent(audio);
        file.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        form.Add(file, "file", "recording.wav");
        return form;
    }

    public async Task<byte[]?> Synthesize(string text, CancellationToken ct)
    {
        if (config["JARVIS_DEMO_MODE"] == "1" || string.IsNullOrWhiteSpace(config["JARVIS_TTS_URL"])) return null;
        using var response = await http.PostAsJsonAsync(config["JARVIS_TTS_URL"], new { text }, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(ct);
    }
}
