using Jarvis.Middleware.Services;
using Microsoft.AspNetCore.Mvc;

namespace Jarvis.Middleware.Controllers;

[ApiController]
[Route("api/v1/projects/{project}/health")]
public sealed class HealthController(IConfiguration config, ModelPool pool) : ControllerBase
{
    [HttpGet]
    public IActionResult Get(string project) => Ok(new
    {
        project, status = "ok", model = config["JARVIS_TEXT_MODEL"] ?? "gemma4:e2b", modelPool = pool.Snapshot()
    });
}
