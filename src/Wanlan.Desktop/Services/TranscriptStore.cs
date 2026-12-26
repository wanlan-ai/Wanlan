using System.IO;
using System.Text.Json;
using Wanlan.Desktop.ViewModels;

namespace Wanlan.Desktop.Services;

/// <summary>
/// 会话的界面记录。AgentSession 只保存模型上下文，界面消息在这里单独落盘，
/// 保证「恢复会话」时聊天记录也能回来。
/// </summary>
internal static class TranscriptStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = false };

    private static string PathFor(string workspaceRoot, string sessionId) =>
        WorkspaceLayout.TranscriptFile(workspaceRoot, sessionId);

    public static void Save(string workspaceRoot, string sessionId, IEnumerable<ChatItem> items)
    {
        try
        {
            var entries = items.Select(ToEntry).Where(entry => entry is not null).Cast<TranscriptEntry>().ToList();
            var path = PathFor(workspaceRoot, sessionId);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(entries, Json));
        }
        catch
        {
            // 记录失败不影响主流程
        }
    }

    public static List<ChatItem> Load(string workspaceRoot, string sessionId)
    {
        var path = PathFor(workspaceRoot, sessionId);
        if (!File.Exists(path))
        {
            return [];
        }

        try
        {
            var entries = JsonSerializer.Deserialize<List<TranscriptEntry>>(File.ReadAllText(path), Json) ?? [];
            return entries.Select(ToItem).OfType<ChatItem>().ToList();
        }
        catch
        {
            return [];
        }
    }

    public static string? Title(string workspaceRoot, string sessionId)
    {
        var path = PathFor(workspaceRoot, sessionId);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var entries = JsonSerializer.Deserialize<List<TranscriptEntry>>(File.ReadAllText(path), Json);
            var first = entries?.FirstOrDefault(entry => entry.Kind == "user" && !string.IsNullOrWhiteSpace(entry.Text));
            return first is null ? null : Shorten(first.Text, 30);
        }
        catch
        {
            return null;
        }
    }

    private static TranscriptEntry? ToEntry(ChatItem item) => item switch
    {
        UserMessageItem user => new TranscriptEntry { Kind = "user", Text = user.Text },
        AssistantMessageItem assistant => new TranscriptEntry { Kind = "assistant", Text = assistant.ToMarkdown() },
        ReasoningItem reasoning => new TranscriptEntry { Kind = "reasoning", Text = reasoning.Text },
        ToolCallItem tool => ToToolEntry(tool),
        TaskGroupItem task => new TranscriptEntry
        {
            Kind = "task",
            DurationMs = (long)Math.Round(task.Elapsed.TotalMilliseconds),
            InputTokens = task.InputTokens,
            OutputTokens = task.OutputTokens,
            Summary = task.SummaryText,
            Steps = task.Steps.Select(ToEntry).OfType<TranscriptEntry>().ToList(),
        },
        SystemNoticeItem notice => new TranscriptEntry { Kind = notice.IsError ? "error" : "notice", Text = notice.Text },
        _ => null,
    };

    private static TranscriptEntry ToToolEntry(ToolCallItem tool) => new()
    {
        Kind = "tool",
        Name = tool.Name,
        Args = tool.ArgumentsText,
        Result = tool.ResultText,
        Status = tool.Status.ToString(),
    };

    private static ToolCallItem ToToolItem(TranscriptEntry entry)
    {
        var tool = new ToolCallItem(entry.Name ?? "tool", entry.Args ?? string.Empty)
        {
            ResultText = entry.Result ?? string.Empty,
        };
        tool.Status = Enum.TryParse<ToolStatus>(entry.Status, out var status) ? status : ToolStatus.Done;
        return tool;
    }

    private static ChatItem? ToItem(TranscriptEntry entry)
    {
        switch (entry.Kind)
        {
            case "user":
                return new UserMessageItem(entry.Text);
            case "assistant":
                return AssistantMessageItem.FromMarkdown(entry.Text);
            case "reasoning":
                return ReasoningItem.FromHistory(entry.Text);
            case "tool":
                return ToToolItem(entry);
            case "task":
                return TaskGroupItem.FromHistory(
                    TimeSpan.FromMilliseconds(entry.DurationMs ?? 0),
                    entry.InputTokens ?? 0,
                    entry.OutputTokens ?? 0,
                    entry.Summary,
                    (entry.Steps ?? []).Select(ToItem).OfType<ChatItem>());
            case "notice":
                return new SystemNoticeItem(entry.Text);
            case "error":
                return new SystemNoticeItem(entry.Text, isError: true);
            default:
                return null;
        }
    }

    private static string Shorten(string text, int max)
    {
        var single = text.ReplaceLineEndings(" ").Trim();
        return single.Length <= max ? single : single[..max] + "…";
    }

    private sealed class TranscriptEntry
    {
        public string Kind { get; set; } = string.Empty;
        public string Text { get; set; } = string.Empty;
        public string? Name { get; set; }
        public string? Args { get; set; }
        public string? Result { get; set; }
        public string? Status { get; set; }
        public double? DurationMs { get; set; }
        public long? InputTokens { get; set; }
        public long? OutputTokens { get; set; }
        public string? Summary { get; set; }
        public List<TranscriptEntry>? Steps { get; set; }
    }
}
