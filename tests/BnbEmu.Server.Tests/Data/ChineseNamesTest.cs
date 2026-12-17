using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using BnbEmu.Server.Data;
using Xunit;

namespace BnbEmu.Server.Tests.Data;

// 最小可用汉化（范围 A）的服务端回归（数据部分）：
// ACP=MS936、csysstr 中文 overlay、地图中文名、物品/商城中文名。
// 客户端 fx.idd 的 376 条字符串替换不在此测（用户在 Windows 上跑脚本）。
// 原版大厅欢迎语 op 12（ChannelsNotice 包体）一测属 Packets 层，不在此文件移植。
public class ChineseNamesTest
{
    // ACP = MS936（GBK）。测试侧直接取 936 代码页，与 Data 层 ClientTextEncoding 同源。
    private static readonly Encoding Acp = CreateAcp();

    private static Encoding CreateAcp()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(936);
    }

    // ------------------------------------------------------------------
    // ACP
    // ------------------------------------------------------------------

    [Fact]
    public void Acp是Ms936且Ascii与中文都无损往返()
    {
        // "欢迎来到泡泡堂！" 的 GBK 字节（Python gbk 编码复核）：
        // bb b6 d3 ad c0 b4 b5 bd c5 dd c5 dd cc c3 a3 a1
        var welcome = "欢迎来到泡泡堂！";
        var expected = new byte[]
        {
            0xbb, 0xb6, 0xd3, 0xad,
            0xc0, 0xb4, 0xb5, 0xbd,
            0xc5, 0xdd, 0xc5, 0xdd,
            0xcc, 0xc3, 0xa3, 0xa1,
        };
        Assert.True(expected.SequenceEqual(Acp.GetBytes(welcome)), "欢迎语须按 GBK 编码");
        Assert.True(Acp.GetString(expected) == welcome, "GBK 解码须还原");

        // ASCII 在 GBK 下逐字节相同：现有英文流程不受 ACP 切换影响。
        var ascii = "Trap and pop goobies! %s [%s] 0123456789";
        Assert.Equal(Encoding.ASCII.GetBytes(ascii), Acp.GetBytes(ascii));
        Assert.Equal(ascii, Acp.GetString(Acp.GetBytes(ascii)));
    }

    // ------------------------------------------------------------------
    // csysstr op 2
    // ------------------------------------------------------------------

    [Fact]
    public void Csysstr38条抓包Key全有中文译文且Key不变()
    {
        var captureKeys = CsysStr.CaptureEntries.Select(entry => entry.Key).ToHashSet();
        Assert.Equal(38, captureKeys.Count);
        foreach (var entry in CsysStr.Entries)
        {
            if (captureKeys.Contains(entry.Key))
            {
                Assert.True(entry.Value.Any(c => c > 0x7F), $"{entry.Key} 应已换成中文");
            }
        }

        // 抓包原表本身不动，仍是逐字节基准。
        Assert.Equal(
            "Trap and pop goobies to send them to the other team!\nSend the most goobies to win!",
            CsysStr.CaptureEntries.First(entry => entry.Key == "Wriggle").Value);
    }

    [Fact]
    public void Csysstr抽查几条译文与占位符()
    {
        var byKey = CsysStr.Entries.ToDictionary(entry => entry.Key);
        Assert.Equal(
            "困住并击破对手，将怪物送往对方阵营！\n送出怪物最多的一方获胜！",
            byKey["Wriggle"].Value);
        Assert.Equal("豪华皮蛋", byKey["Ch14"].Value);
        Assert.Equal("%s 加入了房间。\n", byKey["JoinSession"].Value);
        Assert.Equal("在线：%s", byKey["ConnectedTo"].Value);
        // %s/%d 占位符必须原样保留，客户端显示时格式化。
        Assert.Contains("%d", byKey["MasterJoinSession"].Value);
        Assert.Contains("%s", byKey["MasterJoinSession"].Value);
    }

    [Fact]
    public void Csysstr激战台词44条全有中文译文()
    {
        var ai = CsysStr.Entries
            .Where(entry => entry.Key.StartsWith("AIBattleSay_", StringComparison.Ordinal))
            .ToList();
        Assert.Equal(44, ai.Count);
        Assert.True(ai.All(entry => entry.Value.Any(c => c > 0x7F)), "激战台词应已换成中文");
        Assert.True(CsysStr.Entries.Count == 82, "38 条抓包 + 44 条台词");
        var byKey = CsysStr.Entries.ToDictionary(entry => entry.Key);
        Assert.Equal("哟！开始吧！", byKey["AIBattleSay_Prepare_0_0"].Value);
        Assert.Equal("耶！没人能打败歪仔！", byKey["AIBattleSay_AIWin_0_0"].Value);
    }

    // ------------------------------------------------------------------
    // 地图中文名 op 210
    // ------------------------------------------------------------------

    [Fact]
    public void 地图中文名抽查与全表无损()
    {
        var records = FxdynMapInfo.Records;
        var localized = FxdynMapInfo.LocalizedRecords;
        Assert.True(records.Count == localized.Count, "条数与顺序不变，只换 display");
        // 下发前已过滤客户端本地无图的真实地图（924 → 466，见 FxdynMapInfo）。
        Assert.Equal(466, records.Count);

        var byName = new Dictionary<string, FxdynRecord>();
        foreach (var record in localized)
        {
            byName[record.Name] = record;
        }

        Assert.Equal("坦克08", byName["Camp08"].Display);
        Assert.Equal("宝藏00", byName["Bula00"].Display);
        // HotRandom 在 TSV 里是“热门地图”，优先于 Map() 的“热门随机”特例。
        Assert.Equal("热门地图", byName["HotRandom"].Display);
        // 官方表未覆盖的保留图：按组名 + 数字后缀生成。
        Assert.Equal("冰川 15", byName["Ice15"].Display);
        Assert.Equal("赛车", byName["Kart"].Display);
        // 其余字段不动。
        var camp08Index = records
            .Select((record, index) => (record, index))
            .First(pair => pair.record.Name == "Camp08").index;
        Assert.Equal(records[camp08Index] with { Display = "坦克08" }, localized[camp08Index]);

        // 全表 display 非空、GBK 可编解码；本地化后的明文与英文原表不同。
        foreach (var record in localized)
        {
            Assert.False(string.IsNullOrWhiteSpace(record.Display), $"{record.Name} display 为空");
            Assert.True(record.Display == Acp.GetString(Acp.GetBytes(record.Display)),
                $"{record.Name} display 经 ACP 必须无损");
        }

        Assert.False(FxdynMapInfo.Plain.SequenceEqual(FxdynMapInfo.LocalizedPlain));
        Assert.Equal(
            records.Count,
            FxdynMapInfo.LocalizedPlain[0] | (FxdynMapInfo.LocalizedPlain[1] << 8));
    }

    // ------------------------------------------------------------------
    // 物品/商城中文名 op 60/65
    // ------------------------------------------------------------------

    [Fact]
    public void 物品定义Desc换中文且Name资源路径不动()
    {
        var items = ItemDefCatalog.DefaultItems;
        // 物品定义 7329 + 装扮克隆 2707 + 表情克隆 2268 + 勋章效果默认物品 1 = 12305。
        Assert.Equal(12305, items.Count);
        // desc 一律非空（原表 desc 为空的条目会由 LocalChineseNames 按类别兜底命名）。
        Assert.True(items.All(item => !string.IsNullOrWhiteSpace(item.Desc)), "desc 不可为空");
        // name 是资源路径，不动。
        Assert.Contains(items, item =>
            item.Name.StartsWith("Item/", StringComparison.Ordinal) || item.Name == "Dao");
        // 全部 desc 经 ACP 无损。
        foreach (var entry in items)
        {
            Assert.True(entry.Desc == Acp.GetString(Acp.GetBytes(entry.Desc)),
                $"itemId={entry.ItemId} desc 经 ACP 必须无损");
        }
    }

    [Fact]
    public void 物品中文名抽查()
    {
        var byId = new Dictionary<int, ItemDefEntry>();
        foreach (var item in ItemDefCatalog.DefaultItems)
        {
            byId[item.ItemId] = item;
        }

        // 官方译名优先于前缀规则：itemId 2000 的 "Bomb 001" → “星光灿烂”，不是“水泡 001”。
        Assert.Equal("星光灿烂", byId[2000].Desc);
        // 前缀规则：不在官方表里的 "Bomb 101" → “水泡 101”。
        Assert.Equal("水泡 101", byId[930000101].Desc);
        // 2082 进阶卡：ItemsFor 先把分类改写成 16，触发“蓝妹妹使用权”特例。
        Assert.Equal("蓝妹妹使用权", byId[2082].Desc);
        Assert.Equal(16, byId[2082].Category);
        // 角色装饰正则兜底：CharDeco A0032 → 头饰 A0032。
        Assert.Equal("头饰 A0032", byId[2051].Desc);
    }

    [Fact]
    public void 商城中文名抽查且价格数量不动()
    {
        var items = ShopCatalogData.DefaultItems;
        // 基础表商品 7079 + 装扮克隆 2707 + 表情克隆 2268 = 12054（shop_catalog.json）；
        // 下发目录再过滤 46 件隐藏水泡样式（Item/Bomb 基础款 26 + hiddenBubbleStyles 20）
        // 与 40 件本体资源不存在的可预览物品（MissingBodyItemIds，见
        // ShopCatalogData.LoadDefaultItems），实得 11968。原版测试仍写 12054，
        // 与其自身过滤逻辑不一致（基线即如此），此处按过滤意图修正期望。
        Assert.Equal(11968, items.Count);
        var byProd = new Dictionary<int, ShopItemEntry>();
        foreach (var item in items)
        {
            byProd[item.OrigProdId] = item;
        }

        // 2082 蓝妹妹进阶卡：商城名按 itemId 走官方译名；价格/数量与基础表一致。
        var baseItems = new Dictionary<int, ShopItemEntry>();
        foreach (var item in ShopCatalogData.LoadBaseItems())
        {
            baseItems[item.ProdId] = item;
        }

        foreach (var entry in items)
        {
            var baseEntry = baseItems[entry.OrigProdId];
            Assert.True(baseEntry.Price == entry.Price, $"prodId={entry.ProdId} 价格不动");
            Assert.True(baseEntry.Count == entry.Count, $"prodId={entry.ProdId} 数量不动");
            Assert.Equal(baseEntry.ItemId, entry.ItemId);
            Assert.False(string.IsNullOrWhiteSpace(entry.Name), $"prodId={entry.ProdId} 商城名不可为空");
            Assert.True(entry.Name == Acp.GetString(Acp.GetBytes(entry.Name)),
                $"prodId={entry.ProdId} 商城名经 ACP 必须无损");
        }

        // 2082 的官方中文名来自 zh-CN-official-item-names.tsv（按 itemId）；
        // 商城条目分类是 12，不触发 op 60 那条“蓝妹妹使用权”（cat 16）特例。
        Assert.Equal("七彩蝶", byProd[2082].Name);
        Assert.Equal("喇叭", byProd.Values.First(entry => entry.Name == "喇叭").Name);
    }

    [Fact]
    public void 商城名全中文且无通用兜底名()
    {
        var items = ShopCatalogData.DefaultItems;
        // 修复前 1984 条落通用兜底（装扮 1888 条变“道具 <9 位 itemId>”，套装/道具 96 条同理）。
        var generic = new Regex("^(道具|套装|角色装扮) \\d{6,}$");
        // 官方表里 3 条本身是英文造型名（Loving u / gameboy / Only you），保留。
        foreach (var entry in items)
        {
            Assert.True(
                entry.Name is "Loving u" or "gameboy" or "Only you" ||
                entry.Name.Any(c => c is >= '\u3400' and <= '\u9fff'),
                $"prodId={entry.ProdId} 商城名应含中文: {entry.Name}");
            Assert.False(generic.IsMatch(entry.Name),
                $"prodId={entry.ProdId} 商城名不应是通用兜底: {entry.Name}");
        }

        var byProd = new Dictionary<int, ShopItemEntry>();
        foreach (var item in items)
        {
            byProd[item.OrigProdId] = item;
        }

        // 克隆装扮借供体官方名（zh-CN-donor-item-names.tsv，5213 条）：
        // Ike Avatar 10-0001 借宝宝同部位官方名“别惹我”；超级蓝妹妹借蓝妹妹名（串名接受）。
        Assert.Equal("别惹我", byProd[956010001].Name);
        Assert.Equal("蓝妹妹·脸部 001", byProd[974010001].Name);
        // 表情借供体名并替换角色前缀。
        Assert.Equal("超级蓝妹妹笑哈哈1", byProd[985240000].Name);
        // 蓝妹妹（skin 10）借名后仍无供体名的生成名从 10-0038 起。
        Assert.Equal(
            "蓝妹妹装扮 10-0038",
            items.First(item => item.Category == 19 &&
                                item.Name.StartsWith("蓝妹妹装扮", StringComparison.Ordinal)).Name);
        // 套装/幻影补译抽查。
        Assert.Equal("金玉套装", items.First(item => item.Name == "金玉套装").Name);
        Assert.Equal("基础幻影", items.First(item => item.Name == "基础幻影").Name);
        Assert.Equal("段位装饰 S001", items.First(item => item.Name == "段位装饰 S001").Name);
        // Fish local_extra_items 官方名对照（zh-CN-fish-item-names.tsv，3670 条）：
        // 背景 002、 小乖装扮 10-0002 不再是生成名。
        Assert.Equal("古老的院子", byProd[910100002].Name);
        Assert.Equal("我爱纳豆", byProd[956010002].Name);
    }
}
