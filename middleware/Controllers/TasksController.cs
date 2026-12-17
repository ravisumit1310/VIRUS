using Jarvis.Middleware.Data;
using Jarvis.Middleware.Models;
using Jarvis.Middleware.Services;
using Microsoft.AspNetCore.Mvc;

namespace Jarvis.Middleware.Controllers;

[ApiController]
[Route("api/v1/projects/{project}")]
public sealed class TasksController(TaskEngine engine, Store store, ProviderRouter router) : ControllerBase
{
    [HttpPost("agent/tasks")]
    public async Task<IActionResult> Create(string project, TaskRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Objective) || request.Objective.Length > 4000) return BadRequest();
        if (!router.Allowed(project, request.LargeTask)) return StatusCode(403);
        return Ok(await engine.CreateAndRun(project, request.Objective, ct, request.LargeTask));
    }

    [HttpGet("agent/tasks/{id}")]
    public IActionResult Get(string project, string id) => store.Get(id) is { } task && task.Project == project ? Ok(task) : NotFound();

    [HttpGet("agent/tasks/{id}/events")]
    public IActionResult Events(string project, string id) => store.Get(id) is { } task && task.Project == project ? Ok(store.Events(id)) : NotFound();

    [HttpPost("approvals/{id}")]
    public async Task<IActionResult> Approve(string project, string id, ApprovalDecision decision, CancellationToken ct)
    {
        try { return Ok(await engine.Approve(project, decision.TaskId, id, decision.PayloadSha256, decision.Decision, ct)); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return Conflict(new { error = ex.Message }); }
    }
}
