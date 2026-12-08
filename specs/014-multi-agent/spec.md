# Feature Specification: Multi-Agent (Option B)

**Feature Branch**: `014-multi-agent`

**Created**: 2026-11-28

**Status**: Draft

**Input**: Owner prompt at `specs/014-multi-agent/prompt.md`.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Resolver disambiguates a title before the main agent runs (Priority: P1)

A user asks `Tell me about Dune.` A new resolver agent runs first inside `ChatPipeline`. Its only job on that turn is to decide whether the user named a specific movie. If the resolver finds a single movie it is confident the user meant, it passes the resolved title, release year and TMDb ID to the main agent as extra context for that turn, and the main agent answers as it does today. If the resolver thinks the user named a movie but cannot tell which film among multiple candidates, it returns a short clarifying question (naming the candidates with their years) and the pipeline returns that as the assistant message with an empty movie list; the main agent does not run. If the user's turn is anything else — a genre question, a plot question, a question about a person, or a general question — the resolver reports `none` and the main agent runs exactly as it does today. The resolver's judgment about which outcome to emit is the LLM's structured output; the spec does not fix a numeric threshold, a candidate-popularity rule or an "exactly-N-match" heuristic.

**Why this priority**: this is the whole point of the Option B slice. Every other change serves either the ambiguity path or the critic path.

**Independent Test**: on an `az login` session, run `dotnet run --project MovieTracker.Api` and call `POST /api/chat/{chatId}/ask/v2` three times: (a) `Tell me about Dune.` returns a clarifying question that names at least two Dune candidates with release years, and `Turn.Movies` is empty; (b) `Tell me about Inception.` returns the same shape of answer as `main` — plot, cast or details for Christopher Nolan's 2010 film; (c) `What are some good 90s sci-fi films?` returns the same shape of answer as `main` with a list of films.

**Acceptance Scenarios**:

1. **Given** a user turn names a movie title the resolver cannot uniquely resolve, **When** the pipeline runs, **Then** the pipeline returns the resolver's clarifying question as the assistant message (through the existing `/ask` and `/ask/v2` response shapes), the movie list is empty, and the main agent and critic do not run for that turn.
2. **Given** a user turn names a movie title the resolver resolves to a single film, **When** the pipeline runs, **Then** the main agent receives that title, release year and TMDb ID as extra turn context (in a form approved by the owner before implementation) and answers using its existing tools and prompt.
3. **Given** a user turn is about a genre, plot, person, or general topic (no specific movie), **When** the pipeline runs, **Then** the resolver reports `none`, the main agent runs with the user's turn unchanged, and the response uses the same response shape and status code as `main` for the same input (content is non-deterministic).
4. **Given** the resolver has access to tools, **When** the resolver is wired up, **Then** its only tools are the existing TMDb search tools in `MovieTracker.Api/Tools/TmdbTools.cs` that it needs to search for a movie title or disambiguate between candidates (including a person search if the resolver uses it to decide `none`); no new tool is added unless the owner is asked and approves first.

---

### User Story 2 - Critic drops unsupported funny facts without failing the turn (Priority: P1)

A user's turn produces a funny fact (the existing path through `ChatPlanner.GenerateEnhancedFunnyFactAsync`, which already builds the fact from a Wikipedia summary). After the main agent has answered, a critic agent runs on the GitHub Copilot harness (Copilot SDK, wrapped as a MAF agent) with Claude Haiku 5.5. It receives the funny fact and the Wikipedia summary it was generated from, and emits a structured verdict: `supported` keeps the fact, `unsupported` drops it (the session's `FunnyFact` becomes `null` for that turn). If the critic itself fails (expired token, network, timeout, model error, any exception), the fact is kept and a warning is logged. The answer never fails because of the critic.

**Why this priority**: the critic is the second observable turn-level change. It has to be fail-safe or it degrades every turn.

**Independent Test**: on an `az login` session with the `github-copilot-token` secret present, run `dotnet run --project MovieTracker.Api`. (a) Ask a question that produces a funny fact and verify that `FunnyFact` is one of: a string returned by the critic as `supported`; `null` when the critic marked it `unsupported`; or (if the critic errored) the generated string with a warning logged. (b) Temporarily blank the Copilot token in Key Vault (owner-side only, not from the automation), restart the app, repeat; the turn succeeds with `200 OK`, `FunnyFact` keeps its generated value (unreviewed), and a critic-error warning is logged.

**Acceptance Scenarios**:

1. **Given** a turn's funny fact is clearly supported by the Wikipedia summary, **When** the critic runs, **Then** the fact is kept on the session and the critic verdict `supported` is recorded (with a short reason) in the span for that turn.
2. **Given** a turn's funny fact is clearly not supported by the Wikipedia summary, **When** the critic runs, **Then** the fact is dropped (session `FunnyFact` becomes `null` for that turn) and the critic verdict `unsupported` is recorded (with a short reason) in the span for that turn.
3. **Given** the critic throws for any reason (token expired, network error, timeout, model error, serialization error), **When** the pipeline handles the failure, **Then** the fact is kept, the critic span records the outcome `error`, a warning is logged, and the HTTP response is `200` with the same shape as `main`.
4. **Given** a turn produced no funny fact (resolver was ambiguous, or `ChatPlanner.GenerateEnhancedFunnyFactAsync` returned `null`), **When** the pipeline runs, **Then** the critic does not run and no critic span is emitted.
5. **Given** `ChatPlanner.GenerateEnhancedFunnyFactAsync` previously returned only the fact text, **When** the critic needs the Wikipedia summary, **Then** `GenerateEnhancedFunnyFactAsync` returns both the fact and the summary it was generated from (signature and minimal method-body change only — no change to entity detection, confidence threshold, `NONE` handling, or the 100-character fact limit).

---

### User Story 3 - MAF workflow orchestrates the three agents (Priority: P1)

A reader of `ChatPipeline` sees that resolver, main agent and critic are wired together with the Microsoft Agent Framework (MAF) workflow API, not hand-written chaining. The workflow has one input (the user's turn plus the session) and three agent nodes with edges that stop after the resolver when the resolver outcome is `ambiguous`, and run the critic only when a funny fact exists for that turn. Learning the standard MAF orchestration is a goal of this slice. The exact workflow shape (sequential plus a conditional edge, versus a conditional router, versus another shape MAF supports in the installed package version) is owner-approved before implementation; the workflow is the simplest shape that supports those two conditions. `ChatPipeline` stays the only entry point the endpoints call; the funny fact keeps running in parallel with the agents as today.

**Why this priority**: the orchestration is the structural change that makes the slice coherent; adding agents without the workflow misses the learning goal called out in the prompt.

**Independent Test**: inspect `ChatPipeline` after the slice. The three agents are driven by a MAF workflow (not by hand-written `await`/`if` chains). The chosen workflow shape is documented in `plan.md` with a one-line rationale, and the `/speckit-implement` approval record in `plan.md` shows the owner agreed to that shape before code was written.

**Acceptance Scenarios**:

1. **Given** the slice lands, **When** `ChatPipeline` is read, **Then** the resolver, main agent and critic are composed through a MAF workflow API, and the orchestration decisions (stop after resolver when ambiguous; critic only when a funny fact exists) are expressed as workflow edges or workflow-level conditions, not as hand-written control flow around the agent calls.
2. **Given** the endpoints are read, **When** `ChatTurnEndpoints` is inspected, **Then** `ChatPipeline` remains the only entry point the endpoints call, and no endpoint reaches directly into any agent, workflow or critic client.
3. **Given** the funny fact runs today in parallel with the main agent, **When** the slice lands, **Then** the funny fact still starts in parallel with the agents (same parallel start and same failure handling as today), and only its result is consumed later by the critic step.

---

### User Story 4 - Telemetry shows each agent step as its own span (Priority: P2)

An operator looking at a turn in Application Insights sees three spans for the turn: a resolver span (outcome `resolved`, `ambiguous`, `none` or `error`), a main-agent span (unchanged from `main`), and a critic span (outcome `supported`, `unsupported` or `error`) that only appears when the critic ran. Token usage and cost are recorded for the resolver the same way they are recorded for the main agent today (token counts as span attributes, cost as a metric, both via the existing `UsageLogger` helpers). For the critic, only what the Copilot SDK exposes is recorded; nothing is estimated. The exact span hierarchy (sibling, child, or another shape) is a planning decision in `plan.md`.

**Why this priority**: without per-agent telemetry the slice is invisible in production and any regression reported by the eval cannot be diagnosed. One level below User Stories 1-3 because it rides on existing telemetry infrastructure.

**Independent Test**: on an `az login` session, send one resolved turn and one ambiguous turn and inspect the App Insights trace. The resolved turn shows a resolver (`resolved`) span and a main-agent span; the ambiguous turn shows only a resolver (`ambiguous`) span; a turn that produced a funny fact shows an additional critic span with `supported`, `unsupported` or `error`. The resolver span carries input and output token counts on the same attributes the main agent's span uses today, and resolver cost appears on the same cost metric the main agent already emits.

**Acceptance Scenarios**:

1. **Given** a turn runs end to end, **When** the trace is read, **Then** the resolver, main-agent and critic steps each appear as their own span (hierarchy as recorded in `plan.md`) with an outcome attribute on resolver and critic (`resolved` / `ambiguous` / `none` / `error` for the resolver; `supported` / `unsupported` / `error` for the critic).
2. **Given** the resolver ran, **When** telemetry is read, **Then** the resolver span carries input and output token counts on the same span-attribute names the main agent's span uses today, and resolver cost appears on the same cost metric the main agent emits today — both produced via the existing `UsageLogger` helpers.
3. **Given** the critic ran, **When** telemetry is read, **Then** only the fields the Copilot SDK exposes (token counts, cost, model id or whichever subset is exposed) are recorded; no estimated token count or dollar figure is written.
4. **Given** the critic did not run (no funny fact for that turn, or resolver was ambiguous), **When** the trace is read, **Then** no critic span is emitted.

---

### User Story 5 - `asksClarification` anchor check is graded in the eval harness (Priority: P2)

A maintainer runs `dotnet run --project MovieTracker.Evals`. Two new anchor cases — `Tell me about Dune.` and `Tell me about The Lion King.` — appear in the console table with a new check name `asksClarification` and are graded `PASS` or `FAIL` (not `SKIP` in the common case). The check passes when the assistant's answer asks which film the user means and mentions the release years of the two most popular TMDb matches for that exact title; the truth (the two years) is fetched from a TMDb title search at run time. Today, anchors are always graded as `listIncludes`; to carry the new check name, the anchor case file format is extended with the minimum change needed, and existing plot anchors (which still want `listIncludes`) keep working byte-for-byte unchanged.

**Why this priority**: the eval is the only automated proof that the resolver's ambiguity path actually asks a clarifying question with the right years; without it, the critic and resolver land blind. One level below the agent changes themselves because it is a measurement, not a product feature.

**Independent Test**: on an `az login` session with a working TMDb key, run `dotnet run --project MovieTracker.Evals`. The table shows two new rows `asksClarification-dune` and `asksClarification-lion-king` (or the equivalent ids chosen) with `PASS` or `FAIL` in the `result` column. The existing plot anchors (`plot-ship-sinks`, `plot-mob-family`) still run as `listIncludes` with no change to their behavior or reporting.

**Acceptance Scenarios**:

1. **Given** the harness runs with the two new anchors in place, **When** the resolver asks the user which film they mean and names the two most popular TMDb matches' years, **Then** `asksClarification-*` is graded `PASS` with reason `ok`.
2. **Given** the harness runs with the two new anchors in place, **When** the assistant answer does not ask which film is meant, or omits one or both of the two popular years, **Then** `asksClarification-*` is graded `FAIL` with a reason that names the missing element (missing clarifying intent, missing year, both).
3. **Given** TMDb returns fewer than two results for the title at run time, **When** the case is graded, **Then** it is `SKIP` with reason `not enough TMDb matches`, consistent with how the harness treats other no-truth-value cases today.
4. **Given** the anchor-case file format is extended, **When** the existing plot anchors are loaded, **Then** they are still graded as `listIncludes` with no change to their input JSON (the two plot cases on `main` continue to parse and grade identically); the extension is the minimum change needed to carry a check name on an anchor.
5. **Given** both options A (baseline) and B (this slice) have been run, **When** the per-check comparison is printed, **Then** `asksClarification` appears as a new row with no previous-side number (the reporter prints a dash for the previous column), and every other check still shows its previous versus current number as it does today.

---

### User Story 6 - Infrastructure and docs (Priority: P3)

A reader of `infrastructure/main.bicep` (and its referenced modules) sees the GitHub Copilot token wired through to the Container App exactly the way the existing secrets are wired — a Key Vault secret reference, a Container App secret, and an env-var mapping — so an owner-side `az deployment group create` would publish it. The automation does not deploy. `CLAUDE.md` adds the new config key to the "configuration keys" sentence and names the new agent folders (`Agents/` and `Chat/`) where they have changed; no other `CLAUDE.md` section is edited.

**Why this priority**: trailing wiring; required for a deployable slice but not for a working local run and not for the eval.

**Independent Test**: diff `infrastructure/` against `main`. The only changes are the Copilot token secret, Container App secret and env-var mapping (name and location consistent with the existing OpenAI, TMDb, OMDb entries in the same files). Diff `CLAUDE.md` against `main`. Only the `Agents/` and `Chat/` project-structure lines and the configuration-keys sentence have been changed.

**Acceptance Scenarios**:

1. **Given** the slice lands, **When** `infrastructure/main.bicep` and its referenced modules are inspected, **Then** the Copilot token is referenced from Key Vault, exposed as a Container App secret, and bound to the env var that the config key maps to, following the pattern of the existing secret entries.
2. **Given** the slice lands, **When** `CLAUDE.md` is diffed against `main`, **Then** only the `Agents/` and `Chat/` folder lines under Project Structure and the configuration-keys sentence have changed.
3. **Given** the automation runs, **When** the slice completes, **Then** no `az deployment` call was made; the only infra change is to source files under `infrastructure/`.

---

### Edge Cases

- The resolver returns `ambiguous`: the pipeline returns the clarifying question as the assistant message with an empty movie list through the existing `/ask` and `/ask/v2` shapes; the main agent and critic do not run. The session chat history records the clarifying question as the assistant turn so the follow-up turn has the context to disambiguate.
- The resolver returns `resolved` and the main agent runs: the hand-off (how resolved title, year and TMDb ID reach the main agent — short system message, user-role note, or another shape) is owner-approved before implementation and matches exactly what `plan.md` records.
- The resolver itself throws (network, TMDb rate limit, serialization): how the pipeline recovers (for example fall through to main agent as `none`, return a generic apology, retry) is a planning decision recorded in `plan.md`. The resolver span records outcome `error` when this happens.
- `ChatPlanner.GenerateEnhancedFunnyFactAsync` returns `null` (no entity detected or Wikipedia confidence below threshold): no funny fact is produced, and the critic does not run (no critic span emitted).
- The Copilot token is missing from configuration at app start: the app still starts and serves `/health`, a one-line warning is logged at startup, and the critic treats every call as outcome `error` (fact kept, warning logged, turn succeeds) — consistent with "the answer must never fail because of the critic".
- The Copilot client fails on every turn for an extended period: every turn succeeds (facts kept) and every critic span records `error`; the operator sees the pattern in telemetry.
- The Container App Linux base image lacks a runtime dependency the Copilot SDK needs: the Dockerfile change (if any) is proposed to the owner before implementation and matches what `plan.md` records. If no change is needed, `plan.md` says so explicitly.
- TMDb returns fewer than two matches for `Dune` or `The Lion King` at run time: the matching `asksClarification-*` case is `SKIP` with reason `not enough TMDb matches` (same no-truth-value shape the harness uses elsewhere), not `FAIL`.
- A successful MAF workflow run observes the critic step as "skipped" (no funny fact): the orchestration surfaces this as a normal workflow outcome, not an error, and no critic span is emitted.

## Requirements *(mandatory)*

### Functional Requirements

#### Resolver agent

- **FR-001**: A new MAF agent MUST be added under `MovieTracker.Api/Agents/`, wired to the same Foundry deployment and client setup `MovieAgent` uses today (`AzureOpenAIClient` with the same endpoint, api key and deployment name from configuration). The resolver's tool list MUST contain only the existing TMDb search tools in `MovieTracker.Api/Tools/TmdbTools.cs` that it needs to find a movie or person; no new tool MUST be added in this slice unless the owner is asked and approves first.
- **FR-002**: The resolver MUST return a structured output with exactly one of three mutually-exclusive outcomes, and the pipeline MUST route on that returned outcome (not on a numeric confidence threshold or a count of TMDb matches computed by the pipeline):
  - `resolved` — fields: `title`, `releaseYear`, `tmdbId`. The resolver chose this to say "the user named this specific film".
  - `ambiguous` — field: `clarifyingQuestion` — a short, user-facing question that names the candidate titles with their release years. The resolver chose this to say "the user named a film but more than one candidate fits".
  - `none` — no additional fields. The resolver chose this to say "the user did not name a specific film" (which covers genre, plot, person, and general questions).
  The resolver's system prompt (in `plan.md`) MUST describe each outcome by the condition above, in natural language, so the LLM picks one. The spec does NOT fix a popularity threshold, a candidate count, or an "exactly-N-match" rule.
- **FR-003**: When the resolver's structured output is `ambiguous`, the pipeline MUST return the resolver's `clarifyingQuestion` as the assistant message through the existing `/ask` and `/ask/v2` response shapes (same `FunnyFact`, same DTO envelope), with an empty movie list for `/ask/v2` (`Turn.Movies` is `new List<MovieViewModel>()`) and no new assistant movie list for `/ask`. The main agent and critic MUST NOT run on an ambiguous turn.
- **FR-004**: When the resolver's structured output is `resolved`, the main agent MUST receive the resolved `title`, `releaseYear` and `tmdbId` as extra turn context in a form that is owner-approved before implementation and recorded in `plan.md` (candidate forms: short extra system message prepended for that turn, short user-role context note prepended for that turn, or another shape proposed by `plan.md`). The resolved context MUST be scoped to that turn and MUST NOT mutate the chat session's system prompt or persist beyond the turn.
- **FR-005**: When the resolver's structured output is `none`, the main agent MUST run exactly as it does today — same input (the user's turn plus the session's reduced history), same prompt, same tools, same `ChatOptions`, same model and model parameters. The response MUST use the same response shapes (`ChatMessageResponse` / `ChatTurnResponse`) and the same status codes as `main`. Because the underlying model is non-deterministic, byte-for-byte content equality is NOT required.
- **FR-006**: The resolver's error handling is a planning decision recorded in `plan.md`. Whatever shape `plan.md` records (for example falling through to the main agent as `none`, returning a generic apology, or another shape), the resolver span's outcome MUST be recorded as `error` when it fires. This FR does not add a separate owner approval beyond the existing Spec Kit review of `plan.md`.

#### Critic agent

- **FR-007**: The project MUST add the packages `GitHub.Copilot.SDK` (stable) and `Microsoft.Agents.AI.GitHub.Copilot` (prerelease), at versions verified against the installed package list before implementation. The critic MUST be wrapped as a MAF agent via the installed package's `AsAIAgent`-equivalent, not via a hand-rolled `IChatClient`. The exact method name, extension class and package version MUST be recorded in `plan.md` once the packages are installed; if the API differs in the installed versions, `plan.md` MUST record the actual API and no code MUST be written from memory of older APIs.
- **FR-008**: The critic model MUST be Claude Haiku 5.5, with the exact model id confirmed from the Copilot SDK's model list at runtime or docs for the installed SDK version and recorded in `plan.md`. If Claude Haiku 5.5 is not available on the owner's Copilot Pro plan at implementation time, work MUST stop and the owner MUST be asked before proceeding.
- **FR-009**: Authentication to Copilot MUST use a fine-grained GitHub token with the Copilot Requests permission, retrieved from the Key Vault secret `github-copilot-token` (already created by the owner). `MovieTrackerKeyVaultSecretManager` MUST be extended with a mapping from `github-copilot-token` to a config key whose exact name is proposed to the owner in `plan.md` and approved before implementation. The token MUST be passed to the Copilot client explicitly, with the SDK's "logged-in user" / "signed-in user" auth path turned off.
- **FR-010**: `ChatPlanner.GenerateEnhancedFunnyFactAsync` MUST change its return type so it also returns the Wikipedia summary it generated the fact from. The method body MAY be changed only as needed to return that summary; no other `ChatPlanner` behavior MUST change, and the entity detection / confidence threshold / `NONE` handling / 100-character limit MUST be unchanged. The exact return shape (named record, tuple, or `out` parameter) MUST be recorded in `plan.md` but does not require a separate owner approval beyond the existing Spec Kit review of `plan.md`. The one call site in `ChatPipeline` MUST be updated to consume the new shape.
- **FR-011**: The critic MUST receive both the funny-fact text and the Wikipedia summary and MUST return a structured verdict with fields `verdict` (`supported` or `unsupported`) and `reason` (a short string for the log). The verdict record shape and prompt MUST be recorded in `plan.md`; this does not require a separate owner approval beyond the existing Spec Kit review of `plan.md`.
- **FR-012**: On `supported` the pipeline MUST keep the fact (session `FunnyFact` is set to the generated fact, same as today). On `unsupported` the pipeline MUST drop the fact (session `FunnyFact` becomes `null` for that turn, and the response field is `null`). On any critic error (missing or invalid Copilot token, expired token, network, timeout, model error, serialization error, workflow error, any exception) the pipeline MUST keep the fact, log a warning, and record critic outcome `error`. The HTTP turn MUST never fail because of the critic for any reason.
- **FR-013**: The critic MUST run on every turn that produced a funny fact. The critic MUST NOT run on turns with no funny fact (resolver `ambiguous`, or `GenerateEnhancedFunnyFactAsync` returned `null`), and in those cases no critic span MUST be emitted.
- **FR-014**: The Container App Linux base image's runtime compatibility with the Copilot SDK MUST be confirmed before the Dockerfile is edited. If a Dockerfile change is needed, the change MUST be proposed to the owner in `plan.md` and approved before implementation. If no Dockerfile change is needed, `plan.md` MUST state so explicitly and the Dockerfile MUST NOT be edited in this slice.

#### Orchestration with MAF workflows

- **FR-015**: Resolver, main agent and critic MUST be wired together using the MAF workflow API (sequential edges, conditional edges, or another MAF-supported shape), not hand-written `await`/`if` chains around the agent calls. The exact workflow shape (sequential plus a conditional edge, versus a conditional router, versus another MAF-supported shape in the installed `Microsoft.Agents.AI` version) MUST be proposed to the owner in `plan.md` and approved before implementation.
- **FR-016**: The workflow MUST support two conditions: (a) stop after the resolver when the resolver outcome is `ambiguous`, so neither the main agent nor the critic runs; (b) run the critic only when a funny fact exists for that turn. Both conditions MUST be expressed in the workflow (edges or workflow-level predicates), not in hand-written orchestration code around the workflow.
- **FR-017**: `ChatPipeline` MUST remain the only entry point `ChatTurnEndpoints` calls. No endpoint MUST reach directly into any agent, workflow or critic client.
- **FR-018**: The funny fact MUST continue to start in parallel with the agents as it does today (same `Task` start point, same failure handling — if the funny fact itself throws, the warning `Funny fact generation failed; answering without one` MUST still be logged and the turn MUST still succeed). Only the result of the funny-fact task MUST feed the critic step.

#### Telemetry

- **FR-019**: Each agent step MUST be visible as its own span in telemetry: a resolver span, a main-agent span (the span the main agent already emits today), and a critic span. The resolver span MUST carry an `outcome` attribute with one of `resolved`, `ambiguous`, `none` or `error`; the critic span MUST carry an `outcome` attribute with one of `supported`, `unsupported` or `error`. The main-agent span is unchanged from `main` (no new attributes are added to it). The span hierarchy (sibling, child, or another arrangement) is a planning decision recorded in `plan.md`.
- **FR-020**: Resolver token usage and cost MUST be recorded via the existing `UsageLogger` helpers, in the same form the main-agent telemetry uses today: token counts as span attributes on the resolver span, and cost as the existing cost metric (no change to `UsageLogger`'s shape).
- **FR-021**: The critic span MUST record only what the Copilot SDK exposes (token counts, cost, model id, or whichever subset is exposed); nothing MUST be estimated. Which fields the SDK exposes at the pinned version MUST be recorded in `plan.md`.
- **FR-022**: When the critic does not run (no funny fact, or resolver `ambiguous`) no critic span MUST be emitted; when the main agent does not run (resolver `ambiguous`) no main-agent span MUST be emitted.

#### Eval: `asksClarification` anchors

- **FR-023**: A new eval check `asksClarification` MUST be added under `MovieTracker.Evals/Checks/`. It MUST pass when the assistant's answer both (a) asks the user which film they mean (the exact phrasing or detection heuristic is declared in `plan.md` — candidate forms: a phrase set like "which one", "which <title>"; a question-mark presence check combined with candidate-title overlap; another heuristic proposed in `plan.md`) and (b) mentions both of the release years of the two most popular TMDb matches for that title. Failing either (a) or (b) MUST return `FAIL` with a reason that names the missing element.
- **FR-024**: Two new hand-written anchor cases MUST be added to `MovieTracker.Evals/eval-movie-cases.json`: `Tell me about Dune.` and `Tell me about The Lion King.`, each with check name `asksClarification`. Their truth values (the two release years for each title) MUST be fetched at run time from a TMDb title search (`/search/movie?query=<title>`) using the first two results ordered by TMDb popularity, i.e. the same shape of truth fetch the harness already uses for other checks.
- **FR-025**: The existing anchor-case JSON shape (`{ id, question, expected: [string, ...] }`) MUST be extended with the minimum change needed to carry a check name on an anchor. The two existing plot-anchor cases (`plot-ship-sinks`, `plot-mob-family`) MUST continue to parse and grade as `listIncludes` byte-for-byte unchanged (their JSON object MUST remain valid, their grading MUST be unchanged, their rows MUST appear in the same order under the same check name). The exact schema extension (an optional `check` field defaulting to `listIncludes`, or an equivalent minimal extension) MUST be recorded in `plan.md`; this does not require a separate owner approval beyond the existing Spec Kit review of `plan.md`.
- **FR-026**: When TMDb returns fewer than two results for one of the new anchors at run time, the case MUST be graded `SKIP` with a reason like `not enough TMDb matches`, consistent with how the harness treats no-truth-value cases today; it MUST NOT fail the run and MUST NOT be `FAIL`.
- **FR-027**: In the per-check comparison output, `asksClarification` MUST appear as a new row whose previous-side column is a dash (the existing reporter already prints `-` for check rows absent from the previous run). No existing check's row MUST be removed, renamed or reordered.

#### Infrastructure and docs

- **FR-028**: `infrastructure/` MUST be updated so the Copilot token reaches the Container App through a Key Vault-referenced secret and an env var — the same wiring the existing OpenAI, TMDb and OMDb entries use. The automation MUST NOT run `az deployment` in this slice; only the source files MUST be edited.
- **FR-029**: `CLAUDE.md` MUST update the Project Structure lines for `Agents/` (naming the new resolver agent alongside `MovieAgent`) and `Chat/` (naming any new critic/workflow collaborator introduced), and MUST add the new config key for the Copilot token to the configuration-keys sentence. No other `CLAUDE.md` section MUST be edited.

#### Boundaries and style

- **FR-030**: URLs, request and response shapes and HTTP status codes MUST be unchanged. `GET /api/chat/start`, `POST /api/chat/{chatId}/ask`, `POST /api/chat/{chatId}/ask/v2` MUST keep their paths, span names, route names, and `ChatMessageResponse` / `ChatTurnResponse` / error-body shapes exactly as on `main`.
- **FR-031**: The main agent's prompt, tools and response format MUST NOT change. `MovieAgent.AddMovieAgent` MUST stay wired to the same tools (`TmdbTools`, `DateTimeTools`, `ChatPlanner.CreateTools()`), the same `ChatClientAgentOptions.Name = "MovieTracker.Api"`, the same `ChatOptions.Tools` composition, and the `MovieListResponse` structured output format MUST still be applied for user turns that reach the main agent.
- **FR-032**: No feature switches or config values MUST be added to turn the resolver, workflow or critic on or off. The three agents and the workflow MUST always run in the pipeline, subject only to the scoped conditions defined by FR-003 (ambiguous-stop), FR-006 (resolver-error recovery as planned in `plan.md`), FR-013 (critic only when a funny fact exists), FR-016 (workflow edges), and FR-022 (span emission).
- **FR-033**: No new HTTP endpoints MUST be added; no response-shape change MUST be made; no `funnyFactGrounded` or similar eval check MUST be added. Out-of-scope items (critic on the whole answer, a grounding check, a number check against tool data, critic caching) MUST NOT be implemented.
- **FR-034**: No code comments MUST be added. Changed code MUST follow the project style: explicit types (never `var`), braces on every `if`, private fields plain camelCase (no leading underscore), one type per file, file-scoped namespaces matching the folder.
- **FR-035**: Every MAF (Microsoft Agent Framework) and Copilot SDK API MUST be verified against the installed package versions before being called. No code MUST be written from memory of older APIs; where an API name or shape differs from expectation, the actual API MUST be used and `plan.md` MUST record the version and the method used.
- **FR-036**: The only paths changed by this slice MUST be: `MovieTracker.Api/Agents/` (new resolver agent, edits to `MovieAgent.cs` only where needed to share the Foundry client registration), `MovieTracker.Api/Chat/` (`ChatPipeline` and any split-out critic/workflow collaborator), `MovieTracker.Api/Models/` (new records for the resolver outcome, critic verdict, and the extended funny-fact result — one type per file; no edit to existing model files unless strictly needed), `MovieTracker.Api/Tools/ChatPlanner.cs` (return-shape and method-body change of `GenerateEnhancedFunnyFactAsync` only; no behavior change elsewhere in the file), `MovieTracker.Api/Telemetry/` (new resolver/critic spans), `MovieTracker.Api/Azure/MovieTrackerKeyVaultSecretManager.cs` (one new mapping), `MovieTracker.Api/Program.cs` (to wire the new agents and critic configuration through DI, if the plan places registration there), `MovieTracker.Api/MovieTracker.Api.csproj` (two new package references), `MovieTracker.Api/Dockerfile` (only if FR-014 approves a change), `MovieTracker.Evals/Checks/` (new `asksClarification` check), `MovieTracker.Evals/Cases/` (anchor-case loader extension and any new truth-fetch helper), `MovieTracker.Evals/EvalRunner.cs` (to dispatch anchor cases to the check named on the anchor rather than hard-coding `listIncludes`), `MovieTracker.Evals/Agent/EvalItemBuilder.cs` (only if needed to carry the anchor's check name through), `MovieTracker.Evals/Tmdb/` (if a new title-search helper is needed), `MovieTracker.Evals/eval-movie-cases.json` (two new anchors), `infrastructure/` (Copilot token secret and env-var wiring), `CLAUDE.md` (only the three lines in FR-029), `README.md` (owner-approved Phase-3 follow-up: Mermaid chat-turn-flow diagram, API Endpoints table refresh, Architecture box's model-name update, Key Vault secrets section expansion, and the new `GitHubCopilot:Token` config-keys row), and files under `specs/014-multi-agent/`. `.gitignore` MUST NOT be edited. Specs `001` through `013` MUST NOT be edited.
- **FR-037**: `dotnet build movie-tracker-api.slnx` MUST succeed with no new warnings compared with `main`.

### Out of Scope (binding)

- A number check against tool data, a grounding check, a critic on the whole answer (not only the funny fact), critic caching.
- Feature switches or configuration values to turn the resolver, workflow or critic on or off.
- Any change to the main agent's prompt, tools, response format, model, or model parameters beyond what FR-004 requires (per-turn resolved context).
- New HTTP endpoints, response-shape changes, a `funnyFactGrounded` eval check, or any other eval check beyond `asksClarification`.
- Any change to existing eval checks' grading logic, their question templates, their truth-fetch sources, or the reporter.
- `az deployment` runs from the automation; the owner deploys after merge.
- Edits to `.gitignore`, to specs `001` through `013`, or to docs outside the three `CLAUDE.md` lines in FR-029.
- Commits, pushes and PRs from the automation. The owner commits and ships.

### Key Entities

- **Resolver agent**: a MAF `AIAgent` on the same Foundry deployment as `MovieAgent`, with a tool list drawn from the existing `TmdbTools`, that returns one of three structured outcomes (`resolved` / `ambiguous` / `none`) for a user turn.
- **Resolver outcome**: a tagged record carrying either `{ title, releaseYear, tmdbId }` (resolved), or `{ clarifyingQuestion }` (ambiguous), or nothing (none). The exact C# shape (record, discriminated union, three-field nullable record) is proposed in `plan.md`.
- **Critic agent**: a MAF `AIAgent` built from the GitHub Copilot SDK client (via the `Microsoft.Agents.AI.GitHub.Copilot` integration), configured to Claude Haiku 5.5 via a fine-grained GitHub token loaded from Key Vault.
- **Critic verdict**: a structured `{ verdict, reason }` record where `verdict` is `supported` or `unsupported` and `reason` is a short string used only in logs and telemetry.
- **Agent workflow**: a MAF-workflow composition of resolver, main agent and critic, with edges that express "stop after resolver when ambiguous" and "run critic only when funny fact exists". The concrete workflow builder, node and edge APIs come from `Microsoft.Agents.AI`'s workflow namespace at the installed version.
- **Funny-fact result**: the return value of `ChatPlanner.GenerateEnhancedFunnyFactAsync`, extended in this slice to carry both the fact text and the Wikipedia summary it was generated from (exact shape in `plan.md`).
- **`asksClarification` check**: a new `IEvalCheck` implementation that inspects the assistant text for a clarifying intent and for mentions of two expected release years (truth values), fetched at run time from TMDb search.
- **Anchor-case format extension**: the smallest JSON-shape extension of `eval-movie-cases.json` that lets an anchor carry a check name while keeping the two existing `listIncludes` anchors byte-for-byte parseable and unchanged.
- **Copilot-token config key**: a new `IConfiguration` key, mapped from the Key Vault secret `github-copilot-token` in `MovieTrackerKeyVaultSecretManager`, and surfaced to the Container App via an env-var binding. Exact key name proposed in `plan.md`.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: `dotnet build movie-tracker-api.slnx` succeeds with zero new warnings compared with `main`.
- **SC-002**: On a live run against the deployed stack (or an `az login` session), `POST /api/chat/{chatId}/ask/v2` with `Tell me about Dune.` returns a `200` response whose `Turn.Content` asks which film the user means and names at least two distinct Dune release years, and whose `Turn.Movies` list is empty.
- **SC-003**: On the same session, `POST /api/chat/{chatId}/ask/v2` with `Tell me about Inception.` returns the same shape of response as `main` for the same input — a non-empty `Turn.Content` and (where `main` returns them) a `Turn.Movies` list that includes Christopher Nolan's 2010 Inception. The response is produced by the main agent, which received the resolved title, year and TMDb ID as per-turn context.
- **SC-004**: On the same session, `POST /api/chat/{chatId}/ask/v2` with `What are some good 90s sci-fi films?` returns the same shape of response as `main` for the same input — a non-empty `Turn.Content` and (where `main` returns them) a non-empty `Turn.Movies` list of 90s sci-fi. The response is produced by the main agent on resolver outcome `none`.
- **SC-005**: Across the full eval run, every funny fact in the returned responses either (a) was returned by the critic as `supported`, (b) was dropped by the critic (`null`) as `unsupported`, (c) was not generated at all (`null` from `GenerateEnhancedFunnyFactAsync`), or (d) was kept after a critic `error` (unreviewed, with a warning logged). No turn in the eval run is observed to fail HTTP-wise because of a critic error for any reason (including a missing Copilot token).
- **SC-006**: In the eval table, `asksClarification-dune` and `asksClarification-lion-king` (or their equivalent ids) each show `PASS`, `FAIL` or `SKIP (not enough TMDb matches)` — never a general eval harness error; the two existing plot anchors still show `PASS`/`FAIL` under `listIncludes` as they do today.
- **SC-007**: In the per-check comparison between Option A (baseline from step 1) and Option B (this slice from step 5): the `asksClarification` row is new and has no previous-side number; any drop in `funnyFactNotEmpty` is reported as expected (critic dropped unsupported facts) with the dropped facts and the critic's reasons. If any other check drops, the eval is rerun once; if it still drops on the rerun, the cause is found in the diff before the drop is reported.
- **SC-008**: In the App Insights trace of a resolved turn, three spans are observable for the turn (hierarchy as recorded in `plan.md`): resolver (`outcome=resolved`), main agent (existing span), critic (`outcome=supported` or `outcome=unsupported` or `outcome=error`, only if a funny fact existed). The resolver span records input/output token counts and its cost appears on the existing cost metric; the critic span records only what the Copilot SDK exposes.
- **SC-009**: Files changed by this slice live only inside the paths listed in FR-036. `.gitignore`, specs `001` through `013`, infrastructure outside the Copilot token wiring, and every project file not listed in FR-036 are unchanged.
- **SC-010**: No commit, push or PR is produced by the automation. The owner commits and ships.

## Assumptions

- `AzureOpenAIClient` with the same endpoint, api key and deployment name powers both the resolver and the main agent. Adding one more `AIAgent` built from the shared `IChatClient` does not alter the main agent's wiring, prompt, tools or `ChatOptions`.
- `ChatPlanner.GenerateEnhancedFunnyFactAsync` is the sole funny-fact entry point today, and changing its return shape (with the minimal method-body change needed to produce that shape) is enough to carry the Wikipedia summary to the critic (no other `ChatPlanner` methods consume its return).
- The GitHub Copilot SDK's bundled runtime is compatible with the Container App's existing Linux base image, or a minor Dockerfile change (owner-approved, per FR-014) makes it so. If the compatibility check in `plan.md` finds a larger change is needed, work stops and the owner is asked before the Dockerfile is edited.
- Claude Haiku 5.5 is available on the owner's GitHub Copilot Pro plan via the Copilot SDK's model list at implementation time. If it is not, work stops and the owner is asked.
- The two anchor titles `Dune` and `The Lion King` each return at least two reasonably popular movies from TMDb's `/search/movie?query=<title>` endpoint on the implementation and eval dates. When they do not, the matching case is `SKIP (not enough TMDb matches)` rather than `FAIL`, consistent with the harness's existing no-truth-value behavior.
- The MAF workflow API in `Microsoft.Agents.AI` 1.17.0 supports the chosen workflow shape (sequential plus one conditional edge, or a conditional router) at the installed version. If the API differs from expectation, `plan.md` records the actual API and no code is written from memory.
- The resolver's hand-off form (short per-turn system message, user-role note, or another shape) is owner-approved before `/speckit-implement` and recorded in `plan.md`. Whatever shape the owner approves, it stays scoped to that single turn and does not mutate the stored chat history's system prompt.
- The four owner-approval gates for this slice are the ones named in `prompt.md`: the resolver hand-off form, the Copilot-token config key name, the Dockerfile change (if any), and the MAF workflow shape. Other design decisions that `plan.md` records (critic verdict record, anchor-case JSON extension, resolver error recovery, `GenerateEnhancedFunnyFactAsync` return shape, span hierarchy) go through the existing Spec Kit review of `plan.md` and do not require a separate approval step.
- Codex cross-review runs after each Spec Kit stage (`specify`, `plan`, `tasks`, `implement`) per the constitution's Development Workflow, up to 5 rounds per stage per the owner prompt (the project constitution allows 6; the owner prompt tightens that to 5 for this slice).
- The owner commits and ships. The automation does not commit, push, or open a PR in this slice.
