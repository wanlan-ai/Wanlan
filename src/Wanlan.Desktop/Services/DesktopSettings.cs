using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Wanlan.Desktop.Services;

/// <summary>一个可用的自定义模型：包含协议格式、端点、密钥与启用状态。</summary>
internal sealed class ModelProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>在模型列表中展示的名称，未设置时默认显示 ModelId。</summary>
    public string DisplayName { get; set; } = string.Empty;

    public string ModelId { get; set; } = string.Empty;

    /// <summary>API 格式：openai（OpenAI Chat Completions）/ anthropic（Anthropic Messages）。</summary>
    public string ApiFormat { get; set; } = "openai";

    /// <summary>自定义请求地址；未勾选 FullUrl 时会自动补全 /chat/completions 或 /v1/messages。</summary>
    public string Endpoint { get; set; } = string.Empty;

    /// <summary>Endpoint 是否为完整请求地址。</summary>
    public bool FullUrl { get; set; }

    public string ApiKey { get; set; } = string.Empty;

    public bool Enabled { get; set; } = true;

    [JsonIgnore]
    public string Label => string.IsNullOrWhiteSpace(DisplayName) ? ModelId : DisplayName.Trim();

    [JsonIgnore]
    public bool IsAnthropic => string.Equals(ApiFormat, "anthropic", StringComparison.OrdinalIgnoreCase);

    [JsonIgnore]
    public string FormatText => IsAnthropic ? "Anthropic Messages 格式" : "OpenAI Chat Completions 格式";

    [JsonIgnore]
    public string ProviderText => IsAnthropic ? "自定义(Anthropic)" : "自定义(OpenAI)";

    public ModelProfile Clone() => (ModelProfile)MemberwiseClone();
}

/// <summary>桌面端设置，持久化到 %APPDATA%\Wanlan\settings.json，并转换为共享的 HarnessConfig。</summary>
internal sealed class DesktopSettings
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public string Endpoint { get; set; } = "https://api.openai.com/v1";

    public string Model { get; set; } = "gpt-4o-mini";

    /// <summary>可切换的模型列表（旧字段，保留用于兼容与导出）。</summary>
    public List<string> Models { get; set; } = new() { "gpt-4o-mini", "gpt-4o" };

    public string ApiKey { get; set; } = string.Empty;

    /// <summary>模型管理：可用的自定义模型列表。</summary>
    public List<ModelProfile> ModelProfiles { get; set; } = [];

    public string WorkingDirectory { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Wanlan");

    public bool RequireApproval { get; set; } = true;

    /// <summary>权限模式：manual 手动审批 / auto 自动审批 / full 完全访问。</summary>
    public string PermissionMode { get; set; } = "manual";

    /// <summary>Agent 模式：plan 计划模式 / execute 执行模式，默认执行模式。</summary>
    public string AgentMode { get; set; } = "execute";

    /// <summary>开发者选项：是否在右侧面板显示「运行状态」区域，默认关闭。</summary>
    public bool ShowRuntimeStatus { get; set; }

    public bool EnableTracing { get; set; }

    public int MaxContextWindowTokens { get; set; } = 128_000;

    public int MaxOutputTokens { get; set; } = 8_192;

    public int MaxIterationsPerRequest { get; set; } = 40;

    public static string FilePath => Path.Combine(SettingsDirectory, "settings.json");

    private static string SettingsDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Wanlan");

    private static string LegacySettingsFile =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MyHarness", "settings.json");

    public IEnumerable<ModelProfile> EnabledProfiles =>
        ModelProfiles.Where(profile => profile.Enabled && !string.IsNullOrWhiteSpace(profile.ModelId));

    /// <summary>当前生效的模型：优先匹配 settings.Model，否则取第一个启用的模型。</summary>
    public ModelProfile? ActiveProfile =>
        EnabledProfiles.FirstOrDefault(profile => string.Equals(profile.ModelId, Model, StringComparison.OrdinalIgnoreCase))
        ?? EnabledProfiles.FirstOrDefault();

    public static DesktopSettings Load()
    {
        MigrateLegacySettings();

        DesktopSettings settings;
        try
        {
            settings = File.Exists(FilePath)
                ? JsonSerializer.Deserialize<DesktopSettings>(File.ReadAllText(FilePath), Json) ?? new DesktopSettings()
                : new DesktopSettings();
        }
        catch
        {
            settings = new DesktopSettings();
        }

        // 旧版本只有单端点/单模型/单密钥，迁移为一条模型记录
        settings.ModelProfiles ??= [];
        if (settings.ModelProfiles.Count == 0 &&
            !string.IsNullOrWhiteSpace(settings.Endpoint) &&
            !string.IsNullOrWhiteSpace(settings.Model))
        {
            settings.ModelProfiles.Add(new ModelProfile
            {
                ModelId = settings.Model,
                Endpoint = settings.Endpoint,
                ApiKey = settings.ApiKey,
                ApiFormat = "openai",
                Enabled = true,
            });
        }

        // 环境变量优先，方便不落盘保存密钥；保留 HARNESS_* 兼容旧配置
        var envApiKey = ReadEnv("WANLAN_API_KEY", "HARNESS_API_KEY");
        var envEndpoint = ReadEnv("WANLAN_ENDPOINT", "HARNESS_ENDPOINT");
        var envModel = ReadEnv("WANLAN_MODEL", "HARNESS_MODEL");
        settings.ApiKey = envApiKey ?? settings.ApiKey;
        settings.Endpoint = envEndpoint ?? settings.Endpoint;
        settings.Model = envModel ?? settings.Model;

        var active = settings.ActiveProfile;
        if (active is not null)
        {
            if (envApiKey is not null)
            {
                active.ApiKey = envApiKey;
            }

            if (envEndpoint is not null)
            {
                active.Endpoint = envEndpoint;
            }

            if (envModel is not null)
            {
                active.ModelId = envModel;
            }

            settings.Model = active.ModelId;
            settings.SyncLegacyFromActive();
        }

        // 当前模型必须出现在可切换列表里
        settings.Models ??= new List<string>();
        if (!string.IsNullOrWhiteSpace(settings.Model) &&
            !settings.Models.Contains(settings.Model, StringComparer.OrdinalIgnoreCase))
        {
            settings.Models.Insert(0, settings.Model);
        }

        return settings;
    }

    /// <summary>首次启动 Wanlan 时，把旧版 MyHarness 的设置复制过来，避免用户重新配置。</summary>
    private static void MigrateLegacySettings()
    {
        try
        {
            if (!File.Exists(FilePath) && File.Exists(LegacySettingsFile))
            {
                Directory.CreateDirectory(SettingsDirectory);
                File.Copy(LegacySettingsFile, FilePath);
            }
        }
        catch
        {
            // 迁移失败时按全新配置启动
        }
    }

    private static string? ReadEnv(string name, string legacyName) =>
        Environment.GetEnvironmentVariable(name) ?? Environment.GetEnvironmentVariable(legacyName);

    public void Save()
    {
        SyncLegacyFromActive();
        Directory.CreateDirectory(SettingsDirectory);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
    }

    /// <summary>把当前生效模型的字段同步到旧版单模型字段，保证 settings.json 兼容。</summary>
    public void SyncLegacyFromActive()
    {
        var active = ActiveProfile;
        if (active is null)
        {
            return;
        }

        Model = active.ModelId;
        Endpoint = active.Endpoint;
        ApiKey = active.ApiKey;
        Models = EnabledProfiles.Select(profile => profile.Label).Distinct().ToList();
        if (!Models.Contains(active.Label))
        {
            Models.Insert(0, active.Label);
        }
    }

    public bool IsComplete => ActiveProfile is not null
                              && !string.IsNullOrWhiteSpace(ActiveProfile.ApiKey)
                              && !string.IsNullOrWhiteSpace(ActiveProfile.Endpoint)
                              && !string.IsNullOrWhiteSpace(ActiveProfile.ModelId);

    public HarnessConfig ToHarnessConfig()
    {
        var active = ActiveProfile;
        return new HarnessConfig
        {
            Endpoint = active?.Endpoint ?? Endpoint,
            Model = active?.ModelId ?? Model,
            ApiKey = active?.ApiKey ?? ApiKey,
            ApiFormat = active?.ApiFormat ?? "openai",
            FullUrl = active?.FullUrl ?? false,
            WorkingDirectory = WorkingDirectory,
            AgentName = "wanlan",
            Instructions = "你是一个严谨的软件工程助理，擅长在本地工作区里读写代码、检索资料和执行命令。",
            MaxContextWindowTokens = MaxContextWindowTokens,
            MaxOutputTokens = MaxOutputTokens,
            MaxIterationsPerRequest = MaxIterationsPerRequest,
            RequireApproval = RequireApproval,
            EnableTracing = EnableTracing,
        };
    }
}
