# <img src="scripts/clipbridge-icon-preview.png" width="40" alt="ClipBridge" /> ClipBridge · 跨机剪贴板桥

> 解决云桌面「只能单向复制、无法反向粘贴」的问题：在云桌面按热键复制文本，经 TCP 回传并写入本机剪贴板，本机直接 `Ctrl+V` 即可；截图则在本机本地完成，无需经过发送端。

单个 `clipbridge.exe` 同时承载**接收端**、**发送端**与**可视化界面**：双击 exe 默认进入图形界面，`--role` 参数可切换到命令行角色。传输帧带 HMAC-SHA256 校验，不依赖第三方中转服务。

## 🎯 使用场景

- 云桌面策略禁止从云桌面向本机复制文本，但允许反向粘贴。
- 本机运行接收端并保持常驻；云桌面运行发送端，选中文本后按 `Ctrl+Shift+C`。
- 接收端将文本写入本机剪贴板，页面同步显示在线发送端、传输日志与统计。
- 需要截图时直接在本机按 `Ctrl+Shift+A`，微信式框选后放入本机剪贴板或另存文件，与发送端是否启动无关。

## ✨ 功能特性

- **单 exe 多角色**：`receiver` / `sender` / `ui` 三条隔离初始化路径，UI 模式可分别控制收发两端启停；UI 进程常驻系统托盘，单实例运行，二次启动只唤出已有窗口。
- **双热键触发**：复制热键（默认 `Ctrl+Shift+C`，模拟 `Ctrl+C` 回传选中文本）与截图热键（默认 `Ctrl+Shift+A`）均可在设置页自由配置并检查冲突/互冲；被占用时每 3 秒重试；`Ctrl+C` 优雅退出命令行角色。
- **本地截图（UI 模式）**：截图服务随 UI 进程常驻，与发送端解耦；热键弹出微信式选区，确认写入本机剪贴板、保存则另存为文件，全程不经过网络。
- **命令行截图回传（sender 模式）**：命令行发送端的截图热键弹选区后，确认走 `Image` 帧经 TCP 回传，接收端写入图片剪贴板；保存则只落盘不发送。
- **微信式选区交互**：全屏暗化快照，悬停自动高亮光标所在应用窗口（排除桌面/任务栏）；单击即确认该窗口，拖拽超过 4px 则自由框选；鼠标在桌面或最大化窗口上时框选整屏；选区确认后锁定，工具条固定在屏幕右下角，提供**保存 / 确定 / 重选 / 取消**；`Esc` 取消。
- **可靠传输**：帧格式 `magic(4) + version(1) + type(1) + tag(1) + seq(4) + length(4) + payload + HMAC-SHA256(32)`；64 KB 分片、逐片 ACK、End 结束帧、5 秒心跳探活。
- **固定密钥模型**：接收方提供固定密钥，多个发送方共用；接收端页面可显式重新生成（旧密钥发送方需同步更新）。
- **剪贴板回读校验**：接收端在 STA 线程写入文本或图片剪贴板并立即回读比对，避免「日志成功但剪贴板没变」。
- **可视化界面**：WebView2 + Vue 3，深色主题、自绘标题栏与边框、首页总览、两端配置、日志预览（自动刷新）、设置页；已禁用 WebView2 内置缩放，页面大小不受 `Ctrl+滚轮` 影响。
- **托盘与关闭行为**：关闭窗口可选询问 / 退出 / 收起到托盘（后台继续运行）；托盘双击或右键菜单恢复窗口，退出应用才隐藏托盘图标。
- **状态持久化**：窗口最大化/正常尺寸、侧栏宽度与折叠状态、关闭行为写入存储目录，下次启动还原；最小化不覆盖记录。
- **配置可迁移**：配置、日志、界面状态可放到安装目录外，解压覆盖升级时不会丢失。

> 当前传输帧支持 `Text` 与 `Image` 两种载荷，接收端（命令行与 UI 内嵌）均可写入文本/图片剪贴板；`File` 为协议预留类型，尚未启用。两级截图行为不同：UI 模式本地处理，命令行 sender 模式经 TCP 回传。

## 🧱 技术栈

| 层次 | 技术 |
| --- | --- |
| 后端 | .NET 8 / C#（`net8.0-windows`）、WinForms、Win32 P/Invoke |
| 界面 | WebView2 + Vue 3 + Vite，页面资源内嵌进 exe |
| 传输 | TCP 长连接，HMAC-SHA256 帧校验，分片 + ACK + 心跳 |
| 发布 | `--self-contained true`、`PublishSingleFile=false`；拆包 zip + Inno Setup exe 安装包 + WiX msi 安装包 |

目标平台：**Windows x64**。exe 自包含 .NET 运行时；界面依赖系统 WebView2 Runtime（Win11 / 新版 Edge 通常已内置）。

版本号采用三段式 `x.y.z`，**唯一来源为仓库根 `VERSION` 文件**（改这一处即可，升版不需要改其他文件）。csproj 在构建时读取该文件生成程序集版本；`/api/status` 的 `appVersion` 与设置页「当前版本」均从程序集读取；exe 安装包由 Inno Setup 从 exe 版本资源读取；msi 由 `gen_msi_wxs.py` 读取同一文件；打包脚本也读取它用于产物命名。

更新默认检查 [Gitee Releases](https://gitee.com/li-zeye/clip-bridge/releases)：Release 标签需含三段版本号，说明正文按 Markdown 渲染，附件使用 `clipbridge-win-x64-<版本>.exe` 或 `.msi`。可用 `CLIPBRIDGE_UPDATE_URL` 指向兼容的 JSON 接口，`CLIPBRIDGE_UPDATE_SKIP_INSTALL=1` 仅用于验证下载流程。

## 📁 目录结构

```text
clip-bridge/
├── src/ClipBridge/          # C# 源码（Platform / Protocol / Roles）
│   ├── Platform/            # 剪贴板、热键、截图覆盖层、窗口探测、托盘/单实例、状态 API、配置/存储/日志
│   ├── Protocol/            # 帧格式、分片、ACK、心跳、统计
│   └── Roles/               # receiver / sender / ui / 本地截图服务 / UI 内嵌收发主机
├── ui/                      # Vue 源码（src/）与构建产物（dist/）
├── scripts/                 # 启动、防火墙、自测、打包、图标脚本
├── publish/                 # 统一交付父目录
│   ├── portable/            # 解压即用的可执行目录
│   ├── clipbridge-package.zip
│   └── installer/           # exe 与 msi 安装包 clipbridge-win-x64-<版本>.exe / .msi
├── LICENSE                  # Apache License 2.0
└── README.md
```

## 🚀 快速开始

### 方式一：exe 安装（推荐）

运行 `publish/installer/clipbridge-win-x64-<版本>.exe`，按向导选择安装目录（默认 `%ProgramFiles%\ClipBridge`），可选创建桌面快捷方式；安装后从开始菜单或桌面启动。卸载通过「设置 → 应用」或开始菜单的卸载项完成。安装包以管理员权限安装，配置仍落在用户目录指针指向的存储位置，卸载不会删除该目录。

### 方式二：msi 安装

运行 `publish/installer/clipbridge-win-x64-<版本>.msi`，双击或 `msiexec /i` 安装到 `%ProgramFiles%\ClipBridge`，自动创建开始菜单快捷方式。卸载通过「设置 → 应用」或 `msiexec /x` 完成。msi 由 WiX 生成，包含全部自包含运行时文件。

### 方式三：解压即用

1. 解压 `publish/clipbridge-package.zip` 到任意目录，目录内应同时包含 `clipbridge.exe` 与 `start-sender.bat`。
2. （仅接收端机器）如需放行入站端口，右键管理员运行 `setup-firewall.bat`。
3. 双击 `clipbridge.exe` 打开界面；或按角色启动脚本：
   - 本机接收：`start-receiver.bat`（仓库内自测脚本，使用 `publish/portable/` 下的 exe）
   - 云桌面发送：`start-sender.bat <接收端IP> [复制热键] [截图热键]`，例如 `start-sender.bat 3.2.25.226 Ctrl+Shift+C Ctrl+Shift+A`
4. 界面启动后截图热键即可在本机使用，无需启动发送端。

### 界面配置

| 页面 | 用途 |
| --- | --- |
| 首页 | 运行总览、收发统计、发送端/接收端在线列表（自动刷新） |
| 发送端配置 | 填写目标 IP / 端口 / 密钥、启停发送服务、发送日志预览 |
| 接收端配置 | 配置监听端口、查看/重新生成固定密钥、启停接收服务、发送端在线列表、接收日志预览 |
| 设置 | 查看版本号、检查/下载更新（Markdown 更新说明、进度与后台下载）、配置复制/截图热键并检查冲突、选择关闭窗口行为、查看/切换存储目录（Windows 原生目录选择框）、打开目录、恢复默认 |

密钥约定：**接收端生成固定密钥 → 所有发送端填入同一密钥**。重新生成后，旧密钥的发送端会校验失败，需逐一更新。

端口约定：发送端目标端口与接收端监听端口均可在对应配置页修改，留空或非法值回退默认 `47831`；端口变化且服务运行中时自动重启对应服务并持久化到配置文件。

### 自动更新

每次界面进程启动都会异步检查一次更新；发现新版本时弹出更新窗口，展示 Markdown 更新说明，并提供「立即更新」进度条与「后台下载」。后台下载期间窗口右下角持续显示下载百分比，设置页「检查更新」按钮也会变为实心进度按钮。下载完成后自动静默安装并重新打开应用（exe 使用 `/VERYSILENT`，msi 使用 `/quiet`；安装程序请求管理员权限时按系统 UAC 提示确认）。

安装包优先下载到**存储目录的 `updates/` 子目录**，并在下载新包时清除该目录内其余安装包（含更高版本），始终只保留当前一个；安装成功后该包保留，便于手动重装。存储目录不可写时自动回退到系统临时目录 `%TEMP%\ClipBridge\updates`，该场景在安装进程退出后由重启脚本删除安装包（安装失败同样立即删除），不残留临时文件。进度接口 `/api/update/progress` 的 `source` 字段标明本次来源（`storage` / `temp`）。

手动检查时提示与按钮同排展示；下载更新时按钮显示百分比，更新说明位于按钮下方并带滚动条。检查失败、下载失败与安装阶段均有明确状态提示。

### 互联升级（无外网设备）

无法访问外网的设备（如内网云桌面）可由**已互联且版本更高的对端**直接传输安装包升级，全程不依赖外网。前提：两端都运行界面程序、收发端均已启动并互联（心跳互相可见），且共享密钥一致；高版本端的**存储目录 `updates/` 中需存在其当前版本的安装包**（通常由外网更新下载后保留），没有则忽略该版本比对结果、不传输。

原理：心跳帧携带本机版本与接收端监听端口，接收端据此维护在线发送端列表。检查更新时，外网源无更新或不可达会回退扫描在线对端，发现更高版本且对方有包即生成互联更新信息；低版本端主动回连对端接收端，用现有分片/ACK/HMAC 通道拉取安装包，校验 sha256 后落盘到自身 `updates/`、只保留当前包，随后走与外网升级相同的静默安装与重启链路，弹窗与确认流程一致。

标识：更新接口 `/api/update/status`、`/api/update/check` 与进度接口 `/api/update/progress` 均返回 `origin`（`gitee` 外网 / `peer` 互联）及 `peerName`、`peerVersion`、`peerHost`。弹窗标题、更新说明、设置页按钮与后台下载悬浮窗都会据此显示「互联升级 · 来自设备 XXX」标识，与外网更新明显区分。

联调提示：同一台机器并行两个实例时，可用 `CLIPBRIDGE_INSTANCE_TAG` 区分单实例互斥体，并给两端配置不同热键、不同端口、不同 `CLIPBRIDGE_STORAGE_DIR`；本机两端意味着两端机器名相同，`peerName` 会显示同一机器名，属正常现象。

## ⌨️ 命令行用法

```text
clipbridge.exe --role receiver --port 47831 --key <共享密钥> --out-dir ./inbox
clipbridge.exe --role sender --host <接收端IP> --port 47831 --key <共享密钥> [--hotkey Ctrl+Shift+C] [--screenshot-hotkey Ctrl+Shift+A]
clipbridge.exe --role sender --mode test --text "hello" --host 127.0.0.1 --port 47831 --key <共享密钥>
clipbridge.exe --role ui [--api-port 47832] [--url http://127.0.0.1:47832/]
```

| 参数 | 说明 |
| --- | --- |
| `--role` | `receiver` / `sender` / `ui`，默认 `ui` |
| `--host` | 发送端必填，接收端 IP |
| `--key` | 收发双方共享密钥；receiver / sender 角色必填 |
| `--port` | 数据端口，默认 `47831` |
| `--api-port` | 本地状态接口端口，默认 `47832`（仅回环） |
| `--out-dir` | 接收端输出目录，默认 `./inbox` |
| `--hotkey` | 发送端复制热键，默认 `Ctrl+Shift+C` |
| `--screenshot-hotkey` | 发送端截图热键，默认 `Ctrl+Shift+A` |
| `--mode test --text` | 一次性发送测试文本 |
| `--target-host` | UI 模式发送端默认目标 IP |

参数支持 `--key value` 与 `--key=value` 两种写法。

## 🖼️ 截图说明

两种模式的截图热键都是 `Ctrl+Shift+A`（可在设置页修改），都弹出同一套微信式选区覆盖层，但**结果去向不同**：

| 模式 | 触发方式 | 「确定」 | 「保存」 |
| --- | --- | --- | --- |
| UI 界面（默认） | 界面进程启动即常驻，与发送端无关 | 写入**本机**图片剪贴板 | 弹 Windows 保存框另存 PNG，不动剪贴板 |
| 命令行 sender | 以 `--role sender` 启动并注册截图热键 | 以 `Image` 帧经 TCP **回传接收端**并写入其图片剪贴板 | 弹 Windows 保存框另存 PNG，不发送 |

选区操作：悬停高亮窗口 → 单击确认该窗口 / 拖拽自由框选 / 桌面或最大化窗口时框选整屏 → 工具条选「保存 / 确定 / 重选 / 取消」，工具条固定在屏幕右下角；`Esc` 随时取消。选区外的区域以暗色蒙层覆盖，选区高亮。

## 🔐 配置与存储

存储目录优先级：`CLIPBRIDGE_STORAGE_DIR` 环境变量 > `%APPDATA%\ClipBridge\storage-path.txt` 指针文件 > exe 所在目录。

| 文件 | 位置 | 内容 |
| --- | --- | --- |
| `clipbridge.settings.json` | 存储目录 | 接收端密钥与监听端口、发送端 IP/密钥/端口、复制热键与截图热键 |
| `ui-state.json` | 存储目录 | 窗口几何与最大化、侧栏宽度与折叠、关闭行为、收发启停状态 |
| `transfer-stats.json` | 存储目录 | 累计收发次数/字节、最近时间与最近 120 分钟的 UTC 分钟桶（两个趋势图的数据源） |
| `logs/receiver.log` | 存储目录 | 接收事件、内容预览 |
| `logs/sender.log` | 存储目录 | 发送事件、失败原因 |

日志单文件上限 2 MB，超限自动裁剪；页面可预览末尾 120 行并自动刷新。趋势图数据在每次收发成功时立即落盘（不等页面轮询、不等定时刷新），重启后仍保留最近 120 分钟；跨分钟时补齐零值桶并同样落盘。设置页迁移目录时，配置文件、界面状态与统计数据一并搬迁，目标已有同名文件则留 `.bak`。

## 🌐 网络与防火墙

- 数据端口：**TCP 47831 为默认值**，可在接收端/发送端配置页分别修改（接收端监听 `0.0.0.0`，发送端主动连接）。
- 状态接口：**TCP 47832**，仅绑定 `127.0.0.1`，供 WebView2 页面轮询与单实例唤醒。
- 放行入站规则：管理员运行 `setup-firewall.bat`（脚本添加名为 `ClipBridge` 的 TCP 47831 入站允许规则）；若改用其他数据端口，需同步修改防火墙规则的 `localport`。
- UI 模式的截图完全在本机完成，**不产生任何网络流量**，也无需放行端口。

## 🛠️ 从源码构建

前置条件：Node.js / npm、.NET 8 SDK（含 Windows targeting）、WebView2 Runtime；生成 exe 安装包另需 Inno Setup 7，生成 msi 安装包另需 WiX v6（`dotnet tool install --global wix --version 6.*`，需用 .NET 6+ 工具链）。

```bat
cd ui
npm install
cd ..
scripts\publish-package.bat
```

脚本会先构建 Vue，再发布到 `publish/portable/`，生成 `publish/clipbridge-package.zip`，随后调用 Inno Setup 生成 exe 安装包、调用 WiX（先由 `scripts/gen_msi_wxs.py` 扫描 portable 目录生成 wxs）生成 msi 安装包，均落在 `publish/installer/`，同时清理仓库根目录的历史 zip。版本号统一从仓库根 `VERSION` 文件读取，不再在脚本或 csproj 中重复维护；exe 安装脚本 `scripts/clipbridge-installer.iss` 从 exe 版本资源读取版本号，仅接收 `/DTargetArch` 参数决定架构。

> 注意：`scripts/publish-package.bat` 顶部「本机路径配置」中的 `DOTNET_ROOT`、`ISCC`、`WIX` 为构建机工具路径（本机分别为 `E:\_WorkTools\net-sdk`、`D:\_WorkTools\InnoSetup7\app\ISCC.exe`、`%USERPROFILE%\.dotnet\tools\wix.exe`），换机器构建时按实际路径修改即可；脚本内已用注释标注。

其他脚本：`scripts/make_icon.py` 重新生成多尺寸图标与预览图；`scripts/start-selftest.bat` 启动后台接收端并发送测试文本。

## 🔄 升级替换

| 改动范围 | 云桌面需要替换 |
| --- | --- |
| C# 源码 / 内嵌 UI / 图标 | 整目录解压覆盖 `clipbridge.exe` 及配套 dll/运行时文件 |
| `start-sender.bat`（HOST / KEY / HOTKEY） | 覆盖 `start-sender.bat` |
| 两者都改 | 整目录解压覆盖，但**保留现场 `clipbridge.settings.json`** |

热键默认值同时存在于程序内置默认值与 `start-sender.bat`，改热键时两处都要更新。若已迁移存储目录，配置与日志不受覆盖影响。命令行截图回传走与文本相同的 TCP 通道（`Image` 帧），无需额外放行端口；UI 模式截图不走网络。

## ❓ 常见问题

- **热键注册失败**：可能被其他软件占用，换一个 `--hotkey`/`--screenshot-hotkey` 或在设置页调整；发送端会每 3 秒自动重试。保存前可用设置页「检查冲突」确认格式、互冲与系统占用。
- **按热键后发送的是旧内容**：确认前台窗口确有选中文本；程序会模拟 `Ctrl+C`，若剪贴板未变化则沿用旧内容（兼容「先 Ctrl+C 再按热键」）。
- **UI 模式截图后本机粘贴不到图片**：确认点的是「确定」（写入剪贴板），「保存」只落盘不写剪贴板；部分程序只接受文本粘贴，请粘贴到微信/Word 等支持图片的编辑器验证。截图过程按 `Esc` 可取消。
- **命令行截图后接收端粘贴不到图片**：确认接收端常驻且日志显示「写入图片剪贴板成功」；发送端需点「确定」触发回传，「保存」不发送。
- **悬停窗口没有框选 / 暗色看不到**：桌面与任务栏已排除，鼠标在桌面空白处或最大化窗口上时按整屏处理；选区外为暗色蒙层、选区内保持原亮度。
- **连接失败**：确认接收端已启动，且收发两端配置的数据端口一致并已放行（默认 47831）；页面首页可看在线列表与 `lastError`。
- **重新生成密钥后全部断联**：这是预期行为，所有发送端需填入新密钥。
- **窗口最大化后任务栏不弹出**：自绘窗口已加入 `WS_THICKFRAME` 并按工作区约束最大化，正常不会出现；如异常请重启程序。
- **关闭窗口后想让程序后台继续**：在设置页把关闭行为设为「收起到系统托盘」，或关闭时在弹窗中选择收起托盘；双击托盘图标或右键菜单可恢复。二次双击 exe 只会唤出已有窗口，不会启动第二个实例。

## License
Apache License 2.0
Copyright (c) 2026 小鬼
