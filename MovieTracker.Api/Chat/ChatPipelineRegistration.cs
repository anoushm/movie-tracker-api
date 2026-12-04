using System;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MovieTracker.Api.Agents;
using MovieTracker.Api.Telemetry;
using MovieTracker.Api.Tools;

namespace MovieTracker.Api.Chat;

public static class ChatPipelineRegistration
{
    public static void AddChatPipeline(this IServiceCollection services)
    {
        services.AddSingleton<ChatContextReducer>();
        services.AddSingleton<UsageLogger>(sp => new UsageLogger(
            sp.GetRequiredService<ILogger<UsageLogger>>(),
            sp.GetService<ModelPricing>()));
        services.AddScoped<MovieHydrator>();
        services.AddScoped<Lazy<AIAgent>>(sp => new Lazy<AIAgent>(sp.GetRequiredService<AIAgent>));
        services.AddScoped<Lazy<ChatPlanner>>(sp => new Lazy<ChatPlanner>(sp.GetRequiredService<ChatPlanner>));
        services.AddScoped<Lazy<MovieHydrator>>(sp => new Lazy<MovieHydrator>(sp.GetRequiredService<MovieHydrator>));

        services.AddKeyedScoped<AIAgent>("resolver", (sp, _) => TitleResolverAgent.Build(
            sp.GetRequiredService<IChatClient>(),
            sp.GetRequiredService<TmdbTools>(),
            sp.GetRequiredService<ILoggerFactory>(),
            ResolverPrompt.Text));
        services.AddSingleton<CopilotClientSupervisor>();
        services.AddScoped<ResolverStep>();
        services.AddScoped<MainAgentStep>();
        services.AddScoped<CriticStep>();
        services.AddScoped<TurnWorkflow>();

        services.AddScoped<IChatPipeline, ChatPipeline>();
    }
}
