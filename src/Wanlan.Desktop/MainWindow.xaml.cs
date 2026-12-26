using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Wanlan.Desktop.Services;
using Wanlan.Desktop.ViewModels;

namespace Wanlan.Desktop;

internal partial class MainWindow : Window
{
    private readonly DesktopSettings _settings;
    private readonly MainViewModel _viewModel;
    private int _scrollQueued;
    private Point _sessionDragOrigin;
    private SessionListItem? _sessionDragItem;

    public MainWindow(DesktopSettings settings)
    {
        InitializeComponent();

        _settings = settings;
        _viewModel = new MainViewModel(settings)
        {
            ConfirmRequested = message =>
            {
                var dialog = new ConfirmWindow(message) { Owner = this };
                return dialog.ShowDialog() == true;
            },
        };
        DataContext = _viewModel;
        _viewModel.ScrollRequested += QueueScroll;

        Loaded += OnLoadedAsync;
        Closing += async (_, _) =>
        {
            _viewModel.CancelCurrentTurn();
            await _viewModel.DisposeAsync();
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(WndProc);
    }

    /// <summary>
    /// WindowChrome 无边框窗口最大化时默认铺满整个显示器，会盖到任务栏下方；
    /// 这里把最大化尺寸限制到当前显示器的工作区（扣除任务栏）。
    /// </summary>
    private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WmGetMinMaxInfo = 0x0024;
        const uint MonitorDefaultToNearest = 0x00000002;
        if (msg != WmGetMinMaxInfo)
        {
            return IntPtr.Zero;
        }

        var monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        if (monitor == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        var monitorInfo = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref monitorInfo))
        {
            return IntPtr.Zero;
        }

        var minMax = Marshal.PtrToStructure<MinMaxInfo>(lParam);
        var work = monitorInfo.WorkArea;
        var bounds = monitorInfo.Monitor;
        minMax.MaxPosition.X = Math.Abs(work.Left - bounds.Left);
        minMax.MaxPosition.Y = Math.Abs(work.Top - bounds.Top);
        minMax.MaxSize.X = work.Right - work.Left;
        minMax.MaxSize.Y = work.Bottom - work.Top;
        Marshal.StructureToPtr(minMax, lParam, true);
        return IntPtr.Zero;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [StructLayout(LayoutKind.Sequential)]
    private struct Point32
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect32
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public Point32 Reserved;
        public Point32 MaxSize;
        public Point32 MaxPosition;
        public Point32 MinTrackSize;
        public Point32 MaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect32 Monitor;
        public Rect32 WorkArea;
        public uint Flags;
    }

    private async void OnLoadedAsync(object sender, RoutedEventArgs e)
    {
        await _viewModel.InitializeAsync();
        if (!_viewModel.IsConfigured)
        {
            await OpenSettingsAsync();
        }

        Composer.Focus();
    }

    private void QueueScroll()
    {
        if (Interlocked.Exchange(ref _scrollQueued, 1) == 1)
        {
            return;
        }

        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _scrollQueued = 0;
            TranscriptScroll.ScrollToEnd();
        });
    }

    /// <summary>
    /// 需要用 PreviewKeyDown：Enter 由 TextBox 内部处理（换行），KeyDown 阶段已收不到。
    /// </summary>
    private void OnComposerKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Return))
        {
            return;
        }

        // Shift+Enter 换行（交给 TextBox 处理），Enter 发送
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            return;
        }

        e.Handled = true;
        if (_viewModel.SendCommand.CanExecute(null))
        {
            _viewModel.SendCommand.Execute(null);
        }
    }

    private void OnToggleToolClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: ToolCallItem item })
        {
            item.IsExpanded = !item.IsExpanded;
        }
    }

    private void OnToggleTaskClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: TaskGroupItem item })
        {
            item.IsExpanded = !item.IsExpanded;
        }
    }

    private void OnToggleReasoningClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: ReasoningItem item })
        {
            item.IsExpanded = !item.IsExpanded;
        }
    }

    private bool _sidebarExpanded = true;

    /// <summary>收起 / 展开左侧会话栏。</summary>
    private void OnToggleSidebarClick(object sender, RoutedEventArgs e)
    {
        _sidebarExpanded = !_sidebarExpanded;
        SidebarColumn.Width = _sidebarExpanded ? new GridLength(248) : new GridLength(0);
        SidebarBorder.Visibility = _sidebarExpanded ? Visibility.Visible : Visibility.Collapsed;
        SidebarToggleIcon.Text = _sidebarExpanded ? "\uE76B" : "\uE76C";
        SidebarToggleButton.ToolTip = _sidebarExpanded ? "收起侧边栏" : "展开侧边栏";
    }

    private async void OnSettingsClick(object sender, RoutedEventArgs e) => await OpenSettingsAsync();

    /// <summary>发送按钮左侧的模型切换菜单。</summary>
    private void OnModelButtonClick(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu
        {
            PlacementTarget = ModelButton,
            Placement = PlacementMode.Top,
            VerticalOffset = -4,
        };

        foreach (var model in _viewModel.Models)
        {
            var item = new MenuItem
            {
                Header = model,
                IsCheckable = true,
                IsChecked = string.Equals(model, _viewModel.ModelText, StringComparison.Ordinal),
            };
            item.Click += (_, _) => _ = _viewModel.SwitchModelAsync(model);
            menu.Items.Add(item);
        }

        menu.Items.Add(new Separator());
        var manage = new MenuItem { Header = "管理模型…" };
        manage.Click += (_, _) => _ = OpenSettingsAsync();
        menu.Items.Add(manage);

        menu.IsOpen = true;
    }

    /// <summary>输入框左下方的权限模式下拉菜单（无边框）。</summary>
    private void OnPermissionButtonClick(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu
        {
            PlacementTarget = PermissionButton,
            Placement = PlacementMode.Top,
            VerticalOffset = -4,
        };

        var accent = (Brush)FindResource("AccentColorBrush");
        var primary = (Brush)FindResource("TextPrimaryBrush");
        var muted = (Brush)FindResource("TextMutedBrush");
        var iconFont = (FontFamily)FindResource("IconFont");

        foreach (var option in _viewModel.PermissionModes)
        {
            var selected = string.Equals(option.Id, _viewModel.PermissionModeId, StringComparison.Ordinal);

            var texts = new StackPanel();
            texts.Children.Add(new TextBlock
            {
                Text = option.Name,
                FontSize = 12.5,
                FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = selected ? accent : primary,
            });
            texts.Children.Add(new TextBlock
            {
                Text = option.Description,
                FontSize = 11,
                Foreground = muted,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 280,
                LineHeight = 16,
                Margin = new Thickness(0, 2, 0, 0),
            });

            var header = new StackPanel { Orientation = Orientation.Horizontal };
            header.Children.Add(new TextBlock
            {
                Text = "\uE73E",
                FontFamily = iconFont,
                FontSize = 10,
                Width = 16,
                Margin = new Thickness(0, 3, 4, 0),
                VerticalAlignment = VerticalAlignment.Top,
                Foreground = accent,
                Visibility = selected ? Visibility.Visible : Visibility.Hidden,
            });
            header.Children.Add(texts);

            var item = new MenuItem { Header = header, Padding = new Thickness(6, 7, 8, 7) };
            item.Click += (_, _) => _viewModel.SetPermissionMode(option.Id);
            menu.Items.Add(item);
        }

        menu.IsOpen = true;
    }

    private async Task OpenSettingsAsync()
    {
        var dialog = new SettingsWindow(_settings) { Owner = this };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        dialog.ApplyTo(_settings);
        _settings.Save();
        await _viewModel.ReinitializeAsync();
        Composer.Focus();
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnMaximizeClick(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    // ===== 会话侧栏：重命名 / 置顶 / 归档 / 移除 / 拖拽排序 =====

    private async void OnRenameSessionClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: SessionListItem item })
        {
            return;
        }

        _viewModel.CloseSessionMenu();

        var dialog = new RenameWindow(item.Title) { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            await _viewModel.RenameSessionAsync(item, dialog.SessionTitle);
        }
    }

    private void OnPinSessionClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: SessionListItem item })
        {
            _viewModel.CloseSessionMenu();
            _viewModel.PinSessionCommand.Execute(item);
        }
    }

    private void OnArchiveSessionClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: SessionListItem item })
        {
            _viewModel.CloseSessionMenu();
            _viewModel.ArchiveSessionCommand.Execute(item);
        }
    }

    private void OnRemoveSessionClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: SessionListItem item })
        {
            _viewModel.CloseSessionMenu();
            _viewModel.RemoveSessionCommand.Execute(item);
        }
    }

    /// <summary>会话条目上的「更多」：在条目下方弹出操作菜单，右边缘对齐条目。</summary>
    private void OnSessionMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: SessionListItem item } button)
        {
            return;
        }

        _viewModel.OpenSessionMenu(item);
        // 立即定位，避免浮层先在默认位置绘制一帧
        SessionMenuLayer.UpdateLayout();
        PositionSessionMenu(item, button);
    }

    private void PositionSessionMenu(SessionListItem item, FrameworkElement anchor)
    {
        if (!_viewModel.IsSessionMenuOpen || _viewModel.MenuSession != item)
        {
            return;
        }

        var root = (FrameworkElement)Content;
        SessionMenuPanel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var width = SessionMenuPanel.Width;
        var height = SessionMenuPanel.DesiredSize.Height;

        var right = anchor.TransformToAncestor(root).Transform(new Point(anchor.ActualWidth, 0)).X;
        if (ItemsControl.ContainerFromElement(SessionList, anchor) is ListBoxItem container)
        {
            right = container.TransformToAncestor(root).Transform(new Point(container.ActualWidth, 0)).X;
        }

        var bottom = anchor.TransformToAncestor(root).Transform(new Point(0, anchor.ActualHeight)).Y;
        var left = Math.Max(8, Math.Min(right - width, root.ActualWidth - width - 12));
        var top = bottom + 4;
        if (top + height > root.ActualHeight - 8)
        {
            top = Math.Max(8, anchor.TransformToAncestor(root).Transform(new Point(0, 0)).Y - height - 4);
        }

        Canvas.SetLeft(SessionMenuPanel, left);
        Canvas.SetTop(SessionMenuPanel, top);
    }

    private void OnWindowPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!_viewModel.IsSessionMenuOpen || SessionMenuPanel.IsMouseOver)
        {
            return;
        }

        // 不拦截事件：点其它会话的「更多」时先收起当前菜单，本次点击继续生效
        _viewModel.CloseSessionMenu();
    }

    private void OnSessionMenuRenameClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.MenuSession is not { } item)
        {
            return;
        }

        _viewModel.CloseSessionMenu();
        _ = RenameSessionAsync(item);
    }

    private async Task RenameSessionAsync(SessionListItem item)
    {
        var dialog = new RenameWindow(item.Title) { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            await _viewModel.RenameSessionAsync(item, dialog.SessionTitle);
        }
    }

    private void OnSessionMouseDown(object sender, MouseButtonEventArgs e)
    {
        _sessionDragOrigin = e.GetPosition(null);
        _sessionDragItem = (e.OriginalSource as FrameworkElement)?.DataContext as SessionListItem;
    }

    private void OnSessionMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _sessionDragItem is null)
        {
            return;
        }

        var delta = e.GetPosition(null) - _sessionDragOrigin;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        var item = _sessionDragItem;
        _sessionDragItem = null;
        DragDrop.DoDragDrop(SessionList, item.Id, DragDropEffects.Move);
        ClearDropIndicator();
    }

    private void OnSessionDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.StringFormat) is not string draggedId)
        {
            ClearDropIndicator();
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        e.Effects = DragDropEffects.Move;
        e.Handled = true;

        if (FindSessionContainer(e.OriginalSource as DependencyObject) is not { DataContext: SessionListItem target } container
            || target.Id == draggedId)
        {
            ClearDropIndicator();
            return;
        }

        // 落在条目上半部分插到它前面，下半部分插到它后面
        var after = e.GetPosition(container).Y > container.ActualHeight / 2;
        if (target.IsDropBefore == !after && target.IsDropAfter == after)
        {
            return;
        }

        ClearDropIndicator();
        target.IsDropBefore = !after;
        target.IsDropAfter = after;
    }

    private void OnSessionDragLeave(object sender, DragEventArgs e) => ClearDropIndicator();

    private void ClearDropIndicator()
    {
        foreach (var item in _viewModel.Sessions)
        {
            item.IsDropBefore = false;
            item.IsDropAfter = false;
        }
    }

    private static ListBoxItem? FindSessionContainer(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is ListBoxItem container)
            {
                return container;
            }

            source = VisualTreeHelper.GetParent(source);
        }

        return null;
    }

    private void OnSessionDrop(object sender, DragEventArgs e)
    {
        ClearDropIndicator();

        if (e.Data.GetData(DataFormats.StringFormat) is not string draggedId)
        {
            return;
        }

        var target = FindSessionItem(e.OriginalSource as DependencyObject);
        if (target is null || target.Id == draggedId)
        {
            return;
        }

        _ = _viewModel.MoveSessionAsync(draggedId, target.Id);
    }

    private static SessionListItem? FindSessionItem(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is ListBoxItem { DataContext: SessionListItem item })
            {
                return item;
            }

            source = VisualTreeHelper.GetParent(source);
        }

        return null;
    }

    private async void OnMarketplaceClick(object sender, RoutedEventArgs e)
    {
        var window = new MarketplaceWindow(_settings.WorkingDirectory) { Owner = this };
        window.ShowDialog();

        if (window.Changed)
        {
            await _viewModel.ReinitializeAsync();
        }
    }
}
