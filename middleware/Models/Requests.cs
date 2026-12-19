namespace Jarvis.Middleware.Models;

public sealed record ChatRequest(string Message, bool LargeTask = false, Guid? ConversationId = null);
public sealed record TaskRequest(string Objective, bool LargeTask = false);
public sealed record ApprovalDecision(string TaskId, string PayloadSha256, string Decision);
