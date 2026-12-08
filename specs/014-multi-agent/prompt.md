# 014 Multi-Agent (Option B): Spec Kit Prompt

Run in Claude CLI from `C:\projects\dev\movie-tracker-api`. Start on `main` (with `013-chat-pipeline` merged); step 0 creates the branch `014-multi-agent`.
Goal: turn the single-agent chat turn into three agents inside `ChatPipeline`: a resolver and the main agent on the Microsoft Foundry model, and a critic on the GitHub Copilot harness (Copilot SDK). Measure the result against the single-agent score with `MovieTracker.Evals`.
Same URLs, same request and response shapes, same status codes.

---

## Rules

- Follow `.specify/memory/constitution.md` and `CLAUDE.md` exactly. Use the Spec Kit flow (specify, plan, tasks, implement).
- Git only for step 0 (sync `main`, create the branch), run from Windows. No commit, no push, no PR. The owner commits.
- Do not touch `.gitignore`.
- Temp files only in `C:\projects\temp`. Delete them when done.
- Code style: explicit types (never `var`), braces on every `if`, no code comments, private fields plain camelCase (no `_`), one type per file, file-scoped namespaces that match the folder.
- Do not add anything not listed in Scope. Name any extra idea in one line and ask.
- Leave specs `001` to `013` unchanged.
- Verify every MAF (Microsoft Agent Framework) and Copilot SDK API against the package versions you install. Do not write code from memory of older APIs.

## Flow per turn

```text
user question
  -> 1. Resolver agent (MAF, Foundry gpt-5-4-mini)
        resolved   -> pass "the user means <title> (<year>), TMDb ID <id>" to the main agent
        ambiguous  -> return a clarifying question as the answer; stop here
        none       -> (genre, plot, person or general question) main agent runs as today
  -> 2. Main agent (existing MovieAgent, unchanged tools and prompt)
  -> 3. Critic agent (Copilot SDK, Claude Haiku 5.5), only when a funny fact was generated
        reviews the funny fact against the Wikipedia summary it was generated from
        supported     -> keep the fact
        unsupported   -> drop the fact (funnyFact = null)
        critic error  -> keep the fact, log a warning
  -> answer
```

## Scope

### 1. Resolver agent
- New MAF agent in `Agents/`, on the same Foundry deployment and client setup as `MovieAgent`.
- Tools: only the TMDb search tools it needs to find a movie or person (reuse existing `TmdbTools` functions; no new tool unless none fits, then ask).
- Structured output with three outcomes: resolved (title, year, TMDb ID), ambiguous (a short clarifying question that names the candidates with their years), none.
- Ambiguous: the pipeline returns the clarifying question as the assistant message with an empty movie list, through the existing `/ask` and `/ask/v2` shapes. The main agent and critic do not run.
- Resolved: the main agent gets the resolved title, year and TMDb ID as extra context for that turn. Propose how (for example a short system or user message) before implementing.
- None: the main agent runs exactly as today.

### 2. Critic agent on the Copilot harness
- Packages: `GitHub.Copilot.SDK` and the MAF integration `Microsoft.Agents.AI.GitHub.Copilot` (prerelease). Wrap the Copilot client as a MAF agent (`AsAIAgent`).
- Model: Claude Haiku 5.5. Confirm the exact model id from the SDK's model list at runtime or docs; if it is not available on the owner's Copilot Pro plan, stop and ask.
- Auth: a GitHub fine-grained token with the Copilot Requests permission. Key Vault secret name: `github-copilot-token` (already created). Add it to `MovieTrackerKeyVaultSecretManager` mapped to a config key you propose, and pass it to the client explicitly with logged-in-user auth turned off.
- Input: the funny fact and the Wikipedia summary it was generated from. `ChatPlanner.GenerateEnhancedFunnyFactAsync` must also return that summary; change only what is needed for that.
- Output: structured verdict (supported or unsupported, plus a short reason for the log).
- Runs on every turn that produced a funny fact. If the critic fails for any reason (expired token, network, timeout), keep the fact and log a warning. The answer must never fail because of the critic.
- Container: confirm the Copilot SDK's bundled runtime works in the existing Linux container image. If the Dockerfile needs a change, propose it first.

### 3. Orchestration with MAF workflows
- Wire resolver and main agent (and the critic) with the MAF workflow API (sequential or conditional edges), not hand-written chaining, because learning the standard MAF orchestration is a goal.
- Pick the simplest workflow shape that supports "stop after the resolver when ambiguous" and "critic only when there is a funny fact". Propose it to the owner before implementing.
- `ChatPipeline` stays the only entry point the endpoints call. The funny fact keeps running in parallel with the agents as today.

### 4. Telemetry
- Each agent step (resolver, main, critic) is visible as its own span in App Insights with its outcome (resolved, ambiguous, none; supported, unsupported, error).
- Token usage and cost are recorded for the resolver like the main agent. For the critic, record what the Copilot SDK exposes; do not estimate.

### 5. Eval: `asksClarification` anchors (`MovieTracker.Evals`)
- New check `asksClarification`: passes when the answer asks which one the user means and mentions the release years of the two most popular TMDb matches for that exact title.
- Two hand-written anchor cases in `eval-movie-cases.json`: `Tell me about Dune.` and `Tell me about The Lion King.` The truth (the two years) comes from a TMDb title search at run time.
- Anchors today are always `listIncludes`. Extend the anchor format with the minimum change needed to carry a check name; existing plot anchors keep working unchanged.

### 6. Infrastructure and docs
- `infrastructure/`: add the Copilot token to the Container App as a Key Vault-referenced secret and env var, the same way the existing secrets are wired. Do not deploy.
- `CLAUDE.md`: update the project structure (`Agents/`, `Chat/`) and add the new config key. Nothing else.

## Out of scope
- Number check against tool data, a grounding check, critic on the whole answer, critic caching.
- Feature switches or config to turn agents on or off.
- Any change to the main agent's prompt, tools or response format.
- New endpoints, response-shape changes, a `funnyFactGrounded` eval check.

---

## Steps

0. Branch: on `main`, pull, confirm `013-chat-pipeline` is merged and there are no tracked changes (the untracked `specs/014-multi-agent/` folder is expected and comes along), then create and switch to `014-multi-agent`. If not, stop and report.
1. Baseline (Option A score): before any code change, run `dotnet run --project MovieTracker.Evals` (needs `az login`). Keep the console output for the report.
2. Spec Kit: run `/speckit-specify`, `/speckit-plan`, `/speckit-tasks`, then `/speckit-implement`. Before implement, get the owner's OK on: the resolver hand-off (item 1), the config key name (item 2), any Dockerfile change (item 2) and the workflow shape (item 3).
3. After each stage, run a Codex review with `codex exec`. Write the review prompt to a file in `C:\projects\temp` and pass it from that file with stdin closed (never inline, backticks break bash).
   Guardrails: stay focused on items 1 to 6, cut inflated or overkill work, and keep it simple without losing any listed change.
   Fix the findings and review again, up to 5 rounds per stage, stopping early on approval. If Codex and you disagree on something you cannot resolve, stop and ask the owner instead of forcing approval.
4. Build: `dotnet build movie-tracker-api.slnx`. There must be no new warnings compared with `main`.
5. Run the eval again. The per-check comparison now shows Option A (step 1) against Option B.
   - `asksClarification` is new, so it has no A score; report it on its own.
   - If `funnyFactNotEmpty` drops because the critic removed unsupported facts, report it as expected, with the dropped facts and the critic's reasons.
   - If any other check drops, rerun once; if it still drops, find the cause before reporting.
6. Report to the owner: the A and B tables and totals, the per-check comparison, critic verdicts seen during the run, Codex rounds per stage, the infra change to deploy, and anything left open.

## Done when
- `dotnet build movie-tracker-api.slnx` succeeds with no new warnings.
- An ambiguous title gets a clarifying question; a resolved title reaches the main agent with its TMDb ID; other questions work as before.
- The critic runs on Claude Haiku 5.5 through the Copilot SDK, drops unsupported funny facts, and never fails a turn.
- Resolver, main and critic each show as a span in telemetry.
- `asksClarification` anchors run in the eval.
- The Container App secret and env var for the Copilot token are in `infrastructure/`, not deployed.
- URLs, request and response shapes and status codes are unchanged.
