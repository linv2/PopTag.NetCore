using BnbEmu.Server.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace BnbEmu.Server.Persistence;

/// <summary>
/// 商城物品 GM 覆盖记录：只存被 GM 改过的商品与字段，未改字段为 null（回落基础目录）。
/// 键用数据源原始 prod_id（orig_prod_id，稳定不变），不用下发顺序号
/// （排序/上下架会让顺序号留空号，见 ShopCatalogData 快照说明）。
/// Price1 为购买扣款价，Price2 为疑似客户端展示字段，GM 改价时两者同步写。
/// Listed=false 表示下架：不进下发目录、购买请求拒绝，但保留稳定编号留空号。
/// </summary>
public sealed record ShopItemOverride(
    int OrigProdId,
    int? Price1,
    int? Price2,
    bool? Listed,
    long UpdatedAtMs)
{
    /// <summary>是否与基础目录完全一致（无任何覆盖字段，应删行而非存空覆盖）。</summary>
    public bool IsEmpty => Price1 is null && Price2 is null && Listed is null;
}

/// <summary>
/// 商城覆盖层存储接口：GM 改价/上下架的持久化落点。
/// 基础目录 data/data/shop_catalog.json 永不被 GM 改写，覆盖层叠加其上，
/// 旧 bnb.db 续用、回滚旧版服务端时新表被忽略（商城恢复基础目录，不坏档）。
/// </summary>
public interface IShopOverrideStore : IDisposable
{
    /// <summary>全部覆盖记录（按 orig_prod_id 索引）。</summary>
    IReadOnlyDictionary<int, ShopItemOverride> LoadAll();

    /// <summary>写入/更新一条覆盖（空覆盖等价于删除该行）。</summary>
    void Upsert(ShopItemOverride itemOverride);

    /// <summary>批量写入覆盖（单事务，GM 批量操作用）。</summary>
    void UpsertMany(IReadOnlyCollection<ShopItemOverride> overrides);

    /// <summary>删除一条覆盖（恢复默认）；不存在为空操作。</summary>
    void Delete(int origProdId);

    /// <summary>批量删除覆盖（单事务）；空集合为空操作。</summary>
    void DeleteMany(IReadOnlyCollection<int> origProdIds);

    /// <summary>清空全部覆盖（全部恢复默认）。</summary>
    void Clear();
}

/// <summary>单测/回退用内存实现。</summary>
public sealed class InMemoryShopOverrideStore : IShopOverrideStore
{
    private readonly object _gate = new();
    private readonly Dictionary<int, ShopItemOverride> _rows = new();

    public IReadOnlyDictionary<int, ShopItemOverride> LoadAll()
    {
        lock (_gate)
        {
            return new Dictionary<int, ShopItemOverride>(_rows);
        }
    }

    public void Upsert(ShopItemOverride itemOverride)
    {
        lock (_gate)
        {
            if (itemOverride.IsEmpty)
            {
                _rows.Remove(itemOverride.OrigProdId);
            }
            else
            {
                _rows[itemOverride.OrigProdId] = itemOverride;
            }
        }
    }

    public void UpsertMany(IReadOnlyCollection<ShopItemOverride> overrides)
    {
        lock (_gate)
        {
            foreach (var itemOverride in overrides)
            {
                if (itemOverride.IsEmpty)
                {
                    _rows.Remove(itemOverride.OrigProdId);
                }
                else
                {
                    _rows[itemOverride.OrigProdId] = itemOverride;
                }
            }
        }
    }

    public void Delete(int origProdId)
    {
        lock (_gate)
        {
            _rows.Remove(origProdId);
        }
    }

    public void DeleteMany(IReadOnlyCollection<int> origProdIds)
    {
        lock (_gate)
        {
            foreach (var origProdId in origProdIds)
            {
                _rows.Remove(origProdId);
            }
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _rows.Clear();
        }
    }

    public void Dispose()
    {
    }
}

/// <summary>
/// 与玩家档案同一 SQLite 库的 shop_item_overrides 表存储。
/// 新表 CREATE TABLE IF NOT EXISTS，旧 bnb.db 直接续用，玩家存档不受影响；
/// 价格列带非负 CHECK、listed 只允许 0/1/NULL，防异常写入污染目录。
/// </summary>
public sealed class SqliteShopOverrideStore : IShopOverrideStore
{
    internal const string CreateShopItemOverridesTableSql = """
        CREATE TABLE IF NOT EXISTS shop_item_overrides (
            orig_prod_id INT NOT NULL PRIMARY KEY,
            price1 INT NULL CHECK (price1 IS NULL OR price1 >= 0),
            price2 INT NULL CHECK (price2 IS NULL OR price2 >= 0),
            listed INT NULL CHECK (listed IS NULL OR listed IN (0, 1)),
            updated_at_ms BIGINT NOT NULL
        );
        """;

    private static readonly string[] OverrideColumns =
        ["orig_prod_id", "price1", "price2", "listed", "updated_at_ms"];

    private readonly SqliteStoreDatabase _db;
    private volatile bool _closed;

    /// <param name="dbPath">数据库文件路径（通常与玩家档案同一 bnb.db），或 ":memory:" 内存库。</param>
    /// <param name="logger">日志（可空）。</param>
    public SqliteShopOverrideStore(string dbPath, ILogger<SqliteShopOverrideStore>? logger = null)
    {
        _db = new SqliteStoreDatabase(
            dbPath, logger ?? NullLogger<SqliteShopOverrideStore>.Instance);
        try
        {
            _db.EnsureSchema(
                "shop_item_overrides",
                CreateShopItemOverridesTableSql,
                OverrideColumns,
                []);
        }
        catch
        {
            _db.Dispose();
            throw;
        }
    }

    /// <summary>按应用配置构造（database.path），供组合根直接使用。</summary>
    public SqliteShopOverrideStore(AppConfig config, ILogger<SqliteShopOverrideStore>? logger = null)
        : this(config.Database.Path, logger)
    {
    }

    public IReadOnlyDictionary<int, ShopItemOverride> LoadAll()
    {
        lock (_db.Gate)
        {
            ThrowIfClosed();
            using var command = _db.Connection.CreateCommand();
            command.CommandText = """
                SELECT orig_prod_id, price1, price2, listed, updated_at_ms
                FROM shop_item_overrides ORDER BY orig_prod_id;
                """;
            using var reader = command.ExecuteReader();
            var result = new Dictionary<int, ShopItemOverride>();
            while (reader.Read())
            {
                var row = new ShopItemOverride(
                    OrigProdId: reader.GetInt32(0),
                    Price1: reader.IsDBNull(1) ? null : reader.GetInt32(1),
                    Price2: reader.IsDBNull(2) ? null : reader.GetInt32(2),
                    Listed: reader.IsDBNull(3) ? null : reader.GetInt32(3) != 0,
                    UpdatedAtMs: reader.GetInt64(4));
                result[row.OrigProdId] = row;
            }

            return result;
        }
    }

    public void Upsert(ShopItemOverride itemOverride) => UpsertMany([itemOverride]);

    public void UpsertMany(IReadOnlyCollection<ShopItemOverride> overrides)
    {
        if (overrides.Count == 0)
        {
            return;
        }

        lock (_db.Gate)
        {
            ThrowIfClosed();
            using var transaction = _db.Connection.BeginTransaction();
            foreach (var itemOverride in overrides)
            {
                using var command = _db.Connection.CreateCommand();
                command.Transaction = transaction;
                if (itemOverride.IsEmpty)
                {
                    command.CommandText =
                        "DELETE FROM shop_item_overrides WHERE orig_prod_id = $id;";
                    command.Parameters.AddWithValue("$id", itemOverride.OrigProdId);
                }
                else
                {
                    command.CommandText = """
                        INSERT INTO shop_item_overrides
                            (orig_prod_id, price1, price2, listed, updated_at_ms)
                        VALUES ($id, $price1, $price2, $listed, $updatedAtMs)
                        ON CONFLICT(orig_prod_id) DO UPDATE SET
                            price1 = excluded.price1,
                            price2 = excluded.price2,
                            listed = excluded.listed,
                            updated_at_ms = excluded.updated_at_ms;
                        """;
                    command.Parameters.AddWithValue("$id", itemOverride.OrigProdId);
                    command.Parameters.AddWithValue(
                        "$price1", (object?)itemOverride.Price1 ?? DBNull.Value);
                    command.Parameters.AddWithValue(
                        "$price2", (object?)itemOverride.Price2 ?? DBNull.Value);
                    command.Parameters.AddWithValue(
                        "$listed",
                        itemOverride.Listed is null ? DBNull.Value : itemOverride.Listed.Value ? 1 : 0);
                    command.Parameters.AddWithValue("$updatedAtMs", itemOverride.UpdatedAtMs);
                }

                command.ExecuteNonQuery();
            }

            transaction.Commit();
        }
    }

    public void Delete(int origProdId) => DeleteMany([origProdId]);

    public void DeleteMany(IReadOnlyCollection<int> origProdIds)
    {
        if (origProdIds.Count == 0)
        {
            return;
        }

        lock (_db.Gate)
        {
            ThrowIfClosed();
            using var transaction = _db.Connection.BeginTransaction();
            foreach (var origProdId in origProdIds)
            {
                using var command = _db.Connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText =
                    "DELETE FROM shop_item_overrides WHERE orig_prod_id = $id;";
                command.Parameters.AddWithValue("$id", origProdId);
                command.ExecuteNonQuery();
            }

            transaction.Commit();
        }
    }

    public void Clear()
    {
        lock (_db.Gate)
        {
            ThrowIfClosed();
            using var command = _db.Connection.CreateCommand();
            command.CommandText = "DELETE FROM shop_item_overrides;";
            command.ExecuteNonQuery();
        }
    }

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

    private void ThrowIfClosed()
    {
        if (_closed)
        {
            throw new ObjectDisposedException(nameof(SqliteShopOverrideStore));
        }
    }
}
