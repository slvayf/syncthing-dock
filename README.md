# Syncthing Dock

[English](README.en.md) | 中文

[![ci](https://github.com/slvayf/syncthing-dock/actions/workflows/ci.yml/badge.svg)](https://github.com/slvayf/syncthing-dock/actions/workflows/ci.yml)
[![release](https://img.shields.io/github/v/release/slvayf/syncthing-dock)](https://github.com/slvayf/syncthing-dock/releases)

一个轻量、原生、常驻 Windows 系统托盘的 Syncthing 状态面板。它不负责执行同步，而是通过 Syncthing 的 REST API 展示整体状态、实时上传/下载速度、文件夹进度和最近同步活动，并提供常用的暂停、重新扫描、Syncthing 启动与退出停止、开机自启管理。

> **非官方项目**：Syncthing Dock 是独立的第三方开源工具，与 Syncthing 项目及其维护者没有隶属关系，也未获得其背书。Syncthing 的名称与相关权利归其权利人所有。

## 功能特性

- **托盘常驻与单实例**：左键托盘图标打开或收起面板；右键菜单提供「打开 / 设置 / 退出」。正常再次启动 exe（不带 `--minimized`）会唤出已有面板；以 `--minimized` 启动的重复实例不会弹窗。
- **状态总览**：显示整体同步状态、实时上传/下载速度、进度条和告警信息；同步相关状态（同步、准备、等待、清理）、扫描或启动等待时状态徽章中的箭头会旋转。Syncthing 未运行时提供一键启动按钮；API 不可达或配置/连接读取失败时给出具体原因。
- **最近同步**：从 Syncthing 的事件缓冲读取本地/远端的修改、删除、同步失败及错误记录，并可按文件夹筛选；错误行显示摘要，悬停可查看完整错误正文；鼠标悬停记录时整行高亮并在右侧显示「打开所在文件夹」按钮。活动只保存在内存中，不写入磁盘。
- **文件夹管理**：显示名称、路径、文件数、目录数、体积和状态；支持直接打开文件夹、单文件夹重新扫描、暂停/继续，以及全部重新扫描、全部文件夹暂停/继续。
- **远程设备控制**：显示远程设备的名称、地址、版本、设备标识前 7 位和连接状态，并支持按设备暂停/继续。暂停设备（无论在本软件还是 Syncthing 网页操作）不会触发「设备已断开」误报。
- **Syncthing 生命周期**：可在启动时自动拉起 Syncthing；开启相应选项后，退出、注销或关机时会通过 API 停止当前配置的 Syncthing 实例（即使不是由本软件启动的）。
- **通知**：同步失败、文件夹报错、Failure 事件或设备断开时提醒；可选开启同步完成提醒。
- **外观与交互**：自动跟随系统深浅色；默认 500×820 DIP 的紧凑面板；支持拖拽缩放并记住宽高、固定置顶、失焦隐藏。
- **无第三方运行时依赖**：C# / WPF（.NET Framework 4.8），不依赖 NuGet 运行时库；不包含遥测、自动更新或云服务。
- **发布包随附文档与许可文件**：发布 zip 包含 `README.md`、`README.en.md`、`LICENSE`、`THIRD-PARTY-NOTICES.md` 和发布说明；当前构建未进行代码签名。

## 系统要求

- Windows 10 / 11 x64。
- .NET Framework 4.8（Windows 10/11 通常已自带）。
- 单独安装的 [Syncthing](https://syncthing.net/)：**仅支持 v2.2.0 及以上版本**。本仓库**不包含** Syncthing 本体。
- Syncthing Dock 需要能够：
  - 读取 Syncthing 的配置文件（默认 `%LOCALAPPDATA%\Syncthing\config.xml`），以获取 `gui.apikey`；
  - 访问 Syncthing 的网页 / REST API 地址（默认 `http://127.0.0.1:8384`）。

如果 Syncthing 的配置文件位置或 API 地址与默认值不同，可在安装后通过设置页修改。Syncthing 的 Web UI、API 与配置路径需保持一致。

### Syncthing 可执行文件查找与进程识别

启动 Syncthing，或退出停止超时后需要强制结束进程时，程序按以下顺序查找可执行文件：

1. 设置中保存且实际存在的 `SyncthingExePath`；
2. 正在运行的 `syncthing` 进程实际使用的 exe 路径；
3. `%LOCALAPPDATA%\Programs\Syncthing\syncthing.exe`；
4. `PATH` 目录中的 `syncthing.exe`。

不会扫描整个磁盘。若都找不到，需要到设置页手动选择 `syncthing.exe`。如果 Syncthing 已经由用户或其它方式启动，且 API 地址、配置文件和 API Key 可正常访问，Dock 不要求本地存在 exe；`SyncthingConfigPath` 与 `WebUiUrl` 仍需与 Syncthing 保持一致。设置页保存时若 exe 路径不存在会先提示确认；只通过 API 使用外部或远程实例时可确认后保存，但自动启动与强制结束将不可用。Syncthing 官方 Windows 发行版以 zip 提供，并不保证存在固定安装目录；解压到其他位置时请在设置页手动选择。

**自动检测与 PATH**：启动时若保存的 `SyncthingExePath` 失效，程序会按上述顺序检测；只有来自“运行中进程”或默认目录的可用路径会自动写回设置文件。PATH 结果仅供设置页建议和手动「启动 Syncthing」，不会自动写回，也不参与登录自动启动；若希望登录时自动启动 Syncthing，请在设置页确认并保存一次可执行文件路径。设置页打开时若当前路径不存在，会静默预填检测到的路径（包括 PATH 结果），保存后才生效。如果设置文件从损坏状态恢复时未能完成备份与写回，自动检测结果只在本次运行使用，不写回设置文件。

**按路径识别进程**：运行状态、启动前检查和强制结束优先使用 Dock 启动并记录的进程；否则用解析出的 exe 完整路径匹配同名进程，其他目录的同名进程不会被误认作运行中或被结束。如果同名进程的 exe 路径无法读取（例如 Syncthing 以管理员或服务方式运行），会保守地视为“可能仍在运行”，不误报“未运行”也不会强制结束；极少数情况下可能把无关同名提权进程误判为运行中。

### 支持的 Syncthing 版本

- 最低支持版本为 **Syncthing v2.2.0**；低于该版本的 Syncthing 不受支持。
- 连接后，Syncthing Dock 会读取 `/rest/system/version` 并校验版本（按 SemVer 语义；v2.2.0 的预发布版如 `-rc.1` 视为低于 v2.2.0）。
- 自行编译的开发版（如 `v2.2.0-9-g7cec241`）会被视为预发布版而不受支持；请使用官方发行版。
- 低于 v2.2.0，或 API 可用但无法确认版本时，主面板会显示红色版本警告，并隐藏或禁用「重新扫描」「全部/文件夹/远程设备暂停与继续」等操作；设置页也会显示不支持提示。只读状态展示、打开 Syncthing 网页、修改本软件设置，以及启动与退出清理流程仍然可用。
- 设置页、主面板提示、运行时检查和发布说明中的最低版本都取自 [SyncthingSupport.cs](src/SyncthingDock/Services/SyncthingSupport.cs) 的 `MinimumSupportedVersion`（发布脚本也会读取该定义）。高于 v2.2.0 的版本会通过最低版本检查，但尚未逐一验证；修改支持线时请同步更新本节与两份 README。

## 安装与运行

### 使用发布包

最新版本可直接从 [GitHub Releases](https://github.com/slvayf/syncthing-dock/releases) 下载：`SyncthingDock-vYYYY.MM.DD-win-x64.zip` 及同名 `.sha256`。

如需自行打包，运行 [tools/package-release.ps1](tools/package-release.ps1) 后，产物位于 `dist\release\`：

- `SyncthingDock-vYYYY.MM.DD-win-x64.zip`
- 同名 `.sha256` 校验文件（内容为 `<zip SHA-256> *<zip 文件名>`）

压缩包根目录包含 `SyncthingDock.exe`、`README.md`、`README.en.md`、`LICENSE`、`THIRD-PARTY-NOTICES.md` 和 `RELEASE-NOTES.md`（版本、系统要求、非官方声明、行为提醒、签名状态、最低 Syncthing 版本与 exe 校验值）。

**当前构建未进行代码签名**，Windows SmartScreen 或其他安全软件可能在首次运行时提示未知发布者；请先核对 `.sha256` 与发布说明中的校验值。解压后把 `SyncthingDock.exe` 放到任意**本地普通目录**即可运行，无需安装程序。设置文件仍保存在 `%LOCALAPPDATA%\SyncthingDock\settings.json`，Syncthing 本体不在发布包内。

### 从源码构建并安装

1. 安装并配置好 Syncthing。
2. 获取本仓库源码，在源码根目录打开 PowerShell。
3. 构建：

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File tools\build.ps1
   ```

4. 安装并启动：

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File tools\install.ps1
   ```

`install.ps1` 只结束路径匹配的安装目标或本次 `dist\SyncthingDock.exe` 的实例，并等待其退出（不会停止 Syncthing 本身）；若检测到其他位置运行的 SyncthingDock（包括无法读取 exe 路径的实例），会中止并提示先手动退出。随后脚本把 exe 复制到 `%LOCALAPPDATA%\Programs\SyncthingDock\SyncthingDock.exe`，重置 ACL 与完整性级别并启动；退出等待超时、复制失败或 ACL 检查失败都会给出原因并中止。脚本只复制 exe；`README.md`、`README.en.md`、`LICENSE` 与 `THIRD-PARTY-NOTICES.md` 保留在源码目录和发布包中。也可以指定其他安装目录：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\install.ps1 -DestDir "$env:USERPROFILE\Tools\SyncthingDock"
```

Syncthing Dock 是绿色程序：不使用安装脚本时，也可以直接把 `dist\SyncthingDock.exe` 复制到本地普通目录运行。不要把它放在受限目录或带有低完整性标签的目录中；若 exe 文件本身仍带低完整性标签，启动时会弹出提示并退出，详见下方[低完整性说明](#低完整性说明)。

首次启动后，面板会出现在主屏右下角，设置文件写入 `%LOCALAPPDATA%\SyncthingDock\settings.json`。如果 Syncthing 使用非默认路径或地址，请点击顶部齿轮（或托盘右键 →「设置」）修改。

## 使用说明

### 主面板与状态卡

顶部状态卡左侧显示状态色 Logo、状态标题以及需要时的副标题；右侧显示上传/下载速度和五个图标按钮：

1. **全部重新扫描**：对所有文件夹触发重新扫描。
2. **暂停全部 / 继续全部**：暂停或继续所有**文件夹**；远程设备需在「设备」页单独操作。
3. **打开 Syncthing 网页**：在默认浏览器中打开设置里的 Syncthing 网页地址（规范化为 origin 后）。
4. **固定**：固定后窗口保持置顶，点击其他窗口不会自动隐藏；再次点击取消固定。固定状态不写入设置文件。
5. **设置**：打开设置窗口。

状态为「正在同步…」时状态卡底部显示进度条；未检测到 Syncthing 进程时显示「启动 Syncthing」按钮。右侧上传/下载速度按 1024 换算，以 `B/s`、`KB/s`、`MB/s`、`GB/s` 显示。状态卡下方是三个 Tab：**最近同步**、**文件夹**、**设备**，默认打开「最近同步」。

拖动窗口顶部状态卡的空白区域可移动窗口。主面板与设置页均可拖拽边缘或四角调整大小：主窗口默认且拖拽下限为 500×820 DIP，最大不超过主屏工作区，松手后自动保存宽高；设置窗口默认 680×930 DIP，最小 600×600 DIP，可调整大小，高度受主屏工作区限制，内容超出时自动出现纵向滚动条。主窗口只记住宽高，不记住位置。

### 连接与读取异常提示

- **API 不可达但进程仍在运行**：前约 20 秒显示「正在启动 Syncthing…」（此前未连接过 API）或「正在重新连接 Syncthing…」（此前连接过）；超过约 20 秒后显示红色「API 连接失败」，副标题和悬停提示会给出具体原因与检查项（API Key 无效或无权限、API 地址或版本不匹配、Syncthing 内部错误、连接超时、无法连接 API 地址、HTTPS 证书校验失败、无法解析主机名等）。API 恢复后下一次刷新会恢复正常并复位原因与计时。
- **未检测到进程**：显示「Syncthing 未运行」和启动按钮。
- **设备配置读取失败**：远程设备列表为空时显示「读取远程设备失败：具体原因」，而不是「没有已配置的远程设备」。
- **连接信息读取失败**：未暂停的远程设备连接状态显示「状态未知」，不会误显示为「未连接」。
- **文件夹配置读取失败**：没有可用文件夹配置时，主面板显示「文件夹状态未知」，悬停可查看读取失败原因。
- **批量暂停读取失败**：读取文件夹列表失败时会返回「读取文件夹列表失败：具体原因」，不会误报为「没有可操作的文件夹」。
- **设置页 API 状态**：打开设置页时会检查一次 API；成功时显示 Syncthing 版本和实例标识；失败时显示「连接失败：具体原因」，悬停提示检查地址、配置路径与 API Key。

### 最近同步

- 显示本地/远端文件变更（修改、删除）、同步失败、文件夹错误以及 Syncthing `Failure` 事件。
- Syncthing 自 v1.6.0 起，新建文件也发送 `action=modified`；受支持的 v2.2.0+ 无法仅凭事件动作可靠区分“新增”和“修改”，因此新建文件在列表中显示为「修改」。
- 每条记录分三行：文件名（错误记录为对象/文件夹名）、时间与来源/动作（如 `12:56:21（本机修改）`、`12:56:21（本机删除）`、跨天带日期）、`文件夹\相对路径`；错误行第三行显示错误摘要。
- `Failure` 等错误行始终可悬停查看完整错误正文、解析出的路径（如有）与完整时间；普通行仅在路径/摘要被截断时（停留约 1 秒）显示完整提示。开启通知且为实时事件时还会发系统通知（通知文案会截断）。
- 鼠标移到记录上时整行高亮，右侧出现打开文件夹图标；点击后用文件资源管理器打开所在目录，目标仍存在时会自动选中该文件或目录；目标已删除、所在目录仍存在时会打开该目录。没有可解析路径的记录（如部分 `Failure` 事件）不显示该按钮。
- 列表上方可用文件夹筛选 chips；重复点击当前筛选不会触发切换动画。
- 最多在内存中保留最近 300 条，面板显示最近 150 条；应用重启后只能看到 Syncthing 当前内存缓冲中的记录；若仅 Syncthing 重启而 Dock 未退出，Dock 已保留的旧记录会与新缓冲中的记录合并显示。

### 文件夹

- 每个文件夹卡片显示名称、完整路径、文件数/目录数/体积（例如 `123 个文件，18 个目录，12 GiB`）和状态胶囊。
- 卡片右侧依次为：**重新扫描**、**暂停/继续**、**打开文件夹**、**状态胶囊**。点击打开文件夹按钮可用文件资源管理器打开该文件夹；只要文件夹路径非空，即使扫描/暂停按钮因 API 或版本限制隐藏，该按钮仍会显示。暂停时保留暂停前的统计数字。
- Syncthing 暂停文件夹后会清空该文件夹的 `/rest/db/status` 摘要，因此界面会缓存暂停前的统计信息。
- 状态标签包括：已同步、同步中 N%、准备同步、等待同步、扫描中、等待扫描、清理旧版本、等待清理、未同步、本地添加、未共享、已暂停、已停止、未知；API 不可用且保留旧快照时显示未连接。
- 在 Syncthing 网页或其他客户端修改暂停状态或配置后，界面会自动刷新。

### 设备

- **此设备**：显示 Syncthing 配置中的本机设备名称（未设置名称时显示「本机」）、Syncthing 版本、DeviceID 前 7 位与运行状态；不显示地址。
- **远程设备**：显示名称、连接地址、版本、DeviceID 前 7 位和状态徽标（已连接 / 未连接 / 已暂停 / 状态未知），并在右侧提供暂停/继续按钮。界面不会显示完整 DeviceID、连接类型或悬停详情。
- 仅远程设备可单独暂停/继续；此设备卡片没有该按钮。设备处于暂停状态时（无论在本软件还是 Syncthing 网页暂停），断连事件不会触发「设备已断开」通知；继续或重连后恢复。收到断开事件后程序会延迟核验，只有确认未暂停且当前未连接时才通知，API 核验失败时不会误报。
- 未连接 Syncthing 时，远程设备列表为空并显示「未连接 Syncthing，无法读取远程设备」，远程设备操作按钮不会出现；「此设备」卡片仍显示运行状态。

### 托盘、窗口与退出

- 左键点击托盘图标打开/收起面板；右键菜单包含「打开」「设置」「退出」。
- 未固定时，点击其他窗口、按 `Esc` 或关闭窗口（包括 `Alt+F4`）只会隐藏面板，不会退出程序。
- 「固定」开启时窗口保持置顶，点击其他窗口不再自动隐藏；`Esc`、`Alt+F4` 仍可隐藏面板。
- 主窗口默认位于主屏右下角；只记住宽高，不记住位置，也不追踪多显示器布局。
- 悬停托盘图标会显示 `Syncthing Dock <状态标题>`（过长会截断）。
- 退出请使用托盘右键 →「退出」。若开启「退出时同时停止 Syncthing」，程序会向当前 `WebUiUrl` 对应的 Syncthing API 发送停止请求，**即使该实例不是由 Syncthing Dock 启动的**；关闭该选项时，退出 Dock 不会发送停止请求。
- 进入退出流程后，托盘图标会立即移除、面板不再响应唤出；退出流程开始后不会再启动新的 Syncthing 进程。停止 Syncthing 的超时与强制结束逻辑保持不变。
- 单实例运行；正常再次启动 exe 会唤出已有面板，而以 `--minimized` 启动的重复实例会安静退出，不会弹窗。
- Windows 11 可能把新的托盘图标收在任务栏右下角的 `^` 中，可在系统设置里将其设为始终显示。

### 设置项

设置窗口提供以下选项：

| 字段 | 界面名称 | 默认值 | 说明 |
|---|---|---|---|
| `LaunchAtLogin` | 随 Windows 启动 Syncthing Dock | `false` | 开启后写入 `HKCU\...\Run\SyncthingDock`，登录时以 `--minimized` 启动 |
| `StartSyncthingOnLaunch` | 启动时自动启动 Syncthing | `true` | Dock 启动时若 Syncthing 未运行，则使用保存的或自动检测到的可执行文件拉起它；PATH 结果不参与自动启动 |
| `StopSyncthingOnExit` | 退出时同时停止 Syncthing | `true` | 从托盘退出或 Windows 注销/关机时，通过 API 停止当前设置的 Syncthing 实例（即使不是由本软件启动的） |
| `NotifyOnError` | 同步异常时提醒 | `true` | 同步失败、文件夹报错、Failure 事件或设备断开时弹系统通知；暂停设备不触发断开通知 |
| `NotifyOnSyncComplete` | 同步完成时提醒 | `false` | 文件夹由同步转为空闲且确认已是最新时通知；可能较频繁，默认关闭 |
| `SyncthingExePath` | Syncthing 可执行文件 | `%LOCALAPPDATA%\Programs\Syncthing\syncthing.exe` | 用于启动 Syncthing 或超时后的强制结束；路径失效时按上述顺序查找；仅运行中进程/默认目录结果自动回填，PATH 结果仅供设置页建议和手动启动；可在设置页手动选择 |
| `SyncthingConfigPath` | Syncthing 配置文件（用于读取 API Key） | `%LOCALAPPDATA%\Syncthing\config.xml` | 只读，用于读取 `gui.apikey` |
| `WebUiUrl` | Syncthing 网页 / API 地址 | `http://127.0.0.1:8384` | REST API 与「打开 Syncthing 网页」共用规范化后的 origin（协议 + 主机 + 端口）；保存时要求为 `http://` 或 `https://` 开头的完整地址，不能带路径、查询、片段或用户名密码 |

以下字段只存在于设置文件中，设置窗口不提供入口：

| 字段 | 默认值 | 说明 |
|---|---|---|
| `Theme` | `"auto"` | 可选 `auto` / `light` / `dark`；设置页没有切换入口，手动修改设置文件并重启后生效 |
| `WindowWidth` | `500` | 主窗口宽度（DIP）；拖拽边缘/四角松手后自动保存。低于 500 的配置值会按原值载入，只有拖拽该轴时才提升到 500 下限 |
| `WindowHeight` | `820` | 主窗口高度（DIP）；拖拽边缘/四角松手后自动保存。低于 820 的配置值同样按原值载入 |

- 设置窗口「关于」卡片显示当前版本，并提供「打开 Syncthing Dock 配置目录」按钮；「支持的 Syncthing 版本」和「主窗口大小」位于同一个圆角信息框的两行，「主窗口大小」行悬停可查看拖拽调整说明。「打开 Syncthing 配置目录」按钮位于 Syncthing 区块。
- 设置文件为 2 空格缩进的 UTF-8 JSON，字段顺序固定，可手工编辑（编辑前请先退出 Syncthing Dock，避免被覆盖）。
- 通知统一受约 1.5 秒全局限流；多数自动提醒还带有 30 秒同键去重。短时间内大量事件可能合并或跳过部分提醒。
- 缺少本地 exe 时仍可确认保存，适合仅通过 API 使用已运行或远程实例的场景，但无法自动启动或强制结束 Syncthing。
- `WebUiUrl` 使用系统默认的 HTTPS 证书校验：自签证书需先加入系统信任存储，否则请使用 `http://127.0.0.1:8384` 或受信任的证书。地址中的路径、查询等部分会被拒绝，不支持把反向代理子路径当作 API 根地址。

## 构建与开发

### 构建

构建不依赖 Visual Studio、NuGet 或网络，使用 Windows 自带的 .NET Framework 4.8 与 MSBuild：

```powershell
# 在源码根目录
powershell -NoProfile -ExecutionPolicy Bypass -File tools\build.ps1
```

- 产物为 `dist\SyncthingDock.exe`（Release / x64，不生成 pdb）。
- 构建成功后默认删除 `dist\obj` 中间产物；加 `-KeepObj` 可保留增量缓存。
- 也可以双击 `tools\build.cmd` 构建。
- 构建脚本需要 `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe`；精简系统若缺少该组件，请安装 .NET Framework 4.8 相应组件 / Developer Pack。
- 版本号按构建当天公历日期生成（`tools\build.ps1` 使用 `InvariantCulture`，不受区域日历影响）：`tools\build.ps1` 每次都会重写 `src\SyncthingDock\Properties\AssemblyInfo.cs`（`AssemblyVersion`/`FileVersion` = `YYYY.MM.DD.0`，`AssemblyInformationalVersion` = `vYYYY.MM.DD`）。当前程序集 Company 为 `Syncthing Dock`，Copyright 为 `Copyright © 2026 Syncthing Dock contributors`；修改署名请编辑 `tools\build.ps1` 中的生成模板并重新构建。
- 可选重新生成程序图标与 Logo：`powershell -NoProfile -ExecutionPolicy Bypass -File tools\make-icon.ps1`（输出到 `src\SyncthingDock\Assets`，读取 `Themes\Styles.xaml` 中的箭头几何路径）。

### 发布打包

先完成构建，再在源码根目录运行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\package-release.ps1
```

脚本读取 `dist\SyncthingDock.exe`、两份 README、许可文件与 [SyncthingSupport.cs](src/SyncthingDock/Services/SyncthingSupport.cs) 中的最低版本，生成 `dist\release\SyncthingDock-vYYYY.MM.DD-win-x64.zip` 和同名 `.sha256`；zip 内容见「使用发布包」。可用 `-OutputDir <目录>` 指定输出目录（相对路径按项目根目录解析）；若输出目录中还有旧版本 zip 会给出提示；打包脚本不执行构建，也不会启动或安装程序。

### 命令行参数

| 参数 | 说明 |
|---|---|
| `--minimized` | 启动后隐藏到托盘（开机自启使用）；重复实例以该参数启动时不会唤出已有面板 |
| `--data-dir <目录>` 或 `--data-dir=<目录>` | 开发/测试用途：使用指定配置目录，不写入/同步 `HKCU\...\Run`；低完整性实例会使用 `.test` 单实例名并绕过启动时的低完整性守卫。普通完整性进程带此参数时仍与正式实例共用互斥名，不建议日常使用 |

### 开发与测试

- 技术栈：C# 5 / WPF（.NET Framework 4.8），旧式 csproj；无外部运行时依赖。托盘使用 WinForms `NotifyIcon`，HTTP 使用 `HttpClient`，JSON 使用内置 `JavaScriptSerializer` / 轻量解析器。
- 修改最低支持版本时，更新 [SyncthingSupport.cs](src/SyncthingDock/Services/SyncthingSupport.cs) 的 `MinimumSupportedVersion`，并同步更新两份 README 与发布说明（发布脚本会读取该值）。
- 仓库目前没有自动化测试套件。修改轮询、事件处理、暂停/继续或退出流程时，建议使用独立的 Syncthing 测试配置和 `--data-dir .testdata` 测试实例进行验证（`.testdata/` 已写入 `.gitignore`）；修改界面时检查浅色/深色主题与不同窗口尺寸下的布局。
- 修改源码后需要重新构建并重新安装；`dist` 中的 exe 若来自受限目录，运行前请先用 `tools\install.ps1` 复制并重置完整性级别。

## 工作原理

### 数据来源

- **认证**：Syncthing Dock 读取 `SyncthingConfigPath` 指向的 `config.xml`，取出 `gui.apikey`，作为 `X-API-Key` 请求头发送到 `WebUiUrl`。API Key 只保存在内存中，不写入本软件设置文件；切换配置路径或 API 地址时会重新读取，配置文件的修改时间变化时也会刷新。
- **轮询与刷新**：面板可见时约每 1.2 秒刷新一次，隐藏时约每 5 秒刷新一次。每次刷新请求 `/rest/system/status`、`/rest/system/connections` 和各文件夹的 `/rest/db/status?folder=<id>`；`/rest/system/version` 在需要时读取并缓存，`/rest/config/folders` 与 `/rest/config/devices` 在首次使用时读取，之后约每 20 秒重读。暂停/继续操作、外部配置事件或设置保存会使相关缓存失效；各类动作和事件都会触发刷新。
- **刷新并发**：所有刷新串行执行；动作或事件触发的刷新会等待当前刷新完成后再执行，而不是被直接丢弃。刷新期间到达的配置事件会再排队一次后续刷新，确保状态不会长期滞后。
- **事件流**：同时维护 `/rest/events`（常规事件）与 `/rest/events/disk`（`LocalChangeDetected` / `RemoteChangeDetected`）两条长轮询；启动时先回放 Syncthing 当前内存缓冲中的事件，之后按各自游标增量读取。断线后会自动重连并重新回放。
- **配置事件**：收到 `ConfigSaved`、`FolderPaused`、`FolderResumed`、`DevicePaused`、`DeviceResumed` 等事件后，会立即使配置缓存失效并刷新；因此从 Syncthing 网页或其他客户端修改暂停状态、增删配置后，界面会很快更新。`DeviceDisconnected` 在触发断开通知前会短暂延迟并核验设备是否已暂停或重新连接；API 核验失败时不会仅凭事件误报。
- **最近同步**：由内存中的 `ActivityFeed` 汇聚事件，最多保留 300 条，界面显示最近 150 条；不写文件、不建立本地历史库。`Failure` 事件会保留字符串正文并在错误行显示摘要、悬停显示完整正文；Syncthing v2.2.0 对新建和修改文件都发送 `modified`，因此均显示为「修改」。
- **状态映射**：文件夹状态综合 `/rest/db/status`、配置中的共享设备与暂停状态等字段映射。API 可用时，顶部状态的优先级为：版本不受支持/无法确认 > 同步已停止 > 同步出错 > 存在未共享文件夹 > 文件夹状态未知 > 同步进行中（同步 > 准备同步 > 等待同步 > 扫描 > 等待扫描 > 清理 > 等待清理）> 全部暂停 > 有未同步项 > 有本地添加项 > 已是最新。API 不可用时按进程与失败原因显示启动/重连/API 连接失败/未运行状态。

### 写入范围与进程管理

Syncthing Dock **不会**直接编辑 Syncthing 的 `config.xml`、索引数据库或同步文件，也不会增删文件夹/设备或删除同步文件。除本软件自己的设置与自启项外，所有与 Syncthing 的交互都通过其 API 或进程操作完成：

| 操作 | 调用 |
|---|---|
| 全部/单文件夹重新扫描 | `POST /rest/db/scan`（单文件夹附带 `?folder=<id>`） |
| 文件夹暂停/继续（含全部暂停/继续） | `PATCH /rest/config/folders/<id>`，正文仅 `{"paused": true/false}`；由 Syncthing 自行写回其配置并生效 |
| 远程设备暂停/继续 | `POST /rest/system/pause?device=<id>` / `POST /rest/system/resume?device=<id>` |
| 退出 / 注销 / 关机时停止 Syncthing | `POST /rest/system/shutdown`（受 `StopSyncthingOnExit` 控制） |
| 启动 Syncthing | 使用查找得到的 Syncthing 可执行文件启动进程（不通过 API 重启） |
| 打开 Syncthing 网页 | 用默认浏览器打开 `WebUiUrl`（读取时规范化为 origin） |

**版本门控**：只有通过版本校验（Syncthing v2.2.0 或更高版本）后，重新扫描、文件夹/远程设备暂停与继续等操作才会启用；低于 v2.2.0 或无法确认版本时，界面会隐藏或禁用对应按钮，控制器也会拒绝这些请求。启动 Syncthing 与退出时停止 Syncthing 的流程保持可用。

进程行为：

- 进程识别按 exe 完整路径匹配；同名进程路径无法读取时按保守策略视为可能运行中且不强制结束（见「Syncthing 可执行文件查找与进程识别」）。
- 启动前先检查 API 与进程状态；已运行则不会重复启动。需要启动时最多等待约 20 秒让本地 API 就绪；找不到可执行文件时不会启动并提示到设置页选择；登录自动启动不会从 PATH 静默拉起（见「Syncthing 可执行文件查找与进程识别」），手动点击「启动 Syncthing」仍可使用 PATH。从托盘退出时会立即取消启动等待；Windows 注销/关机且开启停止选项时也会取消等待。超时会提示检查程序路径、API 地址、配置与 API Key。
- 托盘退出时，若开启「退出时同时停止 Syncthing」，先对当前配置的 API 地址调用 shutdown（即使实例不是由 Dock 启动的，或由 `WebUiUrl` 指向远程地址；API Key 发送说明见「数据与隐私」），最多等待 15 秒；仍未退出时，只强制结束由 Dock 启动或 exe 完整路径与查找结果一致的进程，再最多等待 5 秒。Windows 注销/关机且开启停止选项时也会尝试停止，最多等待约 5 秒。
- 如果 Syncthing Dock 被强制结束或崩溃，Syncthing 不会被连带停止；Syncthing 意外退出时，Dock 也不会自动重启它，只显示「Syncthing 未运行」和启动按钮。
- 默认面向一个配置好的 Syncthing 实例；不提供 Windows 服务的安装/管理、多实例编排或其它 Syncthing 数据管理。

### 数据与隐私

- **设置文件**：`%LOCALAPPDATA%\SyncthingDock\settings.json`（可通过 `--data-dir` 改到其他目录）。首次启动会创建默认文件；保存时先写 `settings.json.tmp`，优先用 `File.Replace` 原子替换，否则回退为复制覆盖。读取或解析失败时，会把损坏文件备份为 `settings.json.broken-<时间>`，回退默认设置并尝试写回；备份或写回失败时不会覆盖原损坏文件，自动检测到的新路径也只在本次运行使用。若默认数据目录无法创建，程序会退回系统临时目录下的 `SyncthingDock`（该目录可能被系统清理）。
- **注册表**：唯一写入的注册表项是 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\SyncthingDock`（仅在开启「随 Windows 启动 Syncthing Dock」时写入，值为 `"<exe 路径>" --minimized`，关闭开关只删除这一项）。此外，`Theme` 为 `auto` 时只读访问 `HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize\AppsUseLightTheme` 以判断系统深浅色，不修改该值。
- **不写日志/历史**：最近同步仅在内存中；调试信息只写入 Debug 输出，不生成日志文件，也不创建 Windows 服务、计划任务或快捷方式。
- **网络与遥测**：本软件只访问设置中配置的 Syncthing API 地址，并读取本机的 Syncthing 配置文件；不会连接其他服务器或发送使用数据。`WebUiUrl` 指向远程主机时，从本机配置读取的 API Key 会发送到该地址，请只配置可信地址。只有在用户点击相应按钮时才会打开浏览器或系统文件夹窗口。
- **卸载**：先在设置中关闭「随 Windows 启动 Syncthing Dock」，再从托盘退出，删除所用的 `SyncthingDock.exe`（安装脚本默认位置为 `%LOCALAPPDATA%\Programs\SyncthingDock\SyncthingDock.exe`）和 `%LOCALAPPDATA%\SyncthingDock` 目录即可；如果用过 `--data-dir`，同时删除对应的数据目录，安装目录若已空也可一并删除。如果启用了自启且无法再打开程序，也可手动删除上述 `SyncthingDock` 注册表值。Syncthing 自身的数据不受影响。许可与说明文件随源码和发布包提供，可按需保留或一并删除。

### 低完整性说明

Windows 会将新进程的完整性级别限制在调用者与被启动 exe 文件标签的较低者。如果 exe 文件本身带有 `Low Mandatory Level` 标签（常见于它从带有该标签的目录复制或继承而来，某些受限工作区或安全策略会这样标记），直接运行时进程会以低完整性运行，导致无法写入 `%LOCALAPPDATA%`、无法写入 `HKCU\...\Run` 或无法正常启动 Syncthing。

- 遇到这种情况时，Syncthing Dock 会在启动早期弹窗提示并退出，不会产生文件或注册表副作用（用 `--data-dir` 显式启动的低完整性测试实例除外）。
- `tools\install.ps1` 会把 exe 复制到普通目录，执行 `icacls /reset` 与 `icacls /setintegritylevel Medium`，再启动安装后的副本。
- 也可以手动把 exe 复制到普通本地目录（例如 `%LOCALAPPDATA%\Programs\SyncthingDock`）后运行；如果文件仍带低完整性标签，可用 `icacls <exe 路径> /setintegritylevel Medium` 重置，或直接使用安装脚本。

## 已知限制

- 仅面向 Windows 10/11 x64 与 Syncthing v2.2.0；高于 v2.2.0 的版本尚未逐一验证。
- 「最近同步」不是持久化历史：应用重启后更早记录无法恢复；仅 Syncthing 重启时 Dock 仍会保留本次运行中的旧记录并与新事件合并；事件流重连时极端情况下可能漏掉个别事件；受事件 API 限制，新建和修改文件都显示为「修改」。
- 不提供文件夹/设备的增删改、完整 DeviceID、连接类型或传输统计图表；高级配置请使用 Syncthing Web UI。
- 不提供主题切换开关（可跟随系统或手动设置 `Theme`）；只记住主窗口宽高，不记住位置，仅针对主屏布局。
- 需要 Syncthing REST API 可用且能读取配置中的 API Key；地址或配置不匹配、地址无法访问时会连接失败，主面板约 20 秒后才显示具体失败原因（设置页打开时会立即检查）。
- 不提供 Windows 服务管理、多实例编排或其它 Syncthing 数据管理；运行时只针对一个配置好的 Syncthing 实例。进程识别、PATH 使用范围、`WebUiUrl` origin 限制、缺少本地 exe 时的行为及刷新耗时（逐个请求文件夹状态，单请求超时约 8 秒），详见前文对应章节。
- 当前发布构建未进行代码签名；仓库没有自动化测试，也未内置自动更新功能。

## 项目结构

```text
src/SyncthingDock/
  App.xaml(.cs)              应用入口：单实例、托盘、退出流程、会话结束
  MainWindow.xaml(.cs)       主面板（最近同步 / 文件夹 / 设备）
  SettingsWindow.xaml(.cs)   设置窗口（默认 680×930 DIP）
  app.manifest / SyncthingDock.csproj / Properties/AssemblyInfo.cs
  Models/                    设置与快照数据模型
  Services/
    SyncthingClient.cs         REST API 客户端与 API Key 读取
    SyncthingDiagnostics.cs    API / 网络错误的中文原因映射
    SyncthingLocator.cs        可执行文件路径检测（设置 / 运行进程 / 默认位置 / PATH）
    SyncthingSupport.cs        统一的最低支持版本定义与版本比较
    SyncthingProcessManager.cs 按完整路径识别（路径不可读时保守处理）、启动与结束 Syncthing 进程
    EventStreamService.cs      主事件流与 disk 事件流长轮询
    ActivityFeed.cs            内存中的最近同步活动（300 条上限）
    DockController.cs          核心状态机：快照、操作、通知、设置应用、刷新并发
    StartupService.cs          HKCU Run 自启项维护
    SettingsService.cs         settings.json 读写与恢复
    IntegrityCheck.cs          低完整性检测
    AppPaths.cs / AppLog.cs / DisplayFormat.cs / Json.cs
  Themes/Styles.xaml          样式、字体与 Phosphor 图标几何路径（配色由 Ui/ThemeManager.cs 注入）
  Ui/                         状态与托盘图标、托盘菜单、主题、图标控件、视图模型
  Assets/                     app.ico、logo.png、logo64.png
tools/
  build.ps1 / build.cmd        构建（成功后清理 dist\obj；-KeepObj 保留缓存）
  install.ps1                  只结束目标 exe 或 dist exe 的实例，复制到本地目录、重置权限与完整性级别并启动
  make-icon.ps1                从 Styles.xaml 生成图标资源
  package-release.ps1          生成带两份 README、许可文件、未签名说明与校验值的发布 zip
LICENSE                        MIT 许可证
THIRD-PARTY-NOTICES.md         第三方图标许可声明
README.md                      中文使用说明、开发与发布文档
README.en.md                   英文使用说明、开发与发布文档
.gitignore                     构建、测试与本地设置忽略规则
```

## 贡献

欢迎通过 Issue 和 Pull Request 参与改进。提交问题时请说明 Windows 版本、Syncthing 版本、复现步骤和预期结果；**请勿粘贴 API Key、Syncthing 配置内容、完整 DeviceID、主机名/IP 或本机绝对路径**，如附 Syncthing 日志和截图请先脱敏。涉及核心逻辑的 PR 请说明使用的测试 Syncthing 版本和验证步骤。

## 第三方组件与许可

- 本项目以 [MIT License](LICENSE) 发布，Copyright (c) 2026 Syncthing Dock contributors。
- 界面、托盘、状态徽章以及应用图标/Logo 使用或派生自 [Phosphor Icons](https://phosphoricons.com) Bold 图标（MIT License）。图标路径已内嵌在源码中，不随程序打包字体或图标库；许可文本与图标清单见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。
- Syncthing 是独立的开源项目，本项目不包含其二进制文件，也未获得 Syncthing 项目的官方认可或支持。
