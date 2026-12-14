using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using BnbEmu.Server.Packets.Battle;

namespace BnbEmu.Server.Data;

// 局内「飞机空投道具」权重表
//
// 真端 CGameSession::SendAirplaneItemProb(FxServer.exe.c:36914) 在发 S→C op 175 时
// 现场 fopen("iteminfo.txt") 读这份文件：两个列表，各以「条目数」开头，条目是
// 道具名 权重 空格分隔；道具名经 CItemAttr::GetItemidx(CA.exe sub_65E897) 解析成
// ItemAttr 记录下标。列表一 = 飞机空投池，列表二 = 任务图/卡丁车图池
// (m_MissionInfo[0] == 1 时改用列表二)。文件缺失时整包都不发。
//
// 本项目把同一份数据搬进 data/data/airdrop_items.json（原 src/main/resources/data/airdrop_items.json，
// 目标布局下位于 data/ 之下），取舍：
// - 两个列表都解析，但只有 airplane 上线：EN 客户端的列表二不在封包里，而是客户端
//   CItemAttr+0x72764 那份本地列表(sub_65E286 里 rand()%100 < 任务图百分比 时才走它)，
//   服务端无法填充，见 Packets.Battle.DynamicItemTable 的说明；
// - 解析不到的名字(真端会写 -1，客户端 sub_6789E1 判定非法后跳过)在这里丢弃并告警，
//   同时池子权重合计会掉出 100，启动日志能立刻看出问题；
// - 缺字段 / schema 不符 / 权重越界一律 fail-fast（数据文件是唯一事实源，不静默降级）。
//
// ⚠️ 权重是重复次数：客户端 S2C_Op175_SetDynamicItemTable
// (CA.exe 0x0054D0A6) 把每条按权重展开成 100 槽的池子 CItemMan+0x26484
// (sub_65E879 拷 400B)，飞机每投一件就从池子里 rand()%100 抽一件。所以每个列表的
// 权重各自加满 100 才能覆盖整个池子，缺的槽位是 -1(抽到就中止本次空投)。
//
// 惰性加载的静态只读目录：Lazy<T> 线程安全、只解析一次；加载失败异常被缓存重复抛出。
public static class AirplaneItemTable
{
    // 原 src/main/resources/data/airdrop_items.json → 目标 data/data/airdrop_items.json。
    private const string SourcePath = "data/data/airdrop_items.json";
    private const string Schema = "bnbemu/airdrop_items@1";

    // 两个列表在 JSON（以及真端文件）里的顺序：0 = 飞机空投，1 = 任务图（列表二）。
    private static readonly string[] ListKeys = { "airplane", "mission" };

    // 权重按 E1 上线，且客户端池子只有 100 槽。
    private const int MaxWeight = 255;
    private const int PoolSlots = 100;

    private static readonly Lazy<IReadOnlyList<IReadOnlyList<AirplaneItemWeight>>> ParsedLazy =
        new(Load);

    // 列表一：飞机空投池（S→C op 175 实际下发的就是它）。
    public static IReadOnlyList<AirplaneItemWeight> AirplaneDrops =>
        ParsedLazy.Value.Count > 0 ? ParsedLazy.Value[0] : Array.Empty<AirplaneItemWeight>();

    // 列表二：任务图池（客户端本地列表，本项目不下发，仅留档对照）。
    public static IReadOnlyList<AirplaneItemWeight> MissionDrops =>
        ParsedLazy.Value.Count > 1 ? ParsedLazy.Value[1] : Array.Empty<AirplaneItemWeight>();

    // 解析整份 JSON，返回 [airplane, mission] 两个列表（顺序即 ListKeys）。
    //
    // fail-fast：schema 不符 / 缺数组 / 条目缺字段 / 权重越界都直接抛异常；
    // 只有「道具名解析不到」是告警 + 丢弃（对齐真端下发 -1、客户端跳过的语义）。
    // 原版用 kaml 解析（JSON 是 YAML 子集）；.NET 版用 System.Text.Json，只接受 JSON 文本，
    // 数据文件本身即 JSON，行为等价。
    public static IReadOnlyList<IReadOnlyList<AirplaneItemWeight>> Parse(string text)
    {
        using var document = JsonDocument.Parse(text);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException("airdrop_items.json 根节点必须是 JSON 对象");
        }

        var schema = root.TryGetProperty("schema", out var schemaElement)
            ? JsonData.ScalarContent(schemaElement)
            : null;
        if (schema != Schema)
        {
            throw new InvalidOperationException(
                $"airdrop_items.json schema 不符: 期望 {Schema}, 实得 {schema}");
        }

        return ListKeys.Select(key => ParseList(root, key)).ToList().AsReadOnly();
    }

    private static IReadOnlyList<AirplaneItemWeight> ParseList(JsonElement root, string key)
    {
        if (!root.TryGetProperty(key, out var node) || node.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException($"airdrop_items.json 缺少 {key} 数组");
        }

        var result = new List<AirplaneItemWeight>();
        foreach (var item in node.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidOperationException($"airdrop_items.json {key} 条目必须是 JSON 对象");
            }

            var name = Scalar(item, key, "name");
            var weight = Int(item, key, "weight");
            if (weight is < 0 or > MaxWeight)
            {
                throw new InvalidOperationException(
                    $"airdrop_items.json {key} 条目 {name} 权重越界: {weight}");
            }

            var itemType = BattleAttrCatalog.FindItemType(name);
            if (itemType < 0)
            {
                DataLog.Warn(
                    $"[Airplane] airdrop_items.json {key} 道具名无法解析: {name} (真端会下发 -1, 客户端跳过)");
                continue;
            }

            result.Add(new AirplaneItemWeight(ItemType: itemType, Weight: weight));
        }

        return result.AsReadOnly();
    }

    private static string Scalar(JsonElement map, string listKey, string key)
    {
        if (!map.TryGetProperty(key, out var node))
        {
            throw new InvalidOperationException($"airdrop_items.json {listKey} 条目缺少字段 {key}");
        }

        return JsonData.ScalarContent(node)
               ?? throw new InvalidOperationException(
                   $"airdrop_items.json {listKey} 字段 {key} 不是标量");
    }

    private static int Int(JsonElement map, string listKey, string key)
    {
        var raw = Scalar(map, listKey, key);
        return int.TryParse(raw, out var value)
            ? value
            : throw new InvalidOperationException(
                $"airdrop_items.json {listKey} 字段 {key} 不是整数: {raw}");
    }

    private static IReadOnlyList<IReadOnlyList<AirplaneItemWeight>> Load()
    {
        var lists = Parse(DataResource.Text(SourcePath));
        for (var index = 0; index < lists.Count; index++)
        {
            var list = lists[index];
            var slots = list.Sum(entry => entry.Weight);
            var text = $"[Airplane] iteminfo {ListKeys[index]}: {list.Count} 条 (权重合计 {slots}/{PoolSlots}) " +
                       string.Join(", ", list.Select(entry => $"{entry.ItemType}x{entry.Weight}"));
            if (slots == PoolSlots)
            {
                DataLog.Info(text);
            }
            else
            {
                DataLog.Warn($"{text} —— 权重不足 100 槽, 抽到空槽会中止本次空投");
            }
        }

        return lists;
    }
}
