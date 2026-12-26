using System.IO;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Wanlan.Tools;

namespace Wanlan;

internal static class HarnessAgentFactory
{
    /// <summary>
    /// Harness 级运行准则。与 ChatOptions.Instructions（角色/任务说明）分开：
    /// 这里描述"怎么干活"，Instructions 描述"你是谁"。
    /// </summary>
    private const string HarnessInstructions = """
        你运行在 Wanlan 中：一个基于 Microsoft Agent Framework 的自主执行环境。

        工作准则：
        1. 多步任务先用 todo 工具拆解并持续更新状态；计划模式（plan）下先给方案再动手。
        2. 需要写文件、执行命令或访问外部网络前，先说明意图和影响范围。
        3. 以工具返回的事实为准，不要臆测文件内容或命令输出。
        4. 只做必要的改动；完成后说明做了什么、如何验证、还有哪些风险。
        5. 默认使用中文回答，保持简洁。
        """;

    public static (HarnessAgent Agent, IList<AITool> CustomTools) Create(
        IChatClient chatClient,
        HarnessConfig config,
        string workspaceRoot,
        ILoggerFactory loggerFactory,
        IEnumerable<AITool>? extraTools = null,
        string? extraInstructions = null)
    {
        var customTools = WorkspaceToolsFactory.Create(workspaceRoot, config.RequireApproval);
        var tools = new List<AITool>(customTools);
        if (extraTools is not null)
        {
            tools.AddRange(extraTools);
        }

        var memoryStore = new FileSystemAgentFileStore(WorkspaceLayout.MemoryDirectory(workspaceRoot));

        var options = new HarnessAgentOptions
        {
            Name = config.AgentName,
            Description = "基于 Microsoft Agent Framework Harness 的自定义运行时",

            // 运行准则 + 插件市场注入的扩展准则
            HarnessInstructions = string.IsNullOrWhiteSpace(extraInstructions)
                ? HarnessInstructions
                : HarnessInstructions + Environment.NewLine + extraInstructions,

            // 任务指令 + 自定义工具（会与 harness 内置工具合并）
            ChatOptions = new ChatOptions
            {
                Instructions = config.Instructions,
                Tools = tools,
                MaxOutputTokens = config.MaxOutputTokens,
            },

            // 上下文压缩：内置 CompactionProvider 的增量分组在重复注入消息场景下会丢失历史，
            // 这里关掉它，改用无状态压缩 Provider（每次全量重建分组后再压缩）
            DisableCompaction = true,
            MaxContextWindowTokens = config.MaxContextWindowTokens,
            MaxOutputTokens = config.MaxOutputTokens,

            MaximumIterationsPerRequest = config.MaxIterationsPerRequest,

            // 自定义端点通常没有托管 Web 搜索工具，关掉避免无效工具调用
            DisableWebSearch = true,

            // 文件记忆直接落在 .wanlan/memory 根目录（跨会话共享），文件访问落盘到工作区
            DisableFileMemory = true,
            FileAccessStore = new FileSystemAgentFileStore(workspaceRoot),
            AIContextProviders = new AIContextProvider[]
            {
                new FileMemoryProvider(memoryStore, _ => new FileMemoryState(), null),
                new StatelessCompactionProvider(config.MaxContextWindowTokens, config.MaxOutputTokens, loggerFactory),
            },

            // 追踪源名称，供 OpenTelemetry 订阅
            OpenTelemetrySourceName = Tracing.SourceName,
        };

        var agent = chatClient.AsHarnessAgent(options, loggerFactory);
        return (agent, customTools);
    }
}
