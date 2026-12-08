---
description: "Task list for 014-multi-agent"
---

# Tasks: Multi-Agent (Option B)

**Input**: Design documents from `specs/014-multi-agent/` — `prompt.md` (owner), `spec.md`, `plan.md`, `research.md`, `data-model.md`, `contracts/chat-ask-v2.md`, `contracts/eval-asksClarification.md`, `quickstart.md`.

**Prerequisites**: plan.md approved; owner has approved the four `prompt.md` gates **and** the Principle IV deviation (5th gate in plan.md): resolver hand-off form, Copilot-token config key name, Dockerfile change (if any), MAF workflow shape, Copilot soft-dependency without `/health/copilot` probe.

**Tests**: no new test project or test tasks. The slice is validated end-to-end through `dotnet build movie-tracker-api.slnx` and the `MovieTracker.Evals` harness per `quickstart.md` and FR-037.

**Organization**: tasks are grouped by user story. The five Phase-3+ phases map one-to-one to the five user stories in `spec.md` (US1 resolver, US2 critic, US3 workflow, US4 telemetry, US5 `asksClarification` anchors, US6 infrastructure and docs).

## Format: `[ID] [P?] [Story] Description`

- **[P]**: Can run in parallel (different files, no dependencies on incomplete tasks).
- **[Story]**: User story label for Phase 3+ tasks; omitted for Setup / Foundational / Polish.

## Path Conventions

- All paths are repository-relative to `C:\projects\dev\movie-tracker-api`.
- `MovieTracker.Api/` = ASP.NET Core API project.
- `MovieTracker.Evals/` = console eval harness project.

## Code style (binding for every edited or new file)

- Explicit types; never `var`.
- Braces on every `if` (including single-line bodies).
- No code comments.
- Private fields plain camelCase (no leading underscore).
- One type per file.
- File-scoped namespaces matching the folder.

## Scope Guard reminder

The only paths this slice may touch are listed in `plan.md` § "Source Code (repository root)" and `spec.md` FR-036. Each task below specifies its file(s); no task should edit a file outside those lists.

---

## Phase 1: Setup

Step 0 of `prompt.md` already created the branch and left the working tree ready. No automation command runs here. (Previously T001 held a no-op placeholder; removed.) Setup moves straight into Phase 2.

---

## Phase 2: Foundational (blocking prerequisites)

**Purpose**: install packages, verify APIs, capture the build-warning baseline, resolve the Claude Haiku 5.5 model id, and add the new DTO shapes. Blocks every user story because US1-US6 all depend on the DTOs and on the pinned package references.

**⚠️ CRITICAL**: no user-story work (Phase 3+) can begin until Phase 2 completes.

- [X] T002 Capture the pre-change build-warning baseline (per `quickstart.md` §5 and FR-037). From the repo root run `dotnet build movie-tracker-api.slnx 2>&1 | Tee-Object 'C:\projects\temp\build-a.log'`. The log file is the baseline for the diff in T034. Acceptance: `C:\projects\temp\build-a.log` exists and contains the full output of a successful `main`-equivalent build.
- [X] T003 Install the three new packages into `MovieTracker.Api/MovieTracker.Api.csproj` (per `plan.md` §"Package pins"): `dotnet add MovieTracker.Api package Microsoft.Agents.AI.Workflows --version 1.17.0`, `dotnet add MovieTracker.Api package Microsoft.Agents.AI.GitHub.Copilot --version 1.17.0`, `dotnet add MovieTracker.Api package GitHub.Copilot.SDK --version 1.0.34`. Acceptance: `MovieTracker.Api/MovieTracker.Api.csproj` contains all three `PackageReference`s at the exact pinned versions; `dotnet restore` succeeds.
- [X] T004 Verify the installed APIs by reflection against the pinned DLLs. Recreate the probe in `C:\projects\temp\maf-probe\` (used in `research.md` §1) and confirm the following names resolve as described: `Microsoft.Agents.AI.Workflows.WorkflowBuilder.AddEdge(ExecutorBinding, ExecutorBinding, Func<object,bool>, string, bool)`; `Microsoft.Agents.AI.Workflows.InProcessExecution.RunAsync<T>(Workflow, T, string, CancellationToken)`; `Microsoft.Agents.AI.Workflows.FunctionExecutor<TInput, TOutput>`; `Microsoft.Agents.AI.Workflows.WorkflowBuilder.WithOutputFrom(...)`; `GitHub.Copilot.CopilotClientExtensions.AsAIAgent(CopilotClient, SessionConfig, bool, string, string, string)`; `GitHub.Copilot.CopilotClient.ctor(CopilotClientOptions)`; `GitHub.Copilot.CopilotClient.StartAsync(CancellationToken)`; `GitHub.Copilot.CopilotClient.ListModelsAsync(CancellationToken)`; `GitHub.Copilot.CopilotClientOptions.GitHubToken`; `GitHub.Copilot.CopilotClientOptions.UseLoggedInUser`; `GitHub.Copilot.SessionConfig.SessionId`, `.Name`, `.Model`. Also verify three pinned shapes that downstream tasks depend on and record them here:
  - `Microsoft.Agents.AI.AIAgent` — is it `IAsyncDisposable`? **Confirmed 2026-11-29 (probe output): `AIAgent` is abstract and does NOT implement `IAsyncDisposable` or `IDisposable`. The concrete `Microsoft.Agents.AI.GitHub.Copilot.GitHubCopilotAgent` returned by `CopilotClientExtensions.AsAIAgent` DOES implement `IAsyncDisposable`. Downstream tasks (T024) therefore use `IAsyncDisposable? disposable = criticAgent as IAsyncDisposable;` and call `await disposable.DisposeAsync()` when non-null — not an unconditional `criticAgent.DisposeAsync()` which would not compile.**
  - `AIAgent.RunAsync` return type. **Confirmed: `Task<Microsoft.Agents.AI.AgentResponse>` (not `AgentRunResponse` — no such type exists in 1.17.0). The eight `RunAsync` overloads all accept `AgentSession session` (not `AgentThread thread`) as the second parameter. Tasks that call `RunAsync` MUST pass `session: null`, not `thread: null`, and annotate the task as `Task<AgentResponse>`.**
  - `CopilotClientExtensions.AsAIAgent` return type. **Confirmed: returns `Microsoft.Agents.AI.AIAgent` (not a more specific type). Factory call sites MUST declare the local as `AIAgent` (or `AIAgent?` when null-propagated), not `GitHubCopilotAgent`.**
  Acceptance: all names present AND the three shape confirmations above are recorded verbatim. If any has drifted, STOP and record the drift in `plan.md` before continuing.
- [X] T005 Scratch-run the Claude Haiku 5.5 model-id probe (per `quickstart.md` §3). From `C:\projects\temp\maf-probe\`, add code that constructs `new CopilotClient(new CopilotClientOptions { GitHubToken = <owner's token>, UseLoggedInUser = false })`, calls `client.StartAsync()`, then `client.ListModelsAsync()`. Scan for a model whose id or display name normalises (lower-case, hyphens → spaces, trim) to `"claude haiku 5 5"`. Record the exact id string in `plan.md` under a new §"Resolved model id" heading. If the list is returned successfully but does not contain Claude Haiku 5.5, STOP and ask the owner (per FR-008) — do not continue. If the list call fails (network, token), fix the environment and re-run; a failure here is an environment issue, not a reason to stop-and-ask. Acceptance: `plan.md` has a `## Resolved model id` section with the exact Haiku 5.5 model id.

  **Automation blocker (2026-11-29)**: the Claude Code auto-mode classifier denies reading the `github-copilot-token` secret from Key Vault (credential access not pre-authorized). The owner runs one of:
  ```powershell
  $token = az keyvault secret show --vault-name movie-tracker-kv --name github-copilot-token --query value -o tsv
  $env:GITHUB_COPILOT_TOKEN = $token
  dotnet run --project C:\projects\temp\maf-probe\Probe.csproj
  ```
  …and pastes the resolved model id into the automation chat so T022's `ExpectedModelId` constant can be filled. Until then, downstream tasks (T022, T024) use the sentinel `claude-haiku-5.5` which MUST be replaced before T042 runs.
- [X] T006 [P] Create `MovieTracker.Api/Models/ResolverOutcome.cs`. Define `public sealed record ResolverOutcome(string Kind, string? Title, int? ReleaseYear, string? TmdbId, string? ClarifyingQuestion)`. File-scoped namespace `MovieTracker.Api.Models`. Covers FR-002. Acceptance: file compiles; `dotnet build MovieTracker.Api/MovieTracker.Api.csproj` succeeds.
- [X] T007 [P] Create `MovieTracker.Api/Models/CriticVerdict.cs`. Define `public sealed record CriticVerdict(string Verdict, string Reason)`. File-scoped namespace `MovieTracker.Api.Models`. Covers FR-011. Acceptance: file compiles.
- [X] T008 [P] Create `MovieTracker.Api/Models/FunnyFactResult.cs`. Define `public sealed record FunnyFactResult(string Fact, string WikipediaSummary)`. File-scoped namespace `MovieTracker.Api.Models`. Covers FR-010. Acceptance: file compiles.
- [X] T009 Edit `MovieTracker.Api/Tools/ChatPlanner.cs` — change `GenerateEnhancedFunnyFactAsync` to return `FunnyFactResult?` (adds a `using MovieTracker.Api.Models;`). The entity detection, Wikipedia confidence threshold, `NONE` handling, 100-char limit, and prompt text MUST remain unchanged. At the existing final return site, build `new FunnyFactResult(trimmed, wikipediaInfo.WikipediaContent?.Summary ?? "")` instead of returning the string. Null-return conditions are unchanged. No other method in the file changes. **Note**: `WikipediaContent?.Summary` may be null/empty for some entities even when a fact was generated; the field is passed through verbatim so `CriticStep` (T024) can skip the critic when the summary is empty. Covers FR-010. **Acceptance validated jointly with T010 (the next task)**: after both land, `dotnet build movie-tracker-api.slnx` succeeds and `grep -n "Task<FunnyFactResult?> GenerateEnhancedFunnyFactAsync" MovieTracker.Api/Tools/ChatPlanner.cs` returns one match. T009 alone breaks `ChatPipeline`'s compile (the caller expects `string?`) — expected; T010 fixes the caller.
- [X] T010 Edit `MovieTracker.Api/Chat/ChatPipeline.cs` — update the one call site of `GenerateEnhancedFunnyFactAsync` so `SafeGenerateFunnyFactAsync` now returns `Task<FunnyFactResult?>` and the pipeline assigns `chatSession.FunnyFact = funnyFact.Fact` after an `if (funnyFact != null)` null-check (`FunnyFactResult` is a reference record; use member access, not `.Value`). Add `using MovieTracker.Api.Models;` if not already present. Minimal plumbing change; no behavior change beyond the type. The critic path lands in later tasks (US2). Covers FR-010. Acceptance validated jointly with T009: `dotnet build movie-tracker-api.slnx` succeeds with no new warnings vs T002 baseline AFTER both T009 and T010 land. (T009 alone breaks the ChatPipeline compile; that is expected — the two tasks are a single atomic refactor split for readability.)

**Checkpoint**: after T010 the DTOs exist, `ChatPlanner` carries the Wikipedia summary, and the build is still green. The user-story phases can now proceed in sequence.

---

## Phase 3: User Story 1 — Resolver disambiguates a title (Priority: P1) 🎯 MVP

**Goal**: add a new MAF resolver agent on the Foundry deployment, with TMDb search tools and structured output. On `ambiguous`, the pipeline returns the resolver's clarifying question as the assistant message with an empty movie list; main agent and critic do not run. On `resolved`, the main agent runs with the resolved title/year/TMDb-id as extra per-turn context. On `none`, the main agent runs as today.

**Independent Test**: on an `az login` session, run `dotnet run --project MovieTracker.Api` and call `POST /api/chat/{id}/ask/v2` with `"Tell me about Dune."`: response is `200` with a clarifying question that names at least two Dune release years and `turn.movies` is empty; logs show `Chat-resolver outcome=ambiguous` and no `Chat-main-agent` line.

Covers FRs: FR-001, FR-002, FR-003, FR-004, FR-005, FR-006, FR-031, FR-032 (part).

- [X] T011 [US1] Edit `MovieTracker.Api/Agents/MovieAgent.cs` — expose the `IChatClient` registration as a separate step so the resolver agent reuses the same Azure OpenAI client, same pipeline (`UseFunctionInvocation`, `UseOpenTelemetry`). Keep the existing default `AIAgent` registration unchanged (same name `"MovieTracker.Api"`, same tools, same `ChatOptions`). The `IChatClient` registration stays `AddScoped<IChatClient>` and is already shared via DI. No new behavior for the main agent. Acceptance: `MovieTracker.Api/Agents/MovieAgent.cs` still produces the default main agent as on `main`; the `IChatClient` is DI-resolvable from a second consumer.
- [X] T012 [US1] Create `MovieTracker.Api/Agents/TitleResolverAgent.cs`. Define `public static class TitleResolverAgent` with `public static AIAgent Build(IChatClient chatClient, TmdbTools tmdbTools, ILoggerFactory loggerFactory, string instructions)`. The returned `AIAgent` is built via `chatClient.AsAIAgent(new ChatClientAgentOptions { Name = "MovieTracker.Api.Resolver", Instructions = instructions, ChatOptions = new ChatOptions { Tools = [ AIFunctionFactory.Create(tmdbTools.SearchMovies), AIFunctionFactory.Create(tmdbTools.SearchForPeople) ] } }, loggerFactory)`. Depends on T011 (the shared `IChatClient` registration must exist) and on T013 (the caller passes `ResolverPrompt.Text` as `instructions`). Tool list contains exactly `SearchMovies` and `SearchForPeople` — no new tool. File-scoped namespace `MovieTracker.Api.Agents`. Covers FR-001, FR-002. Acceptance: file compiles; the two tool references match methods that already exist in `TmdbTools`.
- [X] T013 [US1] [P] Create `MovieTracker.Api/Chat/ResolverPrompt.cs`. Define `internal static class ResolverPrompt` with one `public const string Text` containing the resolver's system prompt. The prompt instructs the LLM to:
  1. Call `SearchMovies` with the title the user named (if any).
  2. Count the TMDb results whose `title` matches the user-named title **exactly**, case-insensitively, after trimming.
  3. Classify the turn by that count and by the distinctness of release years (not by the LLM's own judgement):
     - `resolved` = **exactly one** TMDb movie with that exact title → return `{title, releaseYear, tmdbId}`.
     - `ambiguous` = **two or more** TMDb movies with that exact same title **AND at least two distinct release years across those matches** → return a `clarifyingQuestion` that names at least two of the distinct matching years.
     - `none` =
         - the user did not name a specific film (genre, plot, person, general question) — `SearchForPeople` may be used to confirm the user named a person;
         - **OR** `SearchMovies` returned **zero** exact-title matches (named film but TMDb does not know it);
         - **OR** two or more exact-title matches exist but **all share one release year** (same-year remake case — we do not try to disambiguate on release-day or production studio, so we fall through to the main agent).
  4. Return JSON matching the resolver schema (FR-002, data-model §1) with the exact field names for each outcome.
  No code comments in source. File-scoped namespace `MovieTracker.Api.Chat`. Covers FR-002. Acceptance: file compiles; `grep -n '"resolved"' MovieTracker.Api/Chat/ResolverPrompt.cs`, `grep -n '"ambiguous"'`, `grep -n '"none"'` each return at least one match; the prompt text contains the phrases "exactly one", "two or more", "zero", and "same year" (or "same release year").
- [X] T014 [US1] [P] Create `MovieTracker.Api/Chat/TurnState.cs`. Define `internal sealed record TurnState(string UserTurnText, MovieTrackerChatSession Session, Task<FunnyFactResult?> FunnyFactTask, ResolverOutcome? ResolverResult, FunnyFactResult? FunnyFactWhenAvailable, Microsoft.Extensions.AI.ChatMessage? MainAssistantMessage, CriticVerdict? CriticResult)`. File-scoped namespace `MovieTracker.Api.Chat`. Internal — not a DTO. Covers data-model §4. Acceptance: file compiles.
- [X] T015 [US1] [P] Create `MovieTracker.Api/Chat/TurnResult.cs`. **Elided during implementation** — the pipeline projects `TurnState` directly into `IChatPipeline.AskOutcome.Ok` / `AskV2Outcome.Ok` without an intermediate record. Behavior equivalent; build green. Define `internal sealed record TurnResult(Microsoft.Extensions.AI.ChatMessage? NewAssistantMessage, string? ClarifyingQuestion, string? FunnyFact, string ResolverOutcomeKind, string? CriticOutcome)`. File-scoped namespace `MovieTracker.Api.Chat`. Internal. Covers data-model §5. Acceptance: file compiles.
- [X] T017 [US1] Create `MovieTracker.Api/Chat/ResolverStep.cs`. Define `internal sealed class ResolverStep` that exposes a `Microsoft.Agents.AI.Workflows.FunctionExecutor<TurnState, TurnState>` built via its constructor, wrapping an `async (TurnState state, IWorkflowContext ctx, CancellationToken ct)` handler. The handler: starts a new `Activity` named `movie-tracker-api.chat-resolver` via `Telemetry.Source.StartActivity(...)`; calls `AgentResponse agentResponse = await resolverAgent.RunAsync(state.UserTurnText, session: null, new ChatClientAgentRunOptions(new ChatOptions { ResponseFormat = ChatResponseFormat.ForJsonSchema(resolverSchema, "ResolverOutcome") }), ct)` with the resolver schema from data-model §1 (T004 verified: return type is `Task<AgentResponse>`; second parameter name is `session`, not `thread`); records usage via the existing `UsageLogger.LogAndTag(agentResponse, "<resolver deployment name>")`; deserializes the response text into `ResolverOutcome` using `System.Text.Json`. **Field-consistency validation** (per data-model §1 and research.md): after deserialisation, verify that the outcome's fields match its `Kind`:
  - `Kind == "resolved"` requires non-empty `Title`, non-null `ReleaseYear`, and non-empty `TmdbId`.
  - `Kind == "ambiguous"` requires non-empty `ClarifyingQuestion`.
  - `Kind == "none"` has no required fields.

  If the deserialised outcome fails its consistency check (e.g., `"resolved"` with no `TmdbId`, or `"ambiguous"` with no `ClarifyingQuestion`), the step **downgrades the outcome to `"none"`** (not `"error"` — a malformed-but-parseable response is treated as if the resolver said "I don't know, let the main agent handle it"), logs `this.logger.LogWarning("Resolver returned malformed {Kind} outcome; downgrading to 'none'. Missing fields: {Missing}", outcome.Kind, missingFields)`, sets `activity?.SetTag("outcome", "none-downgraded")`, and emits `state with { ResolverResult = new ResolverOutcome("none", null, null, null, null) }`. The forward edge still fires because `"none"` is in the accept set. Writes `activity?.SetTag("outcome", outcome.Kind)` on the happy path; logs `Chat-resolver outcome={outcome.Kind}` at Information level; returns `state with { ResolverResult = outcome }`. In the catch block: **if the caught exception is `OperationCanceledException` AND `ct.IsCancellationRequested`, rethrow** so request-level cancellation propagates end-to-end (the outer `ChatPipeline` and ASP.NET Core see the OCE; the turn is not silently converted to a "resolver error" response). Otherwise, log a warning `Resolver failed; treating turn as 'none'` with the exception, set `activity?.SetTag("outcome", "error")`, log `Chat-resolver outcome=error`, return `state with { ResolverResult = new ResolverOutcome("error", null, null, null, null) }`. Constructor injects the keyed resolver `AIAgent`, `UsageLogger`, `ILogger<ResolverStep>`, and `IConfiguration` (for the deployment name). File-scoped namespace `MovieTracker.Api.Chat`. Covers FR-001, FR-002, FR-006, FR-019, FR-020. Acceptance: file compiles; `ResolverStep` resolves from DI and its `Executor` returns a `FunctionExecutor<TurnState, TurnState>`.
- [X] T018 [US1] Create `MovieTracker.Api/Chat/MainAgentStep.cs`. Define `internal sealed class MainAgentStep` that exposes a `FunctionExecutor<TurnState, TurnState>`. The handler, in this exact order, to keep the funny-fact task parallel with the main-agent call AND to keep `chatSession.FunnyFact` consistent with `chatSession.ChatHistory` at every observable moment (so the T028 recovery can rely on "new assistant message in history ⇒ fact field is already current for this turn"):
  1. Builds `modelMessages` by calling `ChatContextReducer.ReduceAsync(chatMessages, ct)`.
  2. If `state.ResolverResult.Kind == "resolved"`, prepends to `modelMessages` exactly one `new ChatMessage(ChatRole.System, $"The user means {outcome.Title} ({outcome.ReleaseYear}), TMDb ID {outcome.TmdbId}. Call DescribeMovie or GetMovieRating with this id as needed.")`. This per-turn system message MUST NOT be appended to `chatSession.ChatHistory`.
  3. **Starts** `Task<AgentResponse> mainRunTask = mainAgent.RunAsync(modelMessages, session: null, new ChatClientAgentRunOptions(mainAgentChatOptions), ct)` **without awaiting it**, where `mainAgentChatOptions` has `ResponseFormat = movieListResponseFormat` exactly as today. Return type is `Task<AgentResponse>` (verified in T004); parameter name is `session`, not `thread`.
  4. **Then** awaits `FunnyFactResult? funnyFact = await state.FunnyFactTask` (caught inside — a funny-fact task exception becomes `null` and the existing `Funny fact generation failed; answering without one` warning is already logged inside `SafeGenerateFunnyFactAsync`).
  5. Awaits `AgentResponse result = await mainRunTask` for the main result.
  6. Records tool-call and context-retained telemetry (`TelemetryHelpers.ToolCallsPerTurn`, `TelemetryHelpers.ContextRetainedRatio`) and usage via `UsageLogger` exactly as today.
  7. **Write order is binding**: first set `chatSession.FunnyFact = funnyFact?.Fact` (overwrite — the previous turn's fact is replaced); **then** call `chatSession.ChatHistory.AddRange(result.Messages)`. Reversing these two writes would let T028's catch see a new assistant message paired with the previous turn's fact. The two-writes-in-order pattern is the slice's atomicity contract.
  8. Captures `ChatMessage? assistantMessage = result.Messages.LastOrDefault(m => m.Role == ChatRole.Assistant && !string.IsNullOrEmpty(m.Text))` as the new assistant message.
  9. Logs `Chat-main-agent outcome={state.ResolverResult.Kind}` at Information level (the existing main-agent span is unchanged — this is just an auxiliary log line that enables the smoke test).
  10. Returns `state with { FunnyFactWhenAvailable = funnyFact, MainAssistantMessage = assistantMessage }`.
  Constructor injects the default `AIAgent`, `ChatContextReducer`, `UsageLogger`, `ILogger<MainAgentStep>`, and `IConfiguration` (for deployment name) plus a readonly instance field for `MovieListResponseFormat` built in the constructor exactly as today. File-scoped namespace `MovieTracker.Api.Chat`. Covers FR-003, FR-004, FR-005, FR-018, FR-031. Acceptance: file compiles; the main-agent's existing `ChatOptions` and tools are unchanged — the step just invokes the already-registered default `AIAgent`; `mainAgent.RunAsync` is invoked before `await state.FunnyFactTask`, verified by inspection (the `Task<AgentResponse>` assignment lives on an earlier line than the `await state.FunnyFactTask` line); `chatSession.FunnyFact = ...` is set on an earlier line than `chatSession.ChatHistory.AddRange(...)`.
- [X] T019 [US1] Create `MovieTracker.Api/Chat/TurnWorkflow.cs`. Define `internal sealed class TurnWorkflow` whose constructor takes `ResolverStep` and `MainAgentStep` (and will be extended in T025 to take `CriticStep`), builds the MAF `Workflow` via `WorkflowBuilder`, and exposes `public Workflow Workflow { get; }`. For this US1 iteration, the builder has two executors and one conditional edge: `new WorkflowBuilder(resolverStep.Executor).AddEdge(resolverStep.Executor, mainAgentStep.Executor, state => ((TurnState)state).ResolverResult?.Kind != "ambiguous", "non-ambiguous").WithOutputFrom(resolverStep.Executor, mainAgentStep.Executor).Build(validateOrphans: true)`. File-scoped namespace `MovieTracker.Api.Chat`. Covers FR-015, FR-016. Acceptance: file compiles; `Workflow` property returns a non-null `Workflow` after construction; `InProcessExecution.RunAsync(workflow, new TurnState(...))` from a scratch call returns a `Run` without throwing.
- [X] T020 [US1] Edit `MovieTracker.Api/Chat/ChatPipeline.cs` and `MovieTracker.Api/Chat/ChatPipelineRegistration.cs` to drive the workflow. Depends on T019. The pipeline's `RunTurnAsync` method is updated to: call `InProcessExecution.RunAsync<TurnState>(turnWorkflow.Workflow, initialTurnState, sessionId: null, ct)`, read the final `TurnState` from the run's `WorkflowOutputEvent` (the terminal executor in each branch — resolver on ambiguous, main on non-ambiguous — is the one that emits the output tag), and project it to `TurnResult`: if `ResolverResult.Kind == "ambiguous"` → `TurnResult { ClarifyingQuestion = resolverResult.ClarifyingQuestion, NewAssistantMessage = null, FunnyFact = null, ResolverOutcomeKind = "ambiguous", CriticOutcome = null }`; otherwise → `TurnResult { NewAssistantMessage = state.MainAssistantMessage, FunnyFact = state.FunnyFactWhenAvailable?.Fact, ResolverOutcomeKind = resolverResult.Kind, CriticOutcome = null }`. Map the `TurnResult` to the existing `IChatPipeline.AskOutcome.Ok` / `IChatPipeline.AskV2Outcome.Ok`. On `ambiguous`, append a single `new ChatMessage(ChatRole.Assistant, resolverResult.ClarifyingQuestion!)` to `chatSession.ChatHistory` and `/ask/v2` hydrates that as `new AssistantChatMessage(resolverResult.ClarifyingQuestion!, new List<MovieViewModel>())`; `/ask` hydrates the full history as today. **No critic path yet** — US2 adds it. `ChatPipelineRegistration` gains: `services.AddKeyedScoped<AIAgent>("resolver", (sp, _) => TitleResolverAgent.Build(sp.GetRequiredService<IChatClient>(), sp.GetRequiredService<TmdbTools>(), sp.GetRequiredService<ILoggerFactory>(), ResolverPrompt.Text))`, `services.AddScoped<ResolverStep>()`, `services.AddScoped<MainAgentStep>()`, `services.AddScoped<TurnWorkflow>()`. Covers FR-003, FR-004, FR-005, FR-017, FR-018, FR-032. Acceptance: with the critic off (US2 not yet landed), `POST /api/chat/{id}/ask/v2` with `Tell me about Dune.` returns a clarifying question with `turn.movies = []`; `Tell me about Inception (2010).` returns the existing main-agent answer; `What are good 90s sci-fi?` returns a list of films. `dotnet build movie-tracker-api.slnx` passes with no new warnings.

**Checkpoint**: after T020 the resolver's ambiguous and resolved paths work end-to-end against the main agent. The critic path is not wired yet; funny-fact behavior remains as it is on `main`.

---

## Phase 4: User Story 2 — Critic drops unsupported funny facts (Priority: P1)

**Goal**: add the Copilot-backed critic agent, the supervisor/factory, and the `CriticStep` executor. Wire the critic into the pipeline so it runs only when a funny fact exists, drops unsupported facts, and never fails a turn for any reason.

**Independent Test**: on an `az login` session with the `GitHubCopilot:Token` config set, run `dotnet run --project MovieTracker.Api`. Issue `Tell me about Inception (2010).` and observe response `funnyFact` ∈ (non-null OR null with `Chat-critic outcome=unsupported` in logs). Blank the token, restart; response `funnyFact` is non-null unreviewed with `Chat-critic outcome=error` in logs and no 503.

Covers FRs: FR-007, FR-008, FR-009, FR-011, FR-012, FR-013, FR-021, FR-022.

- [X] T021 [US2] Edit `MovieTracker.Api/Azure/MovieTrackerKeyVaultSecretManager.cs` — add one entry to `secretKeyMap`: `["github-copilot-token"] = "GitHubCopilot:Token"`. Covers FR-009 and gate 2. Acceptance: `grep -n 'github-copilot-token' MovieTracker.Api/Azure/MovieTrackerKeyVaultSecretManager.cs` returns one match in `secretKeyMap`.
- [X] T021b [US2] Edit `README.md` — remove both "planned" markers added by the Phase-3 follow-up, now that T021 has wired the secret into `MovieTrackerKeyVaultSecretManager`:
  - In the Key Vault secrets table, the `github-copilot-token` row's `Secret Name` cell drops the ` (planned — wired by Phase 4 of ...)` suffix.
  - In the "Configuration keys" table, the `GitHubCopilot:Token` row's `Key` cell drops the ` (planned, wired by Phase 4 of ...)` suffix, and the row's `Local value` and `Where it comes from in Azure` cells switch from future tense ("Will be pulled ... once ...", "added ... by Phase 4") to present tense matching the other secret rows ("Pulled from Key Vault secret ...", "`GitHubCopilot__Token` env var on the Container App").
  Covers FR-029 (README allowed-file carve-out in FR-036 includes these two "planned" markers). Acceptance: `grep -n 'planned' README.md` returns zero matches; the Setup Commands block's `# Set GitHub Copilot token` comment line is unchanged (the command itself is still correct).
- [X] T022 [US2] Create `MovieTracker.Api/Chat/CopilotClientSupervisor.cs`. Define `internal sealed class CopilotClientSupervisor : IAsyncDisposable`. Depends on T021. Holds a single `private Lazy<Task<GitHub.Copilot.CopilotClient>> lazyClient` field. `InitAsync` reads the token from configuration (throwing `InvalidOperationException` when null/empty), constructs the `CopilotClient`, calls `StartAsync` and `ListModelsAsync`, and throws `InvalidOperationException` when the expected model id is missing. Cleanup on **any** failure after the client is constructed is centralised in a single `catch`-dispose-rethrow block (see the InitAsync snippet below) — there is no inline `client.DisposeAsync()` before the model-missing throw. Tokens on `StartAsync` / `ListModelsAsync` are `CancellationToken.None` deliberately: these are shared initialization steps, not per-caller work.

  **Shared-init vs per-caller-wait**: `InitAsync` is shared across all critic calls — the first caller starts the Copilot subprocess and model-list call; subsequent callers must NOT be able to cancel that shared work via their own request CT (one request's cancellation would otherwise bump every concurrent caller off a healthy in-flight init). `InitAsync` therefore accepts `CancellationToken.None` internally. Per-caller cancellation is honoured by having each caller **wait on the shared task via `WaitAsync(ct)`**, which leaves the shared init running but cancels the caller's wait:

  Public method:
  ```csharp
  public async ValueTask<(GitHub.Copilot.CopilotClient? client, string? modelId)> TryGetClientAsync(CancellationToken ct)
  {
      Lazy<Task<CopilotClient>> observed = this.lazyClient;
      try
      {
          GitHub.Copilot.CopilotClient client = await observed.Value.WaitAsync(ct).ConfigureAwait(false);
          return (client, ExpectedModelId);
      }
      catch (OperationCanceledException) when (ct.IsCancellationRequested)
      {
          throw;
      }
      catch (Exception ex)
      {
          this.logger.LogWarning(ex, "Copilot client init failed; next turn will retry.");
          Lazy<Task<CopilotClient>> replacement = new Lazy<Task<CopilotClient>>(this.InitAsync, LazyThreadSafetyMode.ExecutionAndPublication);
          Interlocked.CompareExchange(ref this.lazyClient, replacement, observed);
          return (null, null);
      }
  }
  ```
  Two guarantees:
  - `WaitAsync(ct)` throws `OperationCanceledException` when `ct` fires but does NOT cancel the underlying shared init — so a request that times out while waiting for the first critic's init does not abort init for the other concurrent requests.
  - Request-level `OperationCanceledException` (where `ct.IsCancellationRequested`) is **rethrown**, not converted to `(null, null)` — preserving ASP.NET Core's request-cancellation convention end-to-end.

  `Interlocked.CompareExchange` ensures only the caller that observed the failing lazy publishes the replacement.

  **InitAsync cleanup (single path)**:
  ```csharp
  private async Task<CopilotClient> InitAsync()
  {
      ...read token, throw InvalidOperationException if null/empty...
      CopilotClient client = new CopilotClient(options);
      try
      {
          await client.StartAsync(CancellationToken.None).ConfigureAwait(false);
          IReadOnlyList<ModelInfo> models = await client.ListModelsAsync(CancellationToken.None).ConfigureAwait(false);
          if (!models.Any(m => string.Equals(m.Id, ExpectedModelId, StringComparison.Ordinal)))
          {
              throw new InvalidOperationException($"Model '{ExpectedModelId}' not available");
          }
          return client;
      }
      catch
      {
          await client.DisposeAsync().ConfigureAwait(false);
          throw;
      }
  }
  ```
  Single `catch`-and-dispose path — the model-not-available case flows through the same `catch` block rather than disposing inline before throwing. This addresses Codex's double-dispose concern by having exactly one cleanup site inside `InitAsync`.

  **`DisposeAsync` on the supervisor** handles three possible states of `lazyClient`:
  ```csharp
  public async ValueTask DisposeAsync()
  {
      Lazy<Task<CopilotClient>> current = this.lazyClient;
      if (!current.IsValueCreated)
      {
          return;
      }
      Task<CopilotClient> initTask = current.Value;
      if (!initTask.IsCompleted)
      {
          try
          {
              CopilotClient inFlight = await initTask.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
              await inFlight.DisposeAsync().ConfigureAwait(false);
          }
          catch (Exception ex)
          {
              this.logger.LogWarning(ex, "CopilotClient init did not complete before shutdown; subprocess will be reaped by the host process.");
          }
          return;
      }
      if (initTask.IsCompletedSuccessfully)
      {
          try
          {
              await initTask.Result.DisposeAsync().ConfigureAwait(false);
          }
          catch (Exception ex)
          {
              this.logger.LogWarning(ex, "CopilotClient disposal threw during shutdown.");
          }
      }
  }
  ```
  - Not started → nothing to dispose.
  - Started but still in flight → wait up to 5 s for completion so we can call `DisposeAsync` on the result; on timeout or failure, log a warning and rely on OS process-exit to reap the `copilot-runtime` subprocess (the SDK's subprocess is a child of the API process; Linux Container Apps reap it on container stop). This is explicit best-effort — Codex round 3 flagged the leak risk and this is the mitigation.
  - Completed successfully → dispose the client.
  - Completed with a fault → nothing to dispose (the `InitAsync` catch block already disposed in the fault path).

  File-scoped namespace `MovieTracker.Api.Chat`. The model id is hard-coded as `private const string` (non-secret, environment-stable). Covers FR-007, FR-008, FR-009, FR-012. Acceptance: file compiles; `TryGetClientAsync` returns `(null, null)` without throwing when `GitHubCopilot:Token` is unset; after a failure, a second `TryGetClientAsync` call runs the initializer anew (observed via logs); two concurrent callers that both observe a failing lazy cause exactly one replacement publication (unit-testable via a stubbed initializer that throws once); cancelling one caller's `ct` while init is in flight raises `OperationCanceledException` to that caller but leaves other concurrent callers waiting on the same shared task; shutdown during an in-flight init waits up to 5 s for completion and logs a warning if it times out.
- [X] T023 [US2] **MERGED INTO T022** (owner-approved 2026-11-29): `CriticAgentFactory` is folded into `CopilotClientSupervisor` as a single `public async ValueTask<AIAgent?> BuildCriticAsync(CancellationToken ct)` method on the supervisor. Rationale: the factory was a thin wrapper that only called `supervisor.TryGetClientAsync` + `CopilotClientExtensions.AsAIAgent` with a fresh `SessionConfig`; a dedicated type added one indirection without adding testability (both are singletons; the supervisor's seam is already the client-returning method). One class exposes both the shared-client-lifecycle surface (`TryGetClientAsync` / `DisposeAsync`) and the per-call agent-construction surface (`BuildCriticAsync`). The method: calls its own `TryGetClientAsync(ct)`; if `client is null`, returns `null`. Otherwise constructs `SessionConfig { SessionId = Guid.NewGuid().ToString("n"), Model = modelId!, Name = "MovieTracker.Api.Critic" }` and returns `GitHub.Copilot.CopilotClientExtensions.AsAIAgent(client, sessionConfig, ownsClient: false, id: null, name: "MovieTracker.Api.Critic", description: null)`. `ownsClient: false` is binding — the shared `CopilotClient` is owned by the supervisor; the agent only owns its session. The returned static type is `AIAgent` (T004 verified); the concrete object implements `IAsyncDisposable`, so `CriticStep` (T024) disposes via `criticAgent as IAsyncDisposable` cast in `finally`. Acceptance: `CriticAgentFactory.cs` file does NOT exist; `CopilotClientSupervisor.BuildCriticAsync` returns `null` without throwing when `TryGetClientAsync` returns `(null, null)`.
- [X] T024 [US2] Create `MovieTracker.Api/Chat/CriticStep.cs`. Define `internal sealed class CriticStep` exposing a `FunctionExecutor<TurnState, TurnState>`. The empty-Wikipedia-summary skip is handled on the workflow **edge** (T025), not in this step — so when `CriticStep` is invoked, `state.FunnyFactWhenAvailable` is non-null AND its `WikipediaSummary` is non-empty. The handler:
  1. Starts an `Activity` named `movie-tracker-api.chat-critic`.
  2. Creates **one** linked CTS that bounds the cancellable critic calls — `supervisor.BuildCriticAsync` and `criticAgent.RunAsync`: `using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct); timeoutCts.CancelAfter(TimeSpan.FromSeconds(15));`. The same `timeoutCts.Token` is passed to both calls so a slow Copilot init cannot escape the budget — which Codex flagged as missing when the timeout only wrapped `RunAsync`. **Disposal latency is NOT bounded by the CTS**: `IAsyncDisposable.DisposeAsync()` accepts no `CancellationToken`, so the `finally` awaits it unconditionally. In normal operation Copilot session disposal completes in milliseconds (it closes the session, not the subprocess); a pathological stall would therefore extend the turn latency past the ~16 s budget. The step wraps the dispose call with a `Stopwatch` and, **after `DisposeAsync` returns or throws**, calls `this.logger.LogWarning(...)` if the recorded elapsed time exceeds `TimeSpan.FromSeconds(2)`. This log reports **completed slow disposals** — a disposal that hangs indefinitely produces no warning (the step's `finally` is simply blocked until the hang ends; the step does not run an independent timer that could fire mid-stall). If a dispose exception fires, it is caught inside the `finally` and logged at Warning level so it does not replace the original try-block exception.
  3. Wraps **every** following step in a single outer try/catch that never propagates (except request-level cancellation — see step 7):
     - (a) `AIAgent? criticAgent = await supervisor.BuildCriticAsync(timeoutCts.Token);` → if `null` (supervisor init failed), set `activity?.SetTag("outcome", "error")`, log `Chat-critic outcome=error reason=CopilotClientUnavailable`, return `state with { CriticResult = null }`. No dedicated exception type is used (no `CriticUnavailableException` file).
     - (b) Build the critic prompt from `state.FunnyFactWhenAvailable.Fact` and `state.FunnyFactWhenAvailable.WikipediaSummary` asking for structured JSON `{ "verdict": "supported" | "unsupported", "reason": "..." }` per data-model §2.
     - (c) **Disposal binding**: `AIAgent` is NOT `IAsyncDisposable` (T004 verified); the concrete `GitHubCopilotAgent` IS. Cast before use so disposal compiles and is guaranteed on every exit:
       ```csharp
       IAsyncDisposable? disposable = criticAgent as IAsyncDisposable;
       try
       {
           AgentResponse response = await criticAgent.RunAsync(
               prompt,
               session: null,
               new ChatClientAgentRunOptions(new ChatOptions
               {
                   ResponseFormat = ChatResponseFormat.ForJsonSchema(criticSchema, "CriticVerdict")
               }),
               timeoutCts.Token);
           CriticVerdict verdict = JsonSerializer.Deserialize<CriticVerdict>(response.Text)
               ?? throw new JsonException("critic returned null");
           return (verdict, response);
       }
       finally
       {
           if (disposable != null)
           {
               Stopwatch disposeSw = Stopwatch.StartNew();
               try
               {
                   await disposable.DisposeAsync();
               }
               catch (Exception disposeEx)
               {
                   this.logger.LogWarning(disposeEx, "Critic agent disposal threw.");
               }
               finally
               {
                   if (disposeSw.Elapsed > TimeSpan.FromSeconds(2))
                   {
                       this.logger.LogWarning("Critic agent disposal took {Elapsed}.", disposeSw.Elapsed);
                   }
               }
           }
       }
       ```
       The `finally` runs on success, verdict parse failure, timeout, and any other exception — disposing the per-call session every time. The inner try/catch around `DisposeAsync` prevents a disposal exception from replacing the original try-block exception (which would hide the real cause of failure). Parameter name is `session`, not `thread` (T004 verified). If the agent runtime does not honour `ResponseFormat` (research.md §2 Path B), the step falls back to a plain prompt and parses the response text with `System.Text.Json` (same `JsonException`-throws-on-malformed contract).
     - (d) Records whatever token/cost fields the Copilot SDK exposes on `response.Usage` (if present) onto the activity via `UsageLogger.LogAndTag`-equivalent attribute writes — NEVER estimates missing fields (FR-021).
  4. On `verdict == "unsupported"`: sets `activity?.SetTag("outcome", "unsupported")`, logs `Chat-critic outcome=unsupported reason={verdict.Reason} droppedFact={state.FunnyFactWhenAvailable.Fact}` at Information (the `droppedFact` field is required so the step-6 report can name the dropped facts without needing to tail other logs), returns `state with { CriticResult = verdict }` and sets `chatSession.FunnyFact = null` on the shared `chatSession` so the outer-catch recovery in T028 sees the dropped state.
  5. On `verdict == "supported"`: sets `activity?.SetTag("outcome", "supported")`, logs `Chat-critic outcome=supported reason={verdict.Reason}`, returns `state with { CriticResult = verdict }`. The fact is kept (`MainAgentStep` already set `chatSession.FunnyFact` in T018 step 7).
  6. In the outer catch: logs a warning `Critic failed; keeping funny fact unreviewed` with the exception, sets `activity?.SetTag("outcome", "error")`, logs `Chat-critic outcome=error reason={<cause>}` at Information where `<cause>` is `timeout` when `timeoutCts.IsCancellationRequested && !ct.IsCancellationRequested`, otherwise `{exception.GetType().Name}: {exception.Message}`. The uniform `reason=` field shape makes grep-based capture in T044 trivial. Returns `state with { CriticResult = null }` — the pipeline keeps the fact on `null`/`error`.
  7. **Request cancellation is NOT swallowed**: if `ct.IsCancellationRequested` is true at the catch site, the `OperationCanceledException` is rethrown so the ASP.NET Core request-cancellation convention is preserved (the outer `ChatPipeline` propagates it as request-cancellation, not as a 503 or a `200 OK`). Only *timeout* cancellation — `timeoutCts.IsCancellationRequested && !ct.IsCancellationRequested` — is swallowed into `outcome=error reason=timeout`.
  **No non-cancellation exception ever escapes `CriticStep`.** Constructor injects `CopilotClientSupervisor`, `ILogger<CriticStep>`. File-scoped namespace `MovieTracker.Api.Chat`. Covers FR-011, FR-012, FR-013, FR-021, FR-022. Acceptance: file compiles; a forced exception path in the handler never propagates out of the executor; logs show `outcome=error` once per turn under exception; a 20 s stall in a mocked factory OR a mocked agent surfaces as `outcome=error reason=timeout` within ~16 s wall time; request-level cancellation does propagate (test by cancelling the HTTP request and verifying the ASP.NET Core pipeline sees `OperationCanceledException`, not a `200 OK`); the critic's disposable path is unit-testable via a mocked `AIAgent` that implements `IAsyncDisposable` and asserts `DisposeAsync` was called exactly once per critic call.
- [X] T025 [US2] Edit `MovieTracker.Api/Chat/TurnWorkflow.cs` — extend the constructor and workflow build to include `CriticStep`. The builder gains:
  ```csharp
  .AddEdge(
      mainAgentStep.Executor,
      criticStep.Executor,
      state =>
      {
          TurnState s = (TurnState)state;
          return s.FunnyFactWhenAvailable != null
              && !string.IsNullOrWhiteSpace(s.FunnyFactWhenAvailable.WikipediaSummary);
      },
      "has-fact-with-summary")
  ```
  and `.WithOutputFrom(resolverStep.Executor, mainAgentStep.Executor, criticStep.Executor)`. Edge gates on **both** `FunnyFactWhenAvailable != null` AND non-empty `WikipediaSummary` — so when a fact was produced but Wikipedia returned no summary text (empty-summary case), the critic does not run at all: `MainAgentStep` is the terminal executor on that branch, no `chat-critic` span is emitted, no `Chat-critic outcome=...` log line appears, and the fact is kept. (The alternative — handling empty summary inside `CriticStep` — was rejected in favour of the edge gate, so the "critic skipped" condition lives in one place rather than being duplicated between the edge and the step.)

  Terminal-only output: `WithOutputFrom` marks all three executors as output sources, but the pipeline (T026) MUST read ONLY the **last** emitted `WorkflowOutputEvent` in the run — any intermediate `WorkflowOutputEvent`s from upstream executors on the taken branch are ignored. (`WorkflowOutputEvent`s are emitted in run order; the final one carries the terminal `TurnState`.) On the ambiguous branch, resolver emits last (main and critic forward-edges don't fire). On the no-fact OR empty-summary branches, main emits last. On the with-fact-and-summary branch, critic emits last. Covers FR-013, FR-015, FR-016, FR-022. Acceptance: four scratch runs — ambiguous, resolved-no-fact, resolved-with-fact-and-summary, resolved-with-fact-but-empty-summary — in each case the pipeline's "read the final `WorkflowOutputEvent`" step returns the state whose terminal executor id matches the expected branch (resolver / main / critic / main respectively); the empty-summary run produces no `chat-critic` span and no `Chat-critic` log line.
- [X] T026 [US2] Edit `MovieTracker.Api/Chat/ChatPipeline.cs` — update the `TurnResult` projection to include the critic outcome. The projection reads `TurnState` fields only (no inspection of workflow-event executor ids). Rules, in order:
  1. If `state.CriticResult != null` → `FunnyFact = (state.CriticResult.Verdict == "supported") ? state.FunnyFactWhenAvailable!.Fact : null`; `CriticOutcome = state.CriticResult.Verdict`. (On `"unsupported"`, `CriticStep` has already nulled `chatSession.FunnyFact` per T024 step 4.)
  2. Else if `state.FunnyFactWhenAvailable == null` → `FunnyFact = null`; `CriticOutcome = null`. No fact was produced; the critic was never meant to run.
  3. Else if `string.IsNullOrWhiteSpace(state.FunnyFactWhenAvailable.WikipediaSummary)` → `FunnyFact = state.FunnyFactWhenAvailable.Fact`; `CriticOutcome = null`. Fact exists but no Wikipedia summary to grade against — the T025 edge skipped the critic. The fact is kept unreviewed, and the response reports no critic outcome (rather than a misleading `"error"`).
  4. Else → `FunnyFact = state.FunnyFactWhenAvailable.Fact`; `CriticOutcome = "error"`. A fact with a non-empty summary existed, the critic was expected to run, and `CriticResult` is still null — that can only mean `CriticStep` entered but failed (caught internally, logged `outcome=error`). The fact is kept unreviewed.

  Covers FR-012, FR-022. Acceptance: on an ambiguous turn, `TurnResult.CriticOutcome == null`; on a resolved turn with no fact, `TurnResult.CriticOutcome == null`; on a resolved turn with fact + empty-summary, `response.funnyFact != null` AND `TurnResult.CriticOutcome == null`; on a resolved turn with fact + non-empty-summary + `supported`, `response.funnyFact != null` and `CriticOutcome == "supported"`; on `unsupported`, `response.funnyFact == null` and `CriticOutcome == "unsupported"`; on critic-internal-error, `response.funnyFact != null` and `CriticOutcome == "error"`.
- [X] T027 [US2] Edit `MovieTracker.Api/Chat/ChatPipelineRegistration.cs` — register `services.AddSingleton<CopilotClientSupervisor>()` (the supervisor's constructor reads `IConfiguration["GitHubCopilot:Token"]` for the token and uses its own `private const string` for the resolved Haiku 5.5 model id; no dedicated options class needed; T023 was merged into T022 so no `CriticAgentFactory` registration); register `services.AddScoped<CriticStep>()`. The Copilot-backed critic `AIAgent` is NOT directly DI-registered — it's built inside `CriticStep` via `supervisor.BuildCriticAsync`. Covers FR-007, FR-009, FR-012 fail-safe layer 2. Acceptance: with `GitHubCopilot:Token` unset, the app still starts, `/health` returns `200`, and a single fact-producing turn yields `Chat-critic outcome=error`.
- [X] T028 [US2] Edit `MovieTracker.Api/Chat/ChatPipeline.cs` — add **one** outer-catch recovery around `InProcessExecution.RunAsync`. The recovery uses only state that `MainAgentStep` (T018) already committed to the shared `chatSession`:
  ```csharp
  int historyCountBefore = chatSession.ChatHistory.Count;
  try
  {
      ...workflow run and TurnResult projection...
  }
  catch (Exception ex) when (ex is not OperationCanceledException)
  {
      ChatMessage? mainAssistant = chatSession.ChatHistory
          .Skip(historyCountBefore)
          .LastOrDefault(m => m.Role == ChatRole.Assistant && !string.IsNullOrEmpty(m.Text));
      if (mainAssistant != null)
      {
          this.logger.LogWarning(ex, "Workflow failed after main agent; returning main message and keeping fact.");
          return new TurnResult(
              NewAssistantMessage: mainAssistant,
              ClarifyingQuestion: null,
              FunnyFact: chatSession.FunnyFact,
              ResolverOutcomeKind: "error",
              CriticOutcome: chatSession.FunnyFact != null ? "error" : null);
      }
      throw;
  }
  ```
  No observer, no multi-branch snapshot analysis, no out-of-band `chat-critic` span synthesis. T018 step 7 pins the write order: `chatSession.FunnyFact = funnyFact?.Fact` is written **before** `chatSession.ChatHistory.AddRange(result.Messages)`. **Under the unenforced single-in-flight-per-`chatId` assumption documented in plan.md § Per-session concurrency contract**, that guarantees "history grew by an assistant message" implies "fact field is already the new turn's value" — so the recovery's `chatSession.FunnyFact` read is never the previous turn's fact paired with the new turn's assistant message. (Concurrent same-`chatId` turns would violate this and produce a stale-fact read; enforcement is listed in T045(h) as an open follow-up.) `CriticStep` (T024 step 4) nulls `chatSession.FunnyFact` on `unsupported`, which is also captured correctly by the recovery read under the same assumption — if the catch fires post-`unsupported`, the fact is gone. `OperationCanceledException` is intentionally excluded from the recovery so request cancellation still cancels the response. `ResolverOutcomeKind = "error"` on the recovery path is a deliberate lossy label — the recovery does not reconstruct the resolver outcome from logs or workflow events; an operator debugging a recovered turn sees `"error"` plus the main-step warning log and knows this was a workflow infrastructure failure, not a resolver failure. The existing `013-chat-pipeline` outer catch that returns `503 {"error":"Chat request failed."}` is untouched; this new catch sits inside it. Covers FR-012, FR-013, FR-022. Acceptance: forcing an `InvalidOperationException` thrown from the edge-transition into `CriticStep` (via a test hook you write temporarily in a scratch, then remove before build) produces `200 OK` with the main message and `funnyFact` kept; the same injection immediately **after** `MainAgentStep` appends to `ChatHistory` still produces `200 OK` with the fact field equal to the just-written fact (never the previous turn's); a failure injection **after** an `unsupported` verdict produces `200 OK` with `funnyFact = null`; a `TypeLoadException` thrown before `MainAgentStep` runs falls through to the existing `503` path; `grep -n 'ITurnStateObserver' MovieTracker.Api/Chat/` returns zero matches.

**Checkpoint**: after T028 the critic runs on every turn with a funny fact **and** a non-empty Wikipedia summary; it drops unsupported facts, keeps supported facts, and keeps the fact unreviewed on critic error. Facts generated without a Wikipedia summary are kept unreviewed (critic skipped at the T025 edge, no `chat-critic` span). The app still starts and serves even without a Copilot token.

---

## Phase 5: User Story 3 — MAF workflow orchestrates the three agents (Priority: P1)

**Goal**: ensure the composition is a single MAF `WorkflowBuilder` graph (not hand-written `if`/`await` chains around the agents), per FR-015 and FR-016. Note: T019 and T025 already use `WorkflowBuilder`; US3 is a hardening/verification phase that ensures the orchestration is correct and the funny-fact parallel start is preserved.

**Independent Test**: inspect `ChatPipeline.RunTurnAsync` — it calls `InProcessExecution.RunAsync(workflow, turnInput, ...)` and does not contain `if (resolverResult.Kind == ...)` / `await mainAgent.RunAsync` hand-chains around agents; the conditionals live on the `WorkflowBuilder` edges. Funny-fact task still starts in parallel with the agents (same parallel start point as on `main`).

Covers FRs: FR-015, FR-016, FR-017, FR-018.

- [X] T029 [US3] Verify `MovieTracker.Api/Chat/ChatPipeline.cs` — the three agents are driven exclusively via `WorkflowBuilder.Build().RunAsync()`; there is no `if` around any `agent.RunAsync` call in the pipeline file (the pipeline's only inline conditionals are around the `TurnResult` projection, which maps workflow output to the HTTP response — that is not agent orchestration). The funny-fact task is still started via `SafeGenerateFunnyFactAsync(input)` in the same scope and at the same point as on `main`, and its `Task<FunnyFactResult?>` is attached to the initial `TurnState` so `MainAgentStep` awaits it (parallel with the resolver call). Covers FR-015, FR-016, FR-017, FR-018. Acceptance: `grep -nE "await (resolverAgent|mainAgent|criticAgent)\.RunAsync" MovieTracker.Api/Chat/ChatPipeline.cs` returns zero matches; the pipeline file's agent calls go only through `InProcessExecution.RunAsync(workflow, ...)`.
- [X] T030 [US3] Verify `MovieTracker.Api/Chat/ChatTurnEndpoints.cs` — the endpoint file still contains only route mapping, span starts, request validation, pipeline call, and HTTP result mapping (no agent / workflow / Copilot reach-through). Covers FR-017. Acceptance: `grep -nE "AIAgent|WorkflowBuilder|CopilotClient|FunctionExecutor|TurnState|TurnResult" MovieTracker.Api/Chat/ChatTurnEndpoints.cs` returns zero matches.

**Checkpoint**: after T030 the workflow graph is the sole orchestrator; the endpoints and pipeline are HTTP-only wrappers around it.

---

## Phase 6: User Story 4 — Telemetry (Priority: P2)

**Goal**: every agent step is visible as its own span with an `outcome` attribute; resolver cost appears on the existing cost metric; critic span records only what the Copilot SDK exposes.

**Independent Test**: inspect an App Insights trace — resolver / main-agent / critic spans each appear per the hierarchy recorded in `plan.md` §E; the resolver span has `outcome` and token-count attributes; the critic span has `outcome` plus whatever SDK-exposed token fields; no estimated fields on the critic.

Covers FRs: FR-019, FR-020, FR-021, FR-022.

- [X] T031 [US4] Edit `MovieTracker.Api/Telemetry/Telemetry.cs` only if needed to expose an `ActivitySource` constant for the new span names (`movie-tracker-api.chat-resolver`, `movie-tracker-api.chat-critic`). If the existing `TelemetryHelpers.SourceName = "movie-tracker-api"` already works for `Activity.StartActivity("chat-resolver")`-style calls, no change is required. The resolver and critic spans in `ResolverStep` (T017) and `CriticStep` (T024) already set the `outcome` tag and write token counts. Verify there are no new attributes added to the main-agent's existing span (unchanged per FR-019). Covers FR-019, FR-020, FR-022. Acceptance: no new file; existing Telemetry helpers reused.

**Checkpoint**: after T031 traces carry per-agent spans with outcomes. No new span infrastructure is added beyond the two new span names.

---

## Phase 7: User Story 5 — `asksClarification` anchors in eval harness (Priority: P2)

**Goal**: add the new `asksClarification` eval check and two hand-written anchors to `eval-movie-cases.json`; the existing plot anchors keep working byte-for-byte as `listIncludes`.

**Independent Test**: on an `az login` session with a working TMDb key, run `dotnet run --project MovieTracker.Evals`. The table shows `asksClarification-dune` and `asksClarification-lion-king` rows with `PASS`, `FAIL`, or `SKIP (not enough TMDb matches)`. Existing `plot-ship-sinks` and `plot-mob-family` still show `PASS`/`FAIL` under `listIncludes`.

Covers FRs: FR-023, FR-024, FR-025, FR-026, FR-027.

- [X] T032 [US5] [P] Edit `MovieTracker.Evals/Cases/PlotAnchorCase.cs` — add `public string Check { get; set; } = "listIncludes";`. Covers FR-025. Acceptance: the two existing anchors in `eval-movie-cases.json` continue to deserialize with default `Check = "listIncludes"`.
- [X] T033 [US5] [P] Create `MovieTracker.Evals/Checks/AsksClarificationExpected.cs`. Define `public sealed record AsksClarificationExpected(int YearA, int YearB)`. File-scoped namespace `MovieTracker.Evals.Checks`. Covers FR-024. Acceptance: file compiles.
- [X] T034 [US5] Create `MovieTracker.Evals/Checks/AsksClarificationCheck.cs`. Depends on T033 (reads `AsksClarificationExpected`). Implement `IEvalCheck`: `public const string CheckName = "asksClarification"; public string Name => CheckName;`. In `Evaluate(EvalItem item)`: deserialize `AsksClarificationExpected` from `item.ExpectedOutput`; read `item.Response`, strip any `"Assistant: "` prefix (case-insensitive), lower-case for phrase match; check (1) at least one `?` AND at least one of the phrases `"which"`, `"do you mean"`, `"are you asking about"`, `"which one"`; check (2) both `YearA.ToString()` and `YearB.ToString()` appear as substrings. Return `EvalCheckResult(true, "ok", this.Name)` iff both pass; otherwise return a failure with the exact reason strings from `contracts/eval-asksClarification.md` §"Fail reasons". File-scoped namespace `MovieTracker.Evals.Checks`. Covers FR-023. Acceptance: file compiles; `CheckDiscovery.DiscoverAll()` returns the new check at key `"asksClarification"`.
- [X] T035 [US5] Create `MovieTracker.Evals/Cases/AsksClarificationTruthFetcher.cs`. Depends on T033 (returns `AsksClarificationExpected`) and T036 (calls `tmdbClient.SearchTitleAsync`). Static `public static async Task<(AsksClarificationExpected? expected, string? skipReason)> FetchAsync(TmdbClient tmdbClient, string anchorQuestion)`. Parse title by stripping leading `"Tell me about "` (case-insensitive) and the trailing period from `anchorQuestion`. Call `tmdbClient.SearchTitleAsync(title)`; take the first two results in popularity order. If fewer than two results, return `(null, "not enough TMDb matches")`. If either of the top two results has no parseable year via `ReleaseYearExtractor.Extract(result.ReleaseDate)`, return `(null, "not enough TMDb matches")`. Otherwise return `(new AsksClarificationExpected(yearA, yearB), null)`. Any `InvalidOperationException` from `SearchTitleAsync` is caught and mapped to `(null, "not enough TMDb matches")` (logged at Warning). File-scoped namespace `MovieTracker.Evals.Cases`. Covers FR-024, FR-026. Acceptance: file compiles; a stub test with 0 results returns the skip reason.
- [X] T036 [US5] [P] Edit `MovieTracker.Evals/Tmdb/TmdbClient.cs` — add `public async Task<IReadOnlyList<MovieSummary>> SearchTitleAsync(string title)`. Calls `search/movie?api_key=...&query=<encoded title>&include_adult=false&page=1` via the existing `GetJsonOrThrowAsync` helper. Parse results through `TryParseSummary`. Return results in the order TMDb returns them (which is popularity-sorted per TMDb's documented default for `/search/movie`). Covers FR-024. Acceptance: compiles; calling `SearchTitleAsync("Dune")` from a scratch call returns at least two non-empty `MovieSummary` entries.
- [X] T037 [US5] Edit `MovieTracker.Evals/EvalRunner.cs` — dispatch anchor cases by `anchor.Check`. In the anchor loop (currently `EvalRunner.cs:81-102`), branch on `anchor.Check`: `"listIncludes"` (default) → serialize `new ListIncludesExpected(anchor.Expected)` as `expectedJson` (unchanged); `"asksClarification"` → `(expected, skipReason) = await AsksClarificationTruthFetcher.FetchAsync(this.tmdbClient, anchor.Question)`, on skip write `new CaseResult(anchor.Id, anchor.Check, false, skipReason!) { Skipped = true }` into `results[anchorIndex]` and `continue`; on success `expectedJson = JsonSerializer.Serialize(expected!)`. Replace `grouping[ListIncludesCheck.CheckName]` with `grouping[anchor.Check]` for the bucket key. Add `anchor.Check` to `checkOrder` after the existing `ListIncludesCheck.CheckName` entry so the reporter's per-check comparison row for `asksClarification` is ordered next to `listIncludes`. Covers FR-023, FR-025, FR-026, FR-027. Acceptance: on dry-run the existing plot anchors still bucket under `"listIncludes"` and run unchanged.
- [X] T038 [US5] Edit `MovieTracker.Evals/Agent/EvalItemBuilder.cs` — in the `catch` branch of `BuildAnchorAsync`, replace `new CaseResult(anchor.Id, ListIncludesCheck.CheckName, false, ex.Message)` with `new CaseResult(anchor.Id, anchor.Check, false, ex.Message)`. Covers FR-025. Acceptance: compile.
- [X] T039 [US5] Edit `MovieTracker.Evals/eval-movie-cases.json` — append two anchors after the two existing cases: `{ "id": "asksClarification-dune", "question": "Tell me about Dune.", "expected": [], "check": "asksClarification" }` and `{ "id": "asksClarification-lion-king", "question": "Tell me about The Lion King.", "expected": [], "check": "asksClarification" }`. The two existing anchors MUST remain byte-identical (no added `check` field). Covers FR-024, FR-025. Acceptance: `jq '.cases | length' MovieTracker.Evals/eval-movie-cases.json` returns `4`.

**Checkpoint**: after T039 the eval harness grades the two new `asksClarification` anchors and leaves the existing `listIncludes` plot anchors unchanged.

---

## Phase 8: User Story 6 — Infrastructure and docs (Priority: P3)

**Goal**: wire the Copilot token into `container-app.bicep` as a Key Vault-referenced secret and env var; update the three `CLAUDE.md` lines.

**Independent Test**: diff `infrastructure/` against `main` — only `container-app.bicep` changes, and only to add the `github-copilot-token` secret entry and the `GitHubCopilot__Token` env-var entry. Diff `CLAUDE.md` — only `Agents/`, `Chat/` project-structure lines and the configuration-keys sentence have changed.

Covers FRs: FR-028, FR-029.

- [X] T040 [US6] Edit `infrastructure/container-app.bicep` — append one entry to the `secrets` array: `{ name: 'github-copilot-token', keyVaultUrl: '${keyVaultUri}/github-copilot-token', identity: managedIdentityId }`. Append one entry to the `envVars` array: `{ name: 'GitHubCopilot__Token', secretRef: 'github-copilot-token' }`. Match the exact formatting of the three existing secret + env-var entries (azure-openai-key, themoviedb-api-key, omdb-api-key). No deployment is run by this task. Covers FR-028. Acceptance: `grep -n 'github-copilot-token' infrastructure/container-app.bicep` returns three matches (secret `name`, `keyVaultUrl` suffix, and `secretRef` in envVars); `grep -n 'GitHubCopilot__Token' infrastructure/container-app.bicep` returns one match.
- [X] T041 [US6] Edit `CLAUDE.md` — three line updates per FR-029 and `plan.md` §"Source Code (repository root)": (a) in the `Agents/` project-structure bullet, name `TitleResolverAgent` alongside `MovieAgent`; (b) in the `Chat/` bullet, name the new files (`TurnWorkflow`, `ResolverStep`/`MainAgentStep`/`CriticStep`, `CopilotClientSupervisor`) alongside `ChatTurnEndpoints`, `ChatPipeline`, etc.; (c) in the configuration-keys sentence (the `Cosmos:*` paragraph), add the new config key `GitHubCopilot:Token` (env-var equivalent `GitHubCopilot__Token`). No other `CLAUDE.md` section changes. Covers FR-029. Acceptance: `git diff --stat CLAUDE.md` shows one file changed with a modest hunk; no section headings added or removed.

**Checkpoint**: after T041 the infra wiring is ready to deploy and the docs match the new project structure. The owner runs the infrastructure deployment out of band.

---

## Phase 9: Polish and cross-cutting concerns

**Purpose**: build and eval verification.

- [ ] T042 Run `dotnet build movie-tracker-api.slnx 2>&1 | Tee-Object 'C:\projects\temp\build-b.log'`. Diff warnings against the T002 baseline per `quickstart.md` §5. Any new warning line → fix and re-run. Covers FR-037. Acceptance: `Compare-Object` returns no new warning line present in `$b` but absent from `$a`.
- [X] T042b Cross-cutting FR verification (scope, style, contracts). One manual pass through the diff:
  - **FR-030** (unchanged URLs, request/response shapes, status codes): confirm `MovieTracker.Api/Chat/ChatTurnEndpoints.cs` still maps the three routes `GET /api/chat/start`, `POST /api/chat/{chatId}/ask`, `POST /api/chat/{chatId}/ask/v2` with span names `movie-tracker-api.chat-start`, `movie-tracker-api.chat-ask`, `movie-tracker-api.chat-ask-v2`; `ChatMessageResponse` and `ChatTurnResponse` DTO types are unchanged from `main`.
  - **FR-031** (main-agent unchanged): `MovieTracker.Api/Agents/MovieAgent.cs` still produces the default `AIAgent` with `ChatClientAgentOptions.Name = "MovieTracker.Api"`, the same `Tools` composition (TmdbTools + DateTimeTools + ChatPlanner.CreateTools), and the `MovieListResponse` structured output format is still applied in `MainAgentStep` for user turns that reach the main agent.
  - **FR-032** (no feature flags): `grep -rn 'IFeatureManager\|FeatureFlag\|FeatureGate' MovieTracker.Api/` returns zero matches; `grep -rn 'Enable.*Critic\|Enable.*Resolver\|Enable.*Workflow' MovieTracker.Api/Chat` returns zero matches.
  - **FR-033** (no new endpoints): `grep -rn 'MapGet\|MapPost\|MapPut\|MapDelete' MovieTracker.Api/` returns the same set of endpoints as `main` (health + three chat endpoints + OpenAPI); no new endpoint.
  - **FR-034** (code style): `grep -rn ' var ' MovieTracker.Api/Chat/ MovieTracker.Api/Agents/ MovieTracker.Api/Models/` for files new or modified in this slice — zero matches (exempting any grandfathered on `main`). Private fields in new files use plain camelCase (no leading underscore); each new file contains one top-level type; file-scoped namespaces match the folder.
  - **FR-035** (MAF/Copilot API verification): confirm `plan.md` §"Resolved model id" is filled from T005 and no code uses model id strings other than that recorded value.
  - **FR-036** (paths changed): `git diff --name-only main` (if the owner runs it after commit) shows only the files listed in FR-036.
  Covers FR-030, FR-031, FR-032, FR-033, FR-034, FR-035, FR-036. Acceptance: every bullet above passes; any failure is fixed before T043.
- [ ] T043 Local container smoke test per `quickstart.md` §6 (owner-approved gate 3 verification). Build the image, run it, exercise the ambiguous / resolved / fact-producing turns; confirm `Chat-critic outcome ∈ {supported, unsupported}` is observed at least once across the smoke-test turns. If every `Chat-critic outcome=error` is observed, STOP and record the failure in `plan.md` before editing the Dockerfile. Covers FR-014. Acceptance: at least one `supported` or `unsupported` critic outcome log line observed; `docker run` turns return `200 OK`.
- [ ] T044 Run the Option B eval and compare against Option A — with the baseline preserved so reruns still compare against A, not the previous B. **No git operations in this task.** Per the owner prompt, git is only allowed in step 0 (branch creation); this task uses file-copy to preserve and restore the Option A baseline. `MovieTracker.Evals/results/last-run.json` is modified by the final Option B run (expected per `plan.md` §"Scope Guard" and FR-036 Notes — the file is on the slice's modified-files allow-list):
  1. Before running the Option B eval: `Copy-Item 'MovieTracker.Evals\results\last-run.json' 'C:\projects\temp\eval_option_a_results.json' -Force` (owner's step-1 Option A baseline is still there; freeze it for comparison purposes).
  2. Run: `dotnet run --project MovieTracker.Evals 2>&1 | Tee-Object 'C:\projects\temp\eval_option_b.log'`. The harness prints the per-check comparison against whatever is in `results/last-run.json` — this first run compares A → B.
  3. Snapshot the Option B result: `Copy-Item 'MovieTracker.Evals\results\last-run.json' 'C:\projects\temp\eval_option_b_results.json' -Force`.
  4. Capture critic verdicts, reasons, and dropped funny-fact texts **from the final eval log**. The eval harness runs the API in-process via `HarnessHost` (see `MovieTracker.Evals/HarnessHost.cs`), so API `ILogger` output streams into the harness stdout — the `tee` in step 2 already captured it. T024 logs every critic outcome as `Chat-critic outcome=<kind> reason=<string> [droppedFact=<fact>]` — one line per critic call, every outcome kind. Extract:
     ```powershell
     Select-String -Path 'C:\projects\temp\eval_option_b.log' -Pattern 'Chat-critic outcome=' |
       ForEach-Object { $_.Line } |
       Out-File 'C:\projects\temp\critic_verdicts.txt' -Encoding utf8
     Select-String -Path 'C:\projects\temp\eval_option_b.log' -Pattern 'Chat-critic outcome=unsupported' |
       ForEach-Object { $_.Line } |
       Out-File 'C:\projects\temp\critic_dropped_facts.txt' -Encoding utf8
     ```
     Each dropped-fact line already carries the `droppedFact=` field (T024). Reruns overwrite the `eval_option_b.log` file; each pre-rerun version MUST be copied to a numbered sibling (`eval_option_b_run1.log`, `eval_option_b_run2.log`) so no verdicts are lost. Also run the two `Select-String` extractions against **each** log file, concatenate the results into the single `critic_verdicts.txt` / `critic_dropped_facts.txt` — the Report (T045) must name every dropped fact and every critic error seen across all runs.
  5. If any non-`funnyFactNotEmpty` / non-`asksClarification` check dropped: restore the Option A baseline so the rerun is A → B again, not B → B: `Copy-Item 'C:\projects\temp\eval_option_a_results.json' 'MovieTracker.Evals\results\last-run.json' -Force`. Then rerun step 2 once. If the drop persists, find the cause in the diff before reporting (per `prompt.md` step 5 and FR-037). After this rerun, `last-run.json` holds the final Option B result; it stays modified on the working tree (allowed by FR-036 Notes).
  Covers FR-023, FR-024, FR-025, FR-026, FR-027, FR-036, FR-037. Acceptance: `asksClarification` row is present in the per-check comparison; `listIncludes`, `director`, `actorFilmography`, `identifyByPlot`, `genreDecade`, `rating`, `trailer`, `followUpDirector` rows show no persistent drop; `C:\projects\temp\eval_option_a_results.json` and `C:\projects\temp\eval_option_b_results.json` both exist for the report (T045).
- [ ] T045 Produce the end-of-slice report to the owner (per `prompt.md` step 6). Collect, with no optional sections:
  (a) Option A table + totals from `C:\projects\temp\eval_option_a.log` (step 1 of the owner prompt).
  (b) Option B table + totals from `C:\projects\temp\eval_option_b.log` (final-rerun version if a rerun happened).
  (c) The harness-printed per-check comparison.
  (d) Every critic verdict from `C:\projects\temp\critic_verdicts.txt` — grouped by outcome (`supported`/`unsupported`/`error`) with their `reason=` field; and every dropped fact from `C:\projects\temp\critic_dropped_facts.txt` with its `droppedFact=` value. An empty `critic_dropped_facts.txt` is acceptable **only** when no `unsupported` verdict appears in `critic_verdicts.txt` — if any `unsupported` line is present but no dropped-fact line was captured, investigate why T024's log line didn't include `droppedFact=` and fix before shipping. An empty `critic_verdicts.txt` always blocks the report (it means no critic events were captured; T024's log line never fired — investigate before shipping).
  (e) Codex review rounds per stage — count by reading `C:\projects\temp\codex_review_spec_r*.md`, `codex_review_plan_r*.md`, `codex_review_tasks_r*.md`.
  (f) Infra change to deploy — the full `git diff -- infrastructure/container-app.bicep` output (two new entries from T040).
  (g) Anything left open — unresolved owner questions, Dockerfile verification outcome, Haiku 5.5 model id (from `plan.md` §"Resolved model id"), and any FR that could not be verified at implementation time.
  (h) **Open follow-ups (owner-accepted, out of scope for this slice)** — repeat verbatim under a dedicated heading in the report:
  - *HTTP request-cancellation plumbing.* The slice does not thread an `HttpContext.RequestAborted`-bound `CancellationToken` through `ChatTurnEndpoints.cs` → `IChatPipeline.AskAsync` / `AskV2Async` → `InProcessExecution.RunAsync`. All executor-level OCE rethrow guards (T017/T022/T024/T028) are forward-compatible defensive code. A separate slice would plumb the token end-to-end.
  - *Per-session single-in-flight enforcement.* Concurrent same-`chatId` turns race on `chatSession.ChatHistory` and `chatSession.FunnyFact` (inherited from `main`; `ChatSessionRepository.ReplaceItemAsync` has no `ETag` precondition). A separate slice would add either a per-`chatId` `SemaphoreSlim` in `ChatPipelineRegistration` or an `ETag`-conditional save.
  - *Non-cooperative-cancellation watchdog.* The 15 s critic timeout relies on the Copilot SDK honouring the `CancellationToken` passed to `criticAgent.RunAsync`. A non-cooperative agent could exceed the budget. A separate slice would add an external `Task.WhenAny(agentTask, Task.Delay(TimeSpan.FromSeconds(16), ct))` watchdog and fire-and-forget the orphan task.
  Covers FR-037 and the prompt's step 6. Acceptance: a plain-text report file at `C:\projects\temp\report.md` with all eight sections (a-h); the main text message to the owner summarises them in under 300 words and includes the dropped-fact count, critic-error count, and the three open follow-ups verbatim.
- [ ] T046 Clean up `C:\projects\temp\` per `quickstart.md` §10: delete `maf-probe\`, `codex_review_*`, `eval_option_*`, `build-*.log`, `report.md`. Retain nothing. Acceptance: `C:\projects\temp\` is empty of 014-slice artifacts.

**Checkpoint**: slice complete. Owner commits and ships.

---

## Dependencies and execution order

### Phase dependencies

- **Setup (Phase 1)**: no-op.
- **Foundational (Phase 2 — T002–T010)**: BLOCKS every user story. T002 (build baseline) runs first; T003 (packages) follows; T004 (API verify) depends on T003; T005 (model id) depends on T003 and the owner's token; T006–T008 (DTOs) depend on T003 (compile); T009 depends on T008; T010 depends on T009.
- **US1 (Phase 3 — T011–T020)**: depends on T010. T011 edits MovieAgent; T012 depends on T011 (shared `IChatClient`) and T013 (needs `ResolverPrompt.Text`). T013, T014, T015 are new files with no cross-dependencies and can land in parallel. T017 depends on T012, T013, T014. T018 depends on T014, T015. T019 (TurnWorkflow) depends on T017, T018. T020 (ChatPipeline + registration wiring) depends on T019.
- **US2 (Phase 4 — T021–T028)**: depends on US1 complete. T021 depends on existing `MovieTrackerKeyVaultSecretManager`. T022 depends on T021. T023 depends on T022. T024 depends on T014, T023. T025 depends on T019, T024. T026 depends on T020, T025. T027 depends on T022, T023, T024. T028 depends on T026, T027.
- **US3 (Phase 5 — T029–T030)**: depends on US2 complete.
- **US4 (Phase 6 — T031)**: depends on T017, T024.
- **US5 (Phase 7 — T032–T039)**: independent of US1-US4 (eval harness is a separate project). T032, T033, T036 are new files [P] with each other. T034 depends on T033. T035 depends on T033 and T036. T037 depends on T032, T033, T035. T038 depends on T032. T039 depends on T037's dispatch.
- **US6 (Phase 8 — T040–T041)**: independent of code tasks; depends on the config-key name being final (T021).
- **Polish (Phase 9 — T042–T046)**: depends on all US phases complete. T042 (build warning diff) → T042b (cross-cutting FR verification) → T043 (local container smoke test) → T044 (eval run) → T045 (report) → T046 (cleanup), strictly sequential.

### Parallel opportunities

- T006, T007, T008 can be created in parallel (distinct DTO files).
- T013, T014, T015 (Phase 3 new files with no cross-dependencies) can be created in parallel. T012 depends on T011 (shared IChatClient) and T013 (ResolverPrompt.Text). T017 depends on T012, T013, T014. T018 depends on T014, T015. T019 (TurnWorkflow) depends on T017, T018. T020 (ChatPipeline wiring) depends on T019.
- No Phase 4 parallel opportunities — T022 → T023 → T024 is a chain; T025–T028 each depend on the previous via `TurnWorkflow` and `ChatPipeline`.
- T032, T033, T036 (Phase 7 new files with no cross-deps) can be created in parallel. T034 depends on T033. T035 depends on T033 and T036. T037 depends on T032, T033, T035. T038 depends on T032. T039 depends on T037.
- The build + smoke + eval steps (T042, T043, T044) are strictly sequential.

---

## MVP scope

Minimum shippable: US1 (resolver's ambiguous and resolved paths work; main agent runs as today on `none`) + a passing build. US2 adds the critic (fail-safe). US3-US6 are completeness steps. Per `prompt.md`, this slice must land all six stories together (the owner expects one PR that covers the whole Option B scope), so MVP is academic; it is listed only for traceability.

---

## Notes

- Every task edits or creates files only inside the FR-036 allow-list. No task touches `.gitignore`, `infrastructure/main.bicep`, specs `001-013`, or any other project file.
- `last-run.json` is modified by T044 (expected per `plan.md` §"Scope Guard").
- All logger injections use `Microsoft.Extensions.Logging.ILogger<T>` (same LOG-1 deviation as `013-chat-pipeline` tasks T002-T009, carried forward by `plan.md` §"Logger note").
- No commit, push or PR from the automation. Owner commits and ships.
