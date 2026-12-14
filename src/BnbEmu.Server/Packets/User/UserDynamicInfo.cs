using BnbEmu.Server.Domain;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.User;

// S→C op 20：本机玩家动态档案快照（CUserDynamicInfo::OnPacket 整包刷新）。
// E1(PlayerCount 0..2) + 每人 43B 记录：等级/天梯/Lucci/权限项/角色/背包等级/情侣/胜负平。
// Lucci 是本包唯一金币写入点，发 0 会清零客户端金币，须带真实余额（按上限钳制）；
// Bomber 必须是当前角色（旧 blob 回放会把角色洗回皮蛋）；
// BagLevel 默认 50（写 0 背包容量变 0 商城恒弹满包，抓包回放需显式传 0）。
// 可选尾部（feature 11 等）本客户端不含，多发字节污染对齐。
public sealed record UserDynamicInfoPacket(
    int Bomber = 0,
    int Level = 1,
    int Lucci = 0,
    int PlayerCount = 1,
    int BagLevel = UserDynamicInfoPacket.DefaultBagLevel,
    int Win = 0,
    int Lose = 0,
    int Draw = 0) : OutboundPacket
{
    public const int DefaultBagLevel = 50;

    // 从玩家档案快照。
    public static UserDynamicInfoPacket FromDomain(PlayerProfile profile) => new(
        Bomber: profile.Bomber,
        Level: profile.Level,
        Lucci: profile.Lucci,
        Win: profile.Win,
        Lose: profile.Lose,
        Draw: profile.Draw);

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteByte(PlayerCount);
        for (var i = 0; i < PlayerCount; i++)
        {
            writer.WriteUInt16(Level);
            writer.WriteByte(0); // 天梯段位
            writer.WriteInt32(0); // 天梯数值 A
            writer.WriteByte(0); // 天梯数值 E
            writer.WriteInt32(0); // 天梯数值 D
            writer.WriteByte(0); // 天梯积分
            writer.WriteByte(0); // Lucci 上限倍率（0 按 1 倍）
            writer.WriteInt32(Math.Clamp(Lucci, 0, PlayerProfile.MaxLucci));
            writer.WriteInt32(0); // 复合槽位 id
            writer.WriteByte(0); // 特权/优惠类别
            writer.WriteInt32(0); // 权限项 id
            writer.WriteByte(Bomber);
            writer.WriteUInt16(BagLevel);
            writer.WriteByte(0); // 第二段道具槽容量计数
            writer.WriteByte(0); // QMark 待开启标志
            writer.WriteUInt16(0); // 情侣名空串
            writer.WriteByte(0); // 情侣心等级
            writer.WriteByte(0); // 情侣状态码
            writer.WriteInt32(0); // 未定（TODO 无读取点）
            writer.WriteByte(Math.Clamp(Win, 0, 255));
            writer.WriteByte(Math.Clamp(Lose, 0, 255));
            writer.WriteByte(Math.Clamp(Draw, 0, 255));
        }
    }
}
