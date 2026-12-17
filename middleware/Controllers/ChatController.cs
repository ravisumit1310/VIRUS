using Jarvis.Middleware.Models;
using Jarvis.Middleware.Services;
using Microsoft.AspNetCore.Mvc;

namespace Jarvis.Middleware.Controllers;

[ApiController]
[Route("api/v1/projects/{project}/chat")]
public sealed class ChatController(ProviderRouter model) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Post(string project, ChatRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Message) || request.Message.Length > 16000) return BadRequest();
        if (!model.Allowed(project, request.LargeTask)) return StatusCode(403);
        try { return Ok(await model.Ask(project, request.Message, request.LargeTask, false, ct)); }
        catch (CapacityException) { return StatusCode(429); }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or System.Text.Json.JsonException)
        {
            return Problem("Model unavailable", statusCode: 503);
        }
    }
}
