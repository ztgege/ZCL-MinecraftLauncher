using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ZCL.Services;
using ZCL.UI;

namespace ZCL.Pages;

public sealed class DownloadPage : PageBase
{
    private StackPanel _gameListHost = new();
    private StackPanel _tasksHost = new();
    private StackPanel _modListHost = new();
    private List<ManifestEntry> _gameFiltered = new();
    private int _gameRendered;
    private Border? _gameSentinel;
    private DispatcherTimer? _gameSearchTimer;
    private const int GameBatchSize = 30;
    private readonly Dictionary<string, (ProgressBar Bar, TextBlock Label, TextBlock Percent)> _taskRows = new();
    private readonly Dictionary<string, (ProgressBar Bar, TextBlock Label, TextBlock Percent)> _taskModRows = new();
    private readonly Dictionary<string, (ProgressBar Bar, TextBlock Label)> _gameRows = new();
    private readonly HashSet<string> _gameTaskSeen = new();
    private readonly Dictionary<string, (ProgressBar Bar, TextBlock Label, Button Button)> _modRows = new();

    public DownloadPage(MainWindow shell) : base(shell) { }

    public override FrameworkElement Build()
    {
        var root = new StackPanel { MaxWidth = 1180, HorizontalAlignment = HorizontalAlignment.Left };
        root.Children.Add(BuildHeader());

        switch (App.DownloadTab)
        {
            case "mod":
                root.Children.Add(BuildModTab());
                break;
            case "tasks":
                root.Children.Add(BuildTasksTab());
                break;
            default:
                root.Children.Add(BuildGameTab());
                break;
        }
        return root;
    }

    private FrameworkElement BuildHeader()
    {
        var grid = new Grid { Margin = new Thickness(4, 0, 4, 18) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(Ui.PageTitle("下载"));

        var tabs = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
        var taskCount = App.Downloads.Count + App.ModInstalls.Count;
        foreach (var (key, label) in new[]
                 {
                     ("game", "游戏"),
                     ("mod", "MOD"),
                     ("tasks", taskCount > 0 ? $"任务 ({taskCount})" : "任务"),
                 })
        {
            var chip = Ui.Chip(label, App.DownloadTab == key, () =>
            {
                App.DownloadTab = key;
                Shell.RefreshPage();
                if (key == "game") EnsureManifest();
                if (key == "mod") SearchModsIfNeeded();
            });
            chip.Margin = new Thickness(0, 0, 8, 0);
            tabs.Children.Add(chip);
        }
        Grid.SetColumn(tabs, 1);
        grid.Children.Add(tabs);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (App.DownloadTab == "mod")
        {
            var search = Ui.SearchBox("搜索 Modrinth 模组", App.Mods.Query, text =>
            {
                App.Mods.Query = text;
            }, Shell.Narrow ? 170 : 260);
            search.Margin = new Thickness(0, 0, 10, 0);
            actions.Children.Add(search);
            actions.Children.Add(Ui.Btn("搜索", "search", BtnKind.Primary, () => _ = SearchModsAsync(0)));
        }
        else if (App.DownloadTab == "game")
        {
            var search = Ui.SearchBox("搜索游戏版本", App.DownloadSearch, ScheduleGameSearch, Shell.Narrow ? 160 : 220);
            search.Margin = new Thickness(0, 0, 10, 0);
            actions.Children.Add(search);
            var refresh = Ui.Btn("刷新", "refresh", BtnKind.Normal, () => _ = ReloadManifestAsync());
            actions.Children.Add(refresh);
        }
        else
        {
            actions.Children.Add(Ui.Btn("取消全部", null, BtnKind.Normal, () => App.CancelDownloads()));
        }

        if (Shell.Narrow)
        {
            var wrap = new StackPanel();
            grid.Margin = new Thickness(4, 0, 4, 10);
            wrap.Children.Add(grid);
            actions.Margin = new Thickness(4, 0, 4, 18);
            actions.HorizontalAlignment = HorizontalAlignment.Left;
            wrap.Children.Add(actions);
            return wrap;
        }

        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(actions, 3);
        grid.Children.Add(actions);
        return grid;
    }

    private async Task ReloadManifestAsync()
    {
        App.Manifest = null;
        await App.LoadManifestAsync(true);
        Shell.RefreshPage();
    }

    public void EnsureManifest()
    {
        if (App.Manifest == null && !App.ManifestLoading) _ = App.LoadManifestAsync();
    }

    /* ---------------- 游戏版本 ---------------- */
    private FrameworkElement BuildGameTab()
    {
        var root = new StackPanel();

        var filters = new WrapPanel();
        foreach (var (key, label) in new[]
                 {
                     ("all", "全部版本"),
                     ("release", "正式版"),
                     ("snapshot", "快照"),
                     ("old", "远古版本"),
                 })
        {
            var chip = Ui.Chip(label, App.DownloadFilter == key, () =>
            {
                App.DownloadFilter = key;
                Shell.RefreshPage();
            });
            chip.Margin = new Thickness(0, 0, 10, 6);
            filters.Children.Add(chip);
        }
        var source = Ui.Text(App.Settings.downloadSource == "bmclapi" ? "当前下载源：BMCLAPI 镜像" : "当前下载源：Mojang 官方", 11.5, "Text3");
        var filterGrid = new Grid { Margin = new Thickness(16, 12, 16, 10) };
        filterGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        filterGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        filterGrid.Children.Add(filters);
        Grid.SetColumn(source, 1);
        source.VerticalAlignment = VerticalAlignment.Top;
        source.Margin = new Thickness(0, 4, 0, 0);
        filterGrid.Children.Add(source);
        root.Children.Add(Ui.Card(filterGrid));

        _gameListHost = new StackPanel { Margin = new Thickness(8, 6, 8, 10) };
        var listCard = Ui.Card(_gameListHost);
        listCard.Margin = new Thickness(0, 16, 0, 0);
        root.Children.Add(listCard);

        var hint = Ui.Text("安装时会自动下载客户端核心、依赖库、资源索引与全部资源文件；支持断点续传，安装任务可以在“任务”页查看。",
            11.5, "Text3", null, true);
        hint.Margin = new Thickness(4, 10, 4, 0);
        root.Children.Add(hint);

        FillGameList();
        EnsureManifest();
        return root;
    }

    private void ScheduleGameSearch(string text)
    {
        App.DownloadSearch = text;
        if (_gameSearchTimer == null)
        {
            _gameSearchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
            _gameSearchTimer.Tick += (_, _) =>
            {
                _gameSearchTimer?.Stop();
                FillGameList();
            };
        }
        _gameSearchTimer.Stop();
        _gameSearchTimer.Start();
    }

    private void FillGameList()
    {
        _gameListHost.Children.Clear();
        _gameSentinel = null;
        _gameRendered = 0;
        _gameRows.Clear();
        _gameFiltered = new List<ManifestEntry>();
        if (App.Manifest == null)
        {
            _gameListHost.Children.Add(Ui.EmptyState(App.ManifestLoading ? "正在获取版本列表…" : "还没有加载版本列表",
                App.ManifestLoading ? "首次读取 Mojang 版本清单" : "点击右上角“刷新”重新获取"));
            return;
        }

        var keyword = (App.DownloadSearch ?? "").Trim().ToLowerInvariant();
        _gameFiltered = App.Manifest.Versions.Where(item =>
        {
            if (keyword.Length > 0 && !item.Id.ToLowerInvariant().Contains(keyword)) return false;
            if (App.DownloadFilter == "all") return true;
            if (App.DownloadFilter == "old") return item.Type is "old_beta" or "old_alpha";
            return item.Type == App.DownloadFilter;
        }).ToList();

        if (_gameFiltered.Count == 0)
        {
            _gameListHost.Children.Add(Ui.EmptyState("没有匹配的版本", "试试调整筛选条件或换个关键词"));
            return;
        }

        // 分批渲染：先画一屏，其余滚动到底部时再追加，避免一次性创建上千个控件
        RenderNextGameBatch();
    }

    private void RenderNextGameBatch()
    {
        if (_gameSentinel != null)
        {
            _gameListHost.Children.Remove(_gameSentinel);
            _gameSentinel = null;
        }
        var end = Math.Min(_gameFiltered.Count, _gameRendered + GameBatchSize);
        for (var index = _gameRendered; index < end; index++)
        {
            _gameListHost.Children.Add(BuildGameRow(_gameFiltered[index]));
        }
        _gameRendered = end;
        if (_gameRendered >= _gameFiltered.Count) return;

        var more = Ui.Btn($"加载更多（还剩 {_gameFiltered.Count - _gameRendered} 个）", "down", BtnKind.Small, LoadMoreGames);
        var hint = Ui.Text($"已显示 {_gameRendered} / {_gameFiltered.Count}", 11, "Text4");
        hint.Margin = new Thickness(0, 0, 10, 0);
        var row = Ui.HStack(0, hint, more);
        row.HorizontalAlignment = HorizontalAlignment.Center;
        _gameSentinel = new Border { Padding = new Thickness(10, 8, 10, 10), Child = row };
        _gameListHost.Children.Add(_gameSentinel);
    }

    private void LoadMoreGames()
    {
        if (_gameSentinel == null) return;
        RenderNextGameBatch();
    }

    public override void OnScrolled(double offset, double extent, double viewport)
    {
        if (App.DownloadTab != "game" || _gameSentinel == null) return;
        if (extent - offset - viewport < 420) LoadMoreGames();
    }

    private Border BuildGameRow(ManifestEntry item)
    {
        var installed = App.Versions.Any(v => v.Id == item.Id);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var icon = new Border
        {
            Width = 32,
            Height = 32,
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            Child = Ui.Icon("layers", 15, "AccentStrong"),
        };
        icon.SetResourceReference(Border.BackgroundProperty, "AccentSoft");
        icon.SetResourceReference(Border.BorderBrushProperty, "AccentBorderSoft");
        grid.Children.Add(icon);

        var main = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var nameRow = new StackPanel { Orientation = Orientation.Horizontal };
        nameRow.Children.Add(Ui.Text(item.Id, 13, "Text", FontWeights.SemiBold));
        var typeTag = Ui.Tag(VersionService.TypeLabel(item.Type), item.Type == "release" ? "green" : item.Type == "snapshot" ? "blue" : "gray");
        typeTag.Margin = new Thickness(8, 0, 0, 0);
        nameRow.Children.Add(typeTag);
        if (installed)
        {
            var installedTag = Ui.Tag("已安装", "gray");
            installedTag.Margin = new Thickness(6, 0, 0, 0);
            nameRow.Children.Add(installedTag);
        }
        main.Children.Add(nameRow);
        main.Children.Add(Ui.Text($"发布于 {Fmt.Date(item.ReleaseTime)} · {item.Type}", 11, "Text3"));
        Grid.SetColumn(main, 1);
        grid.Children.Add(main);

        var task = FindInstallTask(item.Id);
        if (task != null)
        {
            // 正在安装：显示进度而不是按钮
            var percent = task.Total > 0 ? Math.Min(100, Math.Round(task.Done * 100.0 / task.Total)) : 0;
            var stack = new StackPanel { Width = 120, VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand };
            var bar = Ui.Bar(true, 120);
            bar.Value = percent;
            var label = Ui.Text(InstallLabel(task, percent), 11, "Text3");
            label.Margin = new Thickness(0, 4, 0, 0);
            stack.Children.Add(bar);
            stack.Children.Add(label);
            stack.ToolTip = "点击取消这次安装";
            stack.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                App.CancelDownloads(task.TaskId);
            };
            Grid.SetColumn(stack, 2);
            grid.Children.Add(stack);
            _gameRows[item.Id] = (bar, label);
        }
        else
        {
            FrameworkElement action;
            if (installed)
            {
                var view = Ui.Btn("已安装", null, BtnKind.Small, () => Dialogs.InstallVersion(Shell, item.Id, item.Url));
                view.ToolTip = "原版已安装，点击可补装 Forge / Fabric 加载器";
                action = view;
            }
            else
            {
                action = Ui.Btn("安装", "download", BtnKind.Small, () => Dialogs.InstallVersion(Shell, item.Id, item.Url));
            }
            Grid.SetColumn(action, 2);
            grid.Children.Add(action);
        }

        var row = new Border
        {
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, 0, 0, 3),
            BorderThickness = new Thickness(1),
            Child = grid,
            MinHeight = 48,
            Background = Brushes.Transparent,
            BorderBrush = Brushes.Transparent,
        };
        row.MouseEnter += (_, _) =>
        {
            row.SetResourceReference(Border.BackgroundProperty, "HoverFill");
            row.SetResourceReference(Border.BorderBrushProperty, "LineSoft");
            row.Effect = Ui.Shadow(16, 5, 0.12);
        };
        row.MouseLeave += (_, _) =>
        {
            row.Background = Brushes.Transparent;
            row.BorderBrush = Brushes.Transparent;
            row.Effect = null;
        };
        return row;
    }

    private static DownloadTask? FindInstallTask(string versionId)
    {
        foreach (var task in App.Downloads.Values)
        {
            if (task.TaskId.StartsWith(versionId + "#", StringComparison.Ordinal)) return task;
        }
        return null;
    }

    private static string InstallLabel(DownloadTask task, double percent)
    {
        if (task.Phase == "resume") return "继续安装…";
        if (task.Phase == "loader") return "安装加载器…";
        if (task.Phase == "done") return "安装完成";
        if (task.Phase == "start" || task.Total <= 1) return "准备中…";
        return $"安装中 {percent:F0}%";
    }

    /* ---------------- MOD ---------------- */
    private FrameworkElement BuildModTab()
    {
        var root = new StackPanel();

        var versions = new List<(string Label, string Value)> { ("全部游戏版本", "") };
        var current = App.Versions.FirstOrDefault(v => v.Id == App.Settings.selectedVersion);
        var mcVersion = current?.InheritsFrom != null && current.InheritsFrom != "" ? current.InheritsFrom : current?.Id;
        if (!string.IsNullOrEmpty(mcVersion)) versions.Insert(0, ($"{mcVersion}（当前版本）", mcVersion!));
        foreach (var release in (App.Manifest?.Versions ?? new List<ManifestEntry>())
                     .Where(v => v.Type == "release").Take(40))
        {
            if (versions.All(v => v.Value != release.Id)) versions.Add((release.Id, release.Id));
        }
        if (!string.IsNullOrEmpty(App.Mods.McVersion) && versions.All(v => v.Value != App.Mods.McVersion))
            versions.Insert(0, ($"{App.Mods.McVersion}（指定）", App.Mods.McVersion));
        if (!string.IsNullOrEmpty(mcVersion) && App.Mods.McVersion == "") App.Mods.McVersion = mcVersion!;

        var versionSelect = Ui.Select(versions, App.Mods.McVersion, value =>
        {
            if (App.Mods.McVersion == value) return;
            App.Mods.McVersion = value;
            ReloadMods();
        }, 190);
        var loaderSelect = Ui.Select(new[]
        {
            ("全部加载器", ""),
            ("Fabric", "fabric"),
            ("Forge", "forge"),
            ("NeoForge", "neoforge"),
            ("Quilt", "quilt"),
        }, App.Mods.Loader, value =>
        {
            if (App.Mods.Loader == value) return;
            App.Mods.Loader = value;
            ReloadMods();
        }, 150);

        var target = App.Versions.FirstOrDefault(v => v.Id == (string.IsNullOrEmpty(App.Mods.VersionId) ? App.Settings.selectedVersion : App.Mods.VersionId));
        var targetLabel = target == null
            ? Ui.Text("未选择安装目标版本", 11.5, "Text3")
            : Ui.Text($"安装到：{target.Id}", 11.5, "Text3");

        var filterGrid = new Grid { Margin = new Thickness(16, 12, 16, 10) };
        filterGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        filterGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        filterGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        filterGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        versionSelect.Margin = new Thickness(0, 0, 10, 0);
        filterGrid.Children.Add(versionSelect);
        Grid.SetColumn(loaderSelect, 1);
        loaderSelect.Margin = new Thickness(0, 0, 10, 0);
        filterGrid.Children.Add(loaderSelect);
        Grid.SetColumn(targetLabel, 3);
        targetLabel.VerticalAlignment = VerticalAlignment.Center;
        filterGrid.Children.Add(targetLabel);
        root.Children.Add(Ui.Card(filterGrid));

        _modListHost = new StackPanel { Margin = new Thickness(8, 6, 8, 10) };
        var card = Ui.Card(_modListHost);
        card.Margin = new Thickness(0, 16, 0, 0);
        root.Children.Add(card);

        var footer = new Grid { Margin = new Thickness(4, 10, 4, 0) };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var note = Ui.Text("搜索结果与文件来自 Modrinth；安装时会自动处理必需的前置模组。", 11.5, "Text3");
        footer.Children.Add(note);
        var pager = new StackPanel { Orientation = Orientation.Horizontal };
        var totalPages = App.Mods.PageSize > 0 ? (int)Math.Ceiling(App.Mods.Total / (double)App.Mods.PageSize) : 0;
        var pageText = Ui.Text(totalPages > 0 ? $"第 {App.Mods.Page + 1} / {totalPages} 页 · 共 {App.Mods.Total} 个结果" : "", 11.5, "Text3");
        pageText.Margin = new Thickness(0, 0, 10, 0);
        pageText.VerticalAlignment = VerticalAlignment.Center;
        pager.Children.Add(pageText);
        var prev = Ui.Btn("上一页", null, BtnKind.Small, () => _ = SearchModsAsync(Math.Max(0, App.Mods.Page - 1)));
        prev.IsEnabled = App.Mods.Page > 0;
        prev.Margin = new Thickness(0, 0, 8, 0);
        pager.Children.Add(prev);
        var next = Ui.Btn("下一页", null, BtnKind.Small, () => _ = SearchModsAsync(App.Mods.Page + 1));
        next.IsEnabled = App.Mods.Page + 1 < totalPages;
        pager.Children.Add(next);
        Grid.SetColumn(pager, 1);
        footer.Children.Add(pager);
        root.Children.Add(footer);

        FillModList();
        SearchModsIfNeeded();
        EnsureManifest();
        return root;
    }

    /// <summary>版本 / 加载器变了就按新条件重新搜索</summary>
    private void ReloadMods()
    {
        App.Mods.Hits = new List<ModHit>();
        App.Mods.Total = 0;
        App.Mods.Error = "";
        App.Mods.Page = 0;
        _ = SearchModsAsync(0);
    }

    private void SearchModsIfNeeded()
    {
        if (App.DownloadTab != "mod" || App.Mods.Loading) return;
        if (App.Mods.Hits.Count > 0 || !string.IsNullOrEmpty(App.Mods.Error)) return;
        _ = SearchModsAsync(0);
    }

    private async Task SearchModsAsync(int page)
    {
        App.Mods.Loading = true;
        App.Mods.Error = "";
        App.Mods.Page = Math.Max(0, page);
        App.Mods.Seq += 1;
        var seq = App.Mods.Seq;
        if (App.Page == "download" && App.DownloadTab == "mod") Shell.RefreshPage();
        try
        {
            var (total, hits) = await App.Modrinth.SearchAsync(App.Mods.Query, App.Mods.McVersion, App.Mods.Loader,
                App.Mods.Page * App.Mods.PageSize, App.Mods.PageSize);
            if (seq != App.Mods.Seq) return;
            App.Mods.Total = total;
            App.Mods.Hits = hits;
        }
        catch (Exception err)
        {
            if (seq != App.Mods.Seq) return;
            App.Mods.Error = err.Message;
            App.Mods.Hits = new List<ModHit>();
            App.Mods.Total = 0;
        }
        finally
        {
            if (seq == App.Mods.Seq) App.Mods.Loading = false;
        }
        if (App.Page == "download" && App.DownloadTab == "mod") Shell.RefreshPage();
    }

    private void FillModList()
    {
        _modRows.Clear();
        _modListHost.Children.Clear();
        if (App.Mods.Loading && App.Mods.Hits.Count == 0)
        {
            _modListHost.Children.Add(Ui.EmptyState("正在搜索 Modrinth…"));
            return;
        }
        if (!string.IsNullOrEmpty(App.Mods.Error))
        {
            _modListHost.Children.Add(Ui.EmptyState("搜索失败", App.Mods.Error));
            return;
        }
        if (App.Mods.Hits.Count == 0)
        {
            _modListHost.Children.Add(Ui.EmptyState("没有找到匹配的模组", "换个关键词或调整筛选条件"));
            return;
        }
        foreach (var hit in App.Mods.Hits)
        {
            _modListHost.Children.Add(BuildModRow(hit));
        }
    }

    private Border BuildModRow(ModHit hit)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var iconHost = Ui.ImageHost(null, 34);
        _ = ImageCache.GetUrlAsync(hit.IconUrl).ContinueWith(task =>
        {
            if (task.Result == null) return;
            Shell.Dispatcher.BeginInvoke(() =>
            {
                iconHost.Child = new Image { Source = task.Result, Stretch = Stretch.UniformToFill };
            });
        });
        grid.Children.Add(iconHost);

        var main = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var titleGrid = new Grid();
        titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titleText = Ui.Text(hit.Title, 13, "Text", FontWeights.SemiBold);
        titleText.TextTrimming = TextTrimming.CharacterEllipsis;
        titleGrid.Children.Add(titleText);
        if (!string.IsNullOrEmpty(hit.Author))
        {
            var author = Ui.Text($"by {hit.Author}", 11, "Text3");
            author.Margin = new Thickness(8, 0, 0, 0);
            author.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(author, 1);
            titleGrid.Children.Add(author);
        }
        main.Children.Add(titleGrid);
        var desc = Ui.Text(hit.Description, 11.5, "Text3");
        desc.TextTrimming = TextTrimming.CharacterEllipsis;
        desc.MaxWidth = 620;
        main.Children.Add(desc);
        var downloads = Ui.Text($"下载 {Dialogs.FormatCount(hit.Downloads)} 次", 11, "Text4");
        downloads.Margin = new Thickness(0, 3, 0, 0);
        main.Children.Add(downloads);
        Grid.SetColumn(main, 1);
        grid.Children.Add(main);

        var side = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var detail = Ui.Btn("详情", null, BtnKind.Small, () => Dialogs.ModDetail(Shell, hit.Id));
        detail.Margin = new Thickness(0, 0, 8, 0);
        side.Children.Add(detail);

        if (App.ModInstalls.TryGetValue(hit.Id, out var task))
        {
            var stack = new StackPanel { Width = 120, VerticalAlignment = VerticalAlignment.Center };
            var bar = Ui.Bar(true, 120);
            bar.Value = task.Phase == "resolve" ? 5 : task.Percent;
            var label = Ui.Text(task.Phase == "resolve" ? "解析前置…" : $"安装中 {task.Percent}%", 11, "Text3");
            label.Margin = new Thickness(0, 4, 0, 0);
            stack.Children.Add(bar);
            stack.Children.Add(label);
            side.Children.Add(stack);
            _modRows[hit.Id] = (bar, label, detail);
        }
        else
        {
            var install = Ui.Btn("安装", "download", BtnKind.SmallPrimary, () => _ = App.InstallModAsync(hit.Id, hit.Title));
            side.Children.Add(install);
            _modRows[hit.Id] = (new ProgressBar(), new TextBlock(), install);
        }
        Grid.SetColumn(side, 2);
        grid.Children.Add(side);

        var row = new Border
        {
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, 0, 0, 3),
            BorderThickness = new Thickness(1),
            Child = grid,
            MinHeight = 54,
            Background = Brushes.Transparent,
            BorderBrush = Brushes.Transparent,
        };
        row.MouseEnter += (_, _) =>
        {
            row.SetResourceReference(Border.BackgroundProperty, "HoverFill");
            row.SetResourceReference(Border.BorderBrushProperty, "LineSoft");
            row.Effect = Ui.Shadow(16, 5, 0.12);
        };
        row.MouseLeave += (_, _) =>
        {
            row.Background = Brushes.Transparent;
            row.BorderBrush = Brushes.Transparent;
            row.Effect = null;
        };
        return row;
    }

    /* ---------------- 任务 ---------------- */
    private FrameworkElement BuildTasksTab()
    {
        var root = new StackPanel();
        _tasksHost = new StackPanel { Margin = new Thickness(8, 6, 8, 10) };
        _taskRows.Clear();
        _taskModRows.Clear();

        var all = new List<(string Id, string Title, double Percent, string Label, bool Mod)>();
        foreach (var task in App.Downloads.Values.ToList())
        {
            var percent = task.Total > 0 ? Math.Min(100, Math.Round(task.Done * 100.0 / task.Total)) : 0;
            all.Add((task.TaskId, task.Id, percent, task.Label, false));
        }
        foreach (var pair in App.ModInstalls.ToList())
        {
            var mod = pair.Value;
            all.Add((pair.Key, mod.Title, mod.Phase == "resolve" ? 0 : mod.Percent, ModLabel(mod), true));
        }

        if (all.Count == 0)
        {
            _tasksHost.Children.Add(Ui.EmptyState("没有正在进行的任务", "安装游戏或模组时，进度会显示在这里"));
        }
        else
        {
            foreach (var item in all)
            {
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(180) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                var title = Ui.Text(item.Title, 12.5, "Text", FontWeights.SemiBold);
                left.Children.Add(title);
                var label = Ui.Text(item.Label, 11, "Text3");
                label.Margin = new Thickness(0, 3, 0, 0);
                left.Children.Add(label);
                grid.Children.Add(left);

                var middle = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 12, 0) };
                var bar = Ui.Bar(false, 180);
                bar.Value = item.Percent;
                middle.Children.Add(bar);
                var percentText = Ui.Text($"{item.Percent:F0}%", 11, "Text3");
                percentText.HorizontalAlignment = HorizontalAlignment.Right;
                percentText.Margin = new Thickness(0, 4, 0, 0);
                middle.Children.Add(percentText);
                Grid.SetColumn(middle, 1);
                grid.Children.Add(middle);

                var cancel = Ui.Btn(item.Mod ? "等待" : "取消", null, BtnKind.Small, () =>
                {
                    if (item.Mod) return;
                    App.CancelDownloads(item.Id);
                    Shell.RefreshPage();
                });
                if (item.Mod) cancel.IsEnabled = false;
                Grid.SetColumn(cancel, 2);
                grid.Children.Add(cancel);

                var row = new Border
                {
                    CornerRadius = new CornerRadius(12),
                    Padding = new Thickness(12, 10, 12, 10),
                    Margin = new Thickness(0, 0, 0, 3),
                    BorderThickness = new Thickness(1),
                    Child = grid,
                    Background = Brushes.Transparent,
                    BorderBrush = Brushes.Transparent,
                };
                if (!item.Mod) _taskRows[item.Id] = (bar, label, percentText);
                else _taskModRows[item.Id] = (bar, label, percentText);
                _tasksHost.Children.Add(row);
            }
        }

        var card = Ui.Card(_tasksHost);
        root.Children.Add(card);
        var note = Ui.Text("关闭启动器后下载会暂停；下次启动时会自动从断点继续（资源与依赖库均使用 .part 断点续传）。", 11.5, "Text3", null, true);
        note.Margin = new Thickness(4, 10, 4, 0);
        root.Children.Add(note);
        return root;
    }

    /* ---------------- 进度更新 ---------------- */
    public override void OnTaskChanged(string taskId)
    {
        // 游戏列表中的“安装中”行
        if (App.Downloads.TryGetValue(taskId, out var gameTask))
        {
            var versionId = gameTask.TaskId.Split('#')[0];
            if (_gameRows.TryGetValue(versionId, out var gameRow))
            {
                var percent = gameTask.Total > 0 ? Math.Min(100, Math.Round(gameTask.Done * 100.0 / gameTask.Total)) : 0;
                gameRow.Bar.Value = percent;
                gameRow.Label.Text = InstallLabel(gameTask, percent);
            }
            else if (App.DownloadTab == "game" && _gameTaskSeen.Add(taskId))
            {
                Shell.RefreshPage();
            }
        }
        else if (App.DownloadTab == "game" && _gameTaskSeen.Remove(taskId) && _gameRows.Count > 0)
        {
            Shell.RefreshPage();
        }

        foreach (var task in App.Downloads.Values.ToList())
        {
            if (!_taskRows.TryGetValue(task.TaskId, out var row)) continue;
            var percent = task.Total > 0 ? Math.Min(100, Math.Round(task.Done * 100.0 / task.Total)) : 0;
            row.Bar.Value = percent;
            row.Label.Text = task.Label;
            row.Percent.Text = $"{percent:F0}%";
        }
        if (App.DownloadTab != "tasks") return;
        var tracked = App.Downloads.ContainsKey(taskId);
        if (tracked && !_taskRows.ContainsKey(taskId)) Shell.RefreshPage();
        if (!tracked) Shell.RefreshPage();
    }

    private static string ModLabel(ModInstallTask task) => task.Phase == "resolve"
        ? (task.IsDependency ? "正在准备前置…" : "解析前置…")
        : (task.IsDependency ? $"前置安装中 {task.Percent}%" : $"安装中 {task.Percent}%");

    public override void OnModChanged(string projectId)
    {
        if (_modRows.TryGetValue(projectId, out var row) && App.ModInstalls.TryGetValue(projectId, out var task))
        {
            row.Bar.Value = task.Phase == "resolve" ? 5 : task.Percent;
            row.Label.Text = ModLabel(task);
        }

        // 任务页里的模组任务行
        if (_taskModRows.TryGetValue(projectId, out var taskRow))
        {
            if (App.ModInstalls.TryGetValue(projectId, out var current))
            {
                taskRow.Bar.Value = current.Phase == "resolve" ? 0 : current.Percent;
                taskRow.Label.Text = ModLabel(current);
                taskRow.Percent.Text = $"{taskRow.Bar.Value:F0}%";
            }
            else
            {
                _taskModRows.Remove(projectId);
                if (App.DownloadTab == "tasks") Shell.RefreshPage();
            }
            return;
        }
        if (App.DownloadTab == "tasks" && App.ModInstalls.ContainsKey(projectId)) Shell.RefreshPage();
    }
}
