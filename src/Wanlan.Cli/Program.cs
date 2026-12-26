using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Wanlan;
using Wanlan.Cli;

if (args.Contains("--help") || args.Contains("-h"))
{
    Console.WriteLine(HarnessConfigLoader.HelpText);
    return 0;
}

HarnessConfig config;
try
{
    config = HarnessConfigLoader.Load(args);
}
catch (Exception ex)
{
    Console.Error.WriteLine($"参数错误: {ex.Message}");
    return 1;
}

var workspaceRoot = Path.GetFullPath(config.WorkingDirectory);
Directory.CreateDirectory(workspaceRoot);

using var loggerFactory = LoggerFactory.Create(builder => builder
    .SetMinimumLevel(config.Verbose ? LogLevel.Information : LogLevel.Warning)
    .AddSimpleConsole(options =>
    {
        options.SingleLine = true;
        options.TimestampFormat = "HH:mm:ss ";
    }));

using var tracerProvider = Tracing.Setup(config.EnableTracing);

IChatClient chatClient;
try
{
    chatClient = ChatClientFactory.Create(config);
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

await using var runtime = await HarnessRuntimeFactory.CreateAsync(chatClient, config, workspaceRoot, loggerFactory);
foreach (var warning in runtime.Warnings)
{
    Console.Error.WriteLine($"扩展警告: {warning}");
}

await using var repl = await ConsoleRepl.CreateAsync(runtime.Agent, config, workspaceRoot, runtime.Tools);
await repl.RunAsync();
return 0;
