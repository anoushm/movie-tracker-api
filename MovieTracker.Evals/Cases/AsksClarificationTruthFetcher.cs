using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MovieTracker.Evals.Checks;
using MovieTracker.Evals.Tmdb;

namespace MovieTracker.Evals.Cases;

public static class AsksClarificationTruthFetcher
{
    private const string TellMeAboutPrefix = "Tell me about ";
    private const string SkipReason = "not enough TMDb matches";

    public static async Task<(AsksClarificationExpected? Expected, string? SkipReason)> FetchAsync(
        TmdbClient tmdbClient,
        string anchorQuestion)
    {
        string title = ExtractTitle(anchorQuestion);
        if (string.IsNullOrWhiteSpace(title))
        {
            return (null, SkipReason);
        }

        IReadOnlyList<MovieSummary> results;
        try
        {
            results = await tmdbClient.SearchTitleAsync(title);
        }
        catch (InvalidOperationException ex)
        {
            Console.WriteLine($"[warn] TMDb SearchTitleAsync('{title}') failed: {ex.Message}");
            return (null, SkipReason);
        }

        string normalized = title.Trim();
        List<MovieSummary> exactMatches = new List<MovieSummary>();
        foreach (MovieSummary summary in results)
        {
            if (string.Equals(summary.Title?.Trim(), normalized, StringComparison.OrdinalIgnoreCase))
            {
                exactMatches.Add(summary);
            }
        }

        if (exactMatches.Count < 2)
        {
            return (null, SkipReason);
        }

        int? yearA = ReleaseYearExtractor.Extract(exactMatches[0].ReleaseDate);
        int? yearB = ReleaseYearExtractor.Extract(exactMatches[1].ReleaseDate);
        if (yearA is null || yearB is null)
        {
            return (null, SkipReason);
        }

        return (new AsksClarificationExpected(yearA.Value, yearB.Value), null);
    }

    private static string ExtractTitle(string anchorQuestion)
    {
        string trimmed = anchorQuestion.Trim();
        if (trimmed.StartsWith(TellMeAboutPrefix, StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed.Substring(TellMeAboutPrefix.Length);
        }

        trimmed = trimmed.TrimEnd();
        if (trimmed.EndsWith('.'))
        {
            trimmed = trimmed.Substring(0, trimmed.Length - 1);
        }

        return trimmed.Trim();
    }
}
