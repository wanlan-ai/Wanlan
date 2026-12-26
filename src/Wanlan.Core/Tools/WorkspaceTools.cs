using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;

namespace Wanlan.Tools;

/// <summary>
/// 自定义工具：全部以工作区为边界。只读工具直接执行，shell 执行需人工批准（由工厂包裹）。
/// </summary>
internal sealed class WorkspaceTools(string root)
{
    private const int MaxOutputChars = 6_000;
    private const int MaxHttpChars = 8_000;

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    /// <summary>
    /// 子进程输出编码：Windows 控制台默认 ANSI（中文系统为 GBK），按 UTF-8 解码会变成乱码，
    /// 因此跟随系统 OEM 代码页；其他平台用 UTF-8。
    /// </summary>
    private static readonly Encoding ConsoleEncoding = ResolveConsoleEncoding();

    private static Encoding ResolveConsoleEncoding()
    {
        if (!OperatingSystem.IsWindows())
        {
            return Encoding.UTF8;
        }

        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
        }
        catch
        {
            return Encoding.UTF8;
        }
    }

    private static readonly string[] SkippedDirectories = [".git", ".wanlan", "bin", "obj", "node_modules", ".vs"];

    private static readonly Regex[] DenyList =
    [
        new(@"\brm\s+(-\w+\s+)*-?\w*[rf]\w*", RegexOptions.IgnoreCase),
        new(@"\bsudo\b", RegexOptions.IgnoreCase),
        new(@"\bRemove-Item\b.*-Recurse", RegexOptions.IgnoreCase),
        new(@"\bformat\s+[a-z]:", RegexOptions.IgnoreCase),
        new(@"\bshutdown\b|\breboot\b", RegexOptions.IgnoreCase),
        new(@"\bpush\b.*(--force|-f)\b", RegexOptions.IgnoreCase),
    ];

    [Description("获取指定时区的当前日期与时间，用于时间敏感的任务。")]
    public string GetCurrentTime(
        [Description("IANA 时区 id，例如 Asia/Shanghai 或 UTC")] string timeZoneId = "Asia/Shanghai")
    {
        try
        {
            var zone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
            var now = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone);
            return $"{now:yyyy-MM-dd HH:mm:ss} ({timeZoneId}, UTC{now.Offset:hh\\:mm})";
        }
        catch (TimeZoneNotFoundException)
        {
            return $"未知时区: {timeZoneId}";
        }
    }

    [Description("在工作区内按正则表达式搜索文本，返回“相对路径:行号: 内容”。")]
    public string SearchText(
        [Description("正则表达式")] string pattern,
        [Description("文件名通配符，例如 *.cs；默认 *")] string glob = "*",
        [Description("最多返回的匹配条数")] int maxResults = 50)
    {
        Regex regex;
        try
        {
            regex = new Regex(pattern, RegexOptions.CultureInvariant);
        }
        catch (ArgumentException ex)
        {
            return $"正则表达式无效: {ex.Message}";
        }

        var results = new List<string>();
        foreach (var file in EnumerateFiles(glob))
        {
            var info = new FileInfo(file);
            if (info.Length > 1_000_000)
            {
                continue;
            }

            var relative = Path.GetRelativePath(root, file);
            var lineNumber = 0;
            foreach (var line in File.ReadLines(file))
            {
                lineNumber++;
                if (!regex.IsMatch(line))
                {
                    continue;
                }

                results.Add($"{relative}:{lineNumber}: {line.Trim()}");
                if (results.Count >= maxResults)
                {
                    return string.Join(Environment.NewLine, results) + Environment.NewLine + $"（已截断到 {maxResults} 条）";
                }
            }
        }

        return results.Count == 0 ? "未找到匹配。" : string.Join(Environment.NewLine, results);
    }

    [Description("发起 HTTP GET 请求并返回响应正文（截断到 8000 字符），用于查阅文档或验证接口。")]
    public async Task<string> HttpGet(
        [Description("http 或 https 地址")] string url,
        CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return "只支持 http/https 绝对地址。";
        }

        try
        {
            using var response = await Http.GetAsync(uri, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            return $"HTTP {(int)response.StatusCode}{Environment.NewLine}{Truncate(body, MaxHttpChars)}";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return $"请求失败: {ex.GetType().Name}: {ex.Message}";
        }
    }

    [Description("在工作目录内执行 shell 命令并返回合并后的输出。该操作需要人工批准。")]
    public async Task<string> RunShell(
        [Description("要执行的命令，例如 dotnet build")] string command,
        CancellationToken cancellationToken)
    {
        if (DenyList.FirstOrDefault(rule => rule.IsMatch(command)) is { } hit)
        {
            return $"已拒绝执行：命令命中危险操作黑名单（{hit}）。如确需执行，请由人工在终端中操作。";
        }

        var startInfo = new ProcessStartInfo
        {
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = ConsoleEncoding,
            StandardErrorEncoding = ConsoleEncoding,
        };

        if (OperatingSystem.IsWindows())
        {
            startInfo.FileName = "powershell";
            startInfo.ArgumentList.Add("-NoProfile");
            startInfo.ArgumentList.Add("-NonInteractive");
            startInfo.ArgumentList.Add("-Command");
            startInfo.ArgumentList.Add(command);
        }
        else
        {
            startInfo.FileName = "/bin/bash";
            startInfo.ArgumentList.Add("-lc");
            startInfo.ArgumentList.Add(command);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));

        using var process = new Process { StartInfo = startInfo };
        process.Start();
        var stdoutTask = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var stderrTask = process.StandardError.ReadToEndAsync(timeout.Token);

        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            process.Kill(entireProcessTree: true);
            return "命令执行超时（60 秒），已终止。";
        }

        var output = (await stdoutTask + await stderrTask).Trim();
        var header = $"exit={process.ExitCode}";
        return output.Length == 0 ? header : $"{header}{Environment.NewLine}{Truncate(output, MaxOutputChars)}";
    }

    private IEnumerable<string> EnumerateFiles(string glob)
    {
        foreach (var file in Directory.EnumerateFiles(root, glob, SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(root, file);
            var segments = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (segments.Any(segment => SkippedDirectories.Contains(segment, StringComparer.OrdinalIgnoreCase)))
            {
                continue;
            }

            yield return file;
        }
    }

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..max] + $"{Environment.NewLine}…（已截断，共 {value.Length} 字符）";
}

internal static class WorkspaceToolsFactory
{
    public static IList<AITool> Create(string workspaceRoot, bool requireApproval)
    {
        var tools = new WorkspaceTools(workspaceRoot);

        var shell = AIFunctionFactory.Create(tools.RunShell, "run_shell");

        return
        [
            AIFunctionFactory.Create(tools.GetCurrentTime, "get_current_time"),
            AIFunctionFactory.Create(tools.SearchText, "search_text"),
            AIFunctionFactory.Create(tools.HttpGet, "http_get"),
            // 危险操作走人机审批：harness 会在执行前把 ToolApprovalRequestContent 抛给宿主
            requireApproval ? new ApprovalRequiredAIFunction(shell) : shell,
        ];
    }
}
