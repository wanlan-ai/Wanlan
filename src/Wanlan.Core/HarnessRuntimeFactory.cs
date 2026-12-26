using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Wanlan.Extensions;

namespace Wanlan;

/// <summary>
/// 一次装配好的运行时：Agent + 工具 + 扩展状态 + 需要释放的 MCP 连接。
/// CLI 与 Desktop 都通过它创建 Agent，保证扩展行为一致。
/// </summary>
public sealed class HarnessRuntime : IAsyncDisposable
{
    public required HarnessAgent Agent { get; init; }

    public required IList<AITool> Tools { get; init; }

    public required ExtensionRegistry Extensions { get; init; }

    public required IReadOnlyList<string> Warnings { get; init; }

    public McpToolLoadResult? Mcp { get; init; }

    public ValueTask DisposeAsync() => Mcp?.DisposeAsync() ?? ValueTask.CompletedTask;
}

public static class HarnessRuntimeFactory
{
    public static async Task<HarnessRuntime> CreateAsync(
        IChatClient chatClient,
        HarnessConfig config,
        string workspaceRoot,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken = default)
    {
        WorkspaceLayout.EnsureMigrated(workspaceRoot);

        var registry = ExtensionRegistry.Load(workspaceRoot);
        var mcp = await McpToolLoader.LoadAsync(registry, workspaceRoot, loggerFactory, cancellationToken);

        var (agent, tools) = HarnessAgentFactory.Create(
            chatClient,
            config,
            workspaceRoot,
            loggerFactory,
            mcp.Tools,
            registry.BuildInstructionBlock());

        return new HarnessRuntime
        {
            Agent = agent,
            Tools = tools,
            Extensions = registry,
            Warnings = mcp.Warnings,
            Mcp = mcp,
        };
    }
}
