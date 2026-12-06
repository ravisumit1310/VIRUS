namespace Jarvis.Middleware.Models;

public sealed class TaskState(string id, string project, string objective)
{
    public string Id { get; init; } = id;
    public string Project { get; init; } = project;
    public string Objective { get; init; } = objective;
    public string Status { get; set; } = "received";
    public List<object> Results { get; set; } = [];
    public string? Answer { get; set; }
    public Approval? Approval { get; set; }
    public object? Receipt { get; set; }
}
