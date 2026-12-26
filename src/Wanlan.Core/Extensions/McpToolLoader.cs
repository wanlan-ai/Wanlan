using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;

namespace Wanlan.Extensions;

/// <summary>把已启用的 MCP 服务器连上，并把它们的工具转成 AIFunction 提供给 Agent。</summary>
public sealed class McpToolLoadResult : IAsyncDisposable
{
    public List<AITool> Tools { get; } = [];

    public List<string> Warnings { get; } = [];

    public List<(string Name, int ToolCount)> Connected { get; } = [];

    internal List<object> Clients { get; } = [];

    public async ValueTask DisposeAsync()
    {
        foreach (var client in Clients)
        {
            switch (client)
            {
                case IAsyncDisposable asyncDisposable:
                    try
                    {
                        await asyncDisposable.DisposeAsync();
                    }
                    catch
                    {
                        // 关闭失败忽略
                    }

                    break;
                case IDisposable disposable:
                    disposable.Dispose();
                    break;
            }
        }

        Clients.Clear();
    }
}

public static class McpToolLoader
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(12);

    public static Task<McpToolLoadResult> LoadAsync(
        ExtensionRegistry registry,
        string workspaceRoot,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken = default) =>
        LoadAsync(registry.McpServers.Where(server => server.Enabled), workspaceRoot, loggerFactory, cancellationToken);

    public static async Task<McpToolLoadResult> LoadAsync(
        IEnumerable<McpServerDefinition> servers,
        string workspaceRoot,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken = default)
    {
        var result = new McpToolLoadResult();

        foreach (var server in servers)
        {
            if (string.IsNullOrWhiteSpace(server.Command))
            {
                result.Warnings.Add($"{server.Name}: 未配置启动命令");
                continue;
            }

            try
            {
                var transport = new StdioClientTransport(
                    new StdioClientTransportOptions
                    {
                        Name = server.Name,
                        Command = server.Command,
                        Arguments = server.Arguments.ToList(),
                        EnvironmentVariables = server.Environment.ToDictionary(pair => pair.Key, pair => pair.Value),
                        WorkingDirectory = workspaceRoot,
                    },
                    loggerFactory);

                var client = await McpClient
                    .CreateAsync(transport, loggerFactory: loggerFactory, cancellationToken: cancellationToken)
                    .WaitAsync(ConnectTimeout, cancellationToken);

                var tools = await client.ListToolsAsync(cancellationToken: cancellationToken)
                    .AsTask()
                    .WaitAsync(ConnectTimeout, cancellationToken);

                result.Clients.Add(client);
                foreach (var tool in tools)
                {
                    result.Tools.Add(tool);
                }

                result.Connected.Add((server.Name, tools.Count));
            }
            catch (Exception ex)
            {
                result.Warnings.Add($"{server.Name}: {Flatten(ex)}");
            }
        }

        return result;
    }

    private static string Flatten(Exception exception)
    {
        var message = Sanitize(exception.Message);
        if (exception.InnerException is not { } inner)
        {
            return message;
        }

        var innerText = Sanitize(inner.Message);
        var probe = innerText.Length > 24 ? innerText[..24] : innerText;
        return probe.Length > 0 && !message.Contains(probe, StringComparison.Ordinal)
            ? $"{message} ({innerText})"
            : message;
    }

    /// <summary>
    /// 子进程 stderr 在中文 Windows 上是 ANSI/GBK，SDK 按 UTF-8 解码后既可能出现替换字符，
    /// 也可能变成一串“看似中文实为乱码”的字符。这里直接截断原始 stderr 片段并给出说明。
    /// </summary>
    private static string Sanitize(string message)
    {
        const string marker = "Server's stderr tail";
        var index = message.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (index >= 0)
        {
            var head = message[..index].Trim().TrimEnd(':').Trim();
            while (head.EndsWith('('))
            {
                head = head[..^1].TrimEnd();
            }

            return head + "；stderr 输出不是 UTF-8 编码，已省略（请确认命令是否存在且可正常启动）";
        }

        if (!message.Contains('\uFFFD'))
        {
            return message;
        }

        var cleaned = Regex.Replace(message, "[\\uFFFD\\s]+", " ").Trim();
        return cleaned + "（输出编码无法解析，原始内容已省略）";
    }
}
