using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GitHub.Copilot;
using Microsoft.Agents.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace MovieTracker.Api.Chat;

internal sealed class CopilotClientSupervisor : IAsyncDisposable
{
    private const string ExpectedModelId = "claude-haiku-5.5";

    private readonly IConfiguration configuration;
    private readonly ILoggerFactory loggerFactory;
    private readonly ILogger<CopilotClientSupervisor> logger;

    private Lazy<Task<CopilotClient>> lazyClient;

    public CopilotClientSupervisor(
        IConfiguration configuration,
        ILoggerFactory loggerFactory,
        ILogger<CopilotClientSupervisor> logger)
    {
        this.configuration = configuration;
        this.loggerFactory = loggerFactory;
        this.logger = logger;
        this.lazyClient = new Lazy<Task<CopilotClient>>(this.InitAsync, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public async ValueTask<(CopilotClient? client, string? modelId)> TryGetClientAsync(CancellationToken ct)
    {
        Lazy<Task<CopilotClient>> observed = this.lazyClient;
        try
        {
            CopilotClient client = await observed.Value.WaitAsync(ct).ConfigureAwait(false);
            return (client, ExpectedModelId);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Copilot client init failed; next turn will retry.");
            Lazy<Task<CopilotClient>> replacement = new Lazy<Task<CopilotClient>>(this.InitAsync, LazyThreadSafetyMode.ExecutionAndPublication);
            Interlocked.CompareExchange(ref this.lazyClient, replacement, observed);
            return (null, null);
        }
    }

    public async ValueTask<AIAgent?> BuildCriticAsync(CancellationToken ct)
    {
        (CopilotClient? client, string? modelId) = await this.TryGetClientAsync(ct).ConfigureAwait(false);
        if (client == null)
        {
            return null;
        }
        SessionConfig sessionConfig = new SessionConfig
        {
            SessionId = Guid.NewGuid().ToString("n"),
            Name = "MovieTracker.Api.Critic",
            Model = modelId!,
        };
        return CopilotClientExtensions.AsAIAgent(
            client,
            sessionConfig,
            ownsClient: false,
            id: null,
            name: "MovieTracker.Api.Critic",
            description: null);
    }

    public async ValueTask DisposeAsync()
    {
        Lazy<Task<CopilotClient>> current = this.lazyClient;
        if (!current.IsValueCreated)
        {
            return;
        }
        Task<CopilotClient> initTask = current.Value;
        if (!initTask.IsCompleted)
        {
            try
            {
                CopilotClient inFlight = await initTask.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                await inFlight.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                this.logger.LogWarning(ex, "CopilotClient init did not complete before shutdown; subprocess will be reaped by the host process.");
            }
            return;
        }
        if (initTask.IsCompletedSuccessfully)
        {
            try
            {
                await initTask.Result.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                this.logger.LogWarning(ex, "CopilotClient disposal threw during shutdown.");
            }
        }
    }

    private async Task<CopilotClient> InitAsync()
    {
        string? token = this.configuration["GitHubCopilot:Token"];
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new InvalidOperationException("GitHubCopilot:Token is not configured");
        }

        CopilotClientOptions options = new CopilotClientOptions
        {
            GitHubToken = token,
            UseLoggedInUser = false,
            Logger = this.loggerFactory.CreateLogger("GitHub.Copilot.CopilotClient"),
        };

        CopilotClient client = new CopilotClient(options);
        try
        {
            await client.StartAsync(CancellationToken.None).ConfigureAwait(false);
            System.Collections.Generic.IList<ModelInfo> models = await client.ListModelsAsync(CancellationToken.None).ConfigureAwait(false);
            if (!models.Any(m => string.Equals(m.Id, ExpectedModelId, StringComparison.Ordinal)))
            {
                throw new InvalidOperationException($"Model '{ExpectedModelId}' not available");
            }
            return client;
        }
        catch
        {
            await client.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}
