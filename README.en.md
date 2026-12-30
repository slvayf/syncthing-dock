# Syncthing Dock

[中文](README.md) | English

[![ci](https://github.com/slvayf/syncthing-dock/actions/workflows/ci.yml/badge.svg)](https://github.com/slvayf/syncthing-dock/actions/workflows/ci.yml)
[![release](https://img.shields.io/github/v/release/slvayf/syncthing-dock)](https://github.com/slvayf/syncthing-dock/releases)

A lightweight, native Windows status panel for Syncthing that stays in the system tray. It does not perform synchronization itself; instead, it uses Syncthing's REST API to show overall status, real-time upload/download speeds, folder progress, and recent sync activity, and provides common actions such as pausing, rescanning, starting Syncthing, stopping it on exit, and managing launch at login.

> **Unofficial project**: Syncthing Dock is an independent third-party open-source tool. It is not affiliated with or endorsed by the Syncthing project or its maintainers. The Syncthing name and related rights belong to their respective owners.

> **UI language note**: The application interface is currently available in Simplified Chinese only. In this document, UI labels are shown as 「中文」 (English translation).

## Features

- **Tray residency and single instance**: Left-click the tray icon to open or hide the panel; the right-click menu provides 「打开」 (Open) / 「设置」 (Settings) / 「退出」 (Exit). Launching the executable again normally (without `--minimized`) brings up the existing panel; a duplicate instance launched with `--minimized` does not show a window.
- **Status overview**: Shows the overall sync state, real-time upload/download speeds, a progress bar, and alerts. In sync-related states (syncing, preparing, waiting, cleaning), or while waiting for a scan or startup, the arrows in the status badge rotate. When Syncthing is not running, a one-click 「启动 Syncthing」 (Start Syncthing) button is available; when the API is unreachable or the configuration/connection cannot be read, the specific reason is shown.
- **Recent activity**: Reads local/remote modifications, deletions, sync failures, and error records from Syncthing's event buffer, with folder filtering. Error rows show a summary; hover to see the full error text; hovering an entry highlights the row and shows an 「打开所在文件夹」 (open containing folder) button on the right. Activity is kept in memory only and is not written to disk.
- **Folder management**: Shows name, path, file count, directory count, size, and state; supports opening folders directly, rescanning, pausing, and resuming individual folders, plus rescan-all and pause/resume-all for folders.
- **Remote device control**: Shows remote device name, address, version, the first 7 characters of the Device ID, and connection state; supports pausing/resuming per device. Pausing a device (whether in this app or in the Syncthing Web UI) does not trigger a false 「设备已断开」 (Device disconnected) notice.
- **Syncthing lifecycle**: Can automatically start Syncthing on launch; with the relevant option enabled, exiting, signing out, or shutting down stops the currently configured Syncthing instance via the API (even if it was not started by this app).
- **Notifications**: Alerts on sync failures, folder errors, `Failure` events, or device disconnections; optional notification when synchronization completes.
- **Appearance and interaction**: Automatically follows the system light/dark theme; compact 500×820 DIP panel by default; supports drag-resizing and remembers width and height, always-on-top pinning, and hide-on-focus-loss.
- **No third-party runtime dependencies**: C# / WPF (.NET Framework 4.8), with no NuGet runtime libraries; no telemetry, auto-update, or cloud services.
- **Documentation and license files with the release**: The release zip contains `README.md`, `README.en.md`, `LICENSE`, `THIRD-PARTY-NOTICES.md`, and release notes; the current build is not code-signed.

## Requirements

- Windows 10/11 x64.
- .NET Framework 4.8 (usually included with Windows 10/11).
- A separate installation of [Syncthing](https://syncthing.net/): **only v2.2.0 and later are supported**. This repository **does not include** Syncthing itself.
- Syncthing Dock needs to be able to:
  - read Syncthing's configuration file (default `%LOCALAPPDATA%\Syncthing\config.xml`) to obtain `gui.apikey`;
  - access the Syncthing Web UI / REST API address (default `http://127.0.0.1:8384`).

If Syncthing's configuration file location or API address differs from the defaults, change it in the Settings window after installation. Syncthing's Web UI, API, and configuration path must be consistent.

### Finding the Syncthing executable and identifying processes

When starting Syncthing, or when a force-stop is needed after the exit-stop timeout, the app looks for the executable in this order:

1. `SyncthingExePath` saved in settings, if it actually exists;
2. the exe path actually used by a running `syncthing` process;
3. `%LOCALAPPDATA%\Programs\Syncthing\syncthing.exe`;
4. `syncthing.exe` in directories on `PATH`.

It does not scan the entire disk. If none is found, select `syncthing.exe` manually in the Settings window. If Syncthing is already running because the user or another method started it, and the API address, configuration file, and API key can be accessed, Dock does not require a local exe; `SyncthingConfigPath` and `WebUiUrl` still have to match Syncthing. When saving in Settings, a nonexistent exe path triggers a confirmation prompt first; when using only an external or remote instance through the API, you can confirm and save, but auto-start and force-stop will be unavailable. The official Syncthing Windows distribution is provided as a zip and does not guarantee a fixed installation directory; if you extract it elsewhere, select it manually in Settings.

**Auto-detection and PATH**: If the saved `SyncthingExePath` is invalid at startup, the app checks in the order above; only usable paths from a running process or the default directory are written back to the settings file automatically. PATH results are used only as suggestions in Settings and for the manual 「启动 Syncthing」 (Start Syncthing) action; they are not written back automatically and are not used for launch-at-login auto-start. To have Syncthing start automatically at login, confirm and save an executable path once in Settings. If the current path does not exist when Settings opens, the detected path (including PATH results) is silently prefilled; it takes effect only after saving. If a corrupted settings file cannot be backed up and rewritten during recovery, auto-detected results are used only for the current run and are not written back.

**Identifying processes by path**: The running state, pre-start checks, and force-stop prefer the process that Dock started and recorded; otherwise, a process with the same name is matched by the resolved full exe path, so a process with the same name in another directory is not mistaken for the running one and is not killed. If the exe path of a same-name process cannot be read (for example, Syncthing is running as an administrator or as a service), it is conservatively treated as "possibly still running": the app does not falsely report "not running" and does not force-stop it. In rare cases, an unrelated elevated process with the same name may be mistaken for a running one.

### Supported Syncthing versions

- The minimum supported version is **Syncthing v2.2.0**; versions below that are not supported.
- After connecting, Syncthing Dock reads `/rest/system/version` and validates the version (using SemVer semantics; pre-releases of v2.2.0 such as `-rc.1` are treated as lower than v2.2.0).
- Self-built development versions (for example, `v2.2.0-9-g7cec241`) are treated as pre-releases and are not supported; use official releases.
- Below v2.2.0, or when the API is available but the version cannot be confirmed, the main panel shows a red version warning and hides or disables actions such as 「重新扫描」 (Rescan) and pause/resume for all/folders/remote devices; the Settings window also shows an unsupported notice. Read-only status display, opening the Syncthing Web UI, changing settings for this app, and the startup/exit cleanup flows remain available.
- The minimum version shown in the Settings window, main-panel messages, runtime checks, and release notes comes from `MinimumSupportedVersion` in [SyncthingSupport.cs](src/SyncthingDock/Services/SyncthingSupport.cs) (the packaging script also reads this value). Versions above v2.2.0 pass the minimum check but have not been individually verified; when changing the support line, update this section and the READMEs accordingly.

## Installation and running

### Using the release package

The latest version can be downloaded directly from [GitHub Releases](https://github.com/slvayf/syncthing-dock/releases): `SyncthingDock-vYYYY.MM.DD-win-x64.zip` and its `.sha256` file.

To build the package yourself, run [tools/package-release.ps1](tools/package-release.ps1); the output is in `dist\release\`:

- `SyncthingDock-vYYYY.MM.DD-win-x64.zip`
- a `.sha256` checksum file with the same name (content: `<zip SHA-256> *<zip file name>`)

The zip root contains `SyncthingDock.exe`, `README.md`, `README.en.md`, `LICENSE`, `THIRD-PARTY-NOTICES.md`, and `RELEASE-NOTES.md` (version, requirements, unofficial-project notice, behavior reminders, signing status, minimum Syncthing version, and exe checksum).

**The current build is not code-signed.** Windows SmartScreen or other security software may warn that the publisher is unknown on first run; verify the checksums in the `.sha256` file and release notes first. After extracting, place `SyncthingDock.exe` in any **ordinary local directory** and run it; no installer is required. The settings file is still stored at `%LOCALAPPDATA%\SyncthingDock\settings.json`, and Syncthing itself is not included in the release package.

### Building and installing from source

1. Install and configure Syncthing.
2. Get this repository's source code and open PowerShell in the repository root.
3. Build:

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File tools\build.ps1
   ```

4. Install and start:

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File tools\install.ps1
   ```

`install.ps1` only ends instances whose path matches the installation target or the current `dist\SyncthingDock.exe`, and waits for them to exit (it does not stop Syncthing itself); if it detects SyncthingDock running from another location (including instances whose exe path cannot be read), it aborts and tells you to exit those instances manually first. It then copies the exe to `%LOCALAPPDATA%\Programs\SyncthingDock\SyncthingDock.exe`, resets ACLs and the integrity level, and starts it; a wait timeout, copy failure, or ACL check failure reports the reason and aborts. The script copies only the exe; `README.md`, `README.en.md`, `LICENSE`, and `THIRD-PARTY-NOTICES.md` remain in the source directory and release package. You can also specify a different installation directory:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\install.ps1 -DestDir "$env:USERPROFILE\Tools\SyncthingDock"
```

Syncthing Dock is portable: without the install script, you can also copy `dist\SyncthingDock.exe` to an ordinary local directory and run it. Do not place it in a restricted directory or a directory with a low-integrity label; if the exe file itself still carries a low-integrity label, the app shows a prompt and exits at startup. See [Low integrity](#low-integrity) below for details.

After the first launch, the panel appears in the bottom-right corner of the primary display, and the settings file is written to `%LOCALAPPDATA%\SyncthingDock\settings.json`. If Syncthing uses a non-default path or address, click the gear icon at the top (or right-click the tray icon → 「设置」 (Settings)) to change it.

## Usage

### Main panel and status card

The top status card shows a state-colored logo on the left, the status title, and a subtitle when needed; on the right are upload/download speeds and five icon buttons:

1. **「全部重新扫描」 (Rescan all)**: triggers a rescan for all folders.
2. **「暂停全部」 (Pause all) / 「继续全部」 (Resume all)**: pauses or resumes all **folders**; remote devices must be controlled individually on the 「设备」 (Devices) tab.
3. **「打开 Syncthing 网页」 (Open Syncthing Web UI)**: opens the Syncthing Web UI address from Settings in the default browser (after normalization to an origin).
4. **「固定」 (Pin)**: when pinned, the window stays on top and does not hide automatically when you click other windows; click again to unpin. The pinned state is not written to the settings file.
5. **「设置」 (Settings)**: opens the Settings window.

When the status is 「正在同步…」 (Synchronizing…), a progress bar appears at the bottom of the status card; when the Syncthing process is not detected, a 「启动 Syncthing」 (Start Syncthing) button is shown. Upload/download speeds use 1024-based units and are displayed in `B/s`, `KB/s`, `MB/s`, and `GB/s`. Below the status card are three tabs: **「最近同步」 (Recent activity)**, **「文件夹」 (Folders)**, and **「设备」 (Devices)**; 「最近同步」 (Recent activity) is selected by default.

Drag the empty area of the top status card to move the window. Both the main panel and the Settings window can be resized by dragging edges or corners: the main window defaults to 500×820 DIP and cannot be resized smaller by dragging, and its maximum is the primary display's work area; the width and height are saved automatically when the drag ends. The Settings window defaults to 680×930 DIP, has a minimum of 600×600 DIP, is resizable, and its height is limited by the primary display's work area; a vertical scrollbar appears automatically when content overflows. The main window remembers only its width and height, not its position.

### Connection and read-error messages

- **API unreachable but the process is still running**: for the first ~20 seconds, shows 「正在启动 Syncthing…」 (Starting Syncthing…) (if the app has not connected to the API before) or 「正在重新连接 Syncthing…」 (Reconnecting to Syncthing…) (if it has connected before); after ~20 seconds, shows a red 「API 连接失败」 (API connection failed), with the subtitle and tooltip giving the specific reason and checks (invalid API key or insufficient permission, API address or version mismatch, Syncthing internal error, connection timeout, unable to connect to the API address, HTTPS certificate validation failure, unable to resolve the hostname, etc.). After the API recovers, the next refresh restores the normal state and resets the reason and timer.
- **No process detected**: shows 「Syncthing 未运行」 (Syncthing is not running) and the start button.
- **Failed to read device configuration**: when the remote-device list is empty, shows 「读取远程设备失败：具体原因」 (Failed to read remote devices: <reason>) instead of 「没有已配置的远程设备」 (No configured remote devices).
- **Failed to read connection information**: the connection state of a non-paused remote device shows 「状态未知」 (Unknown) rather than incorrectly showing 「未连接」 (Disconnected).
- **Failed to read folder configuration**: when no folder configuration is available, the main panel shows 「文件夹状态未知」 (Folder state unknown); hover to see why the read failed.
- **Pause-all read failure**: if reading the folder list fails, the result is 「读取文件夹列表失败：具体原因」 (Failed to read folder list: <reason>) instead of a false 「没有可操作的文件夹」 (No folders available to act on).
- **Settings API status**: opening the Settings window checks the API once; on success, shows the Syncthing version and instance identifier; on failure, shows 「连接失败：具体原因」 (Connection failed: <reason>), with a tooltip to check the address, configuration path, and API key.

### Recent activity

- Shows local/remote file changes (modifications, deletions), sync failures, folder errors, and Syncthing `Failure` events.
- Since Syncthing v1.6.0, newly created files also send `action=modified`; supported v2.2.0+ versions cannot reliably distinguish "added" from "modified" based on the event action alone, so newly created files are shown as 「修改」 (Modified) in the list.
- Each entry has three lines: the file name (for error entries, the affected object or folder name); the time and source/action (for example, `12:56:21（本机修改）` (local modification) / `12:56:21（本机删除）` (local deletion), with a date added when the entry is from another day); and the folder and relative path (`folder\relative path`). For error rows, the third line shows the error summary.
- Error rows such as `Failure` can always be hovered to view the full error text, the parsed path (if any), and the full time; normal rows show the full tooltip only when the path/summary is truncated (after hovering for about 1 second). When notifications are enabled and the event is live, a system notification is also sent (notification text is truncated).
- Hovering an entry highlights the row and shows an open-folder icon on the right. Clicking it opens the containing folder in File Explorer and selects the file or directory if the target still exists; if the target has been deleted but its containing folder still exists, it opens that folder. Rows without a resolvable path (such as some `Failure` events) do not show this button.
- Folder filter chips are available above the list; clicking the current filter again does not replay the switch animation.
- Keeps at most 300 entries in memory, and the panel shows the latest 150; after the app restarts, only entries in Syncthing's current in-memory buffer are visible. If only Syncthing restarts while Dock stays open, the old entries already retained by Dock remain and are merged with the new buffer.

### Folders

- Each folder card shows the name, full path, file count/directory count/size (for example, `123 个文件，18 个目录，12 GiB` (123 files, 18 directories, 12 GiB)), and a status pill.
- On the right side of the card, in order: 「重新扫描」 (Rescan), 「暂停」/「继续」 (Pause/Resume), 「打开文件夹」 (Open folder), and the status pill. Clicking Open folder opens the folder in File Explorer; as long as the folder path is non-empty, this button stays available even if the scan/pause buttons are hidden because of API or version restrictions. While paused, the statistics from before pausing are kept.
- After Syncthing pauses a folder, it clears that folder's `/rest/db/status` summary, so the UI caches the statistics from before the pause.
- State labels include: 「已同步」 (Up to date), 「同步中 N%」 (Synchronizing N%), 「准备同步」 (Preparing to sync), 「等待同步」 (Waiting to sync), 「扫描中」 (Scanning), 「等待扫描」 (Waiting to scan), 「清理旧版本」 (Cleaning old versions), 「等待清理」 (Waiting to clean), 「未同步」 (Out of sync), 「本地添加」 (Local additions), 「未共享」 (Unshared), 「已暂停」 (Paused), 「已停止」 (Stopped), and 「未知」 (Unknown); when the API is unavailable and an old snapshot is kept, 「未连接」 (Disconnected) is shown.
- Pause state or configuration changes made in the Syncthing Web UI or another client cause the UI to refresh automatically.

### Devices

- **This device**: shows the local device name from Syncthing's configuration (「本机」 (This machine) if no name is set), the Syncthing version, the first 7 characters of the Device ID, and the running state; the address is not shown.
- **Remote devices**: shows the name, connection address, version, the first 7 characters of the Device ID, and a status badge (「已连接」 (Connected) / 「未连接」 (Disconnected) / 「已暂停」 (Paused) / 「状态未知」 (Unknown)), with a Pause/Resume button on the right. The UI does not show the full Device ID, connection type, or hover details.
- Only remote devices can be paused/resumed individually; the 「此设备」 (This device) card has no such button. While a device is paused (whether paused in this app or in the Syncthing Web UI), disconnection events do not trigger a 「设备已断开」 (Device disconnected) notification; notifications resume after the device is resumed or reconnects. After receiving a disconnection event, the app waits briefly and verifies; it notifies only when it confirms the device is not paused and is currently disconnected. If API verification fails, it does not report a false positive based only on the event.
- When not connected to Syncthing, the remote-device list is empty and shows 「未连接 Syncthing，无法读取远程设备」 (Not connected to Syncthing; unable to read remote devices); remote-device action buttons do not appear, while the 「此设备」 (This device) card still shows the running state.

### Tray, window, and exit

- Left-click the tray icon to open/hide the panel; the right-click menu contains 「打开」 (Open), 「设置」 (Settings), and 「退出」 (Exit).
- When not pinned, clicking another window, pressing `Esc`, or closing the window (including `Alt+F4`) only hides the panel and does not exit the app.
- When 「固定」 (Pin) is on, the window stays on top and no longer hides automatically when you click another window; `Esc` and `Alt+F4` can still hide the panel.
- The main window is in the bottom-right corner of the primary display by default; it remembers only width and height, not position, and does not track multi-monitor layouts.
- Hovering the tray icon shows `Syncthing Dock <status title>` (truncated if too long).
- To exit, use the tray right-click menu → 「退出」 (Exit). If 「退出时同时停止 Syncthing」 (Stop Syncthing on exit) is enabled, the app sends a stop request to the Syncthing API at the current `WebUiUrl`, **even if that instance was not started by Syncthing Dock**; if the option is off, exiting Dock does not send a stop request.
- Once the exit flow starts, the tray icon is removed immediately and the panel no longer responds to attempts to show it; no new Syncthing process is started after the exit flow begins. The timeout and force-stop logic for stopping Syncthing remains unchanged.
- Single-instance operation; launching the exe again normally brings up the existing panel, while a duplicate instance launched with `--minimized` exits quietly without showing a window.
- Windows 11 may place new tray icons in the `^` overflow area at the right end of the taskbar; you can set the icon to always show in system settings.

### Settings

The Settings window offers the following options:

| Field | UI label | Default | Description |
|---|---|---|---|
| `LaunchAtLogin` | 「随 Windows 启动 Syncthing Dock」 (Start Syncthing Dock with Windows) | `false` | When enabled, writes `HKCU\...\Run\SyncthingDock` and starts with `--minimized` at login |
| `StartSyncthingOnLaunch` | 「启动时自动启动 Syncthing」 (Start Syncthing on launch) | `true` | If Syncthing is not running when Dock starts, starts it with the saved or auto-detected executable; PATH results are not used for auto-start |
| `StopSyncthingOnExit` | 「退出时同时停止 Syncthing」 (Stop Syncthing on exit) | `true` | Exiting from the tray or Windows sign-out/shutdown stops the currently configured Syncthing instance via the API (even if it was not started by this app) |
| `NotifyOnError` | 「同步异常时提醒」 (Notify on sync errors) | `true` | Shows a system notification on sync failures, folder errors, Failure events, or device disconnections; pausing a device does not trigger a disconnection notification |
| `NotifyOnSyncComplete` | 「同步完成时提醒」 (Notify when sync completes) | `false` | Notifies when a folder transitions from syncing to idle and is confirmed up to date; may be frequent, off by default |
| `SyncthingExePath` | 「Syncthing 可执行文件」 (Syncthing executable) | `%LOCALAPPDATA%\Programs\Syncthing\syncthing.exe` | Used to start Syncthing or to force-stop it after a timeout; if the path is invalid, searches in the order above; only running-process/default-directory results are written back automatically, while PATH results are only suggestions for Settings and manual start; can be selected manually in Settings |
| `SyncthingConfigPath` | 「Syncthing 配置文件（用于读取 API Key）」 (Syncthing configuration file for reading the API key) | `%LOCALAPPDATA%\Syncthing\config.xml` | Read-only, used to read `gui.apikey` |
| `WebUiUrl` | 「Syncthing 网页 / API 地址」 (Syncthing Web UI / API address) | `http://127.0.0.1:8384` | The REST API and 「打开 Syncthing 网页」 (Open Syncthing Web UI) share the normalized origin (scheme + host + port); saving requires a complete `http://` or `https://` address without path, query, fragment, username, or password |

The following fields exist only in the settings file; the Settings window provides no control for them:

| Field | Default | Description |
|---|---|---|
| `Theme` | `"auto"` | One of `auto` / `light` / `dark`; there is no switch in Settings; editing the settings file manually and restarting makes it take effect |
| `WindowWidth` | `500` | Main window width (DIP); saved automatically when an edge or corner drag ends. Configured values below 500 are loaded as-is; the 500 minimum is enforced only when dragging that axis |
| `WindowHeight` | `820` | Main window height (DIP); saved automatically when an edge or corner drag ends. Values below 820 are also loaded as-is |

- The Settings 「关于」 (About) card shows the current version and provides a 「打开 Syncthing Dock 配置目录」 (Open Syncthing Dock config folder) button; 「支持的 Syncthing 版本」 (Supported Syncthing version) and 「主窗口大小」 (Main window size) are two rows in the same rounded information box; hovering the Main window size row shows the drag-resize instructions. The 「打开 Syncthing 配置目录」 (Open Syncthing config folder) button is in the Syncthing section.
- The settings file is 2-space-indented UTF-8 JSON with a fixed field order and can be edited by hand (exit Syncthing Dock before editing to avoid it being overwritten).
- Notifications share a global rate limit of about 1.5 seconds; most automatic alerts also have same-key deduplication for 30 seconds. A burst of many events in a short time may merge or skip some alerts.
- A missing local exe can still be confirmed and saved, which suits using an already-running or remote instance through the API only, but automatic start and force-stop will be unavailable.
- `WebUiUrl` uses the system's default HTTPS certificate validation: a self-signed certificate must first be added to the system trust store; otherwise use `http://127.0.0.1:8384` or a trusted certificate. Paths, queries, and other parts of the address are rejected; using a reverse-proxy subpath as the API root is not supported.

## Building and development

### Build

The build does not require Visual Studio, NuGet, or a network connection; it uses the .NET Framework 4.8 and MSBuild included with Windows:

```powershell
# At the repository root
powershell -NoProfile -ExecutionPolicy Bypass -File tools\build.ps1
```

- The output is `dist\SyncthingDock.exe` (Release / x64, no pdb).
- On success, the build deletes the intermediate `dist\obj` by default; add `-KeepObj` to keep the incremental cache.
- You can also double-click `tools\build.cmd` to build.
- The build script requires `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe`; if a stripped-down system lacks it, install the corresponding .NET Framework 4.8 components or Developer Pack.
- The version number is generated from the Gregorian date of the build day (`tools\build.ps1` uses `InvariantCulture`, independent of regional calendars): `tools\build.ps1` rewrites `src\SyncthingDock\Properties\AssemblyInfo.cs` on every build (`AssemblyVersion`/`FileVersion` = `YYYY.MM.DD.0`, `AssemblyInformationalVersion` = `vYYYY.MM.DD`). The current assembly Company is `Syncthing Dock` and Copyright is `Copyright © 2026 Syncthing Dock contributors`; to change the attribution, edit the generated template in `tools\build.ps1` and rebuild.
- Optional: regenerate the application icon and logo: `powershell -NoProfile -ExecutionPolicy Bypass -File tools\make-icon.ps1` (output to `src\SyncthingDock\Assets`, reading the arrow geometry path from `Themes\Styles.xaml`).

### Packaging a release

Build first, then run in the repository root:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\package-release.ps1
```

The script reads `dist\SyncthingDock.exe`, the READMEs, license files, and the minimum version from [SyncthingSupport.cs](src/SyncthingDock/Services/SyncthingSupport.cs), and generates `dist\release\SyncthingDock-vYYYY.MM.DD-win-x64.zip` and a `.sha256` file with the same name; see "Using the release package" for the zip contents. Use `-OutputDir <directory>` to specify the output directory (relative paths resolve from the repository root); if older-version zips are present in the output directory, the script prints a notice; the packaging script does not build and does not start or install the app.

### Command-line arguments

| Argument | Description |
|---|---|
| `--minimized` | Hides to the tray after launch (used for launch at login); a duplicate instance launched with this flag does not bring up the existing panel |
| `--data-dir <directory>` or `--data-dir=<directory>` | For development/testing: uses the specified configuration directory and does not write/sync `HKCU\...\Run`; a low-integrity instance uses the `.test` single-instance name and bypasses the startup low-integrity guard. A normal-integrity process with this flag still shares the mutex name with the production instance; not recommended for daily use |

### Development and testing

- Tech stack: C# 5 / WPF (.NET Framework 4.8), legacy csproj; no external runtime dependencies. The tray uses WinForms `NotifyIcon`, HTTP uses `HttpClient`, and JSON uses the built-in `JavaScriptSerializer` / lightweight parser.
- When changing the minimum supported version, update `MinimumSupportedVersion` in [SyncthingSupport.cs](src/SyncthingDock/Services/SyncthingSupport.cs) and update the READMEs and release notes accordingly (the packaging script reads this value).
- The repository currently has no automated test suite. When modifying polling, event handling, pause/resume, or the exit flow, validate with a separate Syncthing test configuration and a `--data-dir .testdata` test instance (`.testdata/` is in `.gitignore`); for UI changes, check the light/dark themes and layouts at different window sizes.
- After changing source, rebuild and reinstall; if the exe in `dist` came from a restricted directory, run `tools\install.ps1` first to copy it and reset its integrity level.

## How it works

### Data sources

- **Authentication**: Syncthing Dock reads `config.xml` at `SyncthingConfigPath`, extracts `gui.apikey`, and sends it as the `X-API-Key` request header to `WebUiUrl`. The API key is kept only in memory and is not written to this app's settings file; it is re-read when the configuration path or API address changes, and refreshed when the configuration file's modification time changes.
- **Polling and refresh**: The panel refreshes about every 1.2 seconds while visible and about every 5 seconds while hidden. Each refresh requests `/rest/system/status`, `/rest/system/connections`, and `/rest/db/status?folder=<id>` for each folder; `/rest/system/version` is read and cached as needed, and `/rest/config/folders` and `/rest/config/devices` are read on first use and then re-read about every 20 seconds. Pause/resume operations, external configuration events, or saving settings invalidate related caches; actions and events trigger refreshes.
- **Refresh concurrency**: All refreshes run serially; a refresh triggered by an action or event waits for the current refresh to finish rather than being dropped. Configuration events arriving during a refresh queue one additional follow-up refresh so that state does not stay stale for long.
- **Event streams**: Maintains two long polls at the same time: `/rest/events` (regular events) and `/rest/events/disk` (`LocalChangeDetected` / `RemoteChangeDetected`); at startup it replays the events currently in Syncthing's in-memory buffer, then reads incrementally using each stream's cursor. After a disconnection, it reconnects and replays automatically.
- **Configuration events**: On receiving events such as `ConfigSaved`, `FolderPaused`, `FolderResumed`, `DevicePaused`, and `DeviceResumed`, it immediately invalidates the configuration cache and refreshes; therefore, after pause-state or configuration changes in the Syncthing Web UI or another client, the UI updates quickly. `DeviceDisconnected` is briefly delayed and verified for whether the device is paused or reconnected before a disconnection notification is triggered; if API verification fails, it does not report a false positive based only on the event.
- **Recent activity**: Events are aggregated by the in-memory `ActivityFeed`, which keeps at most 300 entries; the UI shows the latest 150. It does not write files or create a local history database. `Failure` events retain their string body and show a summary on the error row with the full text on hover; Syncthing v2.2.0 sends `modified` for both newly created and modified files, so both are shown as 「修改」 (Modified).
- **State mapping**: Folder state is derived from `/rest/db/status`, shared devices in the configuration, pause state, and other fields. When the API is available, the top status priority is: 「版本不受支持」/「无法确认版本」 (unsupported/unverifiable version) > 「同步已停止」 (synchronization stopped) > 「同步出错」 (sync error) > 「存在未共享文件夹」 (unshared folders present) > 「文件夹状态未知」 (folder state unknown) > syncing in progress (「正在同步…」 (Synchronizing…) > 「正在准备同步…」 (Preparing to sync…) > 「等待同步…」 (Waiting to sync…) > 「正在扫描文件…」 (Scanning files…) > 「等待扫描…」 (Waiting to scan…) > 「正在清理旧版本…」 (Cleaning old versions…) > 「等待清理…」 (Waiting to clean…)) > all paused > items out of sync > local additions > 「已是最新」 (Up to date). When the API is unavailable, the status shows starting / reconnecting / API connection failed / not running based on the process and failure reason.

### Write scope and process management

Syncthing Dock **does not** directly edit Syncthing's `config.xml`, index database, or synced files, and does not add or remove folders/devices or delete synced files. Apart from this app's own settings and launch-at-login entry, all interaction with Syncthing goes through its API or process operations:

| Operation | Call |
|---|---|
| Rescan all / a single folder | `POST /rest/db/scan` (single folder includes `?folder=<id>`) |
| Pause/resume folders (including pause/resume all) | `PATCH /rest/config/folders/<id>` with the body `{"paused": true/false}` only; Syncthing writes the configuration back and applies it |
| Pause/resume remote devices | `POST /rest/system/pause?device=<id>` / `POST /rest/system/resume?device=<id>` |
| Stop Syncthing on exit / sign-out / shutdown | `POST /rest/system/shutdown` (controlled by `StopSyncthingOnExit`) |
| Start Syncthing | Starts a process using the located Syncthing executable (does not restart it through the API) |
| Open Syncthing Web UI | Opens `WebUiUrl` in the default browser (normalized to an origin when read) |

**Version gating**: Only after version validation (Syncthing v2.2.0 or later) are rescan, folder pause/resume, and remote-device pause/resume actions enabled; below v2.2.0 or when the version cannot be confirmed, the UI hides or disables the corresponding buttons, and the controller also rejects these requests. Starting Syncthing and stopping it on exit remain available.

Process behavior:

- Process identification matches by full exe path; if a same-name process's path cannot be read, it is conservatively treated as possibly running and is not force-stopped (see "Finding the Syncthing executable and identifying processes").
- Before starting, it checks the API and process state; if already running, it does not start another instance. When starting, it waits up to about 20 seconds for the local API; if the executable cannot be found, it does not start and prompts you to select one in Settings; launch-at-login auto-start does not silently start from PATH (see "Finding the Syncthing executable and identifying processes"), but the manual 「启动 Syncthing」 (Start Syncthing) button can still use PATH. Exiting from the tray immediately cancels a startup wait; Windows sign-out/shutdown with the stop option enabled also cancels the wait. On timeout, it prompts you to check the program path, API address, configuration, and API key.
- On tray exit, if 「退出时同时停止 Syncthing」 (Stop Syncthing on exit) is enabled, it first calls shutdown on the currently configured API address (even if the instance was not started by Dock, or if `WebUiUrl` points to a remote address; see "Data and privacy" for API key transmission), waiting up to 15 seconds; if it still has not exited, it force-stops only processes started by Dock or whose full exe path matches the located path, then waits up to 5 seconds. Windows sign-out/shutdown with the stop option enabled also attempts to stop, waiting up to about 5 seconds.
- If Syncthing Dock is force-killed or crashes, Syncthing is not stopped as a result; if Syncthing exits unexpectedly, Dock does not restart it automatically and only shows 「Syncthing 未运行」 (Syncthing is not running) and the Start button.
- By default, it targets one configured Syncthing instance; it does not provide Windows service installation/management, multi-instance orchestration, or other Syncthing data management.

### Data and privacy

- **Settings file**: `%LOCALAPPDATA%\SyncthingDock\settings.json` (can be changed to another directory with `--data-dir`). The first launch creates a default file; saving first writes `settings.json.tmp` and prefers an atomic replace with `File.Replace`, falling back to copy-over otherwise. If reading or parsing fails, the corrupted file is backed up as `settings.json.broken-<time>`, the app falls back to default settings and attempts to write them back; if backup or write-back fails, the original corrupted file is not overwritten, and any newly auto-detected paths are used only for the current run. If the default data directory cannot be created, the app falls back to a `SyncthingDock` directory under the system temporary directory (which the system may clean up).
- **Registry**: The only registry value written is `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\SyncthingDock` (written only when 「随 Windows 启动 Syncthing Dock」 (Start Syncthing Dock with Windows) is enabled, with the value `"<exe path>" --minimized`; turning the switch off only deletes this value). In addition, when `Theme` is `auto`, it reads but does not modify `HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize\AppsUseLightTheme` to determine the system light/dark theme.
- **No logs or history**: Recent activity is in memory only; debug information goes only to Debug output; no log files are generated, and no Windows services, scheduled tasks, or shortcuts are created.
- **Network and telemetry**: This app only accesses the Syncthing API address configured in Settings and reads the local Syncthing configuration file; it does not connect to other servers or send usage data. When `WebUiUrl` points to a remote host, the API key read from the local configuration is sent to that address, so configure only trusted addresses. The browser or a system folder window is opened only when you click the corresponding button.
- **Uninstall**: First turn off 「随 Windows 启动 Syncthing Dock」 (Start Syncthing Dock with Windows) in Settings, then exit from the tray and delete the `SyncthingDock.exe` you use (the install script's default location is `%LOCALAPPDATA%\Programs\SyncthingDock\SyncthingDock.exe`) and the `%LOCALAPPDATA%\SyncthingDock` directory; if you used `--data-dir`, delete that data directory as well, and you can also delete the installation directory if it is empty. If launch at login was enabled and the app can no longer be opened, you can also manually delete the `SyncthingDock` registry value above. Syncthing's own data is unaffected. License and documentation files are provided with the source and release package; keep or delete them as you wish.

### Low integrity

Windows limits a new process's integrity level to the lower of the caller's and the launched exe file's label. If the exe file itself carries a `Low Mandatory Level` label (common when it was copied from or inherited from a directory with that label, as some restricted workspaces or security policies do), running it directly starts the process at low integrity, which prevents it from writing to `%LOCALAPPDATA%`, writing to `HKCU\...\Run`, or starting Syncthing normally.

- In this case, Syncthing Dock shows a prompt early in startup and exits, without producing file or registry side effects (except for a low-integrity test instance explicitly launched with `--data-dir`).
- `tools\install.ps1` copies the exe to an ordinary directory, runs `icacls /reset` and `icacls /setintegritylevel Medium`, and then starts the installed copy.
- You can also manually copy the exe to an ordinary local directory (for example, `%LOCALAPPDATA%\Programs\SyncthingDock`) and run it; if the file still carries a low-integrity label, reset it with `icacls <exe path> /setintegritylevel Medium`, or simply use the install script.

## Known limitations

- Targets only Windows 10/11 x64 and Syncthing v2.2.0; versions above v2.2.0 have not been individually verified.
- 「最近同步」 (Recent activity) is not persistent history: after the app restarts, earlier entries cannot be recovered; if only Syncthing restarts, Dock keeps the old entries from this run and merges them with new events; event-stream reconnects may, in rare cases, miss individual events; due to the event API, both newly created and modified files are shown as 「修改」 (Modified).
- Does not provide adding, editing, or deleting folders or devices, full Device IDs, connection types, or transfer-statistics charts; use the Syncthing Web UI for advanced configuration.
- No theme switch (you can follow the system or set `Theme` manually); remembers only the main window's width and height, not its position, and targets primary-display layout only.
- Requires the Syncthing REST API to be available and the API key in the configuration to be readable; if the address or configuration does not match or the address is unreachable, the connection fails, and the main panel shows the specific reason only after about 20 seconds (opening Settings checks immediately).
- No Windows service management, multi-instance orchestration, or other Syncthing data management; at runtime it targets one configured Syncthing instance. For process identification, PATH scope, `WebUiUrl` origin restrictions, behavior without a local exe, and refresh timing (folder status is requested one at a time, each request times out after about 8 seconds), see the corresponding sections above.
- The current release build is not code-signed; the repository has no automated test suite and no built-in auto-update feature.

## Project structure

```text
src/SyncthingDock/
  App.xaml(.cs)              App entry: single instance, tray, exit flow, session end
  MainWindow.xaml(.cs)       Main panel (Recent activity / Folders / Devices)
  SettingsWindow.xaml(.cs)   Settings window (default 680×930 DIP)
  app.manifest / SyncthingDock.csproj / Properties/AssemblyInfo.cs
  Models/                    Settings and snapshot data models
  Services/
    SyncthingClient.cs         REST API client and API key reading
    SyncthingDiagnostics.cs    Maps API/network errors to Chinese explanations
    SyncthingLocator.cs        Executable path detection (settings / running process / default locations / PATH)
    SyncthingSupport.cs        Single definition of the minimum supported version and version comparison
    SyncthingProcessManager.cs Identifies processes by full path (conservative when the path is unreadable), starts and stops Syncthing
    EventStreamService.cs      Main event stream and disk event stream long polling
    ActivityFeed.cs            In-memory recent activity (300-entry limit)
    DockController.cs          Core state machine: snapshots, actions, notifications, applying settings, refresh concurrency
    StartupService.cs          Maintains the HKCU Run launch-at-login value
    SettingsService.cs         Reads, writes, and recovers settings.json
    IntegrityCheck.cs          Low-integrity detection
    AppPaths.cs / AppLog.cs / DisplayFormat.cs / Json.cs
  Themes/Styles.xaml          Styles, fonts, and Phosphor icon geometries (colors are injected by Ui/ThemeManager.cs)
  Ui/                         Status and tray icons, tray menu, theme, icon controls, view models
  Assets/                     app.ico, logo.png, logo64.png
tools/
  build.ps1 / build.cmd        Build (cleans dist\obj on success; -KeepObj keeps the cache)
  install.ps1                  Ends only instances of the target exe or the dist exe, copies to a local directory, resets permissions and integrity level, and starts
  make-icon.ps1                Generates icon assets from Styles.xaml
  package-release.ps1          Generates a release zip with the READMEs, license files, unsigned-build notice, and checksums
LICENSE                        MIT License
THIRD-PARTY-NOTICES.md         Third-party icon license notices
README.md                      Chinese documentation: usage, development, and releases
README.en.md                   English documentation: usage, development, and releases
.gitignore                     Build, test, and local settings ignore rules
```

## Contributing

Contributions via Issues and Pull Requests are welcome. When filing an issue, include the Windows version, Syncthing version, reproduction steps, and expected result; **do not paste API keys, Syncthing configuration contents, full Device IDs, hostnames/IPs, or local absolute paths**, and redact Syncthing logs and screenshots before attaching them. For PRs involving core logic, describe the Syncthing version used for testing and the verification steps.

## Third-party components and licenses

- This project is released under the [MIT License](LICENSE), Copyright (c) 2026 Syncthing Dock contributors.
- The UI, tray, status badges, and application icon/logo use or are derived from [Phosphor Icons](https://phosphoricons.com) Bold icons (MIT License). Icon paths are embedded in the source; no font or icon library is bundled with the program; the license text and icon list are in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
- Syncthing is an independent open-source project; this project does not include its binaries and is not officially endorsed or supported by the Syncthing project.
