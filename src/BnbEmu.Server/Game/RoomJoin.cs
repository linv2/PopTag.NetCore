// 移植自 BnbEmu main/kotlin/bnbemu/server/RoomJoin.kt（基线 e5f5491），逐函数对照。
using BnbEmu.Server.Domain;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets;
using BnbEmu.Server.Packets.Room;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Game;

/// <summary>
/// 加入已有房间并同步：先给房内原有真人广播新成员槽位，再给加入者下发完整进房包链。
/// </summary>
public static class RoomJoin
{
    /// <summary>成功返回所占槽号列表；房间满/对局中/已在房内返回 null。</summary>
    public static IReadOnlyList<int>? JoinRoomAndSendEntryChain(
        ClientSession client,
        Room room,
        PlayerProfile player,
        int playerCount,
        IReadOnlyList<int> requestedBombers,
        OutboundPacket entryResult)
    {
        room.AssertInEventLoop();
        var existingClients = room.UniqueClients.ToArray();
        var joinedSlots = room.JoinHuman(player, client, playerCount, requestedBombers);
        if (joinedSlots is null)
        {
            return null;
        }

        var syncPackets = new List<OutboundPacket>();
        foreach (var idx in joinedSlots)
        {
            var slot = room.Slots[idx];
            syncPackets.Add(new PracticeSlotReadyPacket(idx, 2));
            if (room.Mode is RoomMode.Practice or RoomMode.AiBattle)
            {
                syncPackets.Add(new PracticeSetSlotAiPacket(idx, IsAi: false));
            }

            var profile = slot.ProtocolProfile(room.Game) ?? player;
            syncPackets.Add(SetPlayerPacket.FromDomain(idx, slot.ToSnapshot(), profile));
            syncPackets.Add(new SelectColorPacket(idx, slot.Color, Extended: room.IsNormalPvp));
            syncPackets.Add(new SlotBomberPacket(idx, slot.Bomber));
        }

        foreach (var existing in existingClients)
        {
            if (!ReferenceEquals(existing, client))
            {
                existing.Send(syncPackets.ToArray());
            }
        }

        RoomEntryChain.SendRoomEntryChain(client, room, selfSlots: joinedSlots, entryResult: entryResult);
        client.Stage = (int)ClientStage.Room;
        client.Room = room;
        return joinedSlots;
    }
}
