# core 模块

本页说明 `src/ChinoRepoManager.Core/` 核心库的架构职责、配置模型、仓库发现与状态检查机制，供贡献者与维护者查阅。核心库面向 `net10.0`，不依赖 WPF 或 Windows 专属界面 API。

## 当前设计

核心库负责配置与缓存读写、仓库树发现、本地状态检查、推送目标解析、只读远端检查与手动 `git fetch`。所有 Git 子进程调用均由 `GitRunner` 统一管理。

### 代码结构

核心库按配置、Git 交互、数据模型与扫描检查四个领域组织，下表列出各源码文件的职责。

| 文件 | 职责 |
| --- | --- |
| `Config/AppConfig.cs` | 定义 `AppConfig`、`ScanRoot`、`TagDefinition`、`RepoSettings` 与 `UiState` 模型 |
| `Config/TagPath.cs` | 解析、规范化与比较两级标签路径 |
| `Config/ConfigStore.cs` | 使用 YamlDotNet 读写 `config.yaml`，处理旧版 `config.json` 自动迁移 |
| `Config/JsonStore.cs` | 提供程序目录 `AppDirectory`，原子读写 `cache.json` |
| `PathUtil.cs` | 规范化路径（完整路径、反斜杠、去除末尾分隔符、大写盘符）并比较 |
| `Git/GitInstall.cs` | 按优先级探测本机 `git.exe` 路径 |
| `Git/GitRunner.cs` | 统一启动并管理 Git 子进程与超时控制 |
| `Git/RemoteWebPage.cs` | 将远端地址转换为去除凭据的仓库网页地址 |
| `Git/GitDir.cs` | 直接读取磁盘 `.git` 结构、进行中操作与 `.gitmodules` |
| `Git/StatusParser.cs` | 解析 `git status --porcelain=v2 --branch -z` 输出 |
| `Model/RepoModels.cs` | 定义 `RepoEntry`、`RepoStatus`、`BranchStatus` 及相关枚举 |
| `Model/ScanCache.cs` | 定义 `cache.json` 的缓存结构 |
| `Scanning/GlobSet.cs` | 编译并匹配排除规则的 glob 模式 |
| `Scanning/RepoDiscovery.cs` | 执行仓库发现、工作树挂载与内存列表重建 |
| `Scanning/RepoInspector.cs` | 执行本地状态检查、远端检查与手动获取 |

其中，`ConfigStore` 与 `JsonStore` 均采用先写临时文件再替换的方式保存，以降低写入中断损坏文件的风险。`RemoteWebPage` 对 GitHub 远端支持 HTTPS、SSH、`git://` 与 SCP 写法；对其他主机仅支持 HTTP 与 HTTPS，按通用规则去除凭据、查询串、片段、末尾 `/` 与 `.git`。

### 配置文件

`config.yaml` 位于可执行文件所在目录，采用 camelCase 键名，枚举以名称序列化，省略 `null` 值与计算属性（`effectiveParallelism`、`isEmpty`），反序列化时忽略未识别的键。仅存在旧版 `config.json` 时，程序启动后自动迁移并生成 `config.yaml`，同时将旧文件重命名为 `config.json.bak`。

下表列出 `config.yaml` 的主要配置项与默认值。

| 字段 | 默认值 | 说明 |
| --- | --- | --- |
| `version` | `1` | 配置格式版本 |
| `language` | `auto` | 界面语言，可选 `auto`、`zh-CN`、`en-US` |
| `theme` | `system` | 界面主题，可选 `system`、`light`、`dark` |
| `gitPath`、`gitExtensionsPath` | 空 | 外部工具路径，留空时自动探测 |
| `doubleClickAction` | `Folder` | 双击或按 Enter 的行为，可选 `Folder` 或 `GitExtensions` |
| `maxParallelism` | `0` | 最大并发数，`0` 表示按 CPU 核数自动计算并限制在 `2–16` |
| `refreshOnStartup` | `true` | 启动时自动执行一次本地刷新 |
| `tagAddedRepos` | `true` | 从主窗口直接添加仓库时附带侧栏当前选中的标签 |
| `rememberTagFilter` | `true` | 关闭窗口时保存侧栏选中标签并在启动时恢复 |
| `countUntracked`、`countStash` | `true` | 未跟踪文件或 stash 是否计入未提交状态，忽略文件永不计入 |
| `pushScope` | `AllBranches` | 推送检查范围，可选 `AllBranches` 或 `CurrentBranch` |
| `remoteCheckIntervalMinutes` | `0` | 定时远端检查间隔（分钟），`0` 表示仅手动触发 |
| `remoteTimeoutSeconds` | `20` | 单次 `git ls-remote` 超时时间（秒） |
| `roots` | 空 | 扫描根白名单，含 `path`、`enabled`、`recursive`、`maxDepth` 与 `tags` |
| `repositories` | 空 | 直接添加的仓库清单，含 `path` 与 `submodules`（默认 `false`） |
| `hiddenRepos` | 空 | 已从列表移除的仓库路径清单 |
| `excludes` | 内置列表 | 排除目录的 glob 规则 |
| `tags` | 空 | 两级标签定义清单 |
| `repos` | 空 | 按仓库路径保存的独立设置 |
| `ui` | 默认布局 | 窗口尺寸、视图、筛选与折叠状态 |

部分复合字段的规则如下：

- **默认排除规则（`excludes`）**：包含 `node_modules`、`.venv`、`venv`、`__pycache__`、`.vs`、`$RECYCLE.BIN` 与 `System Volume Information`。
- **标签定义（`tags`）**：每项包含 `name`、`color` 与 `parent`（留空为一级标签）。仓库与扫描根以路径引用标签（如 `工作`、`工作/AI`），比较不区分大小写。加载时自动将名称中的 `/` 替换为 `-`，若上级不存在或上级本身为二级标签则降为一级，并对同路径去重。
- **仓库独立设置（`repos`）**：支持配置 `tags`、`pushScope`、`pushRemote`、`branchTargets`、`skipPushCheck`、`ignoredBranches`（列出但不比较、不报告的分支）与 `displayName`（仅在本程序显示的别名）。保存时自动清理空条目。
- **界面状态（`ui`）**：默认窗口尺寸为 `1440 × 860`，详情面板宽 `380`，默认按标签分组并采用列表视图；同时记录窗口位置、最大化状态、卡片视图开关（`cardView`）、侧栏折叠的一级标签（`collapsedTags`）以及侧栏选中标签（`selectedTag`，取值为 `AllTags`、`Untagged` 或 `tag:<路径>`）。

配置文件读取异常时，程序回退至默认配置，并尝试将原文件复制为同名加 `.broken` 后缀的副本。具体恢复步骤见[维护便携配置](../guide/repositories.md#维护便携配置)。

### 仓库发现

`RepoDiscovery` 结合扫描根、直接添加清单与已移除清单构建仓库树。

#### 扫描根模式

扫描根（`roots`）按 `recursive` 设置决定遍历范围，默认 `maxDepth` 为 `6`（`0` 表示不限层数）：

- **递归模式（默认）**：从根路径起逐层遍历，根路径本身为仓库时一并收录；发现仓库后继续进入其内部查找子模块与嵌套仓库，并归属至最近的父仓库。
- **非递归模式**：根路径本身为仓库时仅收录该仓库且不继续深入；否则仅检查直接子目录，收录其中的仓库。
- **公共规则**：命中排除规则的目录整枝跳过；跳过 `.git` 目录与符号链接或联接点；隐藏与系统属性目录正常扫描。父仓库 `.gitmodules` 中声明的路径判定为 `Submodule`，其余内部仓库判定为 `Nested`，无父仓库的条目判定为 `Repository`。
- **linked worktree 处理**：仅当主仓库存在 `.git/worktrees` 目录时调用 `git worktree list --porcelain`，将关联工作树挂载至主仓库下，遍历时遇到的关联工作树不重复列出；主仓库未被收录的关联工作树作为顶层条目显示。

#### 直接添加与列表重建

直接添加的仓库（`repositories`）与已移除清单（`hiddenRepos`）遵循以下规则：

- 直接添加的路径必须指向有效仓库根目录，否则记录错误 `Repository not found: <路径>`。该清单不受排除规则影响，不搜索嵌套仓库；开启 `submodules` 时按 `.gitmodules` 逐层加入已检出的子模块，linked worktree 正常挂载。
- 同时被扫描根发现的仓库仍归属对应扫描根并继承其标签；仅通过直接添加收录的条目 `RootPath` 为空，`RepoEntry.Added` 标记其来源。
- 路径等于或位于 `hiddenRepos` 之下的扫描结果（含对应路径的 worktree）均被过滤，直接添加清单中的仓库不受此过滤影响。
- 界面增删仓库时调用 `RebuildAsync(config, current)`，直接基于当前已扫描条目重新应用 `repositories` 与 `hiddenRepos`、重建父子层级并挂载 worktree，无需重新遍历磁盘，结果与完整扫描一致。

#### 排除规则语法

`GlobSet` 按路径是否包含 `/` 区分匹配方式，匹配均不区分大小写，`*` 不跨目录，`**` 跨目录，`#` 开头为注释：

- 不含 `/` 的模式匹配任意层级的文件夹名，例如 `node_modules`、`*.cache`。
- 含 `/` 的模式匹配完整路径，例如 `D:/Sample/old`、`**/build/out`、`E:/Backup/*`。

### 本地检查

`RepoInspector.InspectAsync` 在本地完成状态与推送评估，步骤如下：

1. 直接读取 `.git` 目录判断进行中的操作（合并、变基、cherry-pick、revert、bisect）。
2. 执行 `git status --porcelain=v2 --branch -z --ignore-submodules=dirty --untracked-files=normal|no [--show-stash]`，统计暂存、未暂存、未跟踪、冲突与 stash 数量，并记录前 300 个改动文件。子模块内部改动由子模块自身报告，父仓库仅报告子模块指针提交变化；linked worktree 与主仓库共享 stash，不重复统计。
3. 执行一次 `git for-each-ref` 获取全部本地分支与远端跟踪分支，并执行一次 `git config --get-regexp` 获取远端列表与推送配置。同时通过 `RemoteWebPage` 将可识别的远端地址转为网页地址存入 `RemotePages`，原始地址不写入缓存。若仓库开启 `skipPushCheck`，仍执行分支比对，仅将 `PushIgnored` 置为 `true` 且不报告未推送。
4. 按检查范围（仓库设置优先于全局 `pushScope`）确定待检查分支；linked worktree 仅检查自身当前分支，处于 `ignoredBranches` 中的分支跳过比较与报告。
5. 按以下优先级确定每个分支的推送目标（首个命中生效）：
   1. 本程序中该分支的独立配置（`branchTargets`）。
   2. 本程序中该仓库的推送远端（`pushRemote`）同名分支。
   3. Git 配置 `branch.<b>.pushRemote` 同名分支。
   4. Git 配置 `remote.pushDefault` 同名分支。
   5. Git 上游分支（`branch.<b>.remote` 与 `merge`）。
   6. `origin` 或唯一远端的同名分支。
   7. 存在多个远端且以上均未命中时，以 `--not --remotes` 与全部远端比较。
6. 比对分支提交：目标提交号一致记为 `Synced`；目标存在时通过 `rev-list --left-right --count` 计算领先与落后提交数；目标不存在记为 `Unpublished`，领先数取该远端所有分支均不包含的提交数；仓库无远端时记为 `NoRemote`（计入未推送，可按仓库关闭）。
7. 游离 HEAD 状态下，通过 `--not --branches --remotes` 统计仅由 `HEAD` 可达的提交，数量大于 `0` 时计入未推送。
8. 若分支提交号与推送目标均未变化，则保留上次远端检查结果。

综合状态判定规则如下：

- **未提交**：暂存、未暂存或冲突数大于 `0`；或启用对应开关时未跟踪文件或 stash 大于 `0`；或存在进行中的 Git 操作。
- **未推送**：任一被检查分支处于领先、分叉、无远端或含独有提交的未发布状态，或远端检查发现本地领先，或游离 HEAD 含独有提交。`PushIgnored` 为 `true` 时一律不计入未推送。
- **远程更新（`HasUpstreamUpdates`）**：任一被检查分支本地记录的落后数大于 `0`，或远端检查结果为 `RemoteAhead`、`Diverged`、`RemoteHasUnknownCommits`。该标记不受 `skipPushCheck` 影响。

### 远端检查

`RepoInspector.CheckRemoteAsync` 通过只读命令比对远端最新提交：

- 对推送目标涉及的每个远端并发执行 `git ls-remote --heads <remote>`，受 `remoteTimeoutSeconds` 限制。
- 远端提交号与本地一致记为 `InSync`；远端无该分支记为 `MissingOnRemote`；本地已存在该远端提交时调用 `rev-list` 判定为 `LocalAhead`、`RemoteAhead` 或 `Diverged`；本地缺少该提交时记为 `RemoteHasUnknownCommits`。
- 远端访问失败时记为 `Error` 并保留 Git 错误输出。

### 手动获取

`RepoInspector.FetchAsync` 执行 `git fetch --all`，超时时间为 5 分钟。该操作仅由用户在界面手动触发，是核心库对被监视仓库执行的唯一写操作。

### Git 进程管理

`GitInstall` 与 `GitRunner` 负责定位和隔离 Git 执行环境：

- **路径探测**：用户指定的 `gitPath` 无效时直接返回失败；留空时依次查找 `PATH`、`%ProgramFiles%\Git\cmd` 与 `%LOCALAPPDATA%\Programs\Git\cmd`。若定位到 Git for Windows 的 `cmd\git.exe` 或 `bin\git.exe` 启动器，则直接调用 `mingw64\bin\git.exe` 并将 `mingw64\bin;usr\bin` 加入子进程 `PATH`，减少一层启动器进程开销。
- **统一参数**：所有调用附加 `--no-pager -c core.quotepath=false -c color.ui=false`。
- **隔离环境**：注入 `GIT_OPTIONAL_LOCKS=0`（避免争用 index 锁）、`GIT_TERMINAL_PROMPT=0` 与 `GCM_INTERACTIVE=never`（禁止弹出凭据交互）。
- **进程控制**：以无窗口方式启动并立即关闭标准输入，超时后终止整个进程树。

## 任务索引

以下任务影响核心库，原模块编号对应关系见[历史任务编号对照](../task-map.md)。

| 任务 | 对本模块的影响 |
| --- | --- |
| [002-20261204-核心库首版](../tasks/002-20261204-核心库首版.md) | 实现配置读写、仓库发现、本地检查、推送判断、远端检查、手动获取及 21 个测试 |
| [004-20261205-项目改名](../tasks/004-20261205-项目改名.md) | 将核心库工程与命名空间更名为 `ChinoRepoManager.Core` |
| [005-20261205-配置改用YAML](../tasks/005-20261205-配置改用YAML.md) | 改用 YamlDotNet 读写 `config.yaml`，并支持旧版 `config.json` 自动迁移 |
| [006-20261205-分支不追踪](../tasks/006-20261205-分支不追踪.md) | 支持按仓库配置 `ignoredBranches`，跳过对应分支的推送与远程更新报告 |
| [007-20261205-直接添加仓库](../tasks/007-20261205-直接添加仓库.md) | 新增 `repositories`、`hiddenRepos` 配置与 `RebuildAsync` 内存重建逻辑 |
| [008-20261205-侧栏筛选与上游更新](../tasks/008-20261205-侧栏筛选与上游更新.md) | 新增 `HasUpstreamUpdates` 判定；`skipPushCheck` 改为仅屏蔽未推送报告 |
| [009-20261205-卡片视图与右键标签](../tasks/009-20261205-卡片视图与右键标签.md) | 在 `UiState` 中新增 `cardView` 字段保存视图模式 |
| [011-20261205-仓库显示名](../tasks/011-20261205-仓库显示名.md) | 在 `RepoSettings` 中新增 `displayName` 字段 |
| [013-20261205-浏览器打开远程仓库](../tasks/013-20261205-浏览器打开远程仓库.md) | 新增 `GitHubRemote` 与 `RepoStatus.GitHubPages` 记录去除凭据的远端首页地址 |
| [016-20261205-添加仓库带上选中标签](../tasks/016-20261205-添加仓库带上选中标签.md) | 在 `AppConfig` 中新增 `tagAddedRepos` 配置项 |
| [019-20261205-两级标签](../tasks/019-20261205-两级标签.md) | 新增 `TagPath`、`tags[].parent`、`ui.collapsedTags` 与 `TagTree()` |
| [021-20261205-双击行为设置](../tasks/021-20261205-双击行为设置.md) | 在 `AppConfig` 中新增 `doubleClickAction` 配置项 |
| [022-20261205-记住选中的标签](../tasks/022-20261205-记住选中的标签.md) | 新增 `rememberTagFilter` 与 `ui.selectedTag` 配置项 |
| [023-20261208-通用https远端网页](../tasks/023-20261208-通用https远端网页.md) | 扩展非 GitHub 主机的 HTTP/HTTPS 远端网页解析，更名为 `RemoteWebPage` 与 `RemotePages` |
