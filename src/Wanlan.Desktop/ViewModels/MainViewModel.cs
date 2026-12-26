using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Wanlan.Desktop.Services;

namespace Wanlan.Desktop.ViewModels;

internal sealed class MainViewModel : ObservableObject
{
    private const int MaxApprovalRounds = 16;

    private readonly DesktopSettings _settings;
    private readonly HashSet<string> _alwaysApproved = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ToolCallItem> _toolItems = new(StringComparer.Ordinal);

    private TaskGroupItem? _currentTask;
    private readonly List<ReasoningItem> _turnReasonings = new();
    private AIAgent? _agent;
    private SessionStore? _store;
    private SessionCatalogStore? _catalog;
    private HarnessRuntime? _runtime;
    private AgentSession? _session;
    private CancellationTokenSource? _turnCts;
    private string _workspaceRoot = string.Empty;
    private string _mode = "plan";
    private bool _showArchived;

    private string _inputText = string.Empty;
    private bool _isBusy;
    private bool _isConfigured;
    private bool _isRightPanelVisible = true;
    private string _statusText = "未连接";
    private string _errorText = string.Empty;
    private string _sessionId = string.Empty;
    private string _sessionTitle = "新对话";
    private string _extensionSummaryText = "未加载";
    private SessionListItem? _selectedSession;
    private SessionListItem? _menuSession;

    public MainViewModel(DesktopSettings settings)
    {
        _settings = settings;

        SendCommand = new RelayCommand(_ => _ = SendAsync(), _ => CanSend());
        StopCommand = new RelayCommand(_ => _turnCts?.Cancel(), _ => IsBusy);
        NewSessionCommand = new RelayCommand(_ => _ = StartNewSessionAsync(), _ => !IsBusy && IsConfigured);
        ApproveCommand = new RelayCommand(p => Resolve(p as ApprovalItem, ApprovalDecision.Approved));
        RejectCommand = new RelayCommand(p => Resolve(p as ApprovalItem, ApprovalDecision.Rejected));
        AlwaysAllowCommand = new RelayCommand(p => Resolve(p as ApprovalItem, ApprovalDecision.AlwaysApproved));
        SuggestionCommand = new RelayCommand(p => InputText = p as string ?? string.Empty);
        ToggleRightPanelCommand = new RelayCommand(_ => ToggleRightPanel());
        ToggleArchivedCommand = new RelayCommand(_ => ShowArchived = !ShowArchived);
        PinSessionCommand = new RelayCommand(p => TogglePin(p as SessionListItem));
        ArchiveSessionCommand = new RelayCommand(p => ToggleArchive(p as SessionListItem));
        RemoveSessionCommand = new RelayCommand(p => _ = RemoveSessionAsync(p as SessionListItem));

        Messages.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasMessages));

        RefreshModels();
    }

    public ObservableCollection<string> Models { get; } = [];

    /// <summary>按设置同步可切换的模型列表（来自模型管理中已启用的模型）。</summary>
    private void RefreshModels()
    {
        Models.Clear();
        foreach (var label in _settings.EnabledProfiles.Select(profile => profile.Label).Where(l => !string.IsNullOrWhiteSpace(l)).Distinct())
        {
            Models.Add(label);
        }

        var activeLabel = _settings.ActiveProfile?.Label;
        if (!string.IsNullOrWhiteSpace(activeLabel) && !Models.Contains(activeLabel))
        {
            Models.Insert(0, activeLabel);
        }
    }

    /// <summary>切换模型：写回设置并重新装配 Agent，当前会话历史会保留。</summary>
    public async Task SwitchModelAsync(string label)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return;
        }

        var profile = _settings.EnabledProfiles.FirstOrDefault(p => string.Equals(p.Label, label, StringComparison.Ordinal));
        if (profile is null ||
            string.Equals(profile.ModelId, _settings.Model, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(_settings.ActiveProfile?.Id, profile.Id, StringComparison.Ordinal))
        {
            return;
        }

        _settings.Model = profile.ModelId;
        _settings.Save();
        RefreshModels();
        OnPropertyChanged(nameof(ModelText));
        await ReinitializeAsync();
    }

    public ObservableCollection<ChatItem> Messages { get; } = [];

    public ObservableCollection<SessionListItem> Sessions { get; } = [];

    public ObservableCollection<TodoDisplayItem> Todos { get; } = [];

    public ObservableCollection<string> ToolNames { get; } = [];

    public RelayCommand SendCommand { get; }

    public RelayCommand StopCommand { get; }

    public RelayCommand NewSessionCommand { get; }

    public RelayCommand ApproveCommand { get; }

    public RelayCommand RejectCommand { get; }

    public RelayCommand AlwaysAllowCommand { get; }

    public RelayCommand SuggestionCommand { get; }

    public RelayCommand ToggleRightPanelCommand { get; }

    public RelayCommand ToggleArchivedCommand { get; }

    public RelayCommand PinSessionCommand { get; }

    public RelayCommand ArchiveSessionCommand { get; }

    public RelayCommand RemoveSessionCommand { get; }

    /// <summary>由窗口注入的确认框（删除会话等破坏性操作）。</summary>
    public Func<string, bool>? ConfirmRequested { get; set; }

    public bool ShowArchived
    {
        get => _showArchived;
        set
        {
            if (SetProperty(ref _showArchived, value))
            {
                _ = RefreshSessionsAsync();
            }
        }
    }

    public string ExtensionSummaryText
    {
        get => _extensionSummaryText;
        private set => SetProperty(ref _extensionSummaryText, value);
    }

    public event Action? ScrollRequested;

    public string InputText
    {
        get => _inputText;
        set
        {
            if (SetProperty(ref _inputText, value))
            {
                OnPropertyChanged(nameof(IsInputEmpty));
                SendCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool IsInputEmpty => string.IsNullOrEmpty(_inputText);

    public bool HasMessages => Messages.Count > 0;

    public bool HasTodos => Todos.Count > 0;

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                SendCommand.RaiseCanExecuteChanged();
                StopCommand.RaiseCanExecuteChanged();
                NewSessionCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool IsConfigured
    {
        get => _isConfigured;
        private set
        {
            if (SetProperty(ref _isConfigured, value))
            {
                SendCommand.RaiseCanExecuteChanged();
                NewSessionCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool IsRightPanelVisible
    {
        get => _isRightPanelVisible;
        set => SetProperty(ref _isRightPanelVisible, value);
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public string ErrorText
    {
        get => _errorText;
        private set
        {
            if (SetProperty(ref _errorText, value))
            {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    public bool HasError => !string.IsNullOrEmpty(_errorText);

    public string SessionId
    {
        get => _sessionId;
        private set => SetProperty(ref _sessionId, value);
    }

    public string SessionTitle
    {
        get => _sessionTitle;
        private set => SetProperty(ref _sessionTitle, value);
    }

    public string ModelText => _settings.ActiveProfile?.Label ?? _settings.Model;

    private static readonly PermissionModeOption[] Modes =
    [
        new("manual", "手动审批",
            "危险命令拦截已启用，需审批的操作由用户逐一确认。"),
        new("auto", "自动审批",
            "危险命令拦截已启用，不再弹出审批卡片。"),
        new("full", "完全访问",
            "审批已关闭，工具调用自动放行；文件工具仍以工作区为根目录，危险命令黑名单仍会拦截。"),
    ];

    public IReadOnlyList<PermissionModeOption> PermissionModes => Modes;

    public string PermissionModeId
    {
        get
        {
            var id = _settings.PermissionMode;
            return Modes.Any(mode => string.Equals(mode.Id, id, StringComparison.OrdinalIgnoreCase))
                ? id.ToLowerInvariant()
                : "manual";
        }
    }

    public string PermissionModeName => CurrentPermissionMode.Name;

    public string PermissionModeDescription => CurrentPermissionMode.Description;

    public string PermissionIconGlyph => PermissionModeId == "full" ? "\uE785" : "\uE72E";

    private PermissionModeOption CurrentPermissionMode =>
        Modes.FirstOrDefault(mode => string.Equals(mode.Id, PermissionModeId, StringComparison.Ordinal)) ?? Modes[0];

    /// <summary>切换权限模式：写回设置；手动审批以外的模式不再向用户弹出审批卡片。</summary>
    public void SetPermissionMode(string id)
    {
        if (!Modes.Any(mode => string.Equals(mode.Id, id, StringComparison.OrdinalIgnoreCase)) ||
            string.Equals(PermissionModeId, id, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _settings.PermissionMode = id.ToLowerInvariant();
        _settings.Save();
        OnPropertyChanged(nameof(PermissionModeId));
        OnPropertyChanged(nameof(PermissionModeName));
        OnPropertyChanged(nameof(PermissionModeDescription));
        OnPropertyChanged(nameof(PermissionIconGlyph));
    }

    private bool IsManualApproval => PermissionModeId == "manual";

    public string EndpointText => _settings.ActiveProfile?.Endpoint ?? _settings.Endpoint;

    public string ModeText => _mode == "plan" ? "计划" : "执行";

    /// <summary>开发者选项：右侧面板是否展示「运行状态」区域，默认关闭。</summary>
    public bool ShowRuntimeStatus => _settings.ShowRuntimeStatus;

    public string WorkspaceText => _workspaceRoot;

    public SessionListItem? SelectedSession
    {
        get => _selectedSession;
        set
        {
            if (!SetProperty(ref _selectedSession, value) || value is null)
            {
                return;
            }

            if (_store is not null && value.Id != _store.CurrentId)
            {
                _ = SelectSessionAsync(value.Id);
            }
        }
    }

    public bool IsPlanMode
    {
        get => _mode == "plan";
        set
        {
            if (value)
            {
                _ = SetModeAsync("plan");
            }
        }
    }

    public bool IsExecuteMode
    {
        get => _mode == "execute";
        set
        {
            if (value)
            {
                _ = SetModeAsync("execute");
            }
        }
    }

    public async Task InitializeAsync()
    {
        CancelCurrentTurn();
        Messages.Clear();
        Todos.Clear();
        _alwaysApproved.Clear();

        try
        {
            var config = _settings.ToHarnessConfig();
            _workspaceRoot = Path.GetFullPath(config.WorkingDirectory);
            Directory.CreateDirectory(_workspaceRoot);

            var chatClient = ChatClientFactory.Create(config);
            if (_runtime is not null)
            {
                await _runtime.DisposeAsync();
                _runtime = null;
            }

            _runtime = await HarnessRuntimeFactory.CreateAsync(chatClient, config, _workspaceRoot, NullLoggerFactory.Instance);
            _agent = _runtime.Agent;
            _store = new SessionStore(_agent, _workspaceRoot);
            _catalog = SessionCatalogStore.Load(_workspaceRoot);

            ToolNames.Clear();
            foreach (var tool in _runtime.Tools)
            {
                ToolNames.Add(tool.Name);
            }

            ExtensionSummaryText = _runtime.Extensions.DescribeSummary()
                                   + (_runtime.Warnings.Count > 0 ? $" · {_runtime.Warnings.Count} 个连接失败" : string.Empty);

            await RestoreLatestSessionAsync();

            // 设置里的默认模式对当前会话生效
            await SetModeAsync(_settings.AgentMode);

            IsConfigured = true;
            ErrorText = string.Empty;
            StatusText = "就绪";
        }
        catch (Exception ex)
        {
            _agent = null;
            _store = null;
            _session = null;
            IsConfigured = false;
            ErrorText = ex.Message;
            StatusText = "未连接";
            ExtensionSummaryText = "未加载";
        }
        finally
        {
            RefreshModels();
            OnPropertyChanged(nameof(ModelText));
            OnPropertyChanged(nameof(EndpointText));
            OnPropertyChanged(nameof(WorkspaceText));
            OnPropertyChanged(nameof(ShowRuntimeStatus));
        }
    }

    public Task ReinitializeAsync() => InitializeAsync();

    public void CancelCurrentTurn() => _turnCts?.Cancel();

    private bool CanSend() => !IsBusy && IsConfigured && !string.IsNullOrWhiteSpace(InputText);

    private async Task StartNewSessionAsync()
    {
        if (_store is null)
        {
            return;
        }

        _session = await _store.CreateNewAsync();
        _catalog?.Ensure(_store.CurrentId, "新对话");
        _catalog?.Save();
        Messages.Clear();
        Todos.Clear();
        _alwaysApproved.Clear();
        SessionId = _store.CurrentId;
        SessionTitle = "新对话";
        await RefreshSessionsAsync();
        await SetModeAsync(_settings.AgentMode);
        StatusText = "就绪";
    }

    /// <summary>
    /// 启动时恢复最近使用的会话；只有确实没有可用会话时才新建，
    /// 避免每次启动都凭空多出一条空会话。
    /// </summary>
    private async Task RestoreLatestSessionAsync()
    {
        if (_store is null)
        {
            await StartNewSessionAsync();
            return;
        }

        var latest = _catalog?.Records
            .Where(record => !record.Archived)
            .Select(record => new
            {
                record.Id,
                Path = WorkspaceLayout.SessionFile(_workspaceRoot, record.Id),
            })
            .Where(entry => File.Exists(entry.Path))
            .OrderByDescending(entry => File.GetLastWriteTimeUtc(entry.Path))
            .FirstOrDefault();

        if (latest is not null)
        {
            try
            {
                if (await _store.TryLoadAsync(latest.Id) is { } session)
                {
                    _session = session;
                    SessionId = latest.Id;
                    SessionTitle = _catalog?.TitleOf(latest.Id) is { Length: > 0 } title
                        ? title
                        : TranscriptStore.Title(_workspaceRoot, latest.Id) ?? "新对话";
                    Messages.Clear();
                    foreach (var item in TranscriptStore.Load(_workspaceRoot, latest.Id))
                    {
                        Messages.Add(item);
                    }

                    await RefreshTodosAsync();
                    await RefreshSessionsAsync();
                    await RefreshModeAsync();
                    StatusText = "就绪";
                    return;
                }
            }
            catch
            {
                // 会话文件无法解析时退回新建
            }
        }

        await StartNewSessionAsync();
    }

    private async Task SendAsync()
    {
        if (!CanSend() || _agent is null || _session is null)
        {
            return;
        }

        var text = InputText.Trim();
        InputText = string.Empty;
        if (SessionTitle == "新对话")
        {
            SessionTitle = text.Length > 30 ? text[..30] + "…" : text;
            _catalog?.Rename(SessionId, SessionTitle);
            _catalog?.Save();
        }

        Messages.Add(new UserMessageItem(text));
        await RunTurnAsync(text);
    }

    private async Task RunTurnAsync(object message)
    {
        if (_agent is null || _session is null)
        {
            return;
        }

        IsBusy = true;
        StatusText = "生成中…";
        _toolItems.Clear();
        _currentTask = null;
        _turnReasonings.Clear();

        using var cts = new CancellationTokenSource();
        _turnCts = cts;

        var stopwatch = Stopwatch.StartNew();
        var usage = new UsageAccumulator();

        try
        {
            for (var round = 0; round < MaxApprovalRounds; round++)
            {
                var state = new RoundState();

                await foreach (var update in StreamAsync(message, cts.Token))
                {
                    foreach (var content in update.Contents)
                    {
                        HandleContent(content, state, usage);
                    }

                    RaiseScroll();
                }

                state.Reasoning?.Finish();

                if (state.Approvals.Count == 0)
                {
                    break;
                }

                var responses = new List<AIContent>(state.Approvals.Count);
                foreach (var request in state.Approvals)
                {
                    var call = request.ToolCall as FunctionCallContent;
                    var toolName = call?.Name ?? "unknown";

                    if (!IsManualApproval || !_settings.RequireApproval || _alwaysApproved.Contains(toolName))
                    {
                        responses.Add(request.CreateResponse(true, "auto-approved"));
                        continue;
                    }

                    var item = new ApprovalItem(request, call);
                    Messages.Add(item);
                    RaiseScroll();

                    var decision = await item.WaitAsync(cts.Token);
                    if (decision == ApprovalDecision.Cancelled)
                    {
                        throw new OperationCanceledException(cts.Token);
                    }

                    if (decision == ApprovalDecision.AlwaysApproved)
                    {
                        _alwaysApproved.Add(toolName);
                    }

                    var approved = decision != ApprovalDecision.Rejected;
                    responses.Add(request.CreateResponse(approved, approved ? null : "用户拒绝执行"));
                }

                message = new ChatMessage(ChatRole.User, responses);
            }

            StatusText = $"完成 · {stopwatch.Elapsed.TotalSeconds:F1}s";
        }
        catch (OperationCanceledException)
        {
            StatusText = "已停止";
        }
        catch (Exception ex)
        {
            Messages.Add(new SystemNoticeItem($"运行失败：{ex.Message}", isError: true));
            StatusText = "出错";
        }
        finally
        {
            // 中断 / 出错时可能停在「思考中」，收尾保证折叠栏状态正确（含任务组内的思考）
            foreach (var reasoning in Messages.OfType<ReasoningItem>())
            {
                reasoning.Finish();
            }

            foreach (var reasoning in _turnReasonings)
            {
                reasoning.Finish();
            }

            _turnReasonings.Clear();

            // 任务收尾：记录耗时与 token 并折叠汇总
            _currentTask?.Finish(stopwatch.Elapsed, usage.InputTokens, usage.OutputTokens);
            _currentTask = null;

            IsBusy = false;
            _turnCts = null;

            if (_session is not null)
            {
                TranscriptStore.Save(_workspaceRoot, SessionId, Messages);
                try
                {
                    await _store!.SaveAsync(_session);
                }
                catch
                {
                    // 会话状态保存失败不影响界面
                }
            }

            await RefreshTodosAsync();
            await RefreshSessionsAsync();
            RaiseScroll();
        }
    }

    private IAsyncEnumerable<AgentResponseUpdate> StreamAsync(object message, CancellationToken cancellationToken) =>
        message switch
        {
            string text => _agent!.RunStreamingAsync(text, _session!, cancellationToken: cancellationToken),
            ChatMessage chatMessage => _agent!.RunStreamingAsync(chatMessage, _session!, cancellationToken: cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(message)),
        };

    private void HandleContent(
        AIContent content,
        RoundState round,
        UsageAccumulator usage)
    {
        switch (content)
        {
            case TextContent { Text.Length: > 0 } text:
                // 正文开始输出，思考过程自动折叠
                round.Reasoning?.Finish();

                if (!round.Assistant.IsAttached)
                {
                    round.Assistant.IsAttached = true;
                    Messages.Add(round.Assistant);
                }

                round.Assistant.Append(text.Text);
                break;

            case TextReasoningContent { Text.Length: > 0 } reasoning:
                if (round.Reasoning is not { IsThinking: true } thinking)
                {
                    thinking = new ReasoningItem();
                    round.Reasoning = thinking;
                    _turnReasonings.Add(thinking);

                    // 任务已开始后思考过程直接进任务组；任务开始前的暂存顶层，等首个工具调用时一并迁入
                    if (_currentTask is not null)
                    {
                        _currentTask.Attach(thinking);
                    }
                    else
                    {
                        Messages.Add(thinking);
                    }
                }

                thinking.Append(reasoning.Text);
                break;

            case FunctionCallContent call when !call.InformationalOnly:
                if (_toolItems.ContainsKey(call.CallId))
                {
                    break;
                }

                var tool = new ToolCallItem(call.Name, FormatArguments(call), call.CallId);
                _toolItems[call.CallId] = tool;

                // 同一轮的工具调用收进一个任务折叠组，思考过程一并迁入，运行中展开、结束后折叠汇总
                if (_currentTask is null)
                {
                    _currentTask = new TaskGroupItem();
                    foreach (var thinkingItem in _turnReasonings)
                    {
                        if (Messages.Remove(thinkingItem))
                        {
                            _currentTask.Attach(thinkingItem);
                        }
                    }

                    Messages.Add(_currentTask);
                }

                _currentTask.AddStep(tool);
                break;

            case FunctionResultContent result:
                if (_toolItems.TryGetValue(result.CallId, out var item))
                {
                    item.ResultText = result.Result?.ToString() ?? string.Empty;
                    item.Status = result.Exception is not null
                        ? ToolStatus.Failed
                        : item.ResultText.Contains("rejected", StringComparison.OrdinalIgnoreCase)
                            ? ToolStatus.Rejected
                            : item.ResultText.StartsWith("exit=", StringComparison.Ordinal) &&
                              !item.ResultText.StartsWith("exit=0", StringComparison.Ordinal)
                                ? ToolStatus.Failed
                                : ToolStatus.Done;
                }

                break;

            case UsageContent { Details: { } details }:
                usage.Add(details);
                break;

            case ToolApprovalRequestContent request when round.SeenRequests.Add(request.RequestId):
                round.Approvals.Add(request);
                break;
        }
    }

    private void Resolve(ApprovalItem? item, ApprovalDecision decision)
    {
        if (item is null)
        {
            return;
        }

        if (decision == ApprovalDecision.AlwaysApproved)
        {
            _alwaysApproved.Add(item.ToolName);
        }

        item.Resolve(decision);
    }

    private async Task SelectSessionAsync(string id)
    {
        if (_store is null || IsBusy)
        {
            return;
        }

        var session = await _store.TryLoadAsync(id);
        if (session is null)
        {
            return;
        }

        _session = session;
        SessionId = id;

        Messages.Clear();
        foreach (var item in TranscriptStore.Load(_workspaceRoot, id))
        {
            Messages.Add(item);
        }

        SessionTitle = _catalog?.TitleOf(id) is { Length: > 0 } title
            ? title
            : TranscriptStore.Title(_workspaceRoot, id) ?? "新对话";
        await RefreshTodosAsync();
        await RefreshModeAsync();
        RaiseScroll();
    }

    private async Task RefreshSessionsAsync()
    {
        if (_store is null)
        {
            return;
        }

        var currentId = _store.CurrentId;
        var records = _catalog?.Records.ToList() ?? [];
        var items = records
            .Where(record => File.Exists(WorkspaceLayout.SessionFile(_workspaceRoot, record.Id)))
            .Select(record => new SessionListItem(
                record.Id,
                string.IsNullOrWhiteSpace(record.Title)
                    ? TranscriptStore.Title(_workspaceRoot, record.Id) ?? "新对话"
                    : record.Title,
                new DateTimeOffset(File.GetLastWriteTimeUtc(
                    WorkspaceLayout.SessionFile(_workspaceRoot, record.Id))),
                record.Pinned,
                record.Archived))
            .Where(item => ShowArchived || !item.IsArchived)
            .OrderByDescending(item => item.IsPinned)
            .ToList();

        Sessions.Clear();
        foreach (var item in items)
        {
            item.IsActive = item.Id == currentId;
            Sessions.Add(item);
        }

        _selectedSession = items.FirstOrDefault(item => item.Id == currentId);
        OnPropertyChanged(nameof(SelectedSession));
        await Task.CompletedTask;
    }

    private void TogglePin(SessionListItem? item)
    {
        if (item is null || _catalog is null)
        {
            return;
        }

        CloseSessionMenu();
        _catalog.SetPinned(item.Id, !item.IsPinned);
        _catalog.Save();
        _ = RefreshSessionsAsync();
    }

    private void ToggleArchive(SessionListItem? item)
    {
        if (item is null || _catalog is null)
        {
            return;
        }

        CloseSessionMenu();
        _catalog.SetArchived(item.Id, !item.IsArchived);
        _catalog.Save();
        _ = RefreshSessionsAsync();
    }

    public async Task RenameSessionAsync(SessionListItem? item, string title)
    {
        if (item is null || _catalog is null || string.IsNullOrWhiteSpace(title))
        {
            return;
        }

        _catalog.Rename(item.Id, title.Trim());
        _catalog.Save();
        if (item.Id == SessionId)
        {
            SessionTitle = title.Trim();
        }

        await RefreshSessionsAsync();
    }

    public async Task MoveSessionAsync(string id, string targetId)
    {
        if (_catalog is null)
        {
            return;
        }

        _catalog.MoveBefore(id, targetId);
        _catalog.Save();
        await RefreshSessionsAsync();
    }

    private async Task RemoveSessionAsync(SessionListItem? item)
    {
        if (item is null || _catalog is null || _store is null)
        {
            return;
        }

        if (ConfirmRequested?.Invoke($"确定移除会话「{item.Title}」？该操作会删除本地会话记录。") != true)
        {
            return;
        }

        CloseSessionMenu();
        _catalog.Remove(item.Id);
        _catalog.Save();

        if (item.Id == SessionId)
        {
            await StartNewSessionAsync();
        }
        else
        {
            await RefreshSessionsAsync();
        }
    }

    /// <summary>「更多」菜单当前对应的会话；为空表示菜单关闭。</summary>
    public SessionListItem? MenuSession
    {
        get => _menuSession;
        private set
        {
            if (SetProperty(ref _menuSession, value))
            {
                OnPropertyChanged(nameof(IsSessionMenuOpen));
            }
        }
    }

    public bool IsSessionMenuOpen => _menuSession is not null;

    public void OpenSessionMenu(SessionListItem item) => MenuSession = item;

    public void CloseSessionMenu() => MenuSession = null;

    public async ValueTask DisposeAsync()
    {
        if (_runtime is not null)
        {
            await _runtime.DisposeAsync();
            _runtime = null;
        }
    }

    private async Task RefreshTodosAsync()
    {
        if (_agent is null || _session is null)
        {
            return;
        }

        var provider = _agent.GetService<TodoProvider>();
        if (provider is null)
        {
            return;
        }

        try
        {
            var todos = await provider.GetAllTodosAsync(_session);
            Todos.Clear();
            foreach (var todo in todos)
            {
                Todos.Add(new TodoDisplayItem { Id = todo.Id, Title = todo.Title, IsComplete = todo.IsComplete });
            }

            OnPropertyChanged(nameof(HasTodos));

            // 执行模式下右侧任务面板默认收起，仅当出现待办事项（或开发者开启了运行状态）时自动展开
            if (_mode == "execute")
            {
                IsRightPanelVisible = HasTodos || ShowRuntimeStatus;
            }
        }
        catch
        {
            // 读取 todo 失败不影响主流程
        }
    }

    private async Task RefreshModeAsync()
    {
        var provider = _agent?.GetService<AgentModeProvider>();
        if (provider is null || _session is null)
        {
            return;
        }

        try
        {
            var previous = _mode;
            _mode = await provider.GetModeAsync(_session);
            OnPropertyChanged(nameof(IsPlanMode));
            OnPropertyChanged(nameof(IsExecuteMode));
            OnPropertyChanged(nameof(ModeText));

            // 执行模式：右侧任务面板随待办自动显隐；切回计划模式时恢复展开
            if (_mode == "execute")
            {
                IsRightPanelVisible = HasTodos || ShowRuntimeStatus;
            }
            else if (previous != "plan")
            {
                IsRightPanelVisible = true;
            }
        }
        catch
        {
            // 忽略
        }
    }

    private void ToggleRightPanel()
    {
        // 执行模式下由待办事项（或开发者开启的运行状态）决定显隐，不允许手动展开空面板
        if (_mode == "execute" && !ShowRuntimeStatus)
        {
            IsRightPanelVisible = HasTodos;
            return;
        }

        IsRightPanelVisible = !IsRightPanelVisible;
    }

    private async Task SetModeAsync(string mode)
    {
        var provider = _agent?.GetService<AgentModeProvider>();
        if (provider is null || _session is null)
        {
            return;
        }

        try
        {
            await provider.SetModeAsync(_session, mode);
        }
        catch (Exception ex)
        {
            StatusText = $"切换模式失败：{ex.Message}";
        }

        await RefreshModeAsync();
    }

    private void RaiseScroll() => ScrollRequested?.Invoke();

    /// <summary>工具参数展示：不转义中文，避免界面出现大量 \uXXXX。</summary>
    private static readonly System.Text.Json.JsonSerializerOptions ArgumentDisplayOptions = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static string FormatArguments(FunctionCallContent call)
    {
        if (call.Arguments is not { Count: > 0 } arguments)
        {
            return string.Empty;
        }

        var text = System.Text.Json.JsonSerializer.Serialize(arguments, ArgumentDisplayOptions);
        return text.Length <= 400 ? text : text[..400] + "…";
    }

    /// <summary>单轮模型输出期间的界面状态：助手消息、思考过程与待审批的工具调用。</summary>
    private sealed class RoundState
    {
        public AssistantMessageItem Assistant { get; } = new();

        public ReasoningItem? Reasoning { get; set; }

        public List<ToolApprovalRequestContent> Approvals { get; } = [];

        public HashSet<string> SeenRequests { get; } = new(StringComparer.Ordinal);
    }

    private sealed class UsageAccumulator
    {
        private long _input;
        private long _output;

        public long InputTokens => _input;

        public long OutputTokens => _output;

        public void Add(UsageDetails details)
        {
            _input += details.InputTokenCount ?? 0;
            _output += details.OutputTokenCount ?? 0;
        }
    }
}

internal sealed record PermissionModeOption(string Id, string Name, string Description);
