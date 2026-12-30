using Jarvis.Middleware.Data;
using Jarvis.Middleware.Models;
using Jarvis.Middleware.Services;
using Microsoft.AspNetCore.Mvc;

namespace Jarvis.Middleware.Controllers;

[ApiController]
[Route("api/v1/projects/{project}/chat")]
public sealed class ChatController(ProviderRouter model, IServiceProvider services, VisionService vision, ConversationService conversations) : ControllerBase
{

    [HttpPost]
    public async Task<IActionResult> Post(string project, ChatRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Message) || request.Message.Length > 16000) return BadRequest();
        return await RunChat(project, request.Message, request.LargeTask, request.ConversationId, ct);
    }

    [HttpPost("vision")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(10_500_000)]
    public async Task<IActionResult> PostVision(string project, [FromForm] VisionChatRequest request, CancellationToken ct)
    {
        if (request.File is null || request.File.Length is <= 0 or > 10_000_000 || request.Message?.Length > 4000) return BadRequest();
        if (!model.Allowed(project, request.LargeTask)) return StatusCode(403);
        if (services.GetService<ConversationStore>() is null) return Problem("Conversation storage is not configured", statusCode: 503);
        if (!vision.Configured) return Problem("Vision services are not configured", statusCode: 503);
        await using var data = new MemoryStream();
        await request.File.CopyToAsync(data, ct);
        var bytes = data.ToArray();
        var type = MediaType(bytes);
        if (type is null) return BadRequest("Upload a PNG, JPEG, or PDF file");
        try
        {
            var context = await vision.Analyze(bytes, type, ct);
            var question = string.IsNullOrWhiteSpace(request.Message)
                ? type == "application/pdf" ? "Summarize this document." : "Describe this image."
                : request.Message.Trim();
            var available = 16000 - question.Length - 2;
            var enriched = question + "\n\n" + context.Text[..Math.Min(context.Text.Length, available)];
            return await RunChat(project, enriched, request.LargeTask, request.ConversationId, ct);
        }
        catch (HttpRequestException)
        {
            return Problem("Vision services unavailable", statusCode: 503);
        }
    }

    private async Task<IActionResult> RunChat(string project, string message, bool largeTask, Guid? conversationId, CancellationToken ct)
    {
        if (!model.Allowed(project, largeTask)) return StatusCode(403);
        try
        {
            var answer = await conversations.Run(project, message, largeTask, conversationId, ct);
            return Ok(new { answer.Answer, answer.Provider, answer.Model, answer.ConversationId, answer.Title });
        }
        catch (UnauthorizedAccessException) { return StatusCode(403); }
        catch (KeyNotFoundException) { return NotFound(); }
        catch (ConversationBusyException) { return Conflict(new { error = "Conversation is busy" }); }
        catch (CapacityException) { return StatusCode(429); }
        catch (ContextBudgetExceededException) { return StatusCode(413, new { error = "Message exceeds the selected model context budget" }); }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or System.Text.Json.JsonException or Npgsql.NpgsqlException)
        { return Problem("Conversation or model unavailable", statusCode: 503); }
    }

    private static string? MediaType(byte[] data)
    {
        if (data.AsSpan().StartsWith(new byte[] { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a })) return "image/png";
        if (data.AsSpan().StartsWith(new byte[] { 0xff, 0xd8, 0xff })) return "image/jpeg";
        if (data.AsSpan().StartsWith("%PDF-"u8)) return "application/pdf";
        return null;
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(string project, Guid id, CancellationToken ct)
    {
        var store = services.GetService<ConversationStore>();
        if (store == null) return Problem("Conversation storage is not configured", statusCode: 503);
        return await store.Get(project, id, ct) is { } conversation ? Ok(conversation) : NotFound();
    }

    [HttpGet]
    public async Task<IActionResult> List(string project, CancellationToken ct)
    {
        var store = services.GetService<ConversationStore>();
        return store is null ? Problem("Conversation storage is not configured", statusCode: 503)
            : Ok(new { conversations = await store.List(project, ct) });
    }

    [HttpPost("{id:guid}/title")]
    public async Task<IActionResult> Rename(string project, Guid id, RenameConversationRequest request, CancellationToken ct)
    {
        var title = string.Join(' ', (request.Title ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (title.Length is < 1 or > 80 || title.Any(char.IsControl)) return BadRequest("Title must be 1 to 80 characters");
        var store = services.GetService<ConversationStore>();
        if (store is null) return Problem("Conversation storage is not configured", statusCode: 503);
        return await store.Rename(project, id, title, ct) ? Ok(new { title }) : NotFound();
    }
}
