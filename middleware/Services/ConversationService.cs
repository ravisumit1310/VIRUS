using System.Collections.Concurrent;
using Jarvis.Middleware.Data;

namespace Jarvis.Middleware.Services;

public sealed record ConversationReply(string Answer, string Provider, string Model, Guid ConversationId, string Title);

/// <summary>One conversation path shared by typed, visual, and transcribed turns.</summary>
public sealed class ConversationService(ProviderRouter model, IServiceProvider services,
    ConversationContextBuilder contextBuilder, ConversationCompactor compactor, ILogger<ConversationService> logger)
{
    private static readonly ConcurrentDictionary<Guid, SemaphoreSlim> Locks = new();

    public async Task<ConversationReply> Run(string project, string message, bool largeTask, Guid? conversationId, CancellationToken ct)
    {
        if (!model.Allowed(project, largeTask)) throw new UnauthorizedAccessException("Model route denied");
        var store = services.GetService<ConversationStore>() ?? throw new InvalidOperationException("Conversation storage is not configured");
        var id = conversationId ?? await store.Create(project, ct);
        var gate = Locks.GetOrAdd(id, _ => new SemaphoreSlim(1, 1));
        if (!await gate.WaitAsync(0, ct)) throw new ConversationBusyException();
        try
        {
            var recent = await store.GetRecent(project, id, contextBuilder.RecentLimit, ct)
                ?? throw new KeyNotFoundException("Conversation not found");
            var summary = await store.GetSummary(project, id, ct);
            var older = recent.Count == contextBuilder.RecentLimit && message.Length <= 500
                ? await store.SearchOlder(project, id, message, recent[0].Sequence, contextBuilder.RetrievalLimit, ct)
                : [];
            var userName = await store.GetUserName(project, ct);
            var promptHistory = contextBuilder.Build(message, largeTask, recent, older, userName, summary?.Text);
            var answer = await model.Ask(project, message, largeTask, false, ct, promptHistory);
            var title = await store.AppendPair(project, id, message, answer.Answer, ct);
            // The user's answer is saved before the optional summary call.
            if (recent.Count == contextBuilder.RecentLimit)
            {
                try { await compactor.Compact(store, project, id, recent[0].Sequence, summary, ct); }
                catch (Exception ex) when (!ct.IsCancellationRequested && ex is not OutOfMemoryException)
                {
                    logger.LogWarning("Conversation {ConversationId} compaction skipped after {Reason}", id, ex.GetType().Name);
                }
            }
            return new(answer.Answer, answer.Provider, answer.Model, id, title);
        }
        finally { gate.Release(); }
    }
}

public sealed class ConversationBusyException : Exception;
