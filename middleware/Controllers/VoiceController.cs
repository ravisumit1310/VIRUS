using Jarvis.Middleware.Services;
using Microsoft.AspNetCore.Mvc;

namespace Jarvis.Middleware.Controllers;

[ApiController]
[Route("api/v1/projects/{project}/voice")]
public sealed class VoiceController(Speech speech, TaskEngine engine, ConversationService conversations) : ControllerBase
{
    [HttpPost("chat")]
    [RequestSizeLimit(10_000_000)]
    public async Task<IActionResult> Chat(string project, [FromQuery] Guid? conversationId, CancellationToken ct)
    {
        var audio = await ReadAudio(ct);
        if (audio is null) return BadRequest("Upload a WAV recording up to 10 MB");
        string transcript;
        try { transcript = await speech.Transcribe(audio, ct); }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or System.Text.Json.JsonException)
        { return Problem("Speech transcription unavailable", statusCode: 503); }

        ConversationReply answer;
        try { answer = await conversations.Run(project, transcript, false, conversationId, ct); }
        catch (UnauthorizedAccessException) { return StatusCode(403); }
        catch (KeyNotFoundException) { return NotFound(); }
        catch (ConversationBusyException) { return Conflict(new { error = "Conversation is busy" }); }
        catch (CapacityException) { return StatusCode(429); }
        catch (ContextBudgetExceededException) { return StatusCode(413); }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or System.Text.Json.JsonException or Npgsql.NpgsqlException)
        { return Problem("Conversation or model unavailable", statusCode: 503); }

        byte[]? spoken = null;
        try { spoken = await speech.Synthesize(answer.Answer, ct); }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException) { /* The saved text reply still succeeds. */ }
        return Ok(new { transcript, answer.Answer, answer.Provider, answer.Model, answer.ConversationId, answer.Title,
            audioBase64 = spoken is null ? null : Convert.ToBase64String(spoken) });
    }

    [HttpPost]
    [RequestSizeLimit(10_000_000)]
    public async Task<IActionResult> Post(string project, CancellationToken ct)
    {
        var audio = await ReadAudio(ct);
        if (audio is null) return BadRequest("Upload a WAV recording up to 10 MB");
        try
        {
            var transcript = await speech.Transcribe(audio, ct);
            var task = await engine.CreateAndRun(project, transcript, ct);
            var spoken = task.Answer is null ? null : await speech.Synthesize(task.Answer, ct);
            return Ok(new { transcript, task, audioBase64 = spoken is null ? null : Convert.ToBase64String(spoken) });
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
        {
            return Problem("Speech service unavailable", statusCode: 503);
        }
    }

    private async Task<byte[]?> ReadAudio(CancellationToken ct)
    {
        if (Request.ContentLength is 0 or > 10_000_000 || Request.ContentType != "audio/wav") return null;
        using var input = new MemoryStream();
        await Request.Body.CopyToAsync(input, ct);
        return input.Length is > 0 and <= 10_000_000 ? input.ToArray() : null;
    }
}
