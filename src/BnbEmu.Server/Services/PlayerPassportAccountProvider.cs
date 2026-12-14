using BnbEmu.Server.Domain;
using BnbEmu.Server.Networking;

namespace BnbEmu.Server.Services;

/// <summary>
/// passport 账号来源的 PlayerService 适配（组合根装配，替代内存兜底实现）：
/// 0x000B 登录按用户名取/建持久化档案，0x002D 按用户名查询角色，
/// 活跃档案回落 PlayerService.ActiveProfile（原版 passport 直接读 PlayerService 语义）。
/// </summary>
public sealed class PlayerPassportAccountProvider(PlayerService players) : IPassportAccountProvider
{
    private readonly PlayerService _players = players ?? throw new ArgumentNullException(nameof(players));

    public PassportAccount LoginOrRegister(string username) => ToAccount(_players.LoginOrRegister(username));

    public PassportAccount? FindByUsername(string username) =>
        _players.FindByUsername(username) is { } profile ? ToAccount(profile) : null;

    public PassportAccount ActiveProfile => ToAccount(_players.ActiveProfile);

    private static PassportAccount ToAccount(PlayerProfile profile) =>
        new(profile.Username, profile.CharName, profile.UserId);
}
