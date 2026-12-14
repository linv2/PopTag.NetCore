using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Battle;

// S→C op 170：启动对局舞台（CGameSession::LaunchGameStage，客户端 0x5588BA）。
// 包体 E4(TickCount 墙钟毫秒低 32 位) + E1(0) + Encode1Bool(true)；
// SpawnPositions 原版参数未被编码进包体，仅保留字段以对齐调用方快照语义。
public sealed record LaunchGameStagePacket(
    IReadOnlyList<int>? SpawnPositions = null,
    int? TickCount = null) : OutboundPacket
{
    public IReadOnlyList<int> SpawnPositions { get; init; } =
        SpawnPositions?.ToArray() ?? Array.Empty<int>();

    public int? TickCount { get; init; } =
        TickCount ?? (int)(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() & 0xFFFFFFFFL);

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteInt32(TickCount!.Value);
        writer.WriteByte(0);
        writer.WriteBoolean(true);
    }
}
