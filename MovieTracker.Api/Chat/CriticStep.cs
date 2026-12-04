using System;
using System.Diagnostics;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using MovieTracker.Api.Models;
using OpenTelemetry.Trace;

namespace MovieTracker.Api.Chat;

internal sealed class CriticStep
{
    private readonly TimeSpan criticTimeout = TimeSpan.FromSeconds(15);
    private readonly TimeSpan disposeSlowThreshold = TimeSpan.FromSeconds(2);
    private readonly ChatResponseFormat verdictResponseFormat;
    private readonly JsonSerializerOptions deserializationOptions;

    private readonly CopilotClientSupervisor supervisor;
    private readonly ILogger<CriticStep> logger;
    private readonly Tracer tracer;

    public CriticStep(CopilotClientSupervisor supervisor, ILogger<CriticStep> logger, Tracer tracer)
    {
        this.supervisor = supervisor;
        this.logger = logger;
        this.tracer = tracer;

        JsonSerializerOptions jsonOptions =
            new JsonSerializerOptions(AIJsonUtilities.DefaultOptions) { PropertyNamingPolicy = null };
        this.verdictResponseFormat = ChatResponseFormat.ForJsonSchema(
            AIJsonUtilities.CreateJsonSchema(
                typeof(CriticVerdict),
                serializerOptions: jsonOptions,
                inferenceOptions: new AIJsonSchemaCreateOptions
                {
                    TransformOptions = new AIJsonSchemaTransformOptions
                    {
                        DisallowAdditionalProperties = true,
                        RequireAllProperties = true,
                    }
                }),
            nameof(CriticVerdict));
        this.deserializationOptions = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

        this.Executor = new FunctionExecutor<TurnState, TurnState>(
            id: "critic",
            handlerAsync: this.HandleAsync,
            options: null,
            sentMessageTypes: null,
            outputTypes: null,
            declareCrossRunShareable: false);
    }

    public FunctionExecutor<TurnState, TurnState> Executor { get; }

    private async ValueTask<TurnState> HandleAsync(TurnState state, IWorkflowContext ctx, CancellationToken ct)
    {
        using TelemetrySpan activity = this.tracer.StartActiveSpan("movie-tracker-api.chat-critic");
        using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(this.criticTimeout);

        AIAgent? criticAgent = null;
        try
        {
            criticAgent = await this.supervisor.BuildCriticAsync(timeoutCts.Token).ConfigureAwait(false);
            if (criticAgent == null)
            {
                activity.SetAttribute("outcome", "error");
                this.logger.LogInformation("Chat-critic outcome=error reason=CopilotClientUnavailable");
                return state with { CriticResult = null };
            }

            FunnyFactResult fact = state.FunnyFactWhenAvailable!;
            string prompt = this.BuildPrompt(fact);

            IAsyncDisposable? disposable = criticAgent as IAsyncDisposable;
            try
            {
                AgentResponse response = await criticAgent.RunAsync(
                    prompt,
                    session: null,
                    new ChatClientAgentRunOptions(new ChatOptions { ResponseFormat = this.verdictResponseFormat }),
                    timeoutCts.Token).ConfigureAwait(false);

                this.RecordCriticUsage(response);

                CriticVerdict verdict = JsonSerializer.Deserialize<CriticVerdict>(response.Text ?? string.Empty, this.deserializationOptions)
                    ?? throw new JsonException("critic returned null");

                if (string.Equals(verdict.Verdict, "unsupported", StringComparison.Ordinal))
                {
                    activity.SetAttribute("outcome", "unsupported");
                    this.logger.LogInformation(
                        "Chat-critic outcome=unsupported reason={Reason} droppedFact={DroppedFact}",
                        verdict.Reason,
                        fact.Fact);
                    state.Session.FunnyFact = null;
                    return state with { CriticResult = verdict };
                }

                if (string.Equals(verdict.Verdict, "supported", StringComparison.Ordinal))
                {
                    activity.SetAttribute("outcome", "supported");
                    this.logger.LogInformation("Chat-critic outcome=supported reason={Reason}", verdict.Reason);
                    return state with { CriticResult = verdict };
                }

                throw new JsonException($"critic returned unexpected verdict '{verdict.Verdict}'");
            }
            finally
            {
                if (disposable != null)
                {
                    Stopwatch disposeSw = Stopwatch.StartNew();
                    try
                    {
                        await disposable.DisposeAsync().ConfigureAwait(false);
                    }
                    catch (Exception disposeEx)
                    {
                        this.logger.LogWarning(disposeEx, "Critic agent disposal threw.");
                    }
                    finally
                    {
                        if (disposeSw.Elapsed > this.disposeSlowThreshold)
                        {
                            this.logger.LogWarning("Critic agent disposal took {Elapsed}.", disposeSw.Elapsed);
                        }
                    }
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            string reason;
            if (timeoutCts.IsCancellationRequested && !ct.IsCancellationRequested)
            {
                reason = "timeout";
            }
            else
            {
                reason = $"{ex.GetType().Name}: {ex.Message}";
            }
            this.logger.LogWarning(ex, "Critic failed; keeping funny fact unreviewed");
            activity.SetAttribute("outcome", "error");
            this.logger.LogInformation("Chat-critic outcome=error reason={Reason}", reason);
            return state with { CriticResult = null };
        }
    }

    private void RecordCriticUsage(AgentResponse response)
    {
        if (response.Usage is not { } usage)
        {
            return;
        }
        this.logger.LogInformation(
            "Chat-critic usage: input={InputTokens} cachedInput={CachedInputTokens} output={OutputTokens} reasoning={ReasoningTokens} total={TotalTokens}",
            usage.InputTokenCount,
            usage.CachedInputTokenCount,
            usage.OutputTokenCount,
            usage.ReasoningTokenCount,
            usage.TotalTokenCount);
        Activity? current = Activity.Current;
        if (current == null)
        {
            return;
        }
        if (usage.InputTokenCount is { } inputTokens)
        {
            current.SetTag("gen_ai.usage.input_tokens", inputTokens);
        }
        if (usage.OutputTokenCount is { } outputTokens)
        {
            current.SetTag("gen_ai.usage.output_tokens", outputTokens);
        }
        if (usage.CachedInputTokenCount is { } cachedInputTokens)
        {
            current.SetTag("gen_ai.usage.cache_read.input_tokens", cachedInputTokens);
        }
        if (usage.ReasoningTokenCount is { } reasoningTokens)
        {
            current.SetTag("gen_ai.usage.reasoning.output_tokens", reasoningTokens);
        }
    }

    private string BuildPrompt(FunnyFactResult fact)
    {
        return $@"You are grading a one-sentence 'funny fact' that another LLM produced from a Wikipedia summary. Your job: decide whether the fact is supported by the Wikipedia summary, and return structured JSON.

Wikipedia summary:
{fact.WikipediaSummary}

Candidate fact:
{fact.Fact}

Decide:
- ""supported"": the fact is clearly implied by, or can be directly traced to, a specific claim in the Wikipedia summary above.
- ""unsupported"": the fact contradicts the summary, or makes a specific claim the summary does not back up (e.g. a date, a name, a number that is not in the summary).

Output strict JSON (no prose, no markdown fences):
{{ ""verdict"": ""supported"" | ""unsupported"", ""reason"": ""<short explanation, <=200 chars>"" }}";
    }
}
