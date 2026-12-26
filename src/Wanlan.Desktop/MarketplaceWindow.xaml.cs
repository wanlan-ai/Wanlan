using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Extensions.Logging.Abstractions;
using Wanlan.Desktop.Services;
using Wanlan.Desktop.ViewModels;
using Wanlan.Extensions;

namespace Wanlan.Desktop;

internal partial class MarketplaceWindow : Window
{
    private readonly string _workspaceRoot;
    private readonly ExtensionCatalog _catalog = ExtensionStore.LoadCatalog();
    private readonly ObservableCollection<ExtensionCard> _cards = [];
    private ExtensionRegistry _registry;
    private string _category = "Plugin";

    public MarketplaceWindow(string workspaceRoot)
    {
        InitializeComponent();

        _workspaceRoot = Path.GetFullPath(workspaceRoot);
        Directory.CreateDirectory(_workspaceRoot);
        _registry = ExtensionRegistry.Load(_workspaceRoot);

        CardList.ItemsSource = _cards;
        CategoryList.SelectedIndex = 0;
        Loaded += (_, _) => Reload();
    }

    /// <summary>是否改动过扩展，关闭后需要重新装配 Agent。</summary>
    public bool Changed { get; private set; }

    private void Reload()
    {
        _registry = ExtensionRegistry.Load(_workspaceRoot);
        _cards.Clear();

        switch (_category)
        {
            case "Skill":
                CategoryTitle.Text = "技能";
                CategoryHint.Text = "SKILL.md 会进入模型的任务说明；需要细节时由 Agent 主动读取文件。";
                LoadSkills();
                break;
            case "Mcp":
                CategoryTitle.Text = "MCP 服务器";
                CategoryHint.Text = "启用后会把服务器工具挂载给 Agent（stdio 传输，随会话启动）。";
                LoadMcp();
                break;
            default:
                CategoryTitle.Text = "插件";
                CategoryHint.Text = "插件由一段扩展准则 + 可选 MCP 服务器组成，会直接注入运行说明。";
                LoadPlugins();
                break;
        }

        McpAddPanel.Visibility = _category == "Mcp" ? Visibility.Visible : Visibility.Collapsed;
        SummaryText.Text = $"已安装：技能 {_registry.Skills.Count} · 插件 {_registry.Plugins.Count} · MCP {_registry.McpServers.Count}";
        FooterText.Text = Changed ? "扩展已修改，关闭窗口后会重新装配 Agent。" : "扩展修改将在关闭窗口后生效。";
    }

    private void LoadSkills()
    {
        foreach (var item in _catalog.Skills)
        {
            var installed = _registry.Skills.FirstOrDefault(
                skill => string.Equals(skill.Slug, item.Slug, StringComparison.OrdinalIgnoreCase));

            _cards.Add(new ExtensionCard
            {
                Kind = ExtensionKind.Skill,
                Id = item.Slug,
                Name = item.Name,
                Description = item.Description,
                Meta = $"技能 · {item.Slug}",
                IsInstalled = installed is not null,
                IsEnabled = installed?.Enabled ?? false,
            });
        }

        foreach (var skill in _registry.Skills.Where(
                     skill => _catalog.Skills.All(item => !string.Equals(item.Slug, skill.Slug, StringComparison.OrdinalIgnoreCase))))
        {
            _cards.Add(new ExtensionCard
            {
                Kind = ExtensionKind.Skill,
                Id = skill.Slug,
                Name = skill.Name,
                Description = string.IsNullOrWhiteSpace(skill.Description) ? "本机安装的技能。" : skill.Description,
                Meta = "本地技能",
                IsInstalled = true,
                IsEnabled = skill.Enabled,
            });
        }
    }

    private void LoadPlugins()
    {
        foreach (var item in _catalog.Plugins)
        {
            var installed = _registry.Plugins.FirstOrDefault(
                plugin => string.Equals(plugin.Slug, item.Slug, StringComparison.OrdinalIgnoreCase));

            _cards.Add(new ExtensionCard
            {
                Kind = ExtensionKind.Plugin,
                Id = item.Slug,
                Name = item.Name,
                Description = item.Description,
                Meta = $"v{item.Version} · {item.Author}",
                IsInstalled = installed is not null,
                IsEnabled = installed?.Enabled ?? false,
            });
        }

        foreach (var plugin in _registry.Plugins.Where(
                     plugin => _catalog.Plugins.All(item => !string.Equals(item.Slug, plugin.Slug, StringComparison.OrdinalIgnoreCase))))
        {
            _cards.Add(new ExtensionCard
            {
                Kind = ExtensionKind.Plugin,
                Id = plugin.Slug,
                Name = plugin.Name,
                Description = string.IsNullOrWhiteSpace(plugin.Description) ? "本机安装的插件。" : plugin.Description,
                Meta = $"本地 v{plugin.Version}",
                IsInstalled = true,
                IsEnabled = plugin.Enabled,
            });
        }
    }

    private void LoadMcp()
    {
        foreach (var item in _catalog.Mcp)
        {
            var installed = _registry.McpServers.FirstOrDefault(
                server => string.Equals(server.Name, item.Name, StringComparison.OrdinalIgnoreCase));

            _cards.Add(new ExtensionCard
            {
                Kind = ExtensionKind.Mcp,
                Id = item.Name,
                Name = item.Name,
                Description = $"{item.Description}　命令：{item.Command} {string.Join(' ', item.Arguments)}",
                Meta = "stdio",
                IsInstalled = installed is not null,
                IsEnabled = installed?.Enabled ?? false,
            });
        }

        foreach (var server in _registry.McpServers.Where(
                     server => _catalog.Mcp.All(item => !string.Equals(item.Name, server.Name, StringComparison.OrdinalIgnoreCase))))
        {
            _cards.Add(new ExtensionCard
            {
                Kind = ExtensionKind.Mcp,
                Id = server.Name,
                Name = server.Name,
                Description = $"{server.Description}　命令：{server.Command} {string.Join(' ', server.Arguments)}",
                Meta = "本地 MCP",
                IsInstalled = true,
                IsEnabled = server.Enabled,
            });
        }
    }

    private void OnCategoryChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CategoryList.SelectedItem is ListBoxItem { Tag: string tag })
        {
            _category = tag;
            Reload();
        }
    }

    private void OnActionExtensionClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: ExtensionCard card })
        {
            return;
        }

        if (card.IsInstalled)
        {
            var confirm = MessageBox.Show(this, $"移除「{card.Name}」？将从工作区删除对应扩展文件。", "插件市场",
                MessageBoxButton.OKCancel, MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.OK)
            {
                return;
            }

            Remove(card);
        }
        else
        {
            Install(card);
        }

        Changed = true;
        Reload();
    }

    private void OnToggleExtensionClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: ExtensionCard card })
        {
            return;
        }

        ExtensionStore.SetEnabled(_workspaceRoot, card.Kind, card.Id, !card.IsEnabled);
        Changed = true;
        Reload();
    }

    private async void OnTestMcpClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: ExtensionCard card })
        {
            return;
        }

        var server = ExtensionRegistry.LoadMcpServers(_workspaceRoot)
                         .FirstOrDefault(item => string.Equals(item.Name, card.Id, StringComparison.OrdinalIgnoreCase))
                     ?? _catalog.Mcp
                         .Where(item => string.Equals(item.Name, card.Id, StringComparison.OrdinalIgnoreCase))
                         .Select(item => new McpServerDefinition
                         {
                             Name = item.Name,
                             Description = item.Description,
                             Command = item.Command,
                             Arguments = item.Arguments,
                         })
                         .FirstOrDefault();

        if (server is null)
        {
            card.StatusText = "未找到服务器配置";
            return;
        }

        card.StatusText = "连接中…";
        try
        {
            await using var result = await McpToolLoader.LoadAsync([server], _workspaceRoot, NullLoggerFactory.Instance);
            card.StatusText = result.Connected.Count > 0
                ? $"已连接 · {result.Connected[0].ToolCount} 个工具"
                : $"连接失败：{result.Warnings.FirstOrDefault() ?? "未知错误"}";
        }
        catch (Exception ex)
        {
            card.StatusText = $"连接失败：{ex.Message}";
        }
    }

    private void OnAddMcpClick(object sender, RoutedEventArgs e)
    {
        var name = McpNameBox.Text.Trim();
        var command = McpCommandBox.Text.Trim();
        if (name.Length == 0 || command.Length == 0)
        {
            MessageBox.Show(this, "名称和命令不能为空。", "插件市场", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var arguments = McpArgsBox.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        ExtensionStore.AddMcpServer(_workspaceRoot, new McpServerDefinition
        {
            Name = name,
            Command = command,
            Arguments = arguments,
            Description = "自定义添加",
        });

        McpNameBox.Text = string.Empty;
        McpCommandBox.Text = string.Empty;
        McpArgsBox.Text = string.Empty;
        Changed = true;
        Reload();
    }

    private void Install(ExtensionCard card)
    {
        switch (card.Kind)
        {
            case ExtensionKind.Skill:
                if (_catalog.Skills.FirstOrDefault(item => item.Slug == card.Id) is { } skill)
                {
                    ExtensionStore.InstallSkill(_workspaceRoot, skill);
                }

                break;
            case ExtensionKind.Plugin:
                if (_catalog.Plugins.FirstOrDefault(item => item.Slug == card.Id) is { } plugin)
                {
                    ExtensionStore.InstallPlugin(_workspaceRoot, plugin);
                }

                break;
            case ExtensionKind.Mcp:
                if (_catalog.Mcp.FirstOrDefault(item => item.Name == card.Id) is { } server)
                {
                    ExtensionStore.AddMcpServer(_workspaceRoot, new McpServerDefinition
                    {
                        Name = server.Name,
                        Description = server.Description,
                        Command = server.Command,
                        Arguments = server.Arguments,
                    });
                }

                break;
        }
    }

    private void Remove(ExtensionCard card)
    {
        switch (card.Kind)
        {
            case ExtensionKind.Skill:
                ExtensionStore.RemoveSkill(_workspaceRoot, card.Id);
                break;
            case ExtensionKind.Plugin:
                ExtensionStore.RemovePlugin(_workspaceRoot, card.Id);
                break;
            case ExtensionKind.Mcp:
                ExtensionStore.RemoveMcpServer(_workspaceRoot, card.Id);
                break;
        }

        ExtensionStore.SetEnabled(_workspaceRoot, card.Kind, card.Id, true);
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e) => Reload();

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void OnTitleBarDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }
}
