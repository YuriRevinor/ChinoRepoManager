# Managing Repositories

[中文](repositories.md) | English

This guide explains how to choose which repositories to inspect, interpret branch status and remote updates, and maintain the portable configuration.

## Configure scan scope

In **Settings → Scan folders**, add directories and configure their default tags and recursion depth. Recursive scanning starts from the root folder and searches down 6 levels by default; set depth to 0 for unlimited depth. Discovery continues inside repositories to find submodules and nested repositories.

When recursion is off, a root that is itself a repository displays only that repository; otherwise only its immediate subdirectories are checked. In both modes, linked worktrees are listed under their main repository.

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

Hold Ctrl or Shift to multi-select repositories, then toggle tags from the context menu under **Tags**; changes are saved when the menu closes. Tags inherited from a scan folder must be modified in that scan folder's settings. Enter `Work/AI` in the detail panel to create a two-level tag.

Selecting a top-level tag also displays repositories assigned to its second-level tags. By default, directly adding a repository applies the currently selected tag, and the active tag filter is restored on restart. Press F2 to set a display name used only inside this app.

Nested repositories appear under their parent repository by default. Give one tags that differ from its parent's and it is listed separately, with its own filtering and grouping. It returns to its parent once the tags match exactly or its own tags are removed. Submodules and linked worktrees always follow their repository.

## Interpret remote updates

Press F5 to rediscover repositories and refresh local status. **Check remotes** compares commit hashes only and runs manually by default. **Remote updates** can come from local remote-tracking branches or the latest remote check; when a branch has diverged, inspect the ahead and behind counts in the detail panel.

Review each branch's push target and source under **Branches and push**. Turning off **Check this branch** skips comparisons for that branch. Turning on **Don't report unpushed commits on any branch** still shows remote updates.

> [!WARNING]
> Right-clicking and choosing **Fetch** runs `git fetch --all`, which downloads objects and updates remote-tracking references. Commit, push, and pull actions launch Git Extensions; verify the target repository before confirming.

Double-clicking a repository or pressing Enter opens its folder by default; change this to Git Extensions under **Settings → General**. GitHub remotes support multiple URL formats, while other hosting sites support HTTP and HTTPS URLs only. If an older cache contains only `gitHubPages`, refresh once to regenerate remote web page links.

## Maintain portable configuration

Exit the application before backing up or editing `config.yaml` in the executable directory. The app rewrites this file whenever it saves settings. For fields and defaults, see the [configuration reference (Chinese)](../modules/core.md#配置文件).

If only a legacy `config.json` is present, starting the app automatically generates `config.yaml` and renames the old file to `config.json.bak` (overwriting any existing backup with the same name). If reading the config fails, the app falls back to defaults and attempts to save a copy with the `.broken` suffix. Copy that backup before fixing the original file and restarting.
