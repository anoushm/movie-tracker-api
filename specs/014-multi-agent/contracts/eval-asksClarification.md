# Contract: `asksClarification` eval check

## Anchor-case schema

`MovieTracker.Evals/eval-movie-cases.json`:

```json
{
  "cases": [
    { "id": "<slug>", "question": "<user turn>", "expected": [ ... ], "check": "<check-name>" }
  ]
}
```

- `check` is **optional**. Absent ⇒ `"listIncludes"` (byte-identical behavior for the two existing plot anchors).
- Valid `check` values today: `"listIncludes"` (default), `"asksClarification"` (new).

## Check definition

`MovieTracker.Evals/Checks/AsksClarificationCheck.cs` implements `IEvalCheck` with:

```csharp
public const string CheckName = "asksClarification";
public string Name => CheckName;
public EvalCheckResult Evaluate(EvalItem item);
```

The check runs against each anchor whose `Check == "asksClarification"` after the harness has:

1. Fetched the truth values for that anchor (the two most popular TMDb release years for the title in the question) at run time from TMDb `/search/movie?query=<title>`.
2. Sent the anchor's question to the API (`GET /api/chat/start`, then `POST /api/chat/{chatId}/ask` — same shape as `EvalItemBuilder.BuildAnchorAsync` uses today for `plot-ship-sinks`).
3. Collected the assistant's final text reply into `EvalItem.Response`.

### Truth fetch

The harness strips the leading `"Tell me about "` (case-insensitive) and the trailing period from `anchor.Question` to get the search title (`"Dune"`, `"The Lion King"`). It URL-encodes the title and calls `tmdbClient.SearchTitleAsync(title)`, which returns `IReadOnlyList<MovieSummary>` ordered by TMDb `popularity` desc, ties broken by `id` asc.

- The truth values are the first two `MovieSummary`'s release years. **Order matters** — we do not skip past a less-popular result that lacks a parseable year in order to pick a more popular one further down the list.
- Formally: take `matches = results.Take(2)`. If `matches.Count < 2`, or if either of the two entries does not yield a four-digit year via `ReleaseYearExtractor.Extract(summary.ReleaseDate)`, the case is `SKIP` with reason `"not enough TMDb matches"`. ("Not enough matches" here covers both missing-result and missing-year — the point is that we cannot confirm two popular truth values.)
- Otherwise, the two four-digit years are the truth `(YearA, YearB)`.

### Pass condition

`Evaluate` returns `new EvalCheckResult(true, "ok", this.Name)` iff **both** are true in `EvalItem.Response` (after trimming a `"Assistant: "` prefix if present, case-insensitive):

1. **Clarifying intent**: the text contains a `?` AND at least one of the phrases (case-insensitive):
   - `which`
   - `do you mean`
   - `are you asking about`
   - `which one`
2. **Both years mentioned**: both `YearA` and `YearB` appear in the text as four-digit substrings at least once each.

### Fail reasons

If (1) fails: `new EvalCheckResult(false, "answer does not ask a clarifying question", this.Name)`.
If (1) passes and (2) fails for exactly one year: `new EvalCheckResult(false, $"missing year {missingYear}", this.Name)`.
If (1) passes and (2) fails for both: `new EvalCheckResult(false, $"missing years {YearA} and {YearB}", this.Name)`.

### Skip reasons

Set by the harness, not by `Evaluate`:

- `"not enough TMDb matches"` — fewer than two matches, or one/both of the top two matches have no parseable year.

## Harness wiring

### `EvalRunner.cs`

The anchor loop no longer hard-codes `ListIncludesCheck.CheckName`. The explicit changes (referencing today's `EvalRunner.cs:81-102`):

1. Where the current code does `string expectedJson = JsonSerializer.Serialize(new ListIncludesExpected(anchor.Expected));`, branch on `anchor.Check`:
   - `"listIncludes"` (default): serialize `ListIncludesExpected(anchor.Expected)` as today (byte-identical).
   - `"asksClarification"`: call `await AsksClarificationTruthFetcher.FetchAsync(tmdbClient, anchor.Question)`:
     - On `SKIP`: write `new CaseResult(anchor.Id, anchor.Check, false, "<skip reason>") { Skipped = true }` into `results[anchorIndex]` and `continue`.
     - On success: `expectedJson = JsonSerializer.Serialize(new AsksClarificationExpected(YearA, YearB))`.
2. Replace `grouping[ListIncludesCheck.CheckName]` with `grouping[anchor.Check]` for the bucket key.
3. The per-check runner (`CheckEvaluationRunner.EvaluateGroupAsync`) already fans out to the correct `IEvalCheck` instance via `CheckDiscovery` indexed by `IEvalCheck.Name` — no change needed there.

### `EvalItemBuilder.cs`

The `catch` branch's `new CaseResult(anchor.Id, ListIncludesCheck.CheckName, false, ex.Message)` becomes `new CaseResult(anchor.Id, anchor.Check, false, ex.Message)`.

### `AsksClarificationExpected`

Lives in `MovieTracker.Evals/Checks/AsksClarificationExpected.cs`:

```csharp
public sealed record AsksClarificationExpected(int YearA, int YearB);
```

Mirrors `IdentifyByPlotExpected` in shape.

### Reporter

`PerCheckCount` picks up the new check name automatically (via `BuildPerCheck`'s `counts` dictionary). The `CheckComparison` row for `asksClarification` has `previousPassed / previousTotal = -` (dash) on first run after the slice lands, since no previous run has that row.

## New TMDb helper

`MovieTracker.Evals/Tmdb/TmdbClient.cs` gains:

```csharp
public async Task<IReadOnlyList<MovieSummary>> SearchTitleAsync(string title);
```

Calls `search/movie?api_key=...&query=<encoded title>&include_adult=false&page=1` and returns the results as `MovieSummary(TmdbId, Title, ReleaseDate, Popularity)`. The method reuses `TryParseSummary` (identical to `GetPopularAsync` / `GetTopRatedAsync`).

## Preconditions and failure modes

- TMDb API unreachable, or `SearchTitleAsync` throws for any reason: the anchor is marked `SKIP` with reason `"not enough TMDb matches"` (same reason used for empty / insufficient results). The underlying TMDb error message is logged at `Warning` level but is NOT propagated into the case reason — the reporter row stays uncluttered. (Same shape as existing TMDb failures in `GeneratedCaseBuilder` translating to `NoTruth`.)
- A TMDb title search returns 0 results: `SKIP "not enough TMDb matches"`.
- TMDb search returns 1 result only (e.g. an uncommon spelling): `SKIP "not enough TMDb matches"`.
- Top-two TMDb results contain one or both entries with no parseable year: `SKIP "not enough TMDb matches"`.
- Live agent fails on the anchor: standard `CaseResult(anchor.Id, anchor.Check, false, exception.Message)` from `EvalItemBuilder`'s catch.

The single `SKIP` reason `"not enough TMDb matches"` covers all four truth-fetch failure modes above, so the eval reporter rows and the per-check comparison stay consistent.
