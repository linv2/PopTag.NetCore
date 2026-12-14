using System.Net;
using System.Text;
using System.Text.Json;
using BnbEmu.Server.Configuration;
using BnbEmu.Server.Data;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Gm;
using BnbEmu.Server.Persistence;
using BnbEmu.Server.Services;
using Xunit;

namespace BnbEmu.Server.Tests.Gm;

/// <summary>
/// 对照原 gm/GmConsoleTest.kt 逐项移植（构造注入实例替代全局单例）。
/// 物品定义经注入的假目录，避免测试依赖 data/item_def.json 资源定位；
/// 静态页经注入字节，避免依赖工作目录。另补路由/鉴权/搜索/广播等接口形状用例。
/// </summary>
// 固定已批准端口 18099 且串行执行：禁止随机端口真实监听触发网络批准卡（用户规则 2026-12-14）。
[Collection("GmConsoleSerial")]
public sealed class GmConsoleTest : IDisposable
{
    private readonly InMemoryPlayerRepository _repo = new();
    private readonly PlayerService _players;
    private readonly GmService _gm;
    private readonly GmHttpServer _server;
    private readonly List<string> _broadcasts = [];

    public GmConsoleTest()
    {
        _players = new PlayerService(_repo);
        _repo.Save(new PlayerProfile(
            userId: 20001, username: "gmtest", charName: "测试员",
            level: 5, lucci: 100,
            inventory:
            [
                new UserItemEntry(ItemId: 2008, Count: 2),
                new UserItemEntry(ItemId: 2082, Count: 1, EquipSlot: 148),
            ]));
        _gm = new GmService(
            _players,
            hooks: new GmOnlineHooks
            {
                OnlineUserIds = () => [20001],
                Rooms = () =>
                [
                    new GmRoomSummary(
                        RoomId: 75, Name: "测试房", Handle: 1, Players: 2, MaxPlayers: 8,
                        IsPlaying: false, SessionType: 0, MapId: 100, HasPassword: false),
                ],
                SyncGold = _ => true,
                SyncLevel = _ => true,
                SyncInventory = _ => true,
                BroadcastNotice = text =>
                {
                    _broadcasts.Add(text);
                    return 3;
                },
            },
            itemDefsLoader: () =>
            [
                new ItemDefEntry(ItemId: 2008, Category: 14, Name: "水泡皮肤", Desc: "测试物品"),
                new ItemDefEntry(ItemId: 2082, Category: 16, Name: "蓝妹妹进阶卡"),
                new ItemDefEntry(ItemId: 10008, Category: 15, Name: "喇叭"),
            ]);
        _server = new GmHttpServer(
            _gm,
            indexHtmlLoader: () => Encoding.UTF8.GetBytes("<html><title>泡泡堂 GM 控制台</title></html>"));
    }

    public void Dispose() => _server.Stop();

    [Fact]
    public void GoldAndItemPersist()
    {
        var dbFile = Path.Combine(
            Path.GetTempPath(), "gm-test-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            using (var sqlite = new SqlitePlayerRepository(dbFile))
            {
                var gm = new GmService(new PlayerService(sqlite));
                sqlite.Save(new PlayerProfile(
                    userId: 20002, username: "persist", charName: "落库", lucci: 1));
                gm.SetGold("persist", 88888);
                gm.GiveItem("persist", 2008, 3, "add");
                gm.SetLevel("persist", 12, 30);
            }

            using var reopened = new SqlitePlayerRepository(dbFile);
            var profile = reopened.FindByUsername("persist")!;
            Assert.Equal(88888, profile.Lucci);
            Assert.Equal(12, profile.Level);
            Assert.Equal(30, profile.Exp);
            Assert.Equal(3, profile.Inventory.First(i => i.ItemId == 2008).Count);
        }
        finally
        {
            File.Delete(dbFile);
            File.Delete(dbFile + "-wal");
            File.Delete(dbFile + "-shm");
        }
    }

    [Fact]
    public void DeleteAndClearBagKeepsEquipped()
    {
        _gm.DeleteItem("gmtest", 2008);
        Assert.False(_repo.FindByUsername("gmtest")!.HasItem(2008));
        _gm.GiveItem("gmtest", 2008, 1, "add");
        _gm.ClearBag("gmtest", keepExpansion: true);
        var profile = _repo.FindByUsername("gmtest")!;
        Assert.False(profile.HasItem(2008));
        Assert.True(profile.HasEquippedItem(2082), "清背包应保留已穿戴装备");
    }

    // 进程内回环 HTTP：VM 沙箱拦截时以 -notrait Category=loopback 排除，
    // GM 接口另由外部 curl/python 对真实服务端冒烟验证（/api/status、根页）。
    [Fact]
    [Trait("Category", "loopback")]
    public async Task ApiAuthAndGold()
    {
        Assert.True(_server.Start(new GmConfig
        {
            Enabled = true, Host = "127.0.0.1", Port = 18099 /* 固定已批准端口，禁止随机端口触发网络批准卡（用户规则 2026-12-14），本类串行执行 */, Token = "s3cret",
        }));
        var port = _server.ActualPort;
        Assert.True(port > 0);
        using var client = CreateClient();

        Assert.Equal(401, (await Request(client, port, "/api/status", null)).Status);
        Assert.Equal(401, (await Request(client, port, "/api/status", "wrong")).Status);
        Assert.Equal(200, (await Request(client, port, "/api/status", "s3cret")).Status);
        // 查询参数 token 兼容前端 fetch（与原版一致）。
        Assert.Equal(200, (await Request(client, port, "/api/status?token=s3cret", null)).Status);

        var gold = await Request(
            client, port, "/api/account/gold", "s3cret",
            """{"accountKey":"gmtest","gold":424242}""");
        Assert.Equal(200, gold.Status);
        Assert.Equal(424242, _repo.FindByUsername("gmtest")!.Lucci);
        Assert.Equal(404, (await Request(client, port, "/api/nope", "s3cret")).Status);
    }

    [Fact]
    public void PublicBindWithoutTokenRefused()
    {
        Assert.False(_server.Start(new GmConfig { Enabled = false }));
        Assert.False(_server.Start(new GmConfig
        {
            Enabled = true, Host = "0.0.0.0", Port = 18099 /* 固定已批准端口，禁止随机端口触发网络批准卡（用户规则 2026-12-14），本类串行执行 */, Token = "",
        }));
        Assert.False(_server.Running);
    }

    // 进程内回环 HTTP：VM 沙箱拦截时以 -notrait Category=loopback 排除，
    // GM 接口另由外部 curl/python 对真实服务端冒烟验证（/api/status、根页）。
    [Fact]
    [Trait("Category", "loopback")]
    public async Task RootServesIndexAndUnknownPaths404()
    {
        Assert.True(_server.Start(new GmConfig
        {
            Enabled = true, Host = "127.0.0.1", Port = 18099 /* 固定已批准端口，禁止随机端口触发网络批准卡（用户规则 2026-12-14），本类串行执行 */, Token = "",
        }));
        var port = _server.ActualPort;
        using var client = CreateClient();

        var root = await Request(client, port, "/", null);
        Assert.Equal(200, root.Status);
        Assert.Contains("泡泡堂 GM 控制台", root.Body);
        Assert.Equal(404, (await Request(client, port, "/nope", null)).Status);
        Assert.Equal(404, (await Request(client, port, "/api", null)).Status);

        // 本机无 token 时 API 直接可用，响应 JSON 形状与原版一致。
        var status = await Request(client, port, "/api/status", null);
        Assert.Equal(200, status.Status);
        using var doc = JsonDocument.Parse(status.Body);
        Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(1, doc.RootElement.GetProperty("online").GetInt32());
        Assert.Equal(1, doc.RootElement.GetProperty("rooms").GetInt32());
    }

    // 进程内回环 HTTP：VM 沙箱拦截时以 -notrait Category=loopback 排除，
    // GM 接口另由外部 curl/python 对真实服务端冒烟验证（/api/status、根页）。
    [Fact]
    [Trait("Category", "loopback")]
    public async Task ApiRoutesCoverAccountsItemsRoomsAndNotice()
    {
        Assert.True(_server.Start(new GmConfig
        {
            Enabled = true, Host = "127.0.0.1", Port = 18099 /* 固定已批准端口，禁止随机端口触发网络批准卡（用户规则 2026-12-14），本类串行执行 */, Token = "tok",
        }));
        var port = _server.ActualPort;
        using var client = CreateClient();

        var accounts = await Request(client, port, "/api/accounts", "tok");
        Assert.Equal(200, accounts.Status);
        Assert.Contains("\"gmtest\"", accounts.Body);

        var detail = await Request(client, port, "/api/account?key=gmtest", "tok");
        Assert.Equal(200, detail.Status);
        Assert.Contains("测试员", detail.Body);
        Assert.Contains("水泡皮肤", detail.Body);

        var missing = await Request(client, port, "/api/account?key=nobody", "tok");
        Assert.Equal(400, missing.Status);
        Assert.Contains("账号不存在", missing.Body);

        var items = await Request(client, port, "/api/items?q=2008", "tok");
        Assert.Equal(200, items.Status);
        Assert.Contains("\"total\":1", items.Body);

        var room = await Request(client, port, "/api/room", "tok");
        Assert.Equal(200, room.Status);
        Assert.Contains("测试房", room.Body);

        var notice = await Request(
            client, port, "/api/room/notice", "tok", """{"message":"  维护通知  "}""");
        Assert.Equal(200, notice.Status);
        Assert.Contains("\"sent\":3", notice.Body);
        Assert.Equal(["维护通知"], _broadcasts);

        var badJson = await Request(client, port, "/api/account/gold", "tok", "{oops");
        Assert.Equal(400, badJson.Status);
    }

    [Fact]
    public void ServiceValidatesInputsAndClampsValues()
    {
        Assert.Throws<ArgumentException>(() => _gm.SetGold("", 1));
        Assert.Throws<ArgumentException>(() => _gm.SetGold("nobody", 1));
        Assert.Throws<ArgumentException>(() => _gm.GiveItem("gmtest", 0, 1, "add"));
        Assert.Throws<ArgumentException>(() => _gm.BroadcastNotice("   "));

        var gold = _gm.SetGold("20001", int.MaxValue);
        Assert.Equal(PlayerProfile.MaxLucci, gold["gold"]);
        Assert.Equal(true, gold["synced"]);

        var level = _gm.SetLevel("测试员", 1000, -5);
        Assert.Equal(99, level["level"]);
        Assert.Equal(0, _repo.FindByUsername("gmtest")!.Exp);

        var search = _gm.SearchItems("", cat: 15, shopOnly: false, page: 1, size: 50);
        Assert.Equal(1, search["total"]);
    }

    private static HttpClient CreateClient() =>
        new(new HttpClientHandler { UseProxy = false })
        {
            // 本机回环请求不应超过数秒；短超时避免沙箱拦截时每例挂 100 秒。
            Timeout = TimeSpan.FromSeconds(10),
        };

    private static async Task<(int Status, string Body)> Request(
        HttpClient client, int port, string path, string? token, string? body = null)
    {
        using var request = new HttpRequestMessage(
            body is null ? HttpMethod.Get : HttpMethod.Post,
            $"http://127.0.0.1:{port}{path}");
        if (token is not null)
        {
            request.Headers.Add("X-GM-Token", token);
        }

        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        using var response = await client.SendAsync(request);
        return ((int)response.StatusCode, await response.Content.ReadAsStringAsync());
    }
}
