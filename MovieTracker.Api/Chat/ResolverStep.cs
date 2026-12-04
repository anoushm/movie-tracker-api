using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MovieTracker.Api.Models;
using MovieTracker.Api.Telemetry;
using OpenTelemetry.Trace;
using TelemetryHelpers = MovieTracker.Api.Telemetry.Telemetry;

namespace MovieTracker.Api.Chat;

internal sealed class ResolverStep
{
    private readonly ChatResponseFormat resolverResponseFormat;
    private readonly JsonSerializerOptions deserializationOptions;

    private readonly AIAgent resolverAgent;
    private readonly UsageLogger usageLogger;
    private readonly ILogger<ResolverStep> logger;
    private readonly Tracer tracer;
    private readonly string deployedModel;

    public ResolverStep(
        [FromKeyedServices("resolver")] AIAgent resolverAgent,
        UsageLogger usageLogger,
        ILogger<ResolverStep> logger,
        Tracer tracer,
        IConfiguration configuration)
    {
        this.resolverAgent = resolverAgent;
        this.usageLogger = usageLogger;
        this.logger = logger;
        this.tracer = tracer;
        this.deployedModel = configuration["AzureOpenAI:DeploymentName"]!;

        JsonSerializerOptions jsonOptions =
            new JsonSerializerOptions(AIJsonUtilities.DefaultOptions) { PropertyNamingPolicy = null };
        this.resolverResponseFormat = ChatResponseFormat.ForJsonSchema(
            AIJsonUtilities.CreateJsonSchema(typeof(ResolverOutcome), serializerOptions: jsonOptions),
            nameof(ResolverOutcome));
        this.deserializationOptions = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

        this.Executor = new FunctionExecutor<TurnState, TurnState>(
            id: "resolver",
            handlerAsync: this.HandleAsync,
            options: null,
            sentMessageTypes: null,
            outputTypes: null,
            declareCrossRunShareable: false);
    }

    public FunctionExecutor<TurnState, TurnState> Executor { get; }

    private async ValueTask<TurnState> HandleAsync(TurnState state, IWorkflowContext ctx, CancellationToken ct)
    {
        using TelemetrySpan activity = this.tracer.StartActiveSpan("movie-tracker-api.chat-resolver");
        try
        {
            AgentResponse agentResponse = await this.resolverAgent.RunAsync(
                state.UserTurnText,
                session: null,
                new ChatClientAgentRunOptions(new ChatOptions { ResponseFormat = this.resolverResponseFormat }),
                ct);

            this.usageLogger.LogAndTag(agentResponse, this.deployedModel);

            ResolverOutcome? parsed = JsonSerializer.Deserialize<ResolverOutcome>(
                agentResponse.Text ?? string.Empty,
                this.deserializationOptions);

            if (parsed == null || string.IsNullOrWhiteSpace(parsed.Kind))
            {
                this.logger.LogWarning("Resolver returned unparseable outcome; treating as 'none'. Text: {Text}", agentResponse.Text);
                activity.SetAttribute("outcome", "none-downgraded");
                return state with { ResolverResult = new ResolverOutcome("none", null, null, null, null) };
            }

            ResolverOutcome validated = ValidateOrDowngrade(parsed, activity);

            this.logger.LogInformation("Chat-resolver outcome={Outcome}", validated.Kind);
            return state with { ResolverResult = validated };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Resolver failed; treating turn as 'none'");
            activity.SetAttribute("outcome", "error");
            this.logger.LogInformation("Chat-resolver outcome=error");
            return state with { ResolverResult = new ResolverOutcome("error", null, null, null, null) };
        }
    }

    private ResolverOutcome ValidateOrDowngrade(ResolverOutcome outcome, TelemetrySpan activity)
    {
        List<string> missing = new List<string>();
        if (string.Equals(outcome.Kind, "resolved", StringComparison.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(outcome.Title))
            {
                missing.Add(nameof(outcome.Title));
            }
            if (outcome.ReleaseYear == null)
            {
                missing.Add(nameof(outcome.ReleaseYear));
            }
            if (string.IsNullOrWhiteSpace(outcome.TmdbId))
            {
                missing.Add(nameof(outcome.TmdbId));
            }
        }
        else if (string.Equals(outcome.Kind, "ambiguous", StringComparison.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(outcome.ClarifyingQuestion))
            {
                missing.Add(nameof(outcome.ClarifyingQuestion));
            }
        }
        else if (!string.Equals(outcome.Kind, "none", StringComparison.Ordinal))
        {
            this.logger.LogWarning("Resolver returned unknown Kind={Kind}; downgrading to 'none'", outcome.Kind);
            activity.SetAttribute("outcome", "none-downgraded");
            return new ResolverOutcome("none", null, null, null, null);
        }

        if (missing.Count > 0)
        {
            this.logger.LogWarning(
                "Resolver returned malformed {Kind} outcome; downgrading to 'none'. Missing fields: {Missing}",
                outcome.Kind,
                string.Join(", ", missing));
            activity.SetAttribute("outcome", "none-downgraded");
            return new ResolverOutcome("none", null, null, null, null);
        }

        activity.SetAttribute("outcome", outcome.Kind);
        return outcome;
    }
}
