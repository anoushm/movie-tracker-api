# Movie Tracker API

A .NET 10 movie-assistant API (Application Programming Interface) with three agents (resolver, main, critic) on MAF (Microsoft Agent Framework), an eval harness, and Azure Container Apps deployed with Bicep and GitHub Actions.
Frontend: [anoushm/movie-tracker-app](https://github.com/anoushm/movie-tracker-app) · Live demo: <https://green-mud-037bbdc1e.5.azurestaticapps.net>.

## Highlights

**Where to look.**

| What | Where |
|---|---|
| Multi-agent turn (MAF workflow with resolver, main, critic) | `MovieTracker.Api/Chat/TurnWorkflow.cs` and sibling `*Step.cs` files |
| Resolver agent (Azure OpenAI, structured JSON (JavaScript Object Notation) output) | `MovieTracker.Api/Agents/TitleResolverAgent.cs`, `MovieTracker.Api/Chat/ResolverStep.cs` |
| Main agent (Azure OpenAI + 21 tools) | `MovieTracker.Api/Agents/MovieAgent.cs`, `MovieTracker.Api/Chat/MainAgentStep.cs` |
| Critic (Claude Haiku 5.5 via GitHub Copilot SDK (Software Development Kit), fail-open) | `MovieTracker.Api/Chat/CriticStep.cs`, `MovieTracker.Api/Chat/CopilotClientSupervisor.cs` |
| Eval harness (10 checks, two cases each, SKIP support) | `MovieTracker.Evals/` |
| Last eval run (18 / 19, 1 skipped) | `MovieTracker.Evals/results/last-run.json` |
| Telemetry (spans, tokens, cost per step) | `MovieTracker.Api/Telemetry/` |
| Infrastructure (Bicep) | `infrastructure/main.bicep` and modules |
| Setup, secrets, Cosmos local dev | [`infrastructure/README.md`](infrastructure/README.md) |

## System overview

**Deployed shape.** The Angular SPA (single page application) on Azure Static Web Apps calls the Container App, which fans out to Azure OpenAI, the Copilot SDK critic, three movie data sources (TMDb for The Movie Database, OMDb for Open Movie Database, and Wikipedia), Cosmos DB, Key Vault and App Insights (Application Insights).

```mermaid
flowchart LR
    SPA["Angular SPA<br/>Azure Static Web Apps"] --> API["Container App<br/>movie-tracker-api"]
    API --> AOAI["Azure OpenAI<br/>resolver + main"]
    API --> CRIT["Copilot SDK<br/>Claude Haiku 5.5 critic"]
    API --> TMDB["TMDb"]
    API --> OMDB["OMDb"]
    API --> WIKI["Wikipedia"]
    API --> COSMOS["Cosmos DB<br/>chat-sessions"]
    API --> KV["Key Vault<br/>secrets"]
    API --> AI["App Insights<br/>traces + metrics"]
```

## Multi-agent turn

**One MAF workflow, three agents.** `TurnWorkflow.cs` wires three `FunctionExecutor` steps with two conditional edges. The resolver decides the turn shape; the critic runs only when a funny fact arrived with a Wikipedia summary to grade against.

```mermaid
flowchart TD
    Q["User question"] --> R["Resolver agent<br/>resolved / ambiguous / none / error"]
    Q --> F["Funny fact<br/>Wikipedia + LLM (Large Language Model), parallel"]
    R -->|ambiguous| C["Clarifying question<br/>funny fact dropped"]
    R -->|resolved, none or error| M["Main agent"]
    F -.-> M
    M -->|fact with Wikipedia summary| K["Critic: Claude Haiku 5.5<br/>via Copilot SDK"]
    M -->|fact without summary, or no fact| A["Answer<br/>/ask returns history, /ask/v2 returns new turn"]
    K -->|supported: fact kept| A
    K -->|unsupported: fact dropped| A
    K -->|timeout or error: fact kept| A
    C --> A
```

**One `/ask/v2` request, end to end.**

```mermaid
sequenceDiagram
    autonumber
    participant Client
    participant API as Container App
    participant Cos as Cosmos DB
    participant Fun as Funny fact (Wikipedia + LLM)
    participant WF as MAF workflow
    Client->>API: POST /api/chat/{chatId}/ask/v2
    API->>Cos: Load session
    par parallel
        API->>Fun: Start funny fact
    and
        API->>WF: Run workflow (Resolver -> Main -> Critic)
    end
    Fun-->>WF: Fact + Wikipedia summary
    WF-->>API: Final TurnState
    API->>API: Hydrate movie ids
    API->>Cos: Save session
    API-->>Client: ChatTurnResponse (funnyFact + new turn)
```

**Agents.**

| Agent | Job | Model | Framework | Failure behavior |
|---|---|---|---|---|
| Resolver | Decide if the user named a specific movie; emit `resolved`, `ambiguous`, `none` or `error` | Azure OpenAI (`AzureOpenAI:DeploymentName`) | MAF `AIAgent` with structured JSON (`ResolverOutcome`) | Any parse error or exception downgrades to `none` or `error`; main agent still runs |
| Main agent | Answer the turn, calling TMDb, OMDb, Wikipedia, YouTube and date tools; emit `MovieListResponse` | Azure OpenAI (same deployment) | MAF `AIAgent`, `MaximumIterationsPerRequest = 12` | Workflow exception after a main answer is kept; otherwise 503 |
| Critic | Grade the funny fact against its Wikipedia summary | Claude Haiku 5.5 (`claude-haiku-5.5`) via GitHub Copilot SDK | MAF `AIAgent` adapter over `CopilotClient` | 15 s timeout; on timeout, token miss or SDK error, critic is skipped and the fact is kept (fail-open) |

## Tools

**Twenty-one tools, grouped by source.** The main agent gets every tool in this table; the resolver gets only `SearchMovies` and `SearchForPeople`.

YouTube is not a separate tool source: `GetMovieTrailers` and `HandleTrailerRequest` build YouTube URLs from TMDb (The Movie Database) video records.

| Source | Tools |
|---|---|
| TMDb (`Tools/TmdbTools.cs`, `Tools/TrailerTools.cs`) | `GetGenresList`, `SearchForPeople`, `GetPersonMovieCredits`, `SearchMovies`, `GetMovieTrailers`, `SearchKeywords`, `DescribeMovie`, `DiscoverMovies`, `HandleTrailerRequest` |
| OMDb (Open Movie Database) (`Tools/OmdbTools.cs` via `ChatPlanner`) | `GetMovieRating`, `CompareMovieRatings`, `FilterMoviesByRating` |
| Wikipedia (`Tools/WikipediaTools.cs` via `ChatPlanner`) | `GetChatContext`, `GetMovieContext` |
| DateTime (`Tools/DateTimeTools.cs`) | `Today`, `ThisMonth`, `ThisYear`, `PastYearsRange`, `PastMonthsRange`, `PastDaysRange`, `OffsetDate` |

Every tool is wrapped by `InstrumentedAIFunction` so duration and outcome land in metrics.

## Telemetry

**Per agent step.** OpenTelemetry spans named `movie-tracker-api.chat-resolver`, `movie-tracker-api.chat-critic`, plus the MAF client spans from `UseOpenTelemetry`. Each span carries token usage tags; cost is computed from token counts and configured per-million rates.
Instruments in `Telemetry/Telemetry.cs`: `gen_ai.client.tool.duration`, `gen_ai.client.tool.invocations`, `chat.turn.tool_calls`, `chat.context.retained_ratio`, `gen_ai.usage.cost_usd`.

## Eval harness (`MovieTracker.Evals`)

**Two cases per check, SKIP for missing truth.** Each run picks two live popular titles from TMDb, builds one case per template against each, runs it through the real API, and grades the answer with a MAF `LocalEvaluator` check per group. Rating cases use TMDb `top_rated`; `asksClarification` uses the top two exact-title TMDb matches.

```mermaid
flowchart TD
    TMDB["TMDb popular titles"] --> SEL["Pick two run titles"]
    TEMPL["Templates + anchors<br/>eval-movie-templates.json<br/>eval-movie-cases.json"] --> BUILD["Build cases"]
    SEL --> BUILD
    BUILD --> API["/api/chat/start -> /ask/v2"]
    API --> GROUP["Group by check"]
    GROUP --> EVAL["MAF LocalEvaluator<br/>one IEvalCheck per group"]
    EVAL --> REP["Table + totals"]
    EVAL --> STORE["results/last-run.json"]
    STORE --> CMP["Compare with previous"]
```

**Checks.**

| Check | Pass condition | Truth source |
|---|---|---|
| `listIncludes` | Every expected title appears in the answer | Anchor file |
| `asksClarification` | Answer contains `?` and a clarifying phrase, and mentions both expected release years | TMDb top two exact-title matches |
| `director` | Expected director name appears in the answer | TMDb credits |
| `actorFilmography` | Every returned movie is in the actor's filmography (no extras) | TMDb |
| `identifyByPlot` | The source movie is named in the answer | TMDb popular title |
| `genreDecade` | Returned movies match the requested genre and decade | TMDb |
| `rating` | Expected IMDb rating string appears | OMDb |
| `trailer` | A `[TRAILER]` tag resolves to an expected YouTube video key | TMDb videos |
| `followUpDirector` | The follow-up turn names the director | TMDb credits |
| `funnyFactNotEmpty` | `funnyFact` field in the API response is non-empty | API response itself |

**Results (per `specs/014-multi-agent/report.md`).** Option A (single agent) scored 17 / 18; Option B (multi-agent) scored 18 / 19 (1 skipped).

`asksClarification` is new in Option B and passes 2 / 2; it is not plotted below because Option A has no comparable value.

```mermaid
xychart-beta
    title "Per-check pass rate (checks shared by Option A and Option B)"
    x-axis ["listIncl", "director", "actorFilm", "identPlot", "genreDec", "rating", "trailer", "followDir", "funnyFact"]
    y-axis "pass rate" 0 --> 1
    bar [1.0, 1.0, 1.0, 0.5, 1.0, 1.0, 1.0, 1.0, 1.0]
    bar [1.0, 1.0, 1.0, 0.5, 1.0, 1.0, 1.0, 1.0, 1.0]
```

The first bar is Option A, the second is Option B.

**How to run.** Local: `dotnet run --project MovieTracker.Evals` after `az login` (see [`infrastructure/README.md`](infrastructure/README.md) for the local config). GitHub Actions: the `Eval` workflow (`.github/workflows/eval.yml`) is manual (`workflow_dispatch`); it runs the harness, writes a job summary and uploads `last-run.json`.

## Infrastructure

**Azure resources (`infrastructure/main.bicep`).** A user-assigned managed identity (MI) holds the Container App's data-plane role edges. The GitHub OIDC (OpenID Connect) principal gets its own Key Vault and Cosmos roles so the eval and infra workflows can authenticate without stored credentials.

```mermaid
flowchart LR
    MI["User-assigned MI<br/>movie-tracker-api-identity"]
    GH["GitHub OIDC principal"]
    KV["Key Vault<br/>movie-tracker-kv"]
    ACR["ACR<br/>movietracker"]
    COS["Cosmos DB<br/>movie-tracker-cosmos<br/>serverless + vector"]
    ENV["Container Apps Env<br/>movie-tracker-env"]
    APP["Container App<br/>movie-tracker-api"]
    LAW["Log Analytics<br/>movie-tracker-law"]
    AI["App Insights<br/>movie-tracker-ai"]
    OWN["RG Owner role<br/>budget email target"]
    BUD["Budget<br/>movie-tracker-budget<br/>80% actual, 100% forecast"]
    MI -->|Secrets User| KV
    MI -->|AcrPull| ACR
    MI -->|Data Contributor| COS
    GH -->|Secrets User| KV
    GH -->|Data Contributor| COS
    APP --> MI
    APP --> ENV
    APP -->|image| ACR
    ENV --> LAW
    AI --> LAW
    APP --> AI
    BUD --> OWN
```

One-time setup, secrets and Cosmos local development live in [`infrastructure/README.md`](infrastructure/README.md).

## DevOps

**Three API workflows, all OIDC.** Every workflow signs in to Azure with GitHub OIDC. The `AZURE_CLIENT_ID`, `AZURE_TENANT_ID` and `AZURE_SUBSCRIPTION_ID` identifiers are stored as GitHub Actions secrets; no Azure credential material is stored.

```mermaid
flowchart TD
    subgraph BP["acr-build-push.yml (push to main or manual dispatch)"]
        B1["Compute IMAGE_TAG<br/>run_number + short SHA"] --> B2["az acr build"]
        B2 --> B3["Update Container App to new tag"]
        B3 --> B4["ACR purge, keep last two"]
    end
    subgraph ID["infra-deploy.yml (push, PR (Pull Request) or manual dispatch)"]
        I1["Validate Bicep<br/>every trigger"] --> I2["What-If<br/>on PR"]
        I1 --> I3["Deploy<br/>main push, or dispatch from main"]
    end
    subgraph EV["eval.yml (manual dispatch only)"]
        E1["dotnet run MovieTracker.Evals"] --> E2["Job summary + last-run.json artifact"]
    end
```

**Frontend pipeline (`anoushm/movie-tracker-app`, Azure Static Web Apps).**

```mermaid
flowchart LR
    SRC["Push / PR"] --> BUILD["Build<br/>Angular + Playwright install"]
    BUILD --> STAGE["Deploy to staging slot"]
    STAGE --> WAIT["Wait + verify URL"]
    WAIT --> E2E["Playwright E2E tests"]
    E2E -->|pass| PROD["Deploy same build to production"]
    E2E -->|fail| STOP["Cancel production"]
```

See the frontend repo's workflow file for details: [anoushm/movie-tracker-app .github/workflows/](https://github.com/anoushm/movie-tracker-app/tree/main/.github/workflows).

## API endpoints

**Three chat routes plus five probes.**

| Endpoint | Description |
|---|---|
| `GET /api/chat/start` | Create a new chat session; returns `{ chatId }` |
| `POST /api/chat/{chatId}/ask` | Ask the movie assistant; returns the full chat history as `ChatMessageResponse` |
| `POST /api/chat/{chatId}/ask/v2` | Ask the movie assistant; returns only the new assistant turn as `ChatTurnResponse` |
| `GET /health` | Liveness probe |
| `GET /health/ready` | Readiness probe |
| `GET /health/cosmos` | Cosmos DB connectivity probe (real read round trip via managed identity) |
| `GET /health/tmdb` | TMDb connectivity probe |
| `GET /health/openai` | Azure OpenAI connectivity probe |
| `GET /version` | Build info and environment |

## Run locally

**One-time setup lives in [`infrastructure/README.md`](infrastructure/README.md)** (Key Vault secrets, Cosmos role grant, `appsettings.Development.json`). After that:

```bash
az login
# Required: ASP.NET Core Development environment active (via launchSettings.json or $env:ASPNETCORE_ENVIRONMENT = "Development")
dotnet run --project MovieTracker.Api/MovieTracker.Api.csproj
# Separately, run the evaluation harness:
dotnet run --project MovieTracker.Evals
```

The harness always runs in Development (`HarnessHost` selects it).

## Built with Spec Kit

**One spec per slice.** Each slice runs through `/speckit.specify`, `/speckit.plan`, `/speckit.tasks`, `/speckit.implement`; every stage ends with a Codex cross-review and loops until approved.

| Slice | What it did |
|---|---|
| [001-cosmos-db](specs/001-cosmos-db/spec.md) | Provision Cosmos DB in Azure and prove the deployed Container App can reach it |
| [002-chat-start](specs/002-chat-start/spec.md) | Add `GET /api/chat/start` that creates a session document in Cosmos via managed identity |
| [003-agent-turn](specs/003-agent-turn/spec.md) | Add `/api/chat/{chatId}/ask` and `/ask/v2` on the single agent with TMDb tools and movie hydration |
| [004-chat-planner-tools](specs/004-chat-planner-tools/spec.md) | Add ratings, trailers, Wikipedia-grounded context and funny-fact tools to the agent |
| [005-telemetry-port](specs/005-telemetry-port/spec.md) | Port the five custom instruments and App Insights wiring from the old Function App |
| [006-cutover](specs/006-cutover/spec.md) | Point the frontend at the Container App, tighten CORS and stop the old Function App |
| [007-cleanup-naming](specs/007-cleanup-naming/spec.md) | Rename folders to the `Agents/` `Tools/` `Chat/` layout with no behavior change on retained endpoints |
| [008-eval-harness](specs/008-eval-harness/spec.md) | Build the eval harness with ten cases, MAF `LocalEvaluator` grading, totals line |
| [009-budget-alert](specs/009-budget-alert/spec.md) | Add the monthly cost budget with 80% actual and 100% forecast email alerts to the resource-group Owner |
| [010-eval-score-fixes](specs/010-eval-score-fixes/prompt.md) | Fix eval failures that were about question quality, not agent behavior |
| [011-local-azure-config](specs/011-local-azure-config/spec.md) | Make the local eval harness run with only `az login` and a gitignored `appsettings.Development.json` |
| [012-eval-cleanup](specs/012-eval-cleanup/spec.md) | Two cases per check, SKIP for missing truth, folders per concern, `EvalRunner` extracted |
| [013-chat-pipeline](specs/013-chat-pipeline/spec.md) | Move answer-building out of endpoints into `IChatPipeline` / `ChatPipeline` |
| [014-multi-agent](specs/014-multi-agent/spec.md) | Add the resolver agent and the Copilot SDK critic as a MAF workflow, plus the `asksClarification` eval check |
| [015-readme-showcase](specs/015-readme-showcase/prompt.md) | This README rewrite; setup content moves to `infrastructure/README.md` |
