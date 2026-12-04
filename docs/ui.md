# ui 模块

`src/RepoRadar/`：WPF 程序（WPF-UI 4.3、CommunityToolkit.Mvvm 8.4），MVVM 结构，依赖 `RepoRadar.Core` 做发现与检查。

## 当前设计

### 主窗口

- **工具栏**：刷新（F5，重新发现 + 本地检查）、检查远端（所有仓库并发 `ls-remote`）、停止、搜索框（Ctrl+F，按名称、路径、分支过滤，Esc 清空）、"仅显示有问题"、"按标签分组"、设置。
- **横幅**（InfoBar）：找不到 git、刷新出错等提示。
- **左侧栏**：固定视图"全部 / 有问题 / 未打标签"，下面是标签列表（颜色点、仓库数、问题数）。点击即筛选中间列表。
- **中间列表**：平铺的混合行（组标题行 + 仓库行），由 `RowStyleSelector` 区分样式。
  - 列：状态色条 / 名称（名称后跟标签，下方是路径）/ 分支 130 / 工作区 180 / 推送 180。
  - 状态色按优先级：错误或冲突（红）> 未提交（橙）> 未推送（蓝）> 远端有更新（青）> 干净（绿）。
  - 子模块、worktree、嵌套仓库缩进显示在父仓库下，带类型小标签；父仓库可折叠，折叠后显示子项问题数。
  - 开启"按标签分组"时按标签分组，组可折叠；一个仓库属于多个标签时出现在每个组里；没有标签的归入"未打标签"组。
  - 没有扫描路径时显示空状态和"添加扫描路径"按钮。
- **右侧详情面板**（可拖动调宽）：标题与操作按钮（Git Extensions、提交、推送、拉取、文件夹、终端）、错误、工作区（计数 + 最多 300 条改动文件）、分支与推送（每个分支的推送目标、来源、领先 / 落后、远端检查结果，推送目标可改）、仓库推送设置（推送远端、检查范围、跳过推送检查）、标签（自有标签可删，继承标签浅色显示，可选已有标签或输入新标签）。
- **状态栏**：仓库数、未提交、未推送、远端有更新、上次刷新时间与耗时；进行中显示进度条。
- 窗口位置、大小、最大化、详情宽度、"仅显示有问题"、"按标签分组"、折叠状态都存入 `config.json` 的 `ui` 节。

### 交互

- 双击行或按 Enter：`GitExtensions.exe browse <路径>`；双击折叠按钮不触发。
- 右键菜单：Git Extensions 打开 / 提交 / 推送 / 拉取；刷新此仓库；检查此仓库的远端；Fetch（`git fetch --all`）；打开文件夹；打开终端；复制路径。
- 提交、推送、拉取以仓库目录为工作目录启动 Git Extensions。
- 打开终端：有 Windows Terminal 时用 `wt -d <路径>`，否则用 pwsh / powershell。
- Git Extensions 路径：配置值 → 注册表 `HKCU`、`HKLM`（64 / 32 位）`Software\GitExtensions\InstallDir`（只读）→ `%ProgramFiles%\GitExtensions`。找不到时详情面板提示去设置里指定。

### 刷新时机

- 启动时先显示 `cache.json` 中的上次结果；"启动时刷新"开启时（默认）再做一次本地刷新。
- 刷新时每个仓库检查完立即更新界面；可随时停止。
- 单个仓库的"刷新此仓库"只做本地检查，不重新发现。
- 远端检查：手动按钮，或设置中的定时间隔（默认关）。
- 修改仓库的推送设置、推送目标或标签后，立即保存配置并重新检查该仓库。

### 设置窗口

| 页 | 内容 |
|---|---|
| 常规 | 语言、主题、git 路径、Git Extensions 路径（显示探测结果）、并发数、启动时刷新 |
| 扫描路径 | 扫描根列表（路径、启用、递归、深度、默认标签），附递归规则说明 |
| 排除规则 | 每行一个 glob 模式，附语法说明；可恢复默认 |
| 状态判断 | 未跟踪文件算未提交、stash 算未提交、默认检查范围、定时远端检查间隔、ls-remote 超时 |
| 标签 | 名称与颜色（10 种预设色）；改名、删除时同步更新所有仓库和扫描根 |

保存时只在扫描相关设置变化时重新发现，git 路径变化时重建 `GitRunner`。

### 双语与主题

- `Loc` 单例提供索引器，XAML 用 `{l:T Key}` 绑定，切换语言触发 `Item[]` 变更，即时生效；"跟随系统"按 `CurrentUICulture` 判断。文字表在 `Localization/Strings.cs`，每个键同时给出 zh-CN 与 en-US。
- `ThemeService`：跟随系统 / 浅色 / 深色；对每个已登记窗口调用 `WindowBackgroundManager.UpdateBackground`（Mica）；跟随系统时用 `SystemThemeWatcher`，窗口 `Closing` 时取消监视。
- 状态色为固定的中等饱和度颜色，深浅主题通用。

### 代码结构

```
src/RepoRadar/
├── App.xaml(.cs)                   启动、全局资源字典
├── Assets/                         程序图标与生成脚本 make-icon.ps1
├── Converters/Converters.cs        值转换器、行样式选择器
├── Localization/Loc.cs             本地化服务与 {l:T} 标记扩展
├── Localization/Strings.cs         zh-CN / en-US 字符串表
├── Services/ExternalTools.cs       Git Extensions、资源管理器、终端
├── Services/ThemeService.cs        主题
├── Themes/Styles.xaml              颜色与控件样式
├── ViewModels/Common.cs            徽章、标签、选项、色板
├── ViewModels/RepoItem.cs          仓库树节点
├── ViewModels/Rows.cs              列表行、标签组、侧栏条目
├── ViewModels/MainViewModel.cs     刷新与检查的协调、筛选、分组、命令
├── ViewModels/RepoDetailViewModel.cs
├── ViewModels/SettingsViewModel.cs
└── Views/                          MainWindow、RepoDetailView、SettingsWindow
```

### 发布

- 默认依赖框架的单文件 exe（约 8 MB，需 .NET 10 Desktop Runtime）。
- 拷到没有运行时的电脑时，用 `./build.ps1 publish -SelfContained`。

## 任务索引

| 任务 | 简介 |
|---|---|
| [001-20261204-界面首版](ui/001-20261204-界面首版.md) | 主窗口、标签分组、详情面板、设置、双语、主题、Git Extensions 联动 |
