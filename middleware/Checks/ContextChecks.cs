using Jarvis.Middleware.Data;
using Jarvis.Middleware.Services;
using Microsoft.Extensions.Configuration;

static class ContextChecks
{
    public static void Run()
    {
        var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["JARVIS_CONTEXT_LOCAL_TOKENS"] = "512",
            ["JARVIS_CONTEXT_LOCAL_RESERVE"] = "128"
        }).Build();
        var builder = new ConversationContextBuilder(settings);
        var recent = new[] {
            new StoredTurn(10, "user", new string('x', 750)),
            new StoredTurn(11, "assistant", "The answer is 47."),
            new StoredTurn(12, "user", "Keep this fact.")
        };
        var history = builder.Build("What is the answer?", false, recent,
            [new ChatTurn("user", "The older test phrase is blue mango 47.")]);
        Check(history.Any(t => t.Content.Contains("blue mango 47")), "older relevant excerpt");
        Check(history.Any(t => t.Content == "Keep this fact."), "newest message retained");
        Check(history.All(t => t.Content.Length < 750), "oversized older turn removed");
        var used = ConversationContextBuilder.Estimate("What is the answer?") + 32 +
            history.Sum(t => ConversationContextBuilder.Estimate(t.Content) + 12);
        Check(used <= 384, "prompt within budget");
        try
        {
            builder.Build(new string('x', 1300), false, [], []);
            throw new Exception("Expected context rejection");
        }
        catch (ContextBudgetExceededException) { }
    }

    private static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception($"Context check failed: {name}");
    }
}
