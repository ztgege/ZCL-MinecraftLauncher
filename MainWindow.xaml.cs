using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using ZCL.Pages;
using ZCL.Services;
using ZCL.UI;

namespace ZCL;

public sealed class Modal
{
    public required Grid Host { get; init; }
    public required StackPanel Body { get; init; }
    public required StackPanel Footer { get; init; }
    public required Border Card { get; init; }
}

public partial class MainWindow : Window
{
    private PageBase? _page;
    private TextBlock? _accName;
    private TextBlock? _accType;
    private Border? _accAvatar;
    private bool _logOpen;
    private readonly Queue<(string Level, string Line)> _pendingLog = new();
    private DispatcherTimer? _logTimer;
    private string _lastTitleStatus = "";

    /* 2.1 新增字段 */
    public bool ForceCloseRequested { get; set; }

    private static readonly (string Key, string Label, string Icon)[] Nav =
    {
        ("home", "启动", "play"),
        ("versions", "版本管理", "layers"),
        ("download", "下载", "download"),
        ("settings", "设置", "settings"),
        ("more", "更多", "more"),
    };

    public MainWindow()
    {
        InitializeComponent();

        // 窗口尺寸不能超过屏幕可用区域，否则右侧内容会被屏幕裁掉
        var area = SystemParameters.WorkArea;
        var maxWidth = Math.Max(640, area.Width - 20);
        var maxHeight = Math.Max(460, area.Height - 20);
        MinWidth = Math.Min(940, maxWidth);
        MinHeight = Math.Min(560, maxHeight);

        var bounds = App.Settings.windowBounds;
        var wantedWidth = bounds.width > 0 ? bounds.width : 1000;
        var wantedHeight = bounds.height > 0 ? bounds.height : 620;
        Width = Math.Min(Math.Max(MinWidth, wantedWidth), maxWidth);
        Height = Math.Min(Math.Max(MinHeight, wantedHeight), maxHeight);
        if (bounds.x.HasValue && bounds.y.HasValue)
        {
            var left = bounds.x.Value;
            var top = bounds.y.Value;
            var maxLeft = area.Right - Width;
            var maxTop = area.Bottom - Height;
            var offscreen = left < area.Left - Width + 160 || left > maxLeft + 160 ||
                            top < area.Top - 40 || top > maxTop + 40;
            if (offscreen)
            {
                WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }
            else
            {
                Left = Math.Min(Math.Max(left, area.Left), Math.Max(area.Left, maxLeft));
                Top = Math.Min(Math.Max(top, area.Top), Math.Max(area.Top, maxTop));
            }
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
        if (bounds.maximized) WindowState = WindowState.Maximized;

        StateChanged += (_, _) => OnWindowStateChanged();
        PreviewKeyDown += (_, e) =>
        {
            /* 2.1 快捷键 */
            if (e.Key == Key.Escape)
            {
                if (ModalLayer.Visibility == Visibility.Visible) CloseModal();
                else if (_logOpen) CloseLog();
                return;
            }
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            {
                switch (e.Key)
                {
                    case Key.Enter:
                        if (!string.IsNullOrEmpty(App.Settings.selectedVersion))
                            _ = App.LaunchAsync(App.Settings.selectedVersion);
                        e.Handled = true; return;
                    case Key.D:
                        Navigate("download"); e.Handled = true; return;
                    case Key.H:
                        Navigate("home"); e.Handled = true; return;
                    case Key.V:
                        Navigate("versions"); e.Handled = true; return;
                    case Key.OemComma:
                    case Key.S:
                        Navigate("settings"); e.Handled = true; return;
                    case Key.M:
                        Navigate("more"); e.Handled = true; return;
                }
            }
        };
        App.Changed += OnAppChanged;
        PageScroll.ScrollChanged += (_, _) =>
        {
            UpdatePageWidth();
            _page?.OnScrolled(PageScroll.VerticalOffset, PageScroll.ExtentHeight, PageScroll.ViewportHeight);
        };
        SizeChanged += (_, _) =>
        {
            UpdatePageWidth();
            var narrow = Narrow;
            if (narrow == _lastNarrow) return;
            _lastNarrow = narrow;
            if (_page != null) RenderPage(true);
        };
        BuildSidebarFoot();
        ApplyChrome();
    }

    /* ---------------- 自适应宽度 ---------------- */
    private bool _lastNarrow;

    /// <summary>页面可用宽度（不含侧栏与内边距）</summary>
    public double ContentWidth
    {
        get
        {
            var width = PageScroll.ViewportWidth;
            if (width <= 0) width = PageScroll.ActualWidth;
            if (width <= 0) width = ActualWidth - 212;
            return Math.Max(0, width - 16);
        }
    }

    /// <summary>窗口较窄时改用单列布局</summary>
    public bool Narrow => ContentWidth < 820;

    private void UpdatePageWidth()
    {
        if (PageHost.Children.Count == 0) return;
        var width = Math.Min(1180, ContentWidth);
        if (width < 80) return;
        foreach (FrameworkElement child in PageHost.Children) child.Width = width;
    }

    /* ---------------- 窗口外观（DWM 圆角 + 阴影） ---------------- */
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyWindowFrame();
    }

    private void ApplyWindowFrame()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        // Windows 11：让 DWM 绘制圆角（DWMWCP_ROUND）
        var round = 2;
        DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int));

        // 深色主题下边框/阴影使用深色
        var dark = ThemeManager.IsDark ? 1 : 0;
        DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));

        // 让 DWM 渲染非客户区，从而为无边框窗口绘制外阴影
        var policy = 1; // DWMNCRP_ENABLED
        DwmSetWindowAttribute(hwnd, 2, ref policy, sizeof(int));
    }

    /* ---------------- 主题与外壳 ---------------- */
    private void ApplyChrome()
    {
        ModalBackdrop.Background = ThemeManager.IsDark
            ? new SolidColorBrush(Color.FromArgb(0x6B, 0, 0, 0))
            : new SolidColorBrush(Color.FromArgb(0x2E, 0x5C, 0x34, 0x48));
        // 阴影颜色跟随主题
        Sidebar.Effect = Ui.Shadow(30, 12, ThemeManager.IsDark ? 0.5 : 0.32);
        LogDrawer.Effect = Ui.Shadow(48, 18, ThemeManager.IsDark ? 0.55 : 0.34);
        ModalCard.Effect = Ui.Shadow(50, 20, ThemeManager.IsDark ? 0.6 : 0.42);
        ApplyWindowFrame();
    }

    private void OnWindowStateChanged()
    {
        var maximized = WindowState == WindowState.Maximized;
        MaxIcon.Visibility = maximized ? Visibility.Collapsed : Visibility.Visible;
        RestoreIcon.Visibility = maximized ? Visibility.Visible : Visibility.Collapsed;
        Root.Margin = maximized ? new Thickness(8) : new Thickness(0);
        ApplyWindowFrame();
    }

    public void ApplyTheme()
    {
        ThemeManager.Apply(App.Settings.theme);
        ApplyChrome();
    }

    private void BuildNav()
    {
        NavHost.Children.Clear();
        foreach (var (key, label, icon) in Nav)
        {
            var active = App.Page == key || (App.Page == "version-settings" && key == "versions");
            var bd = new Border
            {
                Height = 40,
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(13, 0, 13, 0),
                Margin = new Thickness(0, 0, 0, 5),
                BorderThickness = new Thickness(1),
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent,
                Cursor = Cursors.Hand,
            };
            bd.Child = Ui.HStack(10,
                Ui.Icon(icon, 16, active ? "AccentStrong" : "Text3"),
                Ui.Text(label, 13, active ? "AccentDark" : "Text2", active ? FontWeights.SemiBold : null));
            if (active)
            {
                bd.SetResourceReference(Border.BackgroundProperty, "Surface3");
                bd.SetResourceReference(Border.BorderBrushProperty, "Line");
                bd.Effect = Ui.Shadow(16, 6, 0.18);
            }
            else
            {
                bd.MouseEnter += (_, _) => bd.SetResourceReference(Border.BackgroundProperty, "HoverFill");
                bd.MouseLeave += (_, _) => bd.Background = Brushes.Transparent;
            }
            bd.MouseLeftButtonUp += (_, _) => Navigate(key);
            NavHost.Children.Add(bd);
        }
    }

    private void BuildSidebarFoot()
    {
        SidebarFoot.Children.Clear();
        var chip = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 9, 10, 9),
            Cursor = Cursors.Hand,
            Background = Brushes.Transparent,
        };
        _accAvatar = Ui.Avatar(App.Settings.account.name, App.Settings.account.type == "microsoft", 28);
        _accName = Ui.Text(App.Settings.account.name, 12, "Text");
        _accName.TextTrimming = TextTrimming.CharacterEllipsis;
        _accType = Ui.Text(App.Settings.account.type == "microsoft" ? "微软账户" : "离线登录", 10.5, "Text3");
        var caret = Ui.Text("›", 14, "Text4");
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(_accAvatar);
        var meta = Ui.VStack(0, _accName, _accType);
        meta.Margin = new Thickness(9, 0, 0, 0);
        meta.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(meta, 1);
        grid.Children.Add(meta);
        Grid.SetColumn(caret, 2);
        caret.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(caret);
        chip.Child = grid;
        chip.MouseEnter += (_, _) => chip.SetResourceReference(Border.BackgroundProperty, "Surface3");
        chip.MouseLeave += (_, _) => chip.Background = Brushes.Transparent;
        chip.MouseLeftButtonUp += (_, _) => Dialogs.OfflineLogin(this);
        SidebarFoot.Children.Add(chip);

        var note = Ui.Text("ZCL · WPF", 10, "Text4");
        note.HorizontalAlignment = HorizontalAlignment.Center;
        note.Margin = new Thickness(0, 8, 0, 2);
        SidebarFoot.Children.Add(note);
    }

    public void UpdateAccountChip()
    {
        var acc = App.Settings.account;
        if (_accName != null) _accName.Text = string.IsNullOrEmpty(acc.name) ? "未登录" : acc.name;
        if (_accType != null) _accType.Text = acc.type == "microsoft" ? "微软账户" : "离线登录";
        if (_accAvatar != null)
        {
            _accAvatar.Background = (Brush)Application.Current.Resources[
                acc.type == "microsoft" ? "AvatarMsGradient" : "AvatarGradient"];
        }
    }

    /* ---------------- 启动 ---------------- */
    public async Task BootAsync()
    {
        var ui = App.Settings.uiState;
        App.VersionSearch = ui.versionSearch ?? "";
        App.DownloadSearch = ui.downloadSearch ?? "";
        App.DownloadFilter = string.IsNullOrEmpty(ui.downloadFilter) ? "release" : ui.downloadFilter;
        App.DownloadTab = ui.downloadTab is "mod" or "tasks" ? ui.downloadTab : "game";

        var startPage = ui.page is "versions" or "download" or "settings" or "more" ? ui.page : "home";
        Navigate(startPage);

        await Task.WhenAll(App.LoadJavasAsync(), App.RefreshVersionsAsync());
        UpdateAccountChip();
        if (App.Page == "download") await App.LoadManifestAsync();
        MaybePromptJava25();

        // 2.1：托盘
        if (App.Settings.minimizeToTray) App.InitTray();

        _ = Task.Run(async () =>
        {
            await App.ResumeDownloadsAsync();
        });
    }

    private void MaybePromptJava25()
    {
        if (App.JavaPromptShown) return;
        if (App.Javas.Any(item => item.Major >= 25)) return;
        App.JavaPromptShown = true;
        var body = Ui.VStack(8,
            Ui.Text("当前最新的 Minecraft 版本需要 Java 25，本机没有检测到可用的 Java 25。", 12.5, "Text2", null, true),
            Ui.Text("可以自动下载 Mojang 官方 Java 25 运行时（约 50 MB），下载完成后会直接用于启动游戏。", 12, "Text3", null, true));
        var modal = ShowModal("未检测到 Java 25", "warn", body, 430,
            ("稍后", false, CloseModal),
            ("自动下载", true, () => _ = InstallJavaRuntimeAsync()));
        _ = modal;
    }

    private async Task InstallJavaRuntimeAsync()
    {
        CloseModal();
        Toast("正在下载 Java 25 运行时…");
        try
        {
            var json = new System.Text.Json.Nodes.JsonObject
            {
                ["javaVersion"] = new System.Text.Json.Nodes.JsonObject
                {
                    ["component"] = "java-runtime-epsilon",
                    ["majorVersion"] = 25,
                },
            };
            var path = await App.JavaSvc.EnsureRuntimeAsync(App.Store.GameDir, json, null);
            await App.LoadJavasAsync();
            Toast($"Java 25 已就绪：{path}");
        }
        catch (Exception err)
        {
            Toast($"Java 运行时下载失败：{err.Message}", "error");
        }
        RefreshPage();
    }

    /* ---------------- 页面 ---------------- */
    public void Navigate(string page)
    {
        if (page == "version-settings" && App.VersionSettings == null) page = "versions";
        App.Page = page;
        BuildNav();
        _page = page switch
        {
            "versions" => new VersionsPage(this),
            "download" => new DownloadPage(this),
            "settings" => new SettingsPage(this),
            "more" => new MorePage(this),
            "version-settings" => new VersionSettingsPage(this),
            _ => new HomePage(this),
        };
        RenderPage();
        if (page == "download" && _page is DownloadPage download) download.EnsureManifest();
    }

    public void RenderPage(bool keepScroll = false)
    {
        if (_page == null) return;
        var offset = PageScroll.VerticalOffset;
        PageHost.Children.Clear();
        var element = _page.Build();
        var width = Math.Min(1180, ContentWidth);
        if (width > 80) element.Width = width;
        PageHost.Children.Add(element);
        _lastNarrow = Narrow;
        UpdateTitleStatus();
        if (keepScroll)
        {
            Dispatcher.BeginInvoke(new Action(() => PageScroll.ScrollToVerticalOffset(offset)), DispatcherPriority.Loaded);
        }
        else
        {
            PageScroll.ScrollToTop();
        }
    }

    public void RefreshPage() => RenderPage(true);

    private void OnAppChanged(string topic)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => OnAppChanged(topic));
            return;
        }
        switch (topic)
        {
            case "theme":
                ApplyTheme();
                BuildNav();
                BuildSidebarFoot();
                UpdateAccountChip();
                RenderPage(true);
                break;
            case "account":
                UpdateAccountChip();
                break;
            case "java":
                if (App.Page is "home" or "settings") RefreshPage();
                break;
            case "versions":
                if (App.Page is "home" or "versions" or "download") RefreshPage();
                break;
            case "running":
            case "download":
            case "mods":
                UpdateTitleStatus();
                if (App.Page is "home" or "download" or "versions") RefreshPage();
                break;
            default:
                UpdateTitleStatus();
                break;
        }
    }

    public void UpdateTitleStatus()
    {
        string text;
        if (App.Running)
        {
            text = $"游戏运行中 · {App.RunningVersion}";
        }
        else
        {
            var games = App.Downloads.Values.ToList();
            var mods = App.ModInstalls.Count;
            var total = games.Count + mods;
            if (total == 0)
            {
                text = "";
            }
            else if (total == 1)
            {
                text = games.Count > 0
                    ? $"正在安装 {games[0].Id}"
                    : $"正在下载模组 {App.ModInstalls.Values.First().Title}";
            }
            else
            {
                text = $"正在下载 {total} 个任务";
            }
        }
        if (text == _lastTitleStatus) return;
        _lastTitleStatus = text;
        TitleStatus.Text = text;
    }

    /* ---------------- 侧栏导航点击 ---------------- */
    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            return;
        }
        if (WindowState == WindowState.Maximized) return;
        try { DragMove(); } catch { }
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e) => ToggleMaximize();

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void ToggleMaximize()
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        // 2.1：最小化到托盘（用户点 X 时，不强制关闭游戏）
        if (!ForceCloseRequested && App.Settings.minimizeToTray && App.Tray != null)
        {
            Hide();
            e.Cancel = true;
            return;
        }
        try
        {
            var bounds = App.Settings.windowBounds;
            var maximized = WindowState == WindowState.Maximized;
            var rect = maximized ? RestoreBounds : new Rect(Left, Top, Width, Height);
            bounds.width = maximized ? Math.Max(bounds.width, 1000) : Width;
            bounds.height = maximized ? Math.Max(bounds.height, 620) : Height;
            bounds.x = maximized ? bounds.x : rect.Left;
            bounds.y = maximized ? bounds.y : rect.Top;
            bounds.maximized = maximized;
            App.Store.Data.windowBounds = bounds;
            App.SaveUiState();
        }
        catch
        {
            // 忽略保存失败
        }
        base.OnClosing(e);
    }

    /* ---------------- Toast ---------------- */
    public void Toast(string message, string type = "")
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => Toast(message, type));
            return;
        }
        var text = new TextBlock
        {
            Text = message,
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            MaxWidth = 640,
        };
        var brush = type switch
        {
            "error" => "Red",
            "warn" => "AccentDark",
            _ => "Text",
        };
        text.SetResourceReference(TextBlock.ForegroundProperty, brush);
        var border = new Border
        {
            Background = Ui.B("Surface3"),
            BorderBrush = Ui.B("Line"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(18, 10, 18, 10),
            Child = text,
            Margin = new Thickness(0, 10, 0, 0),
            Effect = new DropShadowEffect { BlurRadius = 30, ShadowDepth = 10, Opacity = 0.24, Color = Ui.ShadowColor, Direction = 270 },
            Opacity = 0,
        };
        border.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(180)));
        ToastHost.Children.Add(border);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2600) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(200));
            fade.Completed += (_, _) => ToastHost.Children.Remove(border);
            border.BeginAnimation(OpacityProperty, fade);
        };
        timer.Start();
    }

    /* ---------------- 弹窗 ---------------- */
    public Modal ShowModal(string title, string icon, UIElement body, double width = 430,
        params (string Label, bool Primary, Action Action)[] buttons)
    {
        // 先确保旧的 ModalLayer 状态彻底清掉（防止 splash 残留背景覆盖新弹窗）
        CloseModal();
        ModalLayer.Background = ThemeManager.IsDark
            ? new SolidColorBrush(Color.FromArgb(0x6B, 0, 0, 0))
            : new SolidColorBrush(Color.FromArgb(0x2E, 0x5C, 0x34, 0x48));
        ModalLayer.Opacity = 1.0;
        ModalLayer.BeginAnimation(UIElement.OpacityProperty, null);

        ModalContent.Children.Clear();
        ModalCard.Width = width;
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var head = Ui.HStack(8, Ui.Icon(icon, 15, "AccentStrong"), Ui.Text(title, 14, "Text", FontWeights.SemiBold));
        head.Margin = new Thickness(18, 16, 18, 12);
        Grid.SetRow(head, 0);
        root.Children.Add(head);

        var bodyHost = new StackPanel();
        var scroll = new ScrollViewer
        {
            Content = bodyHost,
            MaxHeight = 480,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(18, 0, 18, 16),
        };
        bodyHost.Children.Add(body);
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);

        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(16, 0, 16, 14),
        };
        foreach (var (label, primary, action) in buttons)
        {
            var btn = Ui.Btn(label, null, primary ? BtnKind.Primary : BtnKind.Normal, action);
            btn.Margin = new Thickness(10, 0, 0, 0);
            footer.Children.Add(btn);
        }
        Grid.SetRow(footer, 2);
        root.Children.Add(footer);

        ModalContent.Children.Add(root);
        ModalLayer.Visibility = Visibility.Visible;
        return new Modal { Host = root, Body = bodyHost, Footer = footer, Card = ModalCard };
    }

    public void CloseModal()
    {
        ModalLayer.Visibility = Visibility.Collapsed;
        ModalLayer.Background = Brushes.Transparent;
        ModalLayer.Opacity = 1.0;
        ModalLayer.BeginAnimation(UIElement.OpacityProperty, null);
        ModalContent.Children.Clear();
    }

    public void Confirm(string title, string message, string okText, bool danger, Func<Task> onOk)
    {
        var body = Ui.Text("", 12.5, "Text2", null, true);
        body.Inlines.Add(new System.Windows.Documents.Run(message));
        ShowModal(title, danger ? "warn" : "check", body, 430,
            ("取消", false, CloseModal),
            (okText, true, () => _ = RunConfirm(onOk)));
    }

    private async Task RunConfirm(Func<Task> onOk)
    {
        CloseModal();
        try
        {
            await onOk();
        }
        catch (Exception err)
        {
            Toast(err.Message, "error");
        }
    }

    /* ---------------- 日志抽屉 ---------------- */
    public void OpenLog()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(OpenLog);
            return;
        }
        _logOpen = true;
        LogDrawer.IsHitTestVisible = true;
        LogSub.Text = App.Running ? $"版本 {App.RunningVersion}" : "未启动游戏";
        RebuildLogBody();
        LogDrawer.Visibility = Visibility.Visible;
        LogDrawer.Opacity = 1;
        LogTransform.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(0, TimeSpan.FromMilliseconds(240)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    public void CloseLog()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(CloseLog);
            return;
        }
        _logOpen = false;
        // 收起时立刻停止响应点击，避免动画被打断后透明面板继续挡住页面
        LogDrawer.IsHitTestVisible = false;
        var fade = new DoubleAnimation(300, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
        fade.Completed += (_, _) =>
        {
            if (_logOpen) return;
            LogDrawer.Visibility = Visibility.Collapsed;
        };
        LogTransform.BeginAnimation(TranslateTransform.YProperty, fade);
        LogDrawer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(200)));
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(320) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (_logOpen) return;
            LogDrawer.BeginAnimation(OpacityProperty, null);
            LogDrawer.Opacity = 0;
            LogDrawer.Visibility = Visibility.Collapsed;
        };
        timer.Start();
    }

    private void RebuildLogBody()
    {
        LogHost.Children.Clear();
        _pendingLog.Clear();
        List<(string Level, string Line)> snapshot;
        lock (App.LogLock) snapshot = App.LogLines.ToList();
        // 只显示最近 900 行，避免日志过多时构造成千上万个控件
        var skip = Math.Max(0, snapshot.Count - 900);
        for (var i = skip; i < snapshot.Count; i++) AddLogLine(snapshot[i].Level, snapshot[i].Line);
        LogScroll.ScrollToEnd();
    }

    public void AppendLog(string level, string line)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => AppendLog(level, line));
            return;
        }
        if (!_logOpen) return;
        _pendingLog.Enqueue((level, line));
        while (_pendingLog.Count > 6000) _pendingLog.Dequeue();
        EnsureLogTimer();
    }

    private void EnsureLogTimer()
    {
        if (_logTimer != null) return;
        _logTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
        _logTimer.Tick += (_, _) => FlushLog();
        _logTimer.Start();
    }

    private void FlushLog()
    {
        if (!_logOpen)
        {
            _pendingLog.Clear();
            _logTimer?.Stop();
            _logTimer = null;
            return;
        }
        var added = 0;
        while (added < 240 && _pendingLog.Count > 0)
        {
            var (level, line) = _pendingLog.Dequeue();
            AddLogLine(level, line);
            added += 1;
        }
        if (added > 0)
        {
            while (LogHost.Children.Count > 900) LogHost.Children.RemoveAt(0);
            LogScroll.ScrollToEnd();
        }
        if (_pendingLog.Count == 0)
        {
            _logTimer?.Stop();
            _logTimer = null;
        }
    }

    private void AddLogLine(string level, string line)
    {
        var tb = new TextBlock
        {
            Text = line,
            FontSize = 11.5,
            FontFamily = new FontFamily("Cascadia Mono, Consolas, Microsoft YaHei UI"),
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 19,
        };
        var brush = level switch
        {
            "warn" => "#C96C8C",
            "error" => "Red",
            "debug" => "Text4",
            _ => "Text2",
        };
        if (brush.StartsWith('#')) tb.Foreground = (Brush)new BrushConverter().ConvertFromString(brush)!;
        else tb.SetResourceReference(TextBlock.ForegroundProperty, brush);
        LogHost.Children.Add(tb);
    }

    private void LogClear_Click(object sender, RoutedEventArgs e)
    {
        lock (App.LogLock) App.LogLines.Clear();
        LogHost.Children.Clear();
    }

    private void LogCopy_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            List<(string Level, string Line)> snapshot;
            lock (App.LogLock) snapshot = App.LogLines.ToList();
            Clipboard.SetText(string.Join("\n", snapshot.Select(l => l.Line)));
            Toast("日志已复制到剪贴板");
        }
        catch
        {
            Toast("复制失败", "error");
        }
    }

    private void LogClose_Click(object sender, RoutedEventArgs e) => CloseLog();

    /* ---------------- 服务事件 ---------------- */
    public void OnLaunchState(bool running, string versionId, int? exitCode)
    {
        if (running)
        {
            if (App.Settings.showGameLog) OpenLog();
            LogSub.Text = $"版本 {versionId}";
            Toast($"正在启动 {versionId}");
        }
        else
        {
            if (exitCode == 0) Toast("游戏已退出");
            else if (exitCode.HasValue && exitCode.Value > 0) Toast($"游戏进程已结束（代码 {exitCode.Value}）", "warn");
            _ = App.RefreshVersionsAsync();
        }
        UpdateTitleStatus();
        if (App.Page is "home" or "versions") RefreshPage();
    }

    public void OnDownloadProgress(string taskId)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => OnDownloadProgress(taskId));
            return;
        }
        UpdateTitleStatus();
        if (_page is DownloadPage page) page.OnTaskChanged(taskId);
    }

    public void OnModProgress(string projectId)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => OnModProgress(projectId));
            return;
        }
        UpdateTitleStatus();
        if (_page is DownloadPage page) page.OnModChanged(projectId);
    }

    /* ---------------- 2.1 托盘菜单 ---------------- */
    public void ShowTrayMenu()
    {
        var menu = new System.Windows.Controls.ContextMenu();
        var itemShow = new System.Windows.Controls.MenuItem { Header = "显示主界面" };
        itemShow.Click += (_, _) => { Show(); WindowState = WindowState.Normal; Activate(); };
        var itemLaunch = new System.Windows.Controls.MenuItem { Header = $"启动 {App.Settings.selectedVersion}" };
        itemLaunch.IsEnabled = !string.IsNullOrEmpty(App.Settings.selectedVersion);
        itemLaunch.Click += (_, _) =>
        {
            if (!string.IsNullOrEmpty(App.Settings.selectedVersion))
                _ = App.LaunchAsync(App.Settings.selectedVersion);
        };
        var itemDiagnose = new System.Windows.Controls.MenuItem { Header = "完整性诊断" };
        itemDiagnose.IsEnabled = !string.IsNullOrEmpty(App.Settings.selectedVersion);
        itemDiagnose.Click += (_, _) =>
        {
            if (!string.IsNullOrEmpty(App.Settings.selectedVersion))
                _ = App.RunIntegrityRepairAsync(App.Settings.selectedVersion);
        };
        var sep = new System.Windows.Controls.Separator();
        var itemQuit = new System.Windows.Controls.MenuItem { Header = "退出" };
        itemQuit.Click += (_, _) =>
        {
            ForceCloseRequested = true;
            Close();
        };
        menu.Items.Add(itemShow);
        menu.Items.Add(itemLaunch);
        menu.Items.Add(itemDiagnose);
        menu.Items.Add(sep);
        menu.Items.Add(itemQuit);
        // 用 PlacementMode.MousePoint 定位到鼠标当前位置
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        menu.IsOpen = true;
    }
}
