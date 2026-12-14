using BnbEmu.Server.Configuration;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Room;

// S→C op 113：房间名/会话名同步，包体仅 EncodeCipherStr(Name)。
// 服务端权威回显/覆盖当前房名：普通房必须发真实房名，空串会清掉客户端已拿到的房名；
// 练习房无房名发空串。客户端截到 21 字节，服务端先按字符边界截断保证下发即最终值。
public sealed record RoomNamePacket(string Name) : OutboundPacket
{
    public const int MaxBytes = 21;

    // 按字符边界截断到 MaxBytes 个 MS936 字节，不劈开双字节字符/代理对。
    internal static string FitToBytes(string value, int maxBytes)
    {
        if (ServerConstants.Acp.GetByteCount(value) <= maxBytes)
        {
            return value;
        }

        var used = 0;
        var length = 0;
        while (length < value.Length)
        {
            var chunkLength = char.IsHighSurrogate(value[length]) && length + 1 < value.Length ? 2 : 1;
            var chunkBytes = ServerConstants.Acp.GetByteCount(value.AsSpan(length, chunkLength));
            if (used + chunkBytes > maxBytes)
            {
                break;
            }

            used += chunkBytes;
            length += chunkLength;
        }

        return value[..length];
    }

    public override void Write(ref PacketWriter writer) =>
        writer.WriteCipherString(FitToBytes(Name, MaxBytes));
}
