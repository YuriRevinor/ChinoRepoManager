<h1 align="center">Chino Repo Manager</h1>

<p align="center">
  <img src="src/ChinoRepoManager/Assets/ChinoRepoManager.png" width="128" height="128" alt="Chino Repo Manager">
</p>

<p align="center">
  中文 | <a href="README.en.md">English</a>
</p>

Chino Repo Manager 在 Windows 上集中显示多个 Git 仓库的未提交改动、未推送提交和远程更新。可按标签筛选仓库，在列表或卡片中查看结果。

## 特点

- 扫描目录或直接添加仓库，识别子模块、嵌套仓库和 linked worktree。
- 按仓库或分支指定推送目标，使用 `git ls-remote` 检查远端，无需下载对象。
- 批量设置两级标签，自定义显示名，从详情面板打开远端网页或 Git Extensions。

## 系统要求

使用 Windows x64、Git 和可写的程序目录。默认单文件需要 .NET 10 Desktop Runtime，自带运行时的版本可独立运行。Git Extensions 仅用于外部联动。

## 快速开始

1. 启动 `ChinoRepoManager.exe`。从源码运行时，先按[构建指南](docs/development/build.md)准备环境，在项目根目录执行 `./build.ps1 run`。
2. 单击**添加仓库**并选择仓库根目录，或将该目录拖入窗口。
3. 按 F5 刷新本地状态，在**需处理**中查看改动。单击**检查远端**后，可在**远程更新**中查看结果。

程序在可执行文件旁保存 `config.yaml` 和 `cache.json`，不写注册表或 `%APPDATA%`。程序直接执行的 Git 操作中，只有手动触发的 **Fetch** 会写入仓库。

## 扫描规则

批量发现仓库时，在**设置 → 扫描路径**添加目录。默认递归扫描 6 层，详见[配置扫描范围](docs/guide/repositories.md#配置扫描范围)。

## 构建

在项目根目录运行 `./build.ps1 publish` 可生成单文件。先查看[输出目录与清理风险](docs/development/build.md#生成部署文件)。维护者可从[项目地图](INDEX.md)和[项目协作规范](AGENTS.md)进入开发文档。

## 许可证

本项目基于 [GNU General Public License v3.0](LICENSE) 发布。
