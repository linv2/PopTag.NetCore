using BnbEmu.Server.Data;
using BnbEmu.Server.Domain;
using Xunit;

namespace BnbEmu.Server.Tests.Data;

/// <summary>
/// 物品定义目录守护测试。
/// megaphone 对话框按 (cat=15, param) 查定义、取 name 作图标记录名（客户端 0x67777B
/// 第一个匹配即返回，cat15 图标名 = name 原样）；param 即喇叭变体键 0..11。
/// 基础角色卡 itemId=1 Dao 同落 cat15，其 param 必须避开变体键，
/// 否则先匹配到 Dao、图标名 "Dao" 无资源记录，喇叭图标空白。
/// </summary>
public sealed class ItemDefCatalogTest
{
    [Fact]
    public void SpeakerVariantKeyZeroResolvesToSpeakerIcon()
    {
        var matches = ItemDefCatalog.DefaultItems
            .Where(item => item.Category == ItemCategory.Speaker && item.Param == 0)
            .ToList();

        var speaker = Assert.Single(matches);
        Assert.Equal(10008, speaker.ItemId);
        Assert.Equal("Item/ItemSpeaker", speaker.Name);
    }

    [Fact]
    public void SpeakerCategoryParamsAreUnique()
    {
        var duplicates = ItemDefCatalog.DefaultItems
            .Where(item => item.Category == ItemCategory.Speaker)
            .GroupBy(item => item.Param)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToList();

        Assert.Empty(duplicates);
    }
}
