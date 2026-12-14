using BnbEmu.Server.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace BnbEmu.Server.Persistence;

/// <summary>用户市场上架记录。Status：1=在售，0=已下架/成交（与原版一致）。</summary>
public sealed record MarketListing(
    int Id,
    int SellerUserId,
    string SellerName,
    int ItemId,
    int Price,
    long ExpireAtMs,
    int Status = 1)
{
    /// <summary>是否在售。</summary>
    public bool Active => Status == 1;
}

/// <summary>
/// 市场上架存储接口（对照原 repository/MarketRepository.kt 的 MarketListingStore）。
/// 在原接口基础上补 <see cref="TryDeactivate"/>/<see cref="Reactivate"/>：
/// 购买/下架先以条件更新原子「抢占」上架记录，防止并发重复成交；
/// 跨存储操作（市场表 + 玩家档案）失败时可用 Reactivate 回滚抢占。
/// </summary>
public interface IMarketListingStore : IDisposable
{
    /// <summary>全部在售记录，按 id 升序。</summary>
    IReadOnlyList<MarketListing> Active();

    /// <summary>按 id 查记录（不限状态），不存在返回 null。</summary>
    MarketListing? ById(int id);

    /// <summary>新增在售记录并返回带自增 id 的记录。</summary>
    MarketListing Insert(int sellerUserId, string sellerName, int itemId, int price, long expireAtMs);

    /// <summary>下架（status 置 0）；记录不存在时为空操作（与原版一致）。</summary>
    void Deactivate(int id);

    /// <summary>原子下架：仅当记录仍在售时置 0 并返回 true，否则返回 false（已被买走/下架）。</summary>
    bool TryDeactivate(int id);

    /// <summary>恢复在售（status 0→1），供跨存储操作失败回滚；返回是否确实恢复。</summary>
    bool Reactivate(int id);

    /// <summary>改价并返回更新后记录；id 不存在抛 <see cref="KeyNotFoundException"/>（原版为非空断言崩溃）。</summary>
    MarketListing UpdatePrice(int id, int newPrice);
}

/// <summary>单测/回退用内存实现（对照原 InMemoryMarketListingStore）。</summary>
public sealed class InMemoryMarketListingStore : IMarketListingStore
{
    private readonly object _gate = new();
    private readonly Dictionary<int, MarketListing> _rows = new();
    private int _nextId = 1;

    public IReadOnlyList<MarketListing> Active()
    {
        lock (_gate)
        {
            return _rows.Values.Where(r => r.Active).OrderBy(r => r.Id).ToList();
        }
    }

    public MarketListing? ById(int id)
    {
        lock (_gate)
        {
            return _rows.TryGetValue(id, out var listing) ? listing : null;
        }
    }

    public MarketListing Insert(int sellerUserId, string sellerName, int itemId, int price, long expireAtMs)
    {
        lock (_gate)
        {
            var listing = new MarketListing(_nextId++, sellerUserId, sellerName, itemId, price, expireAtMs);
            _rows[listing.Id] = listing;
            return listing;
        }
    }

    public void Deactivate(int id) => TryDeactivate(id);

    public bool TryDeactivate(int id)
    {
        lock (_gate)
        {
            if (!_rows.TryGetValue(id, out var listing) || !listing.Active)
            {
                return false;
            }

            _rows[id] = listing with { Status = 0 };
            return true;
        }
    }

    public bool Reactivate(int id)
    {
        lock (_gate)
        {
            if (!_rows.TryGetValue(id, out var listing) || listing.Active)
            {
                return false;
            }

            _rows[id] = listing with { Status = 1 };
            return true;
        }
    }

    public MarketListing UpdatePrice(int id, int newPrice)
    {
        lock (_gate)
        {
            if (!_rows.TryGetValue(id, out var listing))
            {
                throw new KeyNotFoundException($"市场上架记录不存在：{id}");
            }

            var updated = listing with { Price = newPrice };
            _rows[id] = updated;
            return updated;
        }
    }

    /// <summary>内存实现无底层资源，释放为空操作（接口一致性）。</summary>
    public void Dispose()
    {
    }
}

/// <summary>
/// 与玩家档案同一 SQLite 库的 market_listing 表存储
/// （对照原 SqliteMarketListingStore；WAL 下多连接可共存）。
/// 表结构与原 Exposed schema 逐列兼容（旧 bnb.db 可续用），不新增约束以免拒旧档。
/// </summary>
public sealed class SqliteMarketListingStore : IMarketListingStore
{
    // 与原 MarketListingTable 逐列对照：id 自增主键（SQLite INTEGER PRIMARY KEY AUTOINCREMENT，
    // 与 Exposed autoIncrement 在 SQLite 上的建表一致）、seller_user_id 普通索引、
    // seller_name VARCHAR(64)、expire_at_ms BIGINT、status INT 默认 1；其余列 NOT NULL 无默认值。
    internal const string CreateMarketListingTableSql = """
        CREATE TABLE IF NOT EXISTS market_listing (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            seller_user_id INT NOT NULL,
            seller_name VARCHAR(64) NOT NULL,
            item_id INT NOT NULL,
            price INT NOT NULL,
            expire_at_ms BIGINT NOT NULL,
            status INT NOT NULL DEFAULT 1
        );
        """;

    private static readonly string[] MarketColumns =
        ["id", "seller_user_id", "seller_name", "item_id", "price", "expire_at_ms", "status"];

    private readonly SqliteStoreDatabase _db;
    private volatile bool _closed;

    /// <param name="dbPath">数据库文件路径（通常与玩家档案同一 bnb.db），或 ":memory:" 内存库。</param>
    /// <param name="logger">日志（可空）。</param>
    public SqliteMarketListingStore(string dbPath, ILogger<SqliteMarketListingStore>? logger = null)
    {
        _db = new SqliteStoreDatabase(
            dbPath, logger ?? NullLogger<SqliteMarketListingStore>.Instance);
        try
        {
            _db.EnsureSchema(
                "market_listing",
                CreateMarketListingTableSql,
                MarketColumns,
                [("market_listing_seller_user_id_index", false, "seller_user_id")]);
        }
        catch
        {
            _db.Dispose();
            throw;
        }
    }

    /// <summary>按应用配置构造（database.path），供组合根直接使用。</summary>
    public SqliteMarketListingStore(AppConfig config, ILogger<SqliteMarketListingStore>? logger = null)
        : this(config.Database.Path, logger)
    {
    }

    public IReadOnlyList<MarketListing> Active()
    {
        lock (_db.Gate)
        {
            ThrowIfClosed();
            using var command = _db.Connection.CreateCommand();
            command.CommandText = """
                SELECT id, seller_user_id, seller_name, item_id, price, expire_at_ms, status
                FROM market_listing WHERE status = 1 ORDER BY id;
                """;
            using var reader = command.ExecuteReader();
            var listings = new List<MarketListing>();
            while (reader.Read())
            {
                listings.Add(ReadListing(reader));
            }

            return listings;
        }
    }

    public MarketListing? ById(int id)
    {
        lock (_db.Gate)
        {
            ThrowIfClosed();
            return ByIdLocked(id);
        }
    }

    private MarketListing? ByIdLocked(int id)
    {
        using var command = _db.Connection.CreateCommand();
        command.CommandText = """
            SELECT id, seller_user_id, seller_name, item_id, price, expire_at_ms, status
            FROM market_listing WHERE id = $id;
            """;
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadListing(reader) : null;
    }

    public MarketListing Insert(int sellerUserId, string sellerName, int itemId, int price, long expireAtMs)
    {
        lock (_db.Gate)
        {
            ThrowIfClosed();
            using var transaction = _db.Connection.BeginTransaction();
            using var command = _db.Connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO market_listing (seller_user_id, seller_name, item_id, price, expire_at_ms, status)
                VALUES ($sellerUserId, $sellerName, $itemId, $price, $expireAtMs, 1);
                SELECT last_insert_rowid();
                """;
            command.Parameters.AddWithValue("$sellerUserId", sellerUserId);
            command.Parameters.AddWithValue("$sellerName", sellerName);
            command.Parameters.AddWithValue("$itemId", itemId);
            command.Parameters.AddWithValue("$price", price);
            command.Parameters.AddWithValue("$expireAtMs", expireAtMs);
            var id = Convert.ToInt32(command.ExecuteScalar());
            transaction.Commit();
            return new MarketListing(id, sellerUserId, sellerName, itemId, price, expireAtMs);
        }
    }

    public void Deactivate(int id) => TryDeactivate(id);

    public bool TryDeactivate(int id)
    {
        lock (_db.Gate)
        {
            ThrowIfClosed();
            using var command = _db.Connection.CreateCommand();
            // 条件更新即原子抢占：status 仍为 1 才置 0，影响行数 0 说明已被买走/下架。
            command.CommandText = "UPDATE market_listing SET status = 0 WHERE id = $id AND status = 1;";
            command.Parameters.AddWithValue("$id", id);
            return command.ExecuteNonQuery() == 1;
        }
    }

    public bool Reactivate(int id)
    {
        lock (_db.Gate)
        {
            ThrowIfClosed();
            using var command = _db.Connection.CreateCommand();
            command.CommandText = "UPDATE market_listing SET status = 1 WHERE id = $id AND status = 0;";
            command.Parameters.AddWithValue("$id", id);
            return command.ExecuteNonQuery() == 1;
        }
    }

    public MarketListing UpdatePrice(int id, int newPrice)
    {
        lock (_db.Gate)
        {
            ThrowIfClosed();
            using var transaction = _db.Connection.BeginTransaction();
            using var command = _db.Connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "UPDATE market_listing SET price = $price WHERE id = $id;";
            command.Parameters.AddWithValue("$price", newPrice);
            command.Parameters.AddWithValue("$id", id);
            var affected = command.ExecuteNonQuery();
            transaction.Commit();
            if (affected == 0)
            {
                throw new KeyNotFoundException($"市场上架记录不存在：{id}");
            }

            return ByIdLocked(id)!;
        }
    }

    private static MarketListing ReadListing(Microsoft.Data.Sqlite.SqliteDataReader reader) => new(
        Id: reader.GetInt32(0),
        SellerUserId: reader.GetInt32(1),
        SellerName: reader.GetString(2),
        ItemId: reader.GetInt32(3),
        Price: reader.GetInt32(4),
        ExpireAtMs: reader.GetInt64(5),
        Status: reader.GetInt32(6));

    private void ThrowIfClosed()
    {
        if (_closed)
        {
            throw new InvalidOperationException("SqliteMarketListingStore 已关闭");
        }
    }

    /// <summary>关闭底层连接（原版无 close，.NET 版补齐以便停服释放文件句柄）；幂等。</summary>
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
}
