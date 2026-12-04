# Contract: `POST /api/chat/{chatId}/ask/v2` (resolver + critic paths)

Route, request shape, status codes and response shape are **unchanged** from `main` and from `013-chat-pipeline`. This contract documents the three new per-turn paths the resolver introduces and the three critic outcomes that can follow. The error contract (400 / 404 / 503) is unchanged — see `specs/013-chat-pipeline/contracts/chat-ask-v2.md`.

## Request

```
POST /api/chat/{chatId}/ask/v2
Content-Type: application/json

{ "input": "<user turn text>" }
```

Same as on `main`.

## Response envelope

```
HTTP/1.1 200 OK
Content-Type: application/json

{
  "funnyFact": <string | null>,
  "turn": { "content": <string>, "movies": <MovieViewModel[]> }
}
```

`ChatTurnResponse { FunnyFact, Turn }` with `AssistantChatMessage { Content, Movies }`. Unchanged DTO shapes.

## Resolver outcomes

### Path 1: resolver → `resolved`

The resolver returned `{ "kind": "resolved", "title": "...", "releaseYear": N, "tmdbId": "..." }`.

- Main agent runs with the user's turn plus one extra per-turn `ChatRole.System` message (owner-approved hand-off form A): `"The user means <title> (<year>), TMDb ID <tmdbId>. Call DescribeMovie or GetMovieRating with this id as needed."`
- The extra system message is **not** appended to `chatSession.ChatHistory` (per FR-004, scoped to the turn).
- Main agent response is parsed into `MovieListResponse` as today; the pipeline hydrates the new turn only (`/ask/v2` path) and returns `ChatTurnResponse` with the hydrated turn.
- Critic path then follows (see § Critic verdicts below) iff a funny fact was produced.

### Path 2: resolver → `ambiguous`

The resolver returned `{ "kind": "ambiguous", "clarifyingQuestion": "..." }`.

- **Main agent does not run.**
- **Critic does not run.**
- Response body:

  ```
  {
    "funnyFact": null,
    "turn": { "content": "<the resolver's clarifyingQuestion>", "movies": [] }
  }
  ```

- `chatSession.ChatHistory` gets one new `ChatRole.Assistant` message with the clarifying question text (so the follow-up turn has context to disambiguate).
- `FunnyFact` is `null` because no main-agent turn produced a user query for the funny-fact path. (The funny-fact task started in parallel with the resolver still completes but its result is discarded.)
- HTTP status is `200`.

### Path 3: resolver → `none`

The resolver returned `{ "kind": "none" }`.

- Main agent runs exactly as on `main` — same input, same prompt, same tools, same `ChatOptions`, same model, same `MovieListResponse` structured output format.
- Response shape matches `main` byte-for-byte. Content is non-deterministic.
- Critic path follows if a funny fact was produced.

### Path 4: resolver → `error` (planning decision, recorded)

The resolver's structured output did not parse, the resolver threw, or the executor failed.

- Per plan.md § Decisions A: fall through to Main agent exactly as `none`. No clarifying question is returned.
- Resolver span records `outcome=error` with the exception message as an attribute.
- A warning is logged: `Resolver failed; treating turn as 'none'`.

## Critic verdicts (only when a funny fact exists)

The critic runs only when the main agent ran AND the funny-fact task returned a non-null `FunnyFactResult`.

### Verdict `supported`

- `session.FunnyFact` is set to `result.Fact` (same as `main`).
- Response `funnyFact` = `result.Fact`.
- Critic span records `outcome=supported` and `reason=<model-provided reason>`.

### Verdict `unsupported`

- `session.FunnyFact` is set to `null` for that turn (overrides what the funny-fact task produced).
- Response `funnyFact` = `null`.
- Critic span records `outcome=unsupported` and `reason=<model-provided reason>`.

### Verdict `error` (any critic exception)

Any of: the Copilot token is missing/invalid, the Copilot CLI subprocess failed to start, network error, timeout, model error, serialization error, structured-output parse failure, workflow executor failure in the critic step.

- `session.FunnyFact` is set to `result.Fact` (fact kept, unreviewed).
- Response `funnyFact` = `result.Fact`.
- Critic span records `outcome=error` with the exception type and message.
- A warning is logged: `Critic failed; keeping funny fact unreviewed`.
- HTTP status is `200`. **A critic failure MUST NEVER return a non-2xx HTTP response.**

## Telemetry

Three spans per turn (sibling under the existing `movie-tracker-api.chat-ask-v2`):

- `movie-tracker-api.chat-resolver` with `outcome` attribute.
- `movie-tracker-api.chat-main-agent` — the existing span from `UseOpenTelemetry`, unchanged on `main`. Absent on `ambiguous` turns.
- `movie-tracker-api.chat-critic` with `outcome` attribute. Absent when the critic did not run.

Resolver span carries token counts on standard attributes and cost on the existing cost metric (same `UsageLogger` path as the main agent).

Critic span carries only token counts and cost fields that the Copilot SDK exposes on its response; no estimated counts or costs are written.

## Session persistence

After the pipeline turn completes:

- On `ambiguous`: session history gets `[User(input), Assistant(clarifyingQuestion)]`.
- On `resolved`/`none`: session history gets `[User(input), Assistant(mainAgentMessage)]` plus any tool-call/tool-result messages the main agent emitted (same as `main`).
- `session.FunnyFact` reflects the critic verdict (or the original fact on `error`).

`HydratedMovies` cache limit (`HydratedMovieLimit = 150`) is unchanged.

## Request validation and error contract

Unchanged from `main`. 400 / 404 / 503 bodies, error log messages, and span names are byte-identical to the shapes documented in `specs/013-chat-pipeline/contracts/chat-ask-v2.md`. A resolver or critic error never produces a 503; only pre-pipeline validation failures and genuine pipeline exceptions do.

## Session start (`/api/chat/start`) and v1 ask (`/api/chat/{chatId}/ask`)

Unchanged. The resolver and critic run on **every** turn that reaches the pipeline, so `/api/chat/{chatId}/ask` (v1) also exhibits the resolver's `ambiguous` branch. On v1, the clarifying question is returned inside `Messages` as a new `AssistantChatMessage` at the end of the hydrated history, with `Movies = []`.
