using System.Collections.Concurrent;
using System.Text.Json;
using BnbEmu.Server.Configuration;
using BnbEmu.Server.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace BnbEmu.Server.Persistence;

/// <summary>
/// 基于 Microsoft.Data.Sqlite 显式 SQL 的单机玩家档案仓储
/// （对照原 repository/SqlitePlayerRepository.kt 的 Exposed 实现）。
///
/// - 表 <c>players</c> 与原 Exposed schema 逐列兼容（列名/类型/主键/唯一索引/普通索引），
///   旧 bnb.db 可直接续用；不新增 CHECK 等约束，避免旧档已有数值在更新时被拒。
/// - 标量字段存关系列，统一库存（<see cref="PlayerProfile.Inventory"/>）序列化为
///   <c>inventory_json</c>，JSON 形状与原 kotlinx.serialization 输出一致
///   （schemaVersion/items/itemId/count/equipSlot/expireAt/arg1，未知字段容忍）。
/// - 内存一级缓存（Identity Map）+ Write-Through 即时落盘，跨连线共享同一实例。
/// - 写串行化（单连接 + 锁）、WAL、busy_timeout、启动完整性检查见 <see cref="SqliteStoreDatabase"/>。
/// - 新建档案默认值经构造注入，不再读全局配置。
/// </summary>
public sealed class SqlitePlayerRepository : IPlayerRepository
{
    // 与原 PlayersTable 逐列对照：integer→INT、varchar(n)→VARCHAR(n)、long→BIGINT、
    // json→TEXT（Exposed 在 SQLite 上以 TEXT 存 JSON）、主键 user_id、
    // username_key 唯一索引、char_name 普通索引；全部 NOT NULL、无列默认值（原表亦无）。
    internal const string CreatePlayersTableSql = """
        CREATE TABLE IF NOT EXISTS players (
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
            gender INT NOT NULL DEFAULT 0,
            profile_public INT NOT NULL DEFAULT 1,
            birthday VARCHAR(64) NOT NULL DEFAULT '',
            couple_notice VARCHAR(256) NOT NULL DEFAULT '',
            couple_message VARCHAR(256) NOT NULL DEFAULT '',
            PRIMARY KEY (user_id)
        );
        """;

    private static readonly string[] PlayerColumns =
    [
        "user_id", "username", "username_key", "char_name", "level", "exp", "lucci", "cash",
        "win", "draw", "lose", "motto", "favorite", "bomber", "inventory_json", "updated_at",
        "gender", "profile_public", "birthday", "couple_notice", "couple_message",
    ];

    private readonly SqliteStoreDatabase _db;
    private readonly PlayerDefaultsConfig _defaults;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<int, PlayerProfile> _byUserId = new();
    private readonly ConcurrentDictionary<string, PlayerProfile> _byUsername = new(StringComparer.Ordinal);
    private int _nextUserId = InMemoryPlayerRepository.FirstAllocatedUserId;
    private volatile bool _closed;

    /// <param name="dbPath">数据库文件路径，或 ":memory:" 内存库；父目录不存在时自动创建。</param>
    /// <param name="defaults">新建档案默认值（缺省用配置默认值）。</param>
    /// <param name="logger">日志（可空）。</param>
    public SqlitePlayerRepository(
        string dbPath,
        PlayerDefaultsConfig? defaults = null,
        ILogger<SqlitePlayerRepository>? logger = null)
    {
        _defaults = defaults ?? new PlayerDefaultsConfig();
        _logger = logger ?? NullLogger<SqlitePlayerRepository>.Instance;
        _db = new SqliteStoreDatabase(dbPath, _logger);
        try
        {
            MigrateProfileColumns();
            _db.EnsureSchema(
                "players",
                CreatePlayersTableSql,
                PlayerColumns,
                [
                    ("players_username_key_unique", true, "username_key"),
                    ("players_char_name_index", false, "char_name"),
                ]);
            LoadAll();
        }
        catch
        {
            _db.Dispose();
            throw;
        }

        _logger.LogInformation(
            "[SqlitePlayerRepository] 已初始化存档库（{Path}），已加载 {Count} 个玩家档案",
            _db.DisplayPath, _byUserId.Count);
    }

    /// <summary>按应用配置构造（database.path + player 默认值），供组合根直接使用。</summary>
    public SqlitePlayerRepository(AppConfig config, ILogger<SqlitePlayerRepository>? logger = null)
        : this(config.Database.Path, config.Player, logger)
    {
    }

    // MyPage 资料列迁移：旧 bnb.db 无性别/公开/生日/宣言列，启动时 ALTER 补列带默认值，
    // 不动既有数据；新库由建表语句直接带列，此处查到齐全即跳过。
    private void MigrateProfileColumns()
    {
        (string Column, string Definition)[] added =
        [
            ("gender", "INT NOT NULL DEFAULT 0"),
            ("profile_public", "INT NOT NULL DEFAULT 1"),
            ("birthday", "VARCHAR(64) NOT NULL DEFAULT ''"),
            ("couple_notice", "VARCHAR(256) NOT NULL DEFAULT ''"),
            ("couple_message", "VARCHAR(256) NOT NULL DEFAULT ''"),
        ];
        lock (_db.Gate)
        {
            using var command = _db.Connection.CreateCommand();
            command.CommandText = CreatePlayersTableSql;
            command.ExecuteNonQuery();
            var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            command.CommandText = "PRAGMA table_info(players);";
            using (var reader = command.ExecuteReader())
            {
                while (reader.Read())
                {
                    existing.Add(reader.GetString(1));
                }
            }

            foreach (var (column, definition) in added)
            {
                if (existing.Contains(column))
                {
                    continue;
                }

                command.CommandText = $"ALTER TABLE players ADD COLUMN {column} {definition};";
                command.ExecuteNonQuery();
                _logger.LogInformation("[SqlitePlayerRepository] 迁移补列 players.{Column}", column);
            }
        }
    }

    private void LoadAll()
    {
        lock (_db.Gate)
        {
            using var command = _db.Connection.CreateCommand();
            command.CommandText = """
                SELECT user_id, username, char_name, level, exp, lucci, cash, win, draw, lose,
                       motto, favorite, bomber, inventory_json,
                       gender, profile_public, birthday, couple_notice, couple_message
                FROM players;
                """;
            using var reader = command.ExecuteReader();
            var maxId = InMemoryPlayerRepository.FirstAllocatedUserId - 1;
            while (reader.Read())
            {
                var profile = RowToProfile(reader);
                _byUserId[profile.UserId] = profile;
                _byUsername[profile.Username.ToLowerInvariant()] = profile;
                maxId = Math.Max(maxId, profile.UserId);
            }

            _nextUserId = Math.Max(InMemoryPlayerRepository.FirstAllocatedUserId, maxId + 1);
        }
    }

    private static PlayerProfile RowToProfile(SqliteDataReader reader)
    {
        var userId = reader.GetInt32(0);
        return new PlayerProfile(
            userId: userId,
            username: reader.GetString(1),
            charName: reader.GetString(2),
            level: reader.GetInt32(3),
            exp: reader.GetInt32(4),
            lucci: reader.GetInt32(5),
            cash: reader.GetInt32(6),
            win: reader.GetInt32(7),
            draw: reader.GetInt32(8),
            lose: reader.GetInt32(9),
            motto: reader.GetString(10),
            favorite: reader.GetString(11),
            bomber: reader.GetInt32(12),
            inventory: InventoryJson.Deserialize(reader.GetString(13), userId),
            gender: reader.GetInt32(14),
            profilePublic: reader.GetInt32(15) != 0,
            birthday: reader.GetString(16),
            coupleNotice: reader.GetString(17),
            coupleMessage: reader.GetString(18));
    }

    public PlayerProfile? FindByUserId(int userId) =>
        _byUserId.TryGetValue(userId, out var profile) ? profile : null;

    public PlayerProfile? FindByUsername(string username) =>
        _byUsername.TryGetValue(username.ToLowerInvariant(), out var profile) ? profile : null;

    public PlayerProfile? FindByCharName(string charName) =>
        _byUserId.Values.FirstOrDefault(
            p => string.Equals(p.CharName, charName, StringComparison.OrdinalIgnoreCase));

    public IReadOnlyList<PlayerProfile> ListAll() =>
        _byUserId.Values.OrderBy(p => p.UserId).ToList();

    public void Save(PlayerProfile profile)
    {
        // 先在档案锁内取一致快照（与原版 synchronized(profile) 快照语义一致），
        // 再串行写库；避免写库期间业务线程改字段导致半新半旧的行。
        ProfileSnapshot snapshot;
        lock (profile)
        {
            snapshot = new ProfileSnapshot(
                profile.UserId,
                profile.Username,
                profile.Username.ToLowerInvariant(),
                profile.CharName,
                profile.Level,
                profile.Exp,
                profile.Lucci,
                profile.Cash,
                profile.Win,
                profile.Draw,
                profile.Lose,
                profile.Motto,
                profile.Favorite,
                profile.Bomber,
                InventoryJson.Serialize(profile.Inventory),
                profile.Gender,
                profile.ProfilePublic,
                profile.Birthday,
                profile.CoupleNotice,
                profile.CoupleMessage);
        }

        lock (_db.Gate)
        {
            if (_closed)
            {
                throw new InvalidOperationException("SqlitePlayerRepository 已关闭，无法写入存档");
            }

            using var transaction = _db.Connection.BeginTransaction();
            using var command = _db.Connection.CreateCommand();
            command.Transaction = transaction;
            // 按主键 upsert（对应原 Exposed upsert(userId)）；username_key 唯一冲突时
            // 由数据库报错并回滚，不静默覆盖他人账号。
            command.CommandText = """
                INSERT INTO players (
                    user_id, username, username_key, char_name, level, exp, lucci, cash,
                    win, draw, lose, motto, favorite, bomber, inventory_json, updated_at,
                    gender, profile_public, birthday, couple_notice, couple_message)
                VALUES (
                    $userId, $username, $usernameKey, $charName, $level, $exp, $lucci, $cash,
                    $win, $draw, $lose, $motto, $favorite, $bomber, $inventoryJson, $updatedAt,
                    $gender, $profilePublic, $birthday, $coupleNotice, $coupleMessage)
                ON CONFLICT(user_id) DO UPDATE SET
                    username = excluded.username,
                    username_key = excluded.username_key,
                    char_name = excluded.char_name,
                    level = excluded.level,
                    exp = excluded.exp,
                    lucci = excluded.lucci,
                    cash = excluded.cash,
                    win = excluded.win,
                    draw = excluded.draw,
                    lose = excluded.lose,
                    motto = excluded.motto,
                    favorite = excluded.favorite,
                    bomber = excluded.bomber,
                    inventory_json = excluded.inventory_json,
                    updated_at = excluded.updated_at,
                    gender = excluded.gender,
                    profile_public = excluded.profile_public,
                    birthday = excluded.birthday,
                    couple_notice = excluded.couple_notice,
                    couple_message = excluded.couple_message;
                """;
            command.Parameters.AddWithValue("$userId", snapshot.UserId);
            command.Parameters.AddWithValue("$username", snapshot.Username);
            command.Parameters.AddWithValue("$usernameKey", snapshot.UsernameKey);
            command.Parameters.AddWithValue("$charName", snapshot.CharName);
            command.Parameters.AddWithValue("$level", snapshot.Level);
            command.Parameters.AddWithValue("$exp", snapshot.Exp);
            command.Parameters.AddWithValue("$lucci", snapshot.Lucci);
            command.Parameters.AddWithValue("$cash", snapshot.Cash);
            command.Parameters.AddWithValue("$win", snapshot.Win);
            command.Parameters.AddWithValue("$draw", snapshot.Draw);
            command.Parameters.AddWithValue("$lose", snapshot.Lose);
            command.Parameters.AddWithValue("$motto", snapshot.Motto);
            command.Parameters.AddWithValue("$favorite", snapshot.Favorite);
            command.Parameters.AddWithValue("$bomber", snapshot.Bomber);
            command.Parameters.AddWithValue("$inventoryJson", snapshot.InventoryJson);
            command.Parameters.AddWithValue("$updatedAt", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            command.Parameters.AddWithValue("$gender", snapshot.Gender);
            command.Parameters.AddWithValue("$profilePublic", snapshot.ProfilePublic ? 1 : 0);
            command.Parameters.AddWithValue("$birthday", snapshot.Birthday);
            command.Parameters.AddWithValue("$coupleNotice", snapshot.CoupleNotice);
            command.Parameters.AddWithValue("$coupleMessage", snapshot.CoupleMessage);
            command.ExecuteNonQuery();
            transaction.Commit();

            _byUserId[snapshot.UserId] = profile;
            _byUsername[snapshot.UsernameKey] = profile;
        }
    }

    public PlayerProfile GetOrCreateByUsername(string username)
    {
        var key = username.ToLowerInvariant();
        if (_byUsername.TryGetValue(key, out var existing))
        {
            return existing;
        }

        lock (_db.Gate)
        {
            if (_byUsername.TryGetValue(key, out existing))
            {
                return existing;
            }

            int id;
            do
            {
                id = _nextUserId++;
            }
            while (_byUserId.ContainsKey(id));

            var created = new PlayerProfile(
                userId: id,
                username: username,
                charName: username,
                level: _defaults.DefaultLevel,
                lucci: _defaults.DefaultLucci,
                cash: _defaults.DefaultCash);
            Save(created);
            return created;
        }
    }

    public PlayerProfile GetOrCreateByUserId(int userId, string defaultCharName = "Player")
    {
        if (_byUserId.TryGetValue(userId, out var existing))
        {
            return existing;
        }

        lock (_db.Gate)
        {
            if (_byUserId.TryGetValue(userId, out existing))
            {
                return existing;
            }

            var resolvedName = string.IsNullOrWhiteSpace(defaultCharName) ? "Player" : defaultCharName;
            var created = new PlayerProfile(
                userId: userId,
                username: $"user_{userId}",
                charName: resolvedName,
                level: _defaults.DefaultLevel,
                lucci: _defaults.DefaultLucci,
                cash: _defaults.DefaultCash);
            Save(created);
            return created;
        }
    }

    /// <summary>刷盘：WAL checkpoint（内存库/已关闭时为空操作，与原版一致）。</summary>
    public void Flush()
    {
        if (_closed)
        {
            return;
        }

        _db.Checkpoint();
    }

    /// <summary>关闭底层存储：checkpoint 后释放连接；幂等。关闭后 Save 明确报错，缓存查询仍可用（与原版一致）。</summary>
    public void Dispose()
    {
        lock (_db.Gate)
        {
            if (_closed)
            {
                return;
            }

            _closed = true;
        }

        _db.Dispose();
    }

    private sealed record ProfileSnapshot(
        int UserId,
        string Username,
        string UsernameKey,
        string CharName,
        int Level,
        int Exp,
        int Lucci,
        int Cash,
        int Win,
        int Draw,
        int Lose,
        string Motto,
        string Favorite,
        int Bomber,
        string InventoryJson,
        int Gender,
        bool ProfilePublic,
        string Birthday,
        string CoupleNotice,
        string CoupleMessage);

    /// <summary>
    /// inventory_json 编解码：形状与原 kotlinx.serialization 的 PersistedInventory 一致。
    /// 读取宽容（未知字段忽略、缺失/类型不符/null 回落默认值，对应原 ignoreUnknownKeys +
    /// coerceInputValues），但整体不是合法 JSON 对象时明确报错，不静默清空库存。
    /// </summary>
    private static class InventoryJson
    {
        public static string Serialize(IReadOnlyList<UserItemEntry> inventory)
        {
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();
                writer.WriteNumber("schemaVersion", 1);
                writer.WritePropertyName("items");
                writer.WriteStartArray();
                foreach (var entry in inventory)
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("itemId", entry.ItemId);
                    writer.WriteNumber("count", entry.Count);
                    if (entry.EquipSlot is { } equipSlot)
                    {
                        writer.WriteNumber("equipSlot", equipSlot);
                    }
                    else
                    {
                        writer.WriteNull("equipSlot");
                    }

                    if (entry.ExpireAt is { } expireAt)
                    {
                        writer.WriteNumber("expireAt", expireAt);
                    }
                    else
                    {
                        writer.WriteNull("expireAt");
                    }

                    writer.WriteNumber("arg1", entry.Arg1);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            return System.Text.Encoding.UTF8.GetString(stream.ToArray());
        }

        public static List<UserItemEntry> Deserialize(string json, int userId)
        {
            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(json);
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException(
                    $"玩家 {userId} 的 inventory_json 不是合法 JSON，存档可能已损坏：{ex.Message}", ex);
            }

            using (document)
            {
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    throw new InvalidDataException(
                        $"玩家 {userId} 的 inventory_json 根节点不是对象，存档可能已损坏。");
                }

                var items = new List<UserItemEntry>();
                if (!root.TryGetProperty("items", out var itemsElement) ||
                    itemsElement.ValueKind != JsonValueKind.Array)
                {
                    return items;
                }

                foreach (var element in itemsElement.EnumerateArray())
                {
                    if (element.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    items.Add(new UserItemEntry(
                        ItemId: ReadInt(element, "itemId", 0),
                        Count: ReadInt(element, "count", 1),
                        EquipSlot: ReadNullableInt(element, "equipSlot"),
                        ExpireAt: ReadNullableLong(element, "expireAt"),
                        Arg1: ReadInt(element, "arg1", 0)));
                }

                return items;
            }
        }

        private static int ReadInt(JsonElement obj, string name, int fallback) =>
            obj.TryGetProperty(name, out var value) &&
            value.ValueKind == JsonValueKind.Number &&
            value.TryGetInt32(out var parsed)
                ? parsed
                : fallback;

        private static int? ReadNullableInt(JsonElement obj, string name) =>
            obj.TryGetProperty(name, out var value) &&
            value.ValueKind == JsonValueKind.Number &&
            value.TryGetInt32(out var parsed)
                ? parsed
                : null;

        private static long? ReadNullableLong(JsonElement obj, string name) =>
            obj.TryGetProperty(name, out var value) &&
            value.ValueKind == JsonValueKind.Number &&
            value.TryGetInt64(out var parsed)
                ? parsed
                : null;
    }
}
