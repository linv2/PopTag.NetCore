using System;
using BnbEmu.Server.Codec;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using BnbEmu.Server.Packets.Shop;

namespace BnbEmu.Server.Data;

public sealed record ShopPackageDef(
    int ProdId,
    int Category,
    string Name,
    IReadOnlyList<int> MemberProdIds,
    IReadOnlyList<int> MemberItemIds);

// 商城套装映射主数据管理器（加载 data/data/shop_packages.json，供 op 66 与购买展开复用）。
// （原 src/main/resources/data/shop_packages.json，目标布局下位于 data/ 之下。）
//
// 惰性加载的静态只读目录：Lazy<T> 线程安全、只解析一次；加载失败异常被缓存重复抛出。
// 返回的 byte[] 为缓存的同一数组，调用方不得修改。
public static class ShopPackageData
{
    private const string ShopPackagesSourcePath = "data/data/shop_packages.json";
    private const string ShopPackagesSchema = "bnbemu/shop_packages@1";
    private const int MaxEntryCount = 0xFFFF;

    private static readonly Lazy<IReadOnlyList<ShopPackageDef>> PackagesLazy =
        new(() => Parse(DataResource.Text(ShopPackagesSourcePath)));

    private static readonly Lazy<IReadOnlyDictionary<int, ShopPackageDef>> ByProdIdLazy = new(() =>
    {
        var map = new Dictionary<int, ShopPackageDef>();
        foreach (var package in Packages)
        {
            map[package.ProdId] = package;
        }

        return map;
    });

    private static readonly Lazy<IReadOnlyList<PackageMapEntry>> MapEntriesLazy = new(() =>
        // op 66 里的号必须与 op 65 目录下发的 prodId 一致：目录已重编号为顺序号，
        // 套装表存的是原始 prod_id，这里统一翻译（见 ShopCatalogData.WireProdId）。
        Packages
            .SelectMany(package => package.MemberProdIds.Select(memberProdId => new PackageMapEntry(
                PackageItemId: ShopCatalogData.WireProdId(package.ProdId),
                MemberItemId: ShopCatalogData.WireProdId(memberProdId))))
            .ToList()
            .AsReadOnly());

    private static readonly Lazy<byte[]> CacheBlockLazy = new(() => BuildBlock(MapEntries));

    private static readonly Lazy<int> PackageMapHashLazy =
        new(() => Adler32.ComputeSsdBlock(CacheBlock));

    public static IReadOnlyList<ShopPackageDef> Packages => PackagesLazy.Value;

    public static IReadOnlyList<PackageMapEntry> MapEntries => MapEntriesLazy.Value;

    // 明文 = u16 count + count × [u32 packageItemId][u32 memberItemId]，再组 SSD 块（默认压缩）。
    public static byte[] BuildBlock(IReadOnlyList<PackageMapEntry>? entries = null)
    {
        entries ??= MapEntries;
        if (entries.Count > MaxEntryCount)
        {
            throw new ArgumentException(
                $"PackageMap 条数超出 u16 上限: {entries.Count}", nameof(entries));
        }

        using var output = new MemoryStream();
        LeWriter.U16Le(output, entries.Count);
        foreach (var entry in entries)
        {
            LeWriter.U32Le(output, entry.PackageItemId);
            LeWriter.U32Le(output, entry.MemberItemId);
        }

        return SsdCodec.BuildBlock(output.ToArray());
    }

    public static byte[] CacheBlock => CacheBlockLazy.Value;

    public static int PackageMapHash => PackageMapHashLazy.Value;

    public static ShopPackageDef? FindByProdId(int prodId) =>
        ByProdIdLazy.Value.TryGetValue(prodId, out var package) ? package : null;

    public static IReadOnlyList<ShopPackageDef> Parse(string text)
    {
        using var document = JsonDocument.Parse(text);
        var root = document.RootElement;
        var schema = root.ValueKind == JsonValueKind.Object &&
                     root.TryGetProperty("schema", out var schemaElement)
            ? JsonData.ScalarContent(schemaElement)
            : null;
        if (schema != ShopPackagesSchema)
        {
            throw new InvalidOperationException(
                $"shop_packages.json schema 不符: 期望 {ShopPackagesSchema}, 实得 {schema}");
        }

        if (!root.TryGetProperty("items", out var array) || array.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("shop_packages.json 缺少 items 数组");
        }

        var packages = new List<ShopPackageDef>(array.GetArrayLength());
        var index = 0;
        foreach (var element in array.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidOperationException($"shop_packages.json items[{index}] 必须是 JSON 对象");
            }

            packages.Add(new ShopPackageDef(
                ProdId: RequiredInt(element, "prod_id", index),
                Category: RequiredInt(element, "category", index),
                Name: RequiredContent(element, "name", index),
                MemberProdIds: RequiredIntList(element, "member_prod_ids", index),
                MemberItemIds: RequiredIntList(element, "member_item_ids", index)));
            index++;
        }

        return packages.AsReadOnly();
    }

    private static int RequiredInt(JsonElement obj, string key, int index)
    {
        if (!obj.TryGetProperty(key, out var primitive) ||
            JsonData.IntOrNull(primitive) is not { } value)
        {
            throw new InvalidOperationException($"shop_packages.json items[{index}] 缺少 {key}");
        }

        return value;
    }

    // 原版取 JsonPrimitive.content：字符串取其值，数字/布尔取原文。
    private static string RequiredContent(JsonElement obj, string key, int index)
    {
        if (!obj.TryGetProperty(key, out var primitive) ||
            JsonData.ScalarContent(primitive) is not { } value)
        {
            throw new InvalidOperationException($"shop_packages.json items[{index}] 缺少 {key}");
        }

        return value;
    }

    private static IReadOnlyList<int> RequiredIntList(JsonElement obj, string key, int index)
    {
        if (!obj.TryGetProperty(key, out var array) || array.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException($"shop_packages.json items[{index}] 缺少 {key}");
        }

        var result = new List<int>(array.GetArrayLength());
        foreach (var element in array.EnumerateArray())
        {
            if (JsonData.IntOrNull(element) is not { } value)
            {
                throw new InvalidOperationException(
                    $"shop_packages.json items[{index}].{key} 含非整数");
            }

            result.Add(value);
        }

        return result.AsReadOnly();
    }
}
