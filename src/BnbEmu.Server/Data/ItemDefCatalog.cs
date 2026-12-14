using System;
using BnbEmu.Server.Codec;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using BnbEmu.Server.Domain;

namespace BnbEmu.Server.Data;

// 物品定义条目 (与 CA.exe CUserItem / UserItem 0x00676CFA 一一对应)
public sealed record ItemDefEntry(
    int ItemId,
    int Category,
    string Name,
    int SkinId = 0,
    int TargetCharId = 0,
    int Param = 0,
    string Desc = "",
    int Flags = 0,
    int Status = 1)
{
    // 明文编码：[u32 itemId][u8 category][u32 nameLen][name ACP][u32 skinId]
    // [u32 targetCharId][u32 param][u32 descLen][desc ACP][u16 flags][u8 status]，
    // chinaExtra 时尾部再补一个 u8（见下）。
    public void Encode(Stream output, bool chinaExtra = false)
    {
        LeWriter.U32Le(output, ItemId);
        LeWriter.U8(output, Category);
        var nameBytes = ClientTextEncoding.Acp.GetBytes(Name);
        LeWriter.U32Le(output, nameBytes.Length);
        output.Write(nameBytes, 0, nameBytes.Length);
        LeWriter.U32Le(output, SkinId);
        LeWriter.U32Le(output, TargetCharId);
        LeWriter.U32Le(output, Param);
        var descBytes = ClientTextEncoding.Acp.GetBytes(Desc);
        LeWriter.U32Le(output, descBytes.Length);
        output.Write(descBytes, 0, descBytes.Length);
        LeWriter.U16Le(output, Flags);
        LeWriter.U8(output, Status);
        // china（config7）条目解析末尾多读一个 u8 存 +0xa8（0x676cfa）；
        // 不补则从第二条起整体错位。+0xa8==1 有特殊过滤语义，填 0 安全。
        if (chinaExtra)
        {
            LeWriter.U8(output, 0);
        }
    }

    public byte[] EncodeToBytes(bool chinaExtra = false)
    {
        using var output = new MemoryStream();
        Encode(output, chinaExtra);
        return output.ToArray();
    }

    // 从明文字节按 Encode 的布局解码一条，offset 前进到下一条起点。
    // 截断/长度非法抛 ArgumentException（原版 ByteBuffer 越界同样抛异常）。
    public static ItemDefEntry Decode(ReadOnlySpan<byte> buffer, ref int offset)
    {
        var itemId = ReadInt32Le(buffer, ref offset);
        var category = ReadByte(buffer, ref offset);
        var name = ReadAcpString(buffer, ref offset);
        var skinId = ReadInt32Le(buffer, ref offset);
        var targetCharId = ReadInt32Le(buffer, ref offset);
        var param = ReadInt32Le(buffer, ref offset);
        var desc = ReadAcpString(buffer, ref offset);
        var flags = ReadUInt16Le(buffer, ref offset);
        var status = ReadByte(buffer, ref offset);
        return new ItemDefEntry(itemId, category, name, skinId, targetCharId, param, desc, flags, status);
    }

    private static int ReadInt32Le(ReadOnlySpan<byte> buffer, ref int offset)
    {
        if (offset < 0 || buffer.Length - offset < 4)
        {
            throw new ArgumentException($"ItemDef 条目截断: offset={offset}, len={buffer.Length}");
        }

        var value = buffer[offset] | (buffer[offset + 1] << 8) |
                    (buffer[offset + 2] << 16) | (buffer[offset + 3] << 24);
        offset += 4;
        return value;
    }

    private static int ReadUInt16Le(ReadOnlySpan<byte> buffer, ref int offset)
    {
        if (offset < 0 || buffer.Length - offset < 2)
        {
            throw new ArgumentException($"ItemDef 条目截断: offset={offset}, len={buffer.Length}");
        }

        var value = buffer[offset] | (buffer[offset + 1] << 8);
        offset += 2;
        return value;
    }

    private static int ReadByte(ReadOnlySpan<byte> buffer, ref int offset)
    {
        if (offset < 0 || buffer.Length - offset < 1)
        {
            throw new ArgumentException($"ItemDef 条目截断: offset={offset}, len={buffer.Length}");
        }

        return buffer[offset++];
    }

    private static string ReadAcpString(ReadOnlySpan<byte> buffer, ref int offset)
    {
        var length = ReadInt32Le(buffer, ref offset);
        if (length < 0 || buffer.Length - offset < length)
        {
            throw new ArgumentException(
                $"ItemDef 字符串截断: len={length}, offset={offset}, total={buffer.Length}");
        }

        var value = ClientTextEncoding.Acp.GetString(buffer.Slice(offset, length));
        offset += length;
        return value;
    }
}

// 物品定义主数据目录（与 FxdynMapInfo / ShopCatalogData / MapCatalog 平级）。
// 负责从单一事实源 data/data/item_def.json 加载物品定义、按角色构建物品定义表及服务端查询。
// （原 src/main/resources/data/item_def.json，目标布局下位于 data/ 之下。）
//
// 惰性加载的静态只读目录：Lazy<T> 线程安全、只解析一次；预编码 blob 缓存用
// ConcurrentDictionary（对应原版 ConcurrentHashMap），同一 (bomber, china) 只编码一次。
// 返回的 byte[] 为缓存的同一数组，调用方不得修改。
public static class ItemDefCatalog
{
    private const string ItemDefSourcePath = "data/data/item_def.json";
    private const string ItemDefSchema = "bnbemu/item_def@1";
    private const int MaxItemCount = 0xFFFF;

    private static readonly HashSet<string> KnownItemKeys = new(StringComparer.Ordinal)
    {
        "item_id", "category", "name", "skin_id", "target_char_id",
        "param", "desc", "flags", "status",
    };

    private static readonly Lazy<IReadOnlyList<ItemDefEntry>> BaseItemsLazy = new(LoadBaseItems);
    private static readonly Lazy<IReadOnlyList<ItemDefEntry>> DefaultItemsLazy = new(() => ItemsFor(0));
    private static readonly Lazy<byte[]> CachedBlobLazy = new(() => BlobFor(0));

    private static readonly Lazy<IReadOnlyDictionary<int, ItemDefEntry>> ByIdLazy = new(() =>
    {
        var map = new Dictionary<int, ItemDefEntry>();
        foreach (var item in DefaultItems)
        {
            map[item.ItemId] = item;
        }

        return map;
    });

    // 预编码缓存按 (bomber, china) 分两份：china 条目每条多一个 u8，english 不变
    private static readonly ConcurrentDictionary<(int Bomber, bool China), byte[]> Blobs = new();

    // 读取源 JSON 文本，供加载与回归测试复用。
    public static string ReadSourceText() => DataResource.Text(ItemDefSourcePath);

    public static IReadOnlyList<ItemDefEntry> LoadBaseItems() => ParseItems(ReadSourceText());

    public static IReadOnlyList<ItemDefEntry> ParseItems(string text)
    {
        using var document = JsonDocument.Parse(text);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException("item_def.json 根节点必须是 JSON 对象");
        }

        var schema = StringField(root, "schema");
        if (schema != ItemDefSchema)
        {
            throw new InvalidOperationException(
                $"item_def.json schema 不符: 期望 {ItemDefSchema}, 实得 {schema}");
        }

        if (!root.TryGetProperty("items", out var array) || array.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("item_def.json 缺少 items 数组");
        }

        if (array.GetArrayLength() == 0)
        {
            throw new InvalidOperationException("item_def.json 的 items 为空");
        }

        if (array.GetArrayLength() > MaxItemCount)
        {
            throw new InvalidOperationException(
                $"物品定义数 {array.GetArrayLength()} 超过 u16 count 上限");
        }

        var items = new List<ItemDefEntry>(array.GetArrayLength());
        var index = 0;
        foreach (var element in array.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidOperationException($"item_def.json items[{index}] 必须是 JSON 对象");
            }

            var unknown = element.EnumerateObject()
                .Select(property => property.Name)
                .Where(name => !KnownItemKeys.Contains(name))
                .Distinct(StringComparer.Ordinal)
                .ToList();
            if (unknown.Count > 0)
            {
                throw new InvalidOperationException(
                    $"item_def.json items[{index}] 含未知字段: [{string.Join(", ", unknown)}]");
            }

            items.Add(new ItemDefEntry(
                ItemId: I32(element, "item_id", index),
                Category: U8(element, "category", index),
                Name: AcpString(element, "name", index),
                SkinId: OptI32(element, "skin_id", 0, index),
                TargetCharId: OptI32(element, "target_char_id", 0, index),
                Param: OptI32(element, "param", 0, index),
                Desc: OptAcpString(element, "desc", "", index),
                Flags: OptU16(element, "flags", 0, index),
                Status: OptU8(element, "status", 1, index)));
            index++;
        }

        return items.AsReadOnly();
    }

    private static string StringField(JsonElement obj, string key)
    {
        if (!obj.TryGetProperty(key, out var primitive))
        {
            throw new InvalidOperationException($"item_def.json 缺少字段 {key}");
        }

        if (primitive.ValueKind != JsonValueKind.String)
        {
            throw new InvalidOperationException($"item_def.json 字段 {key} 必须是字符串");
        }

        return primitive.GetString()!;
    }

    private static string AcpString(JsonElement obj, string key, int index)
    {
        if (!obj.TryGetProperty(key, out var primitive))
        {
            throw new InvalidOperationException($"item_def.json items[{index}] 缺少字段 {key}");
        }

        if (primitive.ValueKind != JsonValueKind.String)
        {
            throw new InvalidOperationException($"item_def.json items[{index}].{key} 必须是字符串");
        }

        var value = primitive.GetString()!;
        if (!ClientTextEncoding.CanEncodeAcp(value))
        {
            throw new InvalidOperationException(
                $"item_def.json items[{index}].{key} 含非 windows-1252 字符: {value}");
        }

        return value;
    }

    private static string OptAcpString(JsonElement obj, string key, string defaultValue, int index) =>
        obj.TryGetProperty(key, out _) ? AcpString(obj, key, index) : defaultValue;

    private static int I32(JsonElement obj, string key, int index)
    {
        if (!obj.TryGetProperty(key, out var primitive))
        {
            throw new InvalidOperationException($"item_def.json items[{index}] 缺少字段 {key}");
        }

        if (primitive.ValueKind == JsonValueKind.String)
        {
            throw new InvalidOperationException($"item_def.json items[{index}].{key} 必须是整数");
        }

        return JsonData.IntOrNull(primitive)
               ?? throw new InvalidOperationException(
                   $"item_def.json items[{index}].{key} 不是有效 32 位整数: {JsonData.ScalarContent(primitive)}");
    }

    private static int OptI32(JsonElement obj, string key, int defaultValue, int index) =>
        obj.TryGetProperty(key, out _) ? I32(obj, key, index) : defaultValue;

    private static int U8(JsonElement obj, string key, int index)
    {
        var value = I32(obj, key, index);
        if (value is < 0 or > 0xFF)
        {
            throw new InvalidOperationException($"item_def.json items[{index}].{key} 越界 (u8): {value}");
        }

        return value;
    }

    private static int OptU8(JsonElement obj, string key, int defaultValue, int index) =>
        obj.TryGetProperty(key, out _) ? U8(obj, key, index) : defaultValue;

    private static int OptU16(JsonElement obj, string key, int defaultValue, int index)
    {
        if (!obj.TryGetProperty(key, out _))
        {
            return defaultValue;
        }

        var value = I32(obj, key, index);
        if (value is < 0 or > 0xFFFF)
        {
            throw new InvalidOperationException($"item_def.json items[{index}].{key} 越界 (u16): {value}");
        }

        return value;
    }

    // 解 SSD 块并逐条解码（明文 = u16 count + 条目序列）。
    public static IReadOnlyList<ItemDefEntry> DecodeBlock(byte[] bytes)
    {
        var plain = SsdCodec.UnpackBlock(bytes);
        if (plain.Length < 2)
        {
            throw new ArgumentException($"ItemDef 明文截断: len={plain.Length}", nameof(bytes));
        }

        var count = plain[0] | (plain[1] << 8);
        var offset = 2;
        var items = new List<ItemDefEntry>(count);
        for (var i = 0; i < count; i++)
        {
            items.Add(ItemDefEntry.Decode(plain, ref offset));
        }

        return items.AsReadOnly();
    }

    public static byte[] BuildBlock(
        IReadOnlyList<ItemDefEntry> items, bool compress = true, bool china = false)
    {
        using var output = new MemoryStream();
        LeWriter.U16Le(output, items.Count);
        foreach (var item in items)
        {
            item.Encode(output, chinaExtra: china);
        }

        return SsdCodec.BuildBlock(output.ToArray(), compress);
    }

    public static byte[] Encode(IReadOnlyList<ItemDefEntry> items, bool china = false) =>
        SsdCodec.Encode(BuildBlock(items, china: china));

    public static IReadOnlyList<ItemDefEntry> ItemsFor(int bomber)
    {
        var model = CharacterRules.BomberModelName(bomber);
        var baseItems = BaseItemsLazy.Value;

        var list = new List<ItemDefEntry>(baseItems.Count);
        foreach (var entry in baseItems)
        {
            list.Add(entry.Category == ItemCategory.CharacterModel
                ? entry with { Name = model, SkinId = bomber }
                : entry);
        }

        // 进阶角色卡 2082：把分类改写成 16（大类 6 → 复合槽 6×24+4 = 148），
        // 与客户端 sub_67884E(16) == 6 的落槽规则一致（见 docs/agents-notes-equip.md）。
        var index2082 = list.FindIndex(entry => entry.ItemId == CharacterRules.MaridEvoCardItemId);
        if (index2082 != -1)
        {
            list[index2082] = list[index2082] with
            {
                Category = ItemCategory.AdvanceCard,
                SkinId = (int)CharacterType.PoshEvie,
                TargetCharId = (int)CharacterType.Marid,
            };
        }

        // 中文显示名：desc（显示名）按 PopTag 中文名换算，name（资源路径）不动；
        // 顺序与 PopTag 一致——先做 2082 分类改写（cat 16 时 2082 显示为“蓝妹妹使用权”）。
        return list
            .Select(entry => entry with
            {
                Desc = LocalChineseNames.Item(entry.Desc, entry.Name, entry.Category, entry.ItemId),
            })
            .ToList()
            .AsReadOnly();
    }

    public static byte[] BlobFor(int bomber, bool china = false) =>
        Blobs.GetOrAdd((bomber, china), key => Encode(ItemsFor(key.Bomber), china: key.China));

    public static IReadOnlyList<ItemDefEntry> DefaultItems => DefaultItemsLazy.Value;

    public static byte[] CachedBlob => CachedBlobLazy.Value;

    public static ItemDefEntry? Find(int itemId) =>
        ByIdLazy.Value.TryGetValue(itemId, out var entry) ? entry : null;

    // 当前角色的基础角色卡 itemId（S→C op 274 用）。
    // 基础角色卡落在分类 15（ItemCategory.Speaker），名字就是角色模型名
    // （抓包：itemId 1 = "Dao"）；查不到时回落 1（Dao），绝不返回 0。
    public static int CharacterCardItemId(int bomber)
    {
        var model = CharacterRules.BomberModelName(bomber);
        foreach (var entry in BaseItemsLazy.Value)
        {
            if (entry.Category == ItemCategory.Speaker && entry.Name == model)
            {
                return entry.ItemId;
            }
        }

        return 1;
    }
}
