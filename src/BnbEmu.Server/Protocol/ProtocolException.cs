namespace BnbEmu.Server.Protocol;

/// <summary>
/// 协议解析异常（越界、长度非法等），携带偏移与 opcode 供日志定位；
/// 消息中永不包含 payload 内容或敏感字段。
/// </summary>
public sealed class ProtocolException(string message, int offset = -1, int opcode = -1)
    : Exception(message)
{
    /// <summary>出错时读指针偏移（未知为 -1）。</summary>
    public int Offset { get; } = offset;

    /// <summary>所属包 opcode（未知为 -1）。</summary>
    public int Opcode { get; } = opcode;
}
