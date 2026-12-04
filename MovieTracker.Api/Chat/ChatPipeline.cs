using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MovieTracker.Api.ChatSessions;
using MovieTracker.Api.Models;
using MovieTracker.Api.Telemetry;
using MovieTracker.Api.Tools;
using AIChatMessage = Microsoft.Extensions.AI.ChatMessage;
using ClientChatMessage = MovieTracker.Api.Models.ChatMessage;
using TelemetryHelpers = MovieTracker.Api.Telemetry.Telemetry;

namespace MovieTracker.Api.Chat;

internal sealed class ChatPipeline : IChatPipeline
{
    private const int HydratedMovieLimit = 150;

    private readonly ChatSessionRepository repo;
    private readonly Lazy<ChatPlanner> lazyChatPlanner;
    private readonly Lazy<MovieHydrator> lazyMovieHydrator;
    private readonly TurnWorkflow turnWorkflow;
    private readonly ILogger<ChatPipeline> logger;

    public ChatPipeline(
        ChatSessionRepository repo,
        Lazy<ChatPlanner> lazyChatPlanner,
        Lazy<MovieHydrator> lazyMovieHydrator,
        TurnWorkflow turnWorkflow,
        ILogger<ChatPipeline> logger)
    {
        this.repo = repo;
        this.lazyChatPlanner = lazyChatPlanner;
        this.lazyMovieHydrator = lazyMovieHydrator;
        this.turnWorkflow = turnWorkflow;
        this.logger = logger;
    }

    public async Task<IChatPipeline.StartOutcome> StartSessionAsync()
    {
        List<AIChatMessage> initialHistory = new List<AIChatMessage>
        {
            new AIChatMessage(ChatRole.System, ChatStartSystemPrompt.Text)
        };
        MovieTrackerChatSession session = await this.repo.NewChatSessionAsync(initialHistory);
        return new IChatPipeline.StartOutcome(session.id);
    }

    public Task<IChatPipeline.AskOutcome> AskAsync(string chatId, string input)
    {
        return this.RunPipelineAsync<IChatPipeline.AskOutcome>(
            chatId,
            input,
            () => new IChatPipeline.AskOutcome.NotFound(),
            async (session, sessionCache, newAssistantMessage) =>
            {
                List<ClientChatMessage> responseMessages = new List<ClientChatMessage>();
                foreach (AIChatMessage message in session.ChatHistory)
                {
                    ClientChatMessage? clientMessage = await this.lazyMovieHydrator.Value.ToClientMessageAsync(message, sessionCache);
                    if (clientMessage != null)
                    {
                        responseMessages.Add(clientMessage);
                    }
                }
                return new IChatPipeline.AskOutcome.Ok(session.FunnyFact, responseMessages);
            });
    }

    public Task<IChatPipeline.AskV2Outcome> AskV2Async(string chatId, string input)
    {
        return this.RunPipelineAsync<IChatPipeline.AskV2Outcome>(
            chatId,
            input,
            () => new IChatPipeline.AskV2Outcome.NotFound(),
            async (session, sessionCache, newAssistantMessage) =>
            {
                ClientChatMessage turn;
                if (newAssistantMessage == null)
                {
                    turn = new AssistantChatMessage("No movies were found", new List<MovieViewModel>());
                }
                else
                {
                    ClientChatMessage? hydrated = await this.lazyMovieHydrator.Value.ToClientMessageAsync(newAssistantMessage, sessionCache);
                    turn = hydrated ?? new AssistantChatMessage("No movies were found", new List<MovieViewModel>());
                }
                return new IChatPipeline.AskV2Outcome.Ok(session.FunnyFact, turn);
            });
    }

    private async Task<T> RunPipelineAsync<T>(
        string chatId,
        string input,
        Func<T> notFound,
        Func<MovieTrackerChatSession, ConcurrentDictionary<string, MovieViewModel>, AIChatMessage?, Task<T>> hydrateAndProject)
    {
        MovieTrackerChatSession? chatSession = await this.TryLoadSessionAsync(chatId);
        if (chatSession is null)
        {
            return notFound();
        }

        ConcurrentDictionary<string, MovieViewModel> sessionCache = this.lazyMovieHydrator.Value.LoadHydrationCache(chatSession);
        AIChatMessage? newAssistantMessage = await this.RunTurnAsync(chatSession, input);

        T outcome = await hydrateAndProject(chatSession, sessionCache, newAssistantMessage);

        await this.SaveSessionAsync(chatSession, sessionCache);

        return outcome;
    }

    private async Task<MovieTrackerChatSession?> TryLoadSessionAsync(string chatId)
    {
        try
        {
            return await this.repo.GetChatSessionAsync(chatId);
        }
        catch (CosmosException ce) when (ce.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    private async Task<AIChatMessage?> RunTurnAsync(MovieTrackerChatSession chatSession, string input)
    {
        List<AIChatMessage> chatMessages = chatSession.ChatHistory;

        Task<FunnyFactResult?> funnyFactTask = this.SafeGenerateFunnyFactAsync(input);

        chatMessages.Add(new AIChatMessage(ChatRole.User, input));

        TurnState initialState = new TurnState(
            UserTurnText: input,
            Session: chatSession,
            FunnyFactTask: funnyFactTask,
            ResolverResult: null,
            FunnyFactWhenAvailable: null,
            MainAssistantMessage: null,
            CriticResult: null);

        int historyCountBefore = chatMessages.Count;
        try
        {
            Run run = await InProcessExecution.RunAsync<TurnState>(
                this.turnWorkflow.Workflow,
                initialState,
                sessionId: null,
                CancellationToken.None);

            TurnState? finalState = run.OutgoingEvents
                .OfType<WorkflowOutputEvent>()
                .Where(e => !e.IsIntermediate())
                .Select(e => e.Data)
                .OfType<TurnState>()
                .LastOrDefault();

            if (finalState?.ResolverResult != null
                && string.Equals(finalState.ResolverResult.Kind, "ambiguous", StringComparison.Ordinal)
                && !string.IsNullOrWhiteSpace(finalState.ResolverResult.ClarifyingQuestion))
            {
                chatSession.FunnyFact = null;
                string clarifyingJson = JsonSerializer.Serialize(new MovieListResponse
                {
                    SystemMessage = finalState.ResolverResult.ClarifyingQuestion,
                    MovieList = new List<MovieListItem>(),
                });
                AIChatMessage clarifying = new AIChatMessage(ChatRole.Assistant, clarifyingJson);
                chatMessages.Add(clarifying);
                return clarifying;
            }

            return finalState?.MainAssistantMessage;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AIChatMessage? mainAssistant = chatMessages
                .Skip(historyCountBefore)
                .LastOrDefault(m => m.Role == ChatRole.Assistant && !string.IsNullOrEmpty(m.Text));
            if (mainAssistant != null)
            {
                this.logger.LogWarning(ex, "Workflow failed after main agent; returning main message and keeping fact.");
                return mainAssistant;
            }
            throw;
        }
    }

    private async Task<FunnyFactResult?> SafeGenerateFunnyFactAsync(string input)
    {
        try
        {
            return await this.lazyChatPlanner.Value.GenerateEnhancedFunnyFactAsync(input);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Funny fact generation failed; answering without one");
            return null;
        }
    }

    private async Task SaveSessionAsync(
        MovieTrackerChatSession session,
        ConcurrentDictionary<string, MovieViewModel> sessionCache)
    {
        if (sessionCache.Count > HydratedMovieLimit)
        {
            this.logger.LogInformation(
                "Hydration cache for session {ChatId} holds {Count} movies; trimming to {Limit}",
                session.id, sessionCache.Count, HydratedMovieLimit);
        }

        session.HydratedMovies = sessionCache
            .Take(HydratedMovieLimit)
            .ToDictionary(entry => entry.Key, entry => entry.Value);

        await this.repo.SaveChatSessionAsync(session);
    }
}
