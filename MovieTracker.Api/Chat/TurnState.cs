using System.Threading.Tasks;
using MovieTracker.Api.ChatSessions;
using MovieTracker.Api.Models;
using AIChatMessage = Microsoft.Extensions.AI.ChatMessage;

namespace MovieTracker.Api.Chat;

internal sealed record TurnState(
    string UserTurnText,
    MovieTrackerChatSession Session,
    Task<FunnyFactResult?> FunnyFactTask,
    ResolverOutcome? ResolverResult,
    FunnyFactResult? FunnyFactWhenAvailable,
    AIChatMessage? MainAssistantMessage,
    CriticVerdict? CriticResult);
