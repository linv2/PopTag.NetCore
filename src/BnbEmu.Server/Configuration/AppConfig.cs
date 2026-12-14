namespace BnbEmu.Server.Configuration;

/// <summary>
/// 服务端配置（对照原 utils/ServerConfig.kt 的 AppConfig 及各子配置，键名与默认值完全兼容）。
/// BattleConfig 原在 server/BattleConfig.kt，按骨架分工放在 Configuration 命名空间；
/// 其组合的 SimConfig（原 server/sim/SimTypes.kt）字段与默认值一并在此定义，
/// Game.Sim 仿真内核直接复用本类型，不要再定义第二份。
/// </summary>
public sealed record AppConfig
{
    public bool DebugMode { get; init; } = true;
    public bool ShowDecValue { get; init; }
    public DatabaseConfig Database { get; init; } = new();
    public PlayerDefaultsConfig Player { get; init; } = new();
    public BattleConfig Battle { get; init; } = new();
    public NetworkConfig Network { get; init; } = new();
    public RoomConfig Room { get; init; } = new();
    public GmConfig Gm { get; init; } = new();
}

public sealed record DatabaseConfig
{
    /// <summary>SQLite 存档路径（旧 bnb.db 表结构兼容，可续用）。</summary>
    public string Path { get; init; } = "./bnb.db";
}

public sealed record PlayerDefaultsConfig
{
    /// <summary>新建存档默认 Lucci（原 domain DEFAULT_LUCCI）。</summary>
    public int DefaultLucci { get; init; } = 1234567;

    public int DefaultCash { get; init; }

    /// <summary>新建存档默认等级（原 domain DEFAULT_LEVEL）。</summary>
    public int DefaultLevel { get; init; } = 5;
}

public sealed record NetworkConfig
{
    /// <summary>对外宣告的服务器 IP：op1/op11/op7 里告诉客户端要连的地址。本地单机默认 127.0.0.1，部署到公网时改成公网 IP。</summary>
    public string ServerIp { get; init; } = "127.0.0.1";

    /// <summary>局内 Bot UDP 宿主机 IPv4（op136 peers 里宣告）。</summary>
    public string BattleUdpHost { get; init; } = "127.0.0.1";

    /// <summary>局内 UDP 中继基端口（槽位端口 = 基端口 + slot，握手端口 = 基端口 - 1）。</summary>
    public int BattleUdpBasePort { get; init; } = 3840;
}

/// <summary>
/// 房间默认行为配置（目前只有「建房自动补位机器人」）。
/// 仅作用于普通 PvP 房（sessionMode=1 + sessionType=0）；练习房 / 激战 / 怪物模式槽位布局固定，不受影响。
/// </summary>
public sealed record RoomConfig
{
    /// <summary>创建普通 PvP 房时自动入座的服务端 Bot 数量（0 = 不自动添加，上限 7）。</summary>
    public int AutoBotCount { get; init; } = 3;

    /// <summary>自动入座 Bot 使用的大脑 ID（dummy / basic / tactical）；非法值回落 dummy。</summary>
    public string AutoBotBrain { get; init; } = "tactical";

    /// <summary>自动入座 Bot 使用的角色（CharacterType.PoshEvie = 10）。</summary>
    public int AutoBotBomber { get; init; } = 10;
}

public sealed record GmConfig
{
    /// <summary>GM 控制台开关，默认关；开启后也默认只绑本机。</summary>
    public bool Enabled { get; init; }

    /// <summary>绑定地址。默认 127.0.0.1（SSH 隧道访问）；改 0.0.0.0 公网开放必须同时设 token。</summary>
    public string Host { get; init; } = "127.0.0.1";

    public int Port { get; init; } = 18080;

    /// <summary>API 鉴权 token（请求头 X-GM-Token）；空 = 仅本机绑定时允许无 token。推送版必须为空，禁止写真实值进仓库。</summary>
    public string Token { get; init; } = "";

    /// <summary>日志/诊断用脱敏表示，永不输出 token 本体。</summary>
    public override string ToString() =>
        $"GmConfig {{ Enabled = {Enabled}, Host = {Host}, Port = {Port}, Token = {(Token.Length == 0 ? "(空)" : "***")} }}";
}

/// <summary>
/// 纯仿真规则配置（原 server/sim/SimTypes.kt 的 SimConfig，字段与默认值逐项对照）。
/// 在线与无头共用唯一数据源；在线预设见 <see cref="BattleConfig.DefaultOnlineSimConfig"/>。
/// </summary>
public sealed record SimConfig
{
    public const long ClientTickMs = 30;
    public const long DefaultMatchTimeoutMs = 180_000;
    public const long DefaultTrappedTimeoutMs = 7_000;
    public const long DefaultMountLockMs = 450;
    public const long DefaultDismountLockMs = 1_500;
    public const long DefaultDartCooldownMs = 250;
    public const long DefaultBoxPushHoldMs = 180;
    public const long DefaultBoxSlideMs = 300;
    public const long DefaultLaunchedBombActivationDelayMs = 500;
    public const int DefaultDeathDropPercent = 60;
    public const int CellPx = 40;
    public const int DefaultBoardCols = 15;

    /// <summary>水泡引信时长（ms）。</summary>
    public long BombFuseMs { get; init; } = 2_800;

    /// <summary>水柱伤害持续窗口（ms，对齐客户端 Fire00 19 帧 ≈ 570ms）。</summary>
    public long FlameWindowMs { get; init; } = 570;

    /// <summary>
    /// 角色被水泡困住后超时自动阵亡时长（ms）。对齐 CA.exe m_goBubble.counter：
    /// 30ms/帧（sub_55ADDD），counter&gt;150 开始变白，counter&gt;=200 爆泡死亡（叠加起手动画约 6.5~7.0s）。
    /// </summary>
    public long TrappedTimeoutMs { get; init; } = DefaultTrappedTimeoutMs;

    /// <summary>骑乘上马动画硬直时长（ms，对齐 CA.exe sub_460990 m_nShipRideCount=15 帧 × 30ms；期间禁止移动/放泡）。</summary>
    public long MountLockMs { get; init; } = DefaultMountLockMs;

    /// <summary>骑乘受击下马后的短暂无敌时长（ms，对齐 m_nShipRideCount=-50 帧 × 30ms）。</summary>
    public long DismountInvulnMs { get; init; } = 1_500;

    /// <summary>骑乘受击下马动画硬直时长（ms，对齐 sub_460A4A m_nShipRideCount=-50 帧 × 30ms）。</summary>
    public long DismountLockMs { get; init; } = DefaultDismountLockMs;

    /// <summary>同一槽位两次放泡的最小冷却间隔（ms）。</summary>
    public long MinBombCooldownMs { get; init; } = 350;

    /// <summary>同一槽位两次投掷飞镖的最小冷却间隔（ms，对齐 CA.exe sub_53961A 200ms 队列节流）。</summary>
    public long DartCooldownMs { get; init; } = DefaultDartCooldownMs;

    /// <summary>持续顶住可移动箱子触发推动的蓄力时长（ms，对齐 CA.exe sub_5393C2 6 帧 × 30ms = 180ms）。</summary>
    public long BoxPushHoldMs { get; init; } = DefaultBoxPushHoldMs;

    /// <summary>可移动箱子单格滑行动画时长（ms，对齐 CGOTileMovableBox::Update 4px/帧 × 10 帧 = 300ms）。</summary>
    public long BoxSlideMs { get; init; } = DefaultBoxSlideMs;

    /// <summary>飞/踢水泡落地后的续命引信（ms）。</summary>
    public long DefaultLandingFuseMs { get; init; } = 2_000;

    /// <summary>发射型水泡（坦克炮泡）的「落地激活」延时（ms）：飞行动画播完后切为已激活，并继续沿用总引信剩余时长。</summary>
    public long LaunchedBombActivationDelayMs { get; init; } = DefaultLaunchedBombActivationDelayMs;

    /// <summary>对局超时上限（ms，&lt;=0 表示不超时）。</summary>
    public long MatchTimeoutMs { get; init; } = DefaultMatchTimeoutMs;

    /// <summary>终局结算缓冲期（ms；0 表示命中终局条件当帧立即完成结算，无头推荐 0）。</summary>
    public long GameOverDelayMs { get; init; }

    /// <summary>是否启用服务端连锁引爆（在线与无头仿真均开启以匹配客户端真实水柱连锁行为）。</summary>
    public bool EnableChainDetonation { get; init; } = true;

    /// <summary>是否由仿真内核自动执行阵营胜负判定（怪物模式等由外层接管胜负时置 false）。</summary>
    public bool EnableAutoOutcome { get; init; } = true;

    /// <summary>是否启用「角色阵亡时将本局吃过的道具爆回棋盘」（对齐 CA.exe sub_65EBF1 + S2C op146 state=4）。</summary>
    public bool EnableDeathItemDrop { get; init; } = true;

    /// <summary>阵亡时每件已吃道具爆落的百分比概率（0..100；EN ItemAttr.bin 默认 60）。</summary>
    public int DeathDropPercent { get; init; } = DefaultDeathDropPercent;
}

/// <summary>
/// 单局战斗的可调参数与结算奖励配置（原 server/BattleConfig.kt）。
/// 战斗物理与规则参数统一组合在 <see cref="Sim"/>；本类自身仅持有在线协议去重窗口、延时、
/// 怪物换盘与结算奖励字段。由房间持有默认值，每次开局传入快照，避免对局中途参数被改导致行为不一致。
/// </summary>
public sealed record BattleConfig
{
    public const long DefaultOnlineGameOverDelayMs = 1_000;

    /// <summary>onTick 调度周期（ms），对齐客户端 CGameStage_Update（CA.exe 0x0055ADDD：0x1E=30ms，33.333... tick/s）。</summary>
    public const long TickIntervalMs = 30;

    /// <summary>组合的纯仿真规则配置（在线默认开启 1s 终局动画缓冲、全量水柱连锁引爆并关闭内核自动胜负判定）。</summary>
    public SimConfig Sim { get; init; } = DefaultOnlineSimConfig();

    /// <summary>结算包之后多久下发 S→C op155 BackToRoom；&lt;0 表示不自动排程回房。</summary>
    public long ResultReturnDelayMs { get; init; } = 7000;

    /// <summary>op155 之后是否补推整条房间链（重建房主位/座位/房间对象）。</summary>
    public bool ReenterRoomAfterBack { get; init; } = true;

    /// <summary>推箱子同动作去重窗口（ms）。</summary>
    public long MovableBoxDedupeWindowMs { get; init; } = 400;

    /// <summary>踢/推水泡同动作去重窗口（ms）。</summary>
    public long BombMoveDedupeWindowMs { get; init; } = 400;

    /// <summary>飞镖命中引爆的最大延时上限（ms）；超过它客户端动画早已播完，钳住避免迟到的引爆包。</summary>
    public long DartDetonationMaxDelayMs { get; init; } = 500;

    /// <summary>
    /// 怪物模式中间小关（1→2、2→3）通关结算后等待切图换盘（S169 mode=2）的延时覆写（ms）。
    /// &lt;0 表示使用关卡 XML gameEndWaitTime（默认 5000ms）；单元测试可设为 0 或极小值加速验证换盘流程。
    /// </summary>
    public long MonsterStageTransitionDelayOverrideMs { get; init; } = -1;

    // 结算奖励（op150 GameResult）：EXP 是「等级进度千分比」，1000 = 100.0%；
    // LUCCI 是本局获得金币（有符号）。输的一档按胜利的 1/3 给：输局也要有收益，但不能和赢一样多。
    public int WinExpAfter { get; init; } = 60;
    public int LoseExpAfter { get; init; } = 20;
    public int DrawExpAfter { get; init; } = 30;
    public int WinLucci { get; init; } = 120;
    public int LoseLucci { get; init; } = 40;
    public int DrawLucci { get; init; } = 60;

    /// <summary>在线对局默认的 <see cref="SimConfig"/> 预设。</summary>
    public static SimConfig DefaultOnlineSimConfig() => new()
    {
        GameOverDelayMs = DefaultOnlineGameOverDelayMs,
        EnableChainDetonation = true,
        EnableAutoOutcome = false,
    };
}
