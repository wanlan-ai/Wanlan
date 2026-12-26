using System.IO;
using System.Text;
using System.Text.Json;

namespace Wanlan.Extensions;

/// <summary>
/// 从工作区读取已安装的扩展（技能 / 插件 / MCP），并生成注入给模型的扩展指令块。
/// CLI 与 Desktop 共用。
/// </summary>
public sealed class ExtensionRegistry
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private ExtensionRegistry(string workspaceRoot)
    {
        WorkspaceRoot = workspaceRoot;
    }

    public string WorkspaceRoot { get; }

    public List<SkillDefinition> Skills { get; } = [];

    public List<PluginManifest> Plugins { get; } = [];

    public List<McpServerDefinition> McpServers { get; } = [];

    public static ExtensionRegistry Load(string workspaceRoot)
    {
        var registry = new ExtensionRegistry(workspaceRoot);
        var state = LoadState(workspaceRoot);

        foreach (var directory in SafeEnumerateDirectories(ExtensionPaths.SkillsDirectory(workspaceRoot)))
        {
            var file = Path.Combine(directory, "SKILL.md");
            if (!File.Exists(file))
            {
                continue;
            }

            var skill = ParseSkill(directory, file);
            skill.Enabled = state.IsEnabled(ExtensionKind.Skill, skill.Slug);
            registry.Skills.Add(skill);
        }

        foreach (var directory in SafeEnumerateDirectories(ExtensionPaths.PluginsDirectory(workspaceRoot)))
        {
            var file = Path.Combine(directory, "plugin.json");
            if (!File.Exists(file))
            {
                continue;
            }

            try
            {
                var manifest = JsonSerializer.Deserialize<PluginManifest>(File.ReadAllText(file), Json);
                if (manifest is null)
                {
                    continue;
                }

                var plugin = new PluginManifest
                {
                    Slug = string.IsNullOrWhiteSpace(manifest.Slug) ? Path.GetFileName(directory) : manifest.Slug,
                    Name = string.IsNullOrWhiteSpace(manifest.Name) ? Path.GetFileName(directory) : manifest.Name,
                    Description = manifest.Description,
                    Version = manifest.Version,
                    Author = manifest.Author,
                    Instructions = manifest.Instructions,
                    McpServers = manifest.McpServers,
                    FilePath = file,
                };
                plugin.Enabled = state.IsEnabled(ExtensionKind.Plugin, plugin.Slug);
                registry.Plugins.Add(plugin);
            }
            catch
            {
                // 损坏的插件清单跳过
            }
        }

        foreach (var server in LoadMcpServers(workspaceRoot))
        {
            server.Enabled = state.IsEnabled(ExtensionKind.Mcp, server.Name);
            registry.McpServers.Add(server);
        }

        return registry;
    }

    public static ExtensionState LoadState(string workspaceRoot)
    {
        var file = ExtensionPaths.StateFile(workspaceRoot);
        if (!File.Exists(file))
        {
            return new ExtensionState();
        }

        try
        {
            return JsonSerializer.Deserialize<ExtensionState>(File.ReadAllText(file), Json) ?? new ExtensionState();
        }
        catch
        {
            return new ExtensionState();
        }
    }

    public static void SaveState(string workspaceRoot, ExtensionState state)
    {
        var file = ExtensionPaths.StateFile(workspaceRoot);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, JsonSerializer.Serialize(state, Json));
    }

    public static List<McpServerDefinition> LoadMcpServers(string workspaceRoot)
    {
        var file = ExtensionPaths.McpFile(workspaceRoot);
        if (!File.Exists(file))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<McpServerDefinition>>(File.ReadAllText(file), Json) ?? [];
        }
        catch
        {
            return [];
        }
    }

    public static void SaveMcpServers(string workspaceRoot, IReadOnlyList<McpServerDefinition> servers)
    {
        var file = ExtensionPaths.McpFile(workspaceRoot);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, JsonSerializer.Serialize(servers, Json));
    }

    /// <summary>真正影响模型行为的部分：技能索引 + 插件准则。</summary>
    public string BuildInstructionBlock()
    {
        var enabledSkills = Skills.Where(skill => skill.Enabled).ToList();
        var enabledPlugins = Plugins.Where(plugin => plugin.Enabled).ToList();
        if (enabledSkills.Count == 0 && enabledPlugins.Count == 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        builder.AppendLine();
        builder.AppendLine("## 已启用扩展（来自插件市场）");

        if (enabledSkills.Count > 0)
        {
            builder.AppendLine("### 技能");
            builder.AppendLine("当任务与下列技能相关时，先用文件工具读取对应 SKILL.md，再严格按其中步骤执行：");
            foreach (var skill in enabledSkills)
            {
                builder.AppendLine($"- `{skill.Name}`：{skill.Description}（文件：`{skill.RelativePath}`）");
            }
        }

        foreach (var plugin in enabledPlugins)
        {
            builder.AppendLine($"### 插件：{plugin.Name} v{plugin.Version}");
            if (!string.IsNullOrWhiteSpace(plugin.Instructions))
            {
                builder.AppendLine(plugin.Instructions.Trim());
            }
        }

        return builder.ToString();
    }

    public string DescribeSummary()
    {
        var skills = Skills.Count(skill => skill.Enabled);
        var plugins = Plugins.Count(plugin => plugin.Enabled);
        var mcp = McpServers.Count(server => server.Enabled);
        return $"技能 {skills} · 插件 {plugins} · MCP {mcp}";
    }

    private static SkillDefinition ParseSkill(string directory, string file)
    {
        var slug = Path.GetFileName(directory);
        var name = slug;
        var description = string.Empty;

        try
        {
            var lines = File.ReadAllLines(file);
            var inFrontMatter = lines.Length > 0 && lines[0].Trim() == "---";
            if (inFrontMatter)
            {
                for (var i = 1; i < lines.Length && lines[i].Trim() != "---"; i++)
                {
                    var line = lines[i];
                    var separator = line.IndexOf(':');
                    if (separator <= 0)
                    {
                        continue;
                    }

                    var key = line[..separator].Trim();
                    var value = line[(separator + 1)..].Trim();
                    if (key.Equals("name", StringComparison.OrdinalIgnoreCase))
                    {
                        name = value;
                    }
                    else if (key.Equals("description", StringComparison.OrdinalIgnoreCase))
                    {
                        description = value;
                    }
                }
            }
        }
        catch
        {
            // 解析失败则使用目录名
        }

        return new SkillDefinition
        {
            Slug = slug,
            Name = name,
            Description = description,
            FilePath = file,
        };
    }

    private static IEnumerable<string> SafeEnumerateDirectories(string directory)
    {
        try
        {
            return Directory.Exists(directory) ? Directory.EnumerateDirectories(directory) : [];
        }
        catch
        {
            return [];
        }
    }
}
