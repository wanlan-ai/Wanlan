using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace Wanlan.Cli;

/// <summary>控制台流式 REPL：负责渲染、slash 命令、审批暂停与会话持久化。</summary>
internal sealed class ConsoleRepl : IAsyncDisposable
{
    private const int MaxApprovalRounds = 16;

    private readonly AIAgent _agent;
    private readonly HarnessConfig _config;
    private readonly SessionStore _sessions;
    private readonly ApprovalCoordinator _approvals;
    private readonly IList<AITool> _tools;
    private readonly HashSet<string> _renderedCalls = new(StringComparer.Ordinal);

    private AgentSession _session;
    private bool _lineOpen;

    private ConsoleRepl(AIAgent agent, HarnessConfig config, IList<AITool> tools, SessionStore sessions, AgentSession session)
    {
        _agent = agent;
        _config = config;
        _sessions = sessions;
        _approvals = new ApprovalCoordinator(config.RequireApproval);
        _tools = tools;
        _session = session;
    }

    public static async Task<ConsoleRepl> CreateAsync(
        AIAgent agent, HarnessConfig config, string workspaceRoot, IList<AITool> tools)
    {
        var store = new SessionStore(agent, workspaceRoot);
        AgentSession session;
        if (!string.IsNullOrWhiteSpace(config.SessionId))
        {
            session = await store.TryLoadAsync(config.SessionId)
                      ?? throw new InvalidOperationException($"找不到会话 {config.SessionId}");
        }
        else
        {
            session = await store.CreateNewAsync();
        }

        return new ConsoleRepl(agent, config, tools, store, session);
    }

    private string CurrentSessionId => _sessions.CurrentId;

    public async Task RunAsync()
    {
        Console.OutputEncoding = Encoding.UTF8;
        PrintBanner();

        while (true)
        {
            Console.Write("\n你 > ");
            var input = Console.ReadLine();
            if (input is null)
            {
                break;
            }

            input = input.Trim();
            if (input.Length == 0)
            {
                continue;
            }

            if (input.StartsWith('/'))
            {
                if (!await HandleCommandAsync(input))
                {
                    break;
                }

                continue;
            }

            await RunTurnAsync(input);
        }

        await _sessions.SaveAsync(_session);
        Console.WriteLine($"\n会话已保存: {_sessions.CurrentPath}");
    }

    private async Task RunTurnAsync(string input)
    {
        _renderedCalls.Clear();
        _lineOpen = false;

        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler handler = (_, e) =>
        {
            e.Cancel = true;
            cancellation.Cancel();
        };
        Console.CancelKeyPress += handler;

        var stopwatch = Stopwatch.StartNew();
        var usage = new UsageAccumulator();

        try
        {
            object message = input;

            for (var round = 0; round < MaxApprovalRounds; round++)
            {
                var approvals = new List<ToolApprovalRequestContent>();
                var seenRequests = new HashSet<string>(StringComparer.Ordinal);

                await foreach (var update in StreamAsync(message, cancellation.Token))
                {
                    Render(update, approvals, seenRequests, usage);
                }

                EndLine();

                if (approvals.Count == 0)
                {
                    break;
                }

                var responses = new List<AIContent>(approvals.Count);
                var aborted = false;
                foreach (var request in approvals)
                {
                    var response = _approvals.Prompt(request);
                    if (response is null)
                    {
                        aborted = true;
                        break;
                    }

                    responses.Add(response);
                }

                if (aborted)
                {
                    Console.WriteLine("  已中止本轮执行。");
                    break;
                }

                message = new ChatMessage(ChatRole.User, responses);
            }

            await _sessions.SaveAsync(_session, cancellation.Token);
            Console.ForegroundColor = ConsoleColor.DarkGray;
            Console.WriteLine($"  [{stopwatch.Elapsed.TotalSeconds:F1}s{usage.Describe()}]");
            Console.ResetColor();
        }
        catch (OperationCanceledException)
        {
            EndLine();
            Console.WriteLine("  已中断（Ctrl+C）。");
        }
        catch (Exception ex)
        {
            EndLine();
            Console.WriteLine($"  运行失败: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            Console.CancelKeyPress -= handler;
        }
    }

    private IAsyncEnumerable<AgentResponseUpdate> StreamAsync(object message, CancellationToken cancellationToken) =>
        message switch
        {
            string text => _agent.RunStreamingAsync(text, _session, cancellationToken: cancellationToken),
            ChatMessage chatMessage => _agent.RunStreamingAsync(chatMessage, _session, cancellationToken: cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(message)),
        };

    private void Render(
        AgentResponseUpdate update,
        List<ToolApprovalRequestContent> approvals,
        HashSet<string> seenRequests,
        UsageAccumulator usage)
    {
        foreach (var content in update.Contents)
        {
            switch (content)
            {
                case TextContent { Text.Length: > 0 } text:
                    Console.Write(text.Text);
                    _lineOpen = !text.Text.EndsWith('\n');
                    break;

                case FunctionCallContent call when !call.InformationalOnly:
                    if (!_renderedCalls.Add(call.CallId))
                    {
                        break;
                    }

                    EndLine();
                    Console.ForegroundColor = ConsoleColor.DarkCyan;
                    Console.WriteLine($"  -> {call.Name}({FormatArguments(call)})");
                    Console.ResetColor();
                    break;

                case FunctionResultContent result:
                    if (!_renderedCalls.Add($"result:{result.CallId}"))
                    {
                        break;
                    }

                    EndLine();
                    Console.ForegroundColor = ConsoleColor.DarkGray;
                    Console.WriteLine($"  <- {OneLine(result.Result?.ToString(), 220)}");
                    Console.ResetColor();
                    break;

                case UsageContent { Details: { } details }:
                    usage.Add(details);
                    break;

                case ToolApprovalRequestContent request when seenRequests.Add(request.RequestId):
                    approvals.Add(request);
                    break;
            }
        }
    }

    private async Task<bool> HandleCommandAsync(string line)
    {
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        switch (parts[0].ToLowerInvariant())
        {
            case "/exit" or "/quit":
                return false;

            case "/help":
                PrintCommands();
                return true;

            case "/new":
                _session = await _sessions.CreateNewAsync(parts.Length > 1 ? parts[1] : null);
                Console.WriteLine($"  新会话: {_sessions.CurrentId}");
                return true;

            case "/save":
                await _sessions.SaveAsync(_session);
                Console.WriteLine($"  已保存: {_sessions.CurrentPath}");
                return true;

            case "/sessions":
                var sessions = _sessions.List();
                if (sessions.Count == 0)
                {
                    Console.WriteLine("  （暂无历史会话）");
                }
                else
                {
                    foreach (var (id, updatedAt) in sessions.Take(20))
                    {
                        var marker = id == _sessions.CurrentId ? "*" : " ";
                        Console.WriteLine($"  {marker} {id}  {updatedAt.ToLocalTime():yyyy-MM-dd HH:mm}");
                    }
                }

                return true;

            case "/resume":
                if (parts.Length < 2)
                {
                    Console.WriteLine("  用法: /resume <session-id>");
                    return true;
                }

                var restored = await _sessions.TryLoadAsync(parts[1]);
                if (restored is null)
                {
                    Console.WriteLine($"  找不到会话 {parts[1]}");
                    return true;
                }

                _session = restored;
                Console.WriteLine($"  已恢复会话: {_sessions.CurrentId}");
                return true;

            case "/todos":
                await PrintTodosAsync();
                return true;

            case "/mode":
                await HandleModeAsync(parts);
                return true;

            case "/tools":
                foreach (var tool in _tools)
                {
                    Console.WriteLine($"  - {tool.Name}");
                }

                Console.WriteLine("  （另有 harness 内置工具：todo / mode / 文件读写 / 文件记忆等）");
                return true;

            case "/clear":
                Console.Clear();
                return true;

            default:
                Console.WriteLine("  未知命令，输入 /help 查看可用命令。");
                return true;
        }
    }

    private async Task PrintTodosAsync()
    {
        var provider = _agent.GetService<TodoProvider>();
        if (provider is null)
        {
            Console.WriteLine("  TodoProvider 未启用。");
            return;
        }

        var todos = await provider.GetAllTodosAsync(_session);
        if (todos.Count == 0)
        {
            Console.WriteLine("  （暂无 todo）");
            return;
        }

        foreach (var todo in todos)
        {
            Console.WriteLine($"  [{(todo.IsComplete ? 'x' : ' ')}] #{todo.Id} {todo.Title}");
        }
    }

    private async Task HandleModeAsync(string[] parts)
    {
        var provider = _agent.GetService<AgentModeProvider>();
        if (provider is null)
        {
            Console.WriteLine("  AgentModeProvider 未启用。");
            return;
        }

        if (parts.Length == 1)
        {
            Console.WriteLine($"  当前模式: {await provider.GetModeAsync(_session)}");
            return;
        }

        var mode = parts[1].ToLowerInvariant();
        try
        {
            await provider.SetModeAsync(_session, mode);
            Console.WriteLine($"  模式已切换: {await provider.GetModeAsync(_session)}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  切换失败: {ex.Message}（可用模式: plan / execute）");
        }
    }

    private void PrintBanner()
    {
        Console.ForegroundColor = ConsoleColor.Cyan;
        Console.WriteLine("Wanlan · Microsoft Agent Framework Harness");
        Console.ResetColor();
        Console.WriteLine($"  model    : {_config.Model}");
        Console.WriteLine($"  endpoint : {_config.Endpoint}");
        Console.WriteLine($"  workdir  : {Path.GetFullPath(_config.WorkingDirectory)}");
        Console.WriteLine($"  session  : {CurrentSessionId}");
        Console.WriteLine($"  approval : {(_config.RequireApproval ? "开启（危险工具需确认）" : "已关闭")}");
        Console.WriteLine($"  tracing  : {(_config.EnableTracing ? "控制台 span" : "关闭")}");
        if (!_config.RequireApproval)
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine("  警告: 已关闭审批，shell 工具将直接执行。");
            Console.ResetColor();
        }

        Console.WriteLine("  输入 /help 查看命令，Ctrl+C 中断当前轮次。");
    }

    private static void PrintCommands()
    {
        Console.WriteLine("""
          /help              显示命令
          /new [id]          新建会话
          /sessions          列出历史会话
          /resume <id>       恢复会话
          /save              立即保存会话
          /todos             查看 todo 列表
          /mode [plan|execute]  查看或切换计划/执行模式
          /tools             列出自定义工具
          /clear             清屏
          /exit              退出
        """);
    }

    private void EndLine()
    {
        if (_lineOpen)
        {
            Console.WriteLine();
            _lineOpen = false;
        }
    }

    private static string FormatArguments(FunctionCallContent call)
    {
        if (call.Arguments is not { Count: > 0 } arguments)
        {
            return string.Empty;
        }

        var text = JsonSerializer.Serialize(arguments.ToDictionary(entry => entry.Key, entry => entry.Value));
        return OneLine(text, 160);
    }

    private static string OneLine(string? value, int max)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var single = value.ReplaceLineEndings(" ").Trim();
        return single.Length <= max ? single : single[..max] + "…";
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await _sessions.SaveAsync(_session);
        }
        catch
        {
            // 退出阶段保存失败不影响进程结束
        }
    }

    private sealed class UsageAccumulator
    {
        private long _input;
        private long _output;

        public void Add(UsageDetails details)
        {
            _input += details.InputTokenCount ?? 0;
            _output += details.OutputTokenCount ?? 0;
        }

        public string Describe() =>
            _input == 0 && _output == 0 ? string.Empty : $" · 输入 {_input} / 输出 {_output} tokens";
    }
}
