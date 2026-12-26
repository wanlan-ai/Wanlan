using Microsoft.Extensions.AI;

namespace Wanlan.Cli;

/// <summary>
/// 工具审批的人机交互层：harness 返回 ToolApprovalRequestContent 时，由这里询问用户并生成响应。
/// </summary>
internal sealed class ApprovalCoordinator(bool requireApproval)
{
    private readonly HashSet<string> _alwaysApproved = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>返回 null 表示用户要求中止本轮执行。</summary>
    public AIContent? Prompt(ToolApprovalRequestContent request)
    {
        var call = request.ToolCall as FunctionCallContent;
        var toolName = call?.Name ?? "unknown";

        if (!requireApproval || _alwaysApproved.Contains(toolName))
        {
            Console.WriteLine($"  [自动批准] {toolName}");
            return request.CreateResponse(true, "auto-approved");
        }

        Console.WriteLine();
        Console.WriteLine($"  需要确认: {toolName}");
        if (call?.Arguments is { Count: > 0 } arguments)
        {
            foreach (var (key, value) in arguments)
            {
                Console.WriteLine($"    {key} = {value}");
            }
        }

        while (true)
        {
            Console.Write("  允许执行? [y]是 / [n]否 / [a]本会话总是允许: ");
            var input = Console.ReadLine();
            if (input is null)
            {
                return null;
            }

            switch (input.Trim().ToLowerInvariant())
            {
                case "y" or "yes":
                    return request.CreateResponse(true);
                case "n" or "no":
                    return request.CreateResponse(false, "用户拒绝执行");
                case "a" or "always":
                    _alwaysApproved.Add(toolName);
                    Console.WriteLine($"  已记录：本会话内 {toolName} 不再询问。");
                    return request.CreateResponse(true);
                default:
                    continue;
            }
        }
    }
}
