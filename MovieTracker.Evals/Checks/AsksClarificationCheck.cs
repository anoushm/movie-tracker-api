using System;
using System.Text.Json;
using Microsoft.Agents.AI;

namespace MovieTracker.Evals.Checks;

public sealed class AsksClarificationCheck : IEvalCheck
{
    public const string CheckName = "asksClarification";

    private static readonly string[] clarifyingPhrases = new[]
    {
        "which",
        "do you mean",
        "are you asking about",
        "which one",
    };

    public string Name => CheckName;

    public EvalCheckResult Evaluate(EvalItem item)
    {
        if (string.IsNullOrEmpty(item.ExpectedOutput))
        {
            return new EvalCheckResult(false, "no expected years", this.Name);
        }

        AsksClarificationExpected? expected;
        try
        {
            expected = JsonSerializer.Deserialize<AsksClarificationExpected>(item.ExpectedOutput);
        }
        catch (JsonException ex)
        {
            return new EvalCheckResult(false, $"could not parse ExpectedOutput: {ex.Message}", this.Name);
        }

        if (expected is null)
        {
            return new EvalCheckResult(false, "no expected years", this.Name);
        }

        string raw = item.Response ?? string.Empty;
        string stripped = StripAssistantPrefix(raw);
        string lowered = stripped.ToLowerInvariant();

        bool hasQuestionMark = stripped.Contains('?');
        bool hasClarifyingPhrase = false;
        foreach (string phrase in clarifyingPhrases)
        {
            if (lowered.Contains(phrase))
            {
                hasClarifyingPhrase = true;
                break;
            }
        }

        if (!hasQuestionMark || !hasClarifyingPhrase)
        {
            return new EvalCheckResult(false, "answer does not ask a clarifying question", this.Name);
        }

        string yearAText = expected.YearA.ToString();
        string yearBText = expected.YearB.ToString();
        bool hasYearA = stripped.Contains(yearAText);
        bool hasYearB = stripped.Contains(yearBText);

        if (!hasYearA && !hasYearB)
        {
            return new EvalCheckResult(false, $"missing years {expected.YearA} and {expected.YearB}", this.Name);
        }

        if (!hasYearA)
        {
            return new EvalCheckResult(false, $"missing year {expected.YearA}", this.Name);
        }

        if (!hasYearB)
        {
            return new EvalCheckResult(false, $"missing year {expected.YearB}", this.Name);
        }

        return new EvalCheckResult(true, "ok", this.Name);
    }

    private static string StripAssistantPrefix(string text)
    {
        const string prefix = "Assistant: ";
        if (text.Length >= prefix.Length
            && text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return text.Substring(prefix.Length);
        }

        return text;
    }
}
