using BnbEmu.Server.Handlers.Room;
using BnbEmu.Server.Packets.Room;
using Xunit;

namespace BnbEmu.Server.Tests.Handlers;

// 对照原 SelectMapTest 中 handler 相关用例：请求解码、更新房间主题/地图并广播。
public sealed class SelectMapTest
{
    [Fact]
    public void DecodeCapturedRequest()
    {
        // 抓包请求 A5 75 96 CA 53 3A = themeId 28、mapId 175。
        var request = Payloads.Parse<SelectMapRequest>(
            Payloads.Hex("A5 75 96 CA 53 3A"));
        Assert.True(request.IsValid);
        Assert.Equal(28, request.ThemeId);
        Assert.Equal(175, request.MapId);
    }

    [Fact]
    public void HandlerUpdatesRoomThemeAndMap()
    {
        using var ctx = new HandlerTestContext();
        var host = ctx.NewSession(99701, "map_host");
        var room = RoomFlowTest.CreateRoom(ctx, host);
        host.ClearSent();

        ctx.Handle(new SelectMapHandler(ctx.Game),
            host, new SelectMapRequest(IsValid: true, ThemeId: 28, MapId: 175, IsLegacy: false));

        Assert.Equal(175, room.MapId);
        Assert.Contains(host.SentPackets, p => p is SelectMapPacket);
    }
}
