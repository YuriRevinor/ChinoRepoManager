# Chino Repo Manager

Windows 桌面小工具：一眼看清多个 git 仓库里有没有**未提交**的改动、有没有**未推送**的提交，按自定义标签分组，点一下就用 Git Extensions 打开。

> 状态：首版完成（核心库 + WPF 界面），可用 `./build.ps1 publish` 生成单文件 exe。

## 特点

- **便携**：配置（`config.yaml`，可手动编辑）和缓存（`cache.json`）都在程序所在目录，不写注册表和 `%APPDATA%`。
- **只读**：除了你手动点的 Fetch，不会对仓库执行任何修改操作；检查时不抢 git 的 index 锁。
- **推送目标可配置**：不只看上游分支。按"Chino Repo Manager 中的分支设置 → 仓库推送远端 → git `pushRemote` → git `pushDefault` → 上游 → origin"的顺序确定，并显示依据。
- **远端检查不下载**：用 `git ls-remote` 比对提交号，可以发现"远端有更新"。
- 识别子模块、嵌套仓库和 linked worktree，缩进显示在主仓库下。
- 除了扫描文件夹，也能**直接添加仓库**（工具栏按钮或把文件夹拖进窗口）；右键"从列表移除"，可在设置里恢复。
- 侧栏按状态（全部 / 需处理 / 远程更新）和标签两组筛选；"远程更新"列出可以拉取的仓库，适合跟踪只拉取不开发的仓库。
- 列表 / 卡片两种视图；右键仓库可直接设置标签，多选后可批量设置；可以给仓库起一个只在本程序里显示的名字；可以把某个分支设为不追踪。
- 右键菜单和详情面板可以在浏览器中打开 GitHub 远端的仓库首页。

## 扫描规则

在设置里添加的每个路径（白名单）都有"递归"开关：

- **递归**（默认，最多向下 6 层）：从该路径向下查找仓库（路径本身是仓库也算），也会进入仓库内部查找嵌套仓库和子模块。
- **不递归**：路径本身是仓库就只看它；不是仓库就只看它的下一级子文件夹。
- 两种情况下，linked worktree 都会显示在主仓库下面。

排除规则（黑名单）每行一个 glob，命中的文件夹整个跳过：

| 写法 | 含义 |
|---|---|
| `node_modules` | 任意位置名为 node_modules 的文件夹 |
| `*.cache` | 任意位置名字以 .cache 结尾的文件夹 |
| `D:/Sample/old` | 这个具体路径 |
| `**/build/out` | 任意位置的 build/out |
| `E:/Backup/*` | E:\Backup 下的每个子文件夹 |

## 构建

需要 PowerShell 7 和本机安装的 .NET 10 SDK（10.0.404 或更高，例如 `winget install Microsoft.DotNet.SDK.10`）。NuGet 包放在环境变量 `NUGET_PACKAGES` 指定的位置，未设置时用默认的 `%USERPROFILE%\.nuget\packages`。

```powershell
./build.ps1          # 构建
./build.ps1 test     # 测试
./build.ps1 run      # 运行
./build.ps1 publish  # 发布到 dist/ChinoRepoManager/
```

开发规范见 [AGENTS.md](AGENTS.md)，项目结构见 [INDEX.md](INDEX.md)。
