using System.Collections.Concurrent;
using Jarvis.Middleware.Data;

namespace Jarvis.Middleware.Services;

public sealed record ConversationReply(string Answer, string Provider, string Model, Guid ConversationId);

/// <summary>One conversation path shared by typed, visual, and transcribed turns.</summary>
public sealed class ConversationService(ProviderRouter model, IServiceProvider services, ConversationContextBuilder contextBuilder)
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
            var older = recent.Count == contextBuilder.RecentLimit && message.Length <= 500
                ? await store.SearchOlder(project, id, message, recent[0].Sequence, contextBuilder.RetrievalLimit, ct)
                : [];
            var userName = await store.GetUserName(project, ct);
            var promptHistory = contextBuilder.Build(message, largeTask, recent, older, userName);
            var answer = await model.Ask(project, message, largeTask, false, ct, promptHistory);
            await store.AppendPair(project, id, message, answer.Answer, ct);
            return new(answer.Answer, answer.Provider, answer.Model, id);
        }
        finally { gate.Release(); }
    }
}

public sealed class ConversationBusyException : Exception;
