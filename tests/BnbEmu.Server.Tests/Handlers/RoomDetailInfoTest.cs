using BnbEmu.Server.Handlers.Lobby;
using BnbEmu.Server.Packets.Lobby;
using Xunit;

namespace BnbEmu.Server.Tests.Handlers;

// 对照原 RoomDetailInfoTest 中 handler 相关用例：请求解码、名单生成。
// （op85 黄金字节属 Packets 测试。）
public sealed class RoomDetailInfoTest
{
    [Fact]
    public void DecodeCapturedRequest()
    {
        // 抓包请求 A5 54 96 CA 53 E2 = roomId 61、serial 119。
        var request = Payloads.Parse<RoomDetailInfoRequest>(
            Payloads.Hex("A5 54 96 CA 53 E2"));
        Assert.Equal(61, request.SessionId);
        Assert.Equal(119, request.Serial);
    }

    [Fact]
    public void DetailListsRoomMembersWithChief()
    {
        using var ctx = new HandlerTestContext();
        var host = ctx.NewSession(99601, "detail_host");
        var room = RoomFlowTest.CreateRoom(ctx, host);
        host.ClearSent();

        // 原版名单以请求者所在房间（c.room）为准，房主查询应列出自己且带房主位。
        ctx.Handle(new RoomDetailInfoHandler(ctx.Game),
            host, new RoomDetailInfoRequest(room.SessionId, 119));

        var packet = Assert.IsType<RoomDetailInfoPacket>(
            host.SentPackets.Last(p => p is RoomDetailInfoPacket));
        Assert.Contains(packet.Slots, s => s is not null && s.Name == "detail_host" && s.Chief != 0);
    }
}
