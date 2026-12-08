namespace MovieTracker.Api.Models;

public sealed record ResolverOutcome(string Kind, string? Title, int? ReleaseYear, string? TmdbId, string? ClarifyingQuestion);
