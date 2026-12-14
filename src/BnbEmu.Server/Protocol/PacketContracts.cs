using BnbEmu.Server.Networking;

namespace BnbEmu.Server.Protocol;

/// <summary>
/// 出站包实体基类：每个 S→C 包一个 sealed record，Write 只写包体字段（opcode 由帧层统一前置）。
/// 工厂方法 FromDomain(...) 快照领域状态；敏感字段须在 ToString 中脱敏（record 默认打印全部字段）。
/// </summary>
public abstract record OutboundPacket
{
    /// <summary>包名（注册表按名查 opcode_send.yaml；变体包在注册时显式给原名）。</summary>
    public virtual string PacketName => GetType().Name;

    /// <summary>把包体字段写入 writer（不含 opcode 前缀）。</summary>
    public abstract void Write(ref PacketWriter writer);
}

/// <summary>
/// 入站包实体：每个 C→S 包一个 sealed record，Parse 只做字段解码与原版宽容处理，不含业务逻辑。
/// </summary>
public interface IInboundPacket<TSelf> where TSelf : IInboundPacket<TSelf>
{
    static abstract TSelf Parse(ref PacketReader reader);
}

/// <summary>入站包 handler：只收已解析实体，业务逻辑在此；异常由分发器隔离（记 opcode/包名/长度后断开该连接）。</summary>
public interface IPacketHandler<TRequest> where TRequest : IInboundPacket<TRequest>
{
    void Handle(ClientSession session, TRequest request);
}

/// <summary>一次分发的上下文（opcode、注册名、包体长度），供日志与诊断；不含 payload。</summary>
public readonly record struct PacketContext(int Opcode, string? Name, int PayloadLength);
