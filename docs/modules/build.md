# build 模块

本页说明构建模块的职责边界、工具链配置、脚本任务与解决方案结构，供贡献者与维护者查阅。日常命令与风险提示见[构建与测试](../development/build.md)。

## 当前设计

`build.ps1` 负责在项目根目录解析本机工具链并驱动构建、测试与发布流程。默认构建配置为 `Debug`，发布配置为 `Release`，均可通过 `-Configuration` 参数覆盖。

### 工具链位置

项目不内置 SDK 或包缓存，统一使用本机工具链。下表列出各组件的位置与来源。

| 组件 | 位置 | 解析与设置方式 |
| --- | --- | --- |
| .NET SDK | `%ProgramFiles%\dotnet`（winget 管理） | `build.ps1` 依次查找 `PATH` 与 `%ProgramFiles%\dotnet\dotnet.exe` |
| NuGet 包目录 | `<nuget-cache-dir>\packages` | 本机用户级环境变量 `NUGET_PACKAGES` |
| NuGet HTTP 缓存 | `<nuget-cache-dir>\http-cache` | 本机用户级环境变量 `NUGET_HTTP_CACHE_PATH` |
| NuGet 插件缓存 | `<nuget-cache-dir>\plugins-cache` | 本机用户级环境变量 `NUGET_PLUGINS_CACHE_PATH` |

工具链解析与校验遵循以下规则：

- `global.json` 要求 .NET SDK 版本不低于 `10.0.404`，`rollForward` 设为 `latestFeature`，接受同一 `10.0` 系列内更新的补丁与功能段（如 `10.0.405`、`10.0.5xx`）。文件不限定 SDK 路径，未满足要求时通过 `errorMessage` 提示安装方法。
- `build.ps1` 在项目根目录执行 `dotnet --version` 校验 `global.json`。版本不满足时列出本机已安装的 SDK 并报错退出，不执行自动下载或安装。
- 若当前终端在环境变量设置前启动而缺少上述三个 `NUGET_*` 变量，`build.ps1` 会从 User 作用域读取并补齐；若仍未配置 `NUGET_PACKAGES`，则发出警告并回退至 `%USERPROFILE%\.nuget\packages`。
- `NuGet.config` 仅保留 `nuget.org` 作为包源，不设置 `globalPackagesFolder`。
- `Directory.Build.props` 统一配置 C# 语言版本、可空引用类型、构建版本号（`1.0.0`）以及卫星资源语言（`en`、`zh-Hans`）。

### 脚本任务

`build.ps1` 提供以下构建与维护任务。

| 任务 | 行为 |
| --- | --- |
| `build`（默认） | 以 `Debug` 配置执行 `dotnet build ChinoRepoManager.slnx` |
| `test` | 执行 `dotnet test ChinoRepoManager.slnx` |
| `run` | 构建桌面程序并启动可执行文件 |
| `publish` | 发布 `win-x64` 单文件（ReadyToRun、无调试符号）至 `dist/ChinoRepoManager/` |
| `publish -SelfContained` | 发布自带运行时并压缩的单文件至 `dist/ChinoRepoManager-sc/` |
| `clean` | 删除 `src` 与 `tests` 下的 `bin`、`obj` 以及整个 `dist` 目录 |
| `env` | 输出当前 SDK 信息与 `dotnet nuget locals all --list` |

默认 `publish` 产物为框架依赖型，目标机需安装 .NET 10 Desktop Runtime。发布清理所选输出目录时，会保留已有的 `config.yaml`、`config.yaml.multitag*.bak`、`cache.json`、`config.json` 与 `config.json.bak`；`clean` 任务则会删除整个 `dist` 目录，包含其中的配置与缓存文件。

### 解决方案结构

解决方案 `ChinoRepoManager.slnx` 包含三个工程，目录划分如下。

```text
ChinoRepoManager.slnx
├── src/ChinoRepoManager.Core/          net10.0 类库
├── src/ChinoRepoManager/               net10.0-windows WPF 程序
└── tests/ChinoRepoManager.Core.Tests/  xUnit 测试工程
```
