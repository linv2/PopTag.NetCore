using System.Linq;
using BnbEmu.Server.Data;
using Xunit;

namespace BnbEmu.Server.Tests.Data;

public class TileInfoAndMapTemplateTest
{
    [Fact]
    public void ObjectTableAndTileInfoListResolveVillage10TileCategoriesAccurately()
    {
        Assert.True(ObjectTableCatalog.Names.Count > 2000);
        Assert.True(TileInfoCatalog.ByName.Count > 2000);

        Assert.True(TileInfoCatalog.OfObjectId(307)?.Kind == TileKind.MovableBox,
            "Tile00_Box/BoxGray 应为可推箱");
        Assert.True(TileInfoCatalog.OfObjectId(308)?.Kind == TileKind.Box,
            "Tile00_Box/BoxOrange 应为普通可炸箱");
        Assert.True(TileInfoCatalog.OfObjectId(309)?.Kind == TileKind.Box,
            "Tile00_Box/BoxRed 应为普通可炸箱");
        Assert.True(TileInfoCatalog.OfObjectId(326)?.Kind == TileKind.PassableHide,
            "Tile00_Passable/Herb00 应为可穿行草丛");
        Assert.True(TileInfoCatalog.OfObjectId(329)?.Kind == TileKind.Wall,
            "Tile00_Static/HouseBlue 应为不可破坏墙");
        Assert.True(TileInfoCatalog.OfObjectId(332)?.Kind == TileKind.Wall,
            "Tile00_Static/Tree00 应为不可破坏墙");

        var village = MapCatalog.ByName["Village10"];
        Assert.Equal(village.Width * village.Height, village.InitialTiles.Count);
        var herbCells = Enumerable.Range(0, village.InitialTiles.Count)
            .Where(index => village.InitialTiles[index].Kind == TileKind.PassableHide)
            .ToList();
        Assert.True(herbCells.Count > 0, "Village10 应包含可穿行草丛");
        foreach (var index in herbCells)
        {
            var row = index / village.Width;
            var col = index % village.Width;
            Assert.False(village.IsInitiallyBlocked(row, col), $"草丛格 ({row},{col}) 必须可通行");
        }

        Assert.True(village.InitialTiles.Any(tile => tile.Kind == TileKind.MovableBox),
            "Village10 应包含可推箱");
        Assert.True(village.InitialTiles.Any(tile => tile.Kind == TileKind.Box),
            "Village10 应包含普通可炸箱");
        Assert.True(village.InitialTiles.Any(tile => tile.Kind == TileKind.Wall),
            "Village10 应包含不可破坏墙");
    }

    [Fact]
    public void BarbedWireTilesBlockWalkingButNotFlame()
    {
        // kind=3 且 Data[1] 四向进入位全 0：铁丝网/实心建筑变体
        Assert.True(TileInfoCatalog.OfName("Tile16_Passble/Line03")?.Kind == TileKind.BarbedWire,
            "军营铁丝网应为实体阻挡");
        Assert.True(TileInfoCatalog.OfName("Tile62_Passable/PoliceLine01")?.Kind == TileKind.BarbedWire,
            "PoliceLine 应为实体阻挡");
        // 对照：草丛/帐篷仍可穿行
        Assert.Equal(TileKind.PassableHide, TileInfoCatalog.OfName("Tile16_Passble/Herb01")?.Kind);
        Assert.Equal(TileKind.PassableHide, TileInfoCatalog.OfName("Tile16_Passble/ArmyTent01")?.Kind);

        foreach (var name in new[] { "Camp07", "RetroCampN04" })
        {
            var template = MapCatalog.ByName[name];
            var wireCells = Enumerable.Range(0, template.InitialTiles.Count)
                .Where(index => template.InitialTiles[index].Kind == TileKind.BarbedWire)
                .ToList();
            Assert.True(wireCells.Count > 0, $"{name} 应包含铁丝网");
            foreach (var index in wireCells)
            {
                var row = index / template.Width;
                var col = index % template.Width;
                Assert.True(template.IsInitiallyBlocked(row, col), $"{name} ({row},{col}) 铁丝网必须挡人");
                Assert.False(template.InitialTileAt(row, col).BlocksFlame,
                    $"{name} ({row},{col}) 铁丝网不得挡水柱");
            }
        }
    }

    [Fact]
    public void PinGroundTilesAreParsedFromGroundTileIdOrthogonallyToBlockLayer()
    {
        Assert.True(TileInfoCatalog.OfName("Tile16_Ground/PinGround01")?.IsPinTile == true);
        Assert.True(TileInfoCatalog.OfName("Tile62_Ground/PinTile00")?.IsPinTile == true);
        Assert.True(TileInfoCatalog.OfName("Tile62_Ground/PinTile01")?.IsPinTile == true);
        Assert.False(TileInfoCatalog.OfName("Tile16_Passble/PinTile01")?.IsPinTile == true);
        Assert.False(TileInfoCatalog.OfName("Tile16_Static/PinPillar01")?.IsPinTile == true);

        var camp01 = MapCatalog.ByName["Camp01"];
        foreach (var (row, col) in new[] { (3, 4), (3, 10), (9, 4), (9, 10) })
        {
            var tile = camp01.InitialTileAt(row, col);
            Assert.True(tile.Kind == TileKind.Empty, $"Camp01 ({row},{col}) 为可走空地");
            Assert.True(tile.IsPinTile, $"Camp01 ({row},{col}) 应识别为地面固定钉子");
            Assert.False(camp01.IsInitiallyBlocked(row, col), "钉子格不得阻挡角色通行");
        }

        // Camp15 (1,1) 是 2 血可推强力箱盖在 PinGround01 上，必须同时保留 MovableBox 与 IsPinTile
        var camp15 = MapCatalog.ByName["Camp15"];
        var camp15Cell = camp15.InitialTileAt(1, 1);
        Assert.Equal(TileKind.MovableBox, camp15Cell.Kind);
        Assert.Equal(2, camp15Cell.Durability);
        Assert.True(camp15Cell.IsPinTile);

        var retroCamp01 = MapCatalog.ByName["RetroCampN01"];
        Assert.True(retroCamp01.InitialTileAt(0, 0).IsPinTile);
        Assert.True(retroCamp01.InitialTileAt(8, 5).IsPinTile);
    }

    [Fact]
    public void MultiCellStaticBuildingsExpandUpwardAndRightwardFromBottomLeftAnchor()
    {
        // Aqua01 (row=0, col=0) 放有 Tile30_Static/Rock07 (w=2, h=1)，右侧 (0,1) 在 .bin 中为 -1
        Assert.True(MapCatalog.ByName.TryGetValue("Aqua01", out var aqua));
        Assert.Equal(TileKind.Wall, aqua!.InitialTileAt(0, 0).Kind);
        Assert.True(aqua.InitialTileAt(0, 1).Kind == TileKind.Wall,
            "2x1 静态岩石应向右展开覆盖 (0,1)");
        Assert.True(aqua.IsInitiallyBlocked(0, 1));

        // Bonus08 (row=12, col=5) 放有 Tile07_Static/Island00 (w=2, h=2)，应覆盖 (11..12, 5..6)
        Assert.True(MapCatalog.ByName.TryGetValue("Bonus08", out var bonus));
        for (var row = 11; row <= 12; row++)
        {
            for (var col = 5; col <= 6; col++)
            {
                Assert.True(bonus!.InitialTileAt(row, col).Kind == TileKind.Wall,
                    $"2x2 建筑应覆盖 ({row},{col})");
            }
        }
    }

    [Fact]
    public void AllLoadedMapsParseInitialTilesCleanlyWithoutBlockingAnySpawn()
    {
        Assert.True(MapCatalog.All.Count > 200);
        foreach (var template in MapCatalog.All)
        {
            Assert.True(template.Width * template.Height == template.InitialTiles.Count,
                $"{template.Name} initialTiles 长度不匹配");
            foreach (var spawn in template.Spawns)
            {
                Assert.True(template.ContainsCell(spawn.Col, spawn.Row),
                    $"{template.Name} 出生点 {spawn} 越界");
            }
        }
    }

    [Fact]
    public void BomberAttrAndItemAttrCatalogsParseCoreStatsAndItemCategories()
    {
        Assert.True(BattleAttrCatalog.BomberStatsByIndex.Count >= 15);
        var dao = BattleAttrCatalog.BomberStats(0);
        Assert.Equal(5, dao.InitSpeed);
        Assert.Equal(7, dao.MaxSpeed);
        Assert.Equal(1, dao.InitBomb);
        Assert.Equal(10, dao.MaxBomb);
        Assert.Equal(1, dao.InitPower);
        Assert.Equal(7, dao.MaxPower);

        Assert.Equal(143, BattleAttrCatalog.ItemSpecs.Count);
        Assert.Equal(BattleItemCategory.Bomb, BattleAttrCatalog.ItemCategory(0));
        Assert.Equal(BattleItemCategory.Power, BattleAttrCatalog.ItemCategory(1));
        Assert.Equal(BattleItemCategory.Speed, BattleAttrCatalog.ItemCategory(2));
        Assert.Equal(BattleItemCategory.Kick, BattleAttrCatalog.ItemCategory(3));
        Assert.Equal(BattleItemCategory.MaxPower, BattleAttrCatalog.ItemCategory(5));
        Assert.Equal(BattleItemCategory.Superman, BattleAttrCatalog.ItemCategory(10));
        Assert.Equal(BattleItemCategory.MaxSpeed, BattleAttrCatalog.ItemCategory(11));
    }
}
