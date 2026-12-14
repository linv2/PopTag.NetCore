using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using BnbEmu.Server.Data;
using Xunit;

namespace BnbEmu.Server.Tests.Data;

// S→C op 2 FirstInfoInit（csysstr.ssd 缓存体）程序化生成的回归基准（数据部分）。
//
// 抓包基准 = cap/firstconn_s2c_op2.bin（1861 B，含 2 B opcode / 38 条）：
//   Encode1Bool(true) + Encode4(1854) + SsdEncode(块)，
//   块 1854 B = [0x18][u32 LE 1849][compress=0][plain 1848]，
//   plain = u16 LE 38 + 38 × [u32 LE keyLen | key | u32 LE valLen | value]。
// 明文末 2 字节走 SSD 变换的 0xA569 尾块分支（客户端 sub_75DA10 :709321），
// 不是“原样保留”——见 尾部两字节走0xA569而非原样保留。
//
// 线上实发的表在抓包 38 条之后追加了 44 条激战台词，所以“逐字节一致”
// 只对 CsysStr.CaptureEntries 这一子集成立。
// 原版经 FirstInfoInit 包体编码的一段属 Packets 层，不在此文件移植；
// 这里以 CsysStr.WireBlock 长度关系等价覆盖（包体 = 1 + 4 + 块长）。
public class CsysStrPacketTest
{
    private static readonly Encoding Acp = CreateAcp();

    private static Encoding CreateAcp()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(936);
    }

    private static int U16Le(byte[] bytes, int offset) =>
        bytes[offset] | (bytes[offset + 1] << 8);

    private static int U32Le(byte[] bytes, int offset) =>
        bytes[offset] | (bytes[offset + 1] << 8) |
        (bytes[offset + 2] << 16) | (bytes[offset + 3] << 24);

    // 按客户端 sub_6C3ED6 的读法把 plain 解回条目，验证序列化可逆。
    private static List<SysStrEntry> ParsePlain(byte[] plain)
    {
        var count = U16Le(plain, 0);
        var offset = 2;
        string ReadString()
        {
            var length = U32Le(plain, offset);
            // 客户端按 ACP 解串：ACP 已是 MS936（GBK），中文与 ASCII 都能无损还原；
            // 此前 windows-1252 时这里用 ISO_8859_1 逐字节比对，两者对 ASCII 等价。
            var value = Acp.GetString(plain, offset + 4, length);
            offset += 4 + length;
            return value;
        }

        var entries = new List<SysStrEntry>(count);
        for (var i = 0; i < count; i++)
        {
            entries.Add(new SysStrEntry(ReadString(), ReadString()));
        }

        return entries;
    }

    [Fact]
    public void 明文按客户端读法可无损往返()
    {
        var plain = CsysStr.Plain;
        Assert.True(CsysStr.CaptureEntries.Count == 38, "抓包原表 38 条");
        Assert.True(CsysStr.Entries.Count == U16Le(plain, 0), "明文开头 u16 count 必须等于条目数");
        Assert.True(CsysStr.Entries.SequenceEqual(ParsePlain(plain)),
            "key/value 顺序与内容必须原样还原");
    }

    [Fact]
    public void 块头是Csysstr的未压缩Ssd块()
    {
        var block = CsysStr.Block;
        Assert.True(block[0] == 0x18, "SSD 块魔数");
        Assert.True(block.Length - 5 == U32Le(block, 1), "块头 u32 长度 = 块长-5");
        Assert.True(block[5] == 0, "真服发 compress=0，客户端自己压成 compress=1 存盘");
        Assert.True(CsysStr.Plain.SequenceEqual(block[6..]), "compress=0 时负载就是明文");
    }

    [Fact]
    public void 尾部两字节走0xA569而非原样保留()
    {
        // 抓表明文末条 "…another channel. " 的最后两字节 2E 20 → 0x202E ^ 0xA569 = 0x8547 → BE 85 47
        var wire = WireOf(CsysStr.CaptureEntries);
        Assert.Equal(0x85, wire[^2]);
        Assert.Equal(0x47, wire[^1]);
        var be = (wire[^2] << 8) | wire[^1];
        var value = be ^ 0xA569;
        var decoded = new[] { (byte)value, (byte)(value >> 8) };
        Assert.True(Encoding.ASCII.GetBytes(". ").SequenceEqual(decoded),
            "末 2 B 应还原成明文 \". \"");
    }

    [Fact]
    public void 程序化重建与抓包逐字节一致()
    {
        var wire = WireOf(CsysStr.CaptureEntries);
        var body = new[] { (byte)(0x01 ^ 0x5A) }.Concat(Enc4(wire.Length)).Concat(wire).ToArray();
        Assert.True(body.Length == 1859, "1 + 4 + 1854 = 1859 B 包体（不含 2 B opcode）");
        Assert.True(U32BeXor(body, 1) == 1854, "Encode4 块长须为 1854");

        var capPath = Path.Combine("cap", "firstconn_s2c_op2.bin");
        if (File.Exists(capPath))
        {
            Assert.True(File.ReadAllBytes(capPath)[2..].SequenceEqual(body),
                "必须与 cap/firstconn_s2c_op2.bin 一致");
        }

        // 实际下发的包 = 抓包表 + 激战台词，必须比基准大（且仍是同一编码路径）；
        // 包体长度关系 1 + 4 + 块长由 Packets 层的 FirstInfoInit 保证，此处核块长本身。
        Assert.True(CsysStr.WireBlock.Length + 5 > body.Length,
            "追加 44 条台词后包体应大于抓包基准");
    }

    [Fact]
    public void 激战台词44条齐全且Key可被客户端解析()
    {
        var keys = CsysStr.Entries.Select(entry => entry.Key.ToLowerInvariant()).ToList();
        Assert.True(keys.Count == keys.ToHashSet().Count, "key 不得重复（小写后比较）");

        var events = new[]
        {
            "AIDie", "UserDie", "AIUseItemNeedle", "AIUseItemShield",
            "AIUseItemSpring", "AIWin", "AILose",
        };
        var expected = new List<string>();
        foreach (var eventName in events)
        {
            for (var n = 0; n <= 3; n++)
            {
                expected.Add($"aibattlesay_{eventName}_{n}_0".ToLowerInvariant());
            }
        }

        for (var n = 0; n <= 3; n++)
        {
            for (var p = 0; p <= 3; p++)
            {
                expected.Add($"aibattlesay_prepare_{n}_{p}");
            }
        }

        Assert.Equal(44, expected.Count);
        foreach (var key in expected)
        {
            Assert.True(keys.Contains(key), $"缺少客户端会拼的 key: {key}");
        }

        Assert.True(CsysStr.Entries.Count == 82, "38 条抓包 + 44 条台词");
        foreach (var entry in CsysStr.Entries)
        {
            Assert.False(string.IsNullOrWhiteSpace(entry.Value), $"{entry.Key} 的文案为空，客户端会显示成空行");
            // key 必须保持 ASCII（客户端按 key 小写建索引）；value 可以是中文，
            // 但必须能经 ACP（MS936/GBK）编解码无损往返，否则写盘会串味。
            Assert.True(entry.Key.All(c => c < 0x80), $"{entry.Key} 的 key 含非 ASCII 字符");
            Assert.True(entry.Value == Acp.GetString(Acp.GetBytes(entry.Value)),
                $"{entry.Key} 的文案经 ACP 编解码必须无损");
        }
    }

    private static byte[] Enc4(int value)
    {
        var x = value ^ unchecked((int)0x96CA5395);
        return new[] { (byte)(x >> 24), (byte)(x >> 16), (byte)(x >> 8), (byte)x };
    }

    private static int U32BeXor(byte[] bytes, int offset)
    {
        var be = (bytes[offset] << 24) | (bytes[offset + 1] << 16) |
                 (bytes[offset + 2] << 8) | bytes[offset + 3];
        return be ^ unchecked((int)0x96CA5395);
    }

    [Fact]
    public void 改一条条目包长随之变化()
    {
        var oneMore = CsysStr.Entries
            .Concat(new[] { new SysStrEntry("ProbeKey", "Probe Value") })
            .ToList();
        var plain = CsysStr.SerializePlain(oneMore);
        Assert.True(
            CsysStr.Plain.Length + 4 + "ProbeKey".Length + 4 + "Probe Value".Length == plain.Length,
            "多一条就多一条的长度前缀与内容，说明包体不是硬编码常量");
        Assert.NotEqual(CsysStr.Plain.Length, plain.Length);
    }

    // 任意条目集 → 线上块字节。
    private static byte[] WireOf(IReadOnlyList<SysStrEntry> entries) =>
        CsysStr.BuildWireBlock(entries);
}
