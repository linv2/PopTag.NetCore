using BnbEmu.Server.Domain;

namespace BnbEmu.Server.Persistence;

/// <summary>
/// 玩家档案仓储接口（对照原 repository/PlayerRepository.kt）。
/// 实现须保证同一 userId 在进程内返回同一 <see cref="PlayerProfile"/> 实例（Identity Map），
/// 跨连线共享同一份档案；落库时机由调用方经 <see cref="Save"/> 显式触发，与原版一致。
/// </summary>
public interface IPlayerRepository : IDisposable
{
    /// <summary>按 userId 查档案，不存在返回 null（不建行）。</summary>
    PlayerProfile? FindByUserId(int userId);

    /// <summary>按用户名查档案（不区分大小写），不存在返回 null（不建行）。</summary>
    PlayerProfile? FindByUsername(string username);

    /// <summary>按角色名查档案（不区分大小写），不存在返回 null（不建行）。</summary>
    PlayerProfile? FindByCharName(string charName);

    /// <summary>全部档案快照，按 userId 升序（GM 控制台账号列表用）。</summary>
    IReadOnlyList<PlayerProfile> ListAll();

    /// <summary>保存档案（新增或整行更新）；SQLite 实现为即时落盘（Write-Through）。</summary>
    void Save(PlayerProfile profile);

    /// <summary>按用户名取档案，不存在则按配置默认值新建并落库，userId 自 10000 起单调分配。</summary>
    PlayerProfile GetOrCreateByUsername(string username);

    /// <summary>按 userId 取档案，不存在则以 user_{userId} 为用户名新建并落库。</summary>
    PlayerProfile GetOrCreateByUserId(int userId, string defaultCharName = "Player");

    /// <summary>将挂起的持久化变更刷盘（内存实现为空操作，SQLite 实现做 WAL checkpoint）。</summary>
    void Flush()
    {
    }
}
