using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using ZCL.Services;
using ZCL.UI;

namespace ZCL.Pages;

public sealed class VersionSettingsPage : PageBase
{
    private readonly VersionSettingsState _state;
    private StackPanel _listHost = new();
    private string _listKind = "resourcepacks";
    private int _rendered;
    private Border? _sentinel;
    private const int BatchSize = 30;

    public VersionSettingsPage(MainWindow shell) : base(shell)
    {
        _state = App.VersionSettings ?? new VersionSettingsState();
    }

    private void FillResourceList()
    {
        _listHost.Children.Clear();
        _sentinel = null;
        _rendered = 0;
        if (_state.Loading)
        {
            _listHost.Children.Add(Ui.EmptyState("正在读取…"));
            return;
        }
        if (_state.Items.Count == 0)
        {
            var (big, sub) = _listKind switch
            {
                "mods" => ("还没有安装模组", "点击“导入”选择 .jar 模组文件"),
                "saves" => ("还没有存档地图", "点击“导入”选择存档文件夹"),
                _ => ("还没有资源包", "点击“导入”选择 .zip 资源包"),
            };
            _listHost.Children.Add(Ui.EmptyState(big, sub));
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
        var end = Math.Min(_state.Items.Count, _rendered + BatchSize);
        for (var index = _rendered; index < end; index++)
        {
            _listHost.Children.Add(BuildRow(_listKind, _state.Items[index]));
        }
        _rendered = end;
        if (_rendered >= _state.Items.Count) return;

        var more = Ui.Btn($"加载更多（还剩 {_state.Items.Count - _rendered} 个）", "down", BtnKind.Small, () =>
        {
            if (_sentinel == null) return;
            RenderNextBatch();
        });
        var hint = Ui.Text($"已显示 {_rendered} / {_state.Items.Count}", 11, "Text4");
        hint.Margin = new Thickness(0, 0, 10, 0);
        var row = Ui.HStack(0, hint, more);
        row.HorizontalAlignment = HorizontalAlignment.Center;
        _sentinel = new Border { Padding = new Thickness(8, 8, 8, 10), Child = row };
        _listHost.Children.Add(_sentinel);
    }

    public override void OnScrolled(double offset, double extent, double viewport)
    {
        if (_sentinel == null) return;
        if (extent - offset - viewport < 420) RenderNextBatch();
    }

    public override FrameworkElement Build()
    {
        var root = new StackPanel { MaxWidth = 1180, HorizontalAlignment = HorizontalAlignment.Left };
        var version = App.Versions.FirstOrDefault(v => v.Id == _state.Id);
        var kinds = new List<(string Key, string Label)> { ("resourcepacks", "资源包"), ("saves", "地图") };
        if (_state.HasLoader) kinds.Add(("mods", "模组"));
        var kind = kinds.Any(k => k.Key == _state.Kind) ? _state.Kind : "resourcepacks";

        var headLeft = new Grid { VerticalAlignment = VerticalAlignment.Center };
        headLeft.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headLeft.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headLeft.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var back = Ui.Btn("← 返回", null, BtnKind.Normal, () =>
        {
            App.VersionSettings = null;
            Shell.Navigate("versions");
        });
        back.Margin = new Thickness(0, 0, 10, 0);
        headLeft.Children.Add(back);

        var title = Ui.PageTitle($"{_state.Id} 设置");
        title.Margin = new Thickness(0, 0, 10, 0);
        Grid.SetColumn(title, 1);
        headLeft.Children.Add(title);

        var tags = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (version != null)
        {
            if (!string.IsNullOrEmpty(version.Loader))
            {
                var loader = Ui.Tag($"{version.Loader}{(string.IsNullOrEmpty(version.LoaderVersion) ? "" : " " + version.LoaderVersion)}");
                loader.Margin = new Thickness(0, 0, 6, 0);
                tags.Children.Add(loader);
            }
            tags.Children.Add(Ui.Tag(version.TypeLabel, version.Type == "release" ? "green" : "blue"));
        }
        Grid.SetColumn(tags, 2);
        headLeft.Children.Add(tags);

        var actions = new StackPanel { Orientation = Orientation.Horizontal };

        var openBtn = Ui.Btn("打开文件夹", "folder", BtnKind.Normal, () =>
        {
            try
            {
                var dir = ResourceService.KindDir(VersionService.VersionDir(App.Store.GameDir, _state.Id), kind);
                Directory.CreateDirectory(dir);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dir) { UseShellExecute = true });
            }
            catch (Exception err)
            {
                Shell.Toast(err.Message, "error");
            }
        });
        openBtn.Margin = new Thickness(0, 0, 10, 0);
        actions.Children.Add(openBtn);

        var refresh = Ui.Btn("刷新", "refresh", BtnKind.Normal, () => _ = LoadResourcesAsync(_state, Shell));
        refresh.Margin = new Thickness(0, 0, 10, 0);
        actions.Children.Add(refresh);

        if (kind == "mods")
        {
            var modsBtn = Ui.Btn("下载模组", "download", BtnKind.Normal, () => GoModDownload(_state.Id));
            modsBtn.Margin = new Thickness(0, 0, 10, 0);
            actions.Children.Add(modsBtn);
        }
        var import = Ui.Btn("导入", "plus", BtnKind.Primary, () => Import(kind));
        actions.Children.Add(import);

        if (Shell.Narrow)
        {
            headLeft.Margin = new Thickness(4, 0, 4, 0);
            actions.Margin = new Thickness(4, 10, 4, 18);
            root.Children.Add(headLeft);
            root.Children.Add(actions);
        }
        else
        {
            var header = new Grid { Margin = new Thickness(4, 0, 4, 18) };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.Children.Add(headLeft);
            Grid.SetColumn(actions, 1);
            header.Children.Add(actions);
            root.Children.Add(header);
        }

        var cardBody = new StackPanel();
        var chips = new WrapPanel { Margin = new Thickness(16, 12, 16, 4) };
        foreach (var (key, label) in kinds)
        {
            var chip = Ui.Chip(label, key == kind, () =>
            {
                _state.Kind = key;
                _state.Items.Clear();
                _state.Loading = true;
                Shell.RefreshPage();
                _ = LoadResourcesAsync(_state, Shell);
            });
            chip.Margin = new Thickness(0, 0, 10, 6);
            chips.Children.Add(chip);
        }
        var count = Ui.Text($"共 {_state.Items.Count} 项", 11.5, "Text3");
        var filterGrid = new Grid { Margin = new Thickness(16, 12, 16, 4) };
        filterGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        filterGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        filterGrid.Children.Add(chips);
        Grid.SetColumn(count, 1);
        count.VerticalAlignment = VerticalAlignment.Center;
        filterGrid.Children.Add(count);
        cardBody.Children.Add(filterGrid);

        _listKind = kind;
        _listHost = new StackPanel { Margin = new Thickness(8, 6, 8, 10) };
        cardBody.Children.Add(_listHost);
        FillResourceList();

        /* 2.1：模组批量操作栏（只有 kind=="mods" 时显示） */
        if (kind == "mods")
        {
            var batchGrid = new Grid { Margin = new Thickness(16, 4, 16, 12) };
            batchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            batchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            batchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            batchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            batchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            batchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var selectAll = new CheckBox
            {
                Content = Ui.Text("全选", 12, "Text2"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0),
            };
            selectAll.Checked += (_, _) => _state.Items.ForEach(i => i.IsSelected = true);
            selectAll.Unchecked += (_, _) => _state.Items.ForEach(i => i.IsSelected = false);
            batchGrid.Children.Add(selectAll);

            var enableAll = Ui.Btn("批量启用", "check", BtnKind.Small, async () =>
            {
                var selected = _state.Items.Where(i => i.IsSelected && i.Disabled).ToList();
                if (selected.Count == 0) { Shell.Toast("没有选中已禁用的模组"); return; }
                var dir = VersionService.VersionDir(App.Store.GameDir, _state.Id);
                await Task.Run(() => selected.ForEach(i => ResourceService.Toggle(dir, kind, i.Name)));
                Shell.Toast($"已启用 {selected.Count} 个模组");
                await LoadResourcesAsync(_state, Shell);
            });
            enableAll.Margin = new Thickness(0, 0, 8, 0);
            Grid.SetColumn(enableAll, 1);
            batchGrid.Children.Add(enableAll);

            var disableAll = Ui.Btn("批量禁用", "ban", BtnKind.Small, async () =>
            {
                var selected = _state.Items.Where(i => i.IsSelected && !i.Disabled).ToList();
                if (selected.Count == 0) { Shell.Toast("没有选中已启用的模组"); return; }
                var dir = VersionService.VersionDir(App.Store.GameDir, _state.Id);
                await Task.Run(() => selected.ForEach(i => ResourceService.Toggle(dir, kind, i.Name)));
                Shell.Toast($"已禁用 {selected.Count} 个模组");
                await LoadResourcesAsync(_state, Shell);
            });
            disableAll.Margin = new Thickness(0, 0, 8, 0);
            Grid.SetColumn(disableAll, 2);
            batchGrid.Children.Add(disableAll);

            var updateAll = Ui.Btn("检查更新", "refresh", BtnKind.Small, () => _ = CheckAndUpdateModsAsync());
            updateAll.Margin = new Thickness(0, 0, 8, 0);
            Grid.SetColumn(updateAll, 3);
            batchGrid.Children.Add(updateAll);

            var deleteAll = Ui.Btn("批量删除", "trash", BtnKind.Small, () =>
            {
                var selected = _state.Items.Where(i => i.IsSelected).ToList();
                if (selected.Count == 0) { Shell.Toast("先勾选要删除的模组"); return; }
                Shell.Confirm("批量删除", $"确定要删除选中的 {selected.Count} 个模组吗？该操作无法恢复。", "删除", true, async () =>
                {
                    var dir = VersionService.VersionDir(App.Store.GameDir, _state.Id);
                    await Task.Run(() => selected.ForEach(i => ResourceService.Remove(dir, kind, i.Name)));
                    Shell.Toast($"已删除 {selected.Count} 个模组");
                    await LoadResourcesAsync(_state, Shell);
                });
            });
            Grid.SetColumn(deleteAll, 5);
            batchGrid.Children.Add(deleteAll);

            cardBody.Children.Add(batchGrid);
        }

        root.Children.Add(Ui.Card(cardBody));

        var noteText = (_state.HasLoader
                           ? "禁用的资源包 / 模组会加上 .disabled 后缀，启用时自动恢复。"
                           : "当前版本没有安装模组加载器，安装 Forge 或 Fabric 后才会出现模组管理。") +
                       $"各版本资源相互隔离：存档、资源包、模组存放在版本自己的文件夹（versions/{_state.Id}/）中，互不影响。";
        var note = Ui.Text(noteText, 12, "Text3", null, true);
        note.LineHeight = 22;
        note.Margin = new Thickness(4, 10, 4, 0);
        root.Children.Add(note);
        return root;
    }

    private Border BuildRow(string kind, ResourceItem item)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        /* 2.1：批量选择 checkbox */
        if (kind == "mods")
        {
            var cb = new CheckBox
            {
                VerticalAlignment = VerticalAlignment.Center,
                IsChecked = item.IsSelected,
                Margin = new Thickness(2, 0, 6, 0),
            };
            cb.Checked += (_, _) => item.IsSelected = true;
            cb.Unchecked += (_, _) => item.IsSelected = false;
            grid.Children.Add(cb);
        }

        if (item.Icon != null)
        {
            var image = new Image { Source = item.Icon, Stretch = Stretch.UniformToFill, Width = 34, Height = 34 };
            Border b;
            if (kind == "mods" && item.IsSelected)
            {
                b = new Border
                {
                    Width = 36, Height = 36,
                    CornerRadius = new CornerRadius(11),
                    BorderThickness = new Thickness(2),
                    BorderBrush = Ui.B("AccentStrong"),
                    ClipToBounds = true,
                    Child = image,
                };
            }
            else
            {
                b = new Border { CornerRadius = new CornerRadius(10), ClipToBounds = true, Child = image };
            }
            Grid.SetColumn(b, kind == "mods" ? 1 : 0);
            grid.Children.Add(b);
        }
        else
        {
            var box = new Border
            {
                Width = 32, Height = 32,
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Child = Ui.Icon(kind == "saves" ? "layers" : "folder", 15, "AccentStrong"),
            };
            box.SetResourceReference(Border.BackgroundProperty, "AccentSoft");
            box.SetResourceReference(Border.BorderBrushProperty, "AccentBorderSoft");
            Grid.SetColumn(box, kind == "mods" ? 1 : 0);
            grid.Children.Add(box);
        }

        var main = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var nameRow = new StackPanel { Orientation = Orientation.Horizontal };
        nameRow.Children.Add(Ui.Text(item.Label, 13, "Text", FontWeights.SemiBold));
        if (item.Disabled)
        {
            var disabled = Ui.Tag("已禁用", "gray");
            disabled.Margin = new Thickness(8, 0, 0, 0);
            nameRow.Children.Add(disabled);
        }
        main.Children.Add(nameRow);
        var sub = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        var size = Ui.Text(Fmt.Size(item.Size), 11, "Text3");
        size.Margin = new Thickness(0, 0, 10, 0);
        sub.Children.Add(size);
        sub.Children.Add(Ui.Text(Fmt.Time(item.MTime), 11, "Text3"));
        if (kind == "mods" && !string.IsNullOrEmpty(item.CurrentVersionId))
        {
            var ver = Ui.Text($"v{item.CurrentVersionId}", 11, "Text3");
            ver.Margin = new Thickness(10, 0, 0, 0);
            sub.Children.Add(ver);
        }
        main.Children.Add(sub);
        Grid.SetColumn(main, kind == "mods" ? 2 : 1);
        grid.Children.Add(main);

        var side = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (kind != "saves")
        {
            var toggle = Ui.Btn(item.Disabled ? "启用" : "禁用", null, BtnKind.Small, async () =>
            {
                try
                {
                    var dir = VersionService.VersionDir(App.Store.GameDir, _state.Id);
                    await Task.Run(() => ResourceService.Toggle(dir, kind, item.Name));
                    await LoadResourcesAsync(_state, Shell);
                }
                catch (Exception err)
                {
                    Shell.Toast(err.Message, "error");
                }
            });
            toggle.Margin = new Thickness(0, 0, 8, 0);
            side.Children.Add(toggle);
        }
        var delete = Ui.Btn("", "trash", BtnKind.Danger, () =>
        {
            Shell.Confirm("删除文件", $"确定要删除 {item.Name} 吗？该操作无法恢复。", "删除", true, async () =>
            {
                var dir = VersionService.VersionDir(App.Store.GameDir, _state.Id);
                await Task.Run(() => ResourceService.Remove(dir, kind, item.Name));
                Shell.Toast("已删除");
                await LoadResourcesAsync(_state, Shell);
            });
        });
        delete.Padding = new Thickness(9, 0, 9, 0);
        side.Children.Add(delete);
        Grid.SetColumn(side, kind == "mods" ? 3 : 2);
        grid.Children.Add(side);

        var row = new Border
        {
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, 0, 0, 3),
            BorderThickness = new Thickness(1),
            Child = grid,
            MinHeight = 50,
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

    private void Import(string kind)
    {
        var dir = VersionService.VersionDir(App.Store.GameDir, _state.Id);
        IEnumerable<string>? paths = null;
        if (kind == "saves")
        {
            var dialog = new OpenFolderDialog { Title = "导入地图文件夹", Multiselect = true };
            if (dialog.ShowDialog(Shell) == true) paths = dialog.FolderNames;
        }
        else
        {
            var dialog = new OpenFileDialog
            {
                Title = kind == "mods" ? "导入模组文件" : "导入资源包",
                Multiselect = true,
                Filter = kind == "mods" ? "模组文件|*.jar" : "资源包|*.zip",
            };
            if (dialog.ShowDialog(Shell) == true) paths = dialog.FileNames;
        }
        if (paths == null) return;

        try
        {
            var count = ResourceService.ImportFiles(dir, kind, paths);
            if (count > 0) Shell.Toast($"已导入 {count} 项");
            _ = LoadResourcesAsync(_state, Shell);
        }
        catch (Exception err)
        {
            Shell.Toast(err.Message, "error");
        }
    }

    private void GoModDownload(string versionId)
    {
        var version = App.Versions.FirstOrDefault(v => v.Id == versionId);
        App.Mods.VersionId = versionId;
        App.Mods.McVersion = version?.InheritsFrom != null && version.InheritsFrom != "" ? version.InheritsFrom : versionId;
        App.Mods.Loader = ModrinthService.LoaderKey(version?.Loader);
        App.Mods.Query = "";
        App.Mods.Page = 0;
        App.Mods.Hits.Clear();
        App.Mods.Total = 0;
        App.Mods.Error = "";
        App.DownloadTab = "mod";
        Shell.Navigate("download");
    }

    public static async Task LoadResourcesAsync(VersionSettingsState state, MainWindow shell)
    {
        state.Loading = true;
        try
        {
            var dir = VersionService.VersionDir(App.Store.GameDir, state.Id);
            var kind = state.Kind;
            state.Items = await Task.Run(() => ResourceService.List(dir, kind));
        }
        catch (Exception err)
        {
            shell.Toast($"读取失败：{err.Message}", "error");
            state.Items = new List<ResourceItem>();
        }
        state.Loading = false;
        if (App.Page == "version-settings") shell.RefreshPage();
    }

    /* 2.1：模组真更新 — 扫 Modrinth 拿最新 release，下载覆盖 jar（保留 config） */
    private async Task CheckAndUpdateModsAsync()
    {
        var version = App.Versions.FirstOrDefault(v => v.Id == _state.Id);
        if (version == null) { Shell.Toast("版本不存在"); return; }
        var mcVersion = version.InheritsFrom != null && version.InheritsFrom != "" ? version.InheritsFrom : version.Id;
        var loader = ModrinthService.LoaderKey(version.Loader);

        var upgradable = new List<ResourceItem>();
        Shell.Toast("正在查询模组更新…");
        foreach (var mod in _state.Items.Where(i => !i.Disabled && !string.IsNullOrEmpty(i.ProjectId)).Take(15))
        {
            try
            {
                var latest = await App.Modrinth.GetLatestVersionAsync(mod.ProjectId, mcVersion, loader);
                if (!string.IsNullOrEmpty(latest) && latest != mod.CurrentVersionId)
                {
                    mod.LatestVersionId = latest;
                    upgradable.Add(mod);
                }
            }
            catch { /* 忽略单个模组查询失败 */ }
        }

        if (upgradable.Count == 0)
        {
            Shell.Toast("所有模组已是最新版本");
            return;
        }

        Shell.Confirm($"{upgradable.Count} 个模组有更新",
            string.Join("\n", upgradable.Select(m => $"• {m.Label}（{m.CurrentVersionId} → {m.LatestVersionId}）")),
            "全部更新", false, async () =>
        {
            var dir = VersionService.VersionDir(App.Store.GameDir, _state.Id);
            var modsDir = ResourceService.KindDir(dir, "mods");
            Directory.CreateDirectory(modsDir);
            var done = 0;
            foreach (var mod in upgradable)
            {
                try
                {
                    Shell.Toast($"更新 {mod.Label}…");
                    var files = await App.Modrinth.GetVersionFilesAsync(mod.ProjectId, mod.LatestVersionId, loader);
                    var targetFile = files.FirstOrDefault();
                    if (targetFile == null) continue;
                    var url = targetFile.Urls.FirstOrDefault() ?? "";
                    if (string.IsNullOrEmpty(url)) continue;
                    var dest = Path.Combine(modsDir, targetFile.FileName);
                    // 先删旧 jar（同名覆盖也行，但先删更干净）
                    if (File.Exists(dest)) try { File.Delete(dest); } catch { }
                    await Net.DownloadFileAsync(new[] { url }, dest, CancellationToken.None);
                    done++;
                }
                catch (Exception err) { Shell.Toast($"{mod.Label} 更新失败：{err.Message}", "error"); }
            }
            Shell.Toast($"已更新 {done} 个模组");
            await LoadResourcesAsync(_state, Shell);
        });
    }
}
