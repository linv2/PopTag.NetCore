using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Lobby;

// S→C op 82：创建广场会话回应。成功后跟会话字段切舞台 12；失败只读 1 字节弹框
// （1 SameRoomExist/2 NoEmptySlot/3 CantCreateRoom/4 NoAuthority/5 InvalidGradeCreate）。
// 本模拟器无广场会话系统，只发失败码 3 清等待锁；成功格式未实现（硬回成功会进不存在的进场链）。
public sealed record AutoJoinSessionResultPacket(int Result) : OutboundPacket
{
    public override void Write(ref PacketWriter writer) => writer.WriteByte(Result);
}
