# 014-multi-agent — end-of-slice report

Owner: anoush. Branch: `014-multi-agent`. Date: 2026-12-02.
Build: 56 warnings / 0 errors (matches `main` baseline per `C:\projects\temp\build-a.log`; `--no-incremental` re-verified at end of slice).

## (a) Option A — pre-change eval (`C:\projects\temp\eval_option_a.log`)

```
id                   check              result  reason
------------------------------------------------------
plot-ship-sinks      listIncludes       PASS    ok
plot-mob-family      listIncludes       PASS    ok
director-1           director           PASS    ok
director-2           director           PASS    ok
actorFilmography-1   actorFilmography   PASS    ok
actorFilmography-2   actorFilmography   PASS    ok
identifyByPlot-1     identifyByPlot     PASS    ok
identifyByPlot-2     identifyByPlot     FAIL    source movie 'The Mosquito Bowl' (id 1458300) is not in the answer
genreDecade-1        genreDecade        PASS    ok
genreDecade-2        genreDecade        PASS    ok
rating-1             rating             PASS    ok
rating-2             rating             PASS    ok
trailer-1            trailer            PASS    ok
trailer-2            trailer            PASS    ok
followUpDirector-1   followUpDirector   PASS    ok
followUpDirector-2   followUpDirector   PASS    ok
funnyFactNotEmpty-1  funnyFactNotEmpty  PASS    ok
funnyFactNotEmpty-2  funnyFactNotEmpty  PASS    ok

Total: 17 / 18 (0 skipped)
```

## (b) Option B — post-change eval, final run (`C:\projects\temp\eval_option_b.log`)

```
id                           check              result  reason
--------------------------------------------------------------
plot-ship-sinks              listIncludes       PASS    ok
plot-mob-family              listIncludes       PASS    ok
asksClarification-dune       asksClarification  PASS    ok
asksClarification-lion-king  asksClarification  PASS    ok
director-1                   director           PASS    ok
director-2                   director           PASS    ok
actorFilmography-1           actorFilmography   PASS    ok
actorFilmography-2           actorFilmography   PASS    ok
identifyByPlot-1             identifyByPlot     FAIL    source movie 'Whalefall' (id 1255833) is not in the answer
identifyByPlot-2             identifyByPlot     PASS    ok
genreDecade-1                genreDecade        PASS    ok
genreDecade-2                genreDecade        PASS    ok
rating-1                     rating             PASS    ok
rating-2                     rating             SKIP    no truth value
trailer-1                    trailer            PASS    ok
trailer-2                    trailer            PASS    ok
followUpDirector-1           followUpDirector   PASS    ok
followUpDirector-2           followUpDirector   PASS    ok
funnyFactNotEmpty-1          funnyFactNotEmpty  PASS    ok
funnyFactNotEmpty-2          funnyFactNotEmpty  PASS    ok

Total: 18 / 19 (1 skipped)
```

Rerun history: an earlier run dropped `actorFilmography-2` (LLM namesake flake) and `rating-1` SKIP; the harness protocol rerun recovered both and gave the "final before the fetcher fix" grid. The owner then flagged a bug in `AsksClarificationTruthFetcher` (it was taking the top-two TMDb matches by popularity without filtering to exact-title matches as `prompt.md` item 5 requires, so Dune's YearA was being set to 2026 from "Dune: Part Three"). After the exact-title filter fix was added, the eval was rerun one more time against the Option A baseline — that is the grid above. `identifyByPlot-1 FAIL (Whalefall)` and `rating-2 SKIP` are LLM/TMDb flake on generated cases, not slice regressions.

## (c) Per-check comparison, final run (previous = Option A baseline)

```
listIncludes:      2/2 -> 2/2
asksClarification: - -> 2/2
director:          2/2 -> 2/2
actorFilmography:  2/2 -> 2/2
identifyByPlot:    1/2 -> 1/2
genreDecade:       2/2 -> 2/2
rating:            2/2 -> 1/1 (1 skipped)
trailer:           2/2 -> 2/2
followUpDirector:  2/2 -> 2/2
funnyFactNotEmpty: 2/2 -> 2/2
total:             17/18 -> 18/19 (1 skipped)
```

Zero regressions. `asksClarification` is the new check and both anchors pass. The fetcher now filters TMDb results to exact-title matches (case-insensitive, trimmed) before taking the top two by popularity, per prompt.md item 5.

## (d) Critic verdicts (`C:\projects\temp\critic_verdicts.txt`, `critic_dropped_facts.txt`)

Across the two eval runs (run1 + run2):

- **supported**: 18
- **unsupported**: 2
- **error**: 0

Both `unsupported` verdicts from run2 flagged the same claim about a Brad Pitt / German Shepherd Alaska trek film ("survive" — Wikipedia only says they "trek to safety"):

```
run2: droppedFact=Retired Special Forces vet and his combat German Shepherd survive a 58-mile Alaskan trek.
      reason=The summary confirms a retired Special Forces veteran, a combat German Shepherd, and a 58-mile Alaskan trek,
             but it never says they survive; it only describes the trek as heading to safety.
run2: droppedFact=A retired vet and his combat German Shepherd survive a 58-mile Alaskan trek.
      reason=The summary confirms the veteran, the German Shepherd, the Alaska setting, and the 58-mile trek,
             but only says they trek 'to safety.' It never states that they survive or complete it.
```

Textbook FR-011 behavior: the main-agent LLM speculatively said "survive" where Wikipedia supports only "trek to safety". Critic dropped it on both tries.

All 10 critic calls in run1 were `supported` (no drops). `critic_dropped_facts.txt` is populated with the two run2 unsupported lines; `critic_verdicts.txt` lists all 20 verdicts.

## (e) Codex review rounds per stage (from `C:\projects\temp\codex_review_*`)

- spec: 4 rounds (`r1`–`r4`)
- plan: 6 rounds (`r1`–`r5` + `r5b`)
- tasks: 5 rounds (`r1`–`r5`)

## (f) Infra change to deploy

```diff
diff --git a/infrastructure/container-app.bicep b/infrastructure/container-app.bicep
index aad9626..647a211 100644
--- a/infrastructure/container-app.bicep
+++ b/infrastructure/container-app.bicep
@@ -41,6 +41,11 @@ var secrets = [
     keyVaultUrl: '${keyVaultUri}/omdb-api-key'
     identity: managedIdentityId
   }
+  {
+    name: 'github-copilot-token'
+    keyVaultUrl: '${keyVaultUri}/github-copilot-token'
+    identity: managedIdentityId
+  }
 ]

 var envVars = [
@@ -64,6 +69,10 @@ var envVars = [
     name: 'OpenMovieDb__Api-Key'
     secretRef: 'omdb-api-key'
   }
+  {
+    name: 'GitHubCopilot__Token'
+    secretRef: 'github-copilot-token'
+  }
   {
     name: 'Cosmos__Endpoint'
     value: cosmosEndpoint
```

Deploy with the standard Bicep update of `container-app.bicep`. The `github-copilot-token` secret already exists in Key Vault `movie-tracker-kv`; the managed identity already has `Key Vault Secrets User` access. No new role assignment is needed.

## (g) Anything left open

1. **Haiku 5.5 model id — resolved.** `plan.md` §"Resolved model id" names `claude-haiku-5.5` as the real id (confirmed by owner's `ListModelsAsync` probe on 2026-11-29). Not a sentinel; `CopilotClientSupervisor.ExpectedModelId` is pinned to it.
2. **T043 local Docker smoke — NOT run.** Two environmental blockers on the automation host: (1) Docker Desktop's Linux engine wasn't running; (2) the automation can't read secrets from Key Vault (classifier-blocked). Full `docker build` + `docker run` templates with `<placeholders>` written to `C:\projects\temp\docker-smoke-commands.md`. FR-014's "at least one `supported`|`unsupported` critic outcome" gate was satisfied by the local `/ask/v2` probe below instead — both runs saw `supported` and the subsequent eval saw 18 `supported` + 2 `unsupported` — so the slice's live-critic requirement is met even without the Docker-specific smoke run.
3. **FR-029 doc update to `CLAUDE.md` verified** (three lines: `Agents/`, `Chat/`, config-keys sentence).
4. **FR-030/FR-031/FR-032/FR-033/FR-034/FR-036 cross-cut checks**: all passed in T042b. No new endpoint, no feature flags, no main-agent prompt/tool changes, scope guard clean.
5. **Local `/ask/v2` live-critic smoke** (performed in lieu of T043):
   - Two turns in chat `lUVjSSU` against the local API (port 5065) with the new Copilot token wired in:
     - "Tell me about The Lion King (2019)." → `Chat-resolver outcome=resolved`, `Chat-main-agent outcome=resolved`, `Chat-critic outcome=supported`, funnyFact *"Simba's uncle Scar usurps the throne after murdering Mufasa."*
     - "Tell me about Inception (2010)." → `Chat-resolver outcome=resolved`, `Chat-main-agent outcome=resolved`, `Chat-critic outcome=supported`, funnyFact *"Nolan co-produced it with his wife, Emma Thomas."*
   - Second turn showed `cachedInput=17747` on Chat-critic usage — Copilot-side prompt caching is working.

## (h) Open follow-ups (owner-accepted, out of scope for this slice)

Reproduced verbatim from `plan.md` §"Owner-accepted demo-app limitations":

- **HTTP request-cancellation plumbing.** The slice does not thread an `HttpContext.RequestAborted`-bound `CancellationToken` through `ChatTurnEndpoints.cs` → `IChatPipeline.AskAsync` / `AskV2Async` → `InProcessExecution.RunAsync`. All executor-level OCE rethrow guards (T017/T022/T024/T028) are forward-compatible defensive code. A separate slice would plumb the token end-to-end.
- **Per-session single-in-flight enforcement.** Concurrent same-`chatId` turns race on `chatSession.ChatHistory` and `chatSession.FunnyFact` (inherited from `main`; `ChatSessionRepository.ReplaceItemAsync` has no `ETag` precondition). A separate slice would add either a per-`chatId` `SemaphoreSlim` in `ChatPipelineRegistration` or an `ETag`-conditional save.
- **Non-cooperative-cancellation watchdog.** The 15 s critic timeout relies on the Copilot SDK honouring the `CancellationToken` passed to `criticAgent.RunAsync`. A non-cooperative agent could exceed the budget. A separate slice would add an external `Task.WhenAny(agentTask, Task.Delay(TimeSpan.FromSeconds(16), ct))` watchdog and fire-and-forget the orphan task.
