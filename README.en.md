<h1 align="center">Chino Repo Manager</h1>

<p align="center">
  <img src="src/ChinoRepoManager/Assets/ChinoRepoManager.png" width="128" height="128" alt="Chino Repo Manager">
</p>

<p align="center">
  <a href="README.md">中文</a> | English
</p>

Chino Repo Manager is a Windows desktop tool that displays uncommitted changes, unpushed commits, and remote updates across multiple Git repositories in one place. Filter repositories by tag and browse results in either list or card view.

## Features

- Scan directories or add repositories directly, with support for submodules, nested repositories, and linked worktrees.
- Configure push targets per repository or branch, and check remotes using read-only `git ls-remote` without downloading objects.
- Assign two-level tags in bulk, set custom display names, and open remote web pages or Git Extensions directly from the detail panel.

## System Requirements

Requires Windows x64, Git, and a writable program folder. The default single-file build requires the .NET 10 Desktop Runtime; the self-contained build runs standalone. Git Extensions is only needed for external integration.

## Quick Start

1. Launch `ChinoRepoManager.exe`. To run from source, prepare the environment using the [build guide (Chinese)](docs/development/build.md) and run `./build.ps1 run` from the repository root.
2. Click **Add repository** and select a repository root folder, or drag and drop the folder onto the window.
3. Press F5 to refresh local status and review changes under **Needs attention**. Click **Check remotes** to view updates under **Remote updates**.

Configuration (`config.yaml`) and cache (`cache.json`) are stored next to the executable; nothing is written to the registry or `%APPDATA%`. Among Git commands run directly by the app, only a manually triggered **Fetch** modifies a repository.

## Scanning Rules

To discover repositories in bulk, add directories under **Settings → Scan folders**. Recursive scanning defaults to 6 levels deep. See [Configure scan scope](docs/guide/repositories.en.md#configure-scan-scope) for details.

## Building

Run `./build.ps1 publish` from the repository root to produce a single-file executable. Review [output directories and cleanup risks (Chinese)](docs/development/build.md#生成部署文件) first. Maintainers can start from the [project map (Chinese)](INDEX.md) and [collaboration guidelines (Chinese)](AGENTS.md).

## License

This project is licensed under the [GNU General Public License v3.0](LICENSE).
