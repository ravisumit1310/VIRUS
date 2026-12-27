using Jarvis.Flow;
using Jarvis.Middleware.Data;
using Jarvis.Middleware.Models;
using System.Text.Json;

namespace Jarvis.Middleware.Services;

public sealed class TaskEngine(Store store, ProviderRouter model, McpTools tools, ILogger<TaskEngine>? logger = null)
{
    public async Task<TaskState> CreateAndRun(string project, string objective, CancellationToken ct, bool large = false)
    {
        var state = store.Create(project, objective);
        for (var step = 0; step < 5; step++)
        {
            state.Status = "running";
            store.Save(state, "planning");
            JsonElement proposal;
            try { proposal = await GetProposal(project, objective, state, large, ct); }
            catch (Exception ex) when (ex is ArgumentException or HttpRequestException or JsonException or InvalidOperationException or OperationCanceledException)
            {
                logger?.LogWarning(ex, "Agent task {TaskId} could not get a model proposal", state.Id);
                state.Status = "failed";
                state.Answer = ex switch
                {
                    CapacityException => "Model rate or concurrency limit reached",
                    ArgumentException { Message: "Agent task exceeds model context" } => "Agent task is too long for model context",
                    JsonException or ArgumentException => "Invalid model proposal",
                    _ => "Model request failed"
                };
                store.Save(state, "failed");
                return state;
            }
            var action = proposal.GetProperty("action").GetString();
            if (action == "answer")
            {
                state.Answer = proposal.GetProperty("text").GetString();
                state.Status = "completed";
                store.Save(state, "completed");
                return state;
            }
            var name = proposal.GetProperty("name").GetString()!;
            if (name == "web.search" && !tools.WebSearchAvailable)
            {
                state.Status = "failed";
                state.Answer = "Web search is not configured on MI";
                store.Save(state, "failed");
                return state;
            }
            if (action == "approval")
            {
                if (!proposal.GetProperty("arguments").TryGetProperty("summary", out var summary) || summary.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(summary.GetString()) || summary.GetString()!.Length > 2000)
                {
                    state.Status = "failed";
                    state.Answer = "Invalid approval payload";
                    store.Save(state, "failed");
                    return state;
                }
                state.Approval = new Approval { Summary = summary.GetString()! };
                state.Approval.Hash = state.Approval.ComputeHash();
                state.Status = "awaiting_approval";
                store.Save(state, "approval_required");
                return state;
            }
            try
            {
                var definition = AgentTools.Find(name)!;
                var arguments = definition.Argument is null ? new Dictionary<string, object?>() :
                    new Dictionary<string, object?> { [definition.Argument] = proposal.GetProperty("arguments").GetProperty(definition.Argument).GetString() };
                var result = await tools.Call(name, arguments, ct);
                state.Results.Add(new { tool = name, result });
                store.Save(state, "tool_completed");
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or HttpRequestException or JsonException or OperationCanceledException)
            {
                logger?.LogWarning(ex, "Agent task {TaskId} tool {Tool} failed", state.Id, name);
                state.Status = "failed";
                state.Answer = ex is McpToolException toolError ? toolError.Code switch
                {
                    "WEB_HTTP_403" => "This website denied JARVIS access (HTTP 403).",
                    "WEB_TIMEOUT" => "The website did not respond within the time limit.",
                    "WEB_INVALID_URL" => "The website URL is not allowed.",
                    "WEB_UNSUPPORTED_RESPONSE" => "The website returned an unsupported response.",
                    _ => $"Tool {toolError.Tool} failed ({toolError.Code}). Check MI logs."
                } : "Tool call failed. Check MI logs.";
                store.Save(state, "failed");
                return state;
            }
        }
        state.Status = "failed";
        state.Answer = "Tool step limit reached";
        store.Save(state, "failed");
        return state;
    }

    private async Task<JsonElement> GetProposal(string project, string objective, TaskState state, bool large, CancellationToken ct)
    {
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            var prompt = Proposal.Prompt(objective, state.Results.TakeLast(2), tools.WebSearchAvailable,
                model.AgentContextTokens, retry: attempt == 2);
            var raw = (await model.Ask(project, prompt, large, true, ct)).Answer;
            try
            {
                var proposal = Proposal.Parse(raw);
                if (attempt == 2) logger?.LogInformation("Agent task {TaskId} proposal accepted after retry", state.Id);
                return proposal;
            }
            catch (Exception ex) when (ex is ArgumentException or JsonException)
            {
                var shape = Proposal.Inspect(raw);
                logger?.LogWarning("Agent task {TaskId} proposal rejected on attempt {Attempt}: {Reason}; format={Format}, action={Action}, text={HasText}, name={HasName}, arguments={HasArguments}",
                    state.Id, attempt, ex is JsonException ? "invalid-json" : ex.Message,
                    shape.Format, shape.Action, shape.HasText, shape.HasName, shape.HasArguments);
                if (attempt == 2) throw;
            }
        }
        throw new InvalidOperationException("Proposal retry loop ended unexpectedly");
    }

    public async Task<TaskState> Approve(string project, string taskId, string approvalId, string hash, string decision, CancellationToken ct)
    {
        if (decision is not ("approve" or "deny")) throw new ArgumentException("Decision must be approve or deny");
        if (store.Get(taskId)?.Project != project) throw new InvalidOperationException("Task belongs to another project");
        var state = store.ClaimApproval(taskId, approvalId, hash, decision == "approve");
        if (decision == "deny") return state;
        var arguments = new Dictionary<string, object?> { ["summary"] = state.Approval!.Summary, ["idempotencyKey"] = approvalId };
        try
        {
            state.Receipt = await tools.Call("demo.submit", arguments, ct);
            state.Status = "completed";
            state.Answer = "Demo submission recorded. No external application was sent.";
            store.Save(state, "completed");
            return state;
        }
        catch
        {
            state.Status = "needs_review";
            store.Save(state, "submission_uncertain");
            throw;
        }
    }
}
