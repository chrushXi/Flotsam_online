## 同一片海 · Flotsam 联机 0.4.3

《Flotsam（浮游世界）》的联机插件：一台服务器承载一片共享海域，多位玩家的浮城在同一片水里打捞、生产、交易、聊天，下线后浮城留在海上继续托管。

### 下载

| 用途 | 文件 | 说明 |
|---|---|---|
| 玩家装插件 | `Flotsam-SharedSea-Setup.exe` | 自动识别游戏目录，安装 / 升级 / 修复 / 卸载 |
| Windows 整包 | `SharedSea-Windows-0.4.3.zip` | 插件 + 服务端 + 一键 `.cmd` 脚本 |
| Linux 公网服 | `SharedSea-Linux-x64.zip` | 解压得到 `install.sh`，需要 glibc + systemd 的 x86_64 |
| 同上的单文件版 | `install.sh` | 自解压脚本，不想解压时直接用 |
| 离线说明 | `SharedSea-Guide.html` | 单页图文说明 |
| 完整性校验 | `SHA256SUMS.txt` | `Get-FileHash .\文件名 -Algorithm SHA256` / `sha256sum -c` |

### 玩家安装

1. 关闭游戏，运行 `Flotsam-SharedSea-Setup.exe`，把「游戏位置」指到有 `Flotsam.exe` 的目录。
2. 首次点 **安装插件**；检测到旧版点 **一键升级**；同版本缺文件点 **一键修复**。
3. 从 Epic 启动游戏，等主菜单载入玩家档案，点右上角 **多人游戏** 或按 **F8** → **加入服务器**，填房主给的地址、昵称和口令。

### 公网服务器

Linux（需要 root）：

```bash
sudo bash install.sh --check
sudo bash install.sh
```

按提示填本机 TCP 端口（默认 8080）、房间口令（8–80）和独立管理密码（12–128）。装完由 `flotsam@sea.service` 托管，程序在 `/opt/flotsam`，数据在 `/var/lib/flotsam/sea`，管理端是 `https://IP:端口/`。

Windows：解压整包，运行 `Start.cmd`，或在 `Server-Windows` 目录执行 `FlotsamServer.exe --data world --port 8080`。

玩家在游戏里填 `公网IP:公网端口`；有端口映射时填外部端口，游戏和管理端用同一个端口。

### 从 0.4.2 升级

- 客户端：安装器会检测到旧版本，点 **一键升级** 即可，身份、设置和存档都保留。
- 服务端：确认空服后再升级，`sudo bash install.sh --zh --upgrade` 会先备份再替换，失败自动回滚。

### 已知限制

- 客户端只支持 Windows + BepInEx 5；安装脚本只支持 glibc + systemd 的 Linux x86_64。
- 离线模拟只覆盖已保存的普通漂浮物指令与受支持的工坊订单。
- 不锁游戏版本，游戏本体更新仍可能影响兼容性。

完整说明见仓库 [README](https://github.com/chrushXi/Flotsam_online#readme)、[中文手册](https://github.com/chrushXi/Flotsam_online/blob/main/docs/user-guide-zh.md) 和 [English guide](https://github.com/chrushXi/Flotsam_online/blob/main/docs/user-guide-en.md)。