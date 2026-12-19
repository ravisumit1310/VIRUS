using Jarvis.Middleware.Data;
using Jarvis.Middleware.Models;
using Jarvis.Middleware.Services;
using Microsoft.AspNetCore.Mvc;
using System.Collections.Concurrent;

namespace Jarvis.Middleware.Controllers;

[ApiController]
[Route("api/v1/projects/{project}/chat")]
public sealed class ChatController(ProviderRouter model, IServiceProvider services) : ControllerBase
{
    private static readonly ConcurrentDictionary<Guid, SemaphoreSlim> Locks = new();

    [HttpPost]
    public async Task<IActionResult> Post(string project, ChatRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Message) || request.Message.Length > 16000) return BadRequest();
        if (!model.Allowed(project, request.LargeTask)) return StatusCode(403);
        var store = services.GetService<ConversationStore>();
        if (store == null) return Problem("Conversation storage is not configured", statusCode: 503);
        Guid id;
        if (request.ConversationId is { } existing) id = existing;
        else id = await store.Create(project, ct);
        var gate = Locks.GetOrAdd(id, _ => new SemaphoreSlim(1, 1));
        if (!await gate.WaitAsync(0, ct)) return Conflict(new { error = "Conversation is busy" });
        try
        {
            var conversation = await store.Get(project, id, ct);
            if (conversation == null) return NotFound();
            var recent = conversation.Messages.TakeLast(20).ToArray();
            var answer = await model.Ask(project, request.Message, request.LargeTask, false, ct, recent);
            await store.AppendPair(project, id, request.Message, answer.Answer, ct);
            return Ok(new { answer.Answer, answer.Provider, answer.Model, conversationId = id });
        }
        catch (CapacityException) { return StatusCode(429); }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or System.Text.Json.JsonException or Npgsql.NpgsqlException)
        { return Problem("Conversation or model unavailable", statusCode: 503); }
        finally { gate.Release(); }
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(string project, Guid id, CancellationToken ct)
    {
        var store = services.GetService<ConversationStore>();
        if (store == null) return Problem("Conversation storage is not configured", statusCode: 503);
        return await store.Get(project, id, ct) is { } conversation ? Ok(conversation) : NotFound();
    }
}
