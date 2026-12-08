# Quickstart: Multi-Agent (Option B) verification

Run order for `/speckit-implement` after owner approval of the four gates in `plan.md`.

## Prerequisites

- `az login --tenant cf732866-97a2-4a44-8301-be829baafe11` (Demo tenant; owner's Pay-As-You-Go subscription).
- Docker Desktop (for the Dockerfile verification step).
- `codex` CLI installed for the stage reviews.

## 1. Install the three new packages

```powershell
dotnet add MovieTracker.Api package Microsoft.Agents.AI.Workflows --version 1.17.0
dotnet add MovieTracker.Api package Microsoft.Agents.AI.GitHub.Copilot --version 1.17.0
dotnet add MovieTracker.Api package GitHub.Copilot.SDK --version 1.0.34
```

## 2. Reflection verification of package APIs

Run the scratch probe in `C:\projects\temp\maf-probe` (reuses the probe from Phase 0). Confirm the following signatures still exist in the installed DLLs:

- `Microsoft.Agents.AI.Workflows.WorkflowBuilder.AddEdge(ExecutorBinding, ExecutorBinding, Func<object,bool>, string, bool)`.
- `Microsoft.Agents.AI.Workflows.InProcessExecution.RunAsync<T>(Workflow, T, string, CancellationToken)`.
- `Microsoft.Agents.AI.Workflows.AIAgentBinding.ctor(AIAgent, bool)`.
- `GitHub.Copilot.CopilotClientExtensions.AsAIAgent(CopilotClient, SessionConfig, bool, string, string, string)`.
- `GitHub.Copilot.CopilotClient.ctor(CopilotClientOptions)`.
- `GitHub.Copilot.CopilotClient.ListModelsAsync(CancellationToken)`.
- `GitHub.Copilot.CopilotClient.StartAsync(CancellationToken)`.
- `GitHub.Copilot.CopilotClientOptions.GitHubToken`, `.UseLoggedInUser`, `.Logger`.
- `GitHub.Copilot.SessionConfig.SessionId`, `.Name`.

If any signature has drifted, update `plan.md` first before writing code.

## 3. Resolve Claude Haiku 5.5 model id (implementation-time, not startup)

Startup MUST NOT block on Copilot. The `CopilotClientSupervisor` is a lazy singleton; its initializer calls `client.StartAsync()` and `client.ListModelsAsync()` on the first critic call, and caches the result.

**At `/speckit-implement` time** (before writing critic code), the implementer runs one scratch call with the owner's token in a scratch console project:

- `client.ListModelsAsync(ct)` and dump the model list.
- Scan for a model whose id or display name normalises (lower-case, hyphens → spaces, trim) to `"claude haiku 5 5"`.
- **If present**: record the exact id string in `plan.md` under a new "Resolved model id" heading, and use it in each turn's `SessionConfig.Model`.
- **If absent on a successful list**: stop and ask the owner (per FR-008). Do not ship.
- **If the list call fails** (network, token error): the implementer resolves the failure before continuing (not a reason to stop-and-ask, but a reason to fix the environment first).

At runtime, if `ListModelsAsync` fails for any reason, the critic step records `outcome=error` for that turn (fact kept) and the supervisor reassigns its `Lazy<Task<CopilotClient>>` field so the **next** turn retries init from scratch — there is no cool-down timer. Startup and the HTTP turn never fail.

## 4. Implement the slice

Follow `/speckit-tasks` output. Build order:

1. `MovieTracker.Api/Models/ResolverOutcome.cs`, `CriticVerdict.cs`, `FunnyFactResult.cs` (DTO shapes).
2. `MovieTracker.Api/Tools/ChatPlanner.cs` return-shape change for `GenerateEnhancedFunnyFactAsync`.
3. `MovieTracker.Api/Agents/TitleResolverAgent.cs` + `MovieTracker.Api/Agents/MovieAgent.cs` edits (shared `IChatClient` factory).
4. `MovieTracker.Api/Chat/CriticAgent.cs` + `CopilotClient` registration in `ChatPipelineRegistration`.
5. `MovieTracker.Api/Chat/TurnWorkflow.cs` (WorkflowBuilder composition).
6. `MovieTracker.Api/Chat/ChatPipeline.cs` edits — call the workflow; parallel funny-fact start unchanged.
7. `MovieTracker.Api/Telemetry/` edits — resolver + critic span sites; `UsageLogger.LogAndTag` call for resolver.
8. `MovieTracker.Api/Azure/MovieTrackerKeyVaultSecretManager.cs` — `"github-copilot-token" → "GitHubCopilot:Token"`.
9. `MovieTracker.Api/Program.cs` — read `GitHubCopilot:Token` as optional, pass to `AddChatPipeline`.
10. `MovieTracker.Evals/Cases/PlotAnchorCase.cs` + `EvalRunner.cs` + `EvalItemBuilder.cs` — dispatch by `anchor.Check`.
11. `MovieTracker.Evals/Tmdb/TmdbClient.cs` — `SearchTitleAsync`.
12. `MovieTracker.Evals/Checks/AsksClarificationCheck.cs` + truth fetcher.
13. `MovieTracker.Evals/eval-movie-cases.json` — two new anchors.
14. `infrastructure/container-app.bicep` — Copilot secret + env-var entries.
15. `CLAUDE.md` — three lines.

## 5. `dotnet build` — zero new warnings

The owner prompt restricts Git to branch creation in step 0. The build baseline is captured at the **start** of `/speckit-implement`, **before any file edit**, from the branch's current state (which equals `main` at that point):

```powershell
# At the top of /speckit-implement, before touching any file:
dotnet build movie-tracker-api.slnx 2>&1 | Tee-Object 'C:\projects\temp\build-a.log'
```

Then, after all implementation edits are complete:

```powershell
dotnet build movie-tracker-api.slnx 2>&1 | Tee-Object 'C:\projects\temp\build-b.log'
```

Compare the **full warning set** (every `warning` line, normalised to drop absolute paths and line/column prefixes):

```powershell
$normalise = {
    $_ -replace '^[^:]+:\(\d+,\d+\): ', '' `
       -replace '^[^:]+\(\d+,\d+\): ', '' `
       -replace '\s+\[.+\]$', ''
}
$a = Get-Content 'C:\projects\temp\build-a.log' | Select-String 'warning ' | ForEach-Object { & $normalise $_.Line } | Sort-Object -Unique
$b = Get-Content 'C:\projects\temp\build-b.log' | Select-String 'warning ' | ForEach-Object { & $normalise $_.Line } | Sort-Object -Unique
Compare-Object $a $b -PassThru
```

Any line that appears in `$b` but not in `$a` is a new warning and MUST be fixed before continuing (per FR-037). This compares every warning (`CSxxxx`, `MSBxxxx`, `NUxxxx`, anything in the toolchain), not only `CS` codes.

## 6. Local container smoke test (Dockerfile verification)

```powershell
docker build -t movie-tracker-api:local -f MovieTracker.Api/Dockerfile MovieTracker.Api/
docker run --rm -p 8080:8080 `
  -e ASPNETCORE_ENVIRONMENT=Development `
  -e GitHubCopilot__Token=<fine-grained-token> `
  -e AzureOpenAI__ApiKey=<key> `
  -e AzureOpenAI__Endpoint=<endpoint> `
  -e AzureOpenAI__DeploymentName=<deployment> `
  -e TheMovieDb__Api-Key=<tmdb> `
  -e OpenMovieDb__Api-Key=<omdb> `
  -e Cosmos__Endpoint=<cosmos-endpoint> `
  -e Cosmos__Database=<db> `
  -e Cosmos__Container=<container> `
  movie-tracker-api:local
```

(Owner supplies the secrets for the local smoke test; the automation does not. `MovieTrackerKeyVaultSecretManager` is not used in Development with env vars.)

- `curl -s http://localhost:8080/health` → `200`.
- `curl -s http://localhost:8080/api/chat/start` → `{"id":"..."}` (200). The endpoint is `GET`.
- **Observability.** `ChatPipeline` writes an `ILogger<ChatPipeline>` **Information** line for every executor on completion — e.g. `Chat-resolver outcome={outcome}`, `Chat-critic outcome={outcome}` — so the smoke-test asserts against container stdout (`docker logs`) and the HTTP response, not against App Insights spans. (The spans are still emitted via `ActivitySource` for App Insights; they are not required for the local smoke test.) These log lines are implemented inside the `ResolverStep` / `CriticStep` executors alongside the span `outcome` tag.
- **Fact-producing turn — the critic verification.** The verification is only valid if the turn generated a funny fact AND the critic actually ran. Use a question that reliably triggers `ChatPlanner.GenerateEnhancedFunnyFactAsync` (Wikipedia confidence > 0.5 on a canonical film): `curl -s -X POST http://localhost:8080/api/chat/<id>/ask/v2 -H 'Content-Type: application/json' -d '{"input":"Tell me about Inception (2010)."}'` → inspect the response body AND `docker logs`. Pass criteria:
  1. **A fact was produced** — confirmed by ONE of:
     - response `funnyFact` is a non-null non-empty string (critic verdict was `supported` or `error` — a fact is kept in both), OR
     - response `funnyFact` is null AND `docker logs` shows the line `Chat-critic outcome=unsupported` (the critic ran on a produced fact and dropped it).
     - Response `funnyFact` is null AND no `Chat-critic outcome=...` line appears for this turn indicates NO fact was produced (not a critic failure). Retry with another canonical film (e.g. `"Tell me about The Godfather (1972)."`).
  2. **A `Chat-critic outcome=...` log line** is emitted for this turn with `outcome ∈ { supported, unsupported, error }` (not zero log lines).
  3. The Copilot runtime is healthy — at least one `Chat-critic outcome=...` line observed across the smoke-test turns has `outcome ∈ { supported, unsupported }` (not only `error`). If every critic line is `outcome=error`, the bundled runtime did not come up — **stop** and record the exact failure before editing the Dockerfile.
- **Ambiguous path**: `curl -s -X POST http://localhost:8080/api/chat/<id>/ask/v2 -d '{"input":"Tell me about Dune."}'` → 200 with a clarifying question in `turn.content` and `turn.movies = []`. Logs show `Chat-resolver outcome=ambiguous` and **no** `Chat-critic outcome=...` line.
- **Resolved path with no critic expected**: `curl -s -X POST http://localhost:8080/api/chat/<id>/ask/v2 -d '{"input":"What are good 90s sci-fi movies?"}'` → 200 with a list of films. Logs show `Chat-resolver outcome=none`; whether `Chat-critic outcome=...` appears depends on whether a funny fact is generated for the turn.

If any of these fail with a native-library error from the Copilot runtime (missing `libstdc++6`, glibc version mismatch), stop and record the exact failure in `plan.md` before editing `Dockerfile`.

## 7. Run the eval (Option B)

```powershell
dotnet run --project MovieTracker.Evals 2>&1 | Tee-Object 'C:\projects\temp\eval_option_b.log'
```

- Expect the two new `asksClarification-*` rows to show `PASS`, `FAIL` or `SKIP (not enough TMDb matches)`.
- Expect the existing `plot-ship-sinks`, `plot-mob-family` rows to show `PASS` or `FAIL` under `listIncludes` (unchanged check name).
- Expect per-check comparison rows:
  - `asksClarification`: `-/- -> N/2` (new).
  - `funnyFactNotEmpty`: may drop if the critic removed unsupported facts (expected).
  - Every other check: equal or within one — if an unrelated check drops persistently, follow FR-037's rerun-before-reporting rule.

Snapshot the results file so the final report can quote Option A vs B tables:

```powershell
Copy-Item 'MovieTracker.Evals\results\last-run.json' 'C:\projects\temp\eval_option_b_results.json'
```

## 8. `last-run.json` policy

The owner prompt requires an Option A eval run at step 1 and an Option B eval run at step 5. Both runs overwrite `MovieTracker.Evals/results/last-run.json`. Because Git is restricted to step 0, the automation cannot restore `last-run.json` to `main`'s version. The file WILL be modified at the end of the slice; the owner commits (or discards) it alongside the other changes. This is explicit in the Scope Guard section of `plan.md`.

## 9. Produce the report

Collect:

- Option A table and totals (from step 1 of the owner prompt — `C:\projects\temp\eval_option_a.log`).
- Option B table and totals (from step 7).
- Per-check comparison (printed by the harness in step 7).
- Critic verdicts seen during the run (grep the API logs for `Critic` lines).
- Codex rounds per stage (count from the review logs in `C:\projects\temp\codex_review_*_out.txt`).
- The infra change to deploy: `infrastructure/container-app.bicep` diff vs main (owner deploys).
- Anything left open: pending runtime questions, Dockerfile verification outcome, model id resolution.

## 10. Clean up

```powershell
Remove-Item 'C:\projects\temp\maf-probe' -Recurse -Force
Remove-Item 'C:\projects\temp\codex_review_*' -Force
Remove-Item 'C:\projects\temp\eval_option_*' -Force
Remove-Item 'C:\projects\temp\build-*.log' -Force
```

The owner commits and ships.
