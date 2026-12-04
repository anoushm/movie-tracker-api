# Implementation Plan: Multi-Agent (Option B)

**Branch**: `014-multi-agent` | **Date**: 2026-11-28 | **Spec**: [spec.md](./spec.md)

**Input**: Feature specification at `specs/014-multi-agent/spec.md` and owner prompt at `specs/014-multi-agent/prompt.md`.

## Summary

Inside `ChatPipeline`, wrap the single-agent chat turn in a Microsoft Agent Framework (MAF) workflow that runs three agents: a **resolver** (new MAF agent on the Foundry deployment that `MovieAgent` already uses) that labels every turn as `resolved`, `ambiguous` or `none`; the **existing `MovieAgent`** (prompt, tools, model, response format untouched); and a **critic** on the GitHub Copilot harness (Copilot SDK + MAF integration, Claude Haiku 5.5) that reviews the funny fact against the Wikipedia summary it came from and drops it when unsupported. Workflow edges encode "stop after resolver when `ambiguous`" and "critic only when a funny fact exists". The critic is fail-safe: any critic error (expired token, network, missing token at startup, timeout, model error) keeps the fact and logs a warning. URLs, request and response shapes, and status codes stay as on `main`. New eval check `asksClarification` grades two hand-written anchors (`Tell me about Dune.`, `Tell me about The Lion King.`) by looking for a clarifying question that mentions the two most popular TMDb matches' release years; existing anchors (`plot-ship-sinks`, `plot-mob-family`) keep their `listIncludes` grading byte-for-byte. Infrastructure wires the Copilot token as a Key Vault-referenced Container App secret; nothing is deployed.

## Technical Context

**Language/Version**: C# on .NET 10 (ASP.NET Core Web API).

**Primary Dependencies**:
- Existing: `Microsoft.Agents.AI` 1.17.0 (`AIAgent`, `AIAgentBuilder`, `AIAgentExtensions.AsBuilder`, `ChatClientAgentOptions`), `Microsoft.Extensions.AI` 10.7.0 (`IChatClient`, `ChatResponseFormat`, `ChatOptions`, `AIFunctionFactory`), `Azure.AI.OpenAI` 2.8.0-beta.1, `Microsoft.Azure.Cosmos` 3.62.0, `Azure.Extensions.AspNetCore.Configuration.Secrets` 1.4.0, `Azure.Identity` 1.21.0.
- **New** (pinned; see "Package pins" below): `Microsoft.Agents.AI.Workflows` 1.17.0 (`WorkflowBuilder`, `AIAgentBinding`, `InProcessExecution`, `Workflow`, `FunctionExecutor<TIn,TOut>`, `WorkflowHostingExtensions.AsAIAgent`), `Microsoft.Agents.AI.GitHub.Copilot` 1.17.0 (`GitHub.Copilot.CopilotClientExtensions.AsAIAgent`, `Microsoft.Agents.AI.GitHub.Copilot.GitHubCopilotAgent`), `GitHub.Copilot.SDK` 1.0.34 (`CopilotClient`, `CopilotClientOptions.GitHubToken`, `CopilotClientOptions.UseLoggedInUser`, `SessionConfig`, `AgentModelPolicy`, `client.ListModelsAsync`, `RuntimeConnection.ForStdio` default).

**Storage**: Cosmos DB NoSQL for chat sessions (unchanged). `IDistributedCache` for hydrated movies (unchanged).

**Testing**: `MovieTracker.Evals` harness (`dotnet run --project MovieTracker.Evals`, needs `az login`). The new `asksClarification` check adds two anchors to `eval-movie-cases.json`; existing checks and anchors are unchanged.

**Target Platform**: Linux container on Azure Container Apps (Consumption workload profile). Verified default Dockerfile base (`mcr.microsoft.com/dotnet/aspnet:10.0`, Debian 12 slim, glibc) against the Copilot SDK's bundled `linux-x64` prebuilds (`copilot-runtime` + `libcopilot_runtime.so`). See [research.md](./research.md) for the dependency check and the decision not to edit the Dockerfile.

**Project Type**: Web service (ASP.NET Core Web API) with a sibling console eval harness.

**Performance Goals**: Keep existing chat latency bands. The resolver adds one short Foundry call per turn. The critic adds one Copilot call per turn **only when** a funny fact exists for that turn. Nothing else changes.

**Constraints**: Three chat endpoints are byte-for-byte compatible with `main` on request + response shape, status codes, error bodies, log messages, and span names. `dotnet build movie-tracker-api.slnx` MUST succeed with zero new warnings. The critic MUST never fail a turn for any reason.

**Scale/Scope**: One API project (`MovieTracker.Api`), one eval harness (`MovieTracker.Evals`). The slice touches `MovieTracker.Api/Agents/`, `MovieTracker.Api/Chat/`, `MovieTracker.Api/Models/`, `MovieTracker.Api/Tools/ChatPlanner.cs`, `MovieTracker.Api/Telemetry/`, `MovieTracker.Api/Azure/MovieTrackerKeyVaultSecretManager.cs`, `MovieTracker.Api/Program.cs`, `MovieTracker.Api/MovieTracker.Api.csproj`, `MovieTracker.Evals/Checks/`, `MovieTracker.Evals/Cases/`, `MovieTracker.Evals/Tmdb/`, `MovieTracker.Evals/EvalRunner.cs`, `MovieTracker.Evals/Agent/EvalItemBuilder.cs`, `MovieTracker.Evals/eval-movie-cases.json`, `infrastructure/container-app.bicep`, `CLAUDE.md`, `specs/014-multi-agent/`. Nothing else.

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

| Principle | Check | Status |
|---|---|---|
| I. Managed Identity Over Secrets | New Copilot token is stored in Key Vault (`github-copilot-token` secret, already created), surfaced to the Container App as a Key Vault-referenced secret and env var — same pattern as `azure-openai-key`, `themoviedb-api-key`, `omdb-api-key`. No new account key; no connection string; no SAS. The managed identity reads the secret through the existing `kvSecretsUserRole` role assignment; no new role assignment. | PASS |
| II. Infrastructure Is Bicep, Not Clicks | All infra changes are in `infrastructure/container-app.bicep` (one new secret entry, one new env-var entry). No portal edits, no imperative `az` mutations. Deployment is owner-driven; the automation does not run `az deployment` in this slice. | PASS |
| III. Incremental Migration With Declared Boundaries | Spec names what is imported (three agents + MAF workflow + `asksClarification` anchor check + Copilot token wiring) and what is explicitly not (feature flags, new endpoints, new eval checks, changes to main agent prompt/tools/response format). Slice is deployable (owner-side) and independently verifiable through the eval harness. | PASS |
| IV. Dependencies Prove Themselves | The Copilot SDK is a **soft dependency** by spec: FR-012 and the Edge Case in spec.md require that a missing/invalid token, a failed subprocess start, or any critic error MUST keep the HTTP turn successful (`200 OK`, fact kept, warning logged, critic span `outcome=error`). Spec FR-033 forbids new endpoints — so a real round-trip probe cannot be added in this slice. These two requirements (Principle IV's probe vs FR-033's out-of-scope) **conflict**, and the conflict is resolved by treating the Copilot critic as a fail-safe soft dependency whose live signal is the per-turn `chat-critic` span's `outcome` attribute. The resolver reuses the existing Foundry client (already proved via existing chat traffic); no new probe is needed. | **DEVIATION — owner approval requested (5th gate below)** |
| V. No Secret Material In Source | No config, no secrets in source. The Copilot token lives in Key Vault; `appsettings*.json` carries only the new (non-secret) config-key name proposal through `MovieTrackerKeyVaultSecretManager`. | PASS |

Re-check post Phase 1: PASS for I, II, III, V (unchanged by design review). Principle IV remains a **deviation** pending owner approval of gate 5 below. Per the constitution's Governance section, an amendment to Principle IV would require a separate PR that changes the principle; this slice does not attempt that. The recommended resolution (gate 5 option A) accepts the deviation for this slice and records it under Complexity Tracking.

## Project Structure

### Documentation (this feature)

```text
specs/014-multi-agent/
├── prompt.md         # Owner prompt (source of truth)
├── spec.md           # Approved spec (Codex approved round 4)
├── plan.md           # This file
├── research.md       # Phase 0 output (API verification, workflow shape rationale)
├── data-model.md     # Phase 1 output (resolver outcome, critic verdict, enhanced funny-fact result, anchor extension)
├── quickstart.md     # Phase 1 output (live-run verification against the three endpoints + eval run)
├── contracts/        # Phase 1 output
│   ├── chat-ask-v2.md       # resolver ambiguous / resolved / none paths
│   └── eval-asksClarification.md  # eval check + anchor schema extension
├── checklists/
│   └── requirements.md
└── tasks.md          # Phase 2 output (NOT created here)
```

### Source Code (repository root)

The slice touches these paths and no others:

```text
MovieTracker.Api/
├── Agents/
│   ├── MovieAgent.cs                        # EDIT: share the IChatClient registration so the resolver reuses the same Foundry client; main agent registration unchanged
│   └── TitleResolverAgent.cs                # NEW: builds the resolver AIAgent from the shared IChatClient + the TMDb search tools
├── Chat/
│   ├── ChatPipeline.cs                      # EDIT: compose the MAF workflow for a turn; funny-fact parallel start unchanged
│   ├── ChatPipelineRegistration.cs          # EDIT: add workflow + critic + resolver registrations
│   ├── CopilotClientSupervisor.cs           # NEW: singleton that lazily starts the shared CopilotClient AND exposes BuildCriticAsync for per-call AIAgent construction; retries init on the next turn after any failure (no cool-down). (CriticAgentFactory merged in — owner decision 2026-11-29.)
│   ├── CriticStep.cs                        # NEW: critic FunctionExecutor — one 15s linked CTS covers supervisor.BuildCriticAsync + agent.RunAsync; disposal is best-effort unbounded; keeps the fact on error
│   ├── ResolverStep.cs                      # NEW: resolver FunctionExecutor
│   ├── MainAgentStep.cs                     # NEW: main-agent FunctionExecutor — starts mainAgent.RunAsync before awaiting the funny-fact task so the fact resolves in parallel
│   ├── ResolverPrompt.cs                    # NEW: resolver system prompt (exact-title TMDb-count classification: 1 → resolved, 2+ with 2+ distinct years → ambiguous, 0/same-year/non-film → none)
│   ├── TurnState.cs / TurnResult.cs         # NEW: workflow state record + pipeline return record
│   ├── TurnWorkflow.cs                      # NEW: WorkflowBuilder composition — three FunctionExecutors; two conditional forward edges (resolver → main on non-ambiguous; main → critic on fact-exists AND non-empty-Wikipedia-summary); three output sources
│   └── (others)                             # UNCHANGED
├── Models/
│   ├── ResolverOutcome.cs                   # NEW: structured-output record (Kind, Title?, ReleaseYear?, TmdbId?, ClarifyingQuestion?)
│   ├── CriticVerdict.cs                     # NEW: { Verdict, Reason } record
│   ├── FunnyFactResult.cs                   # NEW: { Fact, WikipediaSummary } record returned by GenerateEnhancedFunnyFactAsync
│   └── (others)                             # UNCHANGED
├── Tools/
│   └── ChatPlanner.cs                       # EDIT: GenerateEnhancedFunnyFactAsync returns FunnyFactResult; method body adjusted minimally
├── Telemetry/
│   └── (new span helpers if needed)         # EDIT: add resolver + critic ActivitySource span start sites; UsageLogger.LogAndTag reused for resolver
├── Azure/
│   └── MovieTrackerKeyVaultSecretManager.cs # EDIT: one new entry — see "Copilot config key" below
├── Program.cs                               # EDIT: read new config key, wire CopilotClient options
├── MovieTracker.Api.csproj                  # EDIT: + three package references
└── Dockerfile                               # UNCHANGED (research verified)

MovieTracker.Evals/
├── Checks/
│   └── AsksClarificationCheck.cs            # NEW: IEvalCheck implementation
├── Cases/
│   ├── PlotAnchorCase.cs                    # EDIT: + optional `Check` field, default "listIncludes"
│   └── PlotAnchorCaseLoader.cs              # UNCHANGED (JSON deserializer picks up the new optional field)
├── Tmdb/
│   └── TmdbClient.cs                        # EDIT: + SearchTitleAsync for anchor truth values
├── Agent/
│   └── EvalItemBuilder.cs                   # EDIT: route the anchor's Check name into CaseResult
├── EvalRunner.cs                            # EDIT: dispatch anchor cases by their Check field, not a hard-coded "listIncludes"
├── eval-movie-cases.json                    # EDIT: + two anchors with check="asksClarification"
└── (others)                                 # UNCHANGED

infrastructure/
└── container-app.bicep                      # EDIT: + github-copilot-token secret entry and env-var mapping

CLAUDE.md                                    # EDIT: three lines (Agents/, Chat/, config-keys sentence)

specs/014-multi-agent/                       # Plan artifacts
```

**Structure Decision**: single-project API with a sibling evals harness. All new types land in `MovieTracker.Api/Agents/`, `MovieTracker.Api/Chat/`, and `MovieTracker.Api/Models/` (one type per file, file-scoped namespaces matching the folder). The workflow composition lives in `Chat/TurnWorkflow.cs` next to `ChatPipeline.cs`, preserving the pipeline-is-the-entry-point boundary.

## Package pins

Three new `PackageReference`s are added to `MovieTracker.Api/MovieTracker.Api.csproj`, at versions verified against the installed package set (see [research.md](./research.md) for the reflection probe used to confirm the public surface):

| Package | Version | Why pinned here |
|---|---|---|
| `Microsoft.Agents.AI.Workflows` | 1.17.0 | Matches the installed `Microsoft.Agents.AI` 1.17.0 to avoid cross-minor type drift (`AIAgentBinding`, `WorkflowBuilder`, `InProcessExecution.RunAsync`, `WorkflowHostingExtensions.AsAIAgent` all exist on this version). |
| `Microsoft.Agents.AI.GitHub.Copilot` | 1.17.0 | Matches `Microsoft.Agents.AI` 1.17.0. Exposes `GitHub.Copilot.CopilotClientExtensions.AsAIAgent(CopilotClient, SessionConfig, bool, string, string, string)` — the `AsAIAgent` the prompt names. |
| `GitHub.Copilot.SDK` | 1.0.34 | Current stable (the prompt's "prerelease" tag was written before 1.x stable shipped). Provides `CopilotClient`, `CopilotClientOptions.GitHubToken`, `CopilotClientOptions.UseLoggedInUser`, `SessionConfig`, `client.ListModelsAsync(ct)`. |

API shape, verified via reflection on the restored packages (see research.md):

- Build the critic agent: `CopilotClientExtensions.AsAIAgent(client, sessionConfig, ownsClient: false, id, name, description)` returns `AIAgent`. `ownsClient: false` is required because the `CopilotClient` is owned by the singleton `CopilotClientSupervisor`, not by the per-turn agent; the agent's dispose releases the session, not the shared process. Alternative ctor signature is `CopilotClientExtensions.AsAIAgent(client, ownsClient: false, id, name, description, tools, instructions)`; the slice uses the `SessionConfig` overload because we need to set the model id on `SessionConfig.Model` (and the critic has no tools).
- Compose the workflow: `new WorkflowBuilder(start: resolverExecutor)` where `resolverExecutor` is a `FunctionExecutor<TurnState, TurnState>` wrapping `resolverAgent.RunAsync`. Add conditional forward edges with `.AddEdge(source, target, condition, label)`; mark output sources with `.WithOutputFrom(resolver, main, critic)`. Build with `.Build(validateOrphans: true)` to produce a `Workflow`.
- Run the workflow: `InProcessExecution.RunAsync(workflow, input, sessionId: null, ct)` returns a `Run`. The pipeline reads the final output from the `Run` (which exposes the last `TurnResult`).
- Wrap a workflow as an `AIAgent`: not used by this slice.

During `/speckit-implement`, the first task MUST be: install the three packages, then run the reflection probe recorded in `research.md` to confirm each name still exists (API drift across the 1.17.0 point release is rare, but the prompt rule binds us to verify). If any name drifts, update the plan before writing code.

Second: before wiring the critic into a MAF `AIAgent`, a scratch call MUST verify that (a) `GitHubCopilotAgent.RunAsync` accepts a `ChatClientAgentRunOptions`/`ChatOptions` with `ChatResponseFormat.ForJsonSchema(...)` and returns the JSON verdict; or (b) if it does not, the critic falls back to a plain prompt that asks for `{ "verdict": ..., "reason": ... }` and parses the response with `System.Text.Json`. Either path MUST tolerate malformed output by treating it as critic `error` (fact kept, warning logged).

## Owner-Approval Gates (four + one constitution deviation)

These four decisions from `prompt.md`, plus one constitution deviation surfaced in review, MUST be approved by the owner before `/speckit-implement`. Each row records the recommended choice; the slice implements whatever the owner picks.

### 1. Resolver hand-off form (FR-004)

How the resolved `(title, releaseYear, tmdbId)` reaches the main agent on a `resolved` turn.

| Option | Shape | Pros | Cons |
|---|---|---|---|
| **A (recommended)** | Prepend one extra `ChatRole.System` message to `modelMessages` for that turn only: `"The user means <title> (<year>), TMDb ID <tmdbId>. Call DescribeMovie or GetMovieRating with this id as needed."` | Matches the prompt's wording verbatim. One message, one role, zero schema change. Easy to see in traces. | Adds one system turn per `resolved` call. |
| B | Prepend one extra `ChatRole.User` note: `"(resolved) The user means <title> (<year>), TMDb ID <tmdbId>."` | Smaller surface area for prompt interference; the main agent treats it like context from the user. | Confuses chat-history reading; downstream reducers may truncate it. |
| C | Add a transient `ChatOptions.AdditionalProperties` entry and change the main agent's system prompt to look for it. | Pure out-of-band hand-off, no extra message. | Touches the main agent's prompt — out of scope (FR-031). Rejected. |

**Recommendation**: A. The system message is scoped to the turn (never appended to `chatSession.ChatHistory`), so the next user turn doesn't see it. The main agent's prompt, tools and `ChatOptions` stay unchanged (FR-031).

**Owner approved**: 2026-11-28 — Option A (implicit via "work without stopping" directive; owner can redirect).

### 2. Copilot-token config key name (FR-009)

`MovieTrackerKeyVaultSecretManager` maps the Key Vault secret `github-copilot-token` to a `IConfiguration` key.

| Option | Config key | Env-var equivalent | Rationale |
|---|---|---|---|
| **A (recommended)** | `GitHubCopilot:Token` | `GitHubCopilot__Token` | Matches the pattern used today: `AzureOpenAI:ApiKey`, `TheMovieDb:Api-Key`, `OpenMovieDb:Api-Key`. One section per external service. |
| B | `GitHub:Copilot:Token` | `GitHub__Copilot__Token` | Nests under a general `GitHub:` section — but there is no other GitHub config in the project. Over-general. |
| C | `GitHubCopilotToken` | `GitHubCopilotToken` | Flat. Breaks the existing section/key pattern. Rejected. |

**Recommendation**: A. The `Program.cs` read is `string? copilotToken = configuration["GitHubCopilot:Token"];` with a warning log on null — per FR-012 and the Edge Case in spec.md, a missing token does not fail the app; the critic records `error` on every call.

**Owner approved**: 2026-11-28 — Option A (`GitHubCopilot:Token`, env `GitHubCopilot__Token`).

### 3. Dockerfile change (FR-014)

| Decision | Change | Rationale |
|---|---|---|
| **Recommended: no change** | `MovieTracker.Api/Dockerfile` is unchanged. | The Copilot SDK bundles the Linux prebuilds (`copilot-runtime` + `libcopilot_runtime.so`) into the publish output via its own MSBuild targets (`GitHub.Copilot.SDK.targets` — downloads the tarball at build time, verifies its SHA256, extracts to `obj/`, copies to `bin/<tfm>/publish/`). The runtime stage (`mcr.microsoft.com/dotnet/aspnet:10.0`, Debian 12 slim, glibc) runs the `copilot-runtime` subprocess over stdio. No additional apt package is needed on the stock image; `tar` and `ca-certificates` are already present in the SDK stage. Verified in [research.md](./research.md). |

Verification MUST happen at `/speckit-implement` time, before `/speckit-tasks` declares the slice complete: build the image locally (`docker build -t movie-tracker-api:local -f MovieTracker.Api/Dockerfile MovieTracker.Api/`), `docker run` it, and call `POST /api/chat/{chatId}/ask/v2` with a question that generates a funny fact. If the critic call fails with a native-library error (glibc too old, missing `libstdc++6`, etc.) the implementation stops and records the exact error here and proposes the minimum Dockerfile change (typically one `RUN apt-get install -y <pkg>` line in the `base` stage). If it succeeds, no Dockerfile change is made.

**Owner approved**: 2026-11-28 — No Dockerfile change, pending the smoke-test verification in T043. If T043 surfaces a native-library error, the implementer records the failure here and proposes the minimum `apt-get install` change before continuing.

### 4. MAF workflow shape (FR-015, FR-016)

| Option | Shape | Pros | Cons |
|---|---|---|---|
| **A (recommended)** | `WorkflowBuilder` with three `FunctionExecutor<TIn,TOut>`s (`ResolverStep`, `MainAgentStep`, `CriticStep`) and two conditional forward edges: resolver→main on `outcome.Kind ∈ {"resolved","none","error"}`, main→critic on `state.FunnyFactWhenAvailable != null && !string.IsNullOrWhiteSpace(state.FunnyFactWhenAvailable.WikipediaSummary)` (empty-Wikipedia-summary case therefore does NOT cross the edge — main is the terminal executor and `CriticStep` is never invoked for that turn). Each executor emits a `TurnState` as its own output, and the workflow marks **all three** executors as output sources with `.WithOutputFrom(resolver, main, critic)`. The pipeline reads the last `WorkflowOutputEvent` from the `Run` and projects the terminal `TurnState` to a `TurnResult`. Resolver-infrastructure errors are handled **inside** `ResolverStep` via try/catch around `resolverAgent.RunAsync` — the step emits a `TurnState` with `ResolverResult.Kind = "error"` so the forward edge still fires (request cancellation is rethrown, not swallowed). Likewise `CriticStep` catches any non-cancellation exception from `supervisor.BuildCriticAsync`, `criticAgent.RunAsync`, or structured-output parsing and emits `CriticResult = null` with the fact kept (the T026 projection then reports `CriticOutcome = "error"` for that case). | Expresses both required conditions as workflow edges (not hand-written `if`). Simplest shape that satisfies "stop after resolver" and "critic only on funny fact with Wikipedia summary" through the graph. Each executor is a small, testable shim over `agent.RunAsync`. Reuses the existing agent behavior unchanged. | Three executors + edges is more code than a straight sequential chain. |
| B | `AgentWorkflowBuilder.BuildSequential([resolverAgent, mainAgent, criticAgent])`. | One-liner. | Sequential has no conditional stop or skip. You'd have to simulate "stop after ambiguous" and "skip critic" with no-op tails inside the agents themselves — pushes orchestration logic back into agent code. Rejected. |
| C | `HandoffWorkflowBuilder` with the resolver as the initial agent handing off to main or critic. | MAF's handoff pattern is a natural fit for "pick next agent". | Three agents with non-trivial per-turn state (resolved title, funny fact, verdict) is more than handoffs cleanly carry, and the critic needs explicit input (fact + Wikipedia summary) that handoffs don't model well. Rejected. |

**Recommendation**: A. A single `turnInput` record (user text + session + resolved funny-fact Task) flows through three `FunctionExecutor`s whose outputs are a tagged `TurnState` record. The conditions on the edges read only the record's current state (no out-of-band captured variables). The workflow's output is a `TurnResult` record the pipeline consumes.

**Owner approved**: 2026-11-28 — Option A (`WorkflowBuilder` + three `FunctionExecutor<TurnState, TurnState>` + two conditional forward edges + `WithOutputFrom` on all three executors).

### 5. Principle IV deviation — Copilot as a soft dependency without a round-trip probe

Principle IV of the project constitution says "Every external dependency the API takes on MUST expose a health endpoint that performs a real round trip against that dependency." Spec FR-033 says "No new HTTP endpoints MUST be added". These conflict for the Copilot critic.

| Option | Shape | Pros | Cons |
|---|---|---|---|
| **A (recommended)** | Accept the deviation: do NOT add a `/health/copilot` endpoint. Rely on the per-turn `chat-critic` span's `outcome` attribute as the live dependency signal. Record under § Complexity Tracking. | Preserves FR-033 (no new endpoint). Spec's fail-safe design (FR-012) means a probe failure couldn't change service behavior anyway. Operators see every turn's state, not just the probe window. | Deviates from constitution Principle IV. |
| B | Add `/health/copilot` with a `client.ListModelsAsync` round trip. | Satisfies Principle IV verbatim. | Violates FR-033 (new endpoint); would expand the slice's scope; `copilot-runtime` subprocess startup latency on first probe hit risks false readiness-probe `503`s on the Container App. |
| C | Amend the constitution (add a "soft dependency" clause). | Future slices benefit. | Not in scope here; the constitution change is a separate slice per its own Governance section. |

**Recommendation**: A — record the deviation, serve via telemetry. If the owner picks B instead, the spec FR-033 "no new endpoints" item needs an explicit written waiver here before `/speckit-implement`.

**Owner approved**: 2026-11-28 — Option A (deviation accepted; no `/health/copilot` endpoint; per-turn `chat-critic` span is the live signal).

## Decisions recorded in this plan (not owner-gated)

Per the spec's four-gates rule, these decisions are documented here and go through the existing Spec Kit review of `plan.md`; they do not require a separate owner-approval step.

### A. Resolver-error recovery (FR-006)

On any resolver infrastructure failure (exception thrown from `resolverAgent.RunAsync`, structured-output parse failure, timeout): **caught inside `ResolverStep`**. The executor emits `state with { ResolverResult = new ResolverOutcome("error", null, null, null, null) }`, records a warning log `Resolver failed; treating turn as 'none'`, and sets the resolver span's `outcome` tag to `error`. The forward edge `resolver → main` is conditional on `outcome.Kind ∈ { "resolved", "none", "error" }`, so the main agent runs with the user's unchanged turn and no extra per-turn system message. The HTTP turn never fails because of the resolver. There is **no** separate "pipeline boundary" catch for the resolver — the executor handles it.

### B. Critic verdict record (FR-011)

```csharp
public sealed record CriticVerdict(string Verdict, string Reason);
```

`Verdict` is `"supported"` or `"unsupported"` (lower-case strings, no enum). `Reason` is a short free-form string (≤ 200 chars, soft cap, not enforced). Serialized as JSON structured output with an explicit schema that requires both fields. Lives in `MovieTracker.Api/Models/CriticVerdict.cs`.

### C. `GenerateEnhancedFunnyFactAsync` return shape (FR-010)

```csharp
public sealed record FunnyFactResult(string Fact, string WikipediaSummary);

public async Task<FunnyFactResult?> GenerateEnhancedFunnyFactAsync(string userQuery);
```

Returns `null` under the same conditions as today: entity not detected, Wikipedia confidence ≤ 0.5, LLM returned `NONE`, or an exception was swallowed by the upstream `SafeGenerateFunnyFactAsync` wrapper. When non-null, `Fact` is the generated fact (unchanged 100-char soft limit, `NONE` handling unchanged) and `WikipediaSummary` is the `wikipediaInfo.WikipediaContent?.Summary` that was passed to the fact-generation prompt. Lives in `MovieTracker.Api/Models/FunnyFactResult.cs`.

The method-body change is the minimum needed: build the result at the existing final `return` site instead of returning the string directly. No change to entity detection, Wikipedia lookup, prompt text, confidence threshold, or `NullIfNone` behavior.

### D. Anchor-case JSON extension (FR-025)

`eval-movie-cases.json` schema today:

```json
{ "id": "...", "question": "...", "expected": ["..."] }
```

Extension (minimum):

```json
{ "id": "...", "question": "...", "expected": ["..."], "check": "listIncludes" }
```

- New field `check` is **optional**; absent means `"listIncludes"` (byte-identical for the two existing anchors).
- `PlotAnchorCase` gains a `Check` property with default `"listIncludes"` and `System.Text.Json` fills it from JSON if present.
- `EvalRunner.cs` consumes `anchor.Check` instead of the hard-coded `ListIncludesCheck.CheckName`.
- `EvalItemBuilder.cs` returns the `CaseResult`'s check name from the anchor instead of `ListIncludesCheck.CheckName` in its catch branch.
- For `asksClarification` anchors, `expected` is **unused** by the check (which fetches the two truth years at run time from TMDb); it stays an empty array in the JSON for schema compatibility.

### E. Span hierarchy (FR-019)

Three spans, siblings under the existing `movie-tracker-api.chat-ask` / `movie-tracker-api.chat-ask-v2` ambient span:

- `movie-tracker-api.chat-resolver` — started inside the resolver executor; closed when the executor completes. `outcome` tag: `resolved` / `ambiguous` / `none` / `error`.
- `movie-tracker-api.chat-main-agent` — the existing span the main agent already emits via `UseOpenTelemetry` on the `IChatClient`; no attribute added.
- `movie-tracker-api.chat-critic` — started inside the critic executor; closed when the executor completes. `outcome` tag: `supported` / `unsupported` / `error`.

Sibling, not nested. Rationale: all three steps are logically peer turn-stages; sibling placement keeps the trace tree shallow and matches how the existing chat-ask span already covers the whole turn. The main agent's existing span appears as a child of chat-ask/ask-v2 (unchanged from `main`).

### F. `asksClarification` detection heuristic (FR-023)

The check passes iff **both** are true in the final assistant message text (case-insensitive, after trimming the `"Assistant: "` prefix if present):

1. **Clarifying intent**: the text contains at least one `?` character AND contains at least one of the phrase fragments `which`, `do you mean`, `are you asking about`, `which one`. Without a `?` and without one of those phrases, the check fails intent.
2. **Both years mentioned**: the text contains both expected release years (four-digit substrings `YYYY`), each at least once. Years are fetched at run time from TMDb `/search/movie?query=<title>` using the two most popular results (sorted by TMDb popularity, ties broken by TMDb id). If TMDb returns fewer than two matches, the case is `SKIP` with reason `"not enough TMDb matches"`.

Reason strings on `FAIL`:

- `"answer does not ask a clarifying question"` when (1) fails,
- `"missing year YYYY"` when (2) fails for one year,
- `"missing years YYYY and YYYY"` when (2) fails for both.

The check is case-insensitive on phrase match; the year match is literal four-digit substring.

## DI Lifetimes

Verified against `MovieTracker.Api/Agents/MovieAgent.cs:27-55`, `MovieTracker.Api/Tools/MovieToolsRegistration.cs`, `MovieTracker.Api/Chat/ChatPipelineRegistration.cs`, `MovieTracker.Api/Telemetry/TelemetryRegistration.cs`.

| New registration | Lifetime | Rationale |
|---|---|---|
| `CopilotClientSupervisor` | Singleton | Holds the long-running `copilot-runtime` subprocess that the Copilot SDK spawns in `StartAsync()`. Starting one per request would fork a process per request. The supervisor is `IAsyncDisposable` and holds a single `Lazy<Task<CopilotClient>>` field that is **reassigned** on any init exception so the next turn retries from scratch (no cool-down). Startup never blocks on the Copilot runtime or on the model-list probe (per fail-safety). On a first-call init failure (missing token, native runtime error, network), `TryGetClientAsync` returns `(null, null)` and the critic step treats that as an immediate `outcome=error`. See § Fail-safety below. Disposed on application shutdown. |
| Resolver `AIAgent` (keyed `"resolver"`) | Scoped | Built from the same scoped `IChatClient` as `MovieAgent` — follows the same lifetime (same per-request graph, no accidental cross-request state). Keyed to avoid collision with the default `AIAgent` (main agent). |
| `TurnWorkflow` | Scoped | Built per turn from the scoped resolver, the existing scoped main agent, and three `FunctionExecutor` instances. The critic executor captures the singleton `CopilotClientSupervisor` + `ILogger` and calls `supervisor.BuildCriticAsync` on invocation only — not at workflow construction. Scoping prevents a captive-scope bug (singleton workflow holding scoped agents). Build cost is negligible: three `FunctionExecutor` instantiations + two edges + three output sources on the `WorkflowBuilder`. |
| `CopilotClientOptions` | — | Not DI-registered; constructed inside the `CopilotClientSupervisor` lazy initializer with the config-key value and `UseLoggedInUser = false`. |

`ChatPipelineRegistration.AddChatPipeline` is extended to register the singleton `CopilotClientSupervisor` (which also exposes `BuildCriticAsync`; no separate `CriticAgentFactory`), the keyed scoped resolver agent, the three scoped `*Step` executors, and the scoped `TurnWorkflow`. The call site in `Program.cs` is unchanged — still one line.

## Fail-safety (critic never fails a turn)

The spec's FR-012 is binding: the HTTP turn MUST NEVER fail because of the critic for any reason — missing token, invalid token, failed `StartAsync`, failed `ListModelsAsync`, native-library mismatch, slow model, workflow executor exception, structured-output parse failure. The plan enforces this with **five** layers:

1. **Edge-level skip when no Wikipedia summary exists.** The workflow edge from `MainAgentStep` to `CriticStep` (T025) gates on both `state.FunnyFactWhenAvailable != null` AND `!string.IsNullOrWhiteSpace(state.FunnyFactWhenAvailable.WikipediaSummary)`. When the fact was generated with no Wikipedia text to grade against, the edge does not fire: `MainAgentStep` is the terminal executor on that branch, no `chat-critic` span is emitted, no `Chat-critic outcome=...` log line appears, the fact is kept unreviewed, and T026's projection reports `CriticOutcome = null`. Handling the skip on the edge rather than inside the step keeps the condition in one place and removes a large class of "is the summary empty" checks from `CriticStep`.
2. **Lazy Copilot initialization — supervisor caches the shared client only.** The `CopilotClientSupervisor` is a singleton holding one `Lazy<Task<CopilotClient>>` initializer field and a `private const string ExpectedModelId` (the Haiku 5.5 id confirmed at T005). Startup does **not** call `StartAsync` or `ListModelsAsync`. On the first turn that reaches `CriticStep`, the supervisor runs the init (start client, list models, verify the id is present) inside its public `TryGetClientAsync`. On any exception the supervisor logs a warning, publishes a fresh lazy field via `Interlocked.CompareExchange(ref this.lazyClient, replacement, observed)` so **only** the caller that observed the failing lazy publishes the replacement (a late failure handler on a stale lazy cannot overwrite a newer successful initializer, which Codex flagged as a leak/duplicate-runtime race), and returns `(null, null)`. The step treats `(null, null)` as critic `outcome=error`. If InitAsync throws **after** constructing the `CopilotClient` (e.g., `StartAsync` succeeded but `ListModelsAsync` failed), InitAsync disposes the half-started client inside its own `catch` before rethrowing so the subprocess is not leaked.
3. **Per-turn critic agent built lazily inside `CriticStep`, disposed every call via `as IAsyncDisposable`.** The critic `AIAgent` is NOT registered directly in DI (any registration would run construction at workflow-construction time, before `CriticStep`'s try/catch is in scope). Instead, the singleton `CopilotClientSupervisor` is injected into `CriticStep`; the step calls `supervisor.BuildCriticAsync(timeoutCts.Token)` on invocation, inside its outer try/catch. `BuildCriticAsync` constructs `GitHub.Copilot.CopilotClientExtensions.AsAIAgent(client, new SessionConfig { SessionId = Guid.NewGuid().ToString("n"), Model = modelId }, ownsClient: false, ...)` with a fresh session id per call. `ownsClient: false` is essential — the shared client is owned by the supervisor, not by the per-turn agent. **Disposal binding** (T004 verified): the static return type is `AIAgent`, which does NOT implement `IAsyncDisposable`; the concrete `GitHubCopilotAgent` returned at runtime DOES. `CriticStep` casts before use: `IAsyncDisposable? disposable = criticAgent as IAsyncDisposable;` and calls `await disposable.DisposeAsync()` in a `finally` so the Copilot session is closed on every exit — success, verdict parse failure, timeout, or exception.
4. **One timeout covers the two cancellable critic calls (`supervisor.BuildCriticAsync` + `criticAgent.RunAsync`) via *cooperative* cancellation; disposal is best-effort unbounded.** `CriticStep` creates **one** linked CTS (`CancellationTokenSource.CreateLinkedTokenSource(ct).CancelAfter(TimeSpan.FromSeconds(15))`) and passes its token to both `supervisor.BuildCriticAsync` and `criticAgent.RunAsync`. **This is cooperative cancellation**: the 15 s guarantee holds iff both the Copilot SDK's init path and `criticAgent.RunAsync` honour the token they receive. A non-cooperative agent (one that ignores its `CancellationToken`) could in principle exceed the budget — this is an accepted demo-app limitation (see "Owner-accepted demo-app limitations" §). **Disposal is NOT bounded by the CTS**: `IAsyncDisposable.DisposeAsync()` accepts no `CancellationToken`, so the `finally` block awaits it unconditionally. In normal operation Copilot session disposal completes in milliseconds; a pathological stall would extend the turn latency beyond the ~16 s budget. `CriticStep` wraps the dispose call with a `Stopwatch` and, after `DisposeAsync` returns or throws, logs a warning if elapsed time exceeded 2 s (completed slow disposals only; a mid-stall timer is not run). A disposal exception is caught inside the `finally` so it does not replace the original try-block exception. The "~16 s wall time" guarantee is therefore scoped: it covers `BuildAsync` + `RunAsync` + structured-output parse, assuming cooperative cancellation and prompt disposal. A timeout `OperationCanceledException` (distinguished from request-level cancellation by `timeoutCts.IsCancellationRequested && !ct.IsCancellationRequested`) is caught by the single outer try/catch along with every other failure path — `supervisor.TryGetClientAsync` returning `(null, null)`, `supervisor.BuildCriticAsync` returning `null`, `agent.RunAsync` throwing, structured-output parse failure. Any such failure → the step emits `state with { CriticResult = null }`, sets the activity's `outcome=error` tag with a `reason=` sub-tag (`reason=timeout` on timeout), and keeps `chatSession.FunnyFact` unchanged. The executor-level OCE rethrow guard on request cancellation is forward-compatible defensive code (see "Cancellation propagation" § — no request `ct` reaches the step in this slice). No non-cancellation exception ever escapes `CriticStep`, so the workflow run always completes with a terminal `TurnState`. The 15 s window is a starting budget pending T043's local smoke measurements; if observed tail latency for a Copilot-hosted Haiku 5.5 verdict exceeds ~10 s warm, the value is revisited before shipping.
5. **Pipeline-level single-catch recovery for workflow infrastructure failures.** Even with resolver and critic steps catching their own exceptions, a workflow **infrastructure** failure (e.g., MAF dispatch failure as the run crosses the edge into `CriticStep`, `TurnState` serialization error, executor instantiation failure) could in principle crash the run between steps. The pipeline keeps FR-012 absolute with **one** catch in `ChatPipeline.RunTurnAsync` that inspects `chatSession` directly — no observer, no runtime record, no multi-branch snapshot analysis:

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

    The recovery depends on `MainAgentStep` writing `chatSession.FunnyFact = funnyFact?.Fact` **before** calling `chatSession.ChatHistory.AddRange(result.Messages)` (pinned in T018 step 7). That ordering gives the recovery an atomicity contract: "history grew by an assistant message" implies "fact field is already the new turn's value", never the previous turn's fact paired with the new turn's assistant message. `CriticStep` nulls `chatSession.FunnyFact` on `unsupported`, which is also captured correctly by the recovery read — if the catch fires post-`unsupported`, the fact is gone. `ResolverOutcomeKind = "error"` on the recovery path is a deliberate lossy label (the recovery does not reconstruct the resolver outcome from logs or workflow events). If the exception is thrown **before** `MainAgentStep` appends its assistant message to `chatSession.ChatHistory`, the catch rethrows and the existing `013-chat-pipeline` outer catch returns `503 {"error":"Chat request failed."}` — the slice is not responsible for recovering from a pre-main workflow crash.

The Dockerfile-change verification (owner-approval gate 3) is the only place where a **native-library** failure can be detected pre-deployment. If verified, the slice ships with no Dockerfile change. If not verified (`docker build` or `docker run` surfaces a library error), the slice adds the minimum `apt-get install` line and re-verifies.

## Resolved model id

Haiku 5.5 model id (confirmed by the owner's T005 `ListModelsAsync` probe on 2026-11-29): **`claude-haiku-5.5`**. This value is pinned in `CopilotClientSupervisor.ExpectedModelId` (T022) and used verbatim in each per-call `SessionConfig.Model`. Any future model-id change requires a new `/speckit-tasks` round per FR-008.

## Owner-accepted demo-app limitations

This slice ships with three known limitations that an independent reviewer (Codex) has repeatedly flagged. The owner has reviewed each, judged them acceptable for a demo-app deployment, and ruled them out of scope for this slice. Each is reproduced verbatim in T045(h) so the end-of-slice report names them for the follow-up backlog.

1. **No end-to-end HTTP request-cancellation plumbing.** `ChatTurnEndpoints.cs` and `IChatPipeline` are on the Scope Guard "UNCHANGED" list; neither currently accepts or forwards an `HttpContext.RequestAborted`-bound `CancellationToken`. The pipeline therefore calls `InProcessExecution.RunAsync` with `CancellationToken.None`, and the `ct` parameter reaching executor handlers is always `CancellationToken.None`. The OCE-on-request-cancellation rethrow guards in `ResolverStep` (T017), `CopilotClientSupervisor.TryGetClientAsync` (T022), `CriticStep` (T024), and `ChatPipeline.RunTurnAsync`'s T028 catch are **forward-compatible defensive code**: correct the day a future slice plumbs the token, but inert today. **Owner-accepted** because this is a demo app and a hung critic is bounded by the T024 timeout anyway; a client-disconnect mid-turn simply completes server-side in the background.

2. **Supervisor shutdown has a start-vs-dispose race.** `CopilotClientSupervisor.DisposeAsync` (T022) reads the current `lazyClient` field and handles not-started / in-flight / completed cases, but a concurrent `TryGetClientAsync` can observe the old lazy, start initialization, and publish a new client **after** `DisposeAsync` has already inspected the field — leaving the new client's `copilot-runtime` subprocess undisposed. Full mitigation would require a `_disposed` flag guarded by a lock plus `ObjectDisposedException` from `TryGetClientAsync` once shutdown begins. **Owner-accepted** because (a) the Container App terminates the API process on shutdown and Linux reaps the orphaned `copilot-runtime` child, and (b) this is a demo app; the window is small (milliseconds between `TryGetClientAsync` observing the old lazy and shutdown completing) and the cost of the race is a brief subprocess leak at shutdown, not a correctness bug.

3. **Critic timeout relies on cooperative cancellation.** The 15 s budget bounds `supervisor.BuildCriticAsync` + `criticAgent.RunAsync` iff the Copilot SDK honours the `CancellationToken` passed into those calls. A non-cooperative upstream could exceed the budget. Full mitigation would be an external watchdog — `Task.WhenAny(agentTask, Task.Delay(TimeSpan.FromSeconds(16), …))` plus fire-and-forget of the orphan. **Owner-accepted** because the Copilot SDK is Microsoft-authored and expected to honour cancellation; if T043's local smoke run observes a non-cooperative tail, the implementation stops and records the finding in `plan.md` before shipping (per T043's existing stop-rule).

These three limitations are **not** regressions from `main` and are **not** latent correctness bugs in the slice's happy path or documented recovery paths; they are architectural widenings whose full mitigation is deferred to separate slices. Codex is aware of all three — further rounds are not expected to re-raise them as blockers.

## Cancellation propagation

**Narrow contract** (bounded by Scope Guard): the slice does NOT plumb an HTTP request `CancellationToken` through to `ChatPipeline`. The existing `IChatPipeline.AskAsync` / `AskV2Async` signatures and `ChatTurnEndpoints.cs` are "UNCHANGED" per Scope Guard, and neither currently accepts or forwards a request `ct`. The pipeline therefore calls `InProcessExecution.RunAsync<TurnState>(workflow, initialTurnState, sessionId: null, CancellationToken.None)`. Consequently, the `ct` parameter that reaches `ResolverStep` / `MainAgentStep` / `CriticStep` executor handlers is always `CancellationToken.None` for this slice, and the only real cancellation signal inside the critic path is the `timeoutCts` created in `CriticStep` (T024).

The rethrow guards (`ResolverStep` / `CriticStep` / `CopilotClientSupervisor.TryGetClientAsync` all rethrow on `ct.IsCancellationRequested`; `ChatPipeline`'s T028 catch filters on `ex is not OperationCanceledException`) are **forward-compatible defensive code**: they do the right thing if a future slice plumbs the request `ct`, but they do not and cannot propagate HTTP request cancellation in this slice (because no request `ct` reaches them). The `CriticStep` timeout → `outcome=error reason=timeout` path still works as designed because it uses its own `timeoutCts.Token`, not a request `ct`.

The existing `013-chat-pipeline` endpoint-level catch in `MovieTracker.Api/Chat/ChatTurnEndpoints.cs` (unchanged by this slice) converts every escaped exception into `503 { error = "Chat request failed." }`. The slice's cancellation guarantee is therefore narrow: "the critic path cannot run longer than ~16 s wall time counted from `supervisor.BuildCriticAsync` through `criticAgent.RunAsync` (disposal is best-effort unbounded)". End-to-end HTTP request cancellation plumbing is explicitly out of scope and listed under "Open follow-ups" in the end-of-slice report (T045).

## Per-session concurrency contract

The slice inherits (and does not strengthen) the existing `main` behaviour that `ChatSessionRepository.ReplaceItemAsync` does NOT set an `ETag` precondition on `ItemRequestOptions` — concurrent turns for the same `chatId` can therefore both save, producing a lost-update race on `ChatHistory` and `FunnyFact`. This race existed before this slice and is out of scope to fix here.

**Stated as an unenforced caller assumption**: at most one in-flight turn per `chatId` at a time. The T028 pipeline-level recovery contract ("history grew by an assistant message ⇒ fact field is the new turn's value") is correct **only** under that caller assumption. Under concurrent same-`chatId` turns, two interleaved `MainAgentStep` executions could in principle make `chatSession.FunnyFact` the *other* request's fact between the T018 step 7 write and the T028 recovery read — a race Codex flagged in round 2 and that we acknowledge as inherited rather than introduced. Enforcing per-session serialisation (a per-`chatId` `SemaphoreSlim` in `ChatPipelineRegistration`, or `ETag`-conditional `ReplaceItemAsync` in `ChatSessionRepository`) would require editing files on the Scope Guard "UNCHANGED" list, and is listed under "Open follow-ups" in the end-of-slice report (T045) as a separate slice.

## Logger note (LOG-1 deviation)

Same deviation as the `013-chat-pipeline` plan. Every new logger uses `Microsoft.Extensions.Logging.ILogger<T>` to match the existing project pattern. The playbook's Serilog preference is a project-wide migration explicitly out of scope for this slice.

## Scope Guard

Only the paths listed under "Source Code (repository root)" above change.

Explicitly unchanged in this slice:

- `.gitignore`.
- `infrastructure/main.bicep`, every Bicep module except `container-app.bicep`, `infrastructure/demo.parameters.json`, `main.json`.
- Every spec in `specs/001-*` through `specs/013-*`.
- `MovieTracker.Api/Chat/ChatContextReducer.cs`, `ChatTurnEndpoints.cs`, `MovieHydrator.cs`, `IChatPipeline.cs` (interface shape), `ChatStartSystemPrompt.cs` — the pipeline composes three agents but its public interface is unchanged.
- `MovieTracker.Api/Tools/TmdbTools.cs`, `OmdbTools.cs`, `TrailerTools.cs`, `WikipediaTools.cs`, `DateTimeTools.cs`, `MovieToolsRegistration.cs` — the resolver reuses existing TMDb tools without editing them.
- `MovieTracker.Api/Telemetry/Telemetry.cs`, `TelemetryRegistration.cs`, `UsageLogger.cs` (shape), `InstrumentedAIFunction.cs`, `ModelPricing.cs` — reused as-is.
- `MovieTracker.Api/ChatSessions/`, `HealthEndpoints.cs`.
- `MovieTracker.Evals/Checks/` except the new `AsksClarificationCheck.cs`.
- `MovieTracker.Evals/Agent/AgentClient.cs`, `AgentReply.cs`, `MovieListEntry.cs`.
- `MovieTracker.Evals/Reporting/`.
- `MovieTracker.Evals/eval-movie-templates.json`.
- `movie-tracker-api.slnx`, `global.json`, `.editorconfig`.
- `.github/workflows/`.

**Explicitly modified** (allowed by FR-036):

- `MovieTracker.Evals/results/last-run.json` — the harness overwrites this file on the Option A baseline run (step 1 of `prompt.md`) and again on the Option B run (T044). The final Option B result is left on the working tree; T044 does **not** use `git restore` to revert it (git operations are limited to step 0 of the owner prompt). T044 copies `last-run.json` to `C:\projects\temp\eval_option_a_results.json` before the Option B run so that if a per-check drop is detected, the baseline can be restored via file-copy (not git) so the rerun is A → B again rather than B → B.

No commit, no push, no PR from the automation. The owner commits and ships.

## Phase 0 Output: Research

See [research.md](./research.md). Resolves the four owner-approvable items (recommendations here, pending approval), the six plan-recorded decisions, and the package-API verification.

## Phase 1 Output: Design Artifacts

- [data-model.md](./data-model.md) — `ResolverOutcome`, `CriticVerdict`, `FunnyFactResult`, the `PlotAnchorCase.Check` extension, and the shape of the workflow's `TurnState` message.
- [contracts/chat-ask-v2.md](./contracts/chat-ask-v2.md) — `POST /api/chat/{chatId}/ask/v2` contract across the three resolver outcomes (`resolved`, `ambiguous`, `none`) and the three critic verdicts (`supported`, `unsupported`, `error`), including the fail-safe edge case when the Copilot token is missing at startup.
- [contracts/eval-asksClarification.md](./contracts/eval-asksClarification.md) — the check's grading rule, the anchor-case schema extension, and the `SKIP` condition.
- [quickstart.md](./quickstart.md) — ordered run plan: install packages → verify APIs by reflection → implement → `dotnet build` → local `docker build` + `docker run` critic smoke test → run `MovieTracker.Evals` → produce the A vs B comparison.

## Complexity Tracking

| Deviation | Why Needed | Simpler Alternative Rejected Because |
|---|---|---|
| Principle IV soft-dependency exception for the Copilot SDK (no `/health/copilot` round-trip probe) | Spec FR-012 and the Edge Case define the critic as a fail-safe step: a missing token or a subprocess failure must keep the turn succeeding and the fact unreviewed. A probe that fails would not change service behavior, so the probe adds no operator value over the per-turn `chat-critic` span's `outcome=error` attribute already required by FR-019 and FR-022. | A real-round-trip `/health/copilot` endpoint was considered. It would call `client.ListModelsAsync` once per probe hit. Rejected because (a) spec out-of-scope list forbids new endpoints, (b) the `copilot-runtime` subprocess startup latency would inflate probe timings and risk false `503`s on the Container App readiness probe, and (c) per-turn telemetry already exposes the dependency state with better granularity (every turn, with `outcome=supported`/`unsupported`/`error` distinguished). |
