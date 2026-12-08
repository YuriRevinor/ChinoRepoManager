# core 模块

`src/ChinoRepoManager.Core/`：配置、仓库发现、本地状态、推送判断、远端检查。不依赖 WPF。

## 当前设计

### 代码结构

| 文件 | 职责 |
|---|---|
| `Config/AppConfig.cs` | 配置模型：`AppConfig`、`ScanRoot`、`TagDefinition`、`RepoSettings`、`UiState` |
| `Config/ConfigStore.cs` | 用 YamlDotNet 读写程序目录下的 `config.yaml`；旧的 `config.json` 自动迁移；先写临时文件再替换 |
| `Config/JsonStore.cs` | 程序目录 `AppDirectory`；读写 `cache.json`；先写临时文件再替换 |
| `PathUtil.cs` | 路径规范化（完整路径、反斜杠、无尾分隔符、盘符大写）与比较 |
| `Git/GitInstall.cs` | 定位 git.exe |
| `Git/GitRunner.cs` | 启动 git 进程 |
| `Git/RemoteWebPage.cs` | 把远端地址转为仓库网页地址，去掉凭据：GitHub 支持 https / ssh / git / scp 形式；其他主机只支持 http(s)，用通用规则（去掉凭据、查询串、片段、末尾 `/` 和 `.git`） |
| `Git/GitDir.cs` | 不启动 git，直接从磁盘解析 `.git`（gitdir、commondir、进行中的操作、`.gitmodules`） |
| `Git/StatusParser.cs` | 解析 `git status --porcelain=v2 --branch -z` |
| `Model/RepoModels.cs` | `RepoEntry`、`RepoStatus`、`BranchStatus` 及枚举 |
| `Model/ScanCache.cs` | `cache.json` 的结构 |
| `Scanning/GlobSet.cs` | 排除规则匹配 |
| `Scanning/RepoDiscovery.cs` | 仓库发现 |
| `Scanning/RepoInspector.cs` | 本地检查、远端检查、fetch |

### 配置（config.yaml）

位于 exe 所在目录，YAML 格式，键名 camelCase，枚举写名称，null 不写，读取时忽略不认识的键。计算属性（`effectiveParallelism`、`isEmpty`）不写入。只有 `config.json` 时（旧版本）读它并写成 `config.yaml`，旧文件改名为 `config.json.bak`。主要字段：

| 字段 | 默认 | 说明 |
|---|---|---|
| `language` | `auto` | `auto` / `zh-CN` / `en-US` |
| `theme` | `system` | `system` / `light` / `dark` |
| `gitPath`、`gitExtensionsPath` | 空 | 空表示自动探测 |
| `doubleClickAction` | Folder | 双击 / Enter 仓库时：`Folder` 打开文件夹，`GitExtensions` 用 Git Extensions 打开 |
| `maxParallelism` | 0 | 0 = 自动（CPU 核数，限制在 2–16） |
| `refreshOnStartup` | true | 启动时自动做一次本地刷新 |
| `tagAddedRepos` | true | 在主窗口直接添加仓库时，加上左侧选中的标签 |
| `rememberTagFilter` | true | 关窗时把左侧选中的标签记到 `ui.selectedTag`（`AllTags`、`Untagged` 或 `tag:<路径>`），启动时恢复 |
| `countUntracked`、`countStash` | true | 未跟踪文件、stash 是否算"未提交"；被 ignore 的文件永远不算 |
| `pushScope` | `AllBranches` | 检查所有本地分支或仅当前分支，可按仓库覆盖 |
| `remoteCheckIntervalMinutes` | 0 | 定时远端检查，0 = 只手动 |
| `remoteTimeoutSeconds` | 20 | 单次 `ls-remote` 超时 |
| `roots` | 空 | 白名单：扫描根（`path`、`enabled`、`recursive`、`maxDepth`=6、`tags`） |
| `repositories` | 空 | 白名单：直接添加的仓库（`path`、`submodules`=false），不经扫描直接显示 |
| `hiddenRepos` | 空 | 已从列表移除的仓库路径；它们以及扫描到的下层仓库都不显示 |
| `excludes` | node_modules 等 | 黑名单 glob |
| `tags` | 空 | 标签定义（`name`、`color`、`parent`：一级标签名，空 = 一级）。仓库和扫描根用路径引用标签：`工作`、`工作/AI`；比较不区分大小写。加载时修复：名称里的 `/` 换成 `-`，上级不存在或本身是二级时降为一级，同路径去重 |
| `repos` | 空 | 按仓库路径的设置：`tags`、`pushScope`、`pushRemote`、`branchTargets`、`skipPushCheck`、`ignoredBranches`（不追踪的分支：列出但不比较、不报告）、`displayName`（只在本程序显示的名字）；空条目保存时自动删除 |
| `ui` | | 窗口位置大小、筛选开关、列表 / 卡片视图（`cardView`）、折叠状态（含侧栏收起的一级标签 `collapsedTags`）、侧栏选中的标签（`selectedTag`） |

读取失败时把原文件另存为 `config.yaml.broken` 并使用默认值。

### 仓库发现（RepoDiscovery）

扫描根的语义：

- **递归**（默认，`maxDepth` = 6，0 = 不限）：从根路径向下逐层遍历，根路径本身是仓库也算；找到仓库后继续进入它内部，找嵌套仓库和子模块，归到最近的父仓库下。
- **不递归**：根路径本身是仓库 → 只取这一个，不进入内部；根路径不是仓库 → 只看直接下一级子文件夹，是仓库就列出。
- **两种模式**下，linked worktree 都通过主仓库的 `git worktree list --porcelain` 挂到主仓库下；遍历时碰到的 linked worktree 不单独列出，避免重复。主仓库未被跟踪的 linked worktree 单独作为顶层条目显示。
- 排除规则命中的文件夹整枝跳过；`.git` 目录与符号链接/联接点不进入；隐藏和系统属性的文件夹照常扫描。
- 只有 `.git/worktrees` 目录存在时才调用 `git worktree list`，其余判断全部直接读磁盘。

类型判定：父仓库 `.gitmodules` 中列出的路径为 Submodule，否则为 Nested；没有父仓库的为 Repository。

直接添加的仓库（`repositories`）：

- 文件夹本身必须是仓库，不存在或不是仓库时报告 `Repository not found: <路径>`。
- 不受排除规则影响；不进入其内部找嵌套仓库；`submodules` 开启时按 `.gitmodules` 逐层加入已检出的子模块。linked worktree 照常挂上。
- 已被扫描根找到的仍属于那个扫描根（继承其标签）；只由直接添加得到的条目 `RootPath` 为空。`RepoEntry.Added` 标记是否在直接添加清单中。

已移除的仓库（`hiddenRepos`）：路径等于或位于其下的条目都去掉（worktree 也按路径判断），直接添加的仓库除外。

`RebuildAsync(config, current)`：不遍历磁盘，以当前列表中由扫描根找到的条目为基础，重新应用直接添加和已移除清单、建树、挂 worktree。界面添加或移除仓库时用它；与完整扫描结果一致（有测试覆盖）。

排除规则语法：不含 `/` 的模式匹配任意位置的文件夹名（如 `node_modules`、`*.cache`）；含 `/` 的模式匹配完整路径（如 `D:/Sample/old`、`**/build/out`、`E:/Backup/*`）；不区分大小写，`*` 不跨目录，`**` 跨目录，`#` 开头为注释。

### 本地检查（InspectAsync，不联网）

1. 从磁盘读进行中的操作（合并、变基、cherry-pick、revert、bisect）。
2. `git status --porcelain=v2 --branch -z --ignore-submodules=dirty --untracked-files=normal|no [--show-stash]`
   - 子模块内部的改动由子模块自己报告；父仓库只报告子模块指向的提交变化。
   - linked worktree 不统计 stash（与主仓库共享）。
   - 统计暂存、未暂存、未跟踪、冲突、stash；记录前 300 个改动文件。
3. 推送判断（仓库设置 `skipPushCheck` 时照常比较，只把 `PushIgnored` 置为 true，不报告未推送）：一次 `for-each-ref` 取全部本地分支与远端跟踪分支，一次 `git config --get-regexp` 取远端列表与推送配置；同时把能识别的远端地址（GitHub 各形式、其他主机的 http(s)）转为网页地址存入 `RemotePages`（只存网页地址，原始地址可能带凭据，不进缓存）。
4. 检查范围：`AllBranches` 或 `CurrentBranch`（仓库设置优先于全局）；linked worktree 只检查自己当前的分支。
5. 每个分支的推送目标，先命中先用：
   1. Chino Repo Manager 中该分支的设置（`branchTargets`）
   2. Chino Repo Manager 中该仓库的推送远端（`pushRemote`），分支同名
   3. git `branch.<b>.pushRemote`，分支同名
   4. git `remote.pushDefault`，分支同名
   5. 上游分支（`branch.<b>.remote/merge`）
   6. `origin`，或唯一的远端，分支同名
   7. 有多个远端且以上都没有：与所有远端比较（`--not --remotes`）
6. 比较：目标提交号相同 → Synced；目标存在 → `rev-list --left-right --count` 得领先/落后；目标不存在 → Unpublished，领先数为该远端所有分支都没有的提交数；仓库没有远端 → NoRemote（算未推送，可按仓库关闭）。
7. 游离 HEAD：统计只有 HEAD 能到达的提交（`--not --branches --remotes`），大于 0 算未推送。
8. 上次远端检查的结果在分支提交号与目标都没变时保留。

"未提交" = 暂存 + 未暂存 + 冲突 > 0，或（开启时）未跟踪 > 0、stash > 0，或有进行中的操作。
"未推送" = 任一分支领先 / 分叉 / 无远端 / 未发布且有独有提交，或远端检查发现本地领先，或游离 HEAD 有独有提交；`PushIgnored` 时一律不算。
侧栏"远程更新"（`HasUpstreamUpdates`）= 任一被检查分支的推送目标有本地没有的提交：本地记录的落后数 > 0，或远端检查结果为 RemoteAhead / Diverged / RemoteHasUnknownCommits。不受 `skipPushCheck` 影响。

### 远端检查（CheckRemoteAsync，只读）

- 对推送目标涉及的每个远端并发执行 `git ls-remote --heads <remote>`（超时可配）。
- 远端提交号与本地相同 → InSync；远端没有该分支 → MissingOnRemote；本地已有该远端提交 → 用 `rev-list` 得出 LocalAhead / RemoteAhead / Diverged；本地没有该提交 → RemoteHasUnknownCommits（"远端有更新"）。
- 失败的远端记为 Error 并附 git 的错误信息。

### fetch（FetchAsync）

`git fetch --all`，超时 5 分钟，只由用户在界面上手动触发。

### 调用 git（GitRunner / GitInstall）

- git 位置：配置路径 → PATH → `Program Files\Git\cmd`。若找到的是 Git for Windows 的 `cmd\git.exe` 或 `bin\git.exe` 启动器，直接启动 `mingw64\bin\git.exe`，并像启动器一样把 `mingw64\bin;usr\bin` 加到 PATH，每次调用少起一个进程。
- 统一参数：`--no-pager -c core.quotepath=false -c color.ui=false`。
- 环境变量：`GIT_OPTIONAL_LOCKS=0`（不抢 index 锁）、`GIT_TERMINAL_PROMPT=0`、`GCM_INTERACTIVE=never`（不弹凭据输入）。
- 无窗口、stdin 立即关闭；超时后结束整个进程树。

## 任务索引

| 任务 | 简介 |
|---|---|
| [001-20261204-核心库首版](core/001-20261204-核心库首版.md) | 配置、发现、本地状态、推送判断、远端检查、fetch，以及 21 个测试 |
| [002-20261205-配置改用YAML](core/002-20261205-配置改用YAML.md) | 配置文件改为 `config.yaml`（YamlDotNet），旧 `config.json` 自动迁移 |
| [003-20261205-分支不追踪](core/003-20261205-分支不追踪.md) | 按仓库把分支设为不追踪，不报告它的未推送和远程更新 |
| [004-20261208-通用https远端网页](core/004-20261208-通用https远端网页.md) | 非 GitHub 的 http(s) 远端也转为网页地址（通用规则）；`GitHubPages` 改名 `RemotePages` |
| [ui/002-20261205-直接添加仓库](ui/002-20261205-直接添加仓库.md) | （跨模块）`repositories`、`hiddenRepos`、`RebuildAsync` |
| [ui/003-20261205-侧栏筛选与上游更新](ui/003-20261205-侧栏筛选与上游更新.md) | （跨模块）`HasUpstreamUpdates`；`skipPushCheck` 改为只不报告未推送 |
| [ui/008-20261205-浏览器打开远程仓库](ui/008-20261205-浏览器打开远程仓库.md) | （跨模块）读取远端时记录 GitHub 首页地址（`GitHubRemote`、`RepoStatus.GitHubPages`） |
| [ui/011-20261205-添加仓库带上选中标签](ui/011-20261205-添加仓库带上选中标签.md) | （跨模块）配置项 `tagAddedRepos` |
| [ui/014-20261205-两级标签](ui/014-20261205-两级标签.md) | （跨模块）`TagPath`、`tags[].parent`、`ui.collapsedTags`、`TagTree()` |
| [ui/016-20261205-双击行为设置](ui/016-20261205-双击行为设置.md) | （跨模块）配置项 `doubleClickAction` |
| [ui/017-20261205-记住选中的标签](ui/017-20261205-记住选中的标签.md) | （跨模块）配置项 `rememberTagFilter`、`ui.selectedTag` |
