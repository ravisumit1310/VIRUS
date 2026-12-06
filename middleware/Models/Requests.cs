namespace Jarvis.Middleware.Models;

public sealed record ChatRequest(string Message);
public sealed record TaskRequest(string Objective);
public sealed record ApprovalDecision(string TaskId, string PayloadSha256, string Decision);
