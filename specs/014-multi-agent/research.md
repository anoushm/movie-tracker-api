# Research: Multi-Agent (Option B)

## 1. Package API verification

Three new packages verified against the installed `Microsoft.Agents.AI` 1.17.0 via a scratch console project (`C:\projects\temp\maf-probe`) that `dotnet add package`'d each and used reflection on the resulting DLLs to list public types, constructors, properties and methods.

### `Microsoft.Agents.AI.Workflows` 1.17.0

Public surface relevant to the slice:

- `Microsoft.Agents.AI.Workflows.WorkflowBuilder`
  - `.ctor(ExecutorBinding start)`
  - `.AddEdge(ExecutorBinding source, ExecutorBinding target, Func<object,bool> condition, string label, bool idempotent)` (and simpler overloads)
  - `.WithOutputFrom(ExecutorBinding executor, OutputTag tag)` (and `WithOutputFrom(ExecutorBinding[] executors)`)
  - `.Build(bool validateOrphans)` → `Workflow`
- `Microsoft.Agents.AI.Workflows.AIAgentBinding`
  - `.ctor(AIAgent agent, bool emitEvents)` — wraps an `AIAgent` as an executor usable in the builder.
- `Microsoft.Agents.AI.Workflows.FunctionExecutor<TIn, TOut>`
  - `.ctor(string id, Func<TIn, IWorkflowContext, CancellationToken, ValueTask<TOut>> handlerAsync, ExecutorOptions options, IEnumerable<Type> sentMessageTypes, IEnumerable<Type> outputTypes, bool declareCrossRunShareable)`
- `Microsoft.Agents.AI.Workflows.InProcessExecution`
  - `.RunAsync<TInput>(Workflow workflow, TInput input, string sessionId, CancellationToken ct)` → `Run`
- `Microsoft.Agents.AI.Workflows.WorkflowHostingExtensions`
  - `.AsAIAgent(Workflow workflow, string id, string name, string description, IWorkflowExecutionEnvironment env, bool includeExceptionDetails, bool includeWorkflowOutputsInResponse)` → `AIAgent` (used only if the slice wants the workflow itself as an `AIAgent`; the plan uses `InProcessExecution.RunAsync` directly).

### `Microsoft.Agents.AI.GitHub.Copilot` 1.17.0

Public surface:

- `GitHub.Copilot.CopilotClientExtensions.AsAIAgent(CopilotClient client, SessionConfig sessionConfig, bool ownsClient, string id, string name, string description)` — static extension; returns `AIAgent`. This is the "`AsAIAgent`" the prompt names.
- `GitHub.Copilot.CopilotClientExtensions.AsAIAgent(CopilotClient client, bool ownsClient, string id, string name, string description, IList<AITool> tools, string instructions)` — simpler overload without an explicit `SessionConfig`.
- `Microsoft.Agents.AI.GitHub.Copilot.GitHubCopilotAgent` — the concrete agent type returned by `AsAIAgent`. Has `.CreateSessionAsync(string sessionId)` → `ValueTask<GitHubCopilotAgentSession>`. Its constructors take either `(CopilotClient, SessionConfig, bool ownsClient, string id, ..., JsonSerializerOptions, ILoggerFactory)` or `(CopilotClient, bool ownsClient, string id, ..., IList<AITool> tools, string instructions, JsonSerializerOptions, ILoggerFactory)`.

The MAF integration lives in the `GitHub.Copilot` namespace by design (the extension `AsAIAgent` extends `CopilotClient`, so it is placed next to that type).

**Per-turn session.** A `GitHubCopilotAgent` can be constructed per scope (per turn) with a fresh `SessionConfig { SessionId = Guid.NewGuid().ToString(), Model = <haiku-id> }`. Agents are `IAsyncDisposable`; the DI scope's dispose releases the session. The underlying `CopilotClient` is **shared** (singleton); only the agent wrapper is per-turn.

**Verdict schema.** The critic MUST verify, at `/speckit-implement` time, which of two paths the pinned version supports:

- Path A (preferred): `agent.RunAsync(prompt, session: null, new ChatClientAgentRunOptions(new ChatOptions { ResponseFormat = ChatResponseFormat.ForJsonSchema(schema, "CriticVerdict") }), ct)` — same pattern the main agent uses for `MovieListResponse`. T004 verified: `AIAgent.RunAsync` returns `Task<AgentResponse>` and its second parameter name is `session` (not `thread`). If `GitHubCopilotAgent.RunAsync` honours `ChatClientAgentRunOptions.ChatOptions.ResponseFormat`, this returns JSON that deserializes into `CriticVerdict`.
- Path B (fallback): plain prompt asking for JSON `{ "verdict": "supported"|"unsupported", "reason": "..." }`. Parse with `System.Text.Json.JsonSerializer.Deserialize<CriticVerdict>` wrapped in try/catch. On malformed output → critic `error`, fact kept.

Research probe during `/speckit-implement`: send one message to the critic agent with Path A's `ChatResponseFormat` set. If the response is well-formed JSON for the schema, use Path A. Otherwise fall back to Path B and record the observation in `plan.md`. Either way, the critic's **parse step** is inside the `CriticStep` try/catch, so malformed output never fails the turn.

### `GitHub.Copilot.SDK` 1.0.34

Public surface used by the slice:

- `GitHub.Copilot.CopilotClient`
  - `.ctor(CopilotClientOptions options)`
  - `.StartAsync(CancellationToken ct)` → `Task`
  - `.ListModelsAsync(CancellationToken ct)` → `Task<...>` (list of model descriptors; called by `CopilotClientSupervisor` lazily on the first critic invocation, and once offline at implementation time to record the exact Haiku 5.5 model id in `plan.md`).
  - `.CreateSessionAsync(SessionConfig config, CancellationToken ct)` — not called directly by the slice; the MAF integration wraps this.
  - `.Dispose()` / `.DisposeAsync()` for shutdown.
- `GitHub.Copilot.CopilotClientOptions`
  - `.GitHubToken` (string) — fine-grained GitHub token (Copilot Requests permission).
  - `.UseLoggedInUser` (nullable bool) — set `false` to disable the SDK's own logged-in user lookup. The prompt binds us to this.
  - `.Logger` (ILogger) — injected ILogger for SDK diagnostics.
  - `.Connection` (`RuntimeConnection`) — default `null` means `RuntimeConnection.ForStdio()` using the bundled Copilot CLI (see below).
- `GitHub.Copilot.SessionConfig`
  - `.SessionId` (string) — generated per turn.
  - `.Name` (string).
  - The `.Model` field is set on each `SessionConfig` instance; the critic uses Claude Haiku 5.5 (exact model id confirmed at implementation time via `ListModelsAsync`).
- `GitHub.Copilot.AgentModelPolicy` (value type) — used by the SDK to describe model constraints; not written by the slice but observed in the type map.

### Bundled runtime (critical for the Dockerfile question)

The SDK's `build/GitHub.Copilot.SDK.targets` runs at build time (`BeforeTargets="BeforeBuild"`) and:

1. Determines a portable RID (`win-x64`, `linux-x64`, `linux-musl-x64`, `osx-x64`, `osx-arm64` + `-arm64` variants) from `RuntimeIdentifier` or the SDK host.
2. Downloads `github-copilot-<version>-<platform>.tgz` from `github.com/github/copilot-cli/releases/download` (public; unauthenticated).
3. Verifies the archive against the release's `SHA256SUMS.txt`.
4. Extracts `copilot`/`copilot-runtime` (platform-specific) and `runtime.node` / `libcopilot_runtime.so` into the build output.
5. Marks them for copy into the `publish` directory, so `docker build ... -f MovieTracker.Api/Dockerfile` already carries them into the final `base` stage via `COPY --from=publish /app/publish .`.

The runtime stage (`mcr.microsoft.com/dotnet/aspnet:10.0` = Debian 12 slim, glibc 2.36+) runs `copilot-runtime` as a child process over stdio and the SDK loads `libcopilot_runtime.so` when configured for in-process mode. Stock Debian 12 slim already ships the shared libraries the native prebuilds need (`libc`, `libgcc_s`, `libstdc++6`, `ld-linux`, `libpthread`); no `apt-get install` needed.

The SDK README (`README.md` inside the package) confirms: "The package downloads the pinned Copilot CLI runtime for the build RID from the matching `github/copilot-cli` GitHub release and verifies the archive against that release's `SHA256SUMS.txt`." No additional runtime installation is required by the consumer.

**Decision: no Dockerfile change.** Verification at `/speckit-implement` time: build the image, run it, exercise a critic call; if any native-library error surfaces, add the minimum `apt-get install` to the `base` stage and update `plan.md` before continuing.

## 2. Workflow shape selection

The spec requires two conditional stops:

- Stop after the resolver when `outcome == ambiguous`.
- Run the critic only when a funny fact exists.

Shapes considered:

| Shape | Fit | Decision |
|---|---|---|
| `AgentWorkflowBuilder.BuildSequential([resolver, main, critic])` | No conditionals in sequential mode; every agent runs every turn. The resolver would have to emit a sentinel the main agent recognises, and the main agent would have to be taught to ignore it on ambiguous — both touch the main agent's prompt. | Rejected. |
| `HandoffWorkflowBuilder` | Handoffs model "pick next agent", but the slice's state (resolver outcome, funny fact, verdict) flows through all stages and the critic is explicitly input-driven, not a handoff target. | Rejected. |
| `WorkflowBuilder` with three `FunctionExecutor`s and conditional edges | Expresses both conditions as workflow edges. Each executor is a small shim over `agent.RunAsync` plus the per-step span. The main agent's internal behavior is untouched. | **Accepted.** |

Chosen edges (see plan.md § Owner-Approval 4):

- `ResolverStep` → `MainAgentStep` conditional on `state.ResolverOutcome.Kind ∈ { "resolved", "none", "error" }` (the `error` arm uses the planning-recorded fallback — fall through as `none` with no extra context).
- `MainAgentStep` → `CriticStep` conditional on `state.FunnyFactWhenAvailable != null`.
- No edges lead to a separate "output" node. Instead, each executor can produce a final `TurnResult` as output. `WorkflowBuilder.WithOutputFrom(resolverStep, mainAgentStep, criticStep)` marks all three as output sources. On a run, whichever terminal executor fires last emits the `TurnResult` and the forward edges to downstream executors simply do not fire (their conditions are false).

In-executor error recovery (critical for fail-safety):

- `ResolverStep` wraps `resolverAgent.RunAsync` in try/catch. On exception it emits `state with { ResolverResult = new ResolverOutcome("error", null, null, null, null) }`, which still satisfies the forward edge's condition and flows to the main agent.
- `CriticStep` wraps `criticAgent.RunAsync` and the JSON verdict parse in try/catch. On exception it emits `TurnResult` with `CriticOutcome = "error"` and `FunnyFact = state.FunnyFactWhenAvailable?.Fact`.

The workflow's `TurnResult` output carries the final `AssistantChatMessage?` (or the clarifying question text), the final `FunnyFact?`, and per-step outcomes for telemetry.

## 3. Claude Haiku 5.5 model id

The exact model id for Claude Haiku 5.5 on the Copilot SDK varies by plan. Two separate verifications are involved:

- **Implementation-time check** (one-off, during `/speckit-implement`): the implementer runs `client.ListModelsAsync(ct)` in a scratch call with the owner's token, confirms Claude Haiku 5.5 is present, and records the exact model id in `plan.md` under a new "Resolved model id" heading. If the list returns successfully and does not include Claude Haiku 5.5, the implementer stops and asks the owner (per FR-008).
- **Runtime initialization** (per-process, on first critic invocation): the `CopilotClientSupervisor` resolves the model id lazily on the first turn that reaches `CriticStep`, so startup never blocks on Copilot. The runtime resolution uses the exact model id recorded in `plan.md` from the implementation-time check; `ListModelsAsync` is called again at runtime only as a safety check in case the model id drifted between implement time and deploy time. Any failure here is a critic `error` (fact kept, turn succeeds).

The slice does not treat the model id as a compile-time string literal — it comes from the recorded plan value, read on `CopilotClientSupervisor`'s lazy init path.

## 4. Resolver tool list

Per spec FR-001 the resolver reuses tools only from the existing `MovieTracker.Api/Tools/TmdbTools.cs`. Candidate tools:

| Tool | Resolver uses it? | Why |
|---|---|---|
| `SearchMovies(movieTitle, releaseYear)` | Yes | Primary disambiguation call. |
| `SearchForPeople(personName)` | Yes | Used to decide `none` when the user named a person, not a film. |
| `DescribeMovie(movieId)` | No | The resolver doesn't need full details; `SearchMovies` returns enough to disambiguate. |
| `GetPersonMovieCredits` | No | Not needed to classify `resolved`/`ambiguous`/`none`. |
| `DiscoverMovies` | No | Discovery is the main agent's job. |
| `SearchKeywords` | No | Not relevant to title resolution. |
| `GetGenresList` | No | Not relevant. |
| `GetMovieTrailers` | No | Not relevant. |

Resolver's tool list: `[SearchMovies, SearchForPeople]`. The resolver's system prompt instructs it to use `SearchMovies` first when the user names a specific film; use `SearchForPeople` only to confirm `none` when the user named a person. No new tool is added in this slice.

## 5. Why keyed-service registration for resolver and critic

The existing DI container registers one `AIAgent` (the main agent) in `MovieAgent.AddMovieAgent`. Adding two more `AIAgent`s as plain `services.AddScoped<AIAgent>` would create an ambiguous resolution. The slice uses keyed services:

```csharp
services.AddKeyedScoped<AIAgent>("resolver", (sp, _) => ...);
services.AddKeyedSingleton<AIAgent>("critic", (sp, _) => ...);
```

`ChatPipeline` resolves them via `[FromKeyedServices("resolver")]` / `[FromKeyedServices("critic")]` constructor parameters (or `IServiceProvider.GetRequiredKeyedService<AIAgent>(...)`). The main agent stays registered as the default (unkeyed) `AIAgent` so no existing resolution breaks.

## 6. Resolver structured output schema

Microsoft.Extensions.AI's `ChatResponseFormat.ForJsonSchema` is already used by the main agent for `MovieListResponse`. The resolver uses the same pattern with a schema derived from `ResolverOutcome`:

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

The resolver's prompt names the three outcomes by condition (see plan.md § Decisions C — resolver description), and leaves the choice to the LLM. The pipeline validates after parsing: on `resolved`, require `title`, `releaseYear`, `tmdbId`; on `ambiguous`, require `clarifyingQuestion`; on `none`, require no extra fields. A validation failure is treated as resolver `error` (per § Decisions A).

## 7. Alternatives considered

- **Running the critic as the main agent on every turn (not just when a funny fact exists)**: rejected by the prompt's "critic agent (Copilot SDK, Claude Haiku 5.5), only when a funny fact was generated".
- **Rejecting Claude Haiku 5.5 and using whatever default the Copilot plan ships**: rejected by the prompt ("Model: Claude Haiku 5.5. ... if it is not available ... stop and ask").
- **Building the critic with a hand-rolled `IChatClient` (bypassing `AsAIAgent`)**: rejected by the prompt ("Wrap the Copilot client as a MAF agent (`AsAIAgent`)").
- **Running `CopilotClient` per request**: rejected because `StartAsync` spawns a long-running subprocess; one singleton client holds that process and multiplexes sessions.

## 8. Known risks

- **Copilot model availability**: if Claude Haiku 5.5 is not on the owner's Copilot Pro plan, the slice stops at implement time and asks (per FR-008). The eval cannot run until that is resolved.
- **Container-app build downloading from github.com**: the Dockerfile `build` stage needs network access to `github.com/github/copilot-cli/releases/download`. The existing GitHub Actions build should have outbound egress; if it does not, the slice would need `CopilotSkipCliDownload=true` + a pre-downloaded tarball. Verified on a local `docker build` at implement time; if blocked, the slice stops and asks.
- **CLI upgrade across package minor versions**: `GitHub.Copilot.SDK` 1.0.34's bundled Copilot CLI version is pinned in the package's `.props` file (`CopilotCliVersion`). Future SDK upgrades may require a different RID or different native shared libraries. The slice pins to 1.0.34 for this reason.
