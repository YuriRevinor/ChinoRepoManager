# build 模块

## 当前设计

### 工具链位置

| 内容 | 位置 | 由谁设置 |
|---|---|---|
| .NET SDK | 本机安装（`%ProgramFiles%\dotnet`，winget 管理） | `build.ps1` 先找 PATH 上的 `dotnet`，再找 `%ProgramFiles%\dotnet\dotnet.exe` |
| NuGet 包 | `<nuget-cache-dir>\packages` | 本机用户级环境变量 `NUGET_PACKAGES` |
| NuGet HTTP / 插件缓存 | `<nuget-cache-dir>\http-cache`、`plugins-cache` | `NUGET_HTTP_CACHE_PATH`、`NUGET_PLUGINS_CACHE_PATH` |

- `global.json` 要求 SDK 不低于 `10.0.404`（`rollForward: latestFeature`，即接受 10.0 内更新的补丁和功能段，例如 10.0.405、10.0.5xx），不限定 SDK 所在目录；找不到时 `errorMessage` 提示安装方法。
- `build.ps1` 在项目根目录执行 `dotnet --version` 检查 `global.json` 能否满足，不满足时列出本机已装的 SDK 并报错；不下载、不安装任何东西。
- 当前 shell 若读不到上面三个 `NUGET_*` 变量（变量设置之前打开的 shell），`build.ps1` 从 User 作用域读出来补上；仍没有 `NUGET_PACKAGES` 时给出警告（包会进 `%USERPROFILE%\.nuget\packages`）。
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
| `env` | 显示 SDK 信息和 `dotnet nuget locals all --list` |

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
| [003-20261210-改用本机SDK与NuGet缓存](build/003-20261210-改用本机SDK与NuGet缓存.md) | 删除 `.tool`，改用本机 .NET SDK 和 `<nuget-cache-dir>` 缓存 |
