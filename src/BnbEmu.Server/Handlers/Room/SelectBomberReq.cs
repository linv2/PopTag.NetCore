using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Game;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets.Room;
using BnbEmu.Server.Packets.User;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Room;

// C→S op 87：房间内切换角色，载荷 2B = E1(本地玩家序号 0/1) + E1(bomberIdx)。
// 第一字节不是房间槽号而是本地玩家序号：目标是 Bot/AI 槽时保留原值（房主给电脑换角走真实槽号），
// 其余情况映射到发送者自己的真人槽，绝不改其他真人。
// 服务端应答 S→C op 105 SlotBomber 清客户端槽位等待锁；选自己槽时先补 op 20 整包快照
// （本机 CUDI 当前角色与房间槽位头像是两份存储，只发 op 105 自己画面仍是旧角色）。
// 进阶卡：已装备进阶卡时基础角色须走进阶形态（ResolveEffectiveBomber）。
public sealed record SelectBomberRequest(int RawSlotIdx, int BomberIdx) : IInboundPacket<SelectBomberRequest>
{
    public static SelectBomberRequest Parse(ref PacketReader reader)
    {
        var rawSlotIdx = reader.ReadByte();
        var bomberIdx = reader.ReadByte();
        return new SelectBomberRequest(rawSlotIdx, bomberIdx);
    }
}

public sealed class SelectBomberHandler(GameContext game, ILogger<SelectBomberHandler>? logger = null)
    : IPacketHandler<SelectBomberRequest>
{
    private readonly ILogger _logger = logger ?? NullLogger<SelectBomberHandler>.Instance;

    public void Handle(ClientSession session, SelectBomberRequest request)
    {
        var player = HandlerSupport.Player(game, session);
        var effectiveBomber = CharacterRules.ResolveEffectiveBomber(request.BomberIdx, player);
        var room = HandlerSupport.RoomOf(session);

        var ownSlots = room is null
            ? []
            : Enumerable.Range(0, room.Slots.Length)
                .Where(i => ReferenceEquals(room.Slots[i].HumanClient, session))
                .ToArray();
        var rawTarget = room?.Slots.ElementAtOrDefault(request.RawSlotIdx);
        int slotIdx;
        if (room is null)
        {
            slotIdx = request.RawSlotIdx;
        }
        else if (rawTarget?.Occupant is SlotOccupant.ServerBot or SlotOccupant.ClientAi)
        {
            slotIdx = request.RawSlotIdx;
        }
        else if (ownSlots.Length > 0)
        {
            slotIdx = request.RawSlotIdx >= 0 && request.RawSlotIdx < ownSlots.Length
                ? ownSlots[request.RawSlotIdx]
                : ownSlots[0];
        }
        else
        {
            slotIdx = request.RawSlotIdx;
        }

        _logger.LogInformation(
            "[SelectBomberReq] user={CharName} rawSlot={RawSlot} -> slot={Slot} bomber={Bomber} ownSlots={OwnSlots}",
            player?.CharName, request.RawSlotIdx, slotIdx, request.BomberIdx, ownSlots);

        // 只保存「自己的真人槽」的选角；值没变不写档案（客户端刷新本机槽位时会自动重发，
        // 无条件写会把进阶卡设出来的角色洗回低位角色）。不在房间（大厅选角）照常保存。
        var targetSlot = room?.Slots.ElementAtOrDefault(slotIdx);
        var isOwnSlot = room is null ||
                        (targetSlot is not null &&
                         ReferenceEquals(targetSlot.HumanClient, session) &&
                         (player is null || targetSlot.HumanUserId == player.UserId));
        if (player is not null && isOwnSlot && effectiveBomber is >= 0 and <= 31 &&
            player.Bomber != effectiveBomber)
        {
            game.Players.SelectBomber(player.UserId, effectiveBomber);
        }

        if (targetSlot is not null)
        {
            targetSlot.Bomber = effectiveBomber;
        }

        if (player is not null && isOwnSlot && effectiveBomber is >= 0 and <= 31)
        {
            session.Send(new UserDynamicInfoPacket(
                Bomber: effectiveBomber,
                Level: player.Level,
                Lucci: game.Players.LucciOf(session),
                Win: player.Win,
                Lose: player.Lose,
                Draw: player.Draw));
        }

        var packet = new SlotBomberPacket(Slot: slotIdx, Bomber: effectiveBomber);
        if (room is not null && room.UniqueClients.Any())
        {
            room.BC(packet);
        }
        else
        {
            session.Send(packet);
        }
    }
}
