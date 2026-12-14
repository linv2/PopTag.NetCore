using System.Collections.Concurrent;
using BnbEmu.Server.Configuration;
using BnbEmu.Server.Domain;

namespace BnbEmu.Server.Persistence;

/// <summary>
/// 内存版玩家档案仓储（对照原 repository/InMemoryPlayerRepository.kt，
/// 收编原 PassportServer.ACCOUNTS 与 PlayerWallet/Bag/Equips/Character）。
/// 预设保留抓包账号（kcworms1 / kcworm1），确保回归与抓包回放测试通过；
/// SQLite 仓储则不预设种子账号（与原版一致）。
/// 新建档案默认值经构造注入 <see cref="PlayerDefaultsConfig"/>，不再读全局 ServerConfig。
/// </summary>
public sealed class InMemoryPlayerRepository : IPlayerRepository
{
    /// <summary>新账号 userId 分配起点（与 SQLite 实现共用同一约定）。</summary>
    internal const int FirstAllocatedUserId = 10000;

    private readonly PlayerDefaultsConfig _defaults;
    private readonly ConcurrentDictionary<int, PlayerProfile> _byUserId = new();
    private readonly ConcurrentDictionary<string, PlayerProfile> _byUsername = new(StringComparer.Ordinal);
    private readonly object _createGate = new();
    private int _nextUserId = FirstAllocatedUserId;

    public InMemoryPlayerRepository(PlayerDefaultsConfig? defaults = null)
    {
        _defaults = defaults ?? new PlayerDefaultsConfig();
        SeedDefaults();
    }

    private void SeedDefaults()
    {
        Save(new PlayerProfile(userId: 7215, username: "kcworms1", charName: "ffdf"));
        Save(new PlayerProfile(userId: 7307, username: "kcworm1", charName: "kcworm1"));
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
        _byUserId[profile.UserId] = profile;
        _byUsername[profile.Username.ToLowerInvariant()] = profile;
    }

    public PlayerProfile GetOrCreateByUsername(string username)
    {
        var key = username.ToLowerInvariant();
        if (_byUsername.TryGetValue(key, out var existing))
        {
            return existing;
        }

        lock (_createGate)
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

        lock (_createGate)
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

    /// <summary>仅用于测试重置内存状态（恢复抓包种子账号与 id 分配起点）。</summary>
    public void Reset()
    {
        lock (_createGate)
        {
            _byUserId.Clear();
            _byUsername.Clear();
            _nextUserId = FirstAllocatedUserId;
            SeedDefaults();
        }
    }

    /// <summary>内存实现无底层资源，释放为空操作（接口一致性）。</summary>
    public void Dispose()
    {
    }
}
