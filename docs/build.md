# build 模块

## 当前设计

### 工具链位置

| 内容 | 位置 | 由谁设置 |
|---|---|---|
| .NET SDK 10.0.404 | `.tool/dotnet/` | `build.ps1` 调用 `dotnet-install.ps1 -Version <global.json 版本> -InstallDir .tool/dotnet` |
| NuGet 包 | `.tool/nuget/packages/` | `NuGet.config` 的 `globalPackagesFolder`，以及 `build.ps1` 的 `NUGET_PACKAGES` |
| NuGet HTTP / 插件缓存 | `.tool/nuget/http-cache/`、`plugins-cache/` | `build.ps1` |
| dotnet CLI 主目录 | `.tool/dotnet-home/` | `build.ps1` 的 `DOTNET_CLI_HOME` |

- `global.json` 固定 SDK 版本（`rollForward: latestPatch`），并用 `.NET 10` 的 `sdk.paths` 让宿主优先在 `.tool/dotnet` 里找 SDK。
- `NuGet.config` 只保留 nuget.org 一个源。
- `Directory.Build.props` 统一语言版本、可空引用、版本号、卫星资源语言（en、zh-Hans）。

### build.ps1 任务

| 任务 | 行为 |
|---|---|
| `build`（默认） | `dotnet build ChinoRepoManager.slnx`，Debug |
| `test` | `dotnet test ChinoRepoManager.slnx` |
| `run` | 构建 App 并启动 exe |
| `publish` | `win-x64` 单文件、ReadyToRun、无调试符号，输出 `dist/ChinoRepoManager/`；默认依赖框架（需 .NET 10 Desktop Runtime） |
| `publish -SelfContained` | 自带运行时并压缩，输出 `dist/ChinoRepoManager-sc/` |
| `clean` | 删除 bin、obj、dist |

发布时保留输出目录里已有的 `config.yaml`、`cache.json`（以及迁移前的 `config.json` 和迁移留下的 `config.json.bak`）。

### 解决方案结构

```
ChinoRepoManager.slnx
├── src/ChinoRepoManager.Core/          net10.0 类库
├── src/ChinoRepoManager/               net10.0-windows WPF 程序
└── tests/ChinoRepoManager.Core.Tests/  xUnit
```

## 任务索引

| 任务 | 简介 |
|---|---|
| [001-20261204-初始化工具链与构建脚本](build/001-20261204-初始化工具链与构建脚本.md) | 在 `.tool` 装 SDK，建解决方案与三个项目，写 `build.ps1` |
| [002-20261205-项目改名](build/002-20261205-项目改名.md) | 项目由 RepoRadar 改名为 ChinoRepoManager（显示名 Chino Repo Manager） |
