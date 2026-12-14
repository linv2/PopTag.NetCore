using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using BnbEmu.Server.Configuration;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Gm;
using BnbEmu.Server.Handlers;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets;
using BnbEmu.Server.Packets.Room;
using BnbEmu.Server.Packets.Shop;
using BnbEmu.Server.Packets.User;
using BnbEmu.Server.Persistence;
using BnbEmu.Server.Protocol;
using BnbEmu.Server.Services;

namespace BnbEmu.Server;

/// <summary>
/// 服务端入口与组合根（对照原 Main.kt）：加载 Config.yaml → opcode 注册表 →
/// SQLite 仓储/玩家与市场服务装配 → handler 注册 → GM 控制台（按 config.Gm，
/// 默认关）→ 大厅周期推送 → TCP/UDP/passport 监听；信号优雅停机由 Host 统一
/// 处理，停机后依次停推送/GM、排空游戏线程、刷盘关仓储。
/// 必须在仓库根目录启动（Config.yaml 与 data/ 按 CWD 定位）。
/// </summary>
public static class Program
{
    public static async Task Main(string[] args)
    {
        ServerConstants.EnsureEncodingProvider();

        var builder = Host.CreateApplicationBuilder(args);
        builder.Logging.SetMinimumLevel(LogLevel.Debug);

        // 配置先行加载（文件缺失/解析失败回落默认，环境变量覆盖顺序见 ConfigLoader）。
        var config = ConfigLoader.Load();
        builder.Services.AddSingleton(config);

        builder.Services.AddSingleton<GameExecutor>();
        builder.Services.AddSingleton(sp => OpcodeTable.LoadFromDataDirectory(
            logger: sp.GetService<ILogger<OpcodeTable>>()));
        builder.Services.AddSingleton(sp => new PacketRegistry(
            sp.GetRequiredService<OpcodeTable>(),
            sp.GetService<ILogger<PacketRegistry>>()));
        builder.Services.AddSingleton(sp => new GameContext(
            sp.GetRequiredService<AppConfig>(),
            sp.GetRequiredService<GameExecutor>(),
            sp.GetRequiredService<PacketRegistry>()));
        builder.Services.AddSingleton(sp => new PacketDispatcher(
            sp.GetRequiredService<PacketRegistry>(),
            sp.GetRequiredService<AppConfig>().DebugMode,
            sp.GetService<ILogger<PacketDispatcher>>()));

        // 持久化与业务服务：玩家档案与市场同库（config.Database.Path，旧 bnb.db 可续用）。
        builder.Services.AddSingleton(sp => new SqlitePlayerRepository(
            sp.GetRequiredService<AppConfig>(),
            sp.GetService<ILogger<SqlitePlayerRepository>>()));
        builder.Services.AddSingleton(sp => new PlayerService(
            sp.GetRequiredService<SqlitePlayerRepository>(),
            logger: sp.GetService<ILogger<PlayerService>>()));
        builder.Services.AddSingleton(sp => new SqliteMarketListingStore(
            sp.GetRequiredService<AppConfig>(),
            sp.GetService<ILogger<SqliteMarketListingStore>>()));
        builder.Services.AddSingleton(sp => new MarketService(
            sp.GetRequiredService<SqliteMarketListingStore>(),
            sp.GetRequiredService<SqlitePlayerRepository>(),
            logger: sp.GetService<ILogger<MarketService>>()));

        // passport 账号来源：PlayerService 适配（持久化档案），不再用内存兜底。
        builder.Services.AddSingleton<IPassportAccountProvider>(sp =>
            new PlayerPassportAccountProvider(sp.GetRequiredService<PlayerService>()));

        // GM 商城维护：覆盖层与玩家档案同库（shop_item_overrides 新表，旧档兼容）。
        builder.Services.AddSingleton(sp => new SqliteShopOverrideStore(
            sp.GetRequiredService<AppConfig>(),
            sp.GetService<ILogger<SqliteShopOverrideStore>>()));
        builder.Services.AddSingleton(sp => new GmShopService(
            sp.GetRequiredService<SqliteShopOverrideStore>(),
            logger: sp.GetService<ILogger<GmShopService>>()));

        // GM 控制台：业务层注入在线钩子（会话/房间/公告广播，见 CreateGmOnlineHooks）。
        builder.Services.AddSingleton(sp => new GmService(
            sp.GetRequiredService<PlayerService>(),
            CreateGmOnlineHooks(sp.GetRequiredService<GameContext>()),
            logger: sp.GetService<ILogger<GmService>>()));
        builder.Services.AddSingleton(sp => new GmHttpServer(
            sp.GetRequiredService<GmService>(),
            logger: sp.GetService<ILogger<GmHttpServer>>(),
            shopService: sp.GetRequiredService<GmShopService>()));

        builder.Services.AddSingleton<BattleUdpBridge>();
        builder.Services.AddSingleton<TcpGameServer>();
        builder.Services.AddSingleton<UdpHandshakeServer>();
        builder.Services.AddSingleton(sp => new PassportServer(
            sp.GetRequiredService<IPassportAccountProvider>(),
            sp.GetRequiredService<GameExecutor>(),
            sp.GetRequiredService<AppConfig>().DebugMode,
            sp.GetService<ILogger<PassportServer>>()));

        // 监听服务按序启动：局内 UDP 中继 → 握手 UDP → 游戏 TCP → passport。
        builder.Services.AddHostedService(sp => sp.GetRequiredService<BattleUdpBridge>());
        builder.Services.AddHostedService(sp => sp.GetRequiredService<UdpHandshakeServer>());
        builder.Services.AddHostedService(sp => sp.GetRequiredService<TcpGameServer>());
        builder.Services.AddHostedService(sp => sp.GetRequiredService<PassportServer>());

        var host = builder.Build();
        var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("BnbEmu.Server");
        var game = host.Services.GetRequiredService<GameContext>();
        var players = host.Services.GetRequiredService<PlayerService>();
        var market = host.Services.GetRequiredService<MarketService>();
        var marketStore = host.Services.GetRequiredService<SqliteMarketListingStore>();
        var shopOverrideStore = host.Services.GetRequiredService<SqliteShopOverrideStore>();
        var gmServer = host.Services.GetRequiredService<GmHttpServer>();

        // 商城覆盖层先行套用：监听启动前目录快照即为生效价/上下架状态。
        host.Services.GetRequiredService<GmShopService>().ApplyPersistedOverrides();

        // 业务服务装配进 GameContext（含断线离房回调 OnSessionDisconnected → Room.LeaveIfMember），
        // 必须在监听启动与 handler 注册前完成，handler 构造/运行均依赖 game.Players/Market。
        game.WireGameServices(
            players,
            market,
            host.Services.GetRequiredService<BattleUdpBridge>(),
            logger);

        // handler/出站实体显式注册，随后汇总校验。
        HandlerRegistration.RegisterAll(game.Registry, game, host.Services);
        game.Registry.LogRegistrationSummary();

        // 大厅周期推送（op 81/72/122/87/86，30 秒一轮，跑在游戏线程）。
        game.LobbyPush.Start();

        // GM 控制台按配置启停（未启用/公网无 token 时 Start 内部拒绝并记日志）。
        gmServer.Start(config.Gm);

        logger.LogInformation(
            "BnbEmu .NET 服务端启动: TCP {EnPort}(Ver={EnVer})/{CnPort}(Ver={CnVer}), passport {PassportPort}, "
            + "UDP 握手 {UdpPort}/{CnUdpPort}, 局内中继 {BattleBase}..{BattleEnd}, serverIp={ServerIp}, db={Db}, debugMode={DebugMode}",
            ServerConstants.EnglishTcpPort, ServerConstants.Version,
            ServerConstants.ChinaTcpPort, ServerConstants.ChinaVersion,
            ServerConstants.PassportTcpPort,
            ServerConstants.UdpHandshakePort, ServerConstants.ChinaUdpHandshakePort,
            config.Network.BattleUdpBasePort, config.Network.BattleUdpBasePort + ServerConstants.MaxSessionSlots - 1,
            config.Network.ServerIp, config.Database.Path, config.DebugMode);

        var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
        lifetime.ApplicationStopping.Register(() =>
        {
            logger.LogInformation("收到停机信号，优雅停机中（关监听、断会话、排空游戏线程）…");
        });

        try
        {
            await host.RunAsync();
        }
        finally
        {
            // Host 停机已关监听与会话；依次停大厅推送与 GM、排空游戏逻辑线程
            // （断线离房等已投递动作），最后刷盘并关闭仓储（Dispose 幂等）。
            game.LobbyPush.Stop();
            gmServer.Stop();
            game.Executor.Stop(TimeSpan.FromSeconds(5));
            players.Shutdown();
            marketStore.Dispose();
            shopOverrideStore.Dispose();
            logger.LogInformation("BnbEmu .NET 服务端已停止");
        }
    }

    /// <summary>
    /// GM 在线钩子装配：在线 userId/房间快照直接读 GameContext；
    /// 同步下发（金币 op122、等级 op20、背包 op413→op198→op413、公告 op21）
    /// 投递到 GameExecutor 游戏线程执行，与全部协议处理同一逻辑线程串行，
    /// 返回值表示目标会话当时是否在线（已排队下发）。
    /// </summary>
    private static GmOnlineHooks CreateGmOnlineHooks(GameContext game) => new()
    {
        OnlineUserIds = () => game.ConnectedClients()
            .Select(s => s.PlayerId!.Value)
            .Distinct()
            .ToArray(),
        Rooms = () => game.LobbyRooms.Entries()
            .Select(entry => new GmRoomSummary(
                RoomId: entry.RoomId,
                Name: entry.Name,
                Handle: entry.Handle,
                Players: Math.Max(entry.CurPlusClosed - entry.ClosedSlots, 0),
                MaxPlayers: Math.Max(entry.MaxPlusClosed - entry.ClosedSlots, 0),
                IsPlaying: entry.IsPlaying,
                SessionType: entry.SessionType,
                MapId: entry.MapId,
                HasPassword: entry.HasPassword))
            .ToArray(),
        SyncGold = profile => PostToPlayerSessions(game, profile, session =>
            session.Send(new UserDynamicInfoValuePacket(Value: profile.Lucci))),
        // Cash 同步走 op201（与购买/充值/进商城同包，客户端 Cash 唯一写入点）。
        SyncCash = profile => PostToPlayerSessions(game, profile, session =>
            session.Send(new CashBalancePacket(Cash: profile.Cash))),
        SyncLevel = profile => PostToPlayerSessions(game, profile, session =>
            session.Send(UserDynamicInfoPacket.FromDomain(profile))),
        // 角色同步走 op20 档案快照（Bomber 字段）；在房间时另广播 op105 槽位角色
        // （与聊天命令 !char 的 ForceSetCurrentBomber 先例一致）。
        SyncCharacter = profile => PostToPlayerSessions(game, profile, session =>
        {
            session.Send(UserDynamicInfoPacket.FromDomain(profile));
            if (RoomSlotOf(session, profile) is { } found)
            {
                found.Room.BC(new SlotBomberPacket(found.Slot, profile.Bomber));
            }
        }),
        SyncInventory = profile => PostToPlayerSessions(game, profile, session =>
        {
            // 与进频道握手同序：op413 背包等级 → op198 全量清单（双份）→ op413 再钳等级。
            var entries = UserInventoryPacket.EntriesOf(profile.Inventory);
            session.Send(
                new UserInventoryInfoPacket(),
                new UserInventoryPacket(Inventories: [entries, entries]),
                new UserInventoryInfoPacket());
            // 换装后房间槽位外观不会自动重绘，广播 op100 触发（与 ChangeEquipHandler 一致）。
            BroadcastRoomAppearance(session, profile);
        }),
        BroadcastNotice = text =>
        {
            var targets = game.ConnectedClients();
            if (targets.Count == 0)
            {
                return 0;
            }

            game.Executor.Post(() =>
            {
                foreach (var session in targets)
                {
                    if (session.IsConnected)
                    {
                        session.Send(new ChatMessagePacket(
                            ChatLine.SystemChatSender, text, Highlight: true));
                    }
                }
            });
            return targets.Count;
        },
    };

    /// <summary>
    /// 会话在房间内时广播 op100 SetPlayer 刷新该槽位外观（换装/换角后）。
    /// 须在游戏线程调用（PostToPlayerSessions 的动作内）。
    /// </summary>
    private static void BroadcastRoomAppearance(ClientSession session, PlayerProfile profile)
    {
        if (RoomSlotOf(session, profile) is { } found)
        {
            found.Room.BC(SetPlayerPacket.FromDomain(
                slotId: found.Slot,
                slot: HandlerSupport.Meta(found.Room.Slots[found.Slot]),
                player: profile));
        }
    }

    /// <summary>会话所在房间与槽位下标（不在房间返回 null）。须在游戏线程调用。</summary>
    private static (Game.Room Room, int Slot)? RoomSlotOf(
        ClientSession session, PlayerProfile profile)
    {
        if (session.Room is not Game.Room room)
        {
            return null;
        }

        for (var i = 0; i < room.Slots.Length; i++)
        {
            if (ReferenceEquals(room.Slots[i].HumanClient, session)
                || room.Slots[i].HumanUserId == profile.UserId)
            {
                return (room, i);
            }
        }

        return null;
    }

    /// <summary>把同步动作投递给该玩家全部在线会话（游戏线程执行）；无在线会话返回 false。</summary>
    private static bool PostToPlayerSessions(
        GameContext game, PlayerProfile profile, Action<ClientSession> send)
    {
        var targets = game.ConnectedClients()
            .Where(s => s.PlayerId == profile.UserId)
            .ToArray();
        if (targets.Length == 0)
        {
            return false;
        }

        game.Executor.Post(() =>
        {
            foreach (var session in targets)
            {
                if (session.IsConnected)
                {
                    send(session);
                }
            }
        });
        return true;
    }
}
