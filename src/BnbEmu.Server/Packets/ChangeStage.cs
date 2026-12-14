using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets;

// 舞台 id（CMainSystem::SetStage 的参数）。
public enum ClientStage
{
    // 大厅 CLobbyStage
    Lobby = 11,
    // 房间 CSlotStage / CPrepareStage（练习房、普通房）
    Room = 12,
    // 对局 CGameStage
    Game = 13,
    // 商城 CShopStageNew
    Shop = 14,
    // 广场
    Square = 20,
}

public static class ClientStageRules
{
    // 客户端 sub_4F748F(0x004F748F) 判定为「会话/房间舞台」的 id 集合。
    // 商城舞台 op 97 分支读 StageId 后：命中本集合先发 C→S op 80 再 SetStage 回房间；
    // 否则特殊模式去广场(20)、其余回大厅(11)。从房间进商城后返回唯一正确的是 ChangeStage(12)。
    public static readonly IReadOnlySet<int> RoomStageIds =
        new HashSet<int> { (int)ClientStage.Room, 16, 17, 18 };

    // StageId 是否会让客户端切回房间舞台。
    public static bool IsRoomStage(int stageId) => RoomStageIds.Contains(stageId);
}

// S→C op 97：切换游戏阶段/进入大厅（线序 seq=52，2B 包体）。
// 客户端 CStage::OnPacket(0x00502B4B) → 0x004F895D 读 Encode2(stageId)：
// 11 进大厅并自动发 C→S op 78；20 进广场发 op 366。商城舞台走另一处理器
// CShopStageNew::OnPacket(0x005D5CBA) case 97，分派更宽（见 ClientStageRules）。
public sealed record ChangeStagePacket(int StageId = (int)ClientStage.Lobby) : OutboundPacket
{
    public override void Write(ref PacketWriter writer) => writer.WriteUInt16(StageId);
}
