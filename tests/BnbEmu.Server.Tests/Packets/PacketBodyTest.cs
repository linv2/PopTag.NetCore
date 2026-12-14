using System.Buffers;
using BnbEmu.Server.Data;
using BnbEmu.Server.Packets;
using BnbEmu.Server.Packets.Battle;
using BnbEmu.Server.Packets.Lobby;
using BnbEmu.Server.Packets.Room;
using BnbEmu.Server.Packets.User;
using BnbEmu.Server.Protocol;
using Xunit;

namespace BnbEmu.Server.Tests.Packets;

// 出站包体回归：移植原 GameStartTest/MultiServerInitTest/MyPageSlotsTest/
// EnterSessionResultTest/RoomListTest/SelfUserInfoTest/FxdynMapInfoPacketTest 的包体断言。
// cap 黄金文件不在仓库内（已知缺失），相关断言按原逻辑文件存在才跑。
public class PacketBodyTest
{
    private static byte[] Encode(OutboundPacket packet)
    {
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new PacketWriter(buffer);
        packet.Write(ref writer);
        return buffer.WrittenSpan.ToArray();
    }

    private static byte[] Hex(string hex) => Convert.FromHexString(hex.Replace(" ", ""));

    [Fact]
    public void RegistrationCovers122Of133()
    {
        var registry = new PacketRegistry(OpcodeTable.LoadFromDataDirectory());
        PacketRegistration.RegisterAll(registry);
        Assert.Equal(124, registry.SendPacketCount);
        Assert.Equal(
            new[]
            {
                "CartList", "DetonateBomb", "DoStartGame", "LoginResult", "NewUserResult",
                "PackageMapInit", "SetEffect", "StringTableInit", "SystemMsg",
                "UserSimpleInfo", "Whisper",
            },
            registry.UnregisteredSendNames().OrderBy(name => name).ToArray());
        // 变体实体与已有名字同 opcode
        Assert.True(registry.TryGetSendOpcode(typeof(BomberTrappedPacket), out var trapped));
        Assert.Equal(156, trapped);
        Assert.True(registry.TryGetSendOpcode(typeof(MapScriptBombPacket), out var scriptBomb));
        Assert.Equal(139, scriptBomb);
        Assert.True(registry.TryGetSendOpcode(typeof(PracticeSetSlotAiPacket), out _));
    }

    [Fact]
    public void EnterSessionResultMatchesCapture()
    {
        Assert.Equal(Hex("5A 5A A5 22 55 5A"), Encode(new EnterSessionResultPacket(SessionId: 75)));
        Assert.Equal(
            Hex("5A 5A A5 22 5A 5A"),
            Encode(new EnterSessionResultPacket(SessionId: 75, SessionType: SessionKind.Normal)));
        Assert.Equal(15, SessionKind.Practice);
        var cap = new FileInfo("cap/practice_s2c_op83_8B_0.bin");
        if (cap.Exists)
        {
            Assert.Equal(
                File.ReadAllBytes(cap.FullName)[2..],
                Encode(new EnterSessionResultPacket(SessionId: 75)));
        }
    }

    [Fact]
    public void MyPageSlotsDefaultAndCapture()
    {
        Assert.Equal(97, Encode(new MyPageSlotsPacket()).Length);
        var page = Enumerable.Range(0, MyPageSlotsPacket.SlotsPerPage)
            .Select(i => i == MyPageSlotsPacket.CoupleSlot ? new MyPageSlot(1, "Dao") : MyPageSlot.Empty)
            .ToArray();
        var actual = Encode(new MyPageSlotsPacket(new IReadOnlyList<MyPageSlot>[] { page, page }));
        Assert.Equal(103, actual.Length);
        Assert.Equal(
            Hex("58 96 CA 53 95 A5 69 96 CA 53 95 A5 69 96 CA 53 95 A5 69 " +
                "96 CA 53 95 A5 69 96 CA 53 95 A5 69 96 CA 53 95 A5 69 " +
                "96 CA 53 95 A5 69 96 CA 53 94 A5 6A C4 2D 35 " +
                "96 CA 53 95 A5 69 96 CA 53 95 A5 69 96 CA 53 95 A5 69 " +
                "96 CA 53 95 A5 69 96 CA 53 95 A5 69 96 CA 53 95 A5 69 " +
                "96 CA 53 95 A5 69 96 CA 53 94 A5 6A C4 2D 35"),
            actual);
        Assert.Equal(new byte[] { 0x5A }, Encode(new MyPageSlotsPacket(Array.Empty<IReadOnlyList<MyPageSlot>>())));
        var threePages = Encode(new MyPageSlotsPacket(
            new IReadOnlyList<MyPageSlot>[] { page, page, page }));
        Assert.Equal(2, threePages[0] ^ 0x5A);
        var cap = new FileInfo("cap/chan_s2c_op200_105B_0.bin");
        if (cap.Exists)
        {
            Assert.Equal(File.ReadAllBytes(cap.FullName)[2..], actual);
        }
    }

    [Fact]
    public void MultiServerInitCaptureIpRebuild()
    {
        var actual = Encode(new MultiServerInitPacket(
            MultiServers: new[] { new MultiServerEntry("PopTag", "Main Server") },
            LoginServers: new[] { new LoginServerEntry("66.135.19.7", 3838, 0) }));
        Assert.Equal(52, actual.Length);
        Assert.Equal(
            Hex("5B 96 CA 53 BB 96 CA 7A 8D 90 CB 53 95 C6 CA 53 " +
                "95 F7 9E 23 FA 96 CA 58 F2 FF AB 1E 95 F3 99 73 " +
                "FB E4 AF 25 E7 96 CA 53 95 11 88 53 94 98 34 54 " +
                "86 A5 69 5A"),
            actual);
        var cap = new FileInfo("cap/firstconn_s2c_op1.bin");
        if (cap.Exists)
        {
            Assert.Equal(File.ReadAllBytes(cap.FullName)[2..], actual);
        }

        var defaults = new MultiServerInitPacket();
        Assert.Equal(Enumerable.Range(0, 7), defaults.LoginServers.Select(s => s.Flag));
        Assert.All(defaults.LoginServers, s => Assert.Equal(3838, s.Port));
    }

    [Fact]
    public void RoomListEmptyAndSample()
    {
        Assert.Equal(Hex("A5 69"), Encode(new RoomListPacket(Array.Empty<RoomEntry>())));
        Assert.True(Encode(new RoomListPacket()).Length > 2);
    }

    [Fact]
    public void SelfUserInfoBodyLength()
    {
        Assert.Equal(new byte[] { 0x5A }, Encode(new SelfUserInfoPacket()));
        var entry = new SelfUserInfoEntry(
            Session: new byte[] { 0xF0, 0xAE, 0x35, 0xF3 }, Level: 1);
        Assert.Equal(
            Hex("5ba56df0ae35f35a5a96ca53955a96ca5395a56896ca53a7" +
                "96ca539596ca539596ca53955a96ca5395" +
                "a569a569a569a56996ca53955a"),
            Encode(new SelfUserInfoPacket(entry)));
    }

    [Fact]
    public void DynamicMapInfoAndFxConfig()
    {
        Assert.Equal(FxdynMapInfo.PacketBlob, Encode(new DynamicMapInfoPacket()));
        Assert.Equal(20, Encode(new FxConfigPacket()).Length);
    }

    [Fact]
    public void CoupleStateSyncDefaultAndLimit()
    {
        Assert.Equal(Hex("5B 5A A5 69"), Encode(new CoupleStateSyncPacket()));
        Assert.Throws<ArgumentException>(() => new CoupleStateSyncPacket(
            new[] { new CoupleSlot(), new CoupleSlot(), new CoupleSlot() }));
    }

    [Fact]
    public void GameStartPeerTableShape()
    {
        var packet = new GameStartPacket(
            Peers: new[] { new GameStartPeer(0) },
            ClockBaseMs: 0);
        var body = Encode(packet);
        Assert.True(body.Length > 0);
        Assert.Equal(body, Encode(packet));
    }
}
