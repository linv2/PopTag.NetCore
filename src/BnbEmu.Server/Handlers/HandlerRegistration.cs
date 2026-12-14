using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

/// <summary>
/// handler 与出站实体的显式注册集中点（替代原版 ClassGraph 扫描）。
/// 各模块以 partial 文件提供分段注册（Lobby/Room/Shop/User/Battle），
/// 本文件只负责串联：先注册全部出站实体，再逐段注册入站 handler；
/// 注册冲突/未在 yaml 定义会在启动时 fail-fast，齐全性由
/// PacketRegistry.LogRegistrationSummary 与注册表测试核实。
/// </summary>
public static partial class HandlerRegistration
{
    public static void RegisterAll(PacketRegistry registry, GameContext game, IServiceProvider services)
    {
        PacketRegistration.RegisterAll(registry);
        RegisterLobbyHandlers(registry, game);
        RegisterRoomHandlers(registry, game);
        RegisterShopHandlers(registry, game);
        RegisterUserHandlers(registry, game);
        RegisterBattle(registry, game, services);
    }
}
