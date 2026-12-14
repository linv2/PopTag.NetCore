# BnbEmu（.NET 10 版）

泡泡堂美服（PopTag / Crazy Arcade 北美客户端）服务端模拟器的 .NET 10 移植版。原版为 Kotlin/Netty，本仓库以 linv2/BnbEmu 基线 `e5f5491`（2026-12-14）为对照逐项移植：协议字节、端口、配置键、存档 schema 与原版兼容，内部重构为协议四层 + 收发包体强类型实体化。逐文件对照见 [docs/coverage-matrix.md](docs/coverage-matrix.md)，架构与差异清单见 [docs/architecture-dotnet.md](docs/architecture-dotnet.md)，协议逆向结论见 [docs/source-agents-notes.md](docs/source-agents-notes.md)。

单机向：任意账号密码登录，进入怪物/激战/练习模式游玩；尽量保持客户端与服务端版本匹配，否则可能出现地图无法读取等问题。不做联机功能规划，专注单机。

> ⚠️ 当前状态（2026-12-14 快照）：各模块代码已移植，但 handler/出站实体显式注册（`Handlers/HandlerRegistration.cs`）与 Program 模块接线（仓储初始化、GM 控制台、大厅周期推送、断线离房回调）尚未完成集成，真实客户端联机未验证。详见文末「已知限制 / 未验证」。

## 构建与运行

需要 .NET SDK 10（`global.json` 锁定 10.0.100 起、rollForward latestFeature）。在仓库根目录执行：

```bash
dotnet build BnbEmu.slnx
dotnet run --project src/BnbEmu.Server
```

**必须在仓库根目录启动**：`Config.yaml` 按工作目录加载，`data/`、`resource/` 按工作目录（再程序目录）逐级向上定位，找不到 fail-fast。发布产物运行时同理，工作目录须能定位到含 `data/` 与 `resource/` 的根（Docker 镜像已按此布局）。

跑测试（同样在仓库根）：

```bash
dotnet test BnbEmu.slnx
```

## 端口

| 端口 | 协议 | 用途 |
|---|---|---|
| 3838 | TCP | EN（美服）客户端，banner Ver=18；登录、频道、房间全部业务 |
| 3848 | TCP | nation=china 客户端，banner Ver=63 |
| 47611 | TCP | Nexon passport 登录（先在此验证账号换票据再连 3838） |
| 3839 | UDP | UDP 握手探测 + 局内帧 NAT 兜底入口（= battleUdpBasePort - 1，随基端口移动） |
| 4849 | UDP | china 客户端 UDP 握手 |
| 3840–3847 | UDP | 局内中继（battleUdpBasePort + slot，共 8 槽，基端口可配） |
| 18080 | TCP | GM 控制台（默认关、默认只绑 127.0.0.1，端口可配） |

部署到公网时云安全组须放行以上端口，并把 `Config.yaml` 的 `network.serverIp`、`network.battleUdpHost` 改为公网 IP（这是告诉客户端要连的地址）。

## 配置 Config.yaml

键与原版完全兼容，未知键忽略、缺省回落代码默认值。覆盖顺序：代码默认值 < Config.yaml < 环境变量 `BNBEMU_*`（如 `BNBEMU_SERVER_IP`、`BNBEMU_DATABASE_PATH`、`BNBEMU_GM_ENABLED`、`BNBEMU_GM_TOKEN`）。

| 键 | 说明 | 默认 |
|---|---|---|
| `debugMode` | 记录协议收发与局内详细调试日志 | `true` |
| `showDecValue` | 打印每个底层字段解出值 | `false` |
| `database.path` | SQLite 存档路径 | `./bnb.db` |
| `network.serverIp` | 对外宣告的服务器 IP（op1/op11/op7） | `127.0.0.1` |
| `network.battleUdpHost` | 局内 Bot UDP 宿主机 IPv4（op136 peers） | `127.0.0.1` |
| `network.battleUdpBasePort` | 局内 UDP 中继基端口（槽位 = 基 + slot） | `3840` |
| `player.defaultLucci` / `defaultCash` / `defaultLevel` | 新建存档默认金币/点券/等级 | `1234567` / `0` / `5` |
| `room.autoBotCount` | 普通 PvP 房自动入座 Bot 数（0 关，上限 7） | `3` |
| `room.autoBotBrain` | Bot 大脑 dummy / basic / tactical | `tactical` |
| `room.autoBotBomber` | Bot 角色 id | `10` |
| `battle.*` | 单局超时、结算延时、去重窗口、结算经验/金币等（见文件内注释） | 见 Config.yaml |
| `gm.enabled` / `gm.host` / `gm.port` | GM 网页控制台开关/绑定/端口 | `false` / `127.0.0.1` / `18080` |
| `gm.token` | GM API 鉴权 token（请求头 `X-GM-Token`） | **推送版已清空，须自行设置** |

GM 控制台默认关；开启后默认只绑本机，远程访问用 SSH 隧道：`ssh -L 18080:127.0.0.1:18080 <服务器>` 后打开 `http://127.0.0.1:18080`。如需公网直连，`gm.host` 改 `0.0.0.0` 且**必须设置 `gm.token`**（否则拒绝启动），同时安全组放行端口。token 建议用环境变量 `BNBEMU_GM_TOKEN` 注入，不要把真实值写进仓库。

## 存档 bnb.db

- SQLite 单文件，表结构（`players`、`market_listing`）与原版 Exposed 建表逐列兼容，**旧版 `bnb.db` 可直接续用**，放仓库根（或改 `database.path`）即可。
- 启动做完整性与 schema 形状检查，与原 schema 不兼容时拒绝启动，不会写坏旧档。
- 备份：停服后复制 `bnb.db` 文件即可（WAL 模式，停服确保句柄释放；运行中复制请连 `-wal`/`-shm` 一起或先停服）。恢复即把文件放回原路径。
- `*.db` 已在 .gitignore 中，不进仓库。

## Docker

```bash
docker compose up -d --build
```

多阶段构建（sdk:10.0 构建、runtime:10.0 运行），镜像内 `/app` 为工作目录并带 `data/`、`resource/`、`Config.yaml`；compose 已映射全部 TCP/UDP 端口，存档以 `./bnb.db:/app/bnb.db` 挂卷持久化（备份即停服复制宿主机该文件）。改公网 IP 等配置可取消 compose 中 Config.yaml 挂载注释后改本地文件。**镜像实际构建未验证**（见已知限制）。

## launcher 说明

`launcher/` 是原版自带的 Windows 桌面启动器（C# WPF / .NET 9），原样保留、与源仓库逐字节一致。它按原逻辑用 git 拉取 Kotlin 源码、准备 JDK 与 Maven 一键运行后台服务，并能拼装客户端目录启动游戏——**尚未适配本 .NET 服务端**（不会启动 .NET 版服务），Windows 构建未验证。用法见 `launcher/README.md`。当前运行 .NET 服务端请用上面的 dotnet 命令或 Docker。

## tools 回放测试

`tools/` 保留原版 replay/回归资产（Python 3，原样复制）。先启动服务端（仓库根 `dotnet run --project src/BnbEmu.Server`），再在仓库根运行：

```bash
python tools/replay_test.py            # 真实 C→S 字节回放 3838，验帧格式/加解密/CRC8/握手链
python tools/replay_passport.py        # passport 47611 帧回放（依赖 cap/ 抓包资产，仓库内缺失）
python tools/test_udp_handshake.py     # UDP 握手探测
python tools/test_room_select_bomber.py# 房间切换角色 op87→op105
python tools/test_bomb_explosion.py    # 水泡放置/爆炸广播
python tools/test_ai_sync.py           # AI 放泡/引爆同步
```

`tools/decode_final.py` 是上述脚本依赖的协议解码器。未随附的 client patch / data 构建 / 一次性研究脚本分类见覆盖矩阵，需要时从源仓库取。

## 目录结构

```
src/BnbEmu.Server/   服务端（Protocol/Codec/Configuration/Domain/Data/Persistence/
                     Services/Game(+Bot/Sim/Headless)/Packets/Handlers/Networking/Gm）
tests/               xUnit 测试
data/                原 src/main/resources（opcode 表、物品/商城数据、本地化、GM 页面）
resource/            服务端读取的客户端资源子集（fx/Map、fx/Attr、fx/ObjectTable、fx/TileInfo）
tools/               replay 回归脚本与样本
launcher/            Windows 启动器（已适配 .NET 10 服务端）
docs/                覆盖矩阵、.NET 架构、原版逆向笔记
Config.yaml          配置（键兼容原版）
```

## 已知限制 / 未验证

以下均以 2026-12-14 代码现状为准，不夸大：

- **集成已完成**（2026-12-14）：269 个 Handler 与 124 个发送包实体已注册，仓储/GM 控制台/大厅周期推送/断线离房均已接线，replay 回放全过；真实客户端联机仍待实机验收。
- **真实客户端联机未验证**：未做真机端到端登录/对局验收；自动化测试与回放不能替代实机验证。
- **cap 抓包资产缺失**：`cap/*.bin` 不在仓库内（原版亦缺，原版基线 576 项测试 17 失败/15 错误主因即此）；依赖它的黄金字节断言跳过或未移植（测试 72 文件中 11 个未逐项移植，见覆盖矩阵），`tools/replay_passport.py` 同样跑不了。
- **launcher 已适配 .NET 10**（SDK 探测/下载、dotnet publish、运行发布产物，Linux 上 EnableWindowsTargeting 构建 0 警告 0 错误）；Windows 实机运行未验证。
- **Docker 镜像构建未验证**：Dockerfile/compose 已按仓库布局编写，未实际 `docker build` 跑通。
- 语义未逆向的协议字段保留 `UnkNNN` 占位名与中文 TODO，字节与原版一致、语义待真机/逆向确认。
- 原版 `CONTRIBUTING.md`、`MULTIPLAYER_CHECKLIST.md` 与 CI 未随附；`tools/` 部分脚本未复制（见覆盖矩阵分类）。

## 许可

见 [LICENSE](LICENSE)（沿用原版）。
