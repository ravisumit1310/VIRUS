using System.Text.RegularExpressions;

namespace Jarvis.Middleware.Services;

/// <summary>Extracts only explicit, short self-introductions from a user's own text.</summary>
public static partial class PersonalFactExtractor
{
    private static readonly HashSet<string> NotNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "an", "fine", "good", "happy", "here", "sorry", "trying", "working",
        "looking", "interested", "confused", "new", "ready", "sure", "not"
    };

    public static string? Name(string message)
    {
        // Do not infer names from model replies, quoted text, or arbitrary profile claims.
        // The short "I am Sumit, I ..." form covers a common first introduction.
        var match = NameStatement().Match(message);
        if (!match.Success) match = Introduction().Match(message);
        if (!match.Success) return null;
        var name = match.Groups[1].Value;
        return NotNames.Contains(name) ? null : name;
    }

    [GeneratedRegex(@"(?im)^\s*my name is\s+([a-z][a-z'-]{1,39})(?=\s*(?:[.!?,]|$))", RegexOptions.IgnoreCase)]
    private static partial Regex NameStatement();

    [GeneratedRegex(@"(?im)^\s*i am\s+([a-z][a-z'-]{1,39})(?=\s*(?:[.!?]|$|,\s*i\b))", RegexOptions.IgnoreCase)]
    private static partial Regex Introduction();
}
