using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ZCL.Services;
using ZCL.UI;

namespace ZCL.Pages;

public sealed class VersionsPage : PageBase
{
    private StackPanel _listHost = new();
    private DispatcherTimer? _searchTimer;
    private DispatcherTimer? _uiTimer;
    private List<VersionSummary> _filtered = new();
    private int _rendered;
    private Border? _sentinel;
    private const int BatchSize = 25;
    private readonly Dictionary<string, Border> _rowCache = new();

    public VersionsPage(MainWindow shell) : base(shell) { }

    public override FrameworkElement Build()
    {
        // 200ms 轮询 Downloads，只更新变化的行（避免全量重建 + 事件订阅的性能抖动）
        _uiTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _uiTimer.Tick += (_, _) => RefreshRowStatus();
        _uiTimer.Start();

        var root = new StackPanel { MaxWidth = 1180, HorizontalAlignment = HorizontalAlignment.Left };

        var header = new Grid { Margin = new Thickness(4, 0, 4, 18) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        header.Children.Add(Ui.PageTitle("版本管理"));

        var search = Ui.SearchBox("搜索版本名称", App.VersionSearch, text =>
        {
            App.VersionSearch = text;
            if (_searchTimer == null)
            {
                _searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
                _searchTimer.Tick += (_, _) =>
                {
                    _searchTimer?.Stop();
                    FillList();
                };
            }
            _searchTimer.Stop();
            _searchTimer.Start();
        });
        search.Margin = new Thickness(0, 0, 10, 0);
        Grid.SetColumn(search, 2);
        header.Children.Add(search);

        var refresh = Ui.Btn("刷新", "refresh", BtnKind.Normal, () => _ = App.RefreshVersionsAsync(true));
        refresh.Margin = new Thickness(0, 0, 10, 0);
        Grid.SetColumn(refresh, 3);
        header.Children.Add(refresh);

        var install = Ui.Btn("安装新版本", "plus", BtnKind.Primary, () => Shell.Navigate("download"));
        Grid.SetColumn(install, 4);
        header.Children.Add(install);

        var import = Ui.Btn("导入包", "upload", BtnKind.Normal, () => ImportZip());
        Grid.SetColumn(import, 5);
        header.Children.Add(import);

        root.Children.Add(header);

        _listHost = new StackPanel { Margin = new Thickness(8, 6, 8, 10) };
        root.Children.Add(Ui.Card(_listHost));
        FillList();
        return root;
    }

    private void FillList()
    {
        _rowCache.Clear(); // 行引用失效
        _listHost.Children.Clear();
        _sentinel = null;
        _rendered = 0;
        var keyword = App.VersionSearch.Trim().ToLowerInvariant();
        _filtered = App.Versions
            .Where(v => keyword.Length == 0 || v.Id.ToLowerInvariant().Contains(keyword))
            .ToList();

        if (_filtered.Count == 0)
        {
            _listHost.Children.Add(Ui.EmptyState(
                keyword.Length > 0 ? "没有匹配的版本" : "还没有安装任何游戏版本",
                keyword.Length > 0 ? "换个关键词试试" : "点击右上角“安装新版本”从 Mojang 下载"));
            return;
        }

        RenderNextBatch();
    }

    private void RenderNextBatch()
    {
        if (_sentinel != null)
        {
            _listHost.Children.Remove(_sentinel);
            _sentinel = null;
        }
        var end = Math.Min(_filtered.Count, _rendered + BatchSize);
        for (var index = _rendered; index < end; index++)
        {
            _listHost.Children.Add(BuildRow(_filtered[index]));
        }
        _rendered = end;
        if (_rendered >= _filtered.Count) return;

        var more = Ui.Btn($"加载更多（还剩 {_filtered.Count - _rendered} 个）", "down", BtnKind.Small, LoadMore);
        var hint = Ui.Text($"已显示 {_rendered} / {_filtered.Count}", 11, "Text4");
        hint.Margin = new Thickness(0, 0, 10, 0);
        var row = Ui.HStack(0, hint, more);
        row.HorizontalAlignment = HorizontalAlignment.Center;
        _sentinel = new Border { Padding = new Thickness(8, 8, 8, 10), Child = row };
        _listHost.Children.Add(_sentinel);
    }

    private void LoadMore()
    {
        if (_sentinel == null) return;
        RenderNextBatch();
    }

    public override void OnScrolled(double offset, double extent, double viewport)
    {
        if (_sentinel == null) return;
        if (extent - offset - viewport < 420) LoadMore();
    }

    private Border BuildRow(VersionSummary version)
    {
        var selected = version.Id == App.Settings.selectedVersion;
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var icon = Ui.McIcon(version.Loader != "", 34);
        icon.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(icon);

        var main = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var nameRow = new StackPanel { Orientation = Orientation.Horizontal };
        var name = Ui.Text(version.Id, 13, selected ? "AccentDark" : "Text", FontWeights.SemiBold);
        nameRow.Children.Add(name);
        if (selected)
        {
            var current = Ui.Tag("当前");
            current.Margin = new Thickness(8, 0, 0, 0);
            nameRow.Children.Add(current);
        }
        main.Children.Add(nameRow);

        var sub = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        if (!string.IsNullOrEmpty(version.Loader))
        {
            AddSubTag(sub, $"{version.Loader}{(string.IsNullOrEmpty(version.LoaderVersion) ? "" : " " + version.LoaderVersion)}", "");
        }
        AddSubText(sub, version.TypeLabel);
        AddSubText(sub, $"Java {version.JavaMajor}+");
        AddSubText(sub, version.LastPlayed > 0 ? $"上次运行：{Fmt.Time(version.LastPlayed)}" : "尚未运行");
        if (!version.JarExists) AddSubTag(sub, "缺少核心文件", "red");
        main.Children.Add(sub);

        Grid.SetColumn(main, 1);
        grid.Children.Add(main);

        // ---- 总是创建进度条区域（默认 Collapsed，由 RefreshRowStatus 动态显示） ----
        var progressRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
        var iconHost = new Grid { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        var uploadIcon = Ui.Icon("upload", 12, "Accent");
        var downloadIcon = Ui.Icon("download-cloud", 12, "Accent");
        var modIcon = Ui.Icon("package", 12, "Accent");
        var updateIcon = Ui.Icon("refresh-cw", 12, "Accent");
        // 默认显示 download，其他 Collapsed；委托里切换
        progressRow.Children.Add(iconHost); // 占位，后面会加 children
        var statusText = Ui.Text("", 11, "Accent");
        statusText.VerticalAlignment = VerticalAlignment.Center;
        statusText.MaxWidth = 480;
        progressRow.Children.Add(statusText);
        main.Children.Add(progressRow);

        // 把 icon 子节点挂到 iconHost（默认都 Collapsed）
        uploadIcon.Visibility = Visibility.Collapsed;
        downloadIcon.Visibility = Visibility.Collapsed;
        modIcon.Visibility = Visibility.Collapsed;
        updateIcon.Visibility = Visibility.Collapsed;
        iconHost.Children.Add(downloadIcon); // 先加一个占位，委托里会 Reset

        var pb = new ProgressBar
        {
            Value = 0,
            Minimum = 0, Maximum = 100,
            Height = 4,
            Margin = new Thickness(0, 4, 0, 0),
            Foreground = (Brush)Application.Current.Resources["AccentStrong"],
            Background = (Brush)Application.Current.Resources["LineSoft"],
            BorderThickness = new Thickness(0),
            Visibility = Visibility.Collapsed,
        };
        main.Children.Add(pb);

        var side = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = selected ? 1 : 0,
        };
        var launch = Ui.Btn("启动", "play", BtnKind.SmallPrimary, () =>
        {
            App.Settings.selectedVersion = version.Id;
            App.Store.Save();
            _ = App.LaunchAsync(version.Id);
        });
        launch.Margin = new Thickness(0, 0, 8, 0);
        side.Children.Add(launch);
        side.Children.Add(IconAction("folder", "打开版本目录", () =>
        {
            try
            {
                var dir = Path.Combine(App.Store.GameDir, "versions", version.Id);
                Directory.CreateDirectory(dir);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dir) { UseShellExecute = true });
            }
            catch (Exception err)
            {
                Shell.Toast(err.Message, "error");
            }
        }));
        side.Children.Add(IconAction("download-cloud", "导出版本", async () =>
        {
            var body = Ui.VStack(10,
                Ui.Text("离线导出", 13, "Text", FontWeights.SemiBold),
                Ui.Text("完整打包 jar + libraries + assets + mods/config。解压即可游玩，无需再下载。体积较大（200~500MB）。", 12, "Text3", null, true),
                Ui.Text("最小导出", 13, "Text", FontWeights.SemiBold),
                Ui.Text("只打包版本清单 + mods/config + 用户文件。导入时根据清单自动补下载缺失的 jar/libraries/assets。体积最小（几 MB），跨设备分享方便。", 12, "Text3", null, true));
            Shell.ShowModal("导出模式", "download-cloud", body, 460,
                ("取消", false, Shell.CloseModal),
                ("最小导出", false, async () => { Shell.CloseModal(); await DoExportAsync(version.Id, offline: false); }),
                ("离线导出", true, async () => { Shell.CloseModal(); await DoExportAsync(version.Id, offline: true); }));
        }));
        side.Children.Add(IconAction("settings", "版本设置", () => OpenVersionSettings(version.Id)));
        var delete = IconAction("trash", "删除版本", () => ConfirmDelete(version.Id));
        delete.Foreground = (Brush)Application.Current.Resources["Text3"];
        delete.Style = (Style)Application.Current.Resources["BtnDanger"];
        side.Children.Add(delete);

        Grid.SetColumn(side, 2);
        grid.Children.Add(side);

        var row = new Border
        {
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, 0, 0, 3),
            BorderThickness = new Thickness(1),
            Child = grid,
            MinHeight = 50,
            Cursor = Cursors.Hand,
            Background = Brushes.Transparent,
            BorderBrush = Brushes.Transparent,
        };
        if (selected)
        {
            row.SetResourceReference(Border.BackgroundProperty, "Surface2");
            row.SetResourceReference(Border.BorderBrushProperty, "AccentBorder");
        }

        // 动态刷新行状态的委托（由 Timer 200ms 轮询调用）
        Action<DownloadTask?> refreshStatus = task =>
        {
            var active = task != null && task.Status != "done" && task.Status != "error";
            if (active)
            {
                // 显示进度条
                progressRow.Visibility = Visibility.Visible;
                pb.Visibility = Visibility.Visible;
                var kind = task!.Kind;
                iconHost.Children.Clear();
                var chosen = kind switch
                {
                    "import" => uploadIcon,
                    "mod" => modIcon,
                    "update" => updateIcon,
                    _ => downloadIcon
                };
                chosen.Visibility = Visibility.Visible;
                iconHost.Children.Add(chosen);
                statusText.Text = $"{(kind == "import" ? "正在导入" : kind == "mod" ? "安装模组" : kind == "update" ? "更新模组" : "正在" + kind)} {task.Label}";
                var pct = task.Total > 0 ? Math.Clamp((double)task.Done / task.Total, 0, 1) : 0;
                pb.Value = pct * 100;
                // 禁用操作
                side.IsEnabled = false;
                launch.IsEnabled = false;
                row.Cursor = Cursors.Arrow;
                row.SetResourceReference(Border.BackgroundProperty, "Surface2");
                row.SetResourceReference(Border.BorderBrushProperty, "AccentStrong");
            }
            else
            {
                // 隐藏进度条（如果选中保持选中边框）
                progressRow.Visibility = Visibility.Collapsed;
                pb.Visibility = Visibility.Collapsed;
                side.IsEnabled = true;
                launch.IsEnabled = true;
                row.Cursor = Cursors.Hand;
                if (selected)
                {
                    row.SetResourceReference(Border.BackgroundProperty, "Surface2");
                    row.SetResourceReference(Border.BorderBrushProperty, "AccentBorder");
                }
                else
                {
                    row.Background = Brushes.Transparent;
                    row.BorderBrush = Brushes.Transparent;
                }
            }
        };
        row.Tag = refreshStatus;
        _rowCache[version.Id] = row;
        row.MouseEnter += (_, _) =>
        {
            side.Opacity = 1;
            row.Effect = Ui.Shadow(16, 5, 0.12);
            if (!selected)
            {
                row.SetResourceReference(Border.BackgroundProperty, "HoverFill");
                row.SetResourceReference(Border.BorderBrushProperty, "LineSoft");
            }
        };
        row.MouseLeave += (_, _) =>
        {
            side.Opacity = selected ? 1 : 0;
            row.Effect = null;
            if (!selected)
            {
                row.Background = Brushes.Transparent;
                row.BorderBrush = Brushes.Transparent;
            }
        };
        row.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            App.Settings.selectedVersion = version.Id;
            App.Store.Save();
            Shell.RefreshPage();
        };
        return row;
    }

    private static Button IconAction(string icon, string tooltip, Action action)
    {
        var btn = Ui.Btn("", icon, BtnKind.Small, action);
        btn.ToolTip = tooltip;
        btn.Padding = new Thickness(9, 0, 9, 0);
        btn.Margin = new Thickness(0, 0, 8, 0);
        return btn;
    }

    private static void AddSubTag(Panel panel, string text, string kind)
    {
        var tag = Ui.Tag(text, kind);
        tag.Margin = new Thickness(0, 0, 8, 2);
        panel.Children.Add(tag);
    }

    private static void AddSubText(Panel panel, string text)
    {
        var tb = Ui.Text(text, 11, "Text3");
        tb.Margin = new Thickness(0, 0, 10, 2);
        panel.Children.Add(tb);
    }

    /* ---------------- 2.2 导出 ---------------- */
    private async Task DoExportAsync(string versionId, bool offline)
    {
        // zip 文件名必须短：Windows 解压默认创建同名目录，路径直接翻倍爆 MAX_PATH
        // 用 versionId 取 8 字符 hash 做文件名
        var hash = System.BitConverter.ToString(
            System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(versionId)))
            .Replace("-", "")[..8].ToLowerInvariant();
        var shortName = $"zcl-{hash}-{(offline ? "offline" : "minimal")}.zip";

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "选择导出位置",
            Filter = "导出包 (*.zip)|*.zip",
            FileName = shortName,
            DefaultExt = "zip",
        };
        if (dialog.ShowDialog(Shell) != true) return;

        var modeLabel = offline ? "离线导出" : "最小导出";
        Shell.Toast($"{modeLabel}中…");
        var progress = new Progress<ExportService.ExportProgress>(p =>
            Shell.Dispatcher.BeginInvoke(() => Shell.Toast(p.Stage)));
        try
        {
            var size = await App.ExportVersionAsync(versionId, dialog.FileName, offline, progress);
            Shell.Toast($"{modeLabel}完成：{dialog.FileName}（{Fmt.Size(size)}）");
        }
        catch (Exception err)
        {
            var full = err.ToString(); // 包含 StackTrace + InnerException chain
            Shell.Toast($"{modeLabel}失败：{err.Message}", "error");
            System.Diagnostics.Debug.WriteLine($"[Export ERROR] {full}");
            // 写一份到日志文件便于排障
            try
            {
                var logDir = Path.Combine(AppPaths.CacheDir, "logs");
                Directory.CreateDirectory(logDir);
                File.AppendAllText(Path.Combine(logDir, "export-error.log"),
                    $"[{DateTime.Now:HH:mm:ss}] {full}{Environment.NewLine}{Environment.NewLine}");
            } catch { }
        }
    }

    /* ---------------- 2.2 导入 ---------------- */
    private async void ImportZip()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择导出包或整合包 zip",
            Filter = "ZCL 导出包 / 整合包 (*.zip;*.mrpack)|*.zip;*.mrpack|所有文件|*.*",
        };
        if (dialog.ShowDialog(Shell) != true) return;
        Shell.Toast("正在导入…");
        var progress = new Progress<ExportService.ExportProgress>(p =>
            Shell.Dispatcher.BeginInvoke(() => Shell.Toast(p.Stage)));
        try
        {
            var result = await App.ImportVersionAsync(dialog.FileName, progress);
            if (!result.Ok) { Shell.Toast($"导入失败：{result.Message}", "error"); return; }
            Shell.Toast($"导入成功：{result.Message}");
            await App.RefreshVersionsAsync();
        }
        catch (Exception err)
        {
            Shell.Toast($"导入失败：{err.Message}", "error");
        }
    }

    private void ConfirmDelete(string id)
    {
        Shell.Confirm("删除版本", $"确定要删除版本 {id} 吗？该操作会删除版本文件夹，且无法恢复。", "删除", true, async () =>
        {
            if (App.Running && App.RunningVersion == id) throw new Exception("该版本正在运行，请先退出游戏");
            VersionService.DeleteVersion(App.Store.GameDir, id);
            if (App.Settings.selectedVersion == id)
            {
                App.Settings.selectedVersion = "";
                App.Store.Save();
            }
            Shell.Toast($"已删除 {id}");
            await App.RefreshVersionsAsync();
        });
    }

    /// <summary>200ms 轮询：刷新所有缓存行的状态（有对应 DownloadTask 的显示进度条 + 禁用按钮，没有的恢复正常）</summary>
    private void RefreshRowStatus()
    {
        if (_rowCache.Count == 0) return;
        // 先收集所有活跃任务：Kind 是 install/import/export/mod/update 且 Status != done/error
        // 注意: 任务的 Id 字段就是 versionId（导入整合包时 Id 可能先是"解析中…"，后续更新成真实 id）
        // 用 t.Id == versionId 匹配即可
        foreach (var (versionId, row) in _rowCache)
        {
            if (row.Tag is not Action<DownloadTask?> refresh) continue;

            DownloadTask? matched = null;
            foreach (var t in App.Downloads.Values)
            {
                if (t.Status == "done" || t.Status == "error") continue;
                if (t.Kind != "install" && t.Kind != "import" && t.Kind != "export" && t.Kind != "mod" && t.Kind != "update" && t.Kind != "repair") continue;
                if (string.IsNullOrEmpty(t.Id)) continue;
                if (t.Id == versionId) { matched = t; break; }
            }
            refresh(matched);
        }
    }

    private void OpenVersionSettings(string id)
    {
        var version = App.Versions.FirstOrDefault(v => v.Id == id);
        App.VersionSettings = new VersionSettingsState
        {
            Id = id,
            Kind = "resourcepacks",
            Loading = true,
            HasLoader = version != null && !string.IsNullOrEmpty(version.Loader),
        };
        Shell.Navigate("version-settings");
        _ = VersionSettingsPage.LoadResourcesAsync(App.VersionSettings, Shell);
    }
}
