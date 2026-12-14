using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BnbEmu.Server.Game;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets.Room;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Room;

// C→S op 85：选图请求，载荷 E2(themeId) + E4(mapId)（旧版 2B 仅 E2(mapId) 亦兼容）。
// 服务端应答 S→C op 108 SelectMap(result=0, themeId, mapId)，客户端收到后清除选图等待锁并刷新地图 UI；
// 先回 op 108 解锁，再做人数上限调整（4 人图容不下练习房默认人数时踢超额电脑，只踢不加）。
public sealed record SelectMapRequest(bool IsValid, int ThemeId, int MapId, bool IsLegacy)
    : IInboundPacket<SelectMapRequest>
{
    public static SelectMapRequest Parse(ref PacketReader reader)
    {
        if (reader.Remaining >= 6)
        {
            var themeId = reader.ReadUInt16();
            var mapId = reader.ReadInt32();
            return new SelectMapRequest(true, themeId, mapId, false);
        }

        if (reader.Remaining >= 2)
        {
            return new SelectMapRequest(true, 0, reader.ReadUInt16(), true);
        }

        return new SelectMapRequest(false, 0, 0, false);
    }
}

public sealed class SelectMapHandler(GameContext game, ILogger<SelectMapHandler>? logger = null)
    : IPacketHandler<SelectMapRequest>
{
    private readonly ILogger _logger = logger ?? NullLogger<SelectMapHandler>.Instance;

    public void Handle(ClientSession session, SelectMapRequest request)
    {
        _ = game;
        if (!request.IsValid)
        {
            _logger.LogWarning("SelectMapReq unknown data");
            return;
        }

        if (request.IsLegacy)
        {
            _logger.LogInformation("SelectMapReq (legacy 2B) -> mapId: {MapId}", request.MapId);
        }
        else
        {
            _logger.LogInformation(
                "SelectMapReq -> themeId: {ThemeId}, mapId: {MapId}", request.ThemeId, request.MapId);
        }

        var room = HandlerSupport.RoomOf(session);
        if (room is null)
        {
            return;
        }

        if (!request.IsLegacy)
        {
            room.ThemeId = request.ThemeId;
        }

        room.MapId = request.MapId;
        room.ActiveMapId = request.MapId;
        room.SyncLobby();
        room.BC(new SelectMapPacket(Result: 0, ThemeId: request.ThemeId, MapId: request.MapId));
        room.ApplyMapPlayerLimit(request.MapId);
    }
}
