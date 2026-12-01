# RustDesk 自建服务器 · 一键部署

把 [RustDesk](https://github.com/rustdesk/rustdesk) 自建服务端（`hbbs` + `hbbr`）封装成**一个带图形界面的 Windows 单文件 EXE**：双击、填 IP、点启动，就把 ID 服务器和中继服务器跑起来了，不需要 Docker、不需要命令行、目标机不需要装 .NET。

> 面向场景：自己的 Windows Server 云主机（固定公网 IP、3 Mbps 级别小带宽）长期自用，客户端覆盖 Windows / Linux / Android，并可接入 AI 自动化。

![服务端主界面](docs/screenshots/01-server.png)

---

## 特性

- **单文件部署**：`RustDeskServerManager.exe` 内置 `hbbs.exe` / `hbbr.exe` / `rustdesk-utils.exe`，拷过去就能用，首次运行自动释放到 `%ProgramData%`
- **全图形化**：公网 IP 自动探测、端口修改、密钥生成/复制/重新生成、启动/停止、hbbs/hbbr 双进程状态
- **自适应布局**：小分辨率 / 高 DPI 下自动最大化并给内容加滚动条，「启动/停止」固定在底栏始终可见可点
- **一键放行防火墙**：按端口 + 按程序两条规则一起下发，避免首次运行时弹「Windows 已阻止此应用」
- **端口自检**：逐个 bind 测试 5 个 TCP + 1 个 UDP，失败时用 `netstat` 反查占用进程，直接写出进程名与 PID；再检查是否落在 Windows 保留端口段（`10013` 的另一根因），给出清场/换端口/腾端口/永久保留几种解法；也可 `RustDeskServerManager.exe --check-ports` 无界面跑
- **托盘右键菜单**：显示主界面 / 启动服务 / 停止服务 / 清理残留 / 打开数据目录 / 退出——窗口关掉后也摸得回来，退出时会先停掉 hbbs/hbbr，不留进程占着端口
- **一键清理残留**：底栏「清理残留」把界面进程、Windows 服务、残留的 hbbs/hbbr 一次收干净，专门治 `10013` 清不掉的情况
- **开机自启两种形态**：界面常驻（可最小化到托盘）或注册为 **Windows 服务**（同一 exe 加 `--service`，无人值守）；已开着一份时再双击 exe 只会把已有窗口叫出来，不会开第二份
- **客户端配置生成器**：自动产出 Windows 重命名法 / Linux TOML / Android-iOS 三种现成配置文本，复制即用
- **设备列表**：只读解析 hbbs 的 sqlite，直接看已注册设备的主机名 / 系统 / 版本 / 最后在线
- **运行日志**：hbbs、hbbr 的 stdout 实时聚合，按天落盘到 `logs\`
- **小带宽友好**：RustDesk 自适应码率 + P2P 打洞，直连成功时服务器几乎不占带宽

| 客户端配置页 | 运行日志页 |
|---|---|
| ![客户端配置](docs/screenshots/02-client-config.png) | ![运行日志](docs/screenshots/04-logs.png) |

## 快速开始

### 1. 拿到 exe

- 下载 Release 中的 `RustDeskServerManager.exe`（约 54 MB，win-x64），或从源码自行编译（见下文）
- 或者用打包好的 `RustDeskServerManager-v1.0.0.zip`（exe + 使用说明）

### 2. 在云主机上运行

右键 **以管理员身份运行**（放行防火墙、安装服务需要管理员权限）。首次启动会自动：

1. 释放 `hbbs.exe` / `hbbr.exe` / `rustdesk-utils.exe` 到 `C:\ProgramData\RustDeskServerManager\bin\`
2. 生成 ed25519 密钥对到 `data\id_ed25519`、`data\id_ed25519.pub`
3. 自动探测公网 IP（探测失败可手填）

在「① 服务端」页确认公网 IP → 点 **一键放行防火墙端口** → 点 **启动服务**。

### 3. 云控制台放行端口

| 端口 | 协议 | 用途 | 进程 |
|---|---|---|---|
| 21115 | TCP | NAT 类型测试 | hbbs |
| 21116 | **TCP + UDP** | ID 注册与心跳（UDP 必须放行） | hbbs |
| 21117 | TCP | 中继转发 | hbbr |
| 21118 | TCP | WebSocket（Web 客户端） | hbbs |
| 21119 | TCP | WebSocket（Web 客户端） | hbbr |

> 改了 ID 端口 `p` 之后：NAT 测试是 `p-1`，WebSocket 是 `p+2`；中继端口的 WebSocket 是 `relay+2`。界面会自动按规则联动生成防火墙端口列表。

### 4. 配置客户端

到「② 客户端连接」页，把现成配置复制到各端：

- **Windows**：把 `rustdesk.exe` 重命名为 `rustdesk-host=<IP>,key=<KEY>.exe`，双击即自动配置；或在「设置 → 网络」里填 ID/中继服务器与 Key
- **Linux**：在 `~/.config/rustdesk/RustDesk2.toml` 的 `[options]` 里填 `custom-rendezvous-server` / `relay-server` / `key`
- **Android / iOS**：在「设置 → ID/中继服务器」填地址与 Key

### 5. 可选：开机自启

- 界面方式：勾选「打开程序时自动启动服务」+「关闭窗口时最小化到托盘」
- 服务方式：点 **安装为系统服务**，注册为 `RustDeskServerManager` 服务，随系统开机启动、无窗口无托盘

## 目录结构

```
rust-desk-server-manager/
├─ src/RustDeskServerManager/   .NET 9 WinForms 工程（单文件发布）
│  ├─ Program.cs                入口：界面模式 / --service 服务模式
│  ├─ MainForm.cs               五个页签的全部界面
│  ├─ ServerController.cs       hbbs / hbbr 进程托管与日志
│  ├─ KeyManager.cs             密钥生成 + 公网 IP 探测
│  ├─ FirewallManager.cs        netsh 规则下发
│  ├─ ServiceManager.cs         sc 服务安装/卸载/查询
│  ├─ DeviceStore.cs            只读解析 hbbs 的 sqlite 设备库
│  ├─ BinExtractor.cs           内嵌二进制释放
│  └─ AppPaths.cs / AppConfig.cs  路径与配置
├─ docs/                        选型 / 部署 / AI 操作 / 实现说明 + 截图
├─ tools/fetch-vendor.sh        拉取上游二进制（不入库）
├─ vendor/                      上游二进制（构建时内嵌，不入库）
└─ dist/                        发布产物（不入库）
```

## 从源码编译

需要 .NET SDK 9 和 Node 无关依赖；`vendor/` 里的服务端二进制是内嵌资源，编译前必须就位。

```bash
bash tools/fetch-vendor.sh          # 下载 rustdesk-server 1.1.16 到 vendor/server
cd src/RustDeskServerManager
dotnet publish -c Release -o ../../dist/publish
```

产物：`dist/publish/RustDeskServerManager.exe`（自包含单文件，含内嵌二进制）。

## 让 AI 操作远程电脑

RustDesk 本身没有官方 MCP，两条落地路线：

| 路线 | 做法 | 适用 |
|---|---|---|
| **A（推荐）** | 云主机上再跑 `rustdesk-api`（Web 管理台 + REST），AI 侧接社区 `rustdesk-mcp`，通过 REST 做设备管理、远程 shell、文件、截屏 | 想用现成 MCP，也顺便要一个 Web 管理台 |
| **B** | 在被控机上装一个 Agent，经 RustDesk 会话或本地 MCP 暴露 shell/文件能力 | 只控固定几台机器 |

`rustdesk-api` 的 Windows 发行包（`apimain.exe` + `conf/` + `resources/`，约 60 MB）没有打进单 EXE——它需要目录结构，独立部署更稳。配置片段与 MCP JSON 示例见 [`docs/03-AI操作远程电脑.md`](docs/03-AI操作远程电脑.md)。

## 数据目录

```
C:\ProgramData\RustDeskServerManager\
├─ bin\    释放出的 hbbs.exe / hbbr.exe / rustdesk-utils.exe
├─ data\   id_ed25519、id_ed25519.pub、db_v2.sqlite3（设备库）
├─ logs\   hbbs-YYYYMMDD.log / hbbr-YYYYMMDD.log / service-*.log
└─ config.json  公网地址、端口、自启与托盘设置
```

迁移主机：带上 `data\id_ed25519*` 即可，客户端不用重新配置。

## 排障速查

| 现象 | 排查 |
|---|---|
| 客户端连不上 | 安全组是否放了 **UDP 21116**；是否在云厂商 NAT 后面（需要端口映射或直连公网 IP） |
| 一直走中继、速度慢 | P2P 打洞失败，属正常；中继限速默认 32 Mb/s，小带宽够用 |
| 日志 `os error 10013` | 两种可能：①**自己上一份 hbbs/hbbr 或旧服务还独占着端口**（最常见）——点「端口自检」看是谁占的（报告写出进程名与 PID），再点「清理残留」一键收干净；②端口落在 Windows 保留段（Hyper-V/WSL2/Docker 开机占一段动态端口）——换端口 / `net stop winnat && net start winnat` 后立刻启动 / 用 `netsh int ipv4 add excludedportrange ... store=persistent` 永久占用 |
| 日志 `os error 10048` | 端口被占用，多半是界面模式与系统服务同时开着：`sc query RustDeskServerManager`、`tasklist \| findstr /i "hbbs hbbr"` 各查一遍，留一个即可 |
| 端口被占用 | `netstat -ano \| findstr 2111`，再结束对应 PID |
| 首次运行报「Windows 已阻止」 | 用管理员身份点「一键放行防火墙端口」，会补程序级规则 |
| 杀软报 exe 释放 exe | 单文件自解压特性，把 `%ProgramData%\RustDeskServerManager` 与 exe 加入白名单 |
| 密钥丢了 | `data\id_ed25519*` 是唯一凭据，请自行备份；重新生成后所有客户端都要换 Key |

## 文档

- [`docs/01-选型结论.md`](docs/01-选型结论.md) — 为什么是 RustDesk 而不是 CrossDesk，含反选条件
- [`docs/02-部署指南.md`](docs/02-部署指南.md) — 云主机部署、安全组、四端客户端、3 Mbps 调优、排障
- [`docs/03-AI操作远程电脑.md`](docs/03-AI操作远程电脑.md) — rustdesk-api + rustdesk-mcp 路线与安全红线
- [`docs/04-实现说明.md`](docs/04-实现说明.md) — 单 EXE 的实现设计、编译命令、上游来源、已知边界

## 已知边界

- 界面模式与服务模式是两套生命周期。服务在跑时「启动服务」会禁用并提示；要改由界面托管，先「卸载服务」。
- 「一键放行防火墙」「安装/卸载服务」需要管理员权限；非管理员会提示以管理员身份重启。
- `hbbr` 的限速（32 Mb/s）目前没有界面开关，需要改的话得自己加参数。
- 设备列表读的是 hbbs 的库，与 `rustdesk-api` 管理台的数据不互通。

## 许可

本项目以 **GNU Affero General Public License v3.0（AGPL-3.0）** 发布，与 [RustDesk](https://github.com/rustdesk/rustdesk) 保持一致，全文见 [LICENSE](LICENSE)。

注意：

- 本项目会把 RustDesk 官方服务端二进制（`rustdesk-server` 1.1.16，AGPL-3.0）作为内嵌资源打进 EXE 并随程序释放，因此**分发本程序同样受 AGPL-3.0 约束**，需随附许可与上游版权声明。
- 若你把它作为网络服务对外提供并修改了源码，按 AGPL 需向使用者提供对应源代码。
- RustDesk 名称与图标归其作者所有，本项目只是自托管部署的图形化封装，与 RustDesk 官方无隶属关系。

## 免责声明

本项目仅用于自建远程访问自己的设备。请遵守所在地法律法规与云服务商条款，不得用于未授权访问他人计算机。