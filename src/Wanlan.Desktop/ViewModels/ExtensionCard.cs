using Wanlan.Extensions;

namespace Wanlan.Desktop.ViewModels;

/// <summary>插件市场里的一张卡片：目录条目 + 当前安装/启用状态。</summary>
internal sealed class ExtensionCard : ObservableObject
{
    private bool _isInstalled;
    private bool _isEnabled;
    private string _statusText = string.Empty;

    public ExtensionKind Kind { get; init; }

    public string Id { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public string Description { get; init; } = string.Empty;

    public string Meta { get; init; } = string.Empty;

    public bool IsInstalled
    {
        get => _isInstalled;
        init => _isInstalled = value;
    }

    public bool IsEnabled
    {
        get => _isEnabled;
        init => _isEnabled = value;
    }

    public string ActionText => IsInstalled ? "移除" : "添加";

    public string ToggleText => IsEnabled ? "已启用" : "已停用";

    public bool IsMcpVisible => Kind == ExtensionKind.Mcp;

    public string StatusText
    {
        get => _statusText;
        set
        {
            if (SetProperty(ref _statusText, value))
            {
                OnPropertyChanged(nameof(HasStatus));
            }
        }
    }

    public bool HasStatus => _statusText.Length > 0;
}
