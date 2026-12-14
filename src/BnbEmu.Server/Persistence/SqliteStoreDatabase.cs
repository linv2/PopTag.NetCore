using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace BnbEmu.Server.Persistence;

/// <summary>
/// SQLite 单连接存储基座：玩家档案与市场表共用同一套连接/PRAGMA/建表/完整性检查逻辑。
///
/// 选型说明：单机单文件场景用 Microsoft.Data.Sqlite 显式 SQL，不上 ORM——
/// schema 只有两张表且必须与原 Exposed 建表逐列兼容（旧 bnb.db 可续用），
/// 手写 SQL 更易逐列 review，也避免 ORM 迁移机制擅自改表。
///
/// 并发模型：单连接 + 实例锁串行化全部读写（对应原版 synchronized(dbLock)），
/// 连接池关闭以保证 Close 后文件句柄确实释放（停服复制 bnb.db 备份、测试重开同一文件）。
/// </summary>
internal sealed class SqliteStoreDatabase : IDisposable
{
    private readonly ILogger _logger;
    private bool _disposed;

    /// <summary>串行化全部数据库访问的锁；调用方在锁内使用 <see cref="Connection"/>。</summary>
    public object Gate { get; } = new();

    /// <summary>唯一连接（仅可在持有 <see cref="Gate"/> 时使用）。</summary>
    public SqliteConnection Connection { get; }

    /// <summary>是否为 :memory: 内存库（单连接存活期间数据存在，关闭即消失）。</summary>
    public bool IsMemory { get; }

    /// <summary>解析后的数据库路径（内存库为 ":memory:"），仅用于日志与报错定位。</summary>
    public string DisplayPath { get; }

    public SqliteStoreDatabase(string dbPath, ILogger? logger = null)
    {
        _logger = logger ?? NullLogger.Instance;
        var trimmed = (dbPath ?? string.Empty).Trim();
        // 兼容原版接受的 jdbc:sqlite: 前缀写法（Config.yaml 正常只写路径）。
        if (trimmed.StartsWith("jdbc:sqlite:", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed["jdbc:sqlite:".Length..].Trim();
        }

        IsMemory = trimmed == ":memory:";
        string dataSource;
        if (IsMemory)
        {
            dataSource = ":memory:";
            DisplayPath = ":memory:";
        }
        else
        {
            if (trimmed.Length == 0)
            {
                throw new ArgumentException("数据库路径不能为空", nameof(dbPath));
            }

            var resolved = Path.GetFullPath(trimmed);
            var parent = Path.GetDirectoryName(resolved);
            if (!string.IsNullOrEmpty(parent))
            {
                Directory.CreateDirectory(parent);
            }

            dataSource = resolved;
            DisplayPath = resolved;
        }

        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = dataSource,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
            // busy_timeout 的等价物：与下方 PRAGMA 一并设置，任一生效即可。
            DefaultTimeout = 5,
        }.ToString();

        Connection = new SqliteConnection(connectionString);
        try
        {
            Connection.Open();
            ApplyPragmas();
            VerifyIntegrity();
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        {
            Connection.Dispose();
            // 损坏/不可读必须启动即明确报错，不静默吞掉后以空库继续跑（会覆盖旧档）。
            throw new InvalidDataException(
                $"SQLite 存档库打开或完整性检查失败（{DisplayPath}）：{ex.Message}。" +
                "请检查文件是否损坏，或停服后从备份恢复 bnb.db。", ex);
        }
    }

    private void ApplyPragmas()
    {
        using var command = Connection.CreateCommand();
        // busy_timeout：与另一连接（玩家/市场两仓储同库）短暂争锁时等待而非立刻报错。
        command.CommandText = "PRAGMA busy_timeout=5000;";
        command.ExecuteNonQuery();
        if (!IsMemory)
        {
            // WAL：读写不互斥、崩溃恢复快；synchronous=NORMAL 为 WAL 下的常规耐久/性能平衡，
            // 与原版 Exposed 连接的 PRAGMA 设置一致。
            command.CommandText = "PRAGMA journal_mode=WAL;";
            command.ExecuteScalar();
            command.CommandText = "PRAGMA synchronous=NORMAL;";
            command.ExecuteNonQuery();
        }

        command.CommandText = "PRAGMA foreign_keys=ON;";
        command.ExecuteNonQuery();
    }

    private void VerifyIntegrity()
    {
        using var command = Connection.CreateCommand();
        command.CommandText = "PRAGMA integrity_check;";
        var result = command.ExecuteScalar() as string;
        if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"integrity_check 结果异常：{result ?? "<null>"}");
        }

        command.CommandText = "PRAGMA foreign_key_check;";
        using var reader = command.ExecuteReader();
        if (reader.Read())
        {
            throw new InvalidDataException("foreign_key_check 发现外键违规行");
        }
    }

    /// <summary>
    /// 建表（不存在才建）并校验既有表列齐全：旧 bnb.db 已有表时不改动其结构，
    /// 只补缺失索引；列缺失说明文件不是本游戏存档或已损坏，明确报错而非带病启动。
    /// </summary>
    /// <param name="table">表名（内部常量，非外部输入）。</param>
    /// <param name="createTableSql">CREATE TABLE IF NOT EXISTS 语句。</param>
    /// <param name="expectedColumns">期望列名全集（多余列容忍，缺列报错）。</param>
    /// <param name="indexes">要确保存在的索引：(索引名, 是否唯一, 列名)。</param>
    public void EnsureSchema(
        string table,
        string createTableSql,
        IReadOnlyList<string> expectedColumns,
        IReadOnlyList<(string Name, bool Unique, string Column)> indexes)
    {
        lock (Gate)
        {
            using var command = Connection.CreateCommand();
            command.CommandText = createTableSql;
            command.ExecuteNonQuery();

            var actualColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            command.CommandText = $"PRAGMA table_info({table});";
            using (var reader = command.ExecuteReader())
            {
                while (reader.Read())
                {
                    actualColumns.Add(reader.GetString(1));
                }
            }

            var missing = expectedColumns.Where(c => !actualColumns.Contains(c)).ToList();
            if (missing.Count > 0)
            {
                throw new InvalidDataException(
                    $"存档库 {DisplayPath} 的 {table} 表缺少列 {string.Join(", ", missing)}，" +
                    "与原版 schema 不兼容，拒绝启动以免写坏旧档。");
            }

            foreach (var (name, unique, column) in indexes)
            {
                if (HasIndexOn(table, column, unique))
                {
                    continue;
                }

                using var indexCommand = Connection.CreateCommand();
                indexCommand.CommandText =
                    $"CREATE {(unique ? "UNIQUE " : string.Empty)}INDEX IF NOT EXISTS {name} ON {table}({column});";
                indexCommand.ExecuteNonQuery();
            }
        }
    }

    /// <summary>检查是否已有覆盖指定单列的索引（旧库由 Exposed 建的索引名可能不同，避免重复建）。</summary>
    private bool HasIndexOn(string table, string column, bool unique)
    {
        var indexNames = new List<(string Name, bool Unique)>();
        using (var command = Connection.CreateCommand())
        {
            command.CommandText = $"PRAGMA index_list({table});";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                // index_list 列序：seq, name, unique, origin, partial。
                indexNames.Add((reader.GetString(1), reader.GetInt64(2) != 0));
            }
        }

        foreach (var (name, isUnique) in indexNames)
        {
            if (unique && !isUnique)
            {
                continue;
            }

            using var command = Connection.CreateCommand();
            command.CommandText = $"PRAGMA index_info({name});";
            using var reader = command.ExecuteReader();
            var columns = new List<string>();
            while (reader.Read())
            {
                columns.Add(reader.GetString(2));
            }

            if (columns.Count == 1 && string.Equals(columns[0], column, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>WAL checkpoint（TRUNCATE）：把 -wal 内容并回主文件，便于停服复制备份。</summary>
    public void Checkpoint()
    {
        if (IsMemory)
        {
            return;
        }

        lock (Gate)
        {
            if (_disposed)
            {
                return;
            }

            using var command = Connection.CreateCommand();
            command.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
            command.ExecuteScalar();
        }
    }

    public void Dispose()
    {
        lock (Gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            try
            {
                if (!IsMemory)
                {
                    using var command = Connection.CreateCommand();
                    command.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
                    command.ExecuteScalar();
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[Sqlite] WAL checkpoint 失败：{Message}", ex.Message);
            }

            Connection.Dispose();
        }
    }
}
