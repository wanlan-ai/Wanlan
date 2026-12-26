using Microsoft.Extensions.Configuration;

namespace Wanlan;

/// <summary>Harness 运行配置：appsettings.json → appsettings.Development.json（可选）→ 环境变量 → 命令行。</summary>
public sealed class HarnessConfig
{
    /// <summary>OpenAI 兼容端点，如 https://api.deepseek.com/v1。</summary>
    public string Endpoint { get; set; } = "https://ark.cn-beijing.volces.com/api/v3";

    /// <summary>API 协议格式：openai（Chat Completions）/ anthropic（Messages）。</summary>
    public string ApiFormat { get; set; } = "openai";

    /// <summary>Endpoint 是否为完整请求地址（不再自动追加路径）。</summary>
    public bool FullUrl { get; set; }

    public string Model { get; set; } = "deepseek-v4-1-flash-economy-261214";

    public string? ApiKey { get; set; }

    /// <summary>工具与文件访问被限制在该目录内。</summary>
    public string WorkingDirectory { get; set; } = ".";

    public string AgentName { get; set; } = "wanlan";

    public string Instructions { get; set; } = "你是一个严谨的软件工程助理。";

    /// <summary>上下文窗口预算，与 MaxOutputTokens 一起开启 harness 内的压缩。</summary>
    public int MaxContextWindowTokens { get; set; } = 128_000;

    public int MaxOutputTokens { get; set; } = 8_192;

    /// <summary>单次请求内最多允许的工具调用轮次。</summary>
    public int MaxIterationsPerRequest { get; set; } = 40;

    /// <summary>是否对危险工具（如 shell）要求人工批准。</summary>
    public bool RequireApproval { get; set; } = true;

    /// <summary>是否把 OpenTelemetry span 打印到控制台。</summary>
    public bool EnableTracing { get; set; }

    /// <summary>是否输出 Agent Framework 的内部日志。</summary>
    public bool Verbose { get; set; }

    /// <summary>启动时恢复的会话 id；为空则新建。</summary>
    public string? SessionId { get; set; }
}

public static class HarnessConfigLoader
{
    public static HarnessConfig Load(string[] args)
    {
        var config = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: true)
            .AddJsonFile("appsettings.Development.json", optional: true)
            .AddEnvironmentVariables()
            .Build();

        var result = new HarnessConfig();
        config.GetSection("Harness").Bind(result);

        // 环境变量便捷别名（容器/CI 中更常见）；保留 HARNESS_* 以兼容旧配置
        result.Endpoint = ReadEnv("WANLAN_ENDPOINT", "HARNESS_ENDPOINT") ?? result.Endpoint;
        result.ApiKey = ReadEnv("WANLAN_API_KEY", "HARNESS_API_KEY") ?? result.ApiKey;
        result.Model = ReadEnv("WANLAN_MODEL", "HARNESS_MODEL") ?? result.Model;

        ApplyArguments(result, args);
        return result;
    }

    private static string? ReadEnv(string name, string legacyName) =>
        Environment.GetEnvironmentVariable(name) ?? Environment.GetEnvironmentVariable(legacyName);

    private static void ApplyArguments(HarnessConfig config, string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            var current = args[i];
            string Next()
            {
                if (i + 1 >= args.Length)
                {
                    throw new ArgumentException($"参数 {current} 缺少取值。");
                }

                return args[++i];
            }

            switch (current)
            {
                case "--endpoint": config.Endpoint = Next(); break;
                case "--model": config.Model = Next(); break;
                case "--api-key": config.ApiKey = Next(); break;
                case "--workdir": config.WorkingDirectory = Next(); break;
                case "--agent-name": config.AgentName = Next(); break;
                case "--session": config.SessionId = Next(); break;
                case "--max-context": config.MaxContextWindowTokens = int.Parse(Next()); break;
                case "--max-output": config.MaxOutputTokens = int.Parse(Next()); break;
                case "--max-iterations": config.MaxIterationsPerRequest = int.Parse(Next()); break;
                case "--no-approval": config.RequireApproval = false; break;
                case "--trace": config.EnableTracing = true; break;
                case "--verbose": config.Verbose = true; break;
                default: throw new ArgumentException($"未知参数: {current}（使用 --help 查看用法）");
            }
        }
    }

    public const string HelpText = """
        Wanlan — 基于 Microsoft Agent Framework 的自定义 Agent Harness

        用法:
          Wanlan [选项]

        选项:
          --endpoint <url>        OpenAI 兼容端点（默认读取 appsettings.json）
          --model <name>          模型名（默认读取 appsettings.json）
          --api-key <key>         API Key（优先读环境变量 WANLAN_API_KEY）
          --workdir <path>        工具与文件访问的工作目录
          --agent-name <name>     Agent 名称
          --session <id>          恢复已有会话
          --max-context <tokens>  上下文窗口预算（压缩阈值）
          --max-output <tokens>   单次最大输出 token
          --max-iterations <n>    单次请求内最大工具轮次
          --no-approval           关闭危险工具的人工批准（不建议）
          --trace                 把 OpenTelemetry span 打印到控制台
          --verbose               输出框架内部日志
          -h, --help              显示帮助

        环境变量:
          WANLAN_ENDPOINT / WANLAN_API_KEY / WANLAN_MODEL
          旧版 HARNESS_* 变量仍然兼容
          也可用标准配置键: Harness__Endpoint / Harness__ApiKey / Harness__Model

        会话文件:
          <workdir>/.wanlan/sessions/<session-id>.json
        """;
}
