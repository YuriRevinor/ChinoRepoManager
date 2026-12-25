# 构建与测试

本页供 Windows x64 开发者从源码运行、测试或生成便携程序。所有命令均在项目根目录的 PowerShell 7 中执行。

## 检查环境

安装 Git 和本机 .NET 10 SDK。`global.json` 要求 10.0.404 或同一 10.0 系列的更高版本。缺少 SDK 时，脚本列出已安装版本并报错，不会自动安装。可用 `winget install Microsoft.DotNet.SDK.10` 安装。

```powershell
./build.ps1 env
```

核对 SDK 和 NuGet 缓存位置，见[工具链位置](../modules/build.md#工具链位置)。直接运行 `dotnet` 前，如果终端早于用户变量设置时间启动，请重开终端或从 User 作用域补齐变量。缺少 `NUGET_PACKAGES` 时，默认包目录为 `%USERPROFILE%\.nuget\packages`。

## 构建并运行测试

按需选择以下命令。默认使用 Debug，可通过 `-Configuration Release` 切换。集成测试使用隔离的 Git 配置，在临时目录建立真实仓库。改动 Core 后须在提交前通过全部测试。

```powershell
./build.ps1          # 还原并构建解决方案
./build.ps1 test     # 运行所有测试
./build.ps1 run      # 构建并启动桌面程序
```

## 生成部署文件

默认使用 Release。两种模式均生成 `ChinoRepoManager.exe`。目标机已有 .NET 10 Desktop Runtime 时选第一条，否则选第二条。

> [!WARNING]
> 发布前备份输出目录。脚本清理所选目录时仅显式保留 `config.yaml`、`config.yaml.multitag*.bak`、`config.json`、`config.json.bak` 和 `cache.json`。请将其他文件（包括 `.broken` 副本）移出该目录。

```powershell
./build.ps1 publish                 # dist/ChinoRepoManager/
./build.ps1 publish -SelfContained  # dist/ChinoRepoManager-sc/
```

将可执行文件复制到可写目录。同一目录只运行一个实例。升级前退出程序并备份[配置文件](../guide/repositories.md#维护便携配置)。

## 清理构建目录

> [!WARNING]
> 清理会删除 `src` 和 `tests` 下的 `bin`、`obj` 及整个 `dist`，包括调试版和发布版的配置与缓存。执行前将所需文件备份到这些目录之外。

```powershell
./build.ps1 clean
```
