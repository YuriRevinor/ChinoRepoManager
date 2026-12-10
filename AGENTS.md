# AGENTS.md

Chino Repo Manager 的项目级开发规范、常用命令与操作约束。业务架构与模块设计见 [INDEX.md](INDEX.md) 和 `docs/`。

## 基本要求

- 需求或设计模糊不清时，先与用户商讨。
- 大改动（如改接口、改架构）在设计后停下，经用户确认再实现。

## 文档管理

### 结构

```
AGENTS.md         项目级开发规范、常用命令与操作约束
INDEX.md          项目地图（简介、技术栈、模块关系、模块导航表、领域术语与架构约束）
docs/
├── <模块>.md      当前设计 + 任务索引
└── <模块>/
    └── NNN-YYYYMMDD-名称.md   单次任务记录
```

模块较多时可按需分类或分层，自行判断。

### 流程

- 开始前读 AGENTS.md、INDEX 和相关模块文档，了解项目规范与当前设计。
- 严格按文档开发：需求 → 设计 → 实现 → 结果，每步完成即更新任务文档。
- 偏离设计时，先更新设计并说明原因。
- 琐碎修改无需详细记录。
- 完成后同步更新模块文档；涉及全局或跨模块变更时更新 INDEX。

### 规则

- AGENTS.md：记录项目级开发规范、常用命令与操作约束，不写业务架构和模块设计。
- INDEX.md：仅记录项目客观事实与跨模块导航（含模块职责、文档链接、代码路径与常见改动路由），不写开发流程和单模块内部细节；仅在模块增删、全局架构或术语变更时更新。
- <模块>.md：当前设计始终保持最新；任务索引列出每个任务的链接和一句话简介。
- 任务文档：包含需求、设计、实现（含改动文件及说明）、结果；完成后不再修改，后续变更开新任务。
- NNN 按模块递增，日期为创建日。

## 常用命令

所有命令在项目根目录的 PowerShell 7 中执行。`build.ps1` 使用本机安装的 .NET 10 SDK（不低于 `global.json` 的版本），找不到时报错并提示安装方法，不会自动下载。

| 命令 | 作用 |
|---|---|
| `./build.ps1` | 还原并构建（Debug） |
| `./build.ps1 test` | 运行全部测试（含调用真实 git 的集成测试） |
| `./build.ps1 run` | 构建并启动程序 |
| `./build.ps1 publish` | 发布到 `dist/ChinoRepoManager/`（单文件 exe，依赖 .NET 10 Desktop Runtime） |
| `./build.ps1 publish -SelfContained` | 发布到 `dist/ChinoRepoManager-sc/`（自带运行时，体积大） |
| `./build.ps1 clean` | 删除 bin、obj、dist |
| `./build.ps1 env` | 显示所用的 SDK 和 NuGet 缓存目录 |

也可以直接调用本机的 `dotnet`。NuGet 包缓存由本机用户级环境变量 `NUGET_PACKAGES`（`<nuget-cache-dir>\packages`）决定；在设置该变量之前打开的 shell 读不到它，要先从 User 作用域读出来设上（`build.ps1` 会自动这样做），否则包会落到 `%USERPROFILE%\.nuget\packages`。

## 操作约束

- **工具链用本机的**：.NET SDK 用本机安装的（`%ProgramFiles%\dotnet`），NuGet 缓存用本机的 `<nuget-cache-dir>`（`NUGET_PACKAGES`、`NUGET_HTTP_CACHE_PATH`、`NUGET_PLUGINS_CACHE_PATH`）；项目里不放 SDK 和包缓存，`NuGet.config` 不设 `globalPackagesFolder`。
- **便携**：程序只在 exe 所在目录读写文件（`config.yaml`、`cache.json`）；不写注册表、不写 `%APPDATA%`。允许只读注册表（如探测 Git Extensions 安装位置）。
- **对被监视的仓库只读**：除用户在界面上手动触发的 `git fetch` 外，不执行任何会改动仓库的 git 命令。git 调用一律经过 `GitRunner`（带 `GIT_OPTIONAL_LOCKS=0`、`GIT_TERMINAL_PROMPT=0`、超时与无窗口）。
- **分层**：`ChinoRepoManager.Core` 不得引用 WPF 或 Windows 专属 API；界面逻辑放在 `ChinoRepoManager`。
- **双语**：新增界面文字必须同时提供 `zh-CN` 与 `en-US`。
- **测试**：改动 Core 后运行 `./build.ps1 test`，全部通过再提交。集成测试用隔离的 git 配置，在临时目录建真实仓库。
- **代码风格**：C# 最新语言版本、启用可空引用；代码注释用英文，文档用中文。
- **提交**：提交信息用英文祈使句，说明改了什么、为什么。
