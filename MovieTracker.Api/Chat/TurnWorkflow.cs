using System;
using Microsoft.Agents.AI.Workflows;

namespace MovieTracker.Api.Chat;

internal sealed class TurnWorkflow
{
    public TurnWorkflow(ResolverStep resolverStep, MainAgentStep mainAgentStep, CriticStep criticStep)
    {
        ExecutorBinding resolverBinding = resolverStep.Executor.BindExecutor();
        ExecutorBinding mainBinding = mainAgentStep.Executor.BindExecutor();
        ExecutorBinding criticBinding = criticStep.Executor.BindExecutor();

        this.Workflow = new WorkflowBuilder(resolverBinding)
            .AddEdge<TurnState>(
                resolverBinding,
                mainBinding,
                condition: state => state?.ResolverResult != null
                    && !string.Equals(state.ResolverResult.Kind, "ambiguous", StringComparison.Ordinal),
                label: "non-ambiguous",
                idempotent: false)
            .AddEdge<TurnState>(
                mainBinding,
                criticBinding,
                condition: state => state?.FunnyFactWhenAvailable != null
                    && !string.IsNullOrWhiteSpace(state.FunnyFactWhenAvailable.WikipediaSummary),
                label: "has-fact-with-summary",
                idempotent: false)
            .WithOutputFrom(resolverBinding, mainBinding, criticBinding)
            .Build(validateOrphans: true);
    }

    public Workflow Workflow { get; }
}
