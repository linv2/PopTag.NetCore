using System.Linq;
using BnbEmu.Server.Data;
using Xunit;

namespace BnbEmu.Server.Tests.Data;

// MapCatalog 回归测试。
//
// 期望值全部取自真端 2004 年数据包（reference/古早真端ts实现/data/FxServer.idd 里的 Map/ 条目），
// 不是拍脑袋写的常量；改动数据文件时这里必须先红一遍。
public class MapCatalogTest
{
    [Fact]
    public void 全部地图载入且头字段落在真端实测范围内()
    {
        Assert.True(MapCatalog.All.Count > 200, "resource/fx/Map 下应有图");

        foreach (var template in MapCatalog.All)
        {
            var header = template.Header;
            Assert.True(header.Version == 1000, $"{template.Name} 版本应统一为 v1000");
            Assert.True(header.MaxPlayer is >= 1 and <= 8,
                $"{template.Name} maxPlayer={header.MaxPlayer} 越界");
            Assert.True(header.MaxTeam is >= 1 and <= 8,
                $"{template.Name} maxTeam={header.MaxTeam} 越界");
            Assert.True(header.LevelLimit >= 0, $"{template.Name} levelLimit={header.LevelLimit} 为负");
            Assert.Equal($"Map/{template.Name}", template.Entry);
        }
    }

    [Fact]
    public void Bula00与真端文件逐字段一致()
    {
        var template = MapCatalog.ByName["Bula00"];
        Assert.True(template.MaxTeam == 4, "Bula00 是 4 队图");
        Assert.True(template.MaxPlayer == 8, "Bula00 人数上限 8");
        Assert.Equal(1, template.LevelLimit);
        Assert.False(template.PremiumOnly);
        Assert.Equal("Theme/Bula", template.ThemeName);
        Assert.True(template.Header.Width == 15, "真端 +12（v1000 的 arg40）在 171 张图上恒为 15");
        Assert.True(template.Header.Height == 13, "真端 +16（arg44）在 171 张图上恒为 13");
    }

    [Fact]
    public void 广场与商城占位图只有1个槽位()
    {
        Assert.Equal(1, MapCatalog.ByName["Square01"].MaxPlayer);
        Assert.Equal(1, MapCatalog.ByName["shopmap01"].MaxPlayer);
    }

    [Fact]
    public void 会员专属与锁图标记保留()
    {
        Assert.True(MapCatalog.ByName["Ocean18"].PremiumOnly);
        Assert.True(MapCatalog.ByName["Bula21"].LevelLimit == 500, "500 = 常规玩法够不到的锁图");
    }

    [Fact]
    public void MapId经Fxdynmapinfo的Flag为零序Join()
    {
        // 客户端 CDynamicMapMan 只装 flag==0 记录，其 0-based 下标就是 op 85/92 的 mapId
        // 此处不再写死 mapId→图名，直接逐条比对 records 与 refs，换表也不会失效。
        var flagZero = FxdynMapInfo.Records.Where(record => record.Flag == 0).ToList();
        var refs = MapCatalog.Refs;
        Assert.True(flagZero.Count == refs.Count, "refs 必须逐条对应 flag==0 记录");
        for (var i = 0; i < refs.Count; i++)
        {
            Assert.Equal(i, refs[i].MapId);
            Assert.True(flagZero[i].Name == refs[i].Name, $"mapId {i} 的名字须来自同一份 records");
            Assert.True(flagZero[i].SortOrder == refs[i].ThemeId, $"mapId {i} 的 themeId 即 sort_order");
        }

        // 有 .bin 的条目能 join 到同名模板；HotRandom 这类随机按钮条目没有自己的 .bin
        var withBin = refs.Where(mapRef => MapCatalog.ByName.ContainsKey(mapRef.Name)).ToList();
        Assert.True(withBin.Count > 0, "至少应有一张图能 join 到 .bin");
        foreach (var mapRef in withBin)
        {
            Assert.Equal(mapRef.Name, MapCatalog.Of(mapRef.MapId)?.Name);
        }

        Assert.Null(MapCatalog.Of(0));
        Assert.True(MapCatalog.MaxPlayerOf(0) == 8, "查不到时退回 8 槽兜底");
        Assert.Contains("HotRandom", MapCatalog.Missing);
        Assert.DoesNotContain(withBin[0].Name, MapCatalog.Missing);
    }

    [Fact]
    public void 主题取旗下最大队伍数()
    {
        Assert.Equal(4, MapCatalog.ThemeMaxTeam("Theme/Bula"));
        Assert.Equal(8, MapCatalog.ThemeMaxTeam("Theme/Cemetery"));
        Assert.Equal(0, MapCatalog.ThemeMaxTeam("Theme/NoSuchTheme"));
    }

    [Fact]
    public void 出生点排列只在该图实际存在的出生点里洗牌()
    {
        // 从当前表里找真实存在 .bin 的 4 人图 / 8 人图，不写死 mapId
        var fourId = MapCatalog.Refs.First(mapRef =>
            MapCatalog.ByName.ContainsKey(mapRef.Name) && MapCatalog.MaxPlayerOf(mapRef.MapId) == 4).MapId;
        var eightId = MapCatalog.Refs.First(mapRef =>
            MapCatalog.ByName.ContainsKey(mapRef.Name) && MapCatalog.MaxPlayerOf(mapRef.MapId) == 8).MapId;

        // 真端 spawns = min(4, 8) = 4，给 0..3 的排列
        var four = MapCatalog.SpawnPermutation(fourId);
        Assert.True(four.Length == 4, "4 人图不应发 8 个出生点编号");
        Assert.Equal(new[] { 0, 1, 2, 3 }, four.Order().ToArray());

        var eight = MapCatalog.SpawnPermutation(eightId);
        Assert.Equal(8, eight.Length);
        Assert.True(Enumerable.Range(0, 8).SequenceEqual(eight.Order()), "8 个出生点各用一次，不重不漏");

        Assert.True(MapCatalog.SpawnPermutation(MapCatalog.Refs.Count).Length == 8, "越界 mapId 退回 8 槽");
    }

    [Fact]
    public void 模板派生属性不越界()
    {
        foreach (var template in MapCatalog.All)
        {
            Assert.True(template.MaxPlayer is >= 1 and <= 8, $"{template.Name} 实际可用槽位越界");
            Assert.True(template.CanHost(1, 1), $"{template.Name} 至少能容纳 1 人 1 队");
            Assert.True(template.CanHost(template.MaxPlayer, template.MaxTeam),
                $"{template.Name} 应容得下自身上限");
            Assert.False(template.CanHost(template.MaxPlayer + 1, 1),
                $"{template.Name} 不该容下超额人数");
        }
    }

    [Fact]
    public void 客户端本地Fx下标与抓包及真机样本一致()
    {
        // op112 themeId 是客户端 fx.idd Map/* 下标。客户端 fx 已与 Fish
        // PopTag2010 对齐（Map 173→298 条）：前 67 条下标不变，抓包
        // Cemetery04=29、Factory07=49 仍成立；其后整体后移，2026-12-12
        // 真机 Village10 按 EN 下标 166 下发弹无效地图，Fish 本地应为 285。
        Assert.Equal(29, MapCatalog.ClientFxThemeId("Cemetery04"));
        Assert.Equal(49, MapCatalog.ClientFxThemeId("Factory07"));
        Assert.Equal(285, MapCatalog.ClientFxThemeId("Village10"));
        Assert.Equal(291, MapCatalog.ClientFxThemeId("Wriggle05"));
        Assert.Null(MapCatalog.ClientFxThemeId("NoSuchMap99"));
    }

    [Fact]
    public void Op210记录SortOrder即客户端Fx下标()
    {
        // 选图界面按 sort_order 查本地地图模板显示人数：扩充表 JSON 里写的是
        // 扩充集下标，下发前必须修正为客户端 fx 下标，否则人数全错
        // （2026-12-13 真机反馈，如 Factory07 应 49 而非 148、Village10 应 285 而非 705）。
        var byName = new System.Collections.Generic.Dictionary<string, FxdynRecord>();
        foreach (var record in FxdynMapInfo.Records)
        {
            byName[record.Name] = record;
        }
        Assert.Equal(22, byName["Camp08"].SortOrder);
        Assert.Equal(49, byName["Factory07"].SortOrder);
        Assert.Equal(285, byName["Village10"].SortOrder);
        foreach (var record in FxdynMapInfo.Records)
        {
            var index = MapCatalog.ClientFxThemeId(record.Name);
            if (index is null)
            {
                continue;
            }

            Assert.True(index.Value == record.SortOrder,
                $"{record.Name} 的 sort_order 应为客户端 fx 下标");
        }
    }

    [Fact]
    public void Op210只下发客户端本地有图的真实地图()
    {
        // 扩充表 924 条里 445 张真实地图（flag==0、subtype==0）不在客户端
        // fx 298 条内：留在选图列表里人数/缩略图全错，242 条 sort_order
        // 还 >=298，客户端查人数无上界检查会越界读（2026-12-13 进大厅崩
        // 与「很多地图还是错的」）。下发前过滤后剩 466 条，flag==0 共 317。
        var records = FxdynMapInfo.Records;
        Assert.Equal(466, records.Count);
        Assert.Equal(317, records.Count(record => record.Flag == 0));

        foreach (var record in records)
        {
            if (record.Subtype == 0)
            {
                Assert.True(
                    MapCatalog.ClientFxThemeId(record.Name) is not null,
                    $"{record.Name} 是真实地图但客户端本地无图，不应下发");
            }

            if (record.Flag == 0)
            {
                Assert.True(record.SortOrder < 298,
                    $"{record.Name} sort_order={record.SortOrder} 越客户端 fx 上界");
            }
        }

        // 随机/主题虚拟条目保留（客户端靠它们组随机池），但分组内一张
        // 真实图都没有的主题随机条目池子为空，必须去掉。
        var names = records.Select(record => record.Name).ToHashSet();
        foreach (var keep in new[] { "HotRandom", "WriggleRandom", "Village", "Kart", "Tomb", "MonPenRandom" })
        {
            Assert.True(names.Contains(keep), $"{keep} 应保留");
        }

        foreach (var drop in new[] { "Monster51", "Desert03", "Wriggle06", "Clover", "Mine", "Xmas", "Extra" })
        {
            Assert.False(names.Contains(drop), $"{drop} 客户端本地无图/无池，应过滤");
        }

        // 首屏顺序不变：21:22 真机样本 Patrit14 仍是 mapId=4、themeId=241。
        var patrit = MapCatalog.RefByName("Patrit14")!;
        Assert.Equal(4, patrit.MapId);
        Assert.Equal(241, patrit.ThemeId);
    }
}
