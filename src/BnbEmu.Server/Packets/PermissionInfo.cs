using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets;

// S→C op 48：玩家权限/功能开关（CPermissionMan::OnPacket 0x004DA64B）。
// 空体直接返回（真服进频道握手即空包，特性全关）；非空无 count，循环读到尾：
// 每条 E4(id) + 16×E1(flag) 共 20B，查询按 (id, flagIndex) 精确匹配。
// 16 个特性位：0 入场券资格、1 名称/等级豁免、2 等级/段位豁免、3 聊天刷屏豁免、
// 4 特殊身份/观战标记、5 特殊商店栏/CharDeco、6 聊天特权、7 禁止账号 ID 交换（抑制）、
// 8 与 4 成对的观战提示、9 保留无读点、10 屏蔽聊天（抑制）、11 GM 限制/封禁权限、
// 12 保留无读点、13 禁言、14 禁止交易、15 禁止进房（13/14/15 为带期限的处罚位）。
// 全置 1 会把自己禁言/禁进房，故默认只开正向特性（抑制/处罚位保持 0）。
public sealed record PermissionInfoPacket(
    IReadOnlyList<int>? Ids = null,
    IReadOnlySet<int>? EnabledFlags = null) : OutboundPacket
{
    public const int FlagCount = 16;

    // 全部正向特性位（抑制 7/10 与处罚 13/14/15 保持 0，9/12 为无读点保留位）。
    public static readonly IReadOnlySet<int> AllPrivilegeFlags =
        new HashSet<int> { 0, 1, 2, 3, 4, 5, 6, 8, 9, 11, 12 };

    public IReadOnlyList<int> Ids { get; init; } = Ids?.ToArray() ?? Array.Empty<int>();

    public IReadOnlySet<int> EnabledFlags { get; init; } =
        EnabledFlags is null ? AllPrivilegeFlags : new HashSet<int>(EnabledFlags);

    // 三个查表键：0=频道版权限项 id、1000=登录版、userId=账号数值，三条一起下发覆盖全部查询路径。
    public static IReadOnlyList<int> DefaultPrivilegeIds(int userId) => new[] { 0, 1000, userId };

    public override void Write(ref PacketWriter writer)
    {
        foreach (var id in Ids)
        {
            writer.WriteInt32(id);
            for (var i = 0; i < FlagCount; i++)
            {
                writer.WriteByte(EnabledFlags.Contains(i) ? 1 : 0);
            }
        }
    }
}
