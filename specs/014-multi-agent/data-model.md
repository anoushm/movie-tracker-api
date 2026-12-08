# Data Model: Multi-Agent (Option B)

Internal records and schemas introduced by this slice. All C# types are `public sealed record` unless noted. File-scoped namespaces match the folder.

## 1. `ResolverOutcome`

File: `MovieTracker.Api/Models/ResolverOutcome.cs`.

```csharp
public sealed record ResolverOutcome(
    string Kind,
    string? Title,
    int? ReleaseYear,
    string? TmdbId,
    string? ClarifyingQuestion);
```

- `Kind` ∈ `"resolved"`, `"ambiguous"`, `"none"`. Lower-case, no enum.
- On `"resolved"`: `Title`, `ReleaseYear`, `TmdbId` MUST be non-null; `ClarifyingQuestion` MUST be null.
- On `"ambiguous"`: `ClarifyingQuestion` MUST be non-null and non-empty; `Title`, `ReleaseYear`, `TmdbId` MUST be null.
- On `"none"`: all four optional fields MUST be null.

The pipeline runs this validation after the resolver returns; a validation failure is treated as resolver `error` (per plan.md § Decisions A).

JSON schema (for `ChatResponseFormat.ForJsonSchema`):

```json
{
  "type": "object",
  "required": ["kind"],
  "additionalProperties": false,
  "properties": {
    "kind": { "type": "string", "enum": ["resolved", "ambiguous", "none"] },
    "title": { "type": ["string", "null"] },
    "releaseYear": { "type": ["integer", "null"] },
    "tmdbId": { "type": ["string", "null"] },
    "clarifyingQuestion": { "type": ["string", "null"] }
  }
}
```

## 2. `CriticVerdict`

File: `MovieTracker.Api/Models/CriticVerdict.cs`.

```csharp
public sealed record CriticVerdict(string Verdict, string Reason);
```

- `Verdict` ∈ `"supported"`, `"unsupported"`. Lower-case, no enum.
- `Reason` is a short free-form string (soft cap ≤ 200 chars; not enforced).

JSON schema:

```json
{
  "type": "object",
  "required": ["verdict", "reason"],
  "additionalProperties": false,
  "properties": {
    "verdict": { "type": "string", "enum": ["supported", "unsupported"] },
    "reason": { "type": "string" }
  }
}
```

## 3. `FunnyFactResult`

File: `MovieTracker.Api/Models/FunnyFactResult.cs`.

```csharp
public sealed record FunnyFactResult(string Fact, string WikipediaSummary);
```

Returned non-null only when `ChatPlanner.GenerateEnhancedFunnyFactAsync` produced a fact. `Fact` is the generated fact text (same 100-char soft limit as today). `WikipediaSummary` is the Wikipedia summary passed to the fact-generation prompt — never null (the method returns `null` for the whole result if no summary was used).

## 4. `TurnState` (workflow message)

File: `MovieTracker.Api/Chat/TurnState.cs` (internal; not under `Models/` because it is not a DTO).

```csharp
internal sealed record TurnState(
    string UserTurnText,
    MovieTrackerChatSession Session,
    Task<FunnyFactResult?> FunnyFactTask,
    ResolverOutcome? ResolverResult,
    FunnyFactResult? FunnyFactWhenAvailable,
    AIChatMessage? MainAssistantMessage,
    CriticVerdict? CriticResult);
```

The single record that flows through the workflow's three `FunctionExecutor`s. Each step produces a copy with its own fields filled in:

- After `ResolverStep`: `ResolverResult` is set.
- After `MainAgentStep`: `FunnyFactWhenAvailable` is set (awaited inside the step), `MainAssistantMessage` is set.
- After `CriticStep`: `CriticResult` is set; the step also may null out `Session.FunnyFact` when `CriticResult.Verdict == "unsupported"`.

## 5. `TurnResult` (workflow output)

File: `MovieTracker.Api/Chat/TurnResult.cs` (internal).

```csharp
internal sealed record TurnResult(
    AIChatMessage? NewAssistantMessage,
    string? ClarifyingQuestion,
    string? FunnyFact,
    string ResolverOutcomeKind,
    string? CriticOutcome);
```

- On resolver `ambiguous`: `ClarifyingQuestion` is set, `NewAssistantMessage` is null, `FunnyFact` is null (per FR-003's empty movie list and per FR-013's "critic does not run"), `CriticOutcome` is null.
- On resolver `resolved` or `none` with a funny fact **and a non-empty Wikipedia summary**: `NewAssistantMessage` holds the main agent's assistant message, `FunnyFact` is set (string) when critic is `supported` or `error`, null when `unsupported`, `CriticOutcome` is `"supported"` / `"unsupported"` / `"error"`.
- On resolver `resolved` or `none` with a funny fact **but an empty Wikipedia summary**: `NewAssistantMessage` is set, `FunnyFact` is set (fact kept unreviewed), `CriticOutcome` is **null** — the T025 edge skipped `CriticStep`, so no critic ran and no `chat-critic` span was emitted.
- On resolver `resolved` or `none` with no funny fact: `NewAssistantMessage` is set, `FunnyFact` is null, `CriticOutcome` is null.

The pipeline converts `TurnResult` into either `IChatPipeline.AskOutcome.Ok` or `IChatPipeline.AskV2Outcome.Ok` using the existing hydration path. On the `ambiguous` branch, the hydrator produces an assistant turn containing only the clarifying question text with an empty movie list.

## 6. `PlotAnchorCase` extension

File: `MovieTracker.Evals/Cases/PlotAnchorCase.cs`.

Current:

```csharp
public sealed class PlotAnchorCase
{
    public string Id { get; set; } = string.Empty;
    public string Question { get; set; } = string.Empty;
    public List<string> Expected { get; set; } = new List<string>();
}
```

Extended:

```csharp
public sealed class PlotAnchorCase
{
    public string Id { get; set; } = string.Empty;
    public string Question { get; set; } = string.Empty;
    public List<string> Expected { get; set; } = new List<string>();
    public string Check { get; set; } = "listIncludes";
}
```

- `Check` is optional in the JSON; `System.Text.Json`'s default-value behavior fills in `"listIncludes"` when absent, preserving byte-for-byte compatibility for the existing `plot-ship-sinks` and `plot-mob-family` anchors.
- Valid values: `"listIncludes"` (default), `"asksClarification"` (new).
- `PlotAnchorCaseLoader` does not change. `EvalRunner.cs` consumes `anchor.Check` instead of the hard-coded `ListIncludesCheck.CheckName` when picking the dispatch bucket and building the `CaseResult`. `EvalItemBuilder.cs` returns the anchor's `Check` name on `catch` instead of `ListIncludesCheck.CheckName`.

## 7. Anchor data (`eval-movie-cases.json`) after the slice

```json
{
  "cases": [
    {
      "id": "plot-ship-sinks",
      "question": "Show me movies where a ship sinks at the end",
      "expected": ["Titanic"]
    },
    {
      "id": "plot-mob-family",
      "question": "Show me classic mobster movies about a crime family",
      "expected": ["The Godfather"]
    },
    {
      "id": "asksClarification-dune",
      "question": "Tell me about Dune.",
      "expected": [],
      "check": "asksClarification"
    },
    {
      "id": "asksClarification-lion-king",
      "question": "Tell me about The Lion King.",
      "expected": [],
      "check": "asksClarification"
    }
  ]
}
```

The two existing anchors keep their JSON object byte-identical (no `"check"` key); their default `Check` property resolves to `"listIncludes"`.

## 8. `AsksClarificationCheck` inputs

The new check uses two inputs per case:

- The anchor's `Question` (e.g. `"Tell me about Dune."`) — used to fetch the truth values from TMDb `/search/movie?query=<question-title>` at run time (strip `"Tell me about "` and the trailing `.`, URL-encode the result).
- The assistant's final text reply (`EvalItem.Response`).

Truth values (fetched inline, not loaded from JSON):

```csharp
internal sealed record AsksClarificationTruth(int YearA, int YearB);
```

Derived from the first two results of `tmdbClient.SearchTitleAsync("Dune")`, ordered by TMDb `popularity` desc, tie-broken by `id` asc.

If `SearchTitleAsync` returns fewer than two results with parseable release years, the case is `SKIP` with reason `"not enough TMDb matches"`.

## 9. Workflow graph (summary)

```text
TurnState (UserTurnText, Session, FunnyFactTask, nulls...)
    │
    ▼
[ResolverStep]  — try/catch around resolverAgent.RunAsync;
                  fills ResolverResult (kind ∈ {resolved,ambiguous,none,error});
                  emits TurnResult if kind == ambiguous (terminal);
                  span "chat-resolver" + outcome
    │
    │  edge condition: outcome.Kind ∈ {resolved, none, error}
    ▼
[MainAgentStep] — starts mainAgent.RunAsync in parallel with the funny-fact task;
                  optional per-turn system message on {resolved};
                  writes chatSession.FunnyFact BEFORE chatSession.ChatHistory.AddRange;
                  fills MainAssistantMessage;
                  terminal when FunnyFactWhenAvailable == null OR WikipediaSummary is empty/whitespace;
                  span "chat-main-agent" (unchanged from main)
    │
    │  edge condition: FunnyFactWhenAvailable != null
    │                  AND !string.IsNullOrWhiteSpace(FunnyFactWhenAvailable.WikipediaSummary)
    ▼
[CriticStep]    — one 15s linked CTS bounds supervisor.BuildCriticAsync + criticAgent.RunAsync;
                  try/catch covers both calls + JSON parse (request OCE rethrown);
                  disposal via "as IAsyncDisposable" cast in finally (best-effort, unbounded);
                  verdict ∈ {supported, unsupported, error};
                  nulls chatSession.FunnyFact on "unsupported";
                  emits terminal TurnState;
                  span "chat-critic" + outcome
```

- Edges carry `TurnState` as the message type.
- Each executor is marked as an output source via `WorkflowBuilder.WithOutputFrom(resolverStep, mainAgentStep, criticStep)`. Only the executor on the terminal branch of a given run emits a `TurnResult` as workflow output.
- `InProcessExecution.RunAsync(workflow, initialTurnState)` produces a `Run`; the pipeline reads the final `TurnResult` from the run's completed events.
- Resolver and critic errors are handled **inside their executors**, so the forward edges fire normally and the workflow run always completes with a `TurnResult`. Explicitly:
  - `ResolverStep` catches any exception from `resolverAgent.RunAsync` or structured-output parse, emits `ResolverOutcome(kind: "error", ...)`, sets the `chat-resolver` span's `outcome=error` tag, and logs a warning. The forward edge to `MainAgentStep` fires because the condition accepts `error`.
  - The edge from `MainAgentStep` to `CriticStep` gates on `state.FunnyFactWhenAvailable != null && !string.IsNullOrWhiteSpace(state.FunnyFactWhenAvailable.WikipediaSummary)`. When no fact exists OR the Wikipedia summary is empty, the edge does not fire: `MainAgentStep` is the terminal executor, no `chat-critic` span is emitted, no `Chat-critic outcome=...` log line appears, and the fact (if any) is kept unreviewed. Handling the skip on the edge rather than inside the step keeps the condition in one place.
  - When `CriticStep` is invoked, one 15 s linked CTS bounds `supervisor.BuildCriticAsync` + `criticAgent.RunAsync` (not disposal — `IAsyncDisposable.DisposeAsync()` has no `CancellationToken`, so the `finally` awaits disposal unconditionally with a > 2 s warning log and a try/catch around the dispose call). The step wraps `supervisor.BuildCriticAsync`, the `criticAgent.RunAsync`, and the JSON verdict parse in a single outer try/catch. Any non-cancellation exception (including a timeout `OperationCanceledException` whose cancellation came from the step-local timeout CTS, not the request CT) emits a `TurnState` with `CriticResult = null`, sets the `chat-critic` span's `outcome=error` tag, logs a warning, and leaves `chatSession.FunnyFact` unchanged so the unreviewed funny fact is kept on the HTTP response. Request-level cancellation rethrow is forward-compatible defensive code (see plan.md § Cancellation propagation — no request `ct` reaches the pipeline in this slice). The critic agent (concrete type `GitHubCopilotAgent`, static type `AIAgent`) is disposed in a `finally` via an `as IAsyncDisposable` cast — the static `AIAgent` type does not declare `IAsyncDisposable`, so unconditional `DisposeAsync()` would not compile.
  - If `InProcessExecution.RunAsync` throws post-main-step, the pipeline's **single outer catch** inspects `chatSession.ChatHistory` and `chatSession.FunnyFact` directly — no observer, no runtime record. If a new assistant message exists in `chatSession.ChatHistory` since the turn started, the catch synthesises a `TurnResult` with `NewAssistantMessage = <that message>`, `FunnyFact = chatSession.FunnyFact`, `ResolverOutcomeKind = "error"`, `CriticOutcome = chatSession.FunnyFact != null ? "error" : null` and returns `200 OK`. Otherwise (no main message was written) it rethrows and the existing `013-chat-pipeline` outer catch returns `503 {"error":"Chat request failed."}`. See § 9 for the exact recovery snippet and the rationale for the direct-inspection design (no observer type, no intermediate snapshot record).

## 10. DI graph (new registrations only)

| Service | Shape | Lifetime |
|---|---|---|
| `CopilotClientSupervisor` | `services.AddSingleton<CopilotClientSupervisor>()` — holds a single `Lazy<Task<CopilotClient>>` initializer field that is **reassigned** on any init exception so the next turn retries from scratch (no cool-down, no `CriticInitFailure` record). | Singleton |
| `AIAgent` (resolver) | `services.AddKeyedScoped<AIAgent>("resolver", (sp, _) => BuildResolver(sp))` | Scoped (keyed) |
| `TurnWorkflow` | `services.AddScoped<TurnWorkflow>()` — the workflow is built from the scoped resolver, the existing scoped main agent, and three `FunctionExecutor` instances that capture `IServiceProvider`. The critic executor resolves `CopilotClientSupervisor` (singleton) and calls `supervisor.BuildCriticAsync` lazily on invocation, **not** at workflow-construction time; the workflow's scoped constructor therefore never touches the Copilot supervisor. (Note: `CriticAgentFactory` was merged into `CopilotClientSupervisor` — owner decision 2026-11-29.) | Scoped |
| `CopilotClientOptions` | Constructed inline inside the supervisor's lazy initializer; not DI-registered. | — |

No other registration changes. `ChatPipelineRegistration.AddChatPipeline` is extended; the `Program.cs` call site is unchanged.
