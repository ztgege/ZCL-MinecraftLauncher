using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ZCL.Services;
using ZCL.UI;

namespace ZCL.Pages;

public sealed class MorePage : PageBase
{
    public MorePage(MainWindow shell) : base(shell) { }

    public override FrameworkElement Build()
    {
        var root = new StackPanel { MaxWidth = 1180, HorizontalAlignment = HorizontalAlignment.Left };
        root.Children.Add(Ui.PageTitle("更多"));
        root.Children.Add(new Border { Height = 16 });

        var grid = new Grid();
        var left = new StackPanel();
        left.Children.Add(ActionCard());
        var right = new StackPanel();
        right.Children.Add(AboutCard());

        if (Shell.Narrow)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.Children.Add(left);
            right.Margin = new Thickness(0, 16, 0, 0);
            Grid.SetRow(right, 1);
            grid.Children.Add(right);
        }
        else
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(320) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.Children.Add(left);
            right.Margin = new Thickness(18, 0, 0, 0);
            Grid.SetColumn(right, 1);
            grid.Children.Add(right);
        }

        root.Children.Add(grid);
        return root;
    }

    private FrameworkElement ActionCard()
    {
        var head = Ui.HStack(7, Ui.Icon("settings", 14, "AccentStrong"), Ui.Text("快捷操作", 13, "Text", FontWeights.SemiBold));
        head.Margin = new Thickness(16, 14, 16, 8);
        var stack = Ui.VStack(0, head);
        stack.Children.Add(ActionRow("folder", "打开 .minecraft", "查看版本、资源与存档目录", () => OpenDir(App.Store.GameDir)));
        stack.Children.Add(ActionRow("log", "查看启动器日志", "崩溃或启动失败时提供排查信息", () =>
        {
            var file = Path.Combine(AppPaths.RuntimeDir, "logs", "launcher.log");
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                if (!File.Exists(file)) File.WriteAllText(file, "");
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file) { UseShellExecute = true });
            }
            catch (Exception err)
            {
                Shell.Toast(err.Message, "error");
            }
        }));
        stack.Children.Add(ActionRow("settings", "打开配置文件", "查看 settings.json 原始内容", () =>
        {
            try
            {
                if (!File.Exists(AppPaths.SettingsFile)) App.Store.Save();
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(AppPaths.SettingsFile) { UseShellExecute = true });
            }
            catch (Exception err)
            {
                Shell.Toast(err.Message, "error");
            }
        }));
        stack.Children.Add(ActionRow("trash", "清空图标缓存", "重新从网络加载模组与资源图标", () =>
        {
            try
            {
                var dir = Path.Combine(AppPaths.CacheDir, "icons");
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
                Shell.Toast("图标缓存已清空");
            }
            catch (Exception err)
            {
                Shell.Toast(err.Message, "error");
            }
        }));
        stack.Children.Add(new Border { Height = 8 });
        stack.Children.Add(Ui.Text("2.1 新功能", 11, "Text4"));
        stack.Children.Add(new Border { Height = 4 });
        stack.Children.Add(ActionRow("download", "导入整合包", "支持 CurseForge / Modrinth 的 zip 或 mrpack", ImportModpack));
        stack.Children.Add(ActionRow("check", "完整性诊断", "检查当前版本 jar、依赖、资源是否齐全，缺失则自动修复", () =>
        {
            if (string.IsNullOrEmpty(App.Settings.selectedVersion))
            {
                Shell.Toast("请先在启动页选一个版本", "warn");
                return;
            }
            _ = RunDiagnoseRepairAsync(App.Settings.selectedVersion);
        }));
        stack.Children.Add(ActionRow("refresh", "检查启动器更新", "查询 GitHub Releases 并在新版本时提示覆盖安装", CheckUpdateNow));
        stack.Children.Add(new Border { Height = 8 });
        return Ui.Card(stack);
    }

    private async void ImportModpack()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择整合包文件",
            Filter = "整合包文件|*.zip;*.mrpack|所有文件|*.*",
        };
        if (dialog.ShowDialog(Shell) != true) return;
        Shell.Toast("正在解压整合包…");
        await App.ImportModpackAsync(dialog.FileName, line => Shell.Dispatcher.Invoke(() => Shell?.Toast(line)));
        Shell.Toast("整合包已导入，可在启动页选择新版本开始游戏");
    }

    private async Task RunDiagnoseRepairAsync(string versionId)
    {
        Shell.Toast("正在诊断完整性…");
        var done = await App.RunIntegrityRepairAsync(versionId);
        Shell.Toast($"修复完成，共 {done} 个文件", done == 0 ? "warn" : "");
    }

    private async void CheckUpdateNow()
    {
        Shell.Toast("正在查询更新…");
        try
        {
            var info = await App.CheckUpdateNowAsync();
            if (!string.IsNullOrEmpty(info.Error))
            {
                Shell.Toast($"更新检查失败：{info.Error}", "error");
                return;
            }
            if (info.Available)
            {
                var body = Ui.VStack(8,
                    Ui.Text($"发现新版本：{info.LatestVersion}", 13, "Text", FontWeights.SemiBold),
                    Ui.Text($"当前版本：{info.CurrentVersion}", 12, "Text3"),
                    Ui.Text("要现在下载安装吗？下载完成后需要重启启动器。", 12, "Text2", null, true));
                var modal = Shell.ShowModal("启动器更新", "check", body, 430,
                    ("取消", false, Shell.CloseModal),
                    ("下载并安装", true, async () =>
                    {
                        Shell.CloseModal();
                        Shell.Toast("正在下载新版本…");
                        var ok = await App.ApplyUpdateAsync(info);
                        if (ok)
                            Shell.Toast("更新已下载到 cache/update，请关闭启动器并运行 apply_update.bat", "warn");
                        else
                            Shell.Toast("更新下载失败", "error");
                    }));
                _ = modal;
            }
            else
            {
                Shell.Toast($"已是最新版本：{info.CurrentVersion}");
            }
        }
        catch (Exception err)
        {
            Shell.Toast(err.Message, "error");
        }
    }

    private FrameworkElement ActionRow(string icon, string title, string desc, Action onClick)
    {
        var iconBox = new Border
        {
            Width = 32,
            Height = 32,
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            Child = Ui.Icon(icon, 15, "AccentStrong"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        iconBox.SetResourceReference(Border.BackgroundProperty, "AccentSoft");
        iconBox.SetResourceReference(Border.BorderBrushProperty, "AccentBorderSoft");

        var text = Ui.VStack(2, Ui.Text(title, 12.5, "Text", FontWeights.SemiBold), Ui.Text(desc, 11, "Text3"));
        text.Margin = new Thickness(11, 0, 0, 0);
        text.VerticalAlignment = VerticalAlignment.Center;

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(iconBox);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var row = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 9, 12, 9),
            Margin = new Thickness(8, 0, 8, 3),
            Child = grid,
            Background = Brushes.Transparent,
            Cursor = System.Windows.Input.Cursors.Hand,
        };
        row.MouseEnter += (_, _) => row.SetResourceReference(Border.BackgroundProperty, "HoverFill");
        row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
        row.MouseLeftButtonUp += (_, _) => onClick();
        return row;
    }

    private FrameworkElement AboutCard()
    {
        var logo = new Border
        {
            Width = 46,
            Height = 46,
            CornerRadius = new CornerRadius(14),
            Background = (Brush)Application.Current.Resources["LogoTile"],
            Child = new TextBlock
            {
                Text = "Z",
                Foreground = Brushes.White,
                FontSize = 22,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        var title = Ui.Text("ZCL", 20, "Text", FontWeights.Bold);
        var version = Ui.Text($"{UpdateService.CurrentVersion} · WPF 重制版", 11.5, "Text3");
        var titleStack = Ui.VStack(2, title, version);
        titleStack.Margin = new Thickness(14, 0, 0, 0);
        titleStack.VerticalAlignment = VerticalAlignment.Center;

        var head = Ui.HStack(0, logo, titleStack);
        head.Margin = new Thickness(18, 18, 18, 12);

        var body = new StackPanel { Margin = new Thickness(18, 0, 18, 18) };
        body.Children.Add(Ui.Text("一个轻量的 Minecraft 启动器：支持 Mojang 官方源与 BMCLAPI 镜像下载、Forge / Fabric 加载器安装、版本隔离、资源与模组管理、Modrinth 模组搜索安装、Java 自动检测与运行时下载。", 12.5, "Text2", null, true));
        body.Children.Add(Gap(12));
        body.Children.Add(Ui.Text("版本隔离", 12.5, "Text", FontWeights.SemiBold));
        body.Children.Add(Ui.Text("每个版本使用独立的 gameDir（versions/<版本>/），存档、资源包、模组互不影响；原版资源与依赖库共用根目录，不重复下载。", 12, "Text3", null, true));
        body.Children.Add(Gap(12));
        body.Children.Add(Ui.Text("便携化", 12.5, "Text", FontWeights.SemiBold));
        body.Children.Add(Ui.Text("配置文件、缓存与 .minecraft 都保存在启动器运行目录，复制整个文件夹即可带走全部数据。", 12, "Text3", null, true));
        body.Children.Add(Gap(14));

        var credits = new Border
        {
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 10, 12, 10),
            Child = Ui.Text("数据来源：Mojang API、BMCLAPI、Modrinth、Fabric Meta、MinecraftForge。本启动器与 Mojang / Microsoft 无关联。", 11.5, "Text3", null, true),
        };
        credits.SetResourceReference(Border.BackgroundProperty, "InputBg");
        credits.SetResourceReference(Border.BorderBrushProperty, "LineSoft");
        body.Children.Add(credits);

        var stack = Ui.VStack(0, head, body);
        return Ui.Card(stack);
    }

    private static Border Gap(double height) => new() { Height = height };

    private void OpenDir(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dir) { UseShellExecute = true });
        }
        catch (Exception err)
        {
            Shell.Toast(err.Message, "error");
        }
    }
}
