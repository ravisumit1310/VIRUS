using Jarvis.Flow;
using Jarvis.Middleware.Data;
using Jarvis.Middleware.Models;
using System.Text.Json;

namespace Jarvis.Middleware.Services;

public sealed class TaskEngine(Store store, ProviderRouter model, McpTools tools)
{
    public async Task<TaskState> CreateAndRun(string project, string objective, CancellationToken ct, bool large = false)
    {
        var state = store.Create(project, objective);
        for (var step = 0; step < 5; step++)
        {
            state.Status = "running";
            store.Save(state, "planning");
            JsonElement proposal;
            try { proposal = Proposal.Parse((await model.Ask(project, Proposal.Prompt(objective, state.Results.TakeLast(2), tools.WebSearchAvailable), large, true, ct)).Answer); }
            catch (Exception ex) when (ex is ArgumentException or HttpRequestException or JsonException or InvalidOperationException)
            {
                state.Status = "failed";
                state.Answer = ex switch
                {
                    CapacityException => "Model rate or concurrency limit reached",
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
                var arguments = name switch
                {
                    "web.search" => new Dictionary<string, object?> { ["query"] = proposal.GetProperty("arguments").GetProperty("query").GetString() },
                    "web.fetch" => new Dictionary<string, object?> { ["url"] = proposal.GetProperty("arguments").GetProperty("url").GetString() },
                    _ => new Dictionary<string, object?>()
                };
                var result = await tools.Call(name, arguments, ct);
                state.Results.Add(new { tool = name, result });
                store.Save(state, "tool_completed");
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or HttpRequestException)
            {
                state.Status = "failed";
                state.Answer = "Tool call failed";
                store.Save(state, "failed");
                return state;
            }
        }
        state.Status = "failed";
        state.Answer = "Tool step limit reached";
        store.Save(state, "failed");
        return state;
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
