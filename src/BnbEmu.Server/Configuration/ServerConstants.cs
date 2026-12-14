using System.Text;

namespace BnbEmu.Server.Configuration;

/// <summary>端口、协议版本与字符串编码等全局常量（对照原 utils/ServerConfig.kt 顶部常量）。</summary>
public static class ServerConstants
{
    /// <summary>客户端地区（EN 美服）。</summary>
    public const string Locale = "EN";

    /// <summary>english 客户端 banner 版本。</summary>
    public const int Version = 18;

    /// <summary>
    /// nation=china 客户端（汉化包改地区标志后）期望的 banner 版本（0x68d021 按 nation 返回：
    /// english=18、china=63）。启动连接对 banner 第二 u16 做精确相等比较（0x68f94a），
    /// 不一致删 multisvr.ssd 并走 patcher 失败分支，单一 banner 值无法同时满足两者，
    /// 故 china 走独立 TCP 端口 <see cref="ChinaTcpPort"/>，banner 给本值。
    /// </summary>
    public const int ChinaVersion = 63;

    /// <summary>english 客户端 TCP 端口（banner Ver=18）：登录、频道、房间全部业务都在这一个端口。</summary>
    public const int EnglishTcpPort = 3838;

    /// <summary>nation=china 客户端 TCP 端口（banner Ver=63）；部署时云安全组须放行。</summary>
    public const int ChinaTcpPort = 3848;

    /// <summary>Nexon passport 登录 TCP 端口：客户端先在此验证账号密码换取票据再连 3838。</summary>
    public const int PassportTcpPort = 47611;

    /// <summary>UDP 握手/中继端口（登录握手探测 + 局内帧兜底入口）。</summary>
    public const int UdpHandshakePort = 3839;

    /// <summary>china 客户端 UDP 握手端口。</summary>
    public const int ChinaUdpHandshakePort = 4849;

    /// <summary>每局最大槽位数（局内 UDP 中继端口为 battleUdpBasePort + slot）。</summary>
    public const int MaxSessionSlots = 8;

    /// <summary>大厅舞台 id（CLobbyStage），会话 Stage/ShopReturnStage 默认值。</summary>
    public const int LobbyStageId = 11;

    private static readonly Encoding Ms936 = CreateMs936();

    /// <summary>
    /// 全部字符串编解码用的单字节码表（聊天、昵称、密码、物品名、系统字串等都走它）。
    /// EN 离线客户端用 Windows CP_ACP，中文 Windows 上是 936（GBK）；GBK 与 ASCII 兼容
    /// （0x00–0x7F 逐字节相同），现有英文流程不受影响。
    /// </summary>
    public static Encoding Acp => Ms936;

    private static Encoding CreateMs936()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(936);
    }

    /// <summary>进程启动时显式注册 MS936 编码提供者（幂等）。</summary>
    public static void EnsureEncodingProvider() => _ = Ms936;
}
