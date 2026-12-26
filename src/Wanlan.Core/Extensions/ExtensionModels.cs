using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Wanlan.Extensions;

/// <summary>扩展种类：插件、技能、MCP 服务器。</summary>
public enum ExtensionKind
{
    Plugin,
    Skill,
    Mcp,
}

/// <summary>技能：workspace/.wanlan/skills/&lt;slug&gt;/SKILL.md，模型按需读取。</summary>
public sealed class SkillDefinition
{
    public required string Slug { get; init; }

    public required string Name { get; init; }

    public string Description { get; init; } = string.Empty;

    public required string FilePath { get; init; }

    public bool Enabled { get; set; } = true;

    [JsonIgnore]
    public string RelativePath => Path.Combine("skills", Slug, "SKILL.md").Replace('\\', '/');
}

/// <summary>插件：一组指令片段 + 关联的 MCP 服务器，落盘在 workspace/.wanlan/plugins/&lt;slug&gt;/plugin.json。</summary>
public sealed class PluginManifest
{
    public string Slug { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public string Description { get; init; } = string.Empty;

    public string Version { get; init; } = "1.0.0";

    public string Author { get; init; } = "Wanlan";

    /// <summary>注入到 harness 指令中的附加准则。</summary>
    public string Instructions { get; init; } = string.Empty;

    /// <summary>插件启用时需要一并挂载的 MCP 服务器名称。</summary>
    public IReadOnlyList<string> McpServers { get; init; } = [];

    public bool Enabled { get; set; } = true;

    /// <summary>清单文件路径，仅运行时填充，不参与 JSON 序列化。</summary>
    [JsonIgnore]
    public string FilePath { get; init; } = string.Empty;
}

/// <summary>MCP 服务器：workspace/.wanlan/mcp.json，当前支持 stdio 传输。</summary>
public sealed class McpServerDefinition
{
    public string Name { get; init; } = string.Empty;

    public string Description { get; init; } = string.Empty;

    public string Transport { get; init; } = "stdio";

    public string Command { get; init; } = string.Empty;

    public IReadOnlyList<string> Arguments { get; init; } = [];

    public IReadOnlyDictionary<string, string?> Environment { get; init; } = new Dictionary<string, string?>();

    public bool Enabled { get; set; } = true;
}

/// <summary>扩展的启用/禁用状态，单独存放，避免安装动作与启停动作互相覆盖。</summary>
public sealed class ExtensionState
{
    public List<string> Disabled { get; init; } = [];

    public bool IsEnabled(ExtensionKind kind, string id) => !Disabled.Contains(Key(kind, id), StringComparer.OrdinalIgnoreCase);

    public void Set(ExtensionKind kind, string id, bool enabled)
    {
        var key = Key(kind, id);
        Disabled.RemoveAll(item => string.Equals(item, key, StringComparison.OrdinalIgnoreCase));
        if (!enabled)
        {
            Disabled.Add(key);
        }
    }

    public static string Key(ExtensionKind kind, string id) => $"{kind.ToString().ToLowerInvariant()}:{id}";
}

/// <summary>插件市场目录中的条目（离线内置清单，可来自 Assets/extension-catalog.json）。</summary>
public sealed class ExtensionCatalog
{
    public List<CatalogSkill> Skills { get; init; } = [];

    public List<CatalogPlugin> Plugins { get; init; } = [];

    public List<CatalogMcp> Mcp { get; init; } = [];

    public static ExtensionCatalog Load(string path)
    {
        if (!File.Exists(path))
        {
            return new ExtensionCatalog();
        }

        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { PropertyNameCaseInsensitive = true };
        return JsonSerializer.Deserialize<ExtensionCatalog>(File.ReadAllText(path), options) ?? new ExtensionCatalog();
    }
}

public sealed class CatalogSkill
{
    public string Slug { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public string Description { get; init; } = string.Empty;

    public string Content { get; init; } = string.Empty;
}

public sealed class CatalogPlugin
{
    public string Slug { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public string Description { get; init; } = string.Empty;

    public string Version { get; init; } = "1.0.0";

    public string Author { get; init; } = "Wanlan";

    public string Instructions { get; init; } = string.Empty;

    public List<string> McpServers { get; init; } = [];
}

public sealed class CatalogMcp
{
    public string Name { get; init; } = string.Empty;

    public string Description { get; init; } = string.Empty;

    public string Command { get; init; } = string.Empty;

    public List<string> Arguments { get; init; } = [];
}

public static class ExtensionPaths
{
    public static string SkillsDirectory(string root) => WorkspaceLayout.SkillsDirectory(root);

    public static string PluginsDirectory(string root) => WorkspaceLayout.PluginsDirectory(root);

    public static string McpFile(string root) => WorkspaceLayout.McpFile(root);

    public static string StateFile(string root) => WorkspaceLayout.ExtensionsStateFile(root);
}
