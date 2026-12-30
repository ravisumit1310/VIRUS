namespace Jarvis.Middleware.Models;

public sealed record ChatRequest(string Message, bool LargeTask = false, Guid? ConversationId = null);
public sealed record RenameConversationRequest(string Title);
public sealed class VisionChatRequest
{
    public IFormFile? File { get; set; }
    public string? Message { get; set; }
    public bool LargeTask { get; set; }
    public Guid? ConversationId { get; set; }
}
public sealed record TaskRequest(string Objective, bool LargeTask = false);
public sealed record ApprovalDecision(string TaskId, string PayloadSha256, string Decision);
