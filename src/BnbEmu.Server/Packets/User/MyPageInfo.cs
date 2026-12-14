using BnbEmu.Server.Data;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.User;

// My Page 用户条目：槽序号 + 账号数值 + 会话令牌字节。
public sealed record MyPageUser(int UserId, int SlotIndex = 0, byte[]? Session = null)
{
    public byte[] Session { get; init; } = Session?.ToArray() ?? Array.Empty<byte>();

    public override string ToString() =>
        $"MyPageUser {{ SlotIndex = {SlotIndex}, UserId = {UserId}, Session = <{Session.Length}B> }}";
}

// S→C op 227：个人资料摘要/战绩与商城版本（CMyPageDialog）。
// E1(HasProfile) + 有资料时 E4(ShopVersion)+E4(PackageVersion)+E4(BannerVersion)
// + E2 会话长+会话字节 + E1(Feature0x1A) + E4(userCount) + 每用户 E1(SlotIndex)+E4(UserId)+会话。
public sealed record MyPageInfoPacket(
    bool HasProfile = true,
    int? ShopVersion = null,
    int PackageVersion = 0,
    int BannerVersion = 0,
    byte[]? Session = null,
    int Feature0x1A = 0,
    IReadOnlyList<MyPageUser>? Users = null) : OutboundPacket
{
    public int? ShopVersion { get; init; } = ShopVersion ?? ShopCatalogData.CatalogHash;
    public byte[] Session { get; init; } = Session?.ToArray() ?? Array.Empty<byte>();
    public IReadOnlyList<MyPageUser> Users { get; init; } = Users?.ToArray() ?? Array.Empty<MyPageUser>();

    public override string ToString() =>
        $"MyPageInfoPacket {{ HasProfile = {HasProfile}, ShopVersion = {ShopVersion}, " +
        $"Session = <{Session.Length}B>, Users = {Users.Count} }}";

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(HasProfile ? 1 : 0);
        if (!HasProfile)
        {
            return;
        }

        writer.WriteInt32(ShopVersion!.Value);
        writer.WriteInt32(PackageVersion);
        writer.WriteInt32(BannerVersion);
        writer.WriteUInt16(Session.Length);
        writer.WriteRawBytes(Session);
        writer.WriteByte(Feature0x1A);
        writer.WriteInt32(Users.Count);
        foreach (var user in Users)
        {
            writer.WriteByte(user.SlotIndex);
            writer.WriteInt32(user.UserId);
            writer.WriteUInt16(user.Session.Length);
            writer.WriteRawBytes(user.Session);
        }
    }
}
