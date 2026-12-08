using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MovieTracker.Api.Models;
using MovieTracker.Api.Telemetry;
using AIChatMessage = Microsoft.Extensions.AI.ChatMessage;
using TelemetryHelpers = MovieTracker.Api.Telemetry.Telemetry;

namespace MovieTracker.Api.Chat;

internal sealed class MainAgentStep
{
    private readonly AIAgent mainAgent;
    private readonly ChatContextReducer contextReducer;
    private readonly UsageLogger usageLogger;
    private readonly ILogger<MainAgentStep> logger;
    private readonly string deployedModel;
    private readonly Lazy<ChatResponseFormat> lazyMovieListResponseFormat;

    public MainAgentStep(
        AIAgent mainAgent,
        ChatContextReducer contextReducer,
        UsageLogger usageLogger,
        ILogger<MainAgentStep> logger,
        IConfiguration configuration)
    {
        this.mainAgent = mainAgent;
        this.contextReducer = contextReducer;
        this.usageLogger = usageLogger;
        this.logger = logger;
        this.deployedModel = configuration["AzureOpenAI:DeploymentName"]!;

        this.lazyMovieListResponseFormat = new Lazy<ChatResponseFormat>(() =>
        {
            JsonSerializerOptions jsonOptions =
                new JsonSerializerOptions(AIJsonUtilities.DefaultOptions) { PropertyNamingPolicy = null };
            return ChatResponseFormat.ForJsonSchema(
                AIJsonUtilities.CreateJsonSchema(
                    typeof(MovieListResponse),
                    serializerOptions: jsonOptions,
                    inferenceOptions: new AIJsonSchemaCreateOptions
                    {
                        TransformOptions = new AIJsonSchemaTransformOptions
                        {
                            DisallowAdditionalProperties = true,
                            RequireAllProperties = true,
                        }
                    }),
                nameof(MovieListResponse));
        });

        this.Executor = new FunctionExecutor<TurnState, TurnState>(
            id: "main-agent",
            handlerAsync: this.HandleAsync,
            options: null,
            sentMessageTypes: null,
            outputTypes: null,
            declareCrossRunShareable: false);
    }

    public FunctionExecutor<TurnState, TurnState> Executor { get; }

    private async ValueTask<TurnState> HandleAsync(TurnState state, IWorkflowContext ctx, CancellationToken ct)
    {
        List<AIChatMessage> chatMessages = state.Session.ChatHistory;

        ChatOptions chatOptions = new ChatOptions
        {
            ResponseFormat = this.lazyMovieListResponseFormat.Value,
        };

        IEnumerable<AIChatMessage> reduced = await this.contextReducer.ReduceAsync([.. chatMessages], ct);
        List<AIChatMessage> modelMessages = reduced.ToList();

        if (chatMessages.Count > 0)
        {
            TelemetryHelpers.ContextRetainedRatio.Record((double)modelMessages.Count / chatMessages.Count);
        }

        if (state.ResolverResult != null
            && string.Equals(state.ResolverResult.Kind, "resolved", StringComparison.Ordinal)
            && !string.IsNullOrWhiteSpace(state.ResolverResult.TmdbId))
        {
            AIChatMessage resolvedHint = new AIChatMessage(
                ChatRole.System,
                $"The user means {state.ResolverResult.Title} ({state.ResolverResult.ReleaseYear}), TMDb ID {state.ResolverResult.TmdbId}. Call DescribeMovie with this TMDb ID; if you need the rating, pass the ImdbId it returns to GetMovieRating.");
            modelMessages.Insert(0, resolvedHint);
        }

        this.logger.LogInformation(
            "Chat-Ask context: sending {IncludedMessages} of {TotalMessages} stored messages to the model",
            modelMessages.Count,
            chatMessages.Count);

        Task<AgentResponse> mainRunTask = this.mainAgent.RunAsync(
            modelMessages,
            session: null,
            new ChatClientAgentRunOptions(chatOptions),
            ct);

        FunnyFactResult? funnyFact;
        try
        {
            funnyFact = await state.FunnyFactTask;
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Funny fact generation failed; answering without one");
            funnyFact = null;
        }

        AgentResponse result = await mainRunTask;

        TelemetryHelpers.ToolCallsPerTurn.Record(
            result.Messages.SelectMany(message => message.Contents).OfType<FunctionCallContent>().Count());

        this.usageLogger.LogAndTag(result, this.deployedModel);

        state.Session.FunnyFact = funnyFact?.Fact;
        chatMessages.AddRange(result.Messages);

        AIChatMessage? assistantMessage = result.Messages.LastOrDefault(
            m => m.Role == ChatRole.Assistant && !string.IsNullOrEmpty(m.Text));

        string resolverKind = state.ResolverResult?.Kind ?? "unknown";
        this.logger.LogInformation("Chat-main-agent outcome={Outcome}", resolverKind);

        return state with
        {
            FunnyFactWhenAvailable = funnyFact,
            MainAssistantMessage = assistantMessage,
        };
    }
}
