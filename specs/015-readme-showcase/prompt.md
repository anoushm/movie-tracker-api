# 015 README Showcase: Prompt

Run in Claude CLI from `C:\projects\dev\movie-tracker-api`. Step 0 creates the branch `015-readme-showcase` from `main`.
Goal: turn the root `README.md` into a visual showcase of the AI work (multi-agent turn, eval harness), with a light infra and DevOps section. Setup and operations detail moves to `infrastructure/README.md`.
This is a docs-only change, not a feature, so there is no Spec Kit run. No code, Bicep or workflow file changes.

---

## Rules

- Follow `.specify/memory/constitution.md` and `CLAUDE.md`. Git and `gh` run from Windows only.
- Commit messages and PR text: no Claude attribution (no `Co-Authored-By`, no `Claude-Session`, no "Generated with Claude Code", no mention of Claude).
- Do not touch `.gitignore`. Do not commit `movie-tracker notes.txt`.
- Edit only `README.md` and `infrastructure/README.md`. Commit this prompt file with them.
- Temp files only in `C:\projects\temp`. Delete them when done.
- Do not delete branches, workflow runs or anything else. Do not merge the PR.
- Keep each file's existing line endings.
- Every fact must match the code on `main`: models, agents, tools, endpoints, timeouts, eval checks, Bicep resources, workflow steps. Read the source before writing a line about it. If you cannot verify something, leave it out and list it in the report.
- Do not add anything not listed in Scope (no badges, no images, no new files, no extra sections). Name any extra idea in one line in the report.

## Writing style

- Visual first: Mermaid diagrams and tables over prose. GitHub renders Mermaid natively.
- Each diagram stays small and readable: about 12 nodes or fewer, short labels.
- Prose: max 2 sentences per paragraph. Short, plain, no filler.
- No em dashes anywhere.
- Spell out every acronym on first use, for example MAF (Microsoft Agent Framework), ACR (Azure Container Registry), OIDC (OpenID Connect), E2E (end-to-end).
- Bold the key term in each section so a reader can scan.

## Scope

### 1. Root `README.md` (sections in this order)

1. **Title + TL;DR**: 2 lines. A .NET 10 movie assistant with three agents (resolver, main, critic) on MAF, an eval harness, and Azure Container Apps deployed with Bicep and GitHub Actions. Link the frontend repo `anoushm/movie-tracker-app`. Link the live demo if you can confirm its production URL from the frontend's latest successful `main` run of the Static Web Apps workflow (`gh run view --log`, line `Production URL:`); otherwise leave the link out.
2. **Highlights**: one table, "what to look at" and "where" (file or folder path).
3. **System overview**: flowchart. Angular app (Azure Static Web Apps) to the Container App, then Azure OpenAI (resolver + main), Copilot SDK critic (Claude Haiku 5.5), the tool sources, Cosmos DB (chat sessions), Key Vault, App Insights.
4. **Multi-agent turn**:
   - Keep the existing "Chat turn flow" flowchart. Fix anything in it that does not match `TurnWorkflow.cs`, `ChatPipeline.cs`, `ResolverStep.cs`, `MainAgentStep.cs`, `CriticStep.cs`.
   - Add one sequence diagram of a whole `/ask/v2` request: load session from Cosmos, start the funny fact in parallel, run the MAF workflow (resolver, main, critic), hydrate movies, save session, respond.
   - Agents table: agent, job, model, framework, what happens when it fails (for example the critic's timeout and fail-open behavior, with the real timeout value from code).
5. **Tools**: table grouped by source (TMDb, OMDb, YouTube trailers, Wikipedia, DateTime) with the function names the main agent actually gets, from `Tools/` and `MovieToolsRegistration.cs`.
6. **Telemetry**: 2 lines. What is recorded per agent step (spans, tokens, cost), from `Telemetry/`.
7. **Eval harness** (`MovieTracker.Evals`):
   - Flowchart of one run: TMDb popular titles, generated cases plus hand-written anchors, calls to `/api/chat/start` and `/ask/v2`, one MAF evaluator check per file, report and `results/last-run.json`, comparison with the previous run.
   - Checks table: check name, what makes it pass, where the truth comes from (TMDb, OMDb, anchor file).
   - Results: a Mermaid `xychart-beta` bar chart of the per-check pass rates, single agent (Option A) vs multi-agent (Option B), from `specs/014-multi-agent/report.md`. Add the totals line (17/18 to 18/19, 1 skipped) and one line that `asksClarification` is new in B.
   - How to run: local command, and the manual `eval.yml` workflow.
8. **Infrastructure**: flowchart of the Azure resources from `infrastructure/main.bicep`: user-assigned managed identity with its role edges to Key Vault, ACR and Cosmos, the Container Apps environment, Log Analytics and App Insights, the budget alert. One line linking `infrastructure/README.md`.
9. **DevOps**:
   - Flowchart of the three API workflows, all signing in to Azure with GitHub OIDC: `acr-build-push.yml` (push to `main`, image tag from run number and short SHA, Container App update, ACR purge), `infra-deploy.yml` (validate, what-if on PR, deploy on `main`), `eval.yml` (manual).
   - A small flowchart of the frontend pipeline (staging slot, Playwright E2E tests, same build to production), linking the frontend README for details. Read `anoushm/movie-tracker-app` `.github/workflows/` with `gh` to describe it correctly.
10. **API endpoints**: keep the existing table, checked against `ChatTurnEndpoints.cs` and `HealthEndpoints.cs`.
11. **Run locally**: condensed to `az login`, the Development environment, `dotnet run`, and the eval run. Link `infrastructure/README.md` for one-time setup.
12. **Built with Spec Kit**: one table, specs `001` to `015`, one line each from each `spec.md` (015 is this README change). One line on the workflow: each stage ends with a Codex cross-review.

### 2. `infrastructure/README.md`

- Move here from the root README, unchanged in meaning: Key Vault secrets setup and verify, first-time deployment, secret rotation, and the whole "Cosmos DB Local Development" section.
- Fix stale content so it matches `main.bicep`, the parameters file and the workflows: the parameters table, the outputs table, the "Microsoft Agent Framework Integration" sample (remove it if it does not match the code), and typos such as "Depploy".
- Do not touch any `.bicep` or `.json` file. If you find leftovers (for example `dummystoragedemo3.bicep`), list them in the report only.

## Out of scope

- Any code, Bicep, workflow, `CLAUDE.md` or constitution change.
- Images, GIFs, badges, screenshots.
- The frontend repo (it has its own prompt).

---

## Steps

0. **Branch**: `git fetch`, switch to `main`, pull. Confirm `014-multi-agent` is merged into `main` (`MovieTracker.Api/Chat/TurnWorkflow.cs` exists on `main`). Confirm there are no tracked changes (the untracked `specs/015-readme-showcase/` folder is expected and comes along). Create and switch to `015-readme-showcase`. If any check fails, stop and report.
1. **Facts first**: read the source for every item in Scope and write a short fact list to `C:\projects\temp\015-facts.md` (models, agent names, timeout, tools, checks, resources, workflow steps). Write the READMEs only from that list.
2. **Write** both READMEs.
3. **Validate**:
   - Every Mermaid block parses: from `C:\projects\temp`, run `npx -y @mermaid-js/mermaid-cli` on each block. Fix any that fail.
   - Every relative link and file path in both READMEs exists in the repo.
   - No em dashes: search both files for the em dash character.
4. **Codex review (local)**: run `codex exec`. Write the review prompt to a file in `C:\projects\temp` and pass it from that file with stdin closed (never inline, backticks break bash).
   Ask Codex to check: facts against the code, diagram accuracy, readability for a visitor, and the Writing style rules.
   Guardrails: stay focused on the two READMEs, cut inflated or overkill content, keep it simple without losing any section in Scope.
   Fix the findings and review again, up to 6 rounds, stopping early on approval. If Codex and you disagree on something you cannot resolve, stop and ask the owner instead of forcing approval.
5. **Commit and push**: stage only `README.md`, `infrastructure/README.md` and `specs/015-readme-showcase/prompt.md`. Commit message:
   `015: README showcase - multi-agent, eval harness, infra and DevOps diagrams; move setup to infrastructure/README`
   Push `015-readme-showcase` to `origin`.
6. **PR**: open a PR from `015-readme-showcase` to `main`. Body: what changed, the list of diagrams added, what moved to `infrastructure/README.md`, and that no code changed.
7. **GitHub Codex review**: comment `@codex review` and wait. For every comment, fix it or reply with a short reason. Commit and push fixes, then request the review again. Repeat until Codex approves with no open comments, up to 6 rounds.
8. **Check rendering**: open the PR's rendered README on GitHub (`gh` or the web view) and confirm every diagram renders. Fix any that do not.
9. **Report** to the owner: PR link, Codex rounds (local and GitHub) with each finding and its fix or reply, facts you could not verify, leftovers found in `infrastructure/`, and the PR check status.

## Hard stops (report to the owner, then stop)

- Step 0 fails.
- Codex has not approved after 6 rounds, locally or on GitHub.
- You disagree with a Codex comment and one more round does not settle it.
- A Codex comment asks for a change outside this scope.

## Done when

- The root README opens with the TL;DR and shows the system, multi-agent, eval, infra and DevOps diagrams, all rendering on GitHub.
- Every fact in both READMEs matches the code on `main`.
- Setup and operations detail lives in `infrastructure/README.md`, and the root README links to it.
- The PR is open, Codex-approved, with checks passing, and not merged.
