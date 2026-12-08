using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using MovieTracker.Api.Tools;

namespace MovieTracker.Api.Agents;

public static class TitleResolverAgent
{
    public static AIAgent Build(IChatClient chatClient, TmdbTools tmdbTools, ILoggerFactory loggerFactory, string instructions)
    {
        return chatClient.AsAIAgent(
            new ChatClientAgentOptions
            {
                Name = "MovieTracker.Api.Resolver",
                ChatOptions = new ChatOptions
                {
                    Instructions = instructions,
                    Tools =
                    [
                        AIFunctionFactory.Create(tmdbTools.SearchMovies),
                        AIFunctionFactory.Create(tmdbTools.SearchForPeople),
                    ],
                },
            },
            loggerFactory);
    }
}
