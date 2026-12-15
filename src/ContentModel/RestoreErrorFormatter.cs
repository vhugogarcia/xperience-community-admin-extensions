using System.Text.RegularExpressions;

namespace XperienceCommunity.AdminExtensions;

/// <summary>
/// Turns a Continuous Deployment restore error (nested exceptions with stack traces, all in one string) into a
/// message for editors: the object that failed and the root cause. The full text goes to the Event log.
/// </summary>
internal static partial class RestoreErrorFormatter
{
    private const int MAX_LENGTH = 600;

    public static string Summarize(string error)
    {
        if (string.IsNullOrWhiteSpace(error))
        {
            return "The import failed. See the Event log.";
        }

        var messages = MessageRegex().Matches(error).Select(m => m.Groups["message"].Value.Trim()).Where(m => m.Length > 0).ToList();
        if (messages.Count == 0)
        {
            return Shorten(error.Trim());
        }

        string? objectName = messages.Select(m => ObjectRegex().Match(m)).FirstOrDefault(m => m.Success)?.Groups["name"].Value;

        string cause = messages[^1];
        int caused = cause.IndexOf("Caused exception:", StringComparison.Ordinal);
        if (caused >= 0)
        {
            cause = cause[(caused + "Caused exception:".Length)..].Trim();
        }

        cause = cause.Replace("The statement has been terminated.", string.Empty, StringComparison.Ordinal).Trim();

        string subject = objectName is null ? "An object of the package" : $"'{objectName}'";
        return Shorten($"{subject} couldn't be imported: {cause} Nothing was changed for it. The full error is in the Event log.");
    }

    private static string Shorten(string value) => value.Length <= MAX_LENGTH ? value : value[..(MAX_LENGTH - 3)] + "...";

    // "Message: <text>" up to the next "Exception type:" (or the end).
    [GeneratedRegex(@"Message:\s*(?<message>.*?)\s*(?=Exception type:|$)", RegexOptions.Singleline)]
    private static partial Regex MessageRegex();

    [GeneratedRegex("failed for object \"(?<name>[^\"]+)\"")]
    private static partial Regex ObjectRegex();
}
