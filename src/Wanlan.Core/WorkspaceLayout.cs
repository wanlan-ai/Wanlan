using System.IO;

namespace Wanlan;

/// <summary>
/// 工作区内部数据目录布局。运行时数据统一放在 <c>&lt;workdir&gt;/.wanlan</c> 下，
/// 首次访问时会把旧版 <c>.harness</c> 目录整体迁移过来。
/// </summary>
public static class WorkspaceLayout
{
    /// <summary>当前版本使用的数据目录名。</summary>
    public const string DirectoryName = ".wanlan";

    private const string LegacyDirectoryName = ".harness";

    public static string DataDirectory(string workspaceRoot) =>
        Path.Combine(workspaceRoot, DirectoryName);

    public static string SessionsDirectory(string workspaceRoot) =>
        Path.Combine(DataDirectory(workspaceRoot), "sessions");

    public static string SessionFile(string workspaceRoot, string sessionId) =>
        Path.Combine(SessionsDirectory(workspaceRoot), $"{sessionId}.json");

    public static string TranscriptFile(string workspaceRoot, string sessionId) =>
        Path.Combine(SessionsDirectory(workspaceRoot), $"{sessionId}.transcript.json");

    public static string MemoryDirectory(string workspaceRoot) =>
        Path.Combine(DataDirectory(workspaceRoot), "memory");

    public static string SkillsDirectory(string workspaceRoot) =>
        Path.Combine(DataDirectory(workspaceRoot), "skills");

    public static string PluginsDirectory(string workspaceRoot) =>
        Path.Combine(DataDirectory(workspaceRoot), "plugins");

    public static string McpFile(string workspaceRoot) =>
        Path.Combine(DataDirectory(workspaceRoot), "mcp.json");

    public static string ExtensionsStateFile(string workspaceRoot) =>
        Path.Combine(DataDirectory(workspaceRoot), "extensions", "state.json");

    /// <summary>
    /// 把旧版 <c>.harness</c> 数据目录迁移为 <c>.wanlan</c>。已经存在新目录时不覆盖，
    /// 迁移失败也不阻断启动（下次启动会再次尝试）。
    /// </summary>
    public static void EnsureMigrated(string workspaceRoot)
    {
        try
        {
            var legacy = Path.Combine(workspaceRoot, LegacyDirectoryName);
            var current = DataDirectory(workspaceRoot);
            if (Directory.Exists(legacy) && !Directory.Exists(current))
            {
                Directory.Move(legacy, current);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 目录被占用或无权限时保持原状，不阻断启动
        }
    }
}
