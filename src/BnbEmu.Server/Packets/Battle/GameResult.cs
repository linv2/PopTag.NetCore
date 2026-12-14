using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Battle;

// 对局结算单槽位只读快照（让 GameResultPacket 脱离房间状态直接读取）。
public abstract record GameResultSlotSnapshot
{
    private GameResultSlotSnapshot()
    {
    }

    public sealed record EmptySlot : GameResultSlotSnapshot;

    // 真人槽：ExpBefore/ExpAfter 为战前/战后等级进度千分比（0..1000，EXP% 列数据源），
    // LucciGained 本局获得金币，Level 战后等级（须 >=1，否则回房触发 InvalidLevelPlayGame）。
    public sealed record Human(
        int Level = 5,
        int Win = 0,
        int Lose = 0,
        int Draw = 0,
        int TeamId = GameResultPacket.WinnerTeamHuman,
        int ExpBefore = 0,
        int ExpAfter = 50,
        int LucciGained = 100) : GameResultSlotSnapshot;

    public sealed record Ai(
        int AiLevel = 1,
        int TeamId = GameResultPacket.WinnerTeamAi) : GameResultSlotSnapshot;

    public static readonly GameResultSlotSnapshot Empty = new EmptySlot();
}

// S→C op 150：对局结算（处理 0x00559854，约 119B）。
// 头 11B：E1(GameType 0 普通/1 怪物通关印章) + E1(WinnerTeam 0 玩家胜/1 AI 胜/0xFF 平局)
// + E1×3 保留 + E4(DelayMs 结果窗弹出倒计时) + E1(0xFF)×2；
// 随后 8 槽（真人 63B/AI 5B/空 1B），尾部每真人槽 2B。
// 每槽结果标签是贴图帧索引（0 YOU WIN/2 YOU LOSE/3 DRAW）不是布尔，按槽位阵营独立计算。
public sealed record GameResultPacket(
    IReadOnlyList<GameResultSlotSnapshot> Slots,
    int WinnerTeam = 1,
    int DelayMs = 2500,
    bool MissionClear = false) : OutboundPacket
{
    public const int WinnerTeamHuman = 0;
    public const int WinnerTeamAi = 1;
    public const int WinnerTeamDraw = 0xFF;

    private const int ResultFrameWin = 0;
    private const int ResultFrameLose = 2;
    private const int ResultFrameDraw = 3;

    // AI 等级 → 结算页显示的玩家等级徽章值。
    public static readonly IReadOnlyDictionary<int, int> AiLevelToLevel = new Dictionary<int, int>
    {
        [0] = 3,
        [1] = 10,
        [2] = 52,
        [3] = 109,
        [4] = 163,
    };

    public IReadOnlyList<GameResultSlotSnapshot> Slots { get; init; } = Slots.ToArray();

    public override void Write(ref PacketWriter writer)
    {
        var isDraw = WinnerTeam < 0 || WinnerTeam == WinnerTeamDraw;
        var headerWinnerTeam = isDraw ? WinnerTeamDraw : WinnerTeam;

        writer.WriteByte(MissionClear ? 1 : 0);
        writer.WriteByte(headerWinnerTeam);
        writer.WriteByte(0); // 保留（TODO 语义未确认）
        writer.WriteByte(0); // 0=第 4 列显示 KILLS/SAVES，非 0 显示 EXP/LUCCI
        writer.WriteByte(0); // 保留（TODO）
        writer.WriteInt32(DelayMs);
        writer.WriteByte(0xFF); // 跳过子结构
        writer.WriteByte(0xFF);

        for (var slotIndex = 0; slotIndex < 8; slotIndex++)
        {
            var slot = slotIndex < Slots.Count ? Slots[slotIndex] : GameResultSlotSnapshot.Empty;
            var slotTeam = slot switch
            {
                GameResultSlotSnapshot.Human human => human.TeamId,
                GameResultSlotSnapshot.Ai ai => ai.TeamId,
                _ => -1,
            };
            var frame = isDraw ? ResultFrameDraw
                : slotTeam == WinnerTeam ? ResultFrameWin
                : ResultFrameLose;

            switch (slot)
            {
                case GameResultSlotSnapshot.Human human:
                {
                    var expFrom = Math.Clamp(human.ExpBefore, 0, 1000);
                    var expTo = Math.Clamp(human.ExpAfter, 0, 1000);
                    var playerLevel = Math.Max(human.Level, 1);
                    writer.WriteByte(1); // slotType=Human
                    writer.WriteInt32(0); // score/保留，客户端读完即丢
                    writer.WriteByte(frame);
                    writer.WriteByte(0); // KILLS
                    writer.WriteByte(0); // SAVES
                    writer.WriteByte(0);
                    writer.WriteInt32(expTo); // EXP 备用列
                    writer.WriteByte(0);
                    writer.WriteInt32(human.LucciGained); // LUCCI 备用列
                    writer.WriteByte(0);
                    writer.WriteInt32(0);
                    writer.WriteByte(0);
                    writer.WriteInt32(0);
                    writer.WriteByte(0);
                    writer.WriteByte(0);
                    writer.WriteByte(0);
                    writer.WriteUInt16(expFrom);
                    writer.WriteUInt16(expTo);
                    writer.WriteUInt16(playerLevel);
                    writer.WriteUInt16(playerLevel); // 战后等级 >=1 防回房门禁
                    writer.WriteByte(0);
                    writer.WriteByte(human.Win);
                    writer.WriteByte(human.Lose);
                    writer.WriteByte(human.Draw);
                    writer.WriteInt32(0);
                    writer.WriteUInt16(0); // 带符号 EXP 变体（feature 36 分支才读）
                    writer.WriteInt32(human.LucciGained); // LUCCI 列
                    writer.WriteUInt16(0);
                    writer.WriteInt32(0);
                    writer.WriteInt32(0);
                    writer.WriteByte(0);
                    break;
                }
                case GameResultSlotSnapshot.Ai ai:
                {
                    var aiPlayerLevel = AiLevelToLevel.TryGetValue(ai.AiLevel, out var level) ? level : 1;
                    writer.WriteByte(2); // slotType=AI
                    writer.WriteByte(frame);
                    writer.WriteByte(0); // KILLS
                    writer.WriteByte(0); // SAVES
                    writer.WriteUInt16(aiPlayerLevel);
                    break;
                }
                default:
                    writer.WriteByte(0); // slotType=Empty
                    break;
            }
        }

        for (var slotIndex = 0; slotIndex < 8; slotIndex++)
        {
            if (slotIndex < Slots.Count && Slots[slotIndex] is GameResultSlotSnapshot.Human)
            {
                writer.WriteByte(0);
                writer.WriteByte(0);
            }
        }
    }
}
