using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using Wanlan.Desktop.Services;

namespace Wanlan.Desktop;

internal partial class SettingsWindow : Window
{
    private readonly ObservableCollection<ModelProfile> _profiles = [];

    public SettingsWindow(DesktopSettings settings)
    {
        InitializeComponent();

        foreach (var profile in settings.ModelProfiles)
        {
            _profiles.Add(profile.Clone());
        }

        ModelList.ItemsSource = _profiles;
        UpdateEmptyModelsText();

        WorkspaceBox.Text = settings.WorkingDirectory;
        var planMode = string.Equals(settings.AgentMode, "plan", StringComparison.OrdinalIgnoreCase);
        PlanModeRadio.IsChecked = planMode;
        ExecuteModeRadio.IsChecked = !planMode;
        RuntimeStatusCheck.IsChecked = settings.ShowRuntimeStatus;

        NavList.SelectedIndex = 0;
    }

    public void ApplyTo(DesktopSettings settings)
    {
        settings.ModelProfiles = _profiles.Select(profile => profile.Clone()).ToList();
        var enabled = settings.EnabledProfiles.ToList();
        if (enabled.Count > 0 &&
            !enabled.Any(profile => string.Equals(profile.ModelId, settings.Model, StringComparison.OrdinalIgnoreCase)))
        {
            settings.Model = enabled[0].ModelId;
        }

        settings.WorkingDirectory = WorkspaceBox.Text.Trim();
        settings.AgentMode = PlanModeRadio.IsChecked == true ? "plan" : "execute";
        settings.ShowRuntimeStatus = RuntimeStatusCheck.IsChecked == true;
    }

    private void UpdateEmptyModelsText()
    {
        EmptyModelsText.Visibility = _profiles.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnAddModelClick(object sender, RoutedEventArgs e)
    {
        var dialog = new CustomModelWindow { Owner = this };
        if (dialog.ShowDialog() == true && dialog.Result is not null)
        {
            _profiles.Add(dialog.Result);
            UpdateEmptyModelsText();
        }
    }

    private void OnEditModelClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: ModelProfile profile })
        {
            return;
        }

        var index = _profiles.IndexOf(profile);
        if (index < 0)
        {
            return;
        }

        var dialog = new CustomModelWindow(profile) { Owner = this };
        if (dialog.ShowDialog() == true && dialog.Result is not null)
        {
            // 保留原有的启用状态与唯一标识
            var updated = dialog.Result;
            updated.Id = profile.Id;
            updated.Enabled = profile.Enabled;
            _profiles[index] = updated;
        }
    }

    private void OnDeleteModelClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: ModelProfile profile })
        {
            return;
        }

        var confirm = new ConfirmWindow($"删除模型「{profile.Label}」？此操作不可撤销。", "删除")
        {
            Owner = this,
        };
        if (confirm.ShowDialog() == true)
        {
            _profiles.Remove(profile);
            UpdateEmptyModelsText();
        }
    }

    private void OnNavChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ModelPanel is null || GeneralPanel is null)
        {
            return;
        }

        var showGeneral = NavList.SelectedIndex == 1;
        ModelPanel.Visibility = showGeneral ? Visibility.Collapsed : Visibility.Visible;
        GeneralPanel.Visibility = showGeneral ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnTitleBarDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void OnBrowseClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "选择工作目录",
            InitialDirectory = Directory.Exists(WorkspaceBox.Text) ? WorkspaceBox.Text : null,
        };

        if (dialog.ShowDialog(this) == true)
        {
            WorkspaceBox.Text = dialog.FolderName;
        }
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(WorkspaceBox.Text))
        {
            MessageBox.Show(this, "工作目录不能为空。", "设置", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (_profiles.Count == 0 || !_profiles.Any(profile => profile.Enabled))
        {
            MessageBox.Show(this, "请至少添加并启用一个模型。", "设置", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        foreach (var profile in _profiles.Where(profile => profile.Enabled))
        {
            if (string.IsNullOrWhiteSpace(profile.Endpoint) ||
                !Uri.TryCreate(profile.Endpoint, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                MessageBox.Show(this, $"模型「{profile.Label}」的请求地址无效。", "设置", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (string.IsNullOrWhiteSpace(profile.ApiKey) || string.IsNullOrWhiteSpace(profile.ModelId))
            {
                MessageBox.Show(this, $"模型「{profile.Label}」缺少 API 密钥或模型 ID。", "设置", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }

        DialogResult = true;
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => DialogResult = false;
}
