using System.Net;
using System.Text;
using Jarvis.Middleware.Services;
using Microsoft.Extensions.Configuration;

static class SpeechChecks
{
    public static async Task Run()
    {
        var wav = Encoding.ASCII.GetBytes("RIFFtestWAVE");
        using var http = new HttpClient(new Stub(async request =>
        {
            Ensure(request.RequestUri?.AbsolutePath == "/v1/audio/transcriptions", "Ollama transcription path");
            Ensure(request.Content?.Headers.ContentType?.MediaType == "multipart/form-data", "multipart audio upload");
            var body = await request.Content!.ReadAsStringAsync();
            Ensure((body.Contains("name=\"model\"") || body.Contains("name=model")) && body.Contains("gemma4:e2b-it-q4_K_M"), "selected Gemma model");
            Ensure((body.Contains("name=\"file\"") || body.Contains("name=file")) && body.Contains("recording.wav"), "WAV file field");
            Ensure(body.Contains("RIFFtestWAVE"), "recording bytes");
            return Json("{\"text\":\"Set a timer for 5 minutes\"}");
        }));
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["JARVIS_STT_PROVIDER"] = "ollama",
            ["JARVIS_STT_URL"] = "http://lenovo:11434/v1/audio/transcriptions",
            ["JARVIS_TEXT_MODEL"] = "gemma4:e2b-it-q4_K_M"
        }).Build();
        Ensure(await new Speech(http, config).Transcribe(wav, default) == "Set a timer for 5 minutes", "transcript returned");

        config["JARVIS_STT_URL"] = "";
        try
        {
            await new Speech(http, config).Transcribe(wav, default);
            throw new Exception("Missing STT URL was accepted");
        }
        catch (InvalidOperationException ex) when (ex.Message == "JARVIS_STT_URL is required") { }
    }

    private static HttpResponseMessage Json(string value) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(value, Encoding.UTF8, "application/json")
    };

    private static void Ensure(bool condition, string name)
    {
        if (!condition) throw new Exception($"Speech check failed: {name}");
    }

    private sealed class Stub(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => respond(request);
    }
}
