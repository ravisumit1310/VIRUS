using Jarvis.Middleware.Models;
using Jarvis.Middleware.Services;
using Microsoft.AspNetCore.Mvc;

namespace Jarvis.Middleware.Controllers;

[ApiController]
[Route("api/v1/projects/{project}/chat")]
public sealed class ChatController(ModelPool model) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Post(string project, ChatRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Message) || request.Message.Length > 16000) return BadRequest();
        try { return Ok(new { answer = await model.Chat(request.Message, ct), provider = "ollama" }); }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
        {
            return Problem("Local model unavailable", statusCode: 503);
        }
    }
}
