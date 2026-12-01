# RustDesk 自建远程桌面（Windows Server 单 EXE 版）

给一台 Windows Server 云主机（固定 IP、3 Mbps）自建 RustDesk 远程桌面服务端，服务端封装成**带界面的单个 EXE**，双击即可完成部署；同时给出"让 AI 操作远程电脑"的两条落地路线。

## 为什么选 RustDesk 而不是 CrossDesk

| 约束 | RustDesk | CrossDesk |
|---|---|---|
| 服务端跑 **Windows Server** | 官方 Windows 原生二进制（hbbs.exe / hbbr.exe） | 官方自托管只有 Docker 镜像 + coturn |
| 服务端做成**带 UI 的单 EXE** | 托管两个静态 exe 即可 | 要打包 Go 服务 + coturn + 端口段，逆上游 |
| Linux / Windows / 安卓 三端 | 客户端齐全 | 客户端齐全（平手） |
| AI 操作远端 | 无官方 MCP，靠 `rustdesk-api` + `rustdesk-mcp` 补 | v1.7.x 内置 MCP（略优） |
| 3 Mbps 小带宽 | 自适应码率 + P2P 打洞 | WebRTC，弱网好但中继需 UDP 端口段 |

结论：**传输选 RustDesk，AI 那层用 rustdesk-api + rustdesk-mcp 补**。完整对比与"何时该改选 CrossDesk"见 `docs/01-选型结论.md`。

## 产物

```
dist/publish/RustDeskServerManager.exe     # 53.9 MB，win-x64 自包含单文件
dist/RustDeskServerManager-v1.0.0.zip      # 交付包（exe + 说明）
```

拷贝到云主机上双击即用，**目标机无需安装 .NET**。首次启动会：

1. 把内嵌的 `hbbs.exe` / `hbbr.exe` / `rustdesk-utils.exe` 释放到 `%ProgramData%\RustDeskServerManager\bin\`
2. 生成 ed25519 密钥对到 `data\id_ed25519{,.pub}`
3. 自动探测公网 IP（可手改）

## 三步上线

1. **拷 exe 到云主机**，右键"以管理员身份运行"（要放行防火墙、装服务必须管理员）。
2. 在「① 服务端」填公网 IP（一般已自动填好），点 **一键放行防火墙端口**，再点 **启动**。
3. 在云控制台安全组放行 TCP `21115,21116,21117,21118,21119` 与 UDP `21116`；然后到「② 客户端连接」按提示配置各端客户端。

需要开机自启/无人值守时，点 **安装为 Windows 服务**（同一 exe 带 `--service` 启动）。

### 端口速查

| 端口 | 协议 | 用途 | 进程 |
|---|---|---|---|
| 21115 | TCP | NAT 类型测试 | hbbs |
| 21116 | TCP + UDP | ID 注册与心跳（UDP 必需） | hbbs |
| 21117 | TCP | 中继 | hbbr |
| 21118 / 21119 | TCP | WebSocket（Web 客户端用） | hbbs / hbbr |

## 目录结构

```
src/RustDeskServerManager/   .NET 9 WinForms 单文件工程
docs/                        01 选型 / 02 部署 / 03 AI 操作 / 04 实现说明
tools/fetch-vendor.sh        拉取上游二进制到 vendor/（不入库）
vendor/                      上游二进制（hbbs/hbbr/rustdesk-utils、rustdesk-api）
dist/                        发布产物
```

## 自己编译

```bash
bash tools/fetch-vendor.sh                      # 拉 vendor/server（内嵌资源来源）
cd src/RustDeskServerManager
dotnet publish -c Release -o ../../dist/publish
```

## AI 操作远程电脑

| 路线 | 做法 | 适用 |
|---|---|---|
| A | 云主机上跑 `rustdesk-api`（Web 管理台 + REST），AI 侧接 `rustdesk-mcp` | 想用现成 MCP / 要 Web 管理台 |
| B | 在被控机装一个 Agent，通过 RustDesk 会话或本地 MCP 暴露 shell/文件能力 | 只控固定几台机器 |

配置片段、MCP JSON 示例与安全红线见 `docs/03-AI操作远程电脑.md`。

## 文档索引

- `docs/01-选型结论.md` — RustDesk vs CrossDesk，逐条对比与反选条件
- `docs/02-部署指南.md` — 云主机部署、安全组端口表、四端客户端配置、3 Mbps 调优、排障
- `docs/03-AI操作远程电脑.md` — 两条 AI 路线与安全边界
- `docs/04-实现说明.md` — 单 EXE 的实现设计、编译命令、vendor 来源、已知边界

## 已知边界

- 界面模式与服务模式不要同时启动（端口冲突）。
- 一键放行防火墙、安装/卸载服务需要管理员权限。
- hbbr 默认限速（32 Mb/s）未做界面开关。
- 单 exe 首次运行会释放 exe 到 ProgramData，部分杀软可能报可疑，需要加白名单。

## 许可

本仓库自有代码（`src/`、`docs/`、`tools/`）以 MIT 发布；打包进 exe 的 RustDesk 服务端二进制遵循上游 **AGPL-3.0**，分发时请保留上游许可与版权声明（见 `vendor/server` 内 license 文件与 https://github.com/rustdesk/rustdesk-server ）。
