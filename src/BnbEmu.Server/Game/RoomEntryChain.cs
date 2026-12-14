// 移植自 BnbEmu main/kotlin/bnbemu/server/RoomEntryChain.kt（基线 e5f5491），逐函数对照。
using BnbEmu.Server.Codec;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets;
using BnbEmu.Server.Packets.Lobby;
using BnbEmu.Server.Packets.Room;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Game;

/// <summary>
/// 进房包链：大厅条目 → 进房结果 → 自身信息 → 房名 → 自身槽 SetPlayer →
/// 选图 → 8 槽开闭 → 按模式补齐槽位表现 → 欢迎语。顺序与原版逐包一致。
/// </summary>
public static class RoomEntryChain
{
    public static void SendRoomEntryChain(
        ClientSession client,
        Room room,
        bool init = true,
        IReadOnlyCollection<int>? selfSlots = null,
        OutboundPacket? entryResult = null)
    {
        var game = room.Game;
        var player = game.Players.CurrentPlayer(client) ?? game.Players.ActiveProfile;
        var roomEntry = room.ToRoomEntry(player?.UserId ?? 0);

        var selfSlotIds = (selfSlots ?? [0])
            .Where(i => i >= 0 && i < room.Slots.Length && room.Slots[i].IsProtocolHuman)
            .Distinct()
            .ToArray();
        if (selfSlotIds.Length == 0)
        {
            selfSlotIds = [0];
        }

        var initial = new List<OutboundPacket>
        {
            new RoomListPacket([roomEntry]),
            entryResult ?? new EnterSessionResultPacket(room.SessionId, room.SessionType),
            new UserSimpleInfoResultPacket(),
            new SessionInfoResultPacket(
                player?.UserId ?? 0,
                player is null ? null : SsdCodec.EncodeName(player.CharName)),
            new RoomNamePacket(room.Name),
        };
        foreach (var idx in selfSlotIds)
        {
            var profile = room.Slots[idx].ProtocolProfile(game) ?? player;
            initial.Add(SetPlayerPacket.FromDomain(idx, room.Slots[idx].ToSnapshot(), profile));
        }

        if (!(selfSlotIds.Length == 1 && selfSlotIds[0] == 0))
        {
            for (var i = 0; i < room.Slots.Length; i++)
            {
                if (selfSlotIds.Contains(i) || !room.Slots[i].IsProtocolHuman)
                {
                    continue;
                }

                var profile = room.Slots[i].ProtocolProfile(game);
                if (profile is not null)
                {
                    initial.Add(SetPlayerPacket.FromDomain(i, room.Slots[i].ToSnapshot(), profile));
                }
            }
        }

        client.Send(initial.ToArray());

        if (init)
        {
            client.Send(new SelectMapPacket(room.MapId, Result: 0, ThemeId: room.ThemeId));
        }

        var slotPackets = new List<OutboundPacket>();
        for (var i = 0; i < room.Slots.Length; i++)
        {
            slotPackets.Add(new PracticeSlotReadyPacket(
                i, (room.Slots[i].State & SlotFlag.Closed) != 0 ? 1 : 2));
        }

        switch (room.Mode)
        {
            case RoomMode.Monster:
                for (var i = 0; i <= 3 && i < room.Slots.Length; i++)
                {
                    if (room.Slots[i].Occupant is not SlotOccupant.Human)
                    {
                        continue;
                    }

                    slotPackets.Add(new SetSlotFanfarePacket(i, room.Slots[i].Bomber));
                    slotPackets.Add(new SetSlotColorPacket(i));
                    slotPackets.Add(new PracticeSetPlayerPacket(i, room.Slots[i].Bomber));
                }

                break;
            case RoomMode.AiBattle:
                var chief = room.ChiefSlotIndex();
                for (var i = 0; i < room.Slots.Length; i++)
                {
                    slotPackets.Add(new SetSlotFanfarePacket(i, room.Slots[i].Bomber));
                    slotPackets.Add(new SetSlotColorPacket(i));
                    slotPackets.Add(new PracticeSetPlayerPacket(i, room.Slots[i].Bomber));
                }

                for (var i = 4; i < room.Slots.Length; i++)
                {
                    var ai = room.Slots[i].ClientAiOccupant;
                    slotPackets.Add(new PracticeSetSlotAiPacket(
                        i, IsAi: ai is not null, RefSlot: chief, AiLevel: ai?.Level ?? 0));
                }

                slotPackets.Add(new NpcAvailabilityPacket());
                break;
            case RoomMode.NormalPvp:
                for (var i = 0; i < room.Slots.Length; i++)
                {
                    if (!room.Slots[i].IsProtocolHuman)
                    {
                        continue;
                    }

                    if (!selfSlotIds.Contains(i))
                    {
                        var profile = room.Slots[i].ProtocolProfile(game);
                        if (profile is not null)
                        {
                            slotPackets.Add(SetPlayerPacket.FromDomain(i, room.Slots[i].ToSnapshot(), profile));
                        }
                    }

                    slotPackets.Add(new SelectColorPacket(i, room.Slots[i].Color, Extended: true));
                    slotPackets.Add(new PracticeSetPlayerPacket(i, room.Slots[i].Bomber));
                    if ((room.Slots[i].State & SlotFlag.Ready) != 0)
                    {
                        slotPackets.Add(new SetPlayerReadyResultPacket(i, room.Slots[i].ToSnapshot()));
                    }
                }

                break;
            case RoomMode.Practice:
                for (var i = 0; i < room.Slots.Length; i++)
                {
                    slotPackets.Add(new SetSlotFanfarePacket(i));
                    slotPackets.Add(new SetSlotColorPacket(i));
                    slotPackets.Add(new PracticeSetPlayerPacket(i, room.Slots[i].Bomber));
                    if (i < room.Slots.Length - 1)
                    {
                        var next = i + 1;
                        var ai = room.Slots[next].ClientAiOccupant;
                        slotPackets.Add(new PracticeSetSlotAiPacket(
                            next, IsAi: ai is not null, RefSlot: next, AiLevel: ai?.Level ?? 1));
                    }
                }

                break;
        }

        slotPackets.Add(new WelcomeNoticePacket());
        client.Send(slotPackets.ToArray());
    }
}
