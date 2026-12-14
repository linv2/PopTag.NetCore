using BnbEmu.Server.Codec;
using BnbEmu.Server.Configuration;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets;

// 服务器组条目（客户端 _MULTISERVER）：Name 登录界面下拉框文本；
// Label 原服务端放显示文案（抓包 "Main Server"）不是 IP，连接地址取 LoginServerEntry.Ip；
// Param 抓包 0、客户端未见使用，语义未钉死（TODO 待确认）。
public sealed record MultiServerEntry(string Name, string Label, int Param = 0);

// 登录服务器条目（客户端 _LOGINSERVER）：Ip 改动须与客户端 patch 同步；
// Flag 为服务器组序号，客户端按 nation 算序号后只挑 Flag 相等的条目连接
// （english 恒 0；china 为注册表 LastMultiServerSN+1，范围 1..6）。
public sealed record LoginServerEntry(string Ip = "127.0.0.1", int Port = 3838, int Flag = 0);

// S→C op 1：登录服务器地址表（首连推送 #4，start.pcap sq=52；客户端处理 sub_6CDA60）。
// 包体 = Encode1Bool(true) + Encode4(块长) + SSD 块 + Encode1(0)（不带 notice 块）；
// china 握手再多读一个 u8，China=true 时补 Encode1(0)（用途未钉死，TODO）。
// info 流 = u8 组数 + N×(串 Name + 串 Label + u32 Param) + u16 登录数
//           + N×(IPv4 + u16 Port + u8 Flag) + u8 CurrentServer（串长 u32 LE）。
public sealed record MultiServerInitPacket(
    IReadOnlyList<MultiServerEntry>? MultiServers = null,
    IReadOnlyList<LoginServerEntry>? LoginServers = null,
    int CurrentServer = 0,
    bool China = false) : OutboundPacket
{
    // 抓包服务器组表（仅一条）。
    public static readonly IReadOnlyList<MultiServerEntry> DefaultMultiServers = new[]
    {
        new MultiServerEntry("PopTag", "Main Server"),
    };

    // china 服务器组表（恒 6 组：区服选择窗硬编码读 6 条，少于 6 会越界崩溃）。
    public static IReadOnlyList<MultiServerEntry> ChinaMultiServers =>
        Enumerable.Range(1, 6).Select(i => new MultiServerEntry($"Server {i}", "Main Server")).ToArray();

    // 登录条目表：Flag 0..6 全覆盖（只发 0 时 china 客户端筛选为空报 ErrCannotLogin），
    // 端口按客户端类型（english 3838 / china 3848）。
    public static IReadOnlyList<LoginServerEntry> BuildLoginServers(string serverIp, int port = 3838) =>
        Enumerable.Range(0, 7).Select(flag => new LoginServerEntry(serverIp, port, flag)).ToArray();

    public IReadOnlyList<MultiServerEntry> MultiServers { get; init; } =
        MultiServers?.ToArray() ?? DefaultMultiServers.ToArray();

    public IReadOnlyList<LoginServerEntry> LoginServers { get; init; } =
        LoginServers?.ToArray() ?? BuildLoginServers("127.0.0.1");

    // 从配置快照（Ip 取 Network.ServerIp；china 时 6 组表 + 3848 端口）。
    public static MultiServerInitPacket FromDomain(AppConfig config, bool china = false) => new(
        MultiServers: china ? ChinaMultiServers : DefaultMultiServers,
        LoginServers: BuildLoginServers(
            config.Network.ServerIp, china ? ServerConstants.ChinaTcpPort : ServerConstants.EnglishTcpPort),
        China: china);

    // 组装 info 流明文（抓包 40B）。
    internal static byte[] BuildInfoStream(
        IReadOnlyList<MultiServerEntry> multiServers,
        IReadOnlyList<LoginServerEntry> loginServers,
        int currentServer) =>
        PacketEncoding.BuildPlain(w =>
        {
            w.WriteUInt8(multiServers.Count);
            foreach (var entry in multiServers)
            {
                w.WriteSmartString(entry.Name);
                w.WriteSmartString(entry.Label);
                w.WriteUInt32LittleEndian(entry.Param);
            }

            w.WriteUInt16LittleEndian(loginServers.Count);
            foreach (var entry in loginServers)
            {
                w.WriteIPv4(entry.Ip);
                w.WriteUInt16LittleEndian(entry.Port);
                w.WriteUInt8(entry.Flag);
            }

            w.WriteUInt8(currentServer);
        });

    public override void Write(ref PacketWriter writer)
    {
        var block = PacketEncoding.SsdBlob(BuildInfoStream(MultiServers, LoginServers, CurrentServer));
        writer.WriteBoolean(true);
        writer.WriteInt32(block.Length);
        writer.WriteRawBytes(block);
        writer.WriteByte(0); // 不带 notice 资料块
        if (China)
        {
            writer.WriteByte(0);
        }
    }
}
