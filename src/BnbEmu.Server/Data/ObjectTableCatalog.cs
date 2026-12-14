using System;
using System.Collections.Generic;
using System.Text;

namespace BnbEmu.Server.Data;

// 客户端对象名索引表（resource/fx/ObjectTable/ObjectTable.bin）。
//
// 地图 .bin 中的 blockTileId / groundTileId 均是本表的 0-based 下标，
// 用于将整数 ID 解析为对象名（如 "Tile00_Box/BoxGray"、"Tile00_Passable/Herb00"），
// 进而查 TileInfoCatalog 获取真实方块语义。
//
// 惰性加载的静态只读目录：Lazy<T> 线程安全、只解析一次；加载失败异常被缓存重复抛出。
public static class ObjectTableCatalog
{
    // 原路径语义不变：resource/fx/* 在目标布局下仍位于目标根 resource/fx/*。
    private const string Path = "resource/fx/ObjectTable/ObjectTable.bin";

    private static readonly Lazy<IReadOnlyList<string>> NamesLazy = new(Load);

    public static IReadOnlyList<string> Names => NamesLazy.Value;

    public static string? NameOf(int objectId) =>
        objectId >= 0 && objectId < Names.Count ? Names[objectId] : null;

    // 布局：[i32 count] + count × [i32 strLen][ISO-8859-1 名字][i32 resource offset]，
    // offset -1 表示分类文件夹条目。截断一律抛异常（数据文件损坏必须立刻暴露）。
    public static IReadOnlyList<string> Parse(byte[] data)
    {
        var reader = new MapBinReader(data);
        var count = reader.ReadInt32();
        if (count < 0)
        {
            throw new ArgumentException($"ObjectTable 条目数非法: {count}", nameof(data));
        }

        var output = new List<string>(count);
        for (var i = 0; i < count; i++)
        {
            var strLength = reader.ReadInt32();
            if (strLength < 0 || reader.Remaining < strLength + 4)
            {
                throw new ArgumentException(
                    $"ObjectTable 字符串截断: len={strLength} rem={reader.Remaining}", nameof(data));
            }

            var bytes = reader.ReadBytes(strLength);
            reader.ReadInt32(); // resource offset (-1 for category folder)
            output.Add(Encoding.Latin1.GetString(bytes));
        }

        return output.AsReadOnly();
    }

    private static IReadOnlyList<string> Load()
    {
        var result = Parse(DataResource.Bytes(Path));
        DataLog.Info($"[Map] 载入 ObjectTable {result.Count} 条对象名");
        return result;
    }
}
