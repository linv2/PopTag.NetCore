using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BnbEmu.Server.Data;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Game;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets.Battle;
using BnbEmu.Server.Packets.Room;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers.Room;

// C→S op 92：开始游戏请求（房间/练习房内点击「开始」）。
// payload = E4(mapId) + E2(themeId) + E1(subType 固定 0) + E4(roomSelectedMapId)
// + E1(isCustomMap) + [E1(fileCheckType) [+ E4(mapFileCrc32)]] + E4(eventParam)。
// fileCheckType 仅练习模式（sessionType 15）才写：剩余字节 > 4 才读，缺省按 1（跳过哈希校验）；
// fileCheckType=0 且剩余 >= 8 时紧跟地图文件 CRC32。尾部多余字节吃掉。
// 服务端回复开局序列 [111 StartGameResult, 112 GameStartMapInfo, 100 SetPlayer(isStart),
// 136 GameStart, 175 DynamicItemTable]，随后启动对局主循环（Room.StartGame）；
// 怪物模式再立即下发 op 178 MonsterControl 授予房主初始怪控制权。
// 地图表唯一事实源是 data/fxdynmapinfo.json（MapCatalog）：mapId 是 flag==0 记录的 0-based 下标。
public sealed record StartGameRequest(
    int MapId,
    int ThemeId,
    int SubType,
    int RoomSelectedMapId,
    int IsCustomMap,
    int FileCheckType,
    int MapCrc32,
    int EventParam) : IInboundPacket<StartGameRequest>
{
    public static StartGameRequest Parse(ref PacketReader reader)
    {
        var mapId = reader.ReadInt32();
        var themeId = reader.ReadUInt16();
        var subType = reader.ReadByte();
        var roomSelectedMapId = reader.ReadInt32();
        var isCustomMap = reader.ReadByte();
        var fileCheckType = reader.Remaining > 4 ? reader.ReadByte() : 1;
        var mapCrc32 = fileCheckType == 0 && reader.Remaining >= 8 ? reader.ReadInt32() : 0;
        var eventParam = reader.Remaining >= 4 ? reader.ReadInt32() : 0;
        return new StartGameRequest(
            mapId, themeId, subType, roomSelectedMapId, isCustomMap, fileCheckType, mapCrc32, eventParam);
    }
}

public sealed class StartGameHandler(GameContext game, ILogger<StartGameHandler>? logger = null)
    : IPacketHandler<StartGameRequest>
{
    private const string FallbackMapName = "Cemetery03";

    // 随机选角占位 id（原 RANDOM_CHARACTER_ID），开局时抽真实角色。
    private const int RandomCharacterId = 13;

    // sessionType 取值（原 SESSION_TYPE_*）：普通 0 / 怪物 14 / 练习 15 / 激战 16。
    private const int SessionTypeNormal = 0;
    private const int SessionTypeMonster = 14;
    private const int SessionTypePractice = 15;
    private const int SessionTypeBattle = 16;

    private readonly ILogger _logger = logger ?? NullLogger<StartGameHandler>.Instance;

    public void Handle(ClientSession session, StartGameRequest request)
    {
        var room = HandlerSupport.RoomOf(session);
        if (room is null)
        {
            return;
        }

        // 只有房主能开局：非房主直接忽略，不回 op 111。
        if (!room.IsOwner(session))
        {
            _logger.LogInformation(
                "[StartGame] 非房主开局请求忽略 room={RoomId} userId={UserId}",
                room.SessionId, HandlerSupport.Player(game, session)?.UserId);
            return;
        }

        var pvpRejectCode = room.ValidateNormalPvpStart();
        if (pvpRejectCode is not null)
        {
            session.Send(new StartGameResultPacket(Code: pvpRejectCode.Value));
            return;
        }

        // 怪物模式每次从房间开局都归位到所属 3 关组的第 1 小关。
        var effectiveMapId = request.MapId;
        var effectiveThemeId = request.ThemeId;
        if (room.IsMonsterMode)
        {
            var requestedName = MapCatalog.Ref(request.MapId)?.Name;
            var firstBoard = requestedName is null ? null : MapCatalog.FirstMonsterBoard(requestedName);
            if (firstBoard is not null && firstBoard.MapId != request.MapId)
            {
                _logger.LogInformation(
                    "[StartGame] 怪物模式首关归位: {RequestedName}({MapId}) -> {FirstName}({FirstMapId})",
                    requestedName, request.MapId, firstBoard.Name, firstBoard.MapId);
                effectiveMapId = firstBoard.MapId;
                effectiveThemeId = firstBoard.ThemeId;
                room.MapId = effectiveMapId;
                room.ThemeId = effectiveThemeId;
            }
        }

        if (effectiveMapId != room.MapId || effectiveThemeId != room.ThemeId)
        {
            _logger.LogWarning(
                "[StartGame] mapId or themeId mismatch (req={MapId}/{ThemeId}, room={RoomMapId}/{RoomThemeId})",
                effectiveMapId, effectiveThemeId, room.MapId, room.ThemeId);
        }

        var mapName = MapCatalog.Ref(effectiveMapId)?.Name ?? FallbackMapName;
        // op112 themeId 须是客户端本地 fx Map 下标，不能回声请求里的扩充表 sort_order；
        // 客户端本地没有的图回 op111 code=2 CantDecideMap 拒绝开局，避免客户端崩溃退出。
        var clientThemeId = MapCatalog.ClientFxThemeId(mapName);
        if (clientThemeId is null)
        {
            _logger.LogWarning("[StartGame] 地图 {MapName} 不在客户端本地表，拒绝开局 (op111 code=2)", mapName);
            session.Send(new StartGameResultPacket(Code: 2));
            return;
        }

        _logger.LogInformation(
            "StartGame. mapId: {MapId}, mapName: {MapName}, mode={Mode}, clientThemeId={ClientThemeId}",
            effectiveMapId, mapName, room.Mode, clientThemeId);

        var mapLimit = MapCatalog.MaxPlayerOf(effectiveMapId);
        if (room.ActiveSlotCount > mapLimit)
        {
            _logger.LogWarning(
                "[StartGame] mapId={MapId} 人数上限 {MapLimit}, 房间人数超限", effectiveMapId, mapLimit);
        }

        var activeSlots = Enumerable.Range(0, room.Slots.Length)
            .Where(i => room.Mode switch
            {
                RoomMode.Monster => room.Slots[i].Occupant is SlotOccupant.Human,
                RoomMode.NormalPvp => room.Slots[i].IsProtocolHuman,
                _ => room.Slots[i].IsOccupied,
            })
            .ToList();
        if (activeSlots.Count == 0)
        {
            activeSlots = room.IsMonsterMode
                ? [room.ChiefSlotIndex()]
                : Enumerable.Range(0, DomainConstants.MaxSessionSlots).ToList();
        }

        var botCount = activeSlots.Count(i => room.Slots[i].Occupant is SlotOccupant.ServerBot);
        var clientAiCount = activeSlots.Count(i => room.Slots[i].Occupant is SlotOccupant.ClientAi);
        _logger.LogInformation(
            "StartGame. activeSlots={ActiveSlots} (ServerBot={BotCount}, ClientAI={ClientAiCount})",
            activeSlots, botCount, clientAiCount);

        var spawnPositions = SpawnPositions.Assign(effectiveMapId, activeSlots);
        var slotConfigs = activeSlots.Select(i =>
        {
            var slot = room.Slots.ElementAtOrDefault(i);
            int bomberId;
            if (slot is not null && slot.Bomber == RandomCharacterId)
            {
                bomberId = CharacterRules.RollRandomBomber();
                _logger.LogInformation("[StartGame] 随机选角 slot={Slot} 抽中 bomber={Bomber}", i, bomberId);
            }
            else if (slot is not null)
            {
                bomberId = slot.Bomber;
            }
            else
            {
                bomberId = i == 0 ? (int)CharacterType.Dao : (int)CharacterType.Boz;
            }

            var team = room.Mode == RoomMode.NormalPvp
                ? room.TeamIdForSlot(i)
                : i == 0 || slot?.Occupant is SlotOccupant.Human ? 0 : 8;
            var spawn = i < spawnPositions.Length ? spawnPositions[i] : i;
            return new GameStartSlotConfig(SlotIdx: i, SpawnPos: spawn, Bomber: bomberId, Team: team);
        }).ToArray();

        var gameOptions = room.Mode switch
        {
            RoomMode.Monster => SessionTypeMonster,
            RoomMode.AiBattle => SessionTypeBattle,
            RoomMode.NormalPvp => SessionTypeNormal,
            _ => SessionTypePractice,
        };
        var monsterStage = room.IsMonsterMode ? MapCatalog.MonsterStageOf(effectiveMapId) : null;
        var timerASec = monsterStage is not null
            ? (int)(monsterStage.PlayTimeMs / 1000L)
            : 180;

        var hasServerBots = botCount > 0;
        var humanCount = activeSlots.Count(i => room.Slots[i].Occupant is SlotOccupant.Human);
        // localEndpoint 保持 NONE（客户端会对它额外做 htonl）；每槽独立本地端口 3840+slotIdx，
        // 避免多 Bot 同址合并丢包。peerTimeoutSec：有 Bot 或超过 1 个真人时取 10，否则取 1。
        var peerTimeoutSec = hasServerBots || humanCount > 1 ? 10 : 1;
        var hostOctets = ConfiguredHostOctets();
        var basePort = game.Config.Network.BattleUdpBasePort;
        var handshakeEndpoint = UdpEndpoint.Of(
            hostOctets[0], hostOctets[1], hostOctets[2], hostOctets[3], basePort - 1);
        var peers = activeSlots.Select(slotIdx =>
        {
            IReadOnlyList<UdpEndpoint> endpoints = room.Slots[slotIdx].Occupant switch
            {
                // Bot 槽与真人槽都给服务器中继端点 (host, basePort+slot)：客户端之间没有直连，
                // 发给该槽的 UDP 帧发到这个端口，BattleUdpBridge 再原样转发。
                SlotOccupant.ServerBot or SlotOccupant.Human => RelayEndpoints(slotIdx),
                _ => [],
            };
            return new GameStartPeer(SlotId: slotIdx, Endpoints: endpoints);

            IReadOnlyList<UdpEndpoint> RelayEndpoints(int slot)
            {
                var relay = UdpEndpoint.Of(
                    hostOctets[0], hostOctets[1], hostOctets[2], hostOctets[3],
                    basePort + (slot & 7));
                return [relay, handshakeEndpoint, relay];
            }
        }).ToArray();

        var mapTemplate = MapCatalog.Of(effectiveMapId);
        var spawnPixels = new Dictionary<int, (int X, int Y)>();
        foreach (var cfg in slotConfigs)
        {
            if (mapTemplate?.SpawnPixel(cfg.SpawnPos) is { } pixel)
            {
                spawnPixels[cfg.SlotIdx] = pixel;
            }
        }

        var randomSeed = Random.Shared.Next(0x7FFFFFFF);
        // op 136 clockBaseMs 与 op 172 timeMs 必须同源，否则客户端反算的飞机启动时刻溢出。
        var gameClockBaseMs = ServerClock.NowMs();
        var startPackets = new List<OutboundPacket>
        {
            new StartGameResultPacket(),
            new GameStartMapInfoPacket(
                RandomSeed: randomSeed,
                MapId: effectiveMapId,
                ThemeId: clientThemeId.Value,
                MapName: mapName,
                GameOptions: gameOptions,
                SlotConfigs: slotConfigs),
        };

        if (room.IsNormalPvp)
        {
            foreach (var slotIdx in activeSlots)
            {
                var slot = room.Slots[slotIdx];
                var profile = HandlerSupport.ProtocolProfile(game, slot) ??
                              (slotIdx == 0 ? HandlerSupport.Player(game, session) : null);
                startPackets.Add(SetPlayerPacket.FromDomain(
                    slotId: slotIdx, slot: HandlerSupport.Meta(slot), player: profile, isStart: true));
            }
        }
        else
        {
            // op 100 开局版 slotId 恒 0；必须把 slot 传进去，meta[0] 的 bit1 局内是
            // 「地图脚本控制权」，不传 slot 炮台类地图脚本会全程哑火。
            startPackets.Add(SetPlayerPacket.FromDomain(
                slotId: 0,
                slot: room.Slots.ElementAtOrDefault(0) is { } chiefSlot
                    ? HandlerSupport.Meta(chiefSlot)
                    : null,
                player: HandlerSupport.Player(game, session),
                isStart: true));
        }

        startPackets.Add(new GameStartPacket(
            ClockBaseMs: gameClockBaseMs,
            TimerASec: timerASec,
            TimerBSec: 0,
            LocalEndpoint: UdpEndpoint.None,
            PeerTimeoutSec: peerTimeoutSec,
            Peers: peers));

        // S→C op 175 飞机空投配置。
        startPackets.Add(new DynamicItemTablePacket(
            FirstDropMs: mapTemplate?.Header.AirplaneFirstDrop ?? 0,
            IntervalMs: mapTemplate?.Header.AirplaneInterval ?? 0,
            MissionPercent: mapTemplate?.Header.MissionType ?? 0,
            Entries: AirplaneItemTable.AirplaneDrops));

        HandlerSupport.BroadcastOrSend(room, session, [.. startPackets]);

        var battle = room.StartGame(
            loadedMapId: effectiveMapId,
            spawnPixels: spawnPixels,
            randomSeed: randomSeed,
            gameClockBaseMs: gameClockBaseMs);

        // 怪物模式第 1 小关：紧接着立即下发 op 178 MonsterControl 授予房主初始怪控制权。
        var controlPackets = battle.Monster?.GrantInitialControlPackets() ?? [];
        if (controlPackets.Count > 0)
        {
            HandlerSupport.BroadcastOrSend(room, session, [.. controlPackets]);
        }
    }

    // 局内 UDP 宿主机 IPv4 四元组（Config.yaml network.battleUdpHost，非法回落 127.0.0.1），
    // 与 BattleUdpBridge.ConfiguredHostOctets 同规则。
    private int[] ConfiguredHostOctets()
    {
        var parts = game.Config.Network.BattleUdpHost.Trim().Split('.');
        if (parts.Length == 4)
        {
            var octets = parts
                .Select(p => int.TryParse(p, out var v) && v is >= 0 and <= 255 ? v : -1)
                .ToArray();
            if (octets.All(v => v >= 0))
            {
                return octets;
            }
        }

        return [127, 0, 0, 1];
    }
}
