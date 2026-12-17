using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using ZCL.Services;
using ZCL.UI;

namespace ZCL.Pages;

public sealed class HomePage : PageBase
{
    public HomePage(MainWindow shell) : base(shell) { }

    public override FrameworkElement Build()
    {
        var root = new Grid { MaxWidth = 1180, HorizontalAlignment = HorizontalAlignment.Left };
        var narrow = Shell.Narrow;

        var left = new StackPanel();
        left.Children.Add(BuildHero());
        left.Children.Add(BuildRecentBar());
        left.Children.Add(BuildQuick());

        var right = new StackPanel();
        right.Children.Add(BuildNoticeCard());
        var status = BuildStatusCard();
        status.Margin = new Thickness(0, 16, 0, 0);
        right.Children.Add(status);

        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        root.Children.Add(left);

        if (narrow)
        {
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            right.Margin = new Thickness(0, 16, 0, 0);
            Grid.SetRow(right, 1);
            root.Children.Add(right);
        }
        else
        {
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(296) });
            right.Width = 296;
            right.Margin = new Thickness(18, 0, 0, 0);
            Grid.SetColumn(right, 1);
            root.Children.Add(right);
        }
        return root;
    }

    /* ---------------- 英雄卡 ---------------- */
    private Border BuildHero()
    {
        var version = App.SelectedVersion;
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var icon = Ui.McIcon(version != null && version.Loader != "", 78);
        icon.VerticalAlignment = VerticalAlignment.Center;
        if (version == null) icon.Opacity = 0.45;
        grid.Children.Add(icon);

        var info = new StackPanel { Margin = new Thickness(16, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
        if (version == null)
        {
            info.Children.Add(Ui.Text("还没有安装游戏", 16, "Text", FontWeights.Bold));
            info.Children.Add(BuildTags(new[] { ("等待安装", "gray") }));
            var desc = Ui.Text("前往“下载”页面选择任意 Minecraft 版本，安装完成后即可在这里一键启动。", 11.5, "Text3", null, true);
            desc.Margin = new Thickness(0, 8, 0, 0);
            info.Children.Add(desc);
        }
        else
        {
            var name = Ui.Text(version.Id, 21, "Text", FontWeights.Bold);
            name.TextWrapping = TextWrapping.Wrap;
            name.MaxWidth = 460;
            info.Children.Add(name);

            var tags = new List<(string, string)>();
            if (!string.IsNullOrEmpty(version.Loader))
                tags.Add(($"{version.Loader}{(string.IsNullOrEmpty(version.LoaderVersion) ? "" : " " + version.LoaderVersion)}", ""));
            tags.Add((version.TypeLabel, version.Type == "release" ? "green" : "blue"));
            tags.Add(($"Java {version.JavaMajor}+", "gray"));
            if (!version.JarExists) tags.Add(("缺少核心文件", "red"));
            info.Children.Add(BuildTags(tags));

            info.Children.Add(new Border { Height = 6 });
            var meta = new StackPanel();
            meta.Children.Add(BuildMetaLine("上次游玩：", Fmt.Time(version.LastPlayed)));
            meta.Children.Add(BuildMetaLine("游戏目录：", App.Store.GameDir));
            info.Children.Add(meta);
        }
        Grid.SetColumn(info, 1);
        grid.Children.Add(info);

        var runningCurrent = App.Running && version != null && App.RunningVersion == version.Id;
        var right = new StackPanel
        {
            Width = 182,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var launch = BuildLaunchButton(version, runningCurrent);
        right.Children.Add(launch);
        var hint = Ui.Text(version == null
                ? "支持离线与微软账户"
                : runningCurrent
                    ? "游戏正在运行"
                    : $"内存 {App.Settings.memoryMax} MB",
            11, "Text3");
        hint.HorizontalAlignment = HorizontalAlignment.Center;
        hint.Margin = new Thickness(0, 10, 0, 0);
        right.Children.Add(hint);

        Grid.SetColumn(right, 2);
        grid.Children.Add(right);

        var card = Ui.Card(grid, 18);
        card.MinHeight = 126;
        return card;
    }

    private Border BuildLaunchButton(VersionSummary? version, bool runningCurrent)
    {
        var running = App.Running;
        var label = version == null ? "下载游戏" : runningCurrent ? "结束游戏" : "启动游戏";
        var iconName = version == null ? "download" : runningCurrent ? "stop" : "play";
        var text = Ui.Text(label, 19, "Text", FontWeights.SemiBold);
        text.Foreground = Brushes.White;
        var icon = Icons.Create(iconName, 17, Brushes.White);
        var content = Ui.HStack(9, icon, text);
        content.HorizontalAlignment = HorizontalAlignment.Center;
        content.VerticalAlignment = VerticalAlignment.Center;

        var border = new Border
        {
            Height = 60,
            CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x59, 0xFF, 0xFF, 0xFF)),
            Background = (Brush)Application.Current.Resources[
                runningCurrent ? "LaunchGradientRunning" : "LaunchGradient"],
            Child = content,
            Cursor = System.Windows.Input.Cursors.Hand,
            Effect = new DropShadowEffect
            {
                BlurRadius = 26,
                ShadowDepth = 10,
                Opacity = runningCurrent ? 0.3 : 0.36,
                Color = runningCurrent ? Color.FromRgb(90, 70, 80) : Ui.AccentStrongColor,
                Direction = 270,
            },
        };
        border.MouseLeftButtonUp += (_, _) =>
        {
            if (version == null)
            {
                Shell.Navigate("download");
                return;
            }
            if (runningCurrent) App.Launch.Stop();
            else _ = App.LaunchAsync(version.Id);
        };
        _ = running;
        return border;
    }

    private static FrameworkElement BuildMetaLine(string label, string value)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 1) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(Ui.Text(label, 11.5, "Text3"));
        var bold = Ui.Text(value, 11.5, "Text2");
        bold.TextTrimming = TextTrimming.CharacterEllipsis;
        bold.Margin = new Thickness(0, 0, 8, 0);
        Grid.SetColumn(bold, 1);
        grid.Children.Add(bold);
        return grid;
    }

    private static WrapPanel BuildTags(IEnumerable<(string Text, string Kind)> tags)
    {
        var wrap = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        foreach (var (text, kind) in tags)
        {
            var tag = Ui.Tag(text, kind);
            tag.Margin = new Thickness(0, 0, 7, 6);
            wrap.Children.Add(tag);
        }
        return wrap;
    }

    /* ---------------- 快捷入口 ---------------- */
    private FrameworkElement BuildQuick()
    {
        var grid = new Grid { Margin = new Thickness(0, 16, 0, 0) };
        for (var i = 0; i < 3; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var items = new (string Icon, string Title, string Desc, Action Act)[]
        {
            ("layers", "版本管理", $"已安装 {App.Versions.Count} 个版本", () => Shell.Navigate("versions")),
            ("download", "下载游戏", "从 Mojang 获取任意版本", () => Shell.Navigate("download")),
            ("folder", "打开目录", ".minecraft 文件夹", OpenGameDir),
        };
        for (var i = 0; i < items.Length; i++)
        {
            var item = items[i];
            var card = BuildQuickCard(item.Icon, item.Title, item.Desc, item.Act);
            card.Margin = new Thickness(i == 0 ? 0 : 14, 0, 0, 0);
            Grid.SetColumn(card, i);
            grid.Children.Add(card);
        }
        return grid;
    }

    private static void OpenGameDir()
    {
        try
        {
            Directory.CreateDirectory(App.Store.GameDir);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(App.Store.GameDir) { UseShellExecute = true });
        }
        catch (Exception err)
        {
            App.Shell?.Toast(err.Message, "error");
        }
    }

    private Border BuildQuickCard(string icon, string title, string desc, Action onClick)
    {
        var iconBox = new Border
        {
            Width = 32,
            Height = 32,
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            Child = Ui.Icon(icon, 16, "AccentStrong"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        iconBox.SetResourceReference(Border.BackgroundProperty, "AccentSoft");
        iconBox.SetResourceReference(Border.BorderBrushProperty, "AccentBorderSoft");

        var titleText = Ui.Text(title, 12.5, "Text", FontWeights.SemiBold);
        titleText.TextTrimming = TextTrimming.CharacterEllipsis;
        var descText = Ui.Text(desc, 11, "Text3");
        descText.TextTrimming = TextTrimming.CharacterEllipsis;
        var text = Ui.VStack(2, titleText, descText);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(iconBox);
        text.Margin = new Thickness(11, 0, 0, 0);
        text.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var card = new Border
        {
            CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(13, 12, 13, 12),
            Child = grid,
            Cursor = System.Windows.Input.Cursors.Hand,
            Effect = Ui.Shadow(30, 10, 0.26),
        };
        card.SetResourceReference(Border.BackgroundProperty, "Surface");
        card.SetResourceReference(Border.BorderBrushProperty, "Line");
        card.MouseEnter += (_, _) =>
        {
            card.SetResourceReference(Border.BackgroundProperty, "Surface2");
            card.Effect = Ui.Shadow(34, 14, 0.34);
        };
        card.MouseLeave += (_, _) =>
        {
            card.SetResourceReference(Border.BackgroundProperty, "Surface");
            card.Effect = Ui.Shadow(30, 10, 0.26);
        };
        card.MouseLeftButtonUp += (_, _) => onClick();
        return card;
    }

    /* ---------------- 公告 ---------------- */
    private FrameworkElement BuildNoticeCard()
    {
        var header = CardHead("公告", "warn", "关于", () => Shell.Navigate("more"));
        var list = new StackPanel { Margin = new Thickness(8, 4, 8, 12) };
        list.Children.Add(NoticeItem("支持从 Mojang 官方源安装全部正式版与快照版本，可在设置中切换 BMCLAPI 镜像。", "下载", () => Shell.Navigate("download")));
        list.Children.Add(NoticeItem("可以使用微软账户或离线账户登录，账户信息保存在本地配置中。", "账户", () => Dialogs.OfflineLogin(Shell)));
        list.Children.Add(NoticeItem("首次启动前建议在“设置”中确认 Java 路径与内存大小。", "设置", () => Shell.Navigate("settings")));
        var stack = Ui.VStack(0, header, list);
        return Ui.Card(stack);
    }

    private Border NoticeItem(string text, string date, Action onClick)
    {
        var dot = new Border
        {
            Width = 6,
            Height = 6,
            CornerRadius = new CornerRadius(3),
            Background = Ui.B("Accent"),
            Margin = new Thickness(0, 5, 0, 0),
            Effect = new DropShadowEffect { BlurRadius = 8, ShadowDepth = 0, Opacity = 0.6, Color = Ui.AccentColor },
        };
        var textBlock = Ui.Text(text, 12, "Text2", null, true);
        textBlock.LineHeight = 19;
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(dot);
        textBlock.Margin = new Thickness(9, 0, 6, 0);
        Grid.SetColumn(textBlock, 1);
        grid.Children.Add(textBlock);
        var dateText = Ui.Text(date, 10.5, "Text4");
        dateText.VerticalAlignment = VerticalAlignment.Top;
        dateText.Margin = new Thickness(0, 3, 0, 0);
        Grid.SetColumn(dateText, 2);
        grid.Children.Add(dateText);

        var item = new Border
        {
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(10, 9, 10, 9),
            Child = grid,
            Cursor = System.Windows.Input.Cursors.Hand,
            Background = Brushes.Transparent,
        };
        item.MouseEnter += (_, _) => item.SetResourceReference(Border.BackgroundProperty, "HoverFill");
        item.MouseLeave += (_, _) => item.Background = Brushes.Transparent;
        item.MouseLeftButtonUp += (_, _) => onClick();
        return item;
    }

    /* ---------------- 运行状态 ---------------- */
    private FrameworkElement BuildStatusCard()
    {
        var header = CardHead("运行状态", "log", "查看日志", () => Shell.OpenLog());
        var body = new StackPanel { Margin = new Thickness(16, 4, 16, 16) };
        body.Children.Add(StatusRow("运行状态", App.Running ? "游戏运行中" : "未启动"));
        body.Children.Add(StatusRow("账户", string.IsNullOrEmpty(App.Settings.account.name) ? "未登录" : App.Settings.account.name));
        body.Children.Add(StatusRow("Java", App.JavaLabel));

        /* 2.1：皮肤头像（后台异步拉，失败不阻塞） */
        var accountRow = new Grid
        {
            Margin = new Thickness(0, 6, 0, 2),
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
            },
        };
        var skinHost = new Border
        {
            Width = 36, Height = 36, CornerRadius = new CornerRadius(11),
            BorderThickness = new Thickness(1), ClipToBounds = true,
        };
        skinHost.SetResourceReference(Border.BackgroundProperty, "Surface2");
        skinHost.SetResourceReference(Border.BorderBrushProperty, "Line");
        skinHost.Margin = new Thickness(0, 0, 10, 0);
        accountRow.Children.Add(skinHost);
        var nameLabel = new TextBlock
        {
            Text = App.Settings.account.name,
            FontSize = 12, Foreground = Ui.B("Text2"),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetColumn(nameLabel, 1);
        accountRow.Children.Add(nameLabel);

        if (App.Settings.account.type == "microsoft" && !string.IsNullOrEmpty(App.Settings.account.uuid))
        {
            _ = Task.Run(async () =>
            {
                var bytes = await SkinService.FetchMojangSkinAsync(App.Settings.account.uuid, avatar16: true);
                if (bytes == null) return;
                Shell.Dispatcher.BeginInvoke(() =>
                {
                    var img = new ImageBrush
                    {
                        ImageSource = SkinService.BytesToImageSource(bytes),
                        Stretch = Stretch.UniformToFill,
                    };
                    skinHost.Background = img;
                });
            });
        }
        else if (!string.IsNullOrEmpty(App.Settings.offlineSkinPath) && File.Exists(App.Settings.offlineSkinPath))
        {
            skinHost.Background = new ImageBrush
            {
                ImageSource = SkinService.LoadImageSource(App.Settings.offlineSkinPath),
                Stretch = Stretch.UniformToFill,
            };
        }
        body.Children.Add(accountRow);

        var actions = Ui.HStack(10,
            Ui.Btn("日志", "log", BtnKind.Small, () => Shell.OpenLog()),
            Ui.Btn("设置", "settings", BtnKind.Small, () => Shell.Navigate("settings")));
        actions.Margin = new Thickness(0, 8, 0, 0);
        body.Children.Add(actions);
        var stack = Ui.VStack(0, header, body);
        return Ui.Card(stack);
    }

    private static FrameworkElement StatusRow(string label, string value)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = Ui.Text(label, 12, "Text3");
        grid.Children.Add(left);
        var right = Ui.Text(value, 12, "Text2");
        right.MaxWidth = 168;
        right.TextTrimming = TextTrimming.CharacterEllipsis;
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);
        return grid;
    }

    private static FrameworkElement CardHead(string title, string icon, string? actionText = null, Action? action = null)
    {
        var grid = new Grid { Margin = new Thickness(16, 14, 14, 8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = Ui.HStack(6, Ui.Icon(icon, 14, "AccentStrong"), Ui.Text(title, 13, "Text", FontWeights.SemiBold));
        grid.Children.Add(left);
        if (actionText != null)
        {
            var link = Ui.Text(actionText, 11.5, "Text3");
            link.Cursor = System.Windows.Input.Cursors.Hand;
            link.Margin = new Thickness(0, 0, 2, 0);
            link.MouseEnter += (_, _) => link.SetResourceReference(TextBlock.ForegroundProperty, "AccentStrong");
            link.MouseLeave += (_, _) => link.SetResourceReference(TextBlock.ForegroundProperty, "Text3");
            link.MouseLeftButtonUp += (_, _) => action?.Invoke();
            Grid.SetColumn(link, 1);
            grid.Children.Add(link);
        }
        return grid;
    }

    /* ---------------- 最近启动横条（2.1 新增） ---------------- */
    private FrameworkElement BuildRecentBar()
    {
        var recents = App.Versions
            .Where(v => App.Settings.lastPlayed.ContainsKey(v.Id))
            .OrderByDescending(v => App.Settings.lastPlayed[v.Id])
            .Take(5)
            .ToList();

        if (recents.Count == 0) return new Border();

        var header = Ui.HStack(6, Ui.Icon("clock", 14, "Text4"), Ui.Text("最近启动", 12, "Text4"));
        header.Margin = new Thickness(2, 16, 0, 6);

        var wrap = new WrapPanel();
        foreach (var v in recents)
        {
            var chip = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 6, 10, 6),
                Cursor = System.Windows.Input.Cursors.Hand,
                Margin = new Thickness(0, 0, 8, 0),
                Child = Ui.HStack(6,
                    Ui.Icon(v.Loader != "" ? "layers" : "check", 11, "Text3"),
                    Ui.Text(v.Id, 11.5, "Text2")),
            };
            chip.SetResourceReference(Border.BackgroundProperty, "Surface2");
            chip.SetResourceReference(Border.BorderBrushProperty, "Line");
            chip.MouseEnter += (_, _) => chip.SetResourceReference(Border.BackgroundProperty, "HoverFill");
            chip.MouseLeave += (_, _) => chip.SetResourceReference(Border.BackgroundProperty, "Surface2");
            chip.MouseLeftButtonUp += (_, _) => _ = App.LaunchAsync(v.Id);
            wrap.Children.Add(chip);
        }
        return new StackPanel { Children = { header, wrap } };
    }
}
