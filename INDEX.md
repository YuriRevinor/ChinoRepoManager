# 项目地图

Chino Repo Manager 是 Windows x64 桌面工具：在配置的路径下发现多个 Git 仓库，检查每个仓库有没有未提交的改动、有没有未推送的提交，并按自定义标签分组显示；点击仓库可直接用 Git Extensions 打开。程序是便携的，所有配置都放在程序所在目录。

## 技术栈

| 项 | 选型 |
|---|---|
| 语言 / 运行时 | C# / .NET 10（本机安装的 SDK，不低于 10.0.404） |
| 界面 | WPF + WPF-UI 4.3（Fluent 风格）、CommunityToolkit.Mvvm 8.4 |
| Git 访问 | 调用系统 git.exe（不用 LibGit2Sharp） |
| 配置格式 | YAML（YamlDotNet 18.1）；缓存用 System.Text.Json |
| 测试 | xUnit 2.9 |
| 构建 | `build.ps1`；解决方案 `ChinoRepoManager.slnx` |

## 模块关系

```text
ChinoRepoManager (WPF 界面, net10.0-windows)
    │  引用
    ▼
ChinoRepoManager.Core (net10.0) ── 调用 ──> git.exe（系统安装）
    ▲
    │  引用
ChinoRepoManager.Core.Tests (xUnit)

ChinoRepoManager ── 启动 ──> GitExtensions.exe（系统安装）
build.ps1 ── 调用 ──> 本机 .NET SDK、NuGet 缓存（NUGET_PACKAGES）
```

## 模块导航

| 模块 | 职责 | 文档 | 代码路径 |
|---|---|---|---|
| build | 查找本机 SDK、构建、测试、发布 | [docs/modules/build.md](docs/modules/build.md) | `build.ps1`、`global.json`、`NuGet.config`、`Directory.Build.props` |
| core | 配置读写、仓库发现、本地状态、推送判断、远端检查、fetch | [docs/modules/core.md](docs/modules/core.md) | `src/ChinoRepoManager.Core/`、`tests/ChinoRepoManager.Core.Tests/` |
| ui | 主窗口、分组列表、详情面板、设置、双语、主题、Git Extensions 联动 | [docs/modules/ui.md](docs/modules/ui.md) | `src/ChinoRepoManager/` |

## 常见改动路由

| 想改的东西 | 去哪里 |
|---|---|
| 新增配置项 | `src/ChinoRepoManager.Core/Config/AppConfig.cs`，界面入口在 ui 模块的设置窗口 |
| 扫描规则（递归、黑名单、子模块、worktree） | `src/ChinoRepoManager.Core/Scanning/RepoDiscovery.cs`、`GlobSet.cs` |
| “未提交”/“未推送”的判断 | `src/ChinoRepoManager.Core/Scanning/RepoInspector.cs`、`Model/RepoModels.cs` |
| 调用 Git 的方式（环境变量、超时） | `src/ChinoRepoManager.Core/Git/GitRunner.cs`、`GitInstall.cs` |
| 界面文字 / 翻译 | `src/ChinoRepoManager/Localization/Strings.cs`（每个键同时给出 zh-CN 与 en-US） |
| 构建、发布参数 | `build.ps1` |

## 领域术语

| 术语 | 含义 |
|---|---|
| 扫描根（Root，白名单） | 用户配置的路径，可以是一个文件夹或一个仓库；带“递归”“深度”“默认标签”属性 |
| 排除规则（Excludes，黑名单） | glob 模式，命中的文件夹整枝跳过 |
| 工作树 / 仓库条目（RepoEntry） | 发现到的一个工作目录，类型为 Repository、Nested、Submodule、Worktree 之一 |
| 嵌套仓库（Nested） | 位于另一个仓库内部、但不是子模块的独立仓库 |
| linked worktree | `git worktree add` 创建的附加工作树，按仓库设置决定是否显示在主仓库下，默认不显示 |
| 推送目标（Push target） | 判断“是否已推送”时比对的 `remote/branch`，按固定优先级确定，可在 Chino Repo Manager 中按仓库/分支覆盖 |
| 未发布（Unpublished） | 推送目标分支在本地不存在（从未推送或未 fetch） |
| 远端检查 | 用 `git ls-remote` 只读比对远端分支的提交号，不下载内容 |
| 便携 | 配置文件与缓存都在 exe 所在目录 |
| 一级 / 二级标签 | 标签分两级；二级标签属于一个一级标签，名称只需在同一上级下唯一。每个仓库和扫描根最多一个标签，可为任一级；没有自有标签的仓库使用父仓库或扫描根的标签 |
| 标签路径（TagPath） | 引用标签的写法：一级为 `工作`，二级为 `工作/AI`；不区分大小写 |

## 架构约束

- Core 不依赖 WPF，可被测试与其他前端复用。
- 对被监视的仓库只读；唯一的写操作是用户手动触发的 `git fetch`（`git fetch --all` 会下载对象并更新远端跟踪引用）。
- 所有持久化文件位于程序目录：`config.yaml`（用户配置；旧版的 `config.json` 首次启动时自动迁移）、`cache.json`（上次扫描结果）。
- 构建使用本机安装的 .NET SDK 和本机 NuGet 缓存，项目内不放工具链。

## 文档导航

- [快速开始](README.md#快速开始)与[管理仓库](docs/guide/repositories.md)
- [构建与测试](docs/development/build.md)与[提交与发布规范](docs/development/release.md)
- [项目协作规范](AGENTS.md)与[文档规范](docs/development/docs-style.md)
- [路线图](docs/roadmap.md)
