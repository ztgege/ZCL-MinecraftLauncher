using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using ZCL.Services;
using ZCL.UI;

namespace ZCL.Pages;

public sealed class SettingsPage : PageBase
{
    public SettingsPage(MainWindow shell) : base(shell) { }

    public override FrameworkElement Build()
    {
        var root = new StackPanel { MaxWidth = 1180, HorizontalAlignment = HorizontalAlignment.Left };
        root.Children.Add(Ui.PageTitle("设置"));
        root.Children.Add(new Border { Height = 14 });

        root.Children.Add(Section("游戏设置", "play", new[]
        {
            GameDirRow(),
            JavaRow(),
            MemoryRow(),
            GcPresetRow(),
            WindowRow(),
            ArgsRow("JVM 参数", "额外 JVM 参数，例如 -XX:+UseZGC", App.Settings.jvmArgs, value =>
            {
                App.Settings.jvmArgs = value;
                App.Store.Save();
            }),
            ArgsRow("游戏参数", "追加到游戏命令行末尾的参数", App.Settings.gameArgs, value =>
            {
                App.Settings.gameArgs = value;
                App.Store.Save();
            }),
        }));

        root.Children.Add(Gap(18));
        root.Children.Add(Section("启动器设置", "settings", new[]
        {
            DownloadSourceRow(),
            DownloadConcurrencyRow(),
            IntegrityCheckRow(),
            UpdateCheckRow(),
            MinimizeToTrayRow(),
            AutoLaunchRow(),
            ThemeRow(),
            LogRow(),
            MsaRow(),
        }));

        root.Children.Add(Gap(18));
        root.Children.Add(Section("账户", "account", new[] { AccountRow() }));

        root.Children.Add(Gap(18));
        root.Children.Add(Section("关于", "more", new[]
        {
            InfoRow("启动器版本", $"ZCL {UpdateService.CurrentVersion}（WPF 版）"),
            InfoPathRow("运行目录", AppPaths.RuntimeDir),
            InfoPathRow("配置文件", AppPaths.SettingsFile),
            InfoRow("已检测 Java", $"{App.Javas.Count} 个"),
            InfoRow("游戏目录", App.Store.GameDir),
        }));

        return root;
    }

    private static Border Gap(double height) => new() { Height = height };

    /* ---------------- 分区 ---------------- */
    private static Border Section(string title, string icon, IEnumerable<FrameworkElement> rows)
    {
        var head = Ui.HStack(7, Ui.Icon(icon, 14, "AccentStrong"), Ui.Text(title, 13.5, "Text", FontWeights.SemiBold));
        head.Margin = new Thickness(16, 14, 16, 4);
        var stack = new StackPanel();
        stack.Children.Add(head);
        var index = 0;
        foreach (var row in rows)
        {
            if (index > 0)
            {
                var divider = new Border { Height = 1, Margin = new Thickness(16, 0, 16, 0) };
                divider.SetResourceReference(Border.BackgroundProperty, "LineSoft");
                stack.Children.Add(divider);
            }
            stack.Children.Add(row);
            index += 1;
        }
        stack.Children.Add(new Border { Height = 10 });
        return Ui.Card(stack);
    }

    private static FrameworkElement SettingRow(string label, string? hint, FrameworkElement control, bool stretch = false)
    {
        var grid = new Grid { Margin = new Thickness(16, 10, 16, 10) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(Ui.Text(label, 12.5, "Text"));
        if (!string.IsNullOrEmpty(hint))
        {
            var hintText = Ui.Text(hint, 11, "Text4", null, true);
            hintText.Margin = new Thickness(0, 3, 0, 0);
            left.Children.Add(hintText);
        }
        grid.Children.Add(left);

        control.HorizontalAlignment = stretch ? HorizontalAlignment.Stretch : HorizontalAlignment.Right;
        control.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(control, 1);
        grid.Children.Add(control);
        return grid;
    }

    /// <summary>主控件占满剩余宽度，操作按钮跟在右侧</summary>
    private static FrameworkElement ControlRow(FrameworkElement main, params FrameworkElement[] trailing)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        main.Margin = new Thickness(0, 0, trailing.Length > 0 ? 8 : 0, 0);
        main.HorizontalAlignment = HorizontalAlignment.Stretch;
        grid.Children.Add(main);
        for (var i = 0; i < trailing.Length; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(trailing[i], i + 1);
            trailing[i].VerticalAlignment = VerticalAlignment.Center;
            if (i < trailing.Length - 1) trailing[i].Margin = new Thickness(0, 0, 8, 0);
            grid.Children.Add(trailing[i]);
        }
        return grid;
    }

    /* ---------------- 具体设置项 ---------------- */
    private FrameworkElement GameDirRow()
    {
        var input = Ui.Input(App.Store.GameDir, null, readOnly: true);
        var browse = Ui.Btn("选择", "folder", BtnKind.Normal, () =>
        {
            var dialog = new OpenFolderDialog { Title = "选择游戏目录" };
            if (dialog.ShowDialog(Shell) != true) return;
            App.Store.GameDir = dialog.FolderName;
            Shell.Toast("游戏目录已更新");
            _ = App.RefreshVersionsAsync();
            Shell.RefreshPage();
        });
        var open = Ui.Btn("", "external", BtnKind.Small, () =>
        {
            try
            {
                Directory.CreateDirectory(App.Store.GameDir);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(App.Store.GameDir) { UseShellExecute = true });
            }
            catch (Exception err)
            {
                Shell.Toast(err.Message, "error");
            }
        });
        return SettingRow("游戏目录", "所有版本、资源与存档所在的根目录。留空则默认为启动器所在目录下的 .minecraft", ControlRow(input, browse, open), true);
    }

    private FrameworkElement JavaRow()
    {
        var options = new List<(string Label, string Value)> { ("自动选择（按版本要求）", "") };
        foreach (var java in App.Javas)
        {
            options.Add(($"Java {java.Major} · {java.Vendor} · {java.Path}", java.Path));
        }
        var selected = App.Settings.javaPath;
        if (!string.IsNullOrEmpty(selected) && options.All(o => o.Value != selected)) options.Add(($"自定义 · {selected}", selected));
        options.Add(("选择自定义 Java…", "__custom__"));

        var select = Ui.Select(options, selected, value =>
        {
            if (value == "__custom__")
            {
                var dialog = new OpenFileDialog
                {
                    Title = "选择 java.exe / javaw.exe",
                    Filter = "Java 可执行文件|javaw.exe;java.exe",
                };
                if (dialog.ShowDialog(Shell) == true)
                {
                    App.Settings.javaPath = dialog.FileName;
                    App.Store.Save();
                    Shell.Toast("已设置 Java 路径");
                    Shell.RefreshPage();
                }
                return;
            }
            App.Settings.javaPath = value;
            App.Store.Save();
            Shell.Toast(string.IsNullOrEmpty(value) ? "已切换为自动选择 Java" : "已设置 Java 路径");
            Shell.RefreshPage();
        }, null);
        var refresh = Ui.Btn("", "refresh", BtnKind.Small, async () =>
        {
            await App.LoadJavasAsync();
            Shell.Toast($"已重新检测到 {App.Javas.Count} 个 Java");
            Shell.RefreshPage();
        });
        return SettingRow("Java 路径", $"当前：{App.JavaLabel}", ControlRow(select, refresh), true);
    }

    private FrameworkElement MemoryRow()
    {
        var min = NumberInput(App.Settings.memoryMin, 512, 65536, value =>
        {
            App.Settings.memoryMin = value;
            App.Store.Save();
        });
        var max = NumberInput(App.Settings.memoryMax, 512, 65536, value =>
        {
            App.Settings.memoryMax = value;
            App.Store.Save();
        });
        var hint = Ui.Text($"最小", 11.5, "Text3");
        hint.Margin = new Thickness(0, 0, 8, 0);
        var hint2 = Ui.Text("最大", 11.5, "Text3");
        hint2.Margin = new Thickness(12, 0, 8, 0);
        var unit = Ui.Text("MB", 11.5, "Text3");
        unit.Margin = new Thickness(8, 0, 0, 0);
        return SettingRow("内存分配", $"建议不超过本机可用内存（约 {App.TotalMemoryMb / 1024} GB）",
            Ui.HStack(0, hint, min, hint2, max, unit));
    }

    private FrameworkElement NumberInput(int value, int min, int max, Action<int> onCommit)
    {
        var input = Ui.Input(value.ToString(), 90);
        void Commit()
        {
            if (!int.TryParse(input.Text.Trim(), out var parsed)) parsed = value;
            parsed = Math.Clamp(parsed, min, max);
            input.Text = parsed.ToString();
            onCommit(parsed);
        }
        input.LostFocus += (_, _) => Commit();
        input.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) Commit();
        };
        return input;
    }

    /* ---------------- 2.1 新增 Row ---------------- */
    private FrameworkElement GcPresetRow()
    {
        var options = new (string, string)[]
        {
            ("不预设（用 JVM 默认）", ""),
            ("ZGC（低延迟，Java 15+）", "ZGC"),
            ("Shenandoah（低暂停，Java 12+）", "Shenandoah"),
            ("ParallelGC（吞吐量优先）", "Parallel"),
            ("SerialGC（单线程，低配机器）", "Serial"),
        };
        var select = Ui.Select(options.Select(o => (o.Item1, o.Item2)).ToList(), App.Settings.gcPreset, value =>
        {
            App.Settings.gcPreset = value;
            App.Store.Save();
            var label = options.FirstOrDefault(o => o.Item2 == value).Item1;
            Shell.Toast($"GC 预设已设置为：{label}");
        }, 260);
        var autoMem = Ui.Btn("一键推荐内存", "sparkles", BtnKind.Normal, () =>
        {
            var gb = App.TotalMemoryMb / 1024.0;
            int min, max;
            if (gb < 5) { min = 2048; max = 4096; }
            else if (gb < 9) { min = 4096; max = 6144; }
            else if (gb < 17) { min = 6144; max = 8192; }
            else if (gb < 33) { min = 8192; max = 12288; }
            else { min = 12288; max = 16384; }
            App.Settings.memoryMin = min;
            App.Settings.memoryMax = max;
            App.Store.Save();
            Shell.Toast($"已推荐内存：{min}MB / {max}MB");
            Shell.RefreshPage();
        });
        var memLabel = Ui.Text("· ", 12, "Text3");
        return SettingRow("GC 预设 · 内存推荐", "选择垃圾回收器方案；也可以让启动器按本机内存推荐 JVM 内存",
            Ui.HStack(0, select, memLabel, autoMem));
    }

    private FrameworkElement DownloadConcurrencyRow()
    {
        var tick = Ui.Text($"{App.Settings.downloadConcurrency}", 12, "Text", FontWeights.SemiBold);
        tick.Width = 28;
        var slider = new Slider
        {
            Minimum = 2, Maximum = 64, Value = App.Settings.downloadConcurrency, TickFrequency = 1,
            IsSnapToTickEnabled = true, Width = 220,
        };
        slider.ValueChanged += (_, e) =>
        {
            var v = (int)e.NewValue;
            App.Settings.downloadConcurrency = v;
            tick.Text = v.ToString();
            App.Store.Save();
        };
        var hint = "并发越高下载越快但带宽占用越高；资源对象最多 64 并发，依赖库最多约 32";
        return SettingRow("下载并发", hint, Ui.HStack(8, slider, tick));
    }

    private FrameworkElement IntegrityCheckRow()
    {
        var toggle = Ui.Toggle(App.Settings.skipIntegrityCheck, value =>
        {
            App.Settings.skipIntegrityCheck = value;
            App.Store.Save();
            Shell.Toast(value ? "已禁用自动完整性校验" : "已启用自动完整性校验");
        });
        return SettingRow("跳过完整性校验", "启动后自动对比 jar / 依赖 / 资源并补下载缺失文件（整合包等非标准版本建议开启跳过）", toggle);
    }

    private FrameworkElement UpdateCheckRow()
    {
        var toggle = Ui.Toggle(App.Settings.checkUpdateOnStartup, value =>
        {
            App.Settings.checkUpdateOnStartup = value;
            App.Store.Save();
        });
        return SettingRow("启动时检查更新", "启动器启动后后台查询 GitHub Releases 是否有新版本", toggle);
    }

    private FrameworkElement MinimizeToTrayRow()
    {
        var toggle = Ui.Toggle(App.Settings.minimizeToTray, value =>
        {
            App.Settings.minimizeToTray = value;
            App.Store.Save();
            if (value) App.InitTray();
            else App.ClearTray();
        });
        return SettingRow("关闭时最小化到托盘", "点窗口右上角 × 时不直接退出，而是缩到系统托盘；托盘菜单可启动最近版本、诊断或退出", toggle);
    }

    private FrameworkElement AutoLaunchRow()
    {
        var toggle = Ui.Toggle(AutoStartService.IsEnabled, async value =>
        {
            try
            {
                AutoStartService.SetEnabled(value);
                App.Settings.autoLaunch = value;
                App.Store.Save();
                Shell.Toast(value ? "已添加到开机启动" : "已移除开机启动");
            }
            catch (Exception err)
            {
                Shell.Toast($"开机启动设置失败：{err.Message}", "error");
            }
        });
        return SettingRow("开机自启动", "登录 Windows 时自动启动 ZCL（只在当前用户下生效）", toggle);
    }

    private FrameworkElement WindowRow()
    {
        var width = Ui.Input(App.Settings.windowWidth.ToString(), 90);
        var height = Ui.Input(App.Settings.windowHeight.ToString(), 90);
        void Commit()
        {
            if (int.TryParse(width.Text.Trim(), out var w)) App.Settings.windowWidth = Math.Clamp(w, 640, 7680);
            if (int.TryParse(height.Text.Trim(), out var h)) App.Settings.windowHeight = Math.Clamp(h, 400, 4320);
            width.Text = App.Settings.windowWidth.ToString();
            height.Text = App.Settings.windowHeight.ToString();
            App.Store.Save();
        }
        width.LostFocus += (_, _) => Commit();
        height.LostFocus += (_, _) => Commit();
        width.KeyDown += (_, e) => { if (e.Key == Key.Enter) Commit(); };
        height.KeyDown += (_, e) => { if (e.Key == Key.Enter) Commit(); };

        var x = Ui.Text("×", 11.5, "Text3");
        x.Margin = new Thickness(8, 0, 8, 0);
        var fullscreen = Ui.Toggle(App.Settings.fullscreen, value =>
        {
            App.Settings.fullscreen = value;
            App.Store.Save();
        });
        var label = Ui.Text("全屏启动", 11.5, "Text3");
        label.Margin = new Thickness(16, 0, 8, 0);
        return SettingRow("游戏窗口", "启动时使用的窗口大小（以像素计）", Ui.HStack(0, width, x, height, label, fullscreen));
    }

    private static FrameworkElement ArgsRow(string label, string hint, string value, Action<string> onCommit)
    {
        var input = Ui.Input(value, null);
        input.LostFocus += (_, _) => onCommit(input.Text.Trim());
        input.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) onCommit(input.Text.Trim());
        };
        return SettingRow(label, hint, input, true);
    }

    private FrameworkElement DownloadSourceRow()
    {
        var select = Ui.Select(new[]
        {
            ("Mojang 官方源", "official"),
            ("BMCLAPI 镜像", "bmclapi"),
        }, App.Settings.downloadSource, value =>
        {
            App.Settings.downloadSource = value;
            App.Store.Save();
            App.Manifest = null;
            Shell.Toast(value == "bmclapi" ? "已切换到 BMCLAPI 镜像" : "已切换到 Mojang 官方源");
        }, 220);
        return SettingRow("下载源", "镜像可以在下载缓慢时加速（资源与依赖库会自动回退官方源）", select);
    }

    private FrameworkElement ThemeRow()
    {
        var wrap = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, MaxWidth = 420 };
        var themes = new (string Key, string Label, string[] Swatch)[]
        {
            ("pink", "粉樱", new[] { "#FFE0EB", "#F8E9F0", "#EC6E9C" }),
            ("dark", "粉夜", new[] { "#2C2027", "#3E2E37", "#F07FA8" }),
            ("blue", "晴空", new[] { "#DCEBFF", "#F2F7FF", "#4C8DF6" }),
            ("green", "薄荷", new[] { "#DDF6EC", "#F1FBF6", "#2FA97C" }),
            ("purple", "紫罗兰", new[] { "#EDE4FF", "#F6F2FF", "#8A6BE0" }),
            ("azure", "海蓝", new[] { "#EAF2FE", "#DFE9F8", "#116ECC" }),
            ("ocean", "深海", new[] { "#16202E", "#20303E", "#5AA9F0" }),
        };
        foreach (var theme in themes)
        {
            var active = ThemeManager.Normalize(App.Settings.theme) == theme.Key;
            var preview = new Border
            {
                Width = 104,
                Height = 54,
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(active ? 2 : 1),
                BorderBrush = active
                    ? new SolidColorBrush(Ui.AccentColor)
                    : new SolidColorBrush(Color.FromArgb(0x59, 0xFF, 0xFF, 0xFF)),
                Background = new LinearGradientBrush(
                    (Color)ColorConverter.ConvertFromString(theme.Swatch[0]),
                    (Color)ColorConverter.ConvertFromString(theme.Swatch[1]), 135),
                Child = new Border
                {
                    Width = 22,
                    Height = 22,
                    CornerRadius = new CornerRadius(11),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Background = (Brush)new BrushConverter().ConvertFromString(theme.Swatch[2])!,
                },
            };
            var label = Ui.Text(theme.Label, 11.5, active ? "AccentDark" : "Text3");
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.Margin = new Thickness(0, 4, 0, 0);
            label.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;

            var card = new StackPanel { Margin = new Thickness(0, 0, 10, 10), Cursor = Cursors.Hand };
            card.Children.Add(preview);
            card.Children.Add(label);
            var key = theme.Key;
            card.MouseLeftButtonUp += (_, _) =>
            {
                App.Settings.theme = key;
                App.Store.Save();
                App.Notify("theme");
            };
            wrap.Children.Add(card);
        }
        return SettingRow("界面主题", "切换后立即生效", wrap);
    }

    private FrameworkElement LogRow()
    {
        var toggle = Ui.Toggle(App.Settings.showGameLog, value =>
        {
            App.Settings.showGameLog = value;
            App.Store.Save();
        });
        return SettingRow("启动时显示日志", "启动游戏后自动展开日志抽屉", toggle);
    }

    private FrameworkElement MsaRow()
    {
        var input = Ui.Input(App.Settings.msaClientId, null);
        input.LostFocus += (_, _) =>
        {
            App.Settings.msaClientId = input.Text.Trim();
            App.Store.Save();
        };
        input.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            App.Settings.msaClientId = input.Text.Trim();
            App.Store.Save();
            Shell.Toast("已保存微软客户端 ID");
        };
        return SettingRow("微软登录客户端 ID", "填写 Azure 应用的公共客户端 ID 后可登录正版账户", input, true);
    }

    private FrameworkElement AccountRow()
    {
        var account = App.Settings.account;
        var avatar = Ui.Avatar(account.name, account.type == "microsoft", 42);
        var info = Ui.VStack(3,
            Ui.Text(string.IsNullOrEmpty(account.name) ? "未登录" : account.name, 13.5, "Text", FontWeights.SemiBold),
            Ui.Text(account.type == "microsoft" ? "微软账户" : "离线登录", 11.5, "Text3"),
            Ui.Text(string.IsNullOrEmpty(account.uuid) ? "—" : account.uuid, 11, "Text4"));
        info.Margin = new Thickness(12, 0, 0, 0);
        info.VerticalAlignment = VerticalAlignment.Center;

        var offline = Ui.Btn("离线登录", "account", BtnKind.Normal, () => Dialogs.OfflineLogin(Shell));
        offline.Margin = new Thickness(0, 0, 8, 0);
        var msa = Ui.Btn("微软登录", "globe", BtnKind.Primary, () => Dialogs.MsaLogin(Shell));
        var buttons = Ui.HStack(0, offline, msa);
        buttons.VerticalAlignment = VerticalAlignment.Center;

        var grid = new Grid { Margin = new Thickness(16, 12, 16, 14) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(avatar);
        Grid.SetColumn(info, 1);
        grid.Children.Add(info);
        Grid.SetColumn(buttons, 2);
        grid.Children.Add(buttons);
        return grid;
    }

    private static FrameworkElement InfoRow(string label, string value)
    {
        var right = Ui.Text(value, 12, "Text2");
        right.TextTrimming = TextTrimming.CharacterEllipsis;
        right.MaxWidth = 380;
        return SettingRow(label, null, right);
    }

    private FrameworkElement InfoPathRow(string label, string path)
    {
        var text = Ui.Text(path, 12, "Text2");
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        var copy = Ui.Btn("打开", "external", BtnKind.Small, () =>
        {
            try
            {
                var target = File.Exists(path) ? Path.GetDirectoryName(path)! : path;
                Directory.CreateDirectory(target);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true });
            }
            catch (Exception err)
            {
                Shell.Toast(err.Message, "error");
            }
        });
        return SettingRow(label, null, ControlRow(text, copy), true);
    }
}
