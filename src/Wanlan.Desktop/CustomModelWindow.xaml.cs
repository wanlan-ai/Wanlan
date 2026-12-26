using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Wanlan.Desktop.Services;

namespace Wanlan.Desktop;

internal partial class CustomModelWindow : Window
{
    private readonly ModelProfile _profile;
    private bool _keyVisible;

    public CustomModelWindow(ModelProfile? existing = null)
    {
        InitializeComponent();
        _profile = existing?.Clone() ?? new ModelProfile();
        TitleText.Text = existing is null ? "自定义模型" : "编辑模型";

        FormatCombo.SelectedIndex = _profile.IsAnthropic ? 1 : 0;
        EndpointBox.Text = _profile.Endpoint;
        FullUrlToggle.IsChecked = _profile.FullUrl;
        ModelIdBox.Text = _profile.ModelId;
        DisplayNameBox.Text = _profile.DisplayName;
        KeyPasswordBox.Password = _profile.ApiKey;

        UpdateEndpointHints();
        UpdateNameCounter();
        UpdateKeyPlaceholder();
    }

    /// <summary>保存后的模型配置；取消时为 null。</summary>
    public ModelProfile? Result { get; private set; }

    private string CurrentFormat => (FormatCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "openai";

    private string ApiKeyValue => _keyVisible ? KeyPlainBox.Text : KeyPasswordBox.Password;

    private void OnTitleBarDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void OnFormatChanged(object sender, SelectionChangedEventArgs e) => UpdateEndpointHints();

    private void OnFullUrlChanged(object sender, RoutedEventArgs e) => UpdateEndpointHints();

    private void UpdateEndpointHints()
    {
        if (EndpointHintText is null || EndpointPlaceholder is null || FullUrlToggle is null || FormatCombo is null)
        {
            return;
        }

        var anthropic = CurrentFormat == "anthropic";
        var fullUrl = FullUrlToggle.IsChecked == true;
        EndpointPlaceholder.Text = anthropic ? "例如 https://api.anthropic.com" : "例如 https://api.openai.com/v1";
        EndpointHintText.Text = fullUrl
            ? "将直接使用填写的完整请求地址，不再自动追加路径。"
            : anthropic
                ? "请填写兼容 Anthropic Messages API 的服务端点地址，不要以斜杠结尾。/v1/messages 将会被补充到你填写的地址末尾。"
                : "请填写兼容 OpenAI API 的服务端点地址，不要以斜杠结尾。/chat/completions 将会被补充到你填写的地址末尾。";
    }

    private void OnKeyPasswordChanged(object sender, RoutedEventArgs e) => UpdateKeyPlaceholder();

    private void OnKeyPlainChanged(object sender, TextChangedEventArgs e) => UpdateKeyPlaceholder();

    private void UpdateKeyPlaceholder()
    {
        if (KeyPlaceholder is null || KeyPasswordBox is null || KeyPlainBox is null)
        {
            return;
        }

        var empty = _keyVisible ? string.IsNullOrEmpty(KeyPlainBox.Text) : string.IsNullOrEmpty(KeyPasswordBox.Password);
        KeyPlaceholder.Visibility = empty && !_keyVisible ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnEyeClick(object sender, RoutedEventArgs e)
    {
        _keyVisible = !_keyVisible;
        if (_keyVisible)
        {
            KeyPlainBox.Text = KeyPasswordBox.Password;
            KeyPasswordBox.Visibility = Visibility.Collapsed;
            KeyPlainBox.Visibility = Visibility.Visible;
            KeyPlainBox.Focus();
            KeyPlainBox.CaretIndex = KeyPlainBox.Text.Length;
            EyeButton.Content = "\uED1A";
            EyeButton.ToolTip = "隐藏密钥";
        }
        else
        {
            KeyPasswordBox.Password = KeyPlainBox.Text;
            KeyPlainBox.Visibility = Visibility.Collapsed;
            KeyPasswordBox.Visibility = Visibility.Visible;
            KeyPasswordBox.Focus();
            EyeButton.Content = "\uE890";
            EyeButton.ToolTip = "显示密钥";
        }

        UpdateKeyPlaceholder();
    }

    private void OnDisplayNameChanged(object sender, TextChangedEventArgs e) => UpdateNameCounter();

    private void UpdateNameCounter()
    {
        if (NameCounter is null || DisplayNameBox is null)
        {
            return;
        }

        NameCounter.Text = $"{DisplayNameBox.Text.Length}/64";
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        var endpointText = EndpointBox.Text.Trim();
        var apiKey = ApiKeyValue.Trim();
        var modelId = ModelIdBox.Text.Trim();

        if (string.IsNullOrWhiteSpace(endpointText))
        {
            ShowError("请填写自定义请求地址。");
            return;
        }

        if (!Uri.TryCreate(endpointText, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            ShowError("请求地址需为合法的 http(s) URL。");
            return;
        }

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            ShowError("请填写 API 密钥。");
            return;
        }

        if (string.IsNullOrWhiteSpace(modelId))
        {
            ShowError("请填写模型 ID。");
            return;
        }

        _profile.ApiFormat = CurrentFormat;
        _profile.Endpoint = endpointText;
        _profile.FullUrl = FullUrlToggle.IsChecked == true;
        _profile.ApiKey = apiKey;
        _profile.ModelId = modelId;
        _profile.DisplayName = DisplayNameBox.Text.Trim();
        Result = _profile;
        DialogResult = true;
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => DialogResult = false;
}
