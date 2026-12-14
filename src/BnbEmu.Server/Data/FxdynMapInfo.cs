using System;
using BnbEmu.Server.Codec;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace BnbEmu.Server.Data;

// ============================================================================
// fxdynmapinfo 单一事实源：data/data/fxdynmapinfo.json
// （原 src/main/resources/data/fxdynmapinfo.json，目标布局下位于 data/ 之下）
// ============================================================================
// 这份 JSON 的 records 数组同时驱动三处，共用同一份内存对象，禁止再生成第二张表：
//   1. S→C op 210 (DynamicMapInfo)：本模块实时序列化成明文 → SSD 块 → 完整包；
//   2. S→C op 212 (FxConfig) 首字段：同一份明文的 SSD 流校验戳（见 Checksum），
//      客户端拿它判断 fxdynmapinfo 快取/下发数据是否为当前版本；op210 内容一变此处必须同步；
//   3. C→S op 85/92 的 mapId：客户端把 flag==0 的记录按数组顺序装进 CDynamicMapMan，
//      0-based 下标即 mapId，themeId 等于 sort_order（详见 StartGameReq）。
//
// 记录顺序具有协议含义，禁止排序、去重、按 name/id 作 key。
// 原版用 kaml 解析（JSON 是 YAML 1.2 子集）；.NET 版用 System.Text.Json，只接受 JSON 文本，
// 数据文件本身即 JSON，行为等价。
// Python 侧等价实现与字节验证：tools/fxdynmapinfo_codec.py、tools/build_fxdynmapinfo.py。
//
// 包体编码（与协议 Encode2/Encode4 一致, SSD 块统一走 SsdCodec.Encode）：
//   Encode2(210)   BE16 写入 210 xor 0xA569
//   Encode4(len)   BE32 写入 len xor 0x96CA5395
//   SSD 块         4B 分组 LE 读 → XOR 0x96CA5395 → BE 写；余 2B XOR 0xA569；余 1B XOR 0x5A
// SSD 块长 24117 B (4×6029+1)，最后一字节正是 1B 余数分支：明文末字节 0x00 编码成 0x5A。
// 网络块 compress=0（无 zlib、无 ssi1 头、无 Adler 校验和）；客户端收包后自行压缩写盘成 .ssd。
// （注：现行 BuildBlock 默认启用 zlib 压缩，见其注释；上行是抓包基准形态。）
// ============================================================================

// 与 JSON 中每条记录的 15 个字段一一对应；hex 字段保留字符串形态，序列化时再解码。
// SortOrder 为 u16 LE；同时是 themeId 与显示顺序。
public sealed record FxdynRecord(
    int Id,
    int Flag,
    string Name,
    string Display,
    int Subtype,
    int ThemeId,
    string Group,
    string Stage,
    int Tail0,
    int Tail1,
    string TailRgb,       // 3 B hex
    string TailFlags,     // 4 B hex
    int SortOrder,
    int TailType,
    string TailReserved); // 4 B hex

// 惰性加载的静态只读目录：Lazy<T> 线程安全、只解析一次；加载失败异常被缓存重复抛出。
// 返回的 byte[] 均为缓存的同一数组，调用方不得修改。
public static class FxdynMapInfo
{
    // 原 src/main/resources/data/* → 目标 data/data/*。
    private const string SourcePath = "data/data/fxdynmapinfo.json";
    private const string ClientFxMapOrderPath = "data/data/client_fx_map_order.txt";
    private const string Schema = "bnbemu/fxdynmapinfo@1";
    private const int Opcode = 210;
    private const int Key32 = unchecked((int)0x96CA5395);
    private const int Key16 = 0xA569;
    private const int RecordFieldCount = 15;
    private const int MaxRecordCount = 0xFFFF;
    private const int TailBlockBytes = 16;

    private static readonly Lazy<IReadOnlyList<string>> ClientFxMapOrderLazy = new(() =>
        DataResource.Text(ClientFxMapOrderPath)
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0)
            .ToList()
            .AsReadOnly());

    private static readonly Lazy<IReadOnlyDictionary<string, int>> ClientFxIndexLazy = new(() =>
    {
        var map = new Dictionary<string, int>();
        var order = ClientFxMapOrder;
        for (var i = 0; i < order.Count; i++)
        {
            map[order[i]] = i;
        }

        return map;
    });

    private static readonly Lazy<IReadOnlyList<FxdynRecord>> RecordsLazy = new(LoadRecords);
    private static readonly Lazy<byte[]> PlainLazy = new(() => SerializePlain(Records));

    private static readonly Lazy<IReadOnlyList<FxdynRecord>> LocalizedRecordsLazy = new(() =>
        Records.Select(record => record with { Display = LocalChineseNames.Map(record) })
            .ToList()
            .AsReadOnly());

    private static readonly Lazy<byte[]> LocalizedPlainLazy =
        new(() => SerializePlain(LocalizedRecords));

    private static readonly Lazy<byte[]> DefaultBlockLazy = new(() => BuildBlock(LocalizedPlain));
    private static readonly Lazy<int> ChecksumLazy = new(() => SsdStreamChecksum(DefaultBlockLazy.Value));

    private static readonly Lazy<byte[]> PacketBlobLazy = new(() =>
    {
        var packet = EncodePacket(DefaultBlockLazy.Value);
        return packet[2..];
    });

    // 客户端 fx.idd 内 Map 条目顺序（298 条，Fish 对齐版）：记录的 sort_order
    // 实际是这张本地表的下标（fx_map_index），客户端选图界面按它取本地地图
    // 模板显示人数/等级，op112 也按它比对图名。
    public static IReadOnlyList<string> ClientFxMapOrder => ClientFxMapOrderLazy.Value;

    // 实际下发的记录（JSON 原表 924 条过滤后 466 条，flag==0 共 317 条），
    // 顺序即协议。进程内只解析一次，改 JSON 后重启生效。
    //
    // 两道修正都在此收口，MapCatalog 的 mapId 与 op210 下发共用同一份结果：
    //
    // 1. sort_order 修正为客户端 fx 下标：扩充表 JSON 里写的是扩充集
    //    （746 张）下标，与客户端本地表（298 条）对不上，选图界面按它查
    //    模板导致人数全错（2026-12-13 真机反馈）。
    // 2. 过滤客户端本地没有的真实地图：扩充表 flag==0 里有 445 张
    //    subtype==0 的真实地图不在客户端 fx（298 条）内。它们留在选图
    //    列表里只能显示错人数/错缩略图（sort_order 指向别的图，其中
    //    242 条 sort_order>=298，客户端 FUN_00566b93 查人数时无上界
    //    检查、直接越界读 CPlayMapInfoList，进大厅/选图可崩），选中
    //    开局还会被 StartGameReq 拒绝。原版官方表 342 条里这类记录
    //    为 0（本地无图的只有 subtype!=0 的随机/主题/Bonus 虚拟条目），
    //    故规则是：真实地图（subtype==0）必须在客户端 fx 内，虚拟
    //    条目（subtype!=0）保留。另外 13 条 subtype==1 主题随机条目
    //    （Clover/Island/Mine/Xmas/Extra 等）的分组在客户端一张真实
    //    图都没有，随机池为空，一并去掉；HotRandom 是官方条目、池子
    //    走全表，保留。
    public static IReadOnlyList<FxdynRecord> Records => RecordsLazy.Value;

    // u16 count + 逐条记录；长度随 Records 变化（抓包基准 24111 B）。
    public static byte[] Plain => PlainLazy.Value;

    // 中文本地化后的记录表：display 按 PopTag 中文名换算（见 LocalChineseNames.Map）；
    // name/顺序/其余字段不变。实际下发的就是这份，不是上面的英文原表。
    public static IReadOnlyList<FxdynRecord> LocalizedRecords => LocalizedRecordsLazy.Value;

    // 本地化后的明文（实际下发内容）。
    public static byte[] LocalizedPlain => LocalizedPlainLazy.Value;

    // S→C op 212 首字段：客户端 COSmartStream +0x14 的 fxdynmapinfo 校验戳（版本戳）。
    //
    // 反编译链：sub_532337 (CA.exe.c:258183) 写入 CEffectMan+0x24 → sub_531F79 (:258038)
    // 以 sub_78BB50(stream) == this+9 决定是否解析记录表；sub_78BB50 = 流 +0x14，
    // 由 sub_78BB60 (:747998) 对 SSD 块 (a2+5, u32 len) 算 sub_74EE50(0, ...)。
    // 抓包基准 0x36CEE587 已用 cap/fxdynmapinfo_plain.bin (24111 B) 复算一致。
    // 这里从同一份 plain 实时派生，保证 op210 与 op212 永不脱节。
    //
    // 注意：默认块是本地化后的块（display 已换中文），校验戳随之下发内容走；
    // 英文原表的校验值只留作历史基准，不再下发。
    public static int Checksum => ChecksumLazy.Value;

    // op 210 的 payload（不含框架写入的 2 B opcode），默认启用 zlib 压缩，长度随 Records 变化。
    public static byte[] PacketBlob => PacketBlobLazy.Value;

    // 完整 S→C 包；仅用于回归验证，实际发送由框架补 opcode。
    public static byte[] BuildFullPacket() => EncodePacket(DefaultBlockLazy.Value);

    // 读取同一份源 JSON 文本，供回归测试做「解析 → 序列化」往返验证。
    public static string ReadSourceText() => DataResource.Text(SourcePath);

    private static IReadOnlyList<FxdynRecord> LoadRecords()
    {
        var raw = ParseRecords(ReadSourceText());
        var clientFxIndex = ClientFxIndexLazy.Value;
        var kept = raw.Where(record => record.Subtype != 0 || clientFxIndex.ContainsKey(record.Name))
            .ToList();
        var realGroups = kept
            .Where(record => record.Flag == 0 && record.Subtype == 0)
            .Select(record => record.Group)
            .ToHashSet();
        return kept
            .Where(record => !(record.Flag == 0 && record.Subtype == 1 &&
                               record.Name != "HotRandom" && !realGroups.Contains(record.Group)))
            .Select(record => clientFxIndex.TryGetValue(record.Name, out var index)
                ? record with { SortOrder = index }
                : record)
            .ToList()
            .AsReadOnly();
    }

    // ------------------------------------------------------------------
    // 读取与解析（fail-fast：数据文件是唯一事实源，缺失/损坏必须立刻失败）
    // ------------------------------------------------------------------

    public static IReadOnlyList<FxdynRecord> ParseRecords(string text)
    {
        using var document = JsonDocument.Parse(text);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException("fxdynmapinfo.json 根节点必须是 JSON 对象");
        }

        var schema = Field(root, "schema");
        if (schema != Schema)
        {
            throw new InvalidOperationException(
                $"fxdynmapinfo.json schema 不符: 期望 {Schema}, 实得 {schema}");
        }

        if (!root.TryGetProperty("records", out var list) || list.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("fxdynmapinfo.json 缺少 records 数组");
        }

        if (list.GetArrayLength() == 0)
        {
            throw new InvalidOperationException("fxdynmapinfo.json 的 records 为空");
        }

        if (list.GetArrayLength() > MaxRecordCount)
        {
            throw new InvalidOperationException(
                $"记录数 {list.GetArrayLength()} 超过 u16 count 上限");
        }

        var records = new List<FxdynRecord>(list.GetArrayLength());
        var index = 0;
        foreach (var node in list.EnumerateArray())
        {
            if (node.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidOperationException($"fxdynmapinfo.json records[{index}] 必须是 JSON 对象");
            }

            var record = new FxdynRecord(
                Id: U32(node, "id"),
                Flag: U8(node, "flag"),
                Name: Latin1(node, "name"),
                Display: Latin1(node, "display"),
                Subtype: U8(node, "subtype"),
                ThemeId: U8(node, "theme_id"),
                Group: Latin1(node, "group"),
                Stage: Latin1(node, "stage"),
                Tail0: U8(node, "tail0"),
                Tail1: U8(node, "tail1"),
                TailRgb: Hex(node, "tail_rgb", 3),
                TailFlags: Hex(node, "tail_flags", 4),
                SortOrder: U16(node, "sort_order"),
                TailType: U8(node, "tail_type"),
                TailReserved: Hex(node, "tail_reserved", 4));
            var fieldCount = node.EnumerateObject().Select(property => property.Name)
                .Distinct(StringComparer.Ordinal).Count();
            if (fieldCount != RecordFieldCount)
            {
                throw new InvalidOperationException(
                    $"records[{index}] 字段数 {fieldCount} != {RecordFieldCount}");
            }

            records.Add(record);
            index++;
        }

        return records.AsReadOnly();
    }

    private static string Field(JsonElement map, string key)
    {
        if (!map.TryGetProperty(key, out var node))
        {
            throw new InvalidOperationException($"fxdynmapinfo.json 记录缺少字段 {key}");
        }

        return JsonData.ScalarContent(node)
               ?? throw new InvalidOperationException($"fxdynmapinfo.json 字段 {key} 不是标量");
    }

    private static int U8(JsonElement map, string key) => Int(map, key, 0xFF);
    private static int U16(JsonElement map, string key) => Int(map, key, 0xFFFF);
    private static int U32(JsonElement map, string key) => Int(map, key, -1);

    private static int Int(JsonElement map, string key, int max)
    {
        var raw = Field(map, key);
        if (!int.TryParse(raw, out var value))
        {
            throw new InvalidOperationException($"fxdynmapinfo.json 字段 {key} 不是整数: {raw}");
        }

        if (value < 0 || (max != -1 && value > max))
        {
            throw new InvalidOperationException($"fxdynmapinfo.json 字段 {key} 越界: {value}");
        }

        return value;
    }

    private static string Latin1(JsonElement map, string key)
    {
        var value = Field(map, key);
        if (value.Any(c => c > 0xFF))
        {
            throw new InvalidOperationException($"fxdynmapinfo.json 字段 {key} 含非 latin1 字符: {value}");
        }

        return value;
    }

    private static string Hex(JsonElement map, string key, int size)
    {
        var value = Field(map, key);
        if (value.Length != size * 2 || value.Any(c => !Uri.IsHexDigit(c)))
        {
            throw new InvalidOperationException(
                $"fxdynmapinfo.json 字段 {key} 应为 {size} 字节 hex: {value}");
        }

        return value;
    }

    // ------------------------------------------------------------------
    // 序列化：records → 记录表明文
    // ------------------------------------------------------------------

    public static byte[] SerializePlain(IReadOnlyList<FxdynRecord> records)
    {
        if (records.Count == 0 || records.Count > MaxRecordCount)
        {
            throw new InvalidOperationException($"记录数非法: {records.Count}");
        }

        using var output = new MemoryStream();
        var writer = new BinWriter(output);
        writer.U16Le(records.Count);
        foreach (var record in records)
        {
            writer.U32Le(record.Id);
            writer.U8(record.Flag);
            writer.Str(record.Name);
            writer.Str(record.Display);
            writer.U8(record.Subtype);
            writer.U8(record.ThemeId);
            writer.Str(record.Group);
            writer.Str(record.Stage);
            // 16 B 尾块
            var start = writer.Size;
            writer.U8(record.Tail0);
            writer.U8(record.Tail1);
            writer.Raw(DecodeHex(record.TailRgb, 3));
            writer.Raw(DecodeHex(record.TailFlags, 4));
            writer.U16Le(record.SortOrder);
            writer.U8(record.TailType);
            writer.Raw(DecodeHex(record.TailReserved, 4));
            if (writer.Size - start != TailBlockBytes)
            {
                throw new InvalidOperationException(
                    $"记录 {record.Name} 尾块长度 {writer.Size - start} != {TailBlockBytes}");
            }
        }

        return output.ToArray();
    }

    private static byte[] DecodeHex(string value, int size)
    {
        var result = new byte[size];
        for (var i = 0; i < size; i++)
        {
            result[i] = Convert.ToByte(value.Substring(i * 2, 2), 16);
        }

        return result;
    }

    // 组装 SSD 块：默认启用 zlib level-9 压缩（compress=1），
    // 仅在 compressed.Length + 4 < plain.Length 不满足时回退 compress=0。
    public static byte[] BuildBlock(byte[] plain, bool compress = true) =>
        SsdCodec.BuildBlock(plain, compress);

    // 客户端 sub_78BB60 (CA.exe.c:747998) 的校验值：对 SSD 块从 offset 5 起
    // （compress=0 为 [0x00][plain]，compress=1 为 [0x01][u32le(plain.size)][zlib]）
    // 取块头 u32 长度，算 Adler-32 变体（a/b 初值均为 0，模 65521）。
    // 客户端在解压前即完成校验，因此必须与实际下发块（默认压缩后）完全一致。
    //
    // 返回 32 位位模式（可能为负 Int），直接交给 Encode4 即可。
    public static int SsdStreamChecksum(byte[] block) => Adler32.ComputeSsdBlock(block);

    // 完整包：Encode2(opcode) + Encode4(blockLen) + EncodeBuffer(SSD 块)。
    public static byte[] BuildPacket(byte[] plain, int opcode = Opcode, bool compress = true) =>
        EncodePacket(BuildBlock(plain, compress), opcode);

    private static byte[] EncodePacket(byte[] block, int opcode = Opcode)
    {
        var encoded = SsdCodec.Encode(block);
        var output = new byte[6 + encoded.Length];
        var op = opcode ^ Key16;
        output[0] = (byte)(op >> 8);
        output[1] = (byte)op;
        var length = encoded.Length ^ Key32;
        output[2] = (byte)(length >> 24);
        output[3] = (byte)(length >> 16);
        output[4] = (byte)(length >> 8);
        output[5] = (byte)length;
        Array.Copy(encoded, 0, output, 6, encoded.Length);
        return output;
    }

    // 带越界校验的明文写入器（原版 FxdynMapInfo 私有 BinWriter）。
    private sealed class BinWriter
    {
        private readonly MemoryStream _output;

        public BinWriter(MemoryStream output) => _output = output;

        public long Size => _output.Length;

        public void U8(int value)
        {
            if (value is < 0 or > 0xFF)
            {
                throw new ArgumentOutOfRangeException(nameof(value), $"u8 越界: {value}");
            }

            _output.WriteByte((byte)value);
        }

        public void U16Le(int value)
        {
            if (value is < 0 or > 0xFFFF)
            {
                throw new ArgumentOutOfRangeException(nameof(value), $"u16 越界: {value}");
            }

            U8(value & 0xFF);
            U8((value >> 8) & 0xFF);
        }

        public void U32Le(int value) => LeWriter.U32Le(_output, value);

        public void Str(string value)
        {
            // 客户端按 ACP（GBK）解这些串：英文原表是 ASCII，两种编码逐字节相同；
            // 本地化后的 display 是中文，必须走 ACP，否则 ISO-8859-1 会把中文写成 '?'。
            var bytes = ClientTextEncoding.Acp.GetBytes(value);
            U32Le(bytes.Length);
            Raw(bytes);
        }

        public void Raw(byte[] bytes) => _output.Write(bytes, 0, bytes.Length);
    }
}
