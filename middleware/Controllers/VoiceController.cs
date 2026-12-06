using Jarvis.Middleware.Services;
using Microsoft.AspNetCore.Mvc;

namespace Jarvis.Middleware.Controllers;

[ApiController]
[Route("api/v1/projects/{project}/voice")]
public sealed class VoiceController(Speech speech, TaskEngine engine) : ControllerBase
{
    [HttpPost]
    [RequestSizeLimit(10_000_000)]
    public async Task<IActionResult> Post(string project, CancellationToken ct)
    {
        if (Request.ContentLength is 0 or > 10_000_000) return BadRequest();
        using var input = new MemoryStream();
        await Request.Body.CopyToAsync(input, ct);
        if (input.Length is 0 or > 10_000_000) return BadRequest();
        try
        {
            var transcript = await speech.Transcribe(input.ToArray(), ct);
            var task = await engine.CreateAndRun(project, transcript, ct);
            var audio = task.Answer is null ? null : await speech.Synthesize(task.Answer, ct);
            return Ok(new { transcript, task, audioBase64 = audio is null ? null : Convert.ToBase64String(audio) });
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
        {
            return Problem("Speech service unavailable", statusCode: 503);
        }
    }
}
