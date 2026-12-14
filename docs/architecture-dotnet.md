# .NET 版架构说明

BnbEmu（泡泡堂美服服务端模拟器）Kotlin/Netty 版基线 `e5f5491` 移植到 .NET 10 的架构与取舍。原版架构见 `docs/architecture.md`（Kotlin 版），协议逆向结论见 `docs/source-agents-notes.md`，逐文件对照见 `docs/coverage-matrix.md`。

## 总览

- 单服务端项目 `src/BnbEmu.Server`（net10.0）+ xUnit 测试 `tests/BnbEmu.Server.Tests`，命名空间按目录 `BnbEmu.Server.*`。
- 成熟库优先：Microsoft.Extensions.Hosting/DependencyInjection/Logging（宿主、DI、日志）、YamlDotNet（Config.yaml）、Microsoft.Data.Sqlite（显式 SQL，不上 ORM）、System.Text.Json（GM 与数据文件）、System.Text.Encoding.CodePages（MS936/GBK 字符串编码）。自研仅限协议特有逻辑：非标准 CRC8/CRC32/Adler32 变体、SSD 块变换、帧封装——均在代码注释中注明与标准实现/BCL 的差异。
- 消除全局可变状态：原 `object`/companion 全局状态收敛到 `GameContext`（单例注入，持有配置、玩家/市场服务、房间与大厅状态、在线会话、注册表、执行器）；纯函数与常量表才静态。
- 业务注释全简体中文；标识符、opcode 名、客户端出处原文保留。

## 协议四层

线协议与原客户端逐字节兼容，内部四层分离（`Protocol/`）：

1. **帧层** `FrameCodec`：seq 两方向独立计数（初始 40、步进 3、每连接重置）；S→C banner 明文帧、S→C 加密帧 `[hc][0x00][Encode4(len)][payload][CRC8]`、C→S 加密帧 `[hc][uid:2][len^0x69][payload][CRC8]`；流加密与 CRC8 key 语义逐项对照原 `netty/Codec.kt`。headerCode/CRC/长度非法按原版语义断开连接。
2. **字段层** `PacketReader`/`PacketWriter`（ref struct）：语义化 API `ReadByte/ReadBoolean/ReadUInt16/ReadInt32/ReadString/ReadCipherString/ReadTokenString/ReadEncryptedString/ReadRawBytes/Skip/Remaining` 与对应 Write 方法，替代原 `Decode1/2/4/Str`、`Encode1/2/4`。越界抛带 offset/opcode 上下文的 `ProtocolException`；原版宽容语义（CipherStr 长度 clamp、TokenStr 越界回空串、截断静默、尾随字节忽略）在实体 Parse 层按原 handler 行为保留，不擅自改严格。字符串走 MS936（GBK）。
3. **包体层（实体化）**：每个 C→S 包一个 `sealed record XxxRequest : IInboundPacket<XxxRequest>`，`Parse` 只做字节→实体；每个 S→C 包一个 `sealed record XxxPacket : OutboundPacket`，`Write` 只做实体→字节，工厂 `FromDomain(...)` 在构造时快照领域状态（构造后改领域状态不影响已建实体）。原始转发/模板类包保留具名字节字段，不硬拆假字段；语义未逆向的字段保留 `UnkNNN` 原名 + 中文 TODO，不虚构语义。
4. **分发层** `PacketDispatcher`：读 Encode2 opcode 查注册表路由到 handler；未知 opcode 忽略并计数、连接保持（原版语义）；handler 异常隔离——只记 opcode/包名/长度（不记 payload）后断开该连接，不崩进程。

handler 只写业务逻辑：`IPacketHandler<TRequest>.Handle(ClientSession, TRequest)` 入参是已解析实体，不再直接读字节流；发送先把领域状态映射为出站实体再 `session.Send(...)`。

敏感字段脱敏：密码、会话密钥/票据、房间密码、bombToken、聊天内容在实体 `ToString` 与日志中一律脱敏；协议日志只记 opcode、包名、长度。

## 注册表替代 ClassGraph

原版靠 ClassGraph 扫描 handler 名/packet 类名绑定 opcode（`opcode_recv.yaml` 321 行、`opcode_send.yaml` 164 行）。NET 版：

- 两份 yaml 原样保留在 `data/` 作为数据源，`OpcodeTable` 加载；
- `PacketRegistry` 显式注册 handler 与出站实体类型（变体包/原名不一致时传显式原名），集中点 `Handlers/HandlerRegistration.cs`；
- 注册冲突、yaml 未定义在启动时 fail-fast，启动日志汇总注册情况；注册齐全性由测试核实，不靠肉眼。

> 现状（2026-12-14）：集成已完成，269 个 Handler 与 124 个发送包实体注册、仓储/GM/大厅周期推送/断线回调均已接线，本节即实际运行形态；真实客户端联机待实机验收。

## 并发模型：GameExecutor 串行

原版单 Netty worker EventLoop 串行语义由 `GameExecutor` 对应：单线程逻辑执行器，全部业务（包处理、定时器、房间/对局 tick、passport 账号查询）经 `Post(Action)`/`Schedule(TimeSpan, Action)`（可取消）投递到同一逻辑线程串行执行，共享状态无锁。网络 I/O 线程只收发字节。动作异常只记录不杀线程；停机时排空队列。房间级动作同样经执行器串行（原 Room actor 语义）。

## 持久化：schema 兼容

- SQLite 单文件（默认 `./bnb.db`），Microsoft.Data.Sqlite 显式 SQL。表结构与原 Exposed 建表**逐列兼容**，旧 `bnb.db` 可直接续用：
  - `players`：user_id 主键、username/username_key（唯一索引）/char_name（索引）/level/exp/lucci/cash/win/draw/lose/motto/favorite/bomber/inventory_json/updated_at，全部 NOT NULL、无列默认值（与原表一致）；
  - `market_listing`：id 自增主键、seller_user_id（索引）/seller_name/item_id/price/expire_at_ms/status（默认 1）。
- 启动校验：`integrity_check` + `foreign_key_check` + 表列/索引形状核对，与原 schema 不兼容时拒绝启动（不写坏旧档）；`CREATE TABLE IF NOT EXISTS` 只补缺表，不擅自改表。
- 并发与耐久：单连接 + 实例锁串行化读写（对应原 `synchronized(dbLock)`），WAL、`busy_timeout=5000`、`synchronous=NORMAL`、外键开启；连接池关闭，停服后文件句柄确实释放（停服复制 `bnb.db` 即备份）。
- 档案级互斥沿用原 `synchronized(profile)` 即 `lock(profile)`；落库快照在档案锁内取一致副本。
- 兼容原版接受的 `jdbc:sqlite:` 前缀路径写法。

## 配置与数据

- `Config.yaml` 键与原版完全兼容（debugMode/showDecValue/database/player/battle/network/room/gm），未知键忽略、缺省回落代码默认值；覆盖顺序：代码默认值 < Config.yaml < 环境变量 `BNBEMU_*`（如 `BNBEMU_GM_TOKEN`，token 永不入日志）。推送版 `gm.token` 为空，须自行设置。
- `data/`（原 `src/main/resources`，16 文件）与 `resource/`（750 文件）原样复制到仓库根；`DataResource` 从工作目录、再从程序目录逐级向上定位同时含 `data/` 与 `resource/` 的根，缺失 fail-fast 并列出尝试路径。**必须在仓库根启动**（Config.yaml 与 data/ 按 CWD 定位）。
- GM 控制台（`Gm/`，默认关）：HttpListener 实现（与原版用 JDK 内置 httpserver 的取舍一致，不为几个路由上 ASP.NET Core），并发上限 4；默认只绑 127.0.0.1，公网绑定（0.0.0.0）无 token 拒绝启动；`X-GM-Token` 头或 `?token=` 鉴权。JSON 用 System.Text.Json（原版手写极简 JSON）。

## 与原版的差异清单

对外行为（协议字节、端口、配置键、存档 schema）默认与原版一致；以下为内部结构差异与已修正的原版 bug/不一致，均有代码注释标注：

### 已修正的原版 bug / 不一致（不影响协议兼容）

| 项 | 原版 | .NET 版 |
|---|---|---|
| passport 密码入日志 | 打印密码本体 | 永不入日志，实体 ToString 脱敏（`Networking/PassportServer.cs`） |
| GM 广播正文入日志 | 记录公告正文 | 只记送达人数与长度（`Gm/GmService.cs`） |
| 充值溢出 | cash 接近上限时 amount 过大 int 溢出回绕成负数 | long 计算后封顶 MaxCash/MaxLucci（`Services/PlayerService.cs`） |
| 商城商品计数 | 测试断言 12054，与自身过滤逻辑（下发目录过滤 46 件隐藏水泡样式）不一致，基线即自相矛盾 | 按过滤意图修正期望 12008（`tests/.../ChineseNamesTest.cs`） |
| 结算经验上限 ≤0 | 死循环挂死结算线程 | 明确抛 ArgumentOutOfRangeException（`Services/PlayerService.cs`） |
| 市场改价 id 不存在 | 非空断言崩溃 | 抛 KeyNotFoundException（`Persistence/MarketRepository.cs`） |
| 地图模板长度校验 | int 乘法溢出可能误判 | long 比较，防护性收紧（`Data/MapTemplate.cs`） |
| GM 请求体无上限 | 无上限 | 设请求体上限，防异常大包拖垮 GM 线程（`Gm/GmHttpServer.cs`） |

### 结构性差异（行为等价）

- Netty → BCL Socket + Host 托管服务（TcpGameServer/BattleUdpBridge/UdpHandshakeServer/PassportServer）；单 EventLoop → GameExecutor 单线程串行。
- ClassGraph 扫描绑定 → 显式注册表 + 启动校验（见上）。
- 全局 `object` 状态 → GameContext 单例注入；`ClientSocket` → `ClientSession`。
- Exposed ORM → Microsoft.Data.Sqlite 显式 SQL（schema 不变）；tinylog → Microsoft.Extensions.Logging；手写 JSON → System.Text.Json；`ColorConsoleWriter` 不再需要。
- `ServerConfig.kt` 拆为 AppConfig/ConfigLoader/ServerConstants；`BattleConfig.kt` 并入配置；`PKT.kt` 改名 BufferManipulator；`Codec.kt` 帧层与字段层分离。
- 仓储补 `Close`（原版无 close）以便停服释放文件句柄。
- 环境变量 `BNBEMU_*` 覆盖为新增（原版无），不改变 Config.yaml 语义。

### 未移植 / 未复制（详见覆盖矩阵）

- 测试 72 文件中 11 个未逐项移植（多依赖缺失的 `cap/*.bin` 抓包资产，如 SetPlayerTest 29 项、CaptureFixtures）；23 个合并移植、38 个同名移植。
- `tools/` 仅保留 replay/回归资产（11 文件原样复制）；client patch 脚本（9）、data 构建脚本（5）、一次性研究脚本（15）与 `test_gameplay_events.py` 未复制，分类理由见覆盖矩阵。
- `launcher/` 原样保留但未适配 .NET 服务端（仍拉 Kotlin 源码 + JDK/Maven）；`CONTRIBUTING.md`、`MULTIPLAYER_CHECKLIST.md`、原版 CI 未随附。
