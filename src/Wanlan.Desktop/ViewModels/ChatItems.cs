using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using Microsoft.Extensions.AI;

namespace Wanlan.Desktop.ViewModels;

internal abstract class ChatItem : ObservableObject
{
}

internal sealed class UserMessageItem(string text) : ChatItem
{
    public string Text { get; } = text;

    public string Time { get; } = DateTime.Now.ToString("HH:mm");
}

/// <summary>助手消息：保存原始 Markdown，由 MarkdownView 渲染（含代码块），流式更新时整体重解析。</summary>
internal sealed class AssistantMessageItem : ChatItem
{
    private readonly StringBuilder _markdown = new();

    /// <summary>是否已插入消息列表：延迟到第一段文本出现时再插入，保证在工具卡片之后。</summary>
    public bool IsAttached { get; set; }

    public string Markdown => _markdown.ToString();

    public void Append(string delta)
    {
        if (string.IsNullOrEmpty(delta))
        {
            return;
        }

        _markdown.Append(delta);
        OnPropertyChanged(nameof(Markdown));
    }

    /// <summary>把消息还原成 Markdown，用于界面记录持久化。</summary>
    public string ToMarkdown() => _markdown.ToString();

    public static AssistantMessageItem FromMarkdown(string markdown)
    {
        var item = new AssistantMessageItem();
        item.Append(markdown);
        return item;
    }
}

/// <summary>思考过程（reasoning）：流式追加，思考结束后自动折叠，可点击标题重新展开。</summary>
internal sealed class ReasoningItem : ChatItem
{
    private readonly StringBuilder _text = new();
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private bool _isThinking = true;
    private bool _isExpanded = true;
    private double? _elapsedSeconds;

    public string Text => _text.ToString();

    public bool IsThinking
    {
        get => _isThinking;
        private set
        {
            if (SetProperty(ref _isThinking, value))
            {
                OnPropertyChanged(nameof(HeaderText));
            }
        }
    }

    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetProperty(ref _isExpanded, value);
    }

    /// <summary>折叠栏右侧状态：思考中… / 已思考 3s。</summary>
    public string HeaderText => _isThinking
        ? "思考中…"
        : _elapsedSeconds is { } seconds
            ? $"已思考 {Math.Max(1, (int)Math.Round(seconds))}s"
            : string.Empty;

    public void Append(string delta)
    {
        if (string.IsNullOrEmpty(delta))
        {
            return;
        }

        _text.Append(delta);
        OnPropertyChanged(nameof(Text));
    }

    /// <summary>思考结束：记录耗时并自动折叠（用户仍可点击展开）。</summary>
    public void Finish()
    {
        if (!_isThinking)
        {
            return;
        }

        _watch.Stop();
        _elapsedSeconds = _watch.Elapsed.TotalSeconds;
        IsExpanded = false;
        IsThinking = false;
    }

    /// <summary>从历史记录恢复：没有流式与耗时，默认折叠。</summary>
    public static ReasoningItem FromHistory(string text)
    {
        var item = new ReasoningItem();
        item._watch.Stop();
        item._isThinking = false;
        item._elapsedSeconds = null;
        item._isExpanded = false;
        item.Append(text);
        return item;
    }
}

internal enum ToolStatus
{
    Running,
    Done,
    Failed,
    Rejected,
}

internal sealed class ToolCallItem : ChatItem
{
    private string _resultText = string.Empty;
    private ToolStatus _status = ToolStatus.Running;
    private bool _isExpanded;

    public ToolCallItem(string name, string argumentsText, string callId = "")
    {
        Name = name;
        ArgumentsText = argumentsText;
        CallId = callId;
    }

    public string CallId { get; }

    public string Name { get; }

    public string ArgumentsText { get; }

    public bool HasArguments => ArgumentsText.Length > 0;

    public string ResultText
    {
        get => _resultText;
        set
        {
            if (SetProperty(ref _resultText, value))
            {
                OnPropertyChanged(nameof(HasResult));
            }
        }
    }

    public bool HasResult => _resultText.Length > 0;

    public ToolStatus Status
    {
        get => _status;
        set
        {
            if (SetProperty(ref _status, value))
            {
                OnPropertyChanged(nameof(StatusText));
                OnPropertyChanged(nameof(StatusBrush));
            }
        }
    }

    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetProperty(ref _isExpanded, value);
    }

    public string StatusText => _status switch
    {
        ToolStatus.Running => "运行中",
        ToolStatus.Done => "完成",
        ToolStatus.Failed => "失败",
        ToolStatus.Rejected => "已拒绝",
        _ => string.Empty,
    };

    public Brush StatusBrush => _status switch
    {
        ToolStatus.Running => (Brush)Application.Current.Resources["WarningBrush"],
        ToolStatus.Done => (Brush)Application.Current.Resources["SuccessBrush"],
        ToolStatus.Failed => (Brush)Application.Current.Resources["DangerBrush"],
        ToolStatus.Rejected => (Brush)Application.Current.Resources["DangerBrush"],
        _ => Brushes.Gray,
    };
}

/// <summary>
/// 一轮带工具调用的任务：折叠汇总耗时、token 与各类操作数量，展开后逐条查看工具卡片。
/// 运行中展开显示实时步骤，任务结束后自动折叠。
/// </summary>
internal sealed class TaskGroupItem : ChatItem
{
    private static readonly (string Key, string First, string Other)[] CategoryLabels =
    [
        ("create", "已创建 {0} 个文件", "创建 {0} 个文件"),
        ("edit", "已编辑 {0} 个文件", "编辑 {0} 个文件"),
        ("delete", "已删除 {0} 个文件", "删除 {0} 个文件"),
        ("read", "已读取 {0} 个文件", "读取 {0} 个文件"),
        ("search", "已搜索 {0} 次文件", "搜索 {0} 次文件"),
        ("command", "已执行 {0} 条命令", "执行 {0} 条命令"),
        ("network", "已发起 {0} 次网络请求", "发起 {0} 次网络请求"),
        ("memory", "已读写记忆 {0} 次", "读写记忆 {0} 次"),
        ("todo", "已更新待办 {0} 次", "更新待办 {0} 次"),
        ("other", "已调用其他工具 {0} 次", "调用其他工具 {0} 次"),
    ];

    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly Dictionary<string, int> _counts = new(StringComparer.Ordinal);
    private bool _isRunning = true;
    private bool _isExpanded = true;
    private TimeSpan _elapsed;
    private long _inputTokens;
    private long _outputTokens;
    private string _summaryText = string.Empty;

    public ObservableCollection<ChatItem> Steps { get; } = [];

    public bool IsRunning
    {
        get => _isRunning;
        private set
        {
            if (SetProperty(ref _isRunning, value))
            {
                OnPropertyChanged(nameof(HeaderText));
            }
        }
    }

    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetProperty(ref _isExpanded, value);
    }

    public TimeSpan Elapsed => _elapsed;

    public long InputTokens => _inputTokens;

    public long OutputTokens => _outputTokens;

    /// <summary>折叠栏标题：任务耗时 5h1m20s / 任务进行中 · 已耗时 3s。</summary>
    public string HeaderText => _isRunning
        ? $"任务进行中 · 已耗时 {FormatDuration(_watch.Elapsed)}"
        : $"任务耗时 {FormatDuration(_elapsed)}";

    /// <summary>折叠栏右侧 token 用量：输入 11469 / 输出 203 tokens。</summary>
    public string TokenText => _inputTokens == 0 && _outputTokens == 0
        ? string.Empty
        : $"输入 {_inputTokens} / 输出 {_outputTokens} tokens";

    /// <summary>分隔线下的聚合摘要：已创建 6 个文件，编辑 1 个文件，…。</summary>
    public string SummaryText
    {
        get => _summaryText;
        private set => SetProperty(ref _summaryText, value);
    }

    /// <summary>把本轮已产生的思考过程挂进任务组，随任务一起折叠。</summary>
    public void Attach(ReasoningItem reasoning) => Steps.Add(reasoning);

    public void AddStep(ToolCallItem step)
    {
        Steps.Add(step);
        var category = CategoryOf(step.Name);
        _counts[category] = _counts.GetValueOrDefault(category) + 1;
        SummaryText = BuildSummary();
    }

    /// <summary>任务结束：记录耗时与 token 并自动折叠。</summary>
    public void Finish(TimeSpan elapsed, long inputTokens, long outputTokens)
    {
        if (!_isRunning)
        {
            return;
        }

        _watch.Stop();
        _elapsed = elapsed;
        _inputTokens = inputTokens;
        _outputTokens = outputTokens;
        IsRunning = false;
        IsExpanded = false;
        OnPropertyChanged(nameof(Elapsed));
        OnPropertyChanged(nameof(InputTokens));
        OnPropertyChanged(nameof(OutputTokens));
        OnPropertyChanged(nameof(TokenText));
    }

    /// <summary>从界面记录恢复：默认折叠，保留原有耗时、token 与摘要。</summary>
    public static TaskGroupItem FromHistory(
        TimeSpan elapsed,
        long inputTokens,
        long outputTokens,
        string? summary,
        IEnumerable<ChatItem> steps)
    {
        var item = new TaskGroupItem();
        foreach (var step in steps)
        {
            item.Steps.Add(step);
            if (step is ToolCallItem tool)
            {
                var category = CategoryOf(tool.Name);
                item._counts[category] = item._counts.GetValueOrDefault(category) + 1;
            }
        }

        item._watch.Stop();
        item._isExpanded = false;
        item._isRunning = false;
        item._elapsed = elapsed;
        item._inputTokens = inputTokens;
        item._outputTokens = outputTokens;
        item._summaryText = string.IsNullOrWhiteSpace(summary) ? item.BuildSummary() : summary;
        return item;
    }

    private static string CategoryOf(string toolName) => toolName switch
    {
        "file_access_write" => "create",
        "file_access_edit" => "edit",
        "file_access_delete" => "delete",
        "file_access_read" or "file_access_read_lines" or "file_access_ls" => "read",
        "search_text" or "file_access_glob" or "file_access_grep" => "search",
        "run_shell" => "command",
        "http_get" => "network",
        "file_memory_write" or "file_memory_read" or "file_memory_read_lines" or "file_memory_ls" or "file_memory_search" => "memory",
        _ when toolName.StartsWith("todo", StringComparison.OrdinalIgnoreCase) => "todo",
        _ => "other",
    };

    private string BuildSummary()
    {
        var clauses = new List<string>();
        foreach (var (key, first, other) in CategoryLabels)
        {
            if (_counts.TryGetValue(key, out var count) && count > 0)
            {
                clauses.Add(string.Format(clauses.Count == 0 ? first : other, count));
            }
        }

        return string.Join("，", clauses);
    }

    private static string FormatDuration(TimeSpan elapsed)
    {
        var total = elapsed < TimeSpan.Zero ? TimeSpan.Zero : elapsed;
        var hours = (int)total.TotalHours;
        if (hours > 0)
        {
            return $"{hours}h{total.Minutes}m{total.Seconds}s";
        }

        if (total.Minutes > 0)
        {
            return $"{total.Minutes}m{total.Seconds}s";
        }

        return $"{Math.Max(1, (int)Math.Round(total.TotalSeconds))}s";
    }
}

internal enum ApprovalDecision
{
    Approved,
    Rejected,
    AlwaysApproved,
    Cancelled,
}

internal sealed class ApprovalItem : ChatItem
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly TaskCompletionSource<ApprovalDecision> _completion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private bool _isPending = true;
    private string _decisionText = string.Empty;

    public ApprovalItem(ToolApprovalRequestContent request, FunctionCallContent? call)
    {
        Request = request;
        ToolName = call?.Name ?? "unknown";
        ArgumentsText = call?.Arguments is { Count: > 0 } arguments
            ? JsonSerializer.Serialize(arguments, Json)
            : string.Empty;
    }

    public ToolApprovalRequestContent Request { get; }

    public string ToolName { get; }

    public string ArgumentsText { get; }

    public bool HasArguments => ArgumentsText.Length > 0;

    public bool IsPending
    {
        get => _isPending;
        private set
        {
            if (SetProperty(ref _isPending, value))
            {
                OnPropertyChanged(nameof(IsDecided));
            }
        }
    }

    public bool IsDecided => !_isPending;

    public string DecisionText
    {
        get => _decisionText;
        private set => SetProperty(ref _decisionText, value);
    }

    public Task<ApprovalDecision> WaitAsync(CancellationToken cancellationToken)
    {
        cancellationToken.Register(() => _completion.TrySetResult(ApprovalDecision.Cancelled));
        return _completion.Task;
    }

    public void Resolve(ApprovalDecision decision)
    {
        if (!IsPending)
        {
            return;
        }

        DecisionText = decision switch
        {
            ApprovalDecision.Approved => "已允许",
            ApprovalDecision.Rejected => "已拒绝",
            ApprovalDecision.AlwaysApproved => "已允许（本会话总是允许）",
            _ => "已取消",
        };
        IsPending = false;
        _completion.TrySetResult(decision);
    }
}

internal sealed class SystemNoticeItem(string text, bool isError = false) : ChatItem
{
    public string Text { get; } = text;

    public bool IsError { get; } = isError;
}

internal sealed class TodoDisplayItem : ObservableObject
{
    public int Id { get; init; }

    public string Title { get; init; } = string.Empty;

    public bool IsComplete { get; init; }

    public string Glyph => IsComplete ? "\u2713" : "\u25CB";

    public TextDecorationCollection Decorations => IsComplete ? TextDecorations.Strikethrough : [];

    public Brush GlyphBrush => IsComplete
        ? (Brush)Application.Current.Resources["SuccessBrush"]
        : (Brush)Application.Current.Resources["TextMutedBrush"];
}

internal sealed class SessionListItem : ObservableObject
{
    private bool _isPinned;
    private bool _isArchived;
    private bool _isActive;
    private bool _isDropBefore;
    private bool _isDropAfter;

    public SessionListItem(string id, string title, DateTimeOffset updatedAt, bool pinned = false, bool archived = false)
    {
        Id = id;
        Title = title;
        UpdatedAt = updatedAt.ToLocalTime().ToString("MM-dd HH:mm");
        _isPinned = pinned;
        _isArchived = archived;
    }

    public string Id { get; }

    public string Title { get; }

    public string UpdatedAt { get; }

    public bool IsPinned
    {
        get => _isPinned;
        set
        {
            if (SetProperty(ref _isPinned, value))
            {
                OnPropertyChanged(nameof(PinActionText));
            }
        }
    }

    public bool IsArchived
    {
        get => _isArchived;
        set
        {
            if (SetProperty(ref _isArchived, value))
            {
                OnPropertyChanged(nameof(ArchiveActionText));
            }
        }
    }

    public bool IsActive
    {
        get => _isActive;
        set => SetProperty(ref _isActive, value);
    }

    /// <summary>拖拽排序时，插入位置落在该条目上方。</summary>
    public bool IsDropBefore
    {
        get => _isDropBefore;
        set => SetProperty(ref _isDropBefore, value);
    }

    /// <summary>拖拽排序时，插入位置落在该条目下方。</summary>
    public bool IsDropAfter
    {
        get => _isDropAfter;
        set => SetProperty(ref _isDropAfter, value);
    }

    /// <summary>置顶按钮文案：已置顶时显示「取消置顶」。</summary>
    public string PinActionText => IsPinned ? "取消置顶" : "置顶";

    /// <summary>归档按钮文案：已归档时显示「取消归档」。</summary>
    public string ArchiveActionText => IsArchived ? "取消归档" : "归档";

    public string ArchiveBadge => IsArchived ? "已归档" : string.Empty;
}
