# 同一片海 · Flotsam 联机（Shared Sea）

![版本](https://img.shields.io/badge/version-0.4.3-1b7a8c)
![客户端](https://img.shields.io/badge/client-Windows%20%7C%20BepInEx%205-2f6f8f)
![服务端](https://img.shields.io/badge/server-Windows%20%7C%20Linux%20x64-2f6f8f)
![运行时](https://img.shields.io/badge/.NET-10-512bd4)

把《Flotsam（浮游世界）》变成可以联机的海：一台服务器承载一片共享海域，每位玩家驾驶自己的浮城在同一片水里打捞、生产、交易，离线时浮城仍留在海上继续工作。

插件通过 BepInEx 5 注入游戏，客户端与服务端共用一套加密 TCP 协议；服务端同时提供 HTTPS 管理台，用于库存、存档、规则和审计。

![游戏内联机实况：右上角为联机海域卡片，显示延迟、在线人数与船队（服务器地址与玩家昵称已打码）](docs/images/fleet.png)

## 下载

安装器和服务端单文件体积超过 GitHub 的仓库限制，**程序包都放在 Releases**，本仓库只有源码：

**[⬇ 打开 Releases 下载全部文件](https://github.com/chrushXi/Flotsam_online/releases/latest)**　·　[指定版本 v0.4.3](https://github.com/chrushXi/Flotsam_online/releases/tag/v0.4.3)

| 你要做的事 | 下载这个文件 | 说明 |
|---|---|---|
| 玩家装插件（推荐） | [Flotsam-SharedSea-Setup.exe](https://github.com/chrushXi/Flotsam_online/releases/download/v0.4.3/Flotsam-SharedSea-Setup.exe) | 自动识别游戏目录，安装/升级/修复/卸载插件 |
| Linux 公网服务器 | [SharedSea-Linux-x64.zip](https://github.com/chrushXi/Flotsam_online/releases/download/v0.4.3/SharedSea-Linux-x64.zip) | 解压后只有 `install.sh`，需要 glibc + systemd |
| Windows 服务端整包 | [Release v0.4.3 文件列表](https://github.com/chrushXi/Flotsam_online/releases/tag/v0.4.3) | `SharedSea-Windows-0.4.3.zip`：插件 + 服务端 + 一键 `.cmd` 脚本 |
| 校验下载是否完整 | [Release v0.4.3 文件列表](https://github.com/chrushXi/Flotsam_online/releases/tag/v0.4.3) | `SHA256SUMS.txt`；PowerShell 用 `Get-FileHash .\文件名 -Algorithm SHA256` |

> 某个文件在 Release 里看不到时，说明该版本还没打包它，可以按下面的[从源码构建](#从源码构建)自行生成。

不想下载二进制，也可以直接[从源码构建](#从源码构建)。本版本改动见 [CHANGELOG](CHANGELOG.md)。

## 目录

- [下载](#下载)
- [功能](#功能)
- [玩家安装](#玩家安装)
- [加入服务器](#加入服务器)
- [游戏内操作](#游戏内操作)
- [赠与和交易](#赠与和交易)
- [局域网房主](#局域网房主)
- [公网服务器部署](#公网服务器部署)
- [Web 管理台](#web-管理台)
- [从源码构建](#从源码构建)
- [仓库结构](#仓库结构)
- [数据、备份与安全](#数据备份与安全)
- [常见问题](#常见问题)
- [已知限制](#已知限制)
- [更新日志](CHANGELOG.md)

## 功能

- **共享海域**：多位玩家的浮城位于同一片海，各自发展，互相可见、可交易。下线后浮城留在海域，世界时间继续推进。
- **服务器权威**：存档、库存、交易由服务端校验、排队和落库，客户端只提交意图。
- **推送式同步**：客户端与服务端版本一致时，聊天、库存、交易通过加密 TCP 主动推送；常规状态约每秒上报一次。
- **独立移动通道**：船只位置走单独连接，目标 60 Hz，不阻塞存档和交易。
- **离线打捞**：下线前安排好的打捞标与工坊订单由服务器继续处理，上线后一次结算。
- **赠与 / 交易**：40 米内的船队之间可送礼或交换物资，双方仓库确认后才结算。
- **公频与私聊**：船长室内置聊天，私聊只有双方可见，管理日志不记录聊天正文。
- **局域网一键开房**：不必额外装服务端，房主在游戏内开房，本机用浏览器管理。
- **Web 管理台**：运行概览、玩家与浮城、库存调整、离线收益、世界存档与回档、海域规则、审计、运行日志、IP 黑名单。
- **固定服务器身份**：服务器自签证书，客户端首次加入时记住指纹，之后自动核对，避免连到冒名服务器。

## 玩家安装

1. 从 [Releases](https://github.com/chrushXi/Flotsam_online/releases/latest) 下载 `Flotsam-SharedSea-Setup.exe`（或直接下 `SharedSea-Windows-0.4.3.zip` 解压）。
2. 关闭游戏，运行 `Flotsam-SharedSea-Setup.exe`，确认「游戏位置」指向包含 `Flotsam.exe` 的目录。
3. 首次安装点 **安装插件**；检测到旧版本时点 **一键升级**；同版本缺文件点 **一键修复**。看到「已安装 · 文件完整」即可关闭。

![联机安装器：检测到 0.4.2 后可一键升级到 0.4.3，身份、设置与存档保留](docs/images/install.png)

4. 从 Epic 启动游戏，等主菜单把玩家档案载入完成。
5. 点右上角 **多人游戏**，或按 **F8** 打开船长室。

安装器不会改写游戏的 `PlayerSettings.json`。如果 Epic 每次重启都把语言改回去，可以在安装器里点 **修复中文重启失效**，让下次启动优先应用简体中文；安装和卸载都不会动你的单机存档。

## 加入服务器

在船长室选择 **加入服务器**，填写三项后点 **连接并加入**：

| 字段 | 说明 |
|---|---|
| 服务器地址 | `IP` 或 `IP:端口`，默认端口 80 |
| 船长昵称 | 最多 24 个字符，同一海域内唯一 |
| 房间口令 | 8–80 个字符，由房主提供，首尾不留空格 |

地址写法与实际连接：

| 你输入的 | 实际连接 |
|---|---|
| `127.0.0.1` | 本机 TCP 80 |
| `127.0.0.1:8080` | 本机 TCP 8080 |
| `192.168.1.20` | 局域网地址，默认端口 80 |
| `192.168.1.20:8080` | 局域网地址，指定端口 |
| `[2001:db8::1]:8080` | IPv6 地址带端口 |

- 客户端没有预设服务器。公网有端口映射时填**外部端口**；游戏里不需要写 `https://` 或路径。
- 加入成功后，**加入服务器**会列出最近记录，打开列表即自动测延迟和在线人数，约每 15 秒复测一次，遇到瞬时故障会自动重试。
- 每条记录单独保存地址、昵称和口令，口令用当前 Windows 账户加密。
- 第一位进入海域的玩家按游戏提示创建浮城。等第一艘船生成并保存后，其他玩家才能加入。

## 游戏内操作

![船长室：F8 打开，可在船队、赠与和交易、聊天之间切换](docs/images/captain-room.png)

| 操作 | 入口与效果 |
|---|---|
| 打开船长室 | **F8**，或点右上角船队卡片 |
| 隐藏 / 显示联机信息 | **F9**；礼物、交易和聊天提醒仍会显示 |
| 保存与退出 | 浮城约每 15 秒同步一次。用 **F8 → 船队 → 下线**，等待交接完成 |
| 窗口布局 | 拖动船队标题或小地图顶栏移动，拖边框等比缩放（约 60%–200%）；布局存在本机，**重置布局** 可还原 |
| 小地图与航标 | 滚轮改范围，拖内部平移；右键加/删航标，最多 5 个 |
| 世界进度 | 管理员在网页端冻结、解冻或设 1–3 倍速；世界未冻结时空服也继续计时 |
| 聊天 | **F8 → 聊天**，选公频或指定船长 |

强行结束进程可能丢掉尚未确认的更改，退出请走「下线」。

## 赠与和交易

双方须在线、已完成载入，且相距 **40 米以内**。打开 **F8 → 赠与和交易**，选择对方，从可用仓库选一种物品，输入 1–99 的数量（任务物品、特殊物品和已被占用的物资不可选）。

![交易卡：选择物品与数量，报价约 3 分钟有效](docs/images/trade.png)

- **赠与**：送出后，对方点右侧礼盒或从 **F8 → 礼物** 拆开，核对卡片后选择 **领取** 或 **婉拒**；领取前可以撤回。
- **交易**：发起方发交易卡，接收方点 **查看报价 → 选择我的物品**，回一种物品和数量；双方可来回报价，也可发「再加一点」「太多了」「换一种物品」。以最新卡片为准。
- 看到 **已领取礼物** 或 **交易完成** 才算结算成功。交付期间双方需保持在线并留好仓位。

![礼物到达后的游戏内通知与领取界面](docs/images/gift.png)

![礼物与交易实测流程](docs/images/gift-trade-flow.jpg)

![私聊：只有双方可见](docs/images/chat.png)

## 局域网房主

不用装服务端，直接在游戏里开房：

1. **F8 → 局域网联机**，设置监听端口、昵称和口令（可随机生成、复制）。
2. 点 **创建局域网房间**，把本机局域网 IP 和口令发给同网段的朋友；端口非 80 时要附上端口。
3. 房间运行时，在本机浏览器打开 `https://127.0.0.1:端口/`，**第一次**要设置独立的管理密码，之后用它登录。

![服务器管理：查看/复制房间口令、修改口令、移出或封禁玩家](docs/images/host-panel.png)

提示端口被占用时换一个空闲端口，并按需放行该 TCP 端口的专用网络入站连接。关闭房间后，请完整备份 `Server-Windows\world` 目录。

## 公网服务器部署

游戏流量和管理端的 HTTPS 共用**同一个 TCP 端口**。玩家在游戏里填 `公网IP:公网端口`，管理员在浏览器打开 `https://公网IP:公网端口/`。

### Windows（`Server-Windows\FlotsamServer.exe`）

服务端是自包含单文件，无需另外安装 .NET 运行时。

```powershell
FlotsamServer.exe --data world --listen 0.0.0.0 --port 8080
```

启动成功时控制台只输出两行：

![Windows 服务端启动后的控制台](docs/images/server-console.png)

根目录的 `.cmd` 脚本封装了常用动作（同时承担插件安装器的入口）：

| 脚本 | 作用 |
|---|---|
| `Start.cmd` | 以 `Server-Windows\world` 为数据目录启动服务端 |
| `Stop.cmd` | 写入 `stop.request`，让服务端保存并正常退出 |
| `Status.cmd` | 打印 `status.json`（端口、在线数、负载、世界日） |
| `Backup.cmd` | 备份世界到 `Backups\world-时间戳`，含 `ocean.db` 与证书 |
| `Install.cmd` / `Uninstall.cmd` | 调用安装器装 / 卸客户端插件 |

常用参数：

| 参数 | 说明 |
|---|---|
| `--data <目录>` | 数据目录，默认是程序旁的 `world` |
| `--listen <地址>` | 监听地址，公网用 `0.0.0.0`，本机测试用 `127.0.0.1` |
| `--port <端口>` | 监听端口：Windows 默认 80，Linux 直接运行默认 27015，安装脚本默认 8080 |
| `--lan` | 局域网房主模式：允许在本机初始化管理密码 |
| `--self-test` | 只做 SQLite + TLS 自检后退出 |
| `--set-admin` | 从标准输入读入管理密码（12–128 字符，不能与房间口令相同） |
| `--backup <文件>` | 在线备份数据库到指定文件 |

最后记得在防火墙/安全组放行这个 TCP 端口，并在路由器上把外部端口映射到本机端口。

### Linux（systemd 安装包）

适用于 glibc + systemd 的 Linux x86_64，需要 root。解压 `SharedSea-Linux-x64.zip`，目录里只有一个 `install.sh`：

```bash
sudo bash install.sh --check   # 只做环境检查：系统工具、磁盘、SQLite、TLS
sudo bash install.sh           # 安装并交由 systemd 托管
```

安装过程会询问：本机 TCP 端口（默认 `8080`）、房间口令（8–80）、独立管理密码（12–128，输入不回显）。安装后服务随系统启动，关闭终端仍在运行。

| 项目 | 位置 |
|---|---|
| 程序 | `/opt/flotsam/FlotsamServer` |
| 数据 | `/var/lib/flotsam/sea` |
| 服务 | `flotsam@sea.service` |
| 升级前备份 | `/var/backups/shared-sea-*` |

```bash
sudo systemctl status flotsam@sea.service --no-pager
sudo journalctl -u flotsam@sea.service -n 100 --no-pager
```

升级：确认所有玩家和托管实例都已下线，在新包目录执行

```bash
sudo bash install.sh --zh --upgrade
```

脚本会检查空服状态，备份并保留原端口、口令、管理密码、证书和世界；如果报告数据不完整，先核对原部署目录与备份。安装器还会写入 `CAP_NET_BIND_SERVICE`、`ProtectSystem=strict` 等 systemd 加固项，只允许写 `/var/lib/flotsam`。

也可以不进 systemd，用 `Tools/linux.sh` 以普通用户身份运行（`run` / `install` / `status` / `stop` / `backup` / `restore`，数据默认在 `~/.local/share/flotsam-shared-sea/world`）。

## Web 管理台

浏览器打开 `https://IP:端口/`。用 HTTP 访问会被引导到 HTTPS；证书是安装时生成的自签名证书，浏览器可能提示无法验证，请先核实地址和证书再输入密码。

第一次进入（局域网房主在本机，或 Linux 安装时已写入密码）会要求设置独立管理密码：

![管理端登录 / 首次设置本机管理密码](docs/images/web-login.png)

登录后是运行概览，数据通过同端口的 WSS 推送，通常每秒更新：

![运行概览：在线人数、负载、世界日、运行趋势、离线收益、世界资源](docs/images/web-console.png)

| 页面 | 常用操作 |
|---|---|
| 运行概览 | 在线人数、系统负载、世界日；离线收益图和世界资源图各显示前六项 |
| 玩家与浮城 | 按昵称、IP、物品或状态搜索；看库存、调资源、移出、封禁；离线时可改昵称或删浮城 |
| 库存管理 | 按中文、英文或 ID 搜物品，每次增减 1–99（负数扣除）；离线任务排队，上线后核对仓位 |
| 离线收益 | 选玩家看最近 20 次离线期间的采集入库、工坊产出、生产消耗与托管净变化 |
| 世界存档 | 手动存档；读取时所有玩家下线，浮城、物资、航标、离线记录和海域进度一起回退，保留最近 3 份保护档 |
| 海域设置 | 人数上限、航速、资源倍率、自动存档 |
| 安全审计 / 游戏审计 / 运行日志 | 分别筛选和导出；运行日志可暂停滚动或下载；IP 黑名单可添加、备注、解封 |
| 服务器设置 | 查看或更换房间口令；修改管理密码后需重新登录 |

![离线收益报告示例](docs/images/web-income.png)

**重置不可撤销**：在 Web 端输入 `RESET` 并确认后，会断开玩家并清空所有浮城、库存、地图进度、交易与资源任务、封禁、图表和应用历史，只保留端口、证书和登录设置。

## 从源码构建

需要 .NET 10 SDK；客户端编译还需要游戏本体与 BepInEx，仓库不提交这些二进制。

```
Flotsam/                       # 游戏安装目录
├─ Flotsam_Data\Managed\        # 游戏托管 DLL（引用）
├─ BepInEx\core\                # BepInEx 5.4.23.6 的 core（引用）
└─ FlotsamMultiplayer\          # 本仓库
```

```bash
# 单元测试 / 协议自测
dotnet run --project Tests/Tests.csproj -c Release

# 客户端插件（输出 FlotsamCoop.dll，需 GameDir 指向游戏根目录）
dotnet build Source/Client/Client.csproj -c Release -p:GameDir="/path/to/Flotsam"

# 服务端（Linux 单文件；Windows 去掉 -r linux-x64）
dotnet publish Source/Server/Server.csproj -c Release -r linux-x64 --self-contained true \
  -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true \
  -p:IncludeNativeLibrariesForSelfExtract=true -o Server-Linux
```

`Tools/Build.ps1` 是完整打包流程：编译 Windows 服务端 → 跑测试 → 发布 Linux 单文件 → 用 `Tools/PackLinux.py` 把二进制压进 `install.sh`。`Tools/install.template.sh` 是安装脚本模板，`@SHA@` 会在打包时替换成实际校验值。

| 目录 | 内容 |
|---|---|
| `Source/Client/` | BepInEx 插件：船长室 UI、同步、交易、聊天、海图、小地图 |
| `Source/Server/` | 服务端：Ocean 世界状态、Kestrel 监听、Web 管理台、存档队列、审计 |
| `Source/Server/Console/` | 内嵌的 Web 管理台前端（HTML/CSS/JS） |
| `Source/Installer/` | Windows 联机安装器（选择目录、安装、升级、修复、卸载） |
| `Shared/` | 客户端与服务端共用协议（`Wire.cs` 帧协议 + TLS、`Motion.cs` 移动通道） |
| `Tests/` | 控制台测试工程，从协议到地址解析的用例 |
| `Tools/` | 构建、打包、安装器测试、systemd 单元与安装脚本模板 |
| `SimulationWorker/` | 无头模拟 worker 的启动脚本（服务端可选扩展） |

## 仓库结构

```
FlotsamMultiplayer/
├─ Install.cmd / Start.cmd / Stop.cmd / Status.cmd / Backup.cmd / Uninstall.cmd
├─ Source/            Client · Server · Installer
├─ Shared/            Wire.cs · Motion.cs
├─ Tools/             Build.ps1 · PackLinux.py · install.template.sh · linux.sh
├─ Tests/
├─ SimulationWorker/
└─ docs/              使用说明（中/英）、截图
```

> 发布包（安装器、服务端单文件、Linux zip）体积超过 GitHub 单文件限制，不在仓库内，请从 [Releases](https://github.com/chrushXi/Flotsam_online/releases/latest) 下载或按上面的命令自行构建。

## 数据、备份与安全

服务端数据目录（`Server-Windows\world` 或 `/var/lib/flotsam/sea`）：

| 文件 | 说明 |
|---|---|
| `ocean.db` | SQLite 世界库：浮城、库存、地图、交易、审计 |
| `server.pfx` | 服务器自签证书与私钥，**决定服务器身份** |
| `room.key` | 房间口令，服务器自己也会读 |
| `admin.hash` | 管理密码的 PBKDF2 哈希（60 万次迭代） |
| `server.json` | 监听地址、端口、人数上限等配置 |
| `status.json` | 实时状态，供 `Status.cmd` / 安装器读 |
| `ocean.lock` | 单实例锁 |

- 迁移服务器时保留 `server.pfx`，玩家不必重新确认身份；丢掉它等于换了一台服务器。
- 客户端身份、最近记录和界面偏好存在 `BepInEx\config\SharedSea`，**换电脑前私下备份整个目录，尤其是 `.key` 文件**，同一昵称不能代替原身份。
- 备份：`Backup.cmd`、`FlotsamServer --backup <文件>`、`Tools/linux.sh backup`，或空服停机后整目录复制。升级前安装器也会自动备份。
- 世界库、证书、口令、身份密钥都不要发给其他玩家；本仓库的 `.gitignore` 已把它们排除。
- 管理端登录失败 6 次会锁定该 IP 直到服务重启；游戏端和管理端各自独立计数。

## 常见问题

**无法加入** — 核对公网映射、端口和房间口令，确认游戏档案已加载完成；房间满时看在线人数与上限；首次建图要等房主进入海域。

**昵称被占用** — 原玩家需要恢复自己的 `.key`，新玩家换一个昵称；不要两台电脑同时用同一身份。

**看不到 F8 / 游戏更新后异常** — 退出游戏，运行安装器 **一键修复**；仍异常就看 `BepInEx\LogOutput.log`，分享前遮掉个人信息。插件不强制校验游戏版本，未来更新仍可能影响兼容性。

**浏览器提示证书不安全** — 安装器用的是自签名证书，属正常现象；请通过可信渠道核对服务器指纹后再输密码。

**提示等待 / 操作结果未知** — 先看运行日志里的排队、校验、锁等待和处理耗时，网络延迟只占其中一部分；管理端显示「操作结果未知」时先查调整历史或审计，避免重复提交。

**卸载** — 关闭游戏和本机服务，在安装器选择 **卸载**；联机身份、历史、显示选项、本机世界和单机存档都会保留。

## 已知限制

- 客户端仅支持 Windows + BepInEx 5；`install.sh` 只支持 glibc + systemd 的 Linux x86_64。
- 离线模拟只覆盖已保存的普通漂浮物指令与受支持的工坊订单；被预留的物品、特殊任务和完整居民行为不在范围内。
- 游戏本体更新可能影响兼容性，插件不锁游戏版本。

## 文档

- [使用说明（中文，完整版）](docs/user-guide-zh.md)
- [User Guide (English)](docs/user-guide-en.md)

## English

Shared Sea is a BepInEx 5 multiplayer mod for **Flotsam**. A dedicated server hosts one shared sea: every captain keeps their own town, salvage keeps running while offline, and gifts, trades, chat and a full HTTPS admin console come built in. Windows client, Windows/Linux x64 server. See the [English guide](docs/user-guide-en.md) for install, join, hosting and deployment details.

作者允许二次开发与修改；转载或再发布前请先与作者确认。仓库暂未附带正式 LICENSE 文件。