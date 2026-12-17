using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ZCL.Services;
using ZCL.UI;

namespace ZCL.Pages;

/// <summary>账户、安装、模组详情等弹窗</summary>
public static class Dialogs
{
    public static void OfflineLogin(MainWindow shell)
    {
        var input = Ui.Input(App.Settings.account.name, 380);
        input.MaxLength = 16;
        var body = Ui.VStack(10,
            Ui.Text("玩家名称", 12, "Text2"),
            input,
            Ui.Text("离线账户只能进入单人游戏与离线模式服务器，正版服务器需要微软账户登录。", 11.5, "Text3", null, true));
        shell.ShowModal("离线登录", "account", body, 430,
            ("取消", false, shell.CloseModal),
            ("确定", true, () =>
            {
                var name = input.Text.Trim();
                if (name.Length is < 3 or > 16)
                {
                    shell.Toast("玩家名称长度需要在 3-16 个字符之间", "warn");
                    return;
                }
                var account = AuthService.OfflineAccount(name);
                App.Settings.account = account;
                App.Store.Save();
                shell.UpdateAccountChip();
                shell.CloseModal();
                shell.Toast($"已切换到离线账户 {name}");
                App.Notify("account");
                if (App.Page is "settings" or "home") shell.RefreshPage();
            }));

        input.Focus();
        input.SelectAll();
    }

    public static void MsaLogin(MainWindow shell)
    {
        var clientInput = Ui.Input(App.Settings.msaClientId, 380);
        var area = new StackPanel();
        var hint = Ui.Text("启动器会通过设备代码流程获取 Minecraft 访问令牌，令牌只保存在本地。未填写客户端 ID 时无法发起登录。",
            11.5, "Text3", null, true);
        area.Children.Add(hint);
        var body = Ui.VStack(10,
            Ui.Text("Azure 应用客户端 ID（公共客户端，启用设备代码流程）", 12, "Text2"),
            clientInput,
            area);
        Modal? modal = null;
        modal = shell.ShowModal("微软账户登录", "account", body, 460,
            ("关闭", false, shell.CloseModal),
            ("开始登录", true, () => _ = StartAsync()));

        var polling = false;
        CancellationTokenSource? cts = null;

        async Task StartAsync()
        {
            var clientId = clientInput.Text.Trim();
            if (string.IsNullOrEmpty(clientId))
            {
                shell.Toast("请先填写 Azure 客户端 ID", "warn");
                return;
            }
            if (clientId != App.Settings.msaClientId)
            {
                App.Settings.msaClientId = clientId;
                App.Store.Save();
            }
            try
            {
                var info = await AuthService.DeviceStartAsync(clientId);
                polling = true;
                area.Children.Clear();
                area.Children.Add(Ui.Text("请在浏览器中打开下面的地址，并输入设备代码：", 12, "Text3"));
                var code = Ui.Mono(info.UserCode, 22, "AccentDark");
                code.FontWeight = FontWeights.Bold;
                var codeBox = new Border
                {
                    CornerRadius = new CornerRadius(10),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(14),
                    Margin = new Thickness(0, 8, 0, 0),
                    Child = code,
                };
                codeBox.SetResourceReference(Border.BackgroundProperty, "InputBg");
                codeBox.SetResourceReference(Border.BorderBrushProperty, "AccentBorderStrong");
                area.Children.Add(codeBox);

                var link = new TextBlock
                {
                    Text = info.VerificationUri,
                    FontSize = 12,
                    TextDecorations = TextDecorations.Underline,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 10, 0, 0),
                    Cursor = System.Windows.Input.Cursors.Hand,
                };
                link.SetResourceReference(TextBlock.ForegroundProperty, "AccentStrong");
                link.MouseLeftButtonUp += (_, _) => OpenUrl(info.VerificationUri);
                area.Children.Add(link);

                var status = Ui.Text("等待授权中…", 12, "Text3");
                status.HorizontalAlignment = HorizontalAlignment.Center;
                status.Margin = new Thickness(0, 10, 0, 0);
                area.Children.Add(status);

                foreach (var child in modal!.Footer.Children.OfType<Button>()) child.IsEnabled = false;
                OpenUrl(string.IsNullOrEmpty(info.VerificationUri) ? "https://microsoft.com/devicelogin" : info.VerificationUri);

                cts = new CancellationTokenSource();
                var interval = Math.Max(3, info.Interval) * 1000;
                var deadline = DateTime.Now.AddSeconds(info.ExpiresIn);
                while (polling && !cts.IsCancellationRequested)
                {
                    await Task.Delay(interval, cts.Token);
                    if (DateTime.Now > deadline)
                    {
                        status.Text = "设备代码已过期，请重新登录";
                        status.SetResourceReference(TextBlock.ForegroundProperty, "Red");
                        break;
                    }
                    try
                    {
                        var result = await AuthService.LoginWithDeviceCodeAsync(clientId, info.DeviceCode);
                        if (result.Status == "ok" && result.Account != null)
                        {
                            App.Settings.account = result.Account;
                            App.Store.Save();
                            shell.CloseModal();
                            shell.UpdateAccountChip();
                            shell.Toast($"微软账户登录成功：{result.Account.name}");
                            App.Notify("account");
                            shell.RefreshPage();
                            return;
                        }
                        if (result.Status == "slow") interval += 5000;
                        else if (result.Status is "expired" or "error")
                        {
                            status.Text = result.Status == "expired" ? "设备代码已过期，请重新登录" : result.Message;
                            status.SetResourceReference(TextBlock.ForegroundProperty, "Red");
                            break;
                        }
                    }
                    catch (Exception err)
                    {
                        status.Text = err.Message;
                        status.SetResourceReference(TextBlock.ForegroundProperty, "Red");
                        break;
                    }
                }
            }
            catch (Exception err)
            {
                shell.Toast(err.Message, "error");
            }
        }

        // 关闭弹窗时停止轮询
        modal!.Footer.Children.OfType<Button>().FirstOrDefault()?.Click += (_, _) =>
        {
            polling = false;
            try { cts?.Cancel(); } catch { }
        };
    }

    private static void OpenUrl(string url)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // 忽略无法打开链接
        }
    }

    /* ---------------- 安装版本（选择加载器） ---------------- */
    public static void InstallVersion(MainWindow shell, string id, string url)
    {
        var optionsPanel = new StackPanel();
        var field = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 10, 0, 0) };
        var hint = Ui.Text($"不选择加载器时只安装 {id} 原版游戏。", 11.5, "Text3", null, true);
        var versionSelect = Ui.Select(new[] { ("正在获取版本列表…", "") }, "", null, 400);
        versionSelect.IsEnabled = false;
        field.Children.Add(Ui.Text("加载器版本", 12, "Text2"));
        field.Children.Add(versionSelect);

        var rows = new List<(string Key, Border Border, Border Dot)>();
        var selected = "none";
        var requestId = 0;

        void RenderOptions()
        {
            foreach (var (key, border, dot) in rows)
            {
                var active = key == selected;
                border.SetResourceReference(Border.BackgroundProperty, active ? "AccentSoft" : "InputBg");
                if (active) border.SetResourceReference(Border.BorderBrushProperty, "AccentBorderStrong");
                else border.BorderBrush = new SolidColorBrush(Color.FromArgb(0x59, 0xFF, 0xFF, 0xFF));
                dot.BorderBrush = (Brush)Application.Current.Resources[active ? "AccentStrong" : "Text4"];
                dot.Child = active
                    ? new Border
                    {
                        CornerRadius = new CornerRadius(5),
                        Margin = new Thickness(3),
                        Background = (Brush)Application.Current.Resources["PrimaryGradient"],
                    }
                    : null;
            }
        }

        foreach (var (key, title, desc) in new[]
                 {
                     ("none", "不安装", "只安装原版游戏文件"),
                     ("forge", "Forge", "兼容绝大多数模组，安装耗时较长"),
                     ("fabric", "Fabric", "轻量加载器，启动更快"),
                 })
        {
            var dot = new Border
            {
                Width = 16,
                Height = 16,
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1.5),
                VerticalAlignment = VerticalAlignment.Center,
            };
            var text = Ui.VStack(2,
                Ui.Text(title, 12.5, "Text", FontWeights.SemiBold),
                Ui.Text(desc, 11, "Text3"));
            var border = new Border
            {
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 8),
                Cursor = System.Windows.Input.Cursors.Hand,
                Child = Ui.HStack(10, dot, text),
            };
            border.SetResourceReference(Border.BackgroundProperty, "InputBg");
            border.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#59FFFFFF"));
            var capturedKey = key;
            border.MouseLeftButtonUp += (_, _) => _ = ChooseAsync(capturedKey);
            rows.Add((key, border, dot));
            optionsPanel.Children.Add(border);
        }

        async Task ChooseAsync(string key)
        {
            selected = key;
            RenderOptions();
            if (key == "none")
            {
                field.Visibility = Visibility.Collapsed;
                hint.Text = $"不选择加载器时只安装 {id} 原版游戏。";
                return;
            }
            requestId += 1;
            var current = requestId;
            field.Visibility = Visibility.Visible;
            versionSelect.IsEnabled = false;
            ReplaceSelectItems(versionSelect, new[] { ("正在获取版本列表…", "") });
            hint.Text = $"正在从 {(key == "forge" ? "Forge 官方源" : "Fabric 官方源")} 获取 {id} 的加载器版本…";
            try
            {
                var versions = key == "forge"
                    ? await App.Loaders.ListForgeAsync(id)
                    : await App.Loaders.ListFabricAsync(id);
                if (current != requestId) return;
                if (versions.Count == 0)
                {
                    ReplaceSelectItems(versionSelect, new[] { ("没有可用版本", "") });
                    hint.Text = $"{id} 暂时没有可用的 {(key == "forge" ? "Forge" : "Fabric")} 版本，请改选其他加载器或直接安装原版。";
                    return;
                }
                var sorted = versions
                    .OrderBy(v => v.Recommended ? 0 : v.Latest ? 1 : 2)
                    .Select(v => ($"{v.Version}{(v.Recommended ? "（推荐）" : v.Stable == false ? "（测试）" : "")}", v.Version))
                    .ToList();
                ReplaceSelectItems(versionSelect, sorted);
                versionSelect.IsEnabled = true;
                hint.Text = key == "forge"
                    ? "安装流程：下载原版 → 下载并运行 Forge 官方安装器 → 自动识别生成的新版本。"
                    : "安装流程：下载原版 → 生成 Fabric 版本并补齐加载器依赖库。";
            }
            catch (Exception err)
            {
                if (current != requestId) return;
                ReplaceSelectItems(versionSelect, new[] { ("获取失败", "") });
                hint.Text = $"获取加载器版本失败：{err.Message}";
            }
        }

        var body = Ui.VStack(0,
            Ui.Text("加载器（可选，只能选择一个）", 12, "Text2"),
            new Border { Height = 8 },
            optionsPanel,
            field,
            hint);
        RenderOptions();

        shell.ShowModal($"安装 {id}", "download", body, 470,
            ("取消", false, shell.CloseModal),
            ("开始安装", true, () =>
            {
                var version = (versionSelect.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
                if (selected != "none" && (!versionSelect.IsEnabled || string.IsNullOrEmpty(version)))
                {
                    shell.Toast("加载器版本还没准备好", "warn");
                    return;
                }
                shell.CloseModal();
                _ = InstallAsync(selected, version);
            }));

        async Task InstallAsync(string loaderType, string loaderVersion)
        {
            var taskId = $"{id}#{DateTimeOffset.Now.ToUnixTimeMilliseconds()}";
            try
            {
                var finalId = await App.InstallVersionAsync(id, url, loaderType, loaderVersion, taskId);
                var resultId = finalId ?? id;
                shell.Toast($"{resultId} 安装完成");
                await App.RefreshVersionsAsync();
                App.Settings.selectedVersion = resultId;
                App.Store.Save();
                shell.RefreshPage();
            }
            catch (Exception err)
            {
                shell.Toast($"安装失败：{err.Message}", "error");
            }
        }
    }

    private static void ReplaceSelectItems(ComboBox combo, IEnumerable<(string Label, string Value)> items)
    {
        combo.Items.Clear();
        foreach (var (label, value) in items)
        {
            combo.Items.Add(new ComboBoxItem { Content = label, Tag = value, Padding = new Thickness(10, 7, 10, 7), FontSize = 12.5 });
        }
        if (combo.Items.Count > 0) combo.SelectedIndex = 0;
    }

    /* ---------------- 模组详情 ---------------- */
    public static void ModDetail(MainWindow shell, string projectId)
    {
        var modal = shell.ShowModal("模组详情", "download", Ui.EmptyState("正在获取详情…"), 560);
        _ = LoadAsync();

        async Task LoadAsync()
        {
            ModDetail info;
            try
            {
                info = await App.Modrinth.DetailAsync(projectId);
            }
            catch (Exception err)
            {
                shell.CloseModal();
                shell.Toast($"获取详情失败：{err.Message}", "error");
                return;
            }

            var headGrid = new Grid();
            headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var iconHost = Ui.ImageHost(null, 52, 12);
            headGrid.Children.Add(iconHost);
            _ = ImageCache.GetUrlAsync(info.IconUrl).ContinueWith(t =>
            {
                if (t.Result == null) return;
                shell.Dispatcher.BeginInvoke(() => iconHost.Child = new Image { Source = t.Result, Stretch = Stretch.UniformToFill });
            });

            var title = Ui.Text(info.Title, 15, "Text", FontWeights.SemiBold);
            title.TextWrapping = TextWrapping.Wrap;
            var desc = Ui.Text(info.Description, 11.5, "Text3", null, true);
            desc.LineHeight = 20;
            var titleStack = Ui.VStack(4, title, desc);
            titleStack.Margin = new Thickness(12, 0, 0, 0);
            Grid.SetColumn(titleStack, 1);
            headGrid.Children.Add(titleStack);

            var tags = new WrapPanel { Margin = new Thickness(0, 10, 0, 8) };
            foreach (var tag in info.Categories.Concat(info.Loaders))
            {
                var tagBorder = Ui.Tag(tag, "gray");
                tagBorder.Margin = new Thickness(0, 0, 6, 6);
                tags.Children.Add(tagBorder);
            }

            var bodyText = PlainMarkdown(string.IsNullOrEmpty(info.Body) ? info.Description : info.Body);
            if (bodyText.Length > 1600) bodyText = bodyText[..1600];
            var bodyBox = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 10, 12, 10),
                MaxHeight = 200,
                Child = new ScrollViewer
                {
                    Content = Ui.Text(bodyText, 12, "Text2", null, true),
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                },
            };
            bodyBox.SetResourceReference(Border.BackgroundProperty, "InputBg");
            bodyBox.SetResourceReference(Border.BorderBrushProperty, "LineSoft");

            var translateHint = Ui.Text("正在自动翻译…", 11, "Text3");
            translateHint.Margin = new Thickness(0, 6, 0, 0);

            var meta = Ui.Text($"下载 {FormatCount(info.Downloads)} 次 · 关注 {FormatCount(info.Followers)}" +
                               (string.IsNullOrEmpty(info.License) ? "" : $" · 协议 {info.License}") +
                               (string.IsNullOrEmpty(info.Updated) ? "" : $" · 更新 {info.Updated[..Math.Min(10, info.Updated.Length)]}"),
                11.5, "Text3", null, true);
            meta.Margin = new Thickness(0, 10, 0, 0);
            meta.LineHeight = 22;

            var stack = Ui.VStack(0, headGrid, tags);
            if (bodyText.Length > 0) stack.Children.Add(bodyBox);
            stack.Children.Add(translateHint);
            stack.Children.Add(meta);
            if (info.GameVersions.Count > 0)
            {
                var versions = Ui.Text($"最近支持版本：{string.Join("、", info.GameVersions.Take(6))}", 11.5, "Text3", null, true);
                versions.Margin = new Thickness(0, 4, 0, 0);
                stack.Children.Add(versions);
            }

            modal.Body.Children.Clear();
            modal.Body.Children.Add(stack);

            modal.Footer.Children.Clear();
            var closeBtn = Ui.Btn("关闭", null, BtnKind.Normal, shell.CloseModal);
            closeBtn.Margin = new Thickness(10, 0, 0, 0);
            var siteBtn = Ui.Btn("项目主页", null, BtnKind.Normal,
                () => OpenUrl(string.IsNullOrEmpty(info.SourceUrl) ? $"https://modrinth.com/mod/{info.Slug}" : info.SourceUrl));
            siteBtn.Margin = new Thickness(10, 0, 0, 0);
            var installBtn = Ui.Btn("安装", null, BtnKind.Primary, () =>
            {
                shell.CloseModal();
                _ = App.InstallModAsync(info.Id, info.Title);
            });
            installBtn.Margin = new Thickness(10, 0, 0, 0);
            modal.Footer.Children.Add(closeBtn);
            modal.Footer.Children.Add(siteBtn);
            modal.Footer.Children.Add(installBtn);

            // 自动翻译描述与正文
            var translated = false;
            var descText = desc.Text;
            var bodyTextBlock = (bodyBox.Child as ScrollViewer)?.Content as TextBlock;
            try
            {
                var zh = await TranslateService.TranslateAsync(info.Description);
                if (!string.IsNullOrEmpty(zh) && zh != info.Description)
                {
                    _ = shell.Dispatcher.BeginInvoke(() => desc.Text = zh);
                    translated = true;
                }
            }
            catch
            {
                // 翻译失败保留原文
            }
            if (bodyTextBlock != null && bodyText.Length > 0)
            {
                try
                {
                    var zh = await TranslateService.TranslateAsync(bodyText);
                    if (!string.IsNullOrEmpty(zh) && zh != bodyText)
                    {
                        _ = shell.Dispatcher.BeginInvoke(() => bodyTextBlock.Text = zh);
                        translated = true;
                    }
                }
                catch
                {
                    // 翻译失败保留原文
                }
            }
            _ = shell.Dispatcher.BeginInvoke(() => translateHint.Text = translated ? "内容已自动翻译为中文" : "");
            _ = descText;
        }
    }

    public static string PlainMarkdown(string text)
    {
        var result = System.Text.RegularExpressions.Regex.Replace(text ?? "", @"!\[[^\]]*\]\([^)]*\)", "");
        result = System.Text.RegularExpressions.Regex.Replace(result, @"\[([^\]]*)\]\([^)]*\)", "$1");
        result = System.Text.RegularExpressions.Regex.Replace(result, "<[^>]+>", "");
        result = System.Text.RegularExpressions.Regex.Replace(result, "[#>*`]", "");
        result = System.Text.RegularExpressions.Regex.Replace(result, "\\n{3,}", "\n\n");
        return result.Trim();
    }

    public static string FormatCount(long n)
    {
        if (n >= 100000000) return $"{n / 100000000.0:F1} 亿";
        if (n >= 10000) return $"{n / 10000.0:F1} 万";
        return n.ToString();
    }
}
