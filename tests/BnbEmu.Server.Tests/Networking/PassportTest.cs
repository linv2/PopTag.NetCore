using System.Buffers.Binary;
using System.Text;
using BnbEmu.Server.Codec;
using BnbEmu.Server.Networking;
using Xunit;

namespace BnbEmu.Server.Tests.Networking;

/// <summary>
/// 移植自原 netty/PassportTest.kt。原测试的 cap/*.bin 抓包基准不在仓库内，
/// 此处以生产构建器自洽断言 + PCBC 往返 + 历史尾块形状等价覆盖；
/// 抓包逐字节基准待 cap 资产补齐后恢复（见报告差异说明）。
/// </summary>
public class PassportTest
{
    /// <summary>
    /// 抓包里 0x002E 回包尾部的 65B 固定块（两个账号逐字节相同）。
    /// 客户端反序列化器只消费前部，生产端已不下发它；此常量保留为回归基准形状记录。
    /// </summary>
    private static readonly byte[] Historical2ETail = HexBytes.Parse(
        "000000000000000001000000000000000000000000000000000101000088130000" +
        "0000000000000000000000000000000000000000000000000000000000000000");

    private static int FrameCommand(byte[] frame) => (frame[2] << 8) | frame[3];

    /// <summary>取出明文容器 payload，并断言帧/容器自述长度、魔数、flags、key 与 Adler-32 全部自洽。</summary>
    private static byte[] ContainerPayload(byte[] frame)
    {
        var containerLength = (frame[0] << 8) | frame[1];
        Assert.Equal(frame.Length - 4, containerLength);

        var container = frame.AsSpan(4);
        Assert.Equal(0x18, container[0]);
        Assert.Equal(0, container[4]); // S→C 回应为明文容器 flags=0

        var bodyLength = (container[1] << 16) | (container[2] << 8) | container[3];
        Assert.Equal(container.Length - 4, bodyLength);

        var uncompressedLength = (container[5] << 16) | (container[6] << 8) | container[7];
        Assert.Equal(0, BinaryPrimitives.ReadInt32BigEndian(container[8..]));

        var payload = container[16..].ToArray();
        Assert.Equal(uncompressedLength, payload.Length);
        Assert.Equal(
            Adler32.ComputeStandard(payload),
            BinaryPrimitives.ReadInt32BigEndian(container[12..]));
        return payload;
    }

    [Fact]
    public void Reply0CShapeAndContent()
    {
        var frame = PassportServer.BuildReply0C(0, "nmco_session", "NGPkcworms1");
        Assert.Equal(0x000C, FrameCommand(frame));
        var payload = ContainerPayload(frame);
        Assert.Equal(0, BinaryPrimitives.ReadInt32LittleEndian(payload));
        var offset = 4;
        Assert.Equal("nmco_session", PassportServer.DecodeString(payload, ref offset));
        Assert.Equal("NGPkcworms1", PassportServer.DecodeString(payload, ref offset));
        Assert.Equal(12, payload.Length - offset); // f4/f5/f6 三个 u32 零

        var fail = PassportServer.BuildReply0C(20015, "", "");
        Assert.Equal(20015, BinaryPrimitives.ReadInt32LittleEndian(ContainerPayload(fail)));
    }

    [Fact]
    public void Reply2EShapeAndHistoricalTail()
    {
        Assert.Equal(65, Historical2ETail.Length);
        foreach (var (userId, charName) in new[] { (7215, "ffdf"), (7307, "kcworm1") })
        {
            var frame = PassportServer.BuildReply2E(0, userId, charName);
            Assert.Equal(0x002E, FrameCommand(frame));
            var payload = ContainerPayload(frame);
            Assert.Equal(0, BinaryPrimitives.ReadInt32LittleEndian(payload));
            Assert.Equal(1, payload[4 + 15]); // 32B 前缀 [15]=1
            Assert.Equal(userId, BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(4 + 32)));
            var offset = 4 + 32 + 4;
            Assert.Equal(charName, PassportServer.DecodeString(payload, ref offset));
            Assert.Equal(payload.Length, offset); // 不下发 65B 历史尾块
        }
    }

    [Fact]
    public void PcbcRoundTripAndLoginParse()
    {
        // 构造加密登录容器（合成账号，不使用抓包真实凭据）
        var plain = PassportServer.EncodeString("testuser")
            .Concat(PassportServer.EncodeString("testpass"))
            .Concat(PassportServer.EncodeString(""))
            .ToArray();
        const int key = 0x12345678;
        var cipher = PassportServer.EncryptPcbc(plain, key);
        Assert.Equal(plain, PassportServer.DecryptPcbc(cipher, key));

        var container = PassportServer.BuildContainer(cipher, flags: 0x02, key: key);
        var request = PassportServer.ParseLoginRequest(container);
        Assert.NotNull(request);
        Assert.Equal("testuser", request.Username);
        Assert.Equal("testpass", request.Password);
        Assert.DoesNotContain("testpass", request.ToString());
    }

    [Fact]
    public void ParseLogoutAndSessionQueryRequests()
    {
        const int key = unchecked((int)0xDEADBEEF);
        var cipher = PassportServer.EncryptPcbc(PassportServer.EncodeString("NGPdffdff"), key);
        var container = PassportServer.BuildContainer(cipher, flags: 0x02, key: key);
        Assert.Equal("NGPdffdff", PassportServer.ParseLogoutRequest(container));
        Assert.Equal("NGPdffdff", PassportServer.ParseSessionQueryRequest(container));

        // 明文容器同样可解析
        var plainContainer = PassportServer.BuildContainer(PassportServer.EncodeString("NGPkcworms1"));
        Assert.Equal("NGPkcworms1", PassportServer.ParseSessionQueryRequest(plainContainer));

        // 魔数错误/过短回 null
        Assert.Null(PassportServer.ParseLogoutRequest(new byte[20]));
        Assert.Null(PassportServer.ParseLogoutRequest(new byte[4]));
    }

    [Fact]
    public void Reply0EFrameShape()
    {
        var frame = PassportServer.BuildReply0E(0);
        Assert.Equal(0x000E, FrameCommand(frame));
        var payload = ContainerPayload(frame);
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, payload);

        var fail = PassportServer.BuildReply0E(20015);
        Assert.Equal(new byte[] { 0x2F, 0x4E, 0, 0 }, ContainerPayload(fail));
    }

    [Fact]
    public void LogoutSessionLifecycle()
    {
        var server = new PassportServer(new InMemoryPassportAccountProvider());
        var account = new PassportAccount("logouttest", "logouttest", 9999);
        var session = server.OpenSession(account);
        Assert.Equal("NGPlogouttest", session.PassportId);
        Assert.True(server.IsOnline("NGPlogouttest"));
        Assert.True(server.IsOnline("ngplogouttest")); // key 大小写不敏感

        var closed = server.CloseSession("NGPlogouttest");
        Assert.NotNull(closed);
        Assert.Equal(9999, closed.Account.UserId);
        Assert.False(server.IsOnline("NGPlogouttest"));
        Assert.Null(server.CloseSession("NGPlogouttest")); // 重复登出幂等
        Assert.Null(server.CloseSession("")); // 空目标不误删
    }

    [Fact]
    public void LogoutViaHandleFrameEndToEnd()
    {
        var server = new PassportServer(new InMemoryPassportAccountProvider());
        server.OpenSession(new PassportAccount("dffdff", "dffdff", 1234));
        var container = PassportServer.BuildContainer(
            PassportServer.EncryptPcbc(PassportServer.EncodeString("NGPdffdff"), 0x0BADF00D),
            flags: 0x02, key: 0x0BADF00D);

        var reply = server.HandleFrame(PassportServer.CommandLogout, container);
        Assert.NotNull(reply);
        Assert.Equal(0x000E, FrameCommand(reply));
        Assert.Equal(PassportServer.BuildReply0E(0), reply);
        Assert.False(server.IsOnline("NGPdffdff"));

        // 未知命令忽略
        Assert.Null(server.HandleFrame(0x9999, container));
    }

    [Fact]
    public void LoginThenQueryFlow()
    {
        var server = new PassportServer(new InMemoryPassportAccountProvider());
        var loginContainer = PassportServer.BuildContainer(
            PassportServer.EncodeString("alice")
                .Concat(PassportServer.EncodeString("pw"))
                .ToArray());
        var loginReply = server.HandleFrame(PassportServer.CommandLogin, loginContainer);
        Assert.NotNull(loginReply);
        Assert.Equal(0x000C, FrameCommand(loginReply));
        Assert.True(server.IsOnline("NGPalice"));

        var queryContainer = PassportServer.BuildContainer(PassportServer.EncodeString("NGPalice"));
        var queryReply = server.HandleFrame(PassportServer.CommandSessionQuery, queryContainer);
        Assert.NotNull(queryReply);
        Assert.Equal(0x002E, FrameCommand(queryReply));
        var payload = ContainerPayload(queryReply);
        var offset = 4 + 32 + 4;
        Assert.Equal("alice", PassportServer.DecodeString(payload, ref offset));
        _ = Encoding.Unicode; // UTF-16LE 编解码路径已由 Encode/DecodeString 覆盖
    }
}
