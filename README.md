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

### GM 人物管理 / 装备插槽 / 背包（二期）

GM 页面左侧为人物列表（在线状态、等级、Lucci、Cash、当前角色），点选后右侧依次是人物管理、装备插槽、背包三个区块，与下方商城维护联动：

- **人物管理**：角色展示区（角色名/账号/在线/胜平负/背包与已穿戴件数）+ 等级/经验/Lucci/Cash 统计格；可编辑等级与经验（一起提交）、Lucci、Cash，并从角色下拉（后端 `characters` 列表）改当前角色；保留按物品 ID 发物品（累加/设为）。
- **装备插槽**：已穿戴物品按装备大类 `equipGroup` 分组展示（图片、名称、复合槽位号与子槽），可一键卸下回背包，也可查看该物品的商城条目。
- **背包**：未穿戴物品以客户端式背包格展示（图片、数量徽标、过期时间）；可改数量（填 0 即删条目）、删除（二次确认，只删未穿戴条目、不影响已穿戴同 ID 装备）、穿戴（`equipGroup=0` 的物品禁用并注明不可穿戴；槽位号预填后端建议槽位、可改）、查看商城条目；清背包有二次确认，保留已穿戴装备与背包扩容。
- **与商城联动**：背包/插槽「查看商城条目」展示该物品在商城目录中的价格与上下架状态，并可定位到下方商城搜索；商城卡片有「发给当前人物」把物品 ×1 累加发到选中人物背包，未选人物时先提示选中。所有操作成功后自动刷新人物/插槽/背包并弹成功气泡；后端数据全程经 `textContent` 上屏防 XSS。
- **API**（均走 GM 鉴权 `X-GM-Token` 头）：`GET /api/account?key=`（详情含 `cash`/`bomber`/`bomberName`/`characters[]`，`inventory[]` 每项含 `itemId`/`name`/`category`/`count`/`equipSlot`/`equipped`/`equipGroup`/`equipGroupName`/`subSlot`/`suggestedEquipSlot`/`expireAt`/`arg1`/`imageUrl`）、`POST /api/account/cash`、`POST /api/account/character`、`POST /api/account/item/count`（0=删条目）、`POST /api/account/equip`（`equipSlot` 可选，缺省用建议槽位）、`POST /api/account/unequip`；既有改金币/等级/发物品/删物品/清背包/物品搜索不变。图片 `imageUrl` 在有 token 时由前端追加编码后的 `&token=`。
- **未验证**：真实客户端中改角色/穿戴/卸下后的外观与背包刷新（在线同步包是否被当前舞台接受）、穿戴子槽公式仅水泡/进阶卡/背景/名牌四类已查清并自动推导，其余分类须显式填复合槽位，待实机补样本校准、过期时间 `expireAt` 的单位（页面仅对疑似秒/毫秒时间戳格式化日期，其余原样展示）。

### GM 商城维护

GM 页面（`data/gm/index.html`，单文件、无外部 CDN）含「商城维护」区块：按分类页签浏览商城目录，支持搜索、上下架/已修改筛选、分页、单件改价与上下架、恢复默认、勾选批量上架/下架/改价/恢复默认，以及卡片「发给当前人物」。设计与图片接入详见 [docs/gm-shop.md](docs/gm-shop.md)。

- **覆盖层存储**：改动不写回基础商城数据，而是以 `origProdId` 为键存入 `bnb.db` 的覆盖层表 `shop_item_overrides`（价格 `price1`/`price2` 与上下架 `listed` 的覆盖值）；无覆盖记录即默认价、默认上架。恢复默认即清除对应覆盖，备份/恢复 `bnb.db` 时覆盖随库一起走。
- **热更新行为**：保存后目录立即热更新（响应带新 `catalogHash` 目录指纹），新进入商城的玩家拿到新目录；**已在商城内的玩家需退出重进商城才看到新目录**，页面操作后也会这样提示。无需重启服务端。
- **API**（均走 GM 鉴权 `X-GM-Token` 头）：`GET /api/shop/categories`（分类与计数）、`GET /api/shop/items?cat=&q=&listed=&modifiedOnly=&page=&size=`（分页列表）、`POST /api/shop/item`（单件改价/上下架）、`POST /api/shop/item/reset`（单件恢复默认）、`POST /api/shop/batch`（批量上下架/改价，未传字段不改）、`POST /api/shop/reset`（批量恢复默认，`origProdIds` 为空数组表示全部恢复）、`GET /api/shop/image?itemId=&origProdId=&cat=`（物品图；`img` 带不了请求头，前端在有 token 时追加 `&token=`）、`GET /api/shop/by-item?itemId=`（按物品 ID 查商城条目，供背包/插槽查看价格与上下架并定位商城搜索）。
- **图片目录约定**：真实图标放 `data/gm/images/`，优先 `{item_id}.png`、回退 `{orig_prod_id}.png`；都没有时后端返回分类占位 SVG，页面已注明那是占位图、不是真实图标。从客户端提取的图标默认不进公开仓库（`.gitignore` 已排除该目录下实际图片、仅保留 `README.md`），放图规则见 [data/gm/images/README.md](data/gm/images/README.md)。
- **未验证**：真实客户端退出重进商城后看到新目录、占位图与真实图标的实际切换、放入真实图标后是否需重启才生效，均未实机验证（见 docs/gm-shop.md 未验证清单）。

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
