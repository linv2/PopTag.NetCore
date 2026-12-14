using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Lobby;

// 进房结果码（0 成功唯一继续解析；1..12 失败只弹框不再读字段）。
public static class SessionEnterResult
{
    public const int Ok = 0;
    public const int WrongPassword = 1;
    public const int CantJoin = 2;
    public const int InvalidGrade = 3;
    public const int InvalidLucci = 4;
    public const int InvalidGachapon = 5;
    public const int NoTmItem = 6;
    public const int Rejected = 7;
    public const int InvalidLevel = 8;
    public const int DeferShutdown = 9;
    public const int InvalidWinRate = 10;
    public const int InvalidSeason = 11;
    public const int HordeTicket = 12;
}

// 房间类型（与 C→S op 75 同源原样回填；0 是合法普通房不是无类型）。
public static class SessionKind
{
    public const int Normal = 0;
    public const int Monster = 14;
    public const int Practice = 15;
    // 激战
    public const int Battle = 16;
}

// S→C op 83：进入/建立会话结果（CLobbyStage case 83 → 0x00507113），包体固定 6B：
// E1(Result) + E1(Flag) + E2(SessionId) + E1(SessionType) + E1(State)。
// SessionId 必须与 op 87 房间列表房号一致，找不到客户端整段跳过；
// Flag 由大厅策略读取（普通大厅存而不用、兑换大厅当 bool、阶梯大厅不读），必须保留占位。
public sealed record EnterSessionResultPacket(
    int SessionId,
    int SessionType = SessionKind.Practice,
    int Result = SessionEnterResult.Ok,
    int Flag = 0,
    int State = 0) : OutboundPacket
{
    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(Result);
        writer.WriteByte(Flag);
        writer.WriteUInt16(SessionId);
        writer.WriteByte(SessionType);
        writer.WriteByte(State);
    }
}
