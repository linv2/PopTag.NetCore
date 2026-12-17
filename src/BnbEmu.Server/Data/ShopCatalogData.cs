using System;
using BnbEmu.Server.Codec;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Persistence;

namespace BnbEmu.Server.Data;

// 商城支付币种（对应 CA.exe CShopItem::GetPayType 0x0066108D = ShopItemTail.PayType）。
// 成员顺序即 payType 取值：0=NX Cash, 1=Lucci, 2=GCoupon。
public enum ShopCurrency
{
    Cash,
    Lucci,
    GCoupon,
}

// 商城物品属性尾部 (36 字节)
// 对应 CA.exe CShopItem::Read (0x00662171 ~ 0x0066228D) 反序列化的价格与属性字段:
// - Price1, Price2: 2 × u32 LE (常规价 / 折扣价)
// - SortOrder: i32 LE (商城排序权重，升序排列；<= -10000 进 NEW，-9999..-1001 进 HOT，
//   -999..-1 仅分类内置顶，>= 0 普通)
// - F3 ~ F6, F8, F10 ~ F13: 状态/参数栏位（语义未确认，保留原名 F*，勿虚构）
// - PayType: u8 (支付币种: 0=NX Cash, 1=Lucci, 2=GCoupon)
// - F14: u8 (0x01 = 激活/可拥有标志)
public sealed record ShopItemTail(
    int Price1 = 0,
    int Price2 = 0,
    int F3 = 0,
    int F4 = 0,
    int F5 = 0,
    int F6 = 0,
    int SortOrder = 0,
    int F8 = 0,
    int PayType = 0,
    long F10 = 0,
    int F11 = 0,
    long F12 = 0,
    long F13 = 0,
    int F14 = 1)
{
    public static ShopItemTail DefaultActive { get; } = new();

    public void Encode(Stream output)
    {
        LeWriter.U32Le(output, Price1);
        LeWriter.U32Le(output, Price2);
        LeWriter.U16Le(output, F3);
        LeWriter.U8(output, F4);
        LeWriter.U16Le(output, F5);
        LeWriter.U16Le(output, F6);
        LeWriter.U32Le(output, SortOrder);
        LeWriter.U8(output, F8);
        LeWriter.U8(output, PayType);
        LeWriter.U32Le(output, (int)(F10 & 0xFFFFFFFFL));
        LeWriter.U16Le(output, F11);
        LeWriter.U32Le(output, (int)(F12 & 0xFFFFFFFFL));
        LeWriter.U32Le(output, (int)(F13 & 0xFFFFFFFFL));
        LeWriter.U8(output, F14);
    }

    // 从明文字节按 Encode 的布局解码，offset 前进 36 字节。
    public static ShopItemTail Decode(ReadOnlySpan<byte> buffer, ref int offset)
    {
        var price1 = ReadInt32Le(buffer, ref offset);
        var price2 = ReadInt32Le(buffer, ref offset);
        var f3 = ReadUInt16Le(buffer, ref offset);
        var f4 = ReadByte(buffer, ref offset);
        var f5 = ReadUInt16Le(buffer, ref offset);
        var f6 = ReadUInt16Le(buffer, ref offset);
        var sortOrder = ReadInt32Le(buffer, ref offset);
        var f8 = ReadByte(buffer, ref offset);
        var payType = ReadByte(buffer, ref offset);
        var f10 = ReadInt32Le(buffer, ref offset) & 0xFFFFFFFFL;
        var f11 = ReadUInt16Le(buffer, ref offset);
        var f12 = ReadInt32Le(buffer, ref offset) & 0xFFFFFFFFL;
        var f13 = ReadInt32Le(buffer, ref offset) & 0xFFFFFFFFL;
        var f14 = ReadByte(buffer, ref offset);
        return new ShopItemTail(
            price1, price2, f3, f4, f5, f6, sortOrder, f8, payType, f10, f11, f12, f13, f14);
    }

    internal static int ReadInt32Le(ReadOnlySpan<byte> buffer, ref int offset)
    {
        if (offset < 0 || buffer.Length - offset < 4)
        {
            throw new ArgumentException($"ShopItem 条目截断: offset={offset}, len={buffer.Length}");
        }

        var value = buffer[offset] | (buffer[offset + 1] << 8) |
                    (buffer[offset + 2] << 16) | (buffer[offset + 3] << 24);
        offset += 4;
        return value;
    }

    internal static int ReadUInt16Le(ReadOnlySpan<byte> buffer, ref int offset)
    {
        if (offset < 0 || buffer.Length - offset < 2)
        {
            throw new ArgumentException($"ShopItem 条目截断: offset={offset}, len={buffer.Length}");
        }

        var value = buffer[offset] | (buffer[offset + 1] << 8);
        offset += 2;
        return value;
    }

    internal static int ReadByte(ReadOnlySpan<byte> buffer, ref int offset)
    {
        if (offset < 0 || buffer.Length - offset < 1)
        {
            throw new ArgumentException($"ShopItem 条目截断: offset={offset}, len={buffer.Length}");
        }

        return buffer[offset++];
    }
}

// 商城/库存条目 (与 CA.exe CShopItem 一一对应)
public sealed record ShopItemEntry(
    int ProdId,
    int Category,
    string Name,
    int PeriodType,
    int ItemId,
    int Count,
    string Desc,
    ShopItemTail Tail)
{
    // 数据源原始 prod_id（下发时 ProdId 已重编号为顺序号，套装表仍按原始号引用）。
    // 不编码、不参与相等比较（见下方 Equals/GetHashCode 覆写，与原版 data class 一致）。
    public int OrigProdId { get; set; } = ProdId;

    public int Price => Tail.Price1;

    public ShopCurrency Currency => Tail.PayType switch
    {
        1 => ShopCurrency.Lucci,
        2 => ShopCurrency.GCoupon,
        _ => ShopCurrency.Cash,
    };

    // 明文编码：[u32 prodId][u8 category][u32 nameLen][name ACP][u16 periodType]
    // [u32 itemId][u32 count][u32 descLen][desc ACP][36B tail]。
    public void Encode(Stream output)
    {
        LeWriter.U32Le(output, ProdId);
        LeWriter.U8(output, Category);
        var nameBytes = ClientTextEncoding.Acp.GetBytes(Name);
        LeWriter.U32Le(output, nameBytes.Length);
        output.Write(nameBytes, 0, nameBytes.Length);
        LeWriter.U16Le(output, PeriodType);
        LeWriter.U32Le(output, ItemId);
        LeWriter.U32Le(output, Count);
        var descBytes = ClientTextEncoding.Acp.GetBytes(Desc);
        LeWriter.U32Le(output, descBytes.Length);
        output.Write(descBytes, 0, descBytes.Length);
        Tail.Encode(output);
    }

    public byte[] EncodeToBytes()
    {
        using var output = new MemoryStream();
        Encode(output);
        return output.ToArray();
    }

    // 从明文字节按 Encode 的布局解码一条，offset 前进到下一条起点。
    public static ShopItemEntry Decode(ReadOnlySpan<byte> buffer, ref int offset)
    {
        var prodId = ShopItemTail.ReadInt32Le(buffer, ref offset);
        var category = ShopItemTail.ReadByte(buffer, ref offset);
        var name = ReadAcpString(buffer, ref offset);
        var periodType = ShopItemTail.ReadUInt16Le(buffer, ref offset);
        var itemId = ShopItemTail.ReadInt32Le(buffer, ref offset);
        var count = ShopItemTail.ReadInt32Le(buffer, ref offset);
        var desc = ReadAcpString(buffer, ref offset);
        var tail = ShopItemTail.Decode(buffer, ref offset);
        return new ShopItemEntry(prodId, category, name, periodType, itemId, count, desc, tail);
    }

    private static string ReadAcpString(ReadOnlySpan<byte> buffer, ref int offset)
    {
        var length = ShopItemTail.ReadInt32Le(buffer, ref offset);
        if (length < 0 || buffer.Length - offset < length)
        {
            throw new ArgumentException(
                $"ShopItem 字符串截断: len={length}, offset={offset}, total={buffer.Length}");
        }

        var value = ClientTextEncoding.Acp.GetString(buffer.Slice(offset, length));
        offset += length;
        return value;
    }

    // 相等比较只看构造字段，不含 OrigProdId（原版 data class 的 body var 不参与 equals）。
    public bool Equals(ShopItemEntry? other) =>
        other is not null &&
        ProdId == other.ProdId &&
        Category == other.Category &&
        Name == other.Name &&
        PeriodType == other.PeriodType &&
        ItemId == other.ItemId &&
        Count == other.Count &&
        Desc == other.Desc &&
        Tail.Equals(other.Tail);

    public override int GetHashCode() =>
        HashCode.Combine(ProdId, Category, Name, PeriodType, ItemId, Count, Desc, Tail);
}

/// <summary>
/// 商城目录不可变快照：下发条目、索引、SSD 缓存块与内容哈希同属一个快照，
/// GM 改价/上下架时整体重建并原子替换（见 <see cref="ShopCatalogData.ApplyOverrides"/>），
/// 避免重建瞬间版本哈希与目录内容错配。快照内集合与 byte[] 调用方不得修改。
/// </summary>
public sealed class ShopCatalogSnapshot
{
    internal ShopCatalogSnapshot(
        IReadOnlyList<ShopItemEntry> allItems,
        IReadOnlyList<ShopItemEntry> listedItems,
        IReadOnlyDictionary<int, ShopItemOverride> overrides,
        byte[] cacheBlock,
        byte[] cachedBlob,
        int catalogHash,
        int plainHash)
    {
        AllItems = allItems;
        Items = listedItems;
        Overrides = overrides;
        CacheBlock = cacheBlock;
        CachedBlob = cachedBlob;
        CatalogHash = catalogHash;
        PlainHash = plainHash;
        ByProdId = listedItems.ToDictionary(item => item.ProdId);
        ByOrigProdId = listedItems.ToDictionary(item => item.OrigProdId);
        AllByOrigProdId = allItems.ToDictionary(item => item.OrigProdId);
    }

    /// <summary>全部条目（含已下架，价格为覆盖后生效价，ProdId 为稳定下发编号）。</summary>
    public IReadOnlyList<ShopItemEntry> AllItems { get; }

    /// <summary>在售条目（实际下发 op 65 的目录，下架项留空号不移位）。</summary>
    public IReadOnlyList<ShopItemEntry> Items { get; }

    /// <summary>本快照叠加的 GM 覆盖层（按 orig_prod_id 索引，只含命中基础目录的行）。</summary>
    public IReadOnlyDictionary<int, ShopItemOverride> Overrides { get; }

    /// <summary>在售条目按下发顺序号索引（购买请求 op 267 查询用，下架项查不到即拒绝）。</summary>
    public IReadOnlyDictionary<int, ShopItemEntry> ByProdId { get; }

    /// <summary>在售条目按原始 prod_id 索引。</summary>
    public IReadOnlyDictionary<int, ShopItemEntry> ByOrigProdId { get; }

    /// <summary>全部条目按原始 prod_id 索引（含已下架，GM 维护查询用）。</summary>
    public IReadOnlyDictionary<int, ShopItemEntry> AllByOrigProdId { get; }

    public byte[] CacheBlock { get; }

    public byte[] CachedBlob { get; }

    /// <summary>目录内容哈希（op 261/17 版本戳；任一字节变化哈希随之变化）。</summary>
    public int CatalogHash { get; }

    public int PlainHash { get; }

    /// <summary>该商品是否在售（无覆盖或覆盖 Listed 不为 false）。</summary>
    public bool IsListed(int origProdId) =>
        !Overrides.TryGetValue(origProdId, out var itemOverride) || itemOverride.Listed != false;
}

// 商城目录主数据管理器（与 FxdynMapInfo / MapCatalog 平级）。
// 负责从单一事实源 data/data/shop_catalog.json 加载商品列表、商品查询、缓存块与版本戳生成。
// （原 src/main/resources/data/shop_catalog.json，目标布局下位于 data/ 之下。）
//
// 基础目录惰性加载只解析一次；当前生效目录是不可变快照（基础目录 + GM 覆盖层），
// GM 改价/上下架后重建快照并原子替换 volatile 引用，读路径无锁。
// 无覆盖时快照与历史静态目录逐字节一致（黄金测试守护）。
// 返回的 byte[] 为快照内同一数组，调用方不得修改。
public static class ShopCatalogData
{
    private const string ShopCatalogSourcePath = "data/data/shop_catalog.json";
    private const string ShopCatalogSchema = "bnbemu/shop_catalog@1";
    private const int MaxItemCount = 0xFFFF;
    private const int SsdBlockHeaderBytes = 6;

    private static readonly HashSet<string> KnownItemKeys = new(StringComparer.Ordinal)
    {
        "prod_id", "category", "name", "period_type", "item_id", "count", "desc",
        "price1", "price2", "f3", "f4", "f5", "f6", "sort_order", "f8", "pay_type",
        "f10", "f11", "f12", "f13", "f14",
    };

    private static readonly Lazy<IReadOnlyList<ShopItemEntry>> BaseDefaultItemsLazy =
        new(LoadDefaultItems);

    // 当前生效快照：volatile 引用原子替换，读路径无锁；初始为无覆盖基础目录。
    private static volatile ShopCatalogSnapshot? _current;

    private static readonly object ApplyGate = new();

    /// <summary>基础下发条目（无 GM 覆盖，ProdId 已稳定重编号；GM 维护的原始价来源）。</summary>
    public static IReadOnlyList<ShopItemEntry> BaseDefaultItems => BaseDefaultItemsLazy.Value;

    /// <summary>当前生效目录快照（首次访问时以无覆盖基础目录构建）。</summary>
    public static ShopCatalogSnapshot Current
    {
        get
        {
            var snapshot = _current;
            if (snapshot is not null)
            {
                return snapshot;
            }

            lock (ApplyGate)
            {
                return _current ??= BuildSnapshot(BaseDefaultItems, EmptyOverrides);
            }
        }
    }

    private static readonly IReadOnlyDictionary<int, ShopItemOverride> EmptyOverrides =
        new Dictionary<int, ShopItemOverride>();

    /// <summary>
    /// 纯函数构建快照：基础条目叠加覆盖层（改价写生效价、下架排除出下发目录）。
    /// 下架不重编号：其余商品 ProdId 与基础目录完全一致，空号保留，
    /// 持有旧目录的客户端按旧号购买不会买错（下架号查不到条目被拒绝）。
    /// 覆盖指向基础目录不存在的 orig_prod_id 时忽略该行。
    /// 无覆盖时下发字节与历史静态目录逐字节一致。
    /// </summary>
    public static ShopCatalogSnapshot BuildSnapshot(
        IReadOnlyList<ShopItemEntry> baseItems,
        IReadOnlyDictionary<int, ShopItemOverride> overrides)
    {
        var knownIds = baseItems.Select(item => item.OrigProdId).ToHashSet();
        var effectiveOverrides = overrides
            .Where(pair => knownIds.Contains(pair.Key) && !pair.Value.IsEmpty)
            .ToDictionary(pair => pair.Key, pair => pair.Value);

        var allItems = new List<ShopItemEntry>(baseItems.Count);
        var listedItems = new List<ShopItemEntry>(baseItems.Count);
        foreach (var item in baseItems)
        {
            var effective = item;
            if (effectiveOverrides.TryGetValue(item.OrigProdId, out var itemOverride)
                && (itemOverride.Price1 is not null || itemOverride.Price2 is not null))
            {
                effective = item with
                {
                    Tail = item.Tail with
                    {
                        Price1 = itemOverride.Price1 ?? item.Tail.Price1,
                        Price2 = itemOverride.Price2 ?? item.Tail.Price2,
                    },
                };
                effective.OrigProdId = item.OrigProdId;
            }

            allItems.Add(effective);
            if (!effectiveOverrides.TryGetValue(item.OrigProdId, out var listedOverride)
                || listedOverride.Listed != false)
            {
                listedItems.Add(effective);
            }
        }

        var plain = BuildBlock(listedItems);
        var cacheBlock = SsdCodec.BuildBlock(plain[SsdBlockHeaderBytes..]);
        return new ShopCatalogSnapshot(
            allItems.AsReadOnly(),
            listedItems.AsReadOnly(),
            effectiveOverrides,
            cacheBlock,
            SsdCodec.Encode(cacheBlock),
            Adler32.ComputeSsdBlock(cacheBlock),
            Adler32.ComputeSsdBlock(plain));
    }

    /// <summary>
    /// 热更新：以新覆盖层重建快照并原子替换当前目录，返回新快照。
    /// 客户端进频道（op 261）/进商城（op 17）比对 CatalogHash 不一致后
    /// 自动发 op 276 拉新目录；已打开商城界面的玩家需退出重进才刷新。
    /// </summary>
    public static ShopCatalogSnapshot ApplyOverrides(
        IReadOnlyDictionary<int, ShopItemOverride> overrides)
    {
        lock (ApplyGate)
        {
            var snapshot = BuildSnapshot(BaseDefaultItems, overrides);
            _current = snapshot;
            return snapshot;
        }
    }

    // 读取源 JSON 文本，供加载与回归测试复用。
    public static string ReadSourceText() => DataResource.Text(ShopCatalogSourcePath);

    public static IReadOnlyList<ShopItemEntry> LoadBaseItems() => ParseItems(ReadSourceText());

    public static IReadOnlyList<ShopItemEntry> ParseItems(string text)
    {
        using var document = JsonDocument.Parse(text);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException("shop_catalog.json 根节点必须是 JSON 对象");
        }

        var schema = StringField(root, "schema");
        if (schema != ShopCatalogSchema)
        {
            throw new InvalidOperationException(
                $"shop_catalog.json schema 不符: 期望 {ShopCatalogSchema}, 实得 {schema}");
        }

        if (!root.TryGetProperty("items", out var array) || array.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("shop_catalog.json 缺少 items 数组");
        }

        if (array.GetArrayLength() == 0)
        {
            throw new InvalidOperationException("shop_catalog.json 的 items 为空");
        }

        if (array.GetArrayLength() > MaxItemCount)
        {
            throw new InvalidOperationException(
                $"商品数 {array.GetArrayLength()} 超过 u16 count 上限");
        }

        var items = new List<ShopItemEntry>(array.GetArrayLength());
        var index = 0;
        foreach (var element in array.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidOperationException($"shop_catalog.json items[{index}] 必须是 JSON 对象");
            }

            var unknown = element.EnumerateObject()
                .Select(property => property.Name)
                .Where(name => !KnownItemKeys.Contains(name))
                .Distinct(StringComparer.Ordinal)
                .ToList();
            if (unknown.Count > 0)
            {
                throw new InvalidOperationException(
                    $"shop_catalog.json items[{index}] 含未知字段: [{string.Join(", ", unknown)}]");
            }

            var name = AcpString(element, "name", index);
            var desc = OptAcpString(element, "desc", "", index);
            items.Add(new ShopItemEntry(
                ProdId: I32(element, "prod_id", index),
                Category: U8(element, "category", index),
                Name: name,
                PeriodType: OptU16(element, "period_type", 1, index),
                ItemId: I32(element, "item_id", index),
                Count: OptI32(element, "count", 1, index),
                Desc: desc,
                Tail: new ShopItemTail(
                    Price1: OptI32(element, "price1", 0, index),
                    Price2: OptI32(element, "price2", 0, index),
                    F3: OptU16(element, "f3", 0, index),
                    F4: OptU8(element, "f4", 0, index),
                    F5: OptU16(element, "f5", 0, index),
                    F6: OptU16(element, "f6", 0, index),
                    SortOrder: OptI32(element, "sort_order", 0, index),
                    F8: OptU8(element, "f8", 0, index),
                    PayType: OptU8(element, "pay_type", 0, index),
                    F10: OptU32(element, "f10", 0L, index),
                    F11: OptU16(element, "f11", 0, index),
                    F12: OptU32(element, "f12", 0L, index),
                    F13: OptU32(element, "f13", 0L, index),
                    F14: OptU8(element, "f14", 1, index))));
            index++;
        }

        return items.AsReadOnly();
    }

    private static string StringField(JsonElement obj, string key)
    {
        if (!obj.TryGetProperty(key, out var primitive))
        {
            throw new InvalidOperationException($"shop_catalog.json 缺少字段 {key}");
        }

        if (primitive.ValueKind != JsonValueKind.String)
        {
            throw new InvalidOperationException($"shop_catalog.json 字段 {key} 必须是字符串");
        }

        return primitive.GetString()!;
    }

    private static string AcpString(JsonElement obj, string key, int index)
    {
        if (!obj.TryGetProperty(key, out var primitive))
        {
            throw new InvalidOperationException($"shop_catalog.json items[{index}] 缺少字段 {key}");
        }

        if (primitive.ValueKind != JsonValueKind.String)
        {
            throw new InvalidOperationException($"shop_catalog.json items[{index}].{key} 必须是字符串");
        }

        var value = primitive.GetString()!;
        if (!ClientTextEncoding.CanEncodeAcp(value))
        {
            throw new InvalidOperationException(
                $"shop_catalog.json items[{index}].{key} 含非 windows-1252 字符: {value}");
        }

        return value;
    }

    private static string OptAcpString(JsonElement obj, string key, string defaultValue, int index) =>
        obj.TryGetProperty(key, out _) ? AcpString(obj, key, index) : defaultValue;

    private static int I32(JsonElement obj, string key, int index)
    {
        if (!obj.TryGetProperty(key, out var primitive))
        {
            throw new InvalidOperationException($"shop_catalog.json items[{index}] 缺少字段 {key}");
        }

        if (primitive.ValueKind == JsonValueKind.String)
        {
            throw new InvalidOperationException($"shop_catalog.json items[{index}].{key} 必须是整数");
        }

        return JsonData.IntOrNull(primitive)
               ?? throw new InvalidOperationException(
                   $"shop_catalog.json items[{index}].{key} 不是有效 32 位整数: {JsonData.ScalarContent(primitive)}");
    }

    private static int OptI32(JsonElement obj, string key, int defaultValue, int index) =>
        obj.TryGetProperty(key, out _) ? I32(obj, key, index) : defaultValue;

    private static int U8(JsonElement obj, string key, int index)
    {
        var value = I32(obj, key, index);
        if (value is < 0 or > 0xFF)
        {
            throw new InvalidOperationException($"shop_catalog.json items[{index}].{key} 越界 (u8): {value}");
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
            throw new InvalidOperationException($"shop_catalog.json items[{index}].{key} 越界 (u16): {value}");
        }

        return value;
    }

    private static long OptU32(JsonElement obj, string key, long defaultValue, int index)
    {
        if (!obj.TryGetProperty(key, out var primitive))
        {
            return defaultValue;
        }

        if (primitive.ValueKind == JsonValueKind.String)
        {
            throw new InvalidOperationException($"shop_catalog.json items[{index}].{key} 必须是整数");
        }

        var value = JsonData.LongOrNull(primitive)
                    ?? throw new InvalidOperationException(
                        $"shop_catalog.json items[{index}].{key} 不是有效整数: {JsonData.ScalarContent(primitive)}");
        if (value is < 0L or > 0xFFFFFFFFL)
        {
            throw new InvalidOperationException($"shop_catalog.json items[{index}].{key} 越界 (u32): {value}");
        }

        return value;
    }

    // 解 SSD 块并逐条解码（明文 = u16 count + 条目序列 + 对齐填充）。
    public static IReadOnlyList<ShopItemEntry> DecodeBlock(byte[] bytes)
    {
        var plain = SsdCodec.UnpackBlock(bytes);
        if (plain.Length < 2)
        {
            throw new ArgumentException($"ShopCatalog 明文截断: len={plain.Length}", nameof(bytes));
        }

        var count = plain[0] | (plain[1] << 8);
        var offset = 2;
        var items = new List<ShopItemEntry>(count);
        for (var i = 0; i < count; i++)
        {
            items.Add(ShopItemEntry.Decode(plain, ref offset));
        }

        return items.AsReadOnly();
    }

    public static byte[] BuildBlock(IReadOnlyList<ShopItemEntry> items)
    {
        using var output = new MemoryStream();
        LeWriter.U16Le(output, items.Count);
        foreach (var item in items)
        {
            item.Encode(output);
        }

        // 含 6B SSD 块头后补齐至 4 字节对齐，与 shop_catalog_base.bin 逐字节一致
        var pad = (4 - (int)((output.Length + SsdBlockHeaderBytes) % 4)) % 4;
        for (var i = 0; i < pad; i++)
        {
            LeWriter.U8(output, 0);
        }

        return SsdCodec.BuildBlock(output.ToArray(), compress: false);
    }

    public static byte[] Encode(IReadOnlyList<ShopItemEntry> items)
    {
        var plain = BuildBlock(items);
        return SsdCodec.Encode(SsdCodec.BuildBlock(plain[SsdBlockHeaderBytes..]));
    }

    // 下发的商城目录：基础表套 PopTag 中文名 overlay，并做目录包瘦身。
    //
    // 瘦身背景：商品扩到 12054 件后 op 65 压缩块 155844B，超过客户端收包缓冲
    // 0x1FFFE=131070B（CClientSocket 构造 FUN_0064c29c）。三招压回上限内：
    // 1. 按 (category, name, desc, itemId) 排序——同类同名相邻，deflate 匹配更长；
    //    客户端展示顺序由 tail.sortOrder 决定，数组顺序不影响分桶。
    //    字符串比较用序数序（与 Kotlin String.compareTo 的 UTF-16 码元序一致）。
    // 2. prodId 重编号为 1..N 顺序号——原始 9 位号熵高，顺序号高位字节恒定；
    //    prodId 只在目录/购买请求/套装映射内使用，映射同步翻译（见
    //    WireProdId 与 ShopPackageData.MapEntries），原始号存 ShopItemEntry.OrigProdId。
    // 3. 精简 desc：cat3 表情 desc 与英文原名相同（非资源路径，中文名已下发）；
    //    Item/ 前缀与 Icon/Set_defaulticon 是通用资源名，op 60 定义表已有同名，
    //    图标由定义表 skin/param 定位；cat18 名牌 desc（IDDeco/IDDeco_Cxxx）与
    //    定义表图标名（Icon/ItemIDdeco_Cxxx）重复。cat19/12 的具体资源路径 desc 保留。
    //    例外：图标直接读 desc 的分类（cat 9/21/22/23/33，见 DescIconCategories）
    //    desc 必须保留，清掉会让高级票/双倍卡/套装图标回落 Set_defaulticon。
    // 原始英文表仍由 LoadBaseItems 提供（BuildBlock 往返基准用它）。
    //
    // Fish PopTag2010 目录对齐：基础款水泡定义名 Item/Bomb 与无图标的隐藏样式
    // 只保留定义（已购副本可用），不进商城目录；水泡按 param 去重。
    private static readonly HashSet<int> HiddenBubbleStyles = new()
    {
        6, 89, 90, 91, 92, 93, 94, 95, 96,
        97, 99, 100, 107, 108, 109, 110, 121, 122, 126, 134,
    };

    // 本体资源在英文版客户端（fx/CharTE/EmoTE）不存在的可预览物品，只保留定义、
    // 不进商城目录（与隐藏水泡样式同一处理）：图标虽在，点击预览时客户端按
    // skin/target/param 拼出的本体记录查不到（CA.exe 0x00458AEB / 0x0046A19A
    // 加载失败直接返回），表现为预览变灰、人物穿不上。2026-12-17 全量静态核对
    // 12054 行目录得出：CharDeco 12 件（图标 Icon/CharDeco_*icon 在，本体
    // CharDeco/CharDeco_* 或 CharDecoAdj/CharDecoAdj_*LeftLayerStatic 不在）、
    // 纸娃娃 1 件（979033001 目录 desc 写 A29_30_3001，但客户端按 skin=29 的
    // BomberAttr 组号只会拼 A19_30_3001，英文版无此记录）、表情 7-555 共 27 件
    // （Icon/Emotion_H555Icon 与 Character/C{当前角色}-EmotionH555 均不在，
    // 图标回落 Shop/EmotSpecial、预览无本体）。幻影 MotionBlur 6 件走残影
    // 分支不查 CharDeco 本体，不在此列。
    private static readonly HashSet<int> MissingBodyItemIds = new()
    {
        900000207, 900000247, 900000296, 900000310, 900000317,
        900300081, 900300085, 900600075, 900600108, 900600170,
        900603093, 900603141, 979033001,
        985000083, 985010083, 985020083, 985030083, 985040083,
        985050083, 985060083, 985070083, 985080083, 985090083,
        985100083, 985110083, 985120083, 985130083, 985140083,
        985150083, 985160083, 985170083, 985180083, 985190083,
        985240083, 985250083, 985260083, 985270083, 985280083,
        985290083, 985310083,
    };

    // 商城图标直接读目录 desc 的分类（CA.exe 0x00661BE6：cat 9/17 与套装
    // 21~26 走 desc 分支；cat 33 定义图标为空串时回落 desc），desc 精简时
    // 必须保留，否则图标回落 Icon/Set_defaulticon（高级票/双倍卡显示套装图）。
    private static readonly HashSet<int> DescIconCategories = new()
    {
        ItemCategory.PremiumTicket,
        ItemCategory.ShopSet21,
        ItemCategory.ShopSet22,
        ItemCategory.ShopSet23,
        ItemCategory.DoubleCard,
    };

    /// <summary>当前生效目录的在售条目（无覆盖时与基础目录一致）。</summary>
    public static IReadOnlyList<ShopItemEntry> DefaultItems => Current.Items;

    private static IReadOnlyList<ShopItemEntry> LoadDefaultItems()
    {
        var seenBubbleParams = new HashSet<int>();
        var filtered = LoadBaseItems()
            .Where(item =>
            {
                // 本体资源不存在的可预览物品不进目录（见 MissingBodyItemIds）。
                if (MissingBodyItemIds.Contains(item.ItemId))
                {
                    return false;
                }

                if (item.Category != ItemCategory.Bomb)
                {
                    return true;
                }

                var def = ItemDefCatalog.Find(item.ItemId);
                if (def is null)
                {
                    return true;
                }

                return def.Name != "Item/Bomb" &&
                       !HiddenBubbleStyles.Contains(def.Param) &&
                       seenBubbleParams.Add(def.Param);
            })
            .Select(item => item with
            {
                Name = LocalChineseNames.Item(item.Name, item.Desc, item.Category, item.ItemId),
                // 图标靠 desc 的分类（DescIconCategories）保留 desc；其余通用名
                // desc 精简清空，图标由 op 60 定义表 skin/target/param 定位。
                Desc = !DescIconCategories.Contains(item.Category) &&
                       (item.Category == ItemCategory.CharacterModel ||
                        item.Category == ItemCategory.IdDeco ||
                        item.Desc.StartsWith("Item/", StringComparison.Ordinal) ||
                        item.Desc == "Icon/Set_defaulticon")
                    ? ""
                    : item.Desc,
            })
            .OrderBy(item => item.Category)
            .ThenBy(item => item.Name, StringComparer.Ordinal)
            .ThenBy(item => item.Desc, StringComparer.Ordinal)
            .ThenBy(item => item.ItemId)
            .ToList();

        var result = new List<ShopItemEntry>(filtered.Count);
        for (var index = 0; index < filtered.Count; index++)
        {
            var item = filtered[index];
            var renumbered = item with { ProdId = index + 1 };
            renumbered.OrigProdId = item.ProdId;
            result.Add(renumbered);
        }

        return result.AsReadOnly();
    }

    // 按下发顺序号查在售商品（购买请求 op 267 带的就是这个号；下架项查不到，购买被拒绝）。
    public static ShopItemEntry? FindByProdId(int prodId) =>
        Current.ByProdId.TryGetValue(prodId, out var entry) ? entry : null;

    // 按数据源原始 prod_id 查在售商品（套装表/内部逻辑用；下架项查不到）。
    public static ShopItemEntry? FindByOrigProdId(int origProdId) =>
        Current.ByOrigProdId.TryGetValue(origProdId, out var entry) ? entry : null;

    // 原始 prod_id → 稳定下发顺序号（套装映射 op 66 翻译用，下架留空号编号不变）；未知号原样返回。
    public static int WireProdId(int origProdId) =>
        Current.AllByOrigProdId.TryGetValue(origProdId, out var entry) ? entry.ProdId : origProdId;

    public static int Adler32Zero(byte[] data, int offset, int length) =>
        Adler32.ComputeZero(data.AsSpan(offset, length));

    public static byte[] CacheBlock => Current.CacheBlock;

    public static int CatalogHash => Current.CatalogHash;

    public static int PlainHash => Current.PlainHash;

    public static byte[] CachedBlob => Current.CachedBlob;
}
