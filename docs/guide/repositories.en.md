# Managing Repositories

[中文](repositories.md) | English

This guide explains how to choose which repositories to inspect, interpret branch status and remote updates, and maintain the portable configuration.

## Configure scan scope

In **Settings → Scan folders**, add directories and configure their default tags and recursion depth. Recursive scanning starts from the root folder and searches down 6 levels by default; set depth to 0 for unlimited depth. Discovery continues inside repositories to find submodules and nested repositories.

When recursion is off, a root that is itself a repository displays only that repository; otherwise only its immediate subdirectories are checked. In both modes, linked worktrees are not shown by default.

### Show linked worktrees

Select a repository that has worktrees and turn on **Show worktrees** in the details panel to list them under it. The number in parentheses is how many there are. The switch is saved per repository; while it is off, uncommitted changes in the worktrees are not checked. Press F5 to update the number after creating a worktree.

Worktrees you added directly, and those whose main repository is outside the scan scope, are always shown. If the main repository was removed from the list, the latter are hidden with it.

In **Settings → Excludes**, enter one glob pattern per line. Matching is case-insensitive and skips matching directories along with their subtrees. `*` does not cross directory separators, `**` matches across directories, and lines starting with `#` are comments.

| Pattern | Matches |
|---|---|
| `node_modules` | Any folder named `node_modules` |
| `*.cache` | Any folder whose name ends with `.cache` |
| `D:/Sample/old` | This specific path |
| `**/build/out` | `build/out` at any depth |
| `E:/Backup/*` | Each subfolder under `E:\Backup` |

## Add and remove individual repositories

Drag and drop a repository root folder onto the window to add it directly, bypassing exclude rules. Directly added repositories do not expand submodules by default; enable **Show submodules** under **Settings → Repositories** if needed. Wait until any active refresh or check completes before adding or removing repositories.

Right-click a repository and choose **Remove from list** to remove the entry immediately while keeping files on disk and saved per-repository settings. Repositories discovered via scan folders can be restored under **Settings → Repositories**; directly added repositories can simply be dropped back onto the window.

## Organize tags

Each repository has one tag, either top-level or second-level. Setting a new tag replaces the old one.

- **Drag and drop**: Drag a repository onto a tag on the left. After multi-selecting with Ctrl or Shift, drag any of the selected repositories to tag them all. Dropping on **Untagged** clears the repository's own tag.
- **Context menu**: Click a tag under **Tags** to set it; click the current tag again to clear it.
- **Detail panel**: Pick an existing tag, or enter `Work/AI` to create a two-level tag.

Drop a repository folder from outside onto a tag to add and tag it in one step.

Drag tags on the left to change their level and order; a line in the tag list shows where the tag will go:

- With the mouse in the left half of the list, it becomes a top-level tag.
- In the right half, it becomes a second-level tag under the nearest top-level tag above the line.
- Move up or down to choose its place among the tags of that level.

To restore the default order, turn off **Custom tag order** under **Settings → Tags**. Your own order is kept and returns when you turn it on again.

Selecting a top-level tag also displays repositories assigned to its second-level tags. By default, directly adding a repository applies the currently selected tag, and the active tag filter is restored on restart. Press F2 to set a display name used only inside this app.

A repository without its own tag uses its parent repository's tag, or the scan folder's default tag if there is none. Changing a parent's tag therefore also changes its nested repositories, submodules, and linked worktrees. Give one a different tag and it stops following; once its tag equals the parent's, its own setting is removed and it follows again.

Click a parent repository's folder icon to show or fold what is below it; a filled icon means it is folded.

Nested repositories appear under their parent by default. One whose tag differs is listed separately, with its own filtering and grouping. Submodules and the worktrees being shown are always listed under their repository.

## Interpret remote updates

Press F5 to rediscover repositories and refresh local status. **Check remotes** compares commit hashes only and runs manually by default. **Remote updates** can come from local remote-tracking branches or the latest remote check; when a branch has diverged, inspect the ahead and behind counts in the detail panel.

Review each branch's push target and source under **Branches and push**. Turning off **Check this branch** skips comparisons for that branch. Turning on **Don't report unpushed commits on any branch** still shows remote updates.

> [!WARNING]
> Right-clicking and choosing **Fetch** runs `git fetch --all`, which downloads objects and updates remote-tracking references. Commit, push, and pull actions launch Git Extensions; verify the target repository before confirming.

Double-clicking a repository or pressing Enter opens its folder by default; change this to Git Extensions under **Settings → General**. GitHub remotes support multiple URL formats, while other hosting sites support HTTP and HTTPS URLs only. If an older cache contains only `gitHubPages`, refresh once to regenerate remote web page links.

## Maintain portable configuration

Exit the application before backing up or editing `config.yaml` in the executable directory. The app rewrites this file whenever it saves settings. For fields and defaults, see the [configuration reference (Chinese)](../modules/core.md#配置文件).

If only a legacy `config.json` is present, starting the app automatically generates `config.yaml` and renames the old file to `config.json.bak` (overwriting any existing backup with the same name). If an older configuration contains tag settings, the first start saves the original file as `config.yaml.multitag.bak`. If reading the config fails, the app falls back to defaults and attempts to save a copy with the `.broken` suffix. Copy that backup before fixing the original file and restarting.
