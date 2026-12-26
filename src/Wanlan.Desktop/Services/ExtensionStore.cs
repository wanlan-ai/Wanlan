using System.IO;
using System.Text.Json;
using Wanlan.Extensions;

namespace Wanlan.Desktop.Services;

/// <summary>安装 / 移除 / 启停扩展：直接操作工作区里的 .wanlan 目录，运行时由 ExtensionRegistry 读取。</summary>
internal static class ExtensionStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    public static ExtensionCatalog LoadCatalog() =>
        ExtensionCatalog.Load(Path.Combine(AppContext.BaseDirectory, "Assets", "extension-catalog.json"));

    public static void InstallSkill(string workspaceRoot, CatalogSkill skill)
    {
        var directory = Path.Combine(ExtensionPaths.SkillsDirectory(workspaceRoot), skill.Slug);
        Directory.CreateDirectory(directory);

        var content = string.IsNullOrWhiteSpace(skill.Content)
            ? $"---\nname: {skill.Name}\ndescription: {skill.Description}\n---\n\n# {skill.Name}\n"
            : skill.Content;

        File.WriteAllText(Path.Combine(directory, "SKILL.md"), content);
    }

    public static void RemoveSkill(string workspaceRoot, string slug) =>
        TryDeleteDirectory(Path.Combine(ExtensionPaths.SkillsDirectory(workspaceRoot), slug));

    public static void InstallPlugin(string workspaceRoot, CatalogPlugin plugin)
    {
        var directory = Path.Combine(ExtensionPaths.PluginsDirectory(workspaceRoot), plugin.Slug);
        Directory.CreateDirectory(directory);

        var manifest = new
        {
            slug = plugin.Slug,
            name = plugin.Name,
            description = plugin.Description,
            version = plugin.Version,
            author = plugin.Author,
            instructions = plugin.Instructions,
            mcpServers = plugin.McpServers,
        };

        File.WriteAllText(Path.Combine(directory, "plugin.json"), JsonSerializer.Serialize(manifest, Json));
    }

    public static void RemovePlugin(string workspaceRoot, string slug) =>
        TryDeleteDirectory(Path.Combine(ExtensionPaths.PluginsDirectory(workspaceRoot), slug));

    public static void AddMcpServer(string workspaceRoot, McpServerDefinition server)
    {
        var servers = ExtensionRegistry.LoadMcpServers(workspaceRoot);
        servers.RemoveAll(item => string.Equals(item.Name, server.Name, StringComparison.OrdinalIgnoreCase));
        servers.Add(server);
        ExtensionRegistry.SaveMcpServers(workspaceRoot, servers);
    }

    public static void RemoveMcpServer(string workspaceRoot, string name)
    {
        var servers = ExtensionRegistry.LoadMcpServers(workspaceRoot);
        servers.RemoveAll(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));
        ExtensionRegistry.SaveMcpServers(workspaceRoot, servers);
    }

    public static void SetEnabled(string workspaceRoot, ExtensionKind kind, string id, bool enabled)
    {
        var state = ExtensionRegistry.LoadState(workspaceRoot);
        state.Set(kind, id, enabled);
        ExtensionRegistry.SaveState(workspaceRoot, state);
    }

    public static bool IsInstalled(string workspaceRoot, ExtensionKind kind, string id) => kind switch
    {
        ExtensionKind.Skill => Directory.Exists(Path.Combine(ExtensionPaths.SkillsDirectory(workspaceRoot), id)),
        ExtensionKind.Plugin => Directory.Exists(Path.Combine(ExtensionPaths.PluginsDirectory(workspaceRoot), id)),
        ExtensionKind.Mcp => ExtensionRegistry.LoadMcpServers(workspaceRoot)
            .Any(server => string.Equals(server.Name, id, StringComparison.OrdinalIgnoreCase)),
        _ => false,
    };

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // 目录被占用时忽略
        }
    }
}
