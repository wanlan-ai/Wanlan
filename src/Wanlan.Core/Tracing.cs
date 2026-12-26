using OpenTelemetry;
using OpenTelemetry.Trace;

namespace Wanlan;

public static class Tracing
{
    public const string SourceName = "Wanlan";

    /// <summary>开启后把 harness 产生的 span 打印到控制台；返回的 Provider 需在进程结束时释放。</summary>
    public static TracerProvider? Setup(bool enabled) =>
        enabled
            ? Sdk.CreateTracerProviderBuilder()
                .AddSource(SourceName)
                .AddConsoleExporter()
                .Build()
            : null;
}
