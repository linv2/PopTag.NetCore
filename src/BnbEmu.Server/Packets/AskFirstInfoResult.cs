using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets;

// op 4 的 65B 版字段集（login.pcap sq=43 / enter-channel.pcap seq=85，63B 包体逐字节解出）。
// 客户端 CLoginStage::OnPacket(0x00625702) op 4 分支 sub_624728 → sub_6220A8(0x006220A8)：
// 先读结果码，成功后读 ShareContextWord 与本机玩家数（须与 GetLocalPlayerCount 相等），
// 循环读每个本机玩家字段，最后读 6 个全局字段。抓包客户端有 3 段条件读取在本版本未启用，
// 服务端不可补发那些字节，否则后续字段错位。
// 语义要点：UserId/UserId2 为账号数值（passport 0x2E 同值；登录版两处皆有值，频道版仅 UserId2 保留）；
// Session 为会话/账号标识串的令牌字节（注册表键 "%sDeny%dWhisperId%d" 前缀）；
// PermissionId/UserId 是 CPermissionMan 权限表键（表条目由 op 48 建立，op 48 空体时特性全关）；
// Level 为玩家等级；GidIndex 为 1-based GID 槽号；ConnectTimeoutMs 为「正在连接服务器」等待超时；
// ChannelTabCount 为频道页签数上限，为 0 会使客户端丢弃记住的页签退回 Beginner 页，两版统一为 3。
public sealed record UserInfo(
    int UserId = 0,
    int UserId2 = 0,
    byte[]? Session = null,
    int ShareContextWord = 0,
    int PermissionId = 0,
    int Level = 0,
    int GidIndex = 0,
    int ConnectTimeoutMs = 0,
    int ChannelTabCount = AskFirstInfoResultPacket.ChannelTabCount)
{
    // 会话令牌字节快照（构造时复制，之后改外部数组不影响实体）。
    public byte[] Session { get; init; } = Session?.ToArray() ?? Array.Empty<byte>();

    // 敏感字段脱敏：会话令牌只显示长度。
    public override string ToString() =>
        $"UserInfo {{ UserId = {UserId}, UserId2 = {UserId2}, Session = <{Session.Length}B>, " +
        $"ShareContextWord = {ShareContextWord}, PermissionId = {PermissionId}, Level = {Level}, " +
        $"GidIndex = {GidIndex}, ConnectTimeoutMs = {ConnectTimeoutMs}, ChannelTabCount = {ChannelTabCount} }}";

    internal void Write(ref PacketWriter writer)
    {
        writer.WriteByte(0); // 登录结果码（0=成功；5/9/10/11 走 ErrLogin* 错误框）
        writer.WriteUInt16(ShareContextWord); // CShareContext+0x100，只写不读的保留字段
        writer.WriteByte(1); // 服务器确认的本机玩家数
        writer.WriteInt32(PermissionId); // 权限项 id（CPermissionMan 表键）
        writer.WriteInt32(UserId); // 账号数值镜像（同为权限表 id）
        writer.WriteUInt16(0); // 权限到期时间分量 1（0=无期限）
        writer.WriteUInt16(0); // 权限到期时间分量 2
        writer.WriteInt32(0); // 特性 0 免检标志 bit0（仅对特性 0 生效）
        writer.WriteInt32(UserId2); // 账号数值
        writer.WriteUInt16(Session.Length);
        writer.WriteRawBytes(Session);
        writer.WriteByte(0); // 只写不读，填 0
        writer.WriteUInt16(0); // 空字符串（长度 0，非整数语义）
        writer.WriteInt32(0); // 复合槽位 id（24×大类+子槽）
        writer.WriteByte(0); // 仅登出/重置路径读
        writer.WriteUInt16(Level); // 玩家等级
        for (var i = 0; i < 5; i++)
        {
            writer.WriteByte(0); // 天梯段位/天梯数值/胜/负/平
        }

        writer.WriteInt32(0); // 玩家槽有效标志
        writer.WriteByte(0);
        writer.WriteByte(0);
        writer.WriteInt32(0); // AuthenCode 认证码
        writer.WriteByte(0);
        writer.WriteByte(GidIndex); // GID 槽号（1-based）
        for (var i = 0; i < 3; i++)
        {
            writer.WriteByte(0); // 本机设置来源开关/功能开关×2
        }

        writer.WriteUInt16(ConnectTimeoutMs); // 连接等待超时（ms）
        writer.WriteByte(ChannelTabCount); // 频道页签数上限
    }
}

// S→C op 4：AskFirstInfo（C→S op 2，登录连接首个业务包，带 40B 票据）的回应，65B 版。
// 由调用方显式传入玩家 UserId 与会话令牌（SsdCodec.EncodeName(charName)）。
public sealed record AskFirstInfoResultPacket(
    int UserId,
    byte[]? Session = null,
    int Level = 1) : OutboundPacket
{
    // 频道选择页页签数上限（op 4 末字节）：抓包登录版为 3，频道版原为 0 会覆写同一字段，
    // 模拟器两版统一为 3，避免进过普通频道后页签保存失效。
    public const int ChannelTabCount = 3;

    public byte[] Session { get; init; } = Session?.ToArray() ?? Array.Empty<byte>();

    public override string ToString() =>
        $"AskFirstInfoResultPacket {{ UserId = {UserId}, Session = <{Session.Length}B>, Level = {Level} }}";

    public override void Write(ref PacketWriter writer) =>
        new UserInfo(
            UserId: UserId, UserId2: UserId, Session: Session,
            ShareContextWord: 1, PermissionId: 1000, Level: Level,
            GidIndex: 1, ConnectTimeoutMs: 5000,
            ChannelTabCount: ChannelTabCount).Write(ref writer);
}
