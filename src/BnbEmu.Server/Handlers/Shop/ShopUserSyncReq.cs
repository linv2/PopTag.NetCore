using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Shop;

// C→S op 37：进入商城前人物槽位与装备数据同步。
// payload = E1(action=2) + E1(count) + count×[EncodeStr(name) + E4(id)] + E1(param=0) + E4(extra)。
// 商城是独立连线，这里把商城连线的 PlayerId 会话引用绑定到统一档案，
// 即可与频道连线读写同一份档案（背包、装备、点券、金币）。
public sealed record ShopUserSyncEntry(string Name, int PlayerId);

public sealed record ShopUserSyncRequest(
    int Action,
    IReadOnlyList<ShopUserSyncEntry> Entries,
    int Param,
    int Extra) : IInboundPacket<ShopUserSyncRequest>
{
    public static ShopUserSyncRequest Parse(ref PacketReader reader)
    {
        var action = reader.ReadByte();
        var count = reader.ReadByte();
        var entries = new List<ShopUserSyncEntry>(count);
        for (var i = 0; i < count; i++)
        {
            var name = reader.ReadString();
            var playerId = reader.ReadInt32();
            entries.Add(new ShopUserSyncEntry(name, playerId));
        }

        var param = reader.ReadByte();
        var extra = reader.ReadInt32();
        return new ShopUserSyncRequest(action, entries, param, extra);
    }
}

public sealed class ShopUserSyncHandler(GameContext game, ILogger<ShopUserSyncHandler>? logger = null)
    : IPacketHandler<ShopUserSyncRequest>
{
    private readonly ILogger _logger = logger ?? NullLogger<ShopUserSyncHandler>.Instance;

    public void Handle(ClientSession session, ShopUserSyncRequest request)
    {
        foreach (var entry in request.Entries)
        {
            if (session.PlayerId is null && entry.PlayerId != 0)
            {
                var profile = game.Players.BindConnection(
                    entry.PlayerId,
                    string.IsNullOrWhiteSpace(entry.Name) ? "Player" : entry.Name);
                session.PlayerId = profile.UserId;
                _logger.LogInformation(
                    "[ShopUserSyncReq] 商城连线绑定玩家 id={UserId} name='{CharName}'",
                    profile.UserId, profile.CharName);
            }
        }
    }
}
