using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets;

// S→C op 4 频道连接版 65B（enter-channel.pcap seq=85）：与登录版同字段集（见 UserInfo），
// 仅保留 UserId2 与会话串、其余数值全 0；ChannelTabCount 例外统一为 3，避免覆写页签上限。
public sealed record SessionInfoResultPacket(int UserId, byte[]? Session = null) : OutboundPacket
{
    public byte[] Session { get; init; } = Session?.ToArray() ?? Array.Empty<byte>();

    public override string ToString() =>
        $"SessionInfoResultPacket {{ UserId = {UserId}, Session = <{Session.Length}B> }}";

    public override void Write(ref PacketWriter writer) =>
        new UserInfo(UserId2: UserId, Session: Session).Write(ref writer);
}
