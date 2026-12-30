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
        Check(PersonalFactExtractor.Name("I am sumit, I am trying to make you my friend") == "sumit", "self-introduction extracted");
        Check(PersonalFactExtractor.Name("My name is Sumit.") == "Sumit", "explicit name extracted");
        Check(PersonalFactExtractor.Name("I am trying to build an app") is null, "ordinary statement is not a name");
        Check(PersonalFactExtractor.Name("I am happy, I want help") is null, "feeling is not a name");
        var withName = builder.Build("Who am I?", false, [new StoredTurn(50, "assistant", "A later unrelated reply.")], [], "sumit");
        Check(withName[0].Role == "system" && withName[0].Content.Contains("sumit"), "saved name leads prompt after old chat is trimmed");
        var longAnswer = "C# pyramid code: " + new string('x', 1800) + " End of pyramid explanation.";
        var followUp = builder.Build("Can you tell me this in short?", false,
            [new StoredTurn(20, "user", "Print a pyramid in C#."), new StoredTurn(21, "assistant", longAnswer)], []);
        Check(followUp.Any(t => t.Role == "assistant" && t.Content.Contains("pyramid code")
            && t.Content.Contains("pyramid explanation") && t.Content.Contains("omitted")), "long prior answer excerpt retained");
        Check(followUp.Any(t => t.Content == "Print a pyramid in C#."), "prior question retained after clipping");
        var followUpCost = ConversationContextBuilder.Estimate("Can you tell me this in short?") + 32 +
            followUp.Sum(t => ConversationContextBuilder.Estimate(t.Content) + 12);
        Check(followUpCost <= 384, "follow-up within budget");
        var oldSummary = "The user is Sumit and asked for a C# pyramid. The answer used nested loops.";
        var withSummary = new ConversationContextBuilder(new ConfigurationBuilder().Build()).Build(
            "Please shorten it", false, [new StoredTurn(100, "assistant", "Recent reply")], [],
            summary: oldSummary);
        Check(withSummary.Any(t => t.Content.Contains("The user is Sumit")), "older summary reaches model");
        Check(withSummary.Any(t => t.Content == "Recent reply"), "summary does not replace recent reply");
        var summaryCost = ConversationContextBuilder.Estimate("Please shorten it") + 32 +
            withSummary.Sum(t => ConversationContextBuilder.Estimate(t.Content) + 12);
        Check(summaryCost <= 1536, "summary stays within local context budget");
        Check(ConversationTitle.FromMessage("  Plan   a  trip\nPrivate details") == "Plan a trip", "chat title from first line");
        Check(ConversationTitle.FromMessage(new string('x', 100)).Length == 64, "long title bounded");
        var compactionPrompt = ConversationCompactor.Prompt(oldSummary,
            Enumerable.Range(1, 8).Select(i => new StoredTurn(i, "user", new string('x', 1000))).ToArray());
        Check(compactionPrompt.Length < 2500 && compactionPrompt.Contains("Previous summary"), "compaction input bounded");
        var hindiPrompt = ConversationCompactor.Prompt(new string('अ', 1000),
            Enumerable.Range(1, 8).Select(i => new StoredTurn(i, "user", new string('ह', 1000))).ToArray());
        Check(System.Text.Encoding.UTF8.GetByteCount(hindiPrompt) < 2600, "multibyte compaction input bounded");
        Check(ConversationCompactor.Normalize("  Important   fact  ") == "Important fact", "summary normalized");
        var retry = builder.Build("Please shorten the C# pyramid answer above.", false,
            [new StoredTurn(20, "user", "Print a pyramid in C#."),
             new StoredTurn(21, "assistant", longAnswer),
             new StoredTurn(22, "user", "Can you tell me this in short?"),
             new StoredTurn(23, "assistant", "Please provide the text you want shortened.")], []);
        Check(retry.Any(t => t.Role == "assistant" && t.Content.Contains("pyramid code")
            && t.Content.Contains("omitted")), "retry reaches answer before unhelpful turn");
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
