using System;
using System.Collections.Generic;
using System.Linq;
using BnbEmu.Server.Domain;
using Xunit;

namespace BnbEmu.Server.Tests.Domain;

public class CharacterRulesTest
{
    [Fact]
    public void CharacterTypeCoversAll32BomberIds()
    {
        Assert.Equal(
            Enumerable.Range(0, 32).ToHashSet(),
            Enum.GetValues<CharacterType>().Select(type => (int)type).ToHashSet());
        Assert.Equal(30, (int)CharacterType.Lodumani);
        Assert.Equal(31, (int)CharacterType.Santa);
    }

    [Fact]
    public void BomberModelNameCovers8To31InsteadOfDao()
    {
        Assert.Equal("Daltokki", CharacterRules.BomberModelName(8));
        Assert.Equal("Lucy", CharacterRules.BomberModelName(26));
        Assert.Equal("Lodumani", CharacterRules.BomberModelName(30));
        Assert.Equal("Santa", CharacterRules.BomberModelName(31));
        Assert.Equal("Dao", CharacterRules.BomberModelName(0));
        Assert.Equal("Dao", CharacterRules.BomberModelName(99));
    }

    [Fact]
    public void RoomEntryKeepsSavedSuperBomberAgainstDefaultReport()
    {
        // 真机：档案 31（超级宝宝），建房包恒报 bombers=[5]，不得洗掉
        var super31 = new PlayerProfile(userId: 1, username: "u1", charName: "c1", bomber: 31);
        Assert.Equal(31, CharacterRules.ResolveRoomEntryBomber(5, super31));
        Assert.Equal(31, CharacterRules.ResolveRoomEntryBomber(null, super31));
        var super24 = new PlayerProfile(userId: 2, username: "u2", charName: "c2", bomber: 24);
        Assert.Equal(24, CharacterRules.ResolveRoomEntryBomber(5, super24));
        // 上报本身是超级角色时按上报生效；普通档案按上报生效
        Assert.Equal(24, CharacterRules.ResolveRoomEntryBomber(24, super31));
        var normal = new PlayerProfile(userId: 3, username: "u3", charName: "c3", bomber: 0);
        Assert.Equal(5, CharacterRules.ResolveRoomEntryBomber(5, normal));
        Assert.Equal(31, CharacterRules.ResolveRoomEntryBomber(31, normal));
    }

    [Fact]
    public void RollRandomBomberOnlyYieldsBasePoolOrHidden()
    {
        // 种子与 Kotlin 版同为 42，但两边 PRNG 算法不同，只断言取值域与隐藏角色可达，
        // 不要求抽样序列逐项一致。
        var rng = new Random(42);
        var seen = Enumerable.Range(0, 20000)
            .Select(_ => CharacterRules.RollRandomBomber(rng))
            .ToHashSet();
        Assert.True(seen.All(id => id is >= 0 and <= 7 || id == 30 || id == 31),
            $"seen=[{string.Join(",", seen.Order())}]");
        Assert.True(seen.Contains(30) && seen.Contains(31),
            $"20000 次应抽中隐藏角色 seen=[{string.Join(",", seen.Order())}]");
    }
}
