using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Compaction;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace Wanlan;

/// <summary>
/// 无状态的上下文压缩：每次调用都基于完整消息列表重建分组索引再压缩。
/// 内置 CompactionProvider 会持久化分组并做增量追加，但它通过"内容相等的最后一条消息"
/// 定位新增起点；当 Harness 每轮注入的 todo 提醒等消息内容完全相同时，增量匹配会错位，
/// 导致后续轮次的新消息被丢弃、请求只带第一轮上下文。这里改为每次全量重建，绕开该缺陷。
/// </summary>
internal sealed class StatelessCompactionProvider : AIContextProvider
{
    private readonly ContextWindowCompactionStrategy _strategy;
    private readonly ILogger _logger;

    public StatelessCompactionProvider(int maxContextWindowTokens, int maxOutputTokens, ILoggerFactory loggerFactory)
    {
        _strategy = new ContextWindowCompactionStrategy(maxContextWindowTokens, maxOutputTokens);
        _logger = loggerFactory.CreateLogger<StatelessCompactionProvider>();
    }

    protected override async ValueTask<AIContext> InvokingCoreAsync(
        InvokingContext context, CancellationToken cancellationToken = default)
    {
        var messages = context.AIContext.Messages;
        if (messages is null || !messages.Any())
        {
            return context.AIContext;
        }

        var compacted = await CompactionProvider
            .CompactAsync(_strategy, messages, _logger, cancellationToken)
            .ConfigureAwait(false);

        return new AIContext
        {
            Instructions = context.AIContext.Instructions,
            Messages = compacted.ToList(),
            Tools = context.AIContext.Tools,
        };
    }
}
