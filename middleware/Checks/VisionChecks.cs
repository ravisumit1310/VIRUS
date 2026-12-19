using System.Net;
using System.Text;
using Jarvis.Middleware.Services;
using Microsoft.Extensions.Configuration;

static class VisionChecks
{
    public static async Task Run()
    {
        var seen = new List<string>();
        using var http = new HttpClient(new Stub(async request =>
        {
            seen.Add(request.RequestUri!.AbsolutePath);
            if (request.RequestUri.AbsolutePath == "/parse")
            {
                Ensure(request.Content!.Headers.ContentType!.MediaType == "multipart/form-data", "OCR multipart");
                var multipart = await request.Content.ReadAsStringAsync();
                Ensure(multipart.Contains("name=file") || multipart.Contains("name=\"file\""), "OCR file field");
                return Json("{\"text\":\"SHOP\"}");
            }
            Ensure(request.Content!.Headers.ContentType!.MediaType == "image/png", "Mirage raw image");
            Ensure((await request.Content.ReadAsByteArrayAsync()).SequenceEqual(new byte[] { 1, 2, 3 }), "Mirage bytes");
            return Json("{\"scene\":{\"background\":\"black\"}}");
        }));
        var service = new VisionService(http, Config());
        var image = await service.Analyze([1, 2, 3], "image/png", CancellationToken.None);
        Ensure(image.OcrAvailable && image.MirageAvailable && image.Text.Contains("SHOP") && image.Text.Contains("black"), "combined visual context");
        Ensure(seen.Order().SequenceEqual(new[] { "/describe", "/parse" }), "both image services called");

        seen.Clear();
        var pdf = await service.Analyze([4, 5], "application/pdf", CancellationToken.None);
        Ensure(pdf.OcrAvailable && !pdf.MirageAvailable && seen.SequenceEqual(["/parse"]), "PDF skips image-only Mirage");

        using var fallbackHttp = new HttpClient(new Stub(request => Task.FromResult(
            request.RequestUri!.AbsolutePath == "/parse" ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : Json("{\"objects\":[]}"))));
        var fallback = await new VisionService(fallbackHttp, Config()).Analyze([1, 2, 3], "image/png", CancellationToken.None);
        Ensure(!fallback.OcrAvailable && fallback.MirageAvailable, "partial vision failure");
    }

    private static IConfiguration Config() => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["JARVIS_OCR_URL"] = "http://lenovo:11500/parse",
        ["JARVIS_MIRAGE_URL"] = "http://lenovo:11501/describe"
    }).Build();

    private static HttpResponseMessage Json(string value) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(value, Encoding.UTF8, "application/json")
    };

    private static void Ensure(bool result, string name)
    {
        if (!result) throw new Exception("Vision check failed: " + name);
    }

    private sealed class Stub(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => respond(request);
    }
}
