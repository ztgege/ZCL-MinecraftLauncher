# ZCL — Minecraft 启动器

> **作者：子腾** · 基于 C# 13 / .NET 10 / WPF · MIT 开源

一个简洁、便携、开源的 Minecraft 启动器，基于 **C# 13 / .NET 10 / WPF** 构建。全中文界面，零配置即可使用。

---

## 📑 目录

- [特性一览](#-特性一览)
- [运行截图](#-运行截图)
- [快速开始](#-快速开始)
  - [开发环境](#开发环境)
  - [构建命令](#构建命令)
  - [发布产物](#发布产物)
- [目录结构](#-目录结构)
- [架构设计](#-架构设计)
  - [页面层](#页面层)
  - [服务层](#服务层)
  - [核心数据模型](#核心数据模型)
- [整合包格式](#-整合包格式)
  - [支持的导入格式](#支持的导入格式)
  - [离线导出（offline）](#离线导出offline)
  - [最小导出（minimal）](#最小导出minimal)
  - [manifest.json 结构](#manifestjson-结构)
- [完整性诊断与修复](#-完整性诊断与修复)
- [Fabric / Forge / Quilt 自动识别](#-fabric--forge--quilt-自动识别)
- [数据源镜像](#-数据源镜像)
- [Java 运行时管理](#-java-运行时管理)
- [便携化设计](#-便携化设计)
- [FAQ](#-faq)
- [贡献指南](#-贡献指南)
- [开源协议](#-开源协议)
- [免责声明](#-免责声明)

---

## ✨ 特性一览

### 版本管理
- 一键安装原版、Fabric、Forge、Quilt、NeoForge
- 支持 `inheritsFrom` 链递归（原版 → Fabric-Loader → 整合包版本）
- 版本隔离目录，每个版本独立 mods / config / saves
- 版本重命名、复制、删除

### 整合包
- **导入**：Modrinth `.mrpack`、CurseForge FML zip、ZCL 离线/最小导出 zip、通用含 `mods/` 目录的 zip
- **离线导出**：完整打包 jar + libraries + assets，解压即可启动，无需联网
- **最小导出**：只存清单 + 用户文件，体积最小，接收方导入时自动补全核心文件

### 完整性
- 一键扫描 jar 缺失、library 丢失、assets 对象损坏
- 自动从 BMCLAPI / CDN 补下载

### Modrinth
- 版本 / 模组 / 资源包 / 光影搜索
- 一键安装 + 自动解决依赖
- 版本更新检测

### 账号
- Microsoft 正版 OAuth 登录（走官方 `login.microsoftonline.com`）
- 离线登录（自定义 UUID + 用户名）
- 多账号切换

### Java
- 自动检测本机已安装 Java
- 一键下载官方 Runtime（epsilon / gamma / beta）
- 支持自定义 Java 路径

### 自更新
- GitHub Releases 检测
- 静默下载 + 下次启动热替换

## 🖼 运行截图

![主界面](screenshots/home.png)

---

## 🚀 快速开始

### 开发环境

| 依赖 | 最低版本 | 安装 |
|------|---------|------|
| .NET SDK | 10.0.x | [dotnet.microsoft.com/download](https://dotnet.microsoft.com/download) |
| 操作系统 | Windows 10 x64 | — |

### 构建命令

```powershell
cd WPF

# 开发调试（自动打开窗口，关闭后清理）
dotnet run -c Debug

# 仅编译，不发布单文件
dotnet build

# 发布：框架依赖单文件（目标机需装 .NET 10 Desktop Runtime）
dotnet publish -c Verify

# 发布：自包含单文件（目标机无需任何预装）
dotnet publish -c Static
```

### 发布产物

| 命令 | 输出路径 | 大小 | 目标机要求 |
|------|---------|------|-----------|
| `dotnet publish -c Verify` | `bin/Verify/net10.0-windows/win-x64/publish/ZCL.exe` | ~0.7 MB | 需 [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download) |
| `dotnet publish -c Static` | `bin/Static/net10.0-windows/win-x64/publish/ZCL.exe` | ~126 MB | 无需任何预装 |

> `.pdb` 调试符号可安全删除，不影响运行。

---

## 📁 目录结构

```
WPF/
│
├── App.xaml / App.xaml.cs           # 应用入口，全局服务注册 + 事件总线
├── MainWindow.xaml / MainWindow.cs  # 主窗口，左侧导航 + 右侧页面切换
├── GlobalUsings.cs                  # 全局 using（减少每个文件的重复引用）
├── ZCL.csproj                       # SDK-style 项目文件，包含多配置发布
├── Assets/
│   └── icon.ico                     # 应用图标
│
├── Pages/                           # UI 页面（继承自 PageBase）
│   ├── PageBase.cs                  # 基类，提供 Shell、OnNavigated 生命周期
│   ├── HomePage.cs                  # 首页：版本下拉 + 大号启动按钮 + 日志输出
│   ├── VersionsPage.cs              # 版本列表：卡片展示、导入、导出、删除
│   ├── DownloadPage.cs              # 下载中心：展示所有正在进行的任务
│   ├── SettingsPage.cs              # 全局设置：游戏目录、内存分配、语言……
│   ├── VersionSettingsPage.cs       # 单版本设置：Java、JVM 参数、环境变量
│   ├── MorePage.cs                  # Modrinth 搜索 + 关于 + 检查更新
│   ├── Dialogs.cs                   # 通用对话框（确认、输入、进度）
│   └── Format.cs                    # 文本格式化工具
│
├── Services/                        # 核心业务逻辑（全部 static / 无状态 + 少量有状态）
│   ├── Net.cs                       # 共享 HttpClient，统一超时 + UA
│   ├── SettingsStore.cs             # JSON 配置读写 + AppPaths 路径解析
│   ├── Models.cs                    # 通用数据类（Account、VersionInfo 等）
│   ├── InstallerService.cs          # 原版 / Forge / Fabric 安装，BMCLAPI 镜像
│   ├── LoaderService.cs             # Fabric / Forge / Quilt Loader 版本枚举
│   ├── ModpackService.cs            # 整合包 zip 识别 + 导入 + mrpack 解析
│   ├── ExportService.cs             # 离线导出 + 最小导出 + manifest 生成
│   ├── IntegrityService.cs          # 文件完整性诊断 + RepairAsync 自动修复
│   ├── LaunchService.cs             # Minecraft 进程启动（ProcessStartInfo 构造）
│   ├── JavaService.cs               # Java 版本检测 + epsilon/gamma/beta 下载
│   ├── AuthService.cs               # 微软 OAuth + 离线 UUID 生成
│   ├── ModrinthService.cs           # Modrinth v2 API 客户端（搜索、安装、依赖）
│   ├── ResourceService.cs           # 原版资源 / assets 对象下载
│   ├── VersionService.cs            # 版本列表缓存 + meta 拉取
│   ├── UpdateService.cs             # GitHub Releases 自更新
│   ├── SkinService.cs               # 皮肤 / 披风 URL 生成
│   ├── ImageCache.cs                # 磁盘皮肤 / 图标缓存
│   ├── ThemeManager.cs              # 深浅色主题切换
│   ├── TranslateService.cs          # 多语言（zh-CN 为主）
│   └── TrayIcon.cs                  # 系统托盘（最小化到托盘、右键菜单）
│
└── UI/
    ├── Icons.cs                     # 内置 SVG 图标
    └── Ui.cs                        # 统一弹窗 / Toast / 对话框封装
```

---

## 🏗 架构设计

整体采用"**轻量 MVVM + 服务定位器**"模式，没有引入 CommunityToolkit.Mvvm 或 Prism 等重框架。每个 Page 自己管理数据，服务层全部静态，靠 `App` 实例持有状态。

### 页面层

继承自 `PageBase`，构造时注入需要的服务（通过静态类直接调用）。页面间切换由 `MainWindow` 的导航框架驱动。

**关键生命周期**：
```
构造函数    → 初始化 UI 组件
OnNavigated → 从 SettingsStore 读配置，从 App.Downloads 订阅任务变化
OnNavigatedFrom → 取消订阅，释放事件
```

**下载任务桥接**：`App.Downloads` 是一个 `Dictionary<string, DownloadTask>`，所有安装 / 导入 / 导出 / Modrinth 下载都会塞进这里。页面用 `DispatcherTimer 200ms` 轮询刷新进度条。

### 服务层

| 服务 | 类型 | 说明 |
|------|------|------|
| Net | `static` | 共享 HttpClient + GetJsonAsync / GetTextAsync 便捷方法 |
| SettingsStore | `sealed` | 单实例（DI 注入），负责 JSON 配置的 Load / Save |
| InstallerService | `static` | 下载原版 version.json、libraries、client.jar，内置 BMCLAPI 镜像替换 |
| LoaderService | `static` | 调 `meta.fabricmc.net`、`files.minecraftforge.net`、`maven.quiltmc.org` 获取 Loader 列表 |
| ModpackService | `static` | 识别 zip 内部格式（mrpack.index.json / modrinth.index.json / curseforge manifest / 含 mods/），导入时自动解包 + 复制 mods |
| ExportService | `static` | 两种导出模式。**manifest 用纯 C# 匿名对象构建 + JsonSerializer.Serialize**，彻底避免 JsonNode parent 冲突 |
| IntegrityService | `static` | DiagnoseAsync 扫描 jars / libraries / assets 三类缺失，RepairAsync 复用 Downloads 任务池 |
| LaunchService | `instance` | 持有 `Process`，构造 JVM 参数 → 组装 classpath → 启动 javaw.exe |
| JavaService | `instance` | 扫描常见 Java 安装路径 + 下载 Microsoft OpenJDK |
| AuthService | `static` | 微软 OAuth：`GET https://login.microsoftonline.com/consumers/oauth2/v2.0/devicecode` → 轮询 token → 交换 Minecraft access_token |
| ModrinthService | `static` | 直接调 Modrinth v2 REST API，不依赖第三方库 |
| UpdateService | `static` | 读 `version.txt` 或 GitHub Releases latest tag，比对 Version 属性 |
| TrayIcon | `instance` | 用 `System.Windows.Forms.NotifyIcon`（WPF 项目里引用 WinForms 是常规做法） |

### 核心数据模型

```csharp
// 整合包导出进度
sealed class ExportProgress {
    string Stage;      // "复制依赖库 120/340" / "复制资源对象" / "准备压缩"
    long Done, Total;  // 字节数进度
    int FileIndex, FileCount;
    double Percent => Done * 100.0 / Total;
}

// 完整性诊断结果
sealed class DiagnosisResult {
    int MissingJar;
    int MissingLibs;
    int BrokenAssets;
    bool NeedsRepair => MissingJar + MissingLibs + BrokenAssets > 0;
}

// Modrinth 模组详情
sealed class ModDetail {
    string Id, Slug, Title, Description;
    string? IconUrl;
    List<string> Categories;
    string LatestVersion;
    List<string> GameVersions;
    string Loader; // "fabric" / "forge" / "quilt"
}

// 下载任务（App.Downloads 的 Value）
class DownloadTask {
    string Id;        // guid
    DownloadKind Kind; // install / import / export / mod / update / repair
    string Label;     // 显示给用户的名称
    string? CurrentFile;
    long Done, Total;
    double Percent => ...;
    Task Task;
    CancellationTokenSource Cts;
}
```

---

## 📦 整合包格式

### 支持的导入格式

| 格式 | 识别特征 | 处理方式 |
|------|---------|---------|
| Modrinth `.mrpack` | `modrinth.index.json` 在 zip 根 | 解包 → 调 Modrinth API 拉完整依赖 → 复制 mods → 写 version.json |
| CurseForge FML | `manifest.json` 含 `minecraft.version + modLoaders` | 解包 → 识别 Forge / Fabric → 复制 mods |
| ZCL 离线导出 | `manifest.json` 含 `zclExport.mode = "offline"` | 解压 `.minecraft/` 到目标位置，补写 launcher_profiles.json |
| ZCL 最小导出 | `manifest.json` 含 `zclExport.mode = "minimal"` | 解压 → 调 IntegrityService.RepairAsync 自动补全核心文件 |
| 通用 zip | zip 内含 `mods/` 目录 | 导入为"纯模组版本"，需要用户手动装底层 loader |

### 离线导出（offline）

打包完整运行环境。接收方**解压 + 双击 ZCL.exe** 即可启动，全程无需联网。

```
zcl-<8字符SHA256>-offline.zip
├── ZCL.exe
├── manifest.json
└── .minecraft/
    ├── versions/<versionId>/<versionId>.json + <versionId>.jar
    ├── libraries/          ← 完整复制，按 path 递归建目录
    └── assets/             ← indexes + objects（从 assetIndex 枚举所有 hash 后复制）
```

**处理 inheritsFrom 链**：如果 version.json 声明 `"inheritsFrom": "1.21.4"`，ExportService 会递归收集 1.21.4、1.21.3… 所有父版本的 libraries + assetIndex，合并后一起打包。父版本缺失时自动从 BMCLAPI 下载原版 json + jar。

### 最小导出（minimal）

只存清单 + 用户文件。体积最小，但**接收方需要联网**走一次完整性补全。

```
zcl-<8字符SHA256>-minimal.zip
├── ZCL.exe
├── manifest.json
└── .minecraft/versions/<versionId>/
    ├── mods/
    ├── config/
    ├── saves/
    └── (其他用户数据目录)
```

导入时自动：
1. 读 manifest.json，知道需要哪些 libraries / assets / client jar
2. 调 IntegrityService.RepairAsync 补下载
3. 写 launcher_profiles.json
4. 删除 `.zcl-installed` 标记，下次启动还会再走一次完整性校验

### manifest.json 结构

**离线模式**：
```jsonc
{
  "zclExport": {
    "version": "1",
    "mode": "offline",
    "exportedAt": "2026-12-17T09:30:00.0000000+08:00",
    "versionId": "1.21.4-fabric-0.16.5",
    "rootDir": ".minecraft"
  },
  "clientJar": { "url": "...", "size": 123456789 },
  "libraries": [
    { "path": "com/google/code/gson/gson/2.8.9/gson-2.8.9.jar", "url": "...", "size": 26575 },
    // ... 所有库，包含 Fabric/Forge loader（从 name 字段自拼 path）
  ],
  "assets": [
    {
      "indexId": "18",
      "objects": [
        { "hash": "abc123...", "size": 1234 },
        // ... 完整 index 枚举
      ]
    }
  ],
  "_assetIndexesReferenced": [
    { "id": "18", "url": "...resources.download.minecraft.net..." }
  ]
}
```

**最小模式**：
```jsonc
{
  "zclExport": { "mode": "minimal", ... },
  "clientJar": { "url": "...", "size": ... },
  "libraries": [ /* 同上 */ ],
  "assets": {
    "indexId": "18",
    "indexContent": "{...完整 index.json 原文...}",
    "indexUrl": "..."
  }
}
```

---

## 🩺 完整性诊断与修复

`IntegrityService` 提供三步检查：

1. **client.jar** — `versions/<id>/<id>.jar` 是否存在且大小匹配
2. **libraries** — 遍历 `libraries` 数组，逐文件检查
3. **assets** — 读 index.json，比对 hash 对象文件

```csharp
var diag = await IntegrityService.DiagnoseAsync(gameDir, versionId, cts.Token);
// diag.NeedsRepair → true 表示有缺失

await IntegrityService.RepairAsync(gameDir, versionId, diag, App.Downloads, onProgress, cts.Token);
```

修复复用 `App.Downloads` 任务池，用户能在"下载中心"看到实时进度。

---

## 🔧 Fabric / Forge / Quilt 自动识别

Import / 安装流程里根据 version.json 的 `inheritsFrom` 和 `libraries[].name` 关键字判断 loader：

| 特征 | 判定 | 后续动作 |
|------|------|---------|
| `libraries` 含 `net.fabricmc:fabric-loader` | Fabric | 调 `meta.fabricmc.net/v2/versions/loader/<game>/<loader>` 拉完整 profile |
| `libraries` 含 `net.minecraftforge:forge` | Forge | 调 `files.minecraftforge.net/net/minecraftforge/forge/<ver>/<ver>-installer.jar` |
| `libraries` 含 `org.quiltmc:quilt-loader` | Quilt | 同上 |

Fabric profile 没有 `downloads.artifact.path` 字段，只有 `name` + `url`。ExportService 和 ModpackService 都用 `name.Split(':')` 自拼路径：
```
net.fabricmc:fabric-loader:0.16.5
→ net/fabricmc/fabric-loader/0.16.5/fabric-loader-0.16.5.jar
```

---

## 🌐 数据源镜像

| 资源 | 主地址 | 镜像 |
|------|--------|------|
| 原版 meta (versions/manifests) | `launchermeta.mojang.com` | `bmclapi2.bangbang93.com` |
| libraries | `libraries.minecraft.net` | `bmclapi2.bangbang93.com` |
| assets objects | `resources.download.minecraft.net` | 同上 |
| client jar | `piston-meta.mojang.com` | 同上 |
| Fabric | `meta.fabricmc.net` | — |
| Forge | `files.minecraftforge.net` | — |
| Quilt | `maven.quiltmc.org` | — |
| Modrinth | `api.modrinth.com` | — |

`InstallerService.MirrorLibraryUrl(url)` 统一做 BMCLAPI 替换，在国内环境下大幅加速。

---

## ☕ Java 运行时管理

`JavaService` 提供三个阶段：

1. **扫描本机** — 搜索 `C:\Program Files\Java`、`C:\Program Files\Microsoft\jdk`、用户 AppData、`%PATH%`
2. **版本检测** — 执行 `<javaw.exe> -version`，解析输出获取 major version
3. **自动下载** — 用户无合适 Java 时，弹框提示下载 Microsoft OpenJDK（epsilon 用于 24w09a+、gamma 用于 1.20+、beta 用于 1.17+）

启动 Minecraft 时把选定 javaw.exe 路径注入 `LaunchService`。

---

## 📂 便携化设计

**核心原则**：游戏数据 = exe 同级目录。

```
ZCL.exe
├── .minecraft/              ← 游戏数据（默认）
│   ├── versions/
│   ├── libraries/
│   ├── assets/
│   └── launcher_profiles.json
├── cache/                   ← 皮肤缓存、更新包
├── logs/                    ← launcher.log
└── settings.json            ← ZCL 配置
```

`AppPaths.RuntimeDir` 从 `Process.MainModule.FileName` 解析，第一启动时会清理旧版可能迁移到 AppData 的路径残留，但**不弹任何迁移弹窗**。

---

## ❓ FAQ

**Q：为什么只有 Windows x64？**  
A：WPF 是 Windows-only 框架。如果需要跨平台，可以等 WinUI 3 / Avalonia 版本，或者直接用 Electron 旧版。

**Q：为什么自包含版 126 MB 这么大？**  
A：WPF 依赖 PresentationFramework / DirectWrite / D3DCompiler 等，.NET Runtime 约占 70 MB，加上 WPF 框架 ≈ 50 MB。如果不想带 Runtime，用框架依赖版（0.7 MB），机器上装个 .NET 10 Desktop Runtime 就行。

**Q：支持离线启动吗？**  
A：**离线导出模式**打包的整合包可以完全离线启动，前提是 Java 已经装好（ZCL.exe 会检测 Java，必要时可以打个便携式 OpenJDK 进去）。

**Q：IntegrityService 和 InstallerService 有什么区别？**  
A：InstallerService 负责"从零装一个版本"，包括调 BMCLAPI 拉 manifest、枚举所有库、建目录；IntegrityService 负责"已有版本的体检"，扫 jar/libs/assets 三类缺失并复用 DownloadTask 池补下载。

---

## 🤝 贡献

欢迎 Fork + PR！

**提交前请验证**：
```powershell
dotnet build -c Verify     # 零错误
dotnet publish -c Verify   # 产物能跑
```

**设计约束**：
- 不要硬编码 `AppData` / 绝对路径，游戏数据统一走 `AppPaths.GameDirDefault`
- 下载相关的改动都走 `App.Downloads` 任务池，不要在后台偷偷 `Task.Run`
- JsonNode 赋值小心 parent 冲突 → 优先用 C# 匿名对象 + `JsonSerializer.Serialize`
- 新异常都要有明确 Message，落盘到 `logs/launcher.log`

**IDE 推荐**：Visual Studio 2022 17.12+ 或 Rider 2025.1+，都已原生支持 .NET 10 SDK-style 项目。

---

## 📄 开源协议

本项目基于 [MIT License](LICENSE) 开源。第三方依赖（.NET Runtime、WPF、System.Text.Json 等）遵循其各自协议，发布时已通过 dotnet publish 统一打包。

---

## ⚠️ 免责声明

本项目与 Mojang Studios / Microsoft 无关联。Minecraft 是 Mojang 的注册商标。启动器仅提供游戏管理功能，不包含任何游戏本体代码。用户需自行拥有合法 Minecraft 账号才能联机。
