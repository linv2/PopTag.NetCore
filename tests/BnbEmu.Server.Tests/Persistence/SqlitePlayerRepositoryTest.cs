using BnbEmu.Server.Data;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Persistence;
using BnbEmu.Server.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace BnbEmu.Server.Tests.Persistence;

/// <summary>
/// 对照原 repository/SqlitePlayerRepositoryTest.kt 逐项移植（临时目录数据库）。
/// 原版经全局 PlayerService.repository 装配，.NET 版改为构造注入实例；
/// ServerConfig.resetToDefaults 对应构造时传默认 PlayerDefaultsConfig（缺省即默认值）。
/// 另补：旧 Exposed schema 兼容、schema 逐列核对、损坏文件明确报错。
/// </summary>
public sealed class SqlitePlayerRepositoryTest : IDisposable
{
    private readonly string _tempDir =
        Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), "bnbemu-tests-" + Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_tempDir, recursive: true);
        }
        catch (IOException)
        {
            // 临时目录清理失败不影响测试结论（系统会回收 /tmp）。
        }
    }

    [Fact]
    public void StartsEmptyWithoutCaptureSeedsAndAllocatesDistinctIdsFrom10000()
    {
        var dbFile = Path.Combine(_tempDir, "nested", "save", "bnb.db");
        using var repo = new SqlitePlayerRepository(dbFile);

        Assert.True(File.Exists(dbFile));
        Assert.Null(repo.FindByUserId(7215));
        Assert.Null(repo.FindByUsername("kcworms1"));
        Assert.Null(repo.FindByUsername("kcworm1"));

        var alice = repo.GetOrCreateByUsername("Alice");
        var bob = repo.GetOrCreateByUsername("Bob");
        Assert.Equal(10000, alice.UserId);
        Assert.Equal(10001, bob.UserId);
        Assert.Same(alice, repo.FindByUsername("ALICE"));
        Assert.Same(alice, repo.FindByCharName("alice"));
        Assert.Equal(
            CharacterRules.MaridEvoCardItemId,
            alice.Equips[StarterKit.CharDecoCompositeSlot]);
    }

    [Fact]
    public void InMemoryDatabaseWorksAcrossOperations()
    {
        using var repo = new SqlitePlayerRepository(":memory:");

        Assert.Null(repo.FindByUserId(10000));
        var profile = repo.GetOrCreateByUsername("solo_player");
        Assert.Equal(10000, profile.UserId);
        Assert.NotNull(repo.FindByUserId(10000));
    }

    [Fact]
    public void PersistsProfileMutationsInventoryEquipsAndMatchSettlementAcrossRestarts()
    {
        var dbPath = Path.Combine(_tempDir, "persist.db");

        // 1. 首轮启动：注册玩家并经 PlayerService 发生充值、购买、换装、选角色与对局结算。
        int aliceId;
        int expectedLucci;
        int expectedLevel;
        int expectedExp;
        int bombItemId;
        using (var repo1 = new SqlitePlayerRepository(dbPath))
        {
            var players = new PlayerService(repo1);
            var alice = players.LoginOrRegister("Alice");
            aliceId = alice.UserId;
            players.ChargeCash(aliceId, 8000);
            var bomb655 = ShopCatalogData.FindByOrigProdId(930000655)!;
            bombItemId = bomb655.ItemId;
            var speakerBundle = ShopCatalogData.FindByOrigProdId(1000806)!;
            Assert.True(players.PurchaseCatalogItem(aliceId, bomb655).Success);
            Assert.True(players.PurchaseCatalogItem(aliceId, speakerBundle).Success);

            // 把 2082 进阶卡脱回背包，同时穿戴 Bomb 655（大类10，子槽14 → 复合槽位 10*24+14 = 254）。
            players.ApplyEquipChange(
                aliceId,
                [
                    new EquipChangeEntry(EquipSlot.Bag, CharacterRules.MaridEvoCardItemId),
                    new EquipChangeEntry(254, bomb655.ItemId),
                ]);
            players.SelectBomber(aliceId, 5);
            players.SettleMatch(
                userId: aliceId,
                won: true,
                draw: false,
                expGained: 1250,
                lucciGained: 300);

            expectedLucci = alice.Lucci;
            expectedLevel = alice.Level;
            expectedExp = alice.Exp;
            repo1.Flush();
        }

        // 2. 重开全新仓储实例，验证全量字段与背包/穿戴状态完整还原。
        using var repo2 = new SqlitePlayerRepository(dbPath);
        var reloaded = repo2.FindByUserId(aliceId)!;
        Assert.NotNull(reloaded);
        Assert.Equal("Alice", reloaded.Username);
        Assert.Equal("Alice", reloaded.CharName);
        Assert.Equal(expectedLevel, reloaded.Level);
        Assert.Equal(expectedExp, reloaded.Exp);
        Assert.Equal(expectedLucci, reloaded.Lucci);
        Assert.Equal(6000, reloaded.Cash); // 8000 - 2000
        Assert.Equal(1, reloaded.Win);
        Assert.Equal(0, reloaded.Draw);
        Assert.Equal(0, reloaded.Lose);
        Assert.Equal(5, reloaded.Bomber);

        // 穿戴与背包状态均一致。
        Assert.Equal(bombItemId, reloaded.Equips[254]);
        Assert.False(reloaded.Equips.ContainsKey(StarterKit.CharDecoCompositeSlot));
        Assert.Equal(
            1,
            reloaded.Items.Single(i => i.ItemId == CharacterRules.MaridEvoCardItemId).Count);
        Assert.Equal(6, reloaded.Items.Single(i => i.ItemId == 10008).Count);

        // 新注册玩家继续单调递增，不与已有 ID 冲突。
        var charlie = repo2.GetOrCreateByUsername("Charlie");
        Assert.NotEqual(aliceId, charlie.UserId);
        Assert.Equal(aliceId + 1, charlie.UserId);
    }

    [Fact]
    public void PersistsCustomUserItemEntryFieldsAndIgnoresUnknownJsonFieldsOnLoad()
    {
        var dbFile = Path.Combine(_tempDir, "compat.db");
        int userId;
        using (var repo1 = new SqlitePlayerRepository(dbFile))
        {
            var created = repo1.GetOrCreateByUsername("compat_user");
            userId = created.UserId;
            var profile = new PlayerProfile(
                userId: created.UserId,
                username: created.Username,
                charName: created.CharName,
                motto: "Custom Motto",
                favorite: "Dao",
                inventory:
                [
                    new UserItemEntry(
                        ItemId: 999001,
                        Count: 3,
                        EquipSlot: null,
                        ExpireAt: 1799999999000L,
                        Arg1: 42),
                ]);
            repo1.Save(profile);
        }

        // 模拟旧存档/未来扩展存档中存在未知 JSON 字段，验证未知字段容忍生效。
        using (var raw = new SqliteConnection($"Data Source={dbFile};Pooling=False"))
        {
            raw.Open();
            using var command = raw.CreateCommand();
            command.CommandText = """
                UPDATE players
                SET inventory_json = '{"schemaVersion":2,"futureHeader":true,"items":[{"itemId":999001,"count":3,"expireAt":1799999999000,"arg1":42,"unknownAttr":"kept_safe"}]}'
                WHERE user_id = $userId;
                """;
            command.Parameters.AddWithValue("$userId", userId);
            command.ExecuteNonQuery();
        }

        using var repo2 = new SqlitePlayerRepository(dbFile);
        var loaded = repo2.FindByUserId(userId)!;
        Assert.Equal("Custom Motto", loaded.Motto);
        Assert.Equal("Dao", loaded.Favorite);
        var item = loaded.Items.Single();
        Assert.Equal(999001, item.ItemId);
        Assert.Equal(3, item.Count);
        Assert.Equal(1799999999000L, item.ExpireAt);
        Assert.Equal(42, item.Arg1);
    }

    [Fact]
    public void GetOrCreateByUserIdPersistsProfileAndPlayerServiceShutdownFlushesCleanly()
    {
        var dbPath = Path.Combine(_tempDir, "bind_shutdown.db");
        int expectedLucci;
        var repo1 = new SqlitePlayerRepository(dbPath);
        var players = new PlayerService(repo1);
        var bound = players.BindConnection(8888, "GuestHero");
        Assert.Equal(8888, bound.UserId);
        Assert.Equal("GuestHero", bound.CharName);
        players.ChargeLucci(8888, 500);
        expectedLucci = bound.Lucci;
        players.Shutdown();

        using var repo2 = new SqlitePlayerRepository(dbPath);
        var reloaded = repo2.FindByUserId(8888)!;
        Assert.NotNull(reloaded);
        Assert.Equal("GuestHero", reloaded.CharName);
        Assert.Equal(expectedLucci, reloaded.Lucci);
    }

    [Fact]
    public void OpensLegacyExposedSchemaDatabaseAndContinuesUsingIt()
    {
        // 按原 Exposed PlayersTable/MarketListingTable 的建表形态手工造旧库，
        // 验证 .NET 版不改表、能读旧行、能续写（旧 bnb.db 续用）。
        var dbFile = Path.Combine(_tempDir, "legacy.db");
        using (var raw = new SqliteConnection($"Data Source={dbFile};Pooling=False"))
        {
            raw.Open();
            using var command = raw.CreateCommand();
            command.CommandText = """
                CREATE TABLE players (
                    user_id INT NOT NULL,
                    username VARCHAR(64) NOT NULL,
                    username_key VARCHAR(64) NOT NULL,
                    char_name VARCHAR(64) NOT NULL,
                    level INT NOT NULL,
                    exp INT NOT NULL,
                    lucci INT NOT NULL,
                    cash INT NOT NULL,
                    win INT NOT NULL,
                    draw INT NOT NULL,
                    lose INT NOT NULL,
                    motto VARCHAR(256) NOT NULL,
                    favorite VARCHAR(64) NOT NULL,
                    bomber INT NOT NULL,
                    inventory_json TEXT NOT NULL,
                    updated_at BIGINT NOT NULL,
                    PRIMARY KEY (user_id)
                );
                CREATE UNIQUE INDEX players_username_key_unique ON players (username_key);
                CREATE INDEX players_char_name_index ON players (char_name);
                INSERT INTO players VALUES (
                    7215, 'kcworms1', 'kcworms1', 'ffdf', 5, 0, 1234567, 0, 0, 0, 0,
                    'PopTag Forever!', 'Bazzi', 0,
                    '{"schemaVersion":1,"items":[{"itemId":2082,"count":1,"equipSlot":148,"expireAt":null,"arg1":0}]}',
                    1700000000000);
                CREATE TABLE market_listing (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    seller_user_id INT NOT NULL,
                    seller_name VARCHAR(64) NOT NULL,
                    item_id INT NOT NULL,
                    price INT NOT NULL,
                    expire_at_ms BIGINT NOT NULL,
                    status INT NOT NULL DEFAULT 1
                );
                CREATE INDEX market_listing_seller_user_id_index ON market_listing (seller_user_id);
                INSERT INTO market_listing (seller_user_id, seller_name, item_id, price, expire_at_ms, status)
                VALUES (7215, 'ffdf', 2008, 300, 1799999999000, 1);
                """;
            command.ExecuteNonQuery();
        }

        using var repo = new SqlitePlayerRepository(dbFile);
        var legacy = repo.FindByUsername("KCWORMS1")!;
        Assert.NotNull(legacy);
        Assert.Equal(7215, legacy.UserId);
        Assert.Equal(2082, legacy.Equips[148]);

        // 续写旧行与新账号分配（max user_id 7215 < 10000，仍从 10000 起）。
        legacy.Lucci = 42;
        repo.Save(legacy);
        Assert.Equal(10000, repo.GetOrCreateByUsername("newcomer").UserId);

        using var market = new SqliteMarketListingStore(dbFile);
        var listing = market.Active().Single();
        Assert.Equal(2008, listing.ItemId);
        Assert.Equal(300, listing.Price);
        Assert.True(market.TryDeactivate(listing.Id));
        Assert.Empty(market.Active());
    }

    [Fact]
    public void SchemaMatchesOriginalColumnsDefaultsAndIndexes()
    {
        var dbFile = Path.Combine(_tempDir, "schema.db");
        using (var repo = new SqlitePlayerRepository(dbFile))
        {
            repo.GetOrCreateByUsername("schema_user");
        }

        using (var market = new SqliteMarketListingStore(dbFile))
        {
            market.Insert(10000, "schema_user", 2008, 300, 1799999999000L);
        }

        using var raw = new SqliteConnection($"Data Source={dbFile};Pooling=False");
        raw.Open();

        var playerColumns = TableInfo(raw, "players");
        Assert.Equal(
            "user_id,username,username_key,char_name,level,exp,lucci,cash,win,draw,lose,"
            + "motto,favorite,bomber,inventory_json,updated_at,"
            + "gender,profile_public,birthday,couple_notice,couple_message",
            string.Join(",", playerColumns.Select(c => c.Name)));
        Assert.Equal("INT", playerColumns[0].Type);
        Assert.Equal("VARCHAR(64)", playerColumns[1].Type);
        Assert.Equal("VARCHAR(256)", playerColumns[11].Type);
        Assert.Equal("TEXT", playerColumns[14].Type);
        Assert.Equal("BIGINT", playerColumns[15].Type);
        Assert.Equal(1, playerColumns[0].PrimaryKey);
        Assert.All(playerColumns, c => Assert.Equal(1, c.NotNull));

        var marketColumns = TableInfo(raw, "market_listing");
        Assert.Equal(
            "id,seller_user_id,seller_name,item_id,price,expire_at_ms,status",
            string.Join(",", marketColumns.Select(c => c.Name)));
        Assert.Equal("INTEGER", marketColumns[0].Type);
        Assert.Equal(1, marketColumns[0].PrimaryKey);
        Assert.Equal("1", marketColumns[6].DefaultValue);

        // username_key 唯一索引确实生效：同名小写键重复插入被拒。
        using var dup = raw.CreateCommand();
        dup.CommandText = """
            INSERT INTO players SELECT 20000, 'SCHEMA_USER', 'schema_user', char_name, level, exp,
                lucci, cash, win, draw, lose, motto, favorite, bomber, inventory_json, updated_at,
                gender, profile_public, birthday, couple_notice, couple_message
            FROM players WHERE username_key = 'schema_user';
            """;
        Assert.Throws<SqliteException>(() => dup.ExecuteNonQuery());
    }

    [Fact]
    public void CorruptDatabaseFileFailsFastWithClearError()
    {
        var dbFile = Path.Combine(_tempDir, "corrupt.db");
        File.WriteAllBytes(dbFile, "this is not a sqlite database"u8.ToArray());

        var ex = Assert.Throws<InvalidDataException>(() => new SqlitePlayerRepository(dbFile));
        Assert.Contains("完整性检查失败", ex.Message);
    }

    [Fact]
    public void SaveAfterCloseThrowsAndCloseIsIdempotent()
    {
        var repo = new SqlitePlayerRepository(Path.Combine(_tempDir, "closed.db"));
        var profile = repo.GetOrCreateByUsername("closer");
        repo.Dispose();
        repo.Dispose();

        Assert.Throws<InvalidOperationException>(() => repo.Save(profile));
        // 关闭后缓存查询仍可用（与原版一致）。
        Assert.Same(profile, repo.FindByUserId(profile.UserId));
    }

    private static List<(string Name, string Type, int NotNull, string? DefaultValue, int PrimaryKey)>
        TableInfo(SqliteConnection connection, string table)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info({table});";
        using var reader = command.ExecuteReader();
        var columns = new List<(string, string, int, string?, int)>();
        while (reader.Read())
        {
            columns.Add((
                reader.GetString(1),
                reader.GetString(2),
                reader.GetInt32(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.GetInt32(5)));
        }

        return columns;
    }
}
