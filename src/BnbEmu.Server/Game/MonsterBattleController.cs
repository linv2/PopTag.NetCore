// 移植自 BnbEmu main/kotlin/bnbemu/server/MonsterBattleController.kt（基线 e5f5491），逐函数对照。
using Microsoft.Extensions.Logging;
using BnbEmu.Server.Data;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets.Battle;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Game;

/// <summary>
/// 怪物模式（StageClear / Mode 14）局内状态机，作为 BattleSession 的可选组件存在，
/// 随 BattleSession.Destroy 自动释放，零全局状态泄漏。
/// 覆盖：
/// - CNetObjectMan 生命周期（S178 授权、C136→S177 动态刷怪与槽位复用、C137→S179 销毁）
/// - C114 伤害 / Boss 狂暴 / 锁泡（S151 event 1）/ C115 终结 / 冰怪自伤豁免
/// - C116 ↔ S151 完整 21 种事件映射（修正 event 14 valid / 15 combine，补全 16..20）
/// - C117 5 种怪物攻击（kind 1/2 采用原生 S139 shape=1/2，kind 3/4/6 完整支持）
/// - C155 → S268 机器人激光、C168 → S151 event 22 海星踢壳、C141 → S183 怪物掉道具
/// - 机器人 Boss 双半身两阶段合体状态机
/// - 中间小关通关无缝换盘（S169 mode=2 ↔ C131 → S136 + S178）与最终关通关结算
/// </summary>
public sealed class MonsterBattleController
{
    /// <summary>客户端 CNetObjectMan 最大对象容量（0x78 = 120）。</summary>
    public const int MonsterObjectCapacity = 120;

    /// <summary>动态刷怪与投射物起始网络对象 ID（初始怪占据 0..48）。</summary>
    public const int DynamicObjectIdStart = 64;

    /// <summary>脚本自伤/未绑定玩家的槽位哨兵值（(uint16)-1）。</summary>
    public const int ScriptSelfSlot = 65535;

    /// <summary>海星踢壳相同载荷去重窗口（ms）。</summary>
    public const long KickDedupeWindowMs = 80L;

    /// <summary>Boss 空心矩形水波（C117 kind=2）短引信时长（ms）。</summary>
    public const long RectangleFuseMs = 350L;

    private const int XorByteMask = 0x5A;
    private const int XorShortMask = 0xA569;
    private const int XorIntMask = unchecked((int)0x96CA5395);

    private readonly BattleSession _battle;
    private readonly Func<int> _chiefSlotProvider;
    private readonly Func<ClientSession, int, int?> _resolveHumanSlotProvider;
    private readonly Action<MapRef> _onBoardChanged;

    private readonly HashSet<int> _releasedObjects = new();
    private readonly HashSet<int> _frozenObjects = new();
    private readonly HashSet<int> _shrunkenObjects = new();
    private readonly HashSet<int> _defeatedObjects = new();
    private readonly HashSet<int> _detonatedMissiles = new();
    private readonly HashSet<int> _angryBossObjects = new();
    private readonly HashSet<int> _lockedBossObjects = new();
    private readonly Dictionary<int, MonsterTemplate> _spawnedObjects = new();
    private readonly HashSet<int> _projectileObjects = new();
    private readonly Dictionary<int, int> _monsterHealth = new();
    private readonly HashSet<int> _stageObjectives = new();
    private readonly Dictionary<int, int> _robotReady = new();
    private readonly Dictionary<int, int> _robotReadyHealth = new();
    private bool _robotMergeAnnounced;
    private bool _robotTransformed;
    private readonly Dictionary<int, (byte[] Payload, long AtMs)> _kickRequests = new();

    public MonsterBattleController(
        BattleSession battle,
        int initialMapId,
        MonsterStageSpec initialStage,
        Func<int> chiefSlotProvider,
        Func<ClientSession, int, int?> resolveHumanSlotProvider,
        Action<MapRef> onBoardChanged)
    {
        _battle = battle;
        CurrentMapId = initialMapId;
        CurrentStage = initialStage;
        _chiefSlotProvider = chiefSlotProvider;
        _resolveHumanSlotProvider = resolveHumanSlotProvider;
        _onBoardChanged = onBoardChanged;
        foreach (var objective in initialStage.Objectives)
        {
            _stageObjectives.Add(objective);
        }
    }

    public int CurrentMapId { get; private set; }

    public MonsterStageSpec CurrentStage { get; private set; }

    public bool ControlGranted { get; private set; }

    public bool TransitionPending { get; private set; }

    public bool BoardLoadPending { get; private set; }

    public bool BoardStartSent { get; private set; }

    /// <summary>换盘过渡或等待新棋盘加载期间，忽略迟到的玩家阵亡/超时判定。</summary>
    public bool IsTransitioningOrLoading => TransitionPending || BoardLoadPending;

    private bool DebugMode => _battle.GameConfigDebugMode;

    private ILogger? Logger => _battle.GameLogger;

    /// <summary>生成并标记本关初始怪物的 S→C op 178 MonsterControl 授权包（幂等）。</summary>
    public IReadOnlyList<OutboundPacket> GrantInitialControlPackets()
    {
        _battle.AssertInEventLoop();
        if (_battle.IsDestroyed || _battle.GameOverSent || ControlGranted)
        {
            return Array.Empty<OutboundPacket>();
        }

        var controllerSlot = _chiefSlotProvider();
        if (controllerSlot < 0 || controllerSlot >= _battle.SlotStates.Length)
        {
            return Array.Empty<OutboundPacket>();
        }

        ControlGranted = true;
        var count = Math.Clamp(CurrentStage.InitialCount, 0, MonsterObjectCapacity);
        Logger?.LogInformation(
            "[Monster] 授予初始怪控权 map={Map} slot={Slot} initialCount={Count}",
            CurrentStage.MapName, controllerSlot, count);
        return Enumerable.Range(0, count)
            .Select(i => (OutboundPacket)new MonsterControlPacket(i, controllerSlot))
            .ToArray();
    }

    /// <summary>立即通过当前战斗会话广播初始怪控授权。</summary>
    public void GrantInitialControl()
    {
        var packets = GrantInitialControlPackets();
        if (packets.Count > 0)
        {
            _battle.Broadcast(packets.ToArray());
        }
    }

    /// <summary>解析客户端上报的真人槽位（支持 2P 同连接多槽位及单人房 255/65535 兼容映射）。</summary>
    public int? ResolveHumanSlot(ClientSession client, int reportedSlot) =>
        _resolveHumanSlotProvider(client, reportedSlot);

    private bool IsHumanSlot(int slotId) =>
        slotId >= 0 && slotId < _battle.SlotStates.Length &&
        _battle.SlotStates[slotId].Actor is BattleActor.Human;

    private bool ValidCell(int col, int row) =>
        MapCatalog.Of(CurrentMapId)?.ContainsCell(col, row) ?? (col is >= 0 and <= 14 && row is >= 0 and <= 12);

    private (int Width, int Height) MapDimensions()
    {
        var template = MapCatalog.Of(CurrentMapId);
        return (template?.Width ?? 15, template?.Height ?? 13);
    }

    private bool AcceptsEventContext(int objectId) =>
        !_battle.IsDestroyed && !_battle.GameOverSent && !TransitionPending && !BoardLoadPending &&
        ControlGranted && objectId >= 0 && objectId < MonsterObjectCapacity && !_releasedObjects.Contains(objectId);

    private bool AcceptsEvent(int objectId) =>
        AcceptsEventContext(objectId) && !_defeatedObjects.Contains(objectId);

    private MonsterTemplate? DefinitionOf(int objectId) =>
        _spawnedObjects.TryGetValue(objectId, out var spawned)
            ? spawned
            : CurrentStage.Monsters.GetValueOrDefault(objectId);

    /// <summary>C→S op 136（CNetObjectMan::RequestCreate）→ S→C op 177（MonsterCreate）。</summary>
    public void OnCreate(int type, byte[] encodedInit, int ownerSlot)
    {
        _battle.AssertInEventLoop();
        if (_battle.IsDestroyed || _battle.GameOverSent || TransitionPending || BoardLoadPending || !ControlGranted)
        {
            return;
        }

        if (type is < 3 or > 22 || encodedInit.Length != 24 || !IsHumanSlot(ownerSlot))
        {
            return;
        }

        var isProjectile = type == 9;
        int? foundId = null;
        for (var candidate = DynamicObjectIdStart; candidate < MonsterObjectCapacity; candidate++)
        {
            if (!_spawnedObjects.ContainsKey(candidate) && !_projectileObjects.Contains(candidate))
            {
                foundId = candidate;
                break;
            }
        }

        if (foundId is not { } id)
        {
            return;
        }

        MonsterTemplate? definition = null;
        if (!isProjectile)
        {
            var scriptClass = Decode4(encodedInit, 16);
            definition = CurrentStage.FindByScriptClass(scriptClass);
            if (definition is null)
            {
                return;
            }
        }

        // 复用网络对象 ID 时必须彻底清理上一代残留状态（防止无限刷新怪继承已死目标的通关标志）。
        _stageObjectives.Remove(id);
        _releasedObjects.Remove(id);
        _defeatedObjects.Remove(id);
        _detonatedMissiles.Remove(id);
        _frozenObjects.Remove(id);
        _shrunkenObjects.Remove(id);
        _angryBossObjects.Remove(id);
        _lockedBossObjects.Remove(id);
        _monsterHealth.Remove(id);

        if (isProjectile)
        {
            _projectileObjects.Add(id);
        }
        else
        {
            var actor = definition!;
            _spawnedObjects[id] = actor with { Id = id, Initial = false };
            if (!CurrentStage.HasBossObjective && actor.InfluencesClear)
            {
                _stageObjectives.Add(id);
            }
        }

        if (DebugMode)
        {
            Logger?.LogDebug(
                "[Monster] 动态创建 id={Id} type={Type} owner={Owner} projectile={Projectile}",
                id, type, ownerSlot, isProjectile);
        }

        _battle.Broadcast(new MonsterCreatePacket(id, ownerSlot, type, encodedInit.ToArray()));
    }

    /// <summary>C→S op 137（CNetObjectMan::RequestDestroy）→ S→C op 179（MonsterDespawn）+ 通关判定。</summary>
    public void OnDestroy(int objectId, int param)
    {
        _battle.AssertInEventLoop();
        if (_battle.IsDestroyed || _battle.GameOverSent || TransitionPending || BoardLoadPending || !ControlGranted)
        {
            return;
        }

        if (objectId < 0 || objectId >= MonsterObjectCapacity || !_releasedObjects.Add(objectId))
        {
            return;
        }

        _spawnedObjects.Remove(objectId);
        _projectileObjects.Remove(objectId);
        _battle.Broadcast(new MonsterDespawnPacket(objectId, param));
        CheckStageClear();
    }

    /// <summary>C→S op 114（MonsterDamageReq）：扣血、Boss 狂暴/锁泡、冰怪两段击杀与自伤豁免。</summary>
    public void OnDamage(int objectId, int damage, int playerSlot)
    {
        _battle.AssertInEventLoop();
        if (!AcceptsEvent(objectId) || damage <= 0 || _lockedBossObjects.Contains(objectId))
        {
            return;
        }

        if (playerSlot != ScriptSelfSlot && !IsHumanSlot(playerSlot))
        {
            return;
        }

        var definition = DefinitionOf(objectId);
        if (definition?.Boss == true && playerSlot == ScriptSelfSlot)
        {
            return;
        }

        var isIceMon = string.Equals(definition?.Type, "iceMon", StringComparison.OrdinalIgnoreCase);
        var scriptedIceDamage = playerSlot == ScriptSelfSlot && isIceMon &&
            definition is not null && damage >= 1 && damage <= definition.MaxSelfDamage;

        var toSend = new List<OutboundPacket>();
        var checkClearAfter = false;
        var wasFrozen = _frozenObjects.Remove(objectId);
        var died = wasFrozen;
        if (!wasFrozen)
        {
            if (definition is null || (isIceMon && !scriptedIceDamage))
            {
                return;
            }

            var remaining = Math.Max((_monsterHealth.TryGetValue(objectId, out var hp) ? hp : definition.Hp) - damage, 0);
            _monsterHealth[objectId] = remaining;
            if (definition.Boss || string.Equals(definition.Type, "bossRobot", StringComparison.OrdinalIgnoreCase))
            {
                toSend.Add(new MonsterHealthPacket(objectId, remaining));
                if (remaining > 0 && definition.AngerHp > 0 && remaining <= definition.AngerHp &&
                    _angryBossObjects.Add(objectId))
                {
                    toSend.Add(new MonsterStageEventPacket(objectId, 0));
                    Logger?.LogInformation(
                        "[Monster] Boss 狂暴 id={Id} hp={Hp} angerHp={Anger}", objectId, remaining, definition.AngerHp);
                }
            }

            if (remaining == 0)
            {
                if (definition.Boss)
                {
                    _lockedBossObjects.Add(objectId);
                    toSend.Add(new MonsterBossLockedPacket(objectId));
                    Logger?.LogInformation("[Monster] Boss 锁泡 id={Id} slot={Slot}", objectId, playerSlot);
                }
                else
                {
                    died = true;
                }
            }
        }

        if (died)
        {
            _defeatedObjects.Add(objectId);
            toSend.Add(new MonsterStageEventPacket(objectId, 4));
            if (DebugMode)
            {
                Logger?.LogDebug(
                    "[Monster] 怪物阵亡 id={Id} slot={Slot} scriptedIce={Scripted}", objectId, playerSlot, scriptedIceDamage);
            }

            if (_spawnedObjects.TryGetValue(objectId, out var spawned) && spawned.SettlesOnDefeat)
            {
                checkClearAfter = true;
            }
        }

        if (toSend.Count > 0)
        {
            _battle.Broadcast(toSend.ToArray());
        }

        if (checkClearAfter)
        {
            CheckStageClear();
        }
    }

    /// <summary>C→S op 115（MonsterFinishReq）：Boss 锁泡（state=32）后玩家撞破终结。</summary>
    public void OnFinish(int objectId, int playerSlot)
    {
        _battle.AssertInEventLoop();
        if (!AcceptsEvent(objectId) || !_lockedBossObjects.Contains(objectId))
        {
            return;
        }

        if (!IsHumanSlot(playerSlot))
        {
            return;
        }

        _lockedBossObjects.Remove(objectId);
        _defeatedObjects.Add(objectId);
        Logger?.LogInformation("[Monster] Boss 终结 id={Id} slot={Slot}", objectId, playerSlot);
        _battle.Broadcast(new MonsterStageEventPacket(objectId, 4));
    }

    /// <summary>C→S op 169（MonsterHitReq）：水柱命中怪物通知（静默消费）。</summary>
    public void OnHit(int objectId, int attackerSlot)
    {
        if (DebugMode)
        {
            Logger?.LogDebug("[Monster] C169 MonsterHit id={Id} attackerSlot={Slot}", objectId, attackerSlot);
        }
    }

    /// <summary>
    /// C→S op 116（MonsterStateReq）→ S→C op 151（MonsterStageEvent）完整 21 事件分发。
    /// 事件对照经 CA.exe.c 逐分支证实：0 位置同步忽略、1→S6 speed、2→S7 动画、4→S1 freeze、
    /// 5→S8 thaw、6→S9 shrink、7→S10 unshrink、8/9/10→S11/12/13、11→S14、
    /// 12→S15/13→S16 机器人合体、14→S17 valid、15→S18 combine、16→S19 trigger、
    /// 17→S20 vanish、18→S21 disappear、19→S24 AttackMon end、20→S5 talk。
    /// </summary>
    public void OnStateEvent(int objectId, int eventId, byte[] rawPayload)
    {
        _battle.AssertInEventLoop();
        if (eventId == 0)
        {
            return; // 本地移动同步，单机房忽略
        }

        OutboundPacket? packet;
        switch (eventId)
        {
            case 1:
            {
                if (!AcceptsEvent(objectId) || _lockedBossObjects.Contains(objectId) || rawPayload.Length != 1)
                {
                    return;
                }

                var speed = Decode1(rawPayload[0]);
                if (speed is < 1 or > 255)
                {
                    return;
                }

                packet = new MonsterSpeedPacket(objectId, speed);
                break;
            }
            case 4:
            {
                if (!AcceptsEvent(objectId) || rawPayload.Length != 8)
                {
                    return;
                }

                if (!_frozenObjects.Add(objectId))
                {
                    return;
                }

                packet = new MonsterStageEventPacket(objectId, 1, Decode4(rawPayload, 0), Decode4(rawPayload, 4));
                break;
            }
            case 5:
            {
                if (!AcceptsEvent(objectId) || rawPayload.Length != 0)
                {
                    return;
                }

                if (!_frozenObjects.Remove(objectId))
                {
                    return;
                }

                packet = new MonsterStageEventPacket(objectId, 8);
                break;
            }
            case 12:
            {
                if (rawPayload.Length != 2)
                {
                    return;
                }

                packet = HandleRobotReady(objectId, phase: 1, hp: Decode2(rawPayload, 0));
                break;
            }
            case 13:
            {
                if (rawPayload.Length != 0)
                {
                    return;
                }

                packet = HandleRobotReady(objectId, phase: 2, hp: null);
                break;
            }
            default:
                packet = HandleNativeState(objectId, eventId, rawPayload);
                break;
        }

        if (packet is not null)
        {
            _battle.Broadcast(packet);
        }
    }

    private OutboundPacket? HandleRobotReady(int objectId, int phase, int? hp)
    {
        if (!AcceptsEvent(objectId) || phase is < 1 or > 2)
        {
            return null;
        }

        var parts = CurrentStage.Monsters.Values
            .Where(m => m.Initial && !m.Boss && string.Equals(m.Type, "bossRobot", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (parts.Length != 2 || parts.All(p => p.Id != objectId))
        {
            return null;
        }

        var bosses = CurrentStage.Monsters.Values
            .Where(m => m.Boss && string.Equals(m.Type, "bossRobot", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (bosses.Length != 1)
        {
            return null;
        }

        var boss = bosses[0];
        if (phase == 1)
        {
            if (_robotMergeAnnounced || _robotReady.GetValueOrDefault(objectId) == 2)
            {
                return null;
            }

            var part = parts.Single(p => p.Id == objectId);
            if (hp is null || hp < 1 || hp > part.Hp)
            {
                return null;
            }

            _robotReadyHealth[objectId] = hp.Value;
        }
        else if (!_robotMergeAnnounced || _robotReady.GetValueOrDefault(objectId) != 1)
        {
            return null;
        }

        _robotReady[objectId] = phase;
        if (phase == 1 && !_robotMergeAnnounced && parts.All(p => _robotReady.GetValueOrDefault(p.Id) >= 1))
        {
            _robotMergeAnnounced = true;
            var sumHp = Math.Clamp(parts.Sum(p => _robotReadyHealth[p.Id]), 1, 255);
            Logger?.LogInformation("[Monster] 机器人合体阶段 1 就绪 sumHp={Sum}", sumHp);
            return new MonsterStageEventPacket(
                parts[0].Id, 15, EncodedPayload: [(byte)(sumHp ^ XorByteMask)]);
        }

        if (phase == 2 && !_robotTransformed && parts.All(p => _robotReady.GetValueOrDefault(p.Id) == 2))
        {
            _robotTransformed = true;
            var sumHp = Math.Clamp(parts.Sum(p => _robotReadyHealth[p.Id]), 1, 255);
            _monsterHealth[boss.Id] = sumHp;
            Logger?.LogInformation("[Monster] 机器人合体变身 boss={Boss} hp={Sum}", boss.Id, sumHp);
            return new MonsterStageEventPacket(parts[0].Id, 16);
        }

        return null;
    }

    private OutboundPacket? HandleNativeState(int objectId, int request, byte[] payload)
    {
        if (!AcceptsEvent(objectId) || _lockedBossObjects.Contains(objectId))
        {
            return null;
        }

        var definition = DefinitionOf(objectId);
        if (definition is null)
        {
            return null;
        }

        switch (request)
        {
            case 2:
            {
                if (payload.Length is not (6 or 10))
                {
                    return null;
                }

                var action = Decode2(payload, 4);
                if (string.Equals(definition.Type, "bossMon2", StringComparison.OrdinalIgnoreCase) && action == 6)
                {
                    if (payload.Length != 10)
                    {
                        return null;
                    }
                }
                else if (payload.Length != 6)
                {
                    return null;
                }

                return new MonsterStageEventPacket(objectId, 7, EncodedPayload: payload.ToArray());
            }
            case 6:
                if (!string.Equals(definition.Type, "pudadakMon", StringComparison.OrdinalIgnoreCase) ||
                    payload.Length != 0 || !_shrunkenObjects.Add(objectId))
                {
                    return null;
                }

                return new MonsterStageEventPacket(objectId, 9);
            case 7:
                if (!string.Equals(definition.Type, "pudadakMon", StringComparison.OrdinalIgnoreCase) ||
                    payload.Length != 0 || !_shrunkenObjects.Remove(objectId))
                {
                    return null;
                }

                return new MonsterStageEventPacket(objectId, 10);
            case 8:
            case 9:
            case 10:
            {
                if (payload.Length != 4)
                {
                    return null;
                }

                var a = (short)Decode2(payload, 0);
                var b = (short)Decode2(payload, 2);
                if (a is < -512 or > 512 || b is < -512 or > 512)
                {
                    return null;
                }

                var sEvent = request switch { 8 => 11, 9 => 12, _ => 13 };
                return new MonsterStageEventPacket(objectId, sEvent, EncodedPayload: payload.ToArray());
            }
            case 11:
            {
                if (payload.Length != 2)
                {
                    return null;
                }

                var idx = Decode1(payload[0]);
                var value = Decode1(payload[1]);
                if (idx is < 0 or > 3 || value is < 0 or > 3)
                {
                    return null;
                }

                return new MonsterStageEventPacket(objectId, 14, EncodedPayload: payload.ToArray());
            }
            // C116 event 14 = valid (1B) -> S151 event 17
            case 14:
                if (payload.Length != 1 || Decode1(payload[0]) is < 0 or > 1)
                {
                    return null;
                }

                return new MonsterStageEventPacket(objectId, 17, EncodedPayload: payload.ToArray());
            // C116 event 15 = combine (0B) -> S151 event 18
            case 15:
                if (payload.Length != 0)
                {
                    return null;
                }

                if (!string.Equals(definition.Type, "bossRobot", StringComparison.OrdinalIgnoreCase) ||
                    !definition.Boss || !_robotTransformed)
                {
                    return null;
                }

                return new MonsterStageEventPacket(objectId, 18);
            // C116 event 16 = trigger (1B) -> S151 event 19
            case 16:
                if (payload.Length != 1)
                {
                    return null;
                }

                return new MonsterStageEventPacket(objectId, 19, EncodedPayload: payload.ToArray());
            // C116 event 17 = vanish (0B) -> S151 event 20
            case 17:
                return payload.Length == 0 ? new MonsterStageEventPacket(objectId, 20) : null;
            // C116 event 18 = disappear (0B) -> S151 event 21
            case 18:
                return payload.Length == 0 ? new MonsterStageEventPacket(objectId, 21) : null;
            // C116 event 19 = AttackMon 状态结束 (0B) -> S151 event 24
            case 19:
                return payload.Length == 0 ? new MonsterStageEventPacket(objectId, 24) : null;
            // C116 event 20 = CMapActionTalk (EStr) -> S151 event 5
            case 20:
            {
                if (payload.Length < 2)
                {
                    return null;
                }

                var strLen = Decode2(payload, 0);
                if (strLen != payload.Length - 2)
                {
                    return null;
                }

                return new MonsterStageEventPacket(objectId, 5, EncodedPayload: payload.ToArray());
            }
            default:
                if (DebugMode)
                {
                    Logger?.LogDebug(
                        "[Monster] 未处理的 C116 状态事件 id={Id} event={Event} bytes={Bytes}",
                        objectId, request, payload.Length);
                }

                return null;
        }
    }

    /// <summary>
    /// C→S op 117 kind=1（directionDest 定向水柱）：原生 S139 shape=1 + 立即 S138 state=0，
    /// 由客户端原生沿单向发射带阻挡判定的水柱。
    /// </summary>
    public void OnAttackDirectional(int objectId, int power, int direction, int row, int col)
    {
        _battle.AssertInEventLoop();
        if (!AcceptsEvent(objectId) || _lockedBossObjects.Contains(objectId))
        {
            return;
        }

        if (DefinitionOf(objectId) is null)
        {
            return;
        }

        if (direction is < 0 or > 3 || power is < 0 or > 14 || !ValidCell(col, row))
        {
            return;
        }

        var id = _battle.AllocateMonsterBombId();
        if (id is null)
        {
            return;
        }

        _battle.Broadcast(
            new SetBomberEventPacket(
                SlotId: BombFlag.MonsterBombSlot,
                OriginGridX: row,
                OriginGridY: col,
                BombToken: id.Value,
                BombId: id.Value,
                ContextSlot: _battle.ContextSlot,
                IsSquareExplosion: 0,
                BombFlags: Math.Clamp(power, 0, 15),
                Shape: BombFlag.ShapeBeam,
                ShapeParam: direction),
            new SetBombStatePacket(id.Value, State: 0));
    }

    /// <summary>
    /// C→S op 117 kind=2（rectangle Boss 空心矩形水波）：原生 S139 shape=2 + 350ms 短引信，
    /// 由客户端原生绘制空心矩形框并自动钳制棋盘边界。
    /// </summary>
    public void OnAttackRectangle(int objectId, int distance, int row, int col)
    {
        _battle.AssertInEventLoop();
        if (!AcceptsEvent(objectId) || _lockedBossObjects.Contains(objectId))
        {
            return;
        }

        var definition = DefinitionOf(objectId);
        if (definition is null || !definition.Boss || distance is < 1 or > 14 || !ValidCell(col, row))
        {
            return;
        }

        var id = _battle.RegisterMonsterBomb(row: row, col: col, isMoving: false, fuseMs: RectangleFuseMs);
        if (id is null)
        {
            return;
        }

        _battle.Broadcast(new SetBomberEventPacket(
            SlotId: BombFlag.MonsterBombSlot,
            OriginGridX: row,
            OriginGridY: col,
            BombToken: id.Value,
            BombId: id.Value,
            ContextSlot: _battle.ContextSlot,
            IsSquareExplosion: 0,
            BombFlags: 0,
            Shape: BombFlag.ShapeHollowRect,
            ShapeParam: distance));
    }

    /// <summary>
    /// C→S op 117 kind=3（autokick 飞行水泡）：下发带落点的 S139（bombFlags = power | 0x20），
    /// 飞行 durationMs 后由 tick 发 state=1 落地；海豹系方块爆炸且落地同 tick 立即引爆，其余落地后续 2s。
    /// </summary>
    public void OnAttackProjectile(
        int objectId, int power, int srcRow, int srcCol, int dstRow, int dstCol, int durationMs, int direction)
    {
        _battle.AssertInEventLoop();
        if (!AcceptsEvent(objectId) || _lockedBossObjects.Contains(objectId))
        {
            return;
        }

        if (DefinitionOf(objectId) is null)
        {
            return;
        }

        if (power is < 0 or > 14 || durationMs is < 1 or > 10_000 || direction is < 0 or > 3)
        {
            return;
        }

        if (!ValidCell(srcCol, srcRow) || !ValidCell(dstCol, dstRow))
        {
            return;
        }

        var isSeal = CurrentStage.MapName.StartsWith("MonSeal", StringComparison.Ordinal);
        var effectivePower = isSeal ? Math.Clamp(power, 0, 15) : Math.Clamp(power + 1, 1, 15);
        var id = _battle.RegisterMonsterBomb(
            row: dstRow,
            col: dstCol,
            isMoving: true,
            fuseMs: durationMs,
            landingFuseMs: isSeal ? 0L : 2000L);
        if (id is null)
        {
            return;
        }

        _battle.Broadcast(new SetBomberEventPacket(
            SlotId: BombFlag.MonsterBombSlot,
            OriginGridX: srcRow,
            OriginGridY: srcCol,
            BombToken: id.Value,
            BombId: id.Value,
            ContextSlot: _battle.ContextSlot,
            IsSquareExplosion: isSeal ? 1 : 0,
            BombFlags: (effectivePower & 0x0F) | BombFlag.Launched,
            LandingGridX: dstRow,
            LandingGridY: dstCol,
            LaunchDirection: direction,
            Shape: BombFlag.ShapeNormal));
    }

    /// <summary>C→S op 117 kind=4（CGOSealBomb type=9 坠落触地）。</summary>
    public void OnProjectileImpact(int objectId, int power, int row, int col)
    {
        _battle.AssertInEventLoop();
        if (!AcceptsEvent(objectId) || !_projectileObjects.Contains(objectId))
        {
            return;
        }

        if (power is < 0 or > 14 || !ValidCell(col, row))
        {
            return;
        }

        var packets = new List<OutboundPacket>();
        _projectileObjects.Remove(objectId);
        _releasedObjects.Add(objectId);
        packets.Add(new MonsterDespawnPacket(objectId, 1));

        var isSeal = CurrentStage.MapName.StartsWith("MonSeal", StringComparison.Ordinal);
        var effectivePower = isSeal ? Math.Clamp(power, 0, 15) : Math.Clamp(power + 1, 1, 15);
        if (isSeal)
        {
            var id = _battle.AllocateMonsterBombId();
            if (id is not null)
            {
                packets.Add(new SetBomberEventPacket(
                    SlotId: BombFlag.MonsterBombSlot,
                    OriginGridX: row,
                    OriginGridY: col,
                    BombToken: id.Value,
                    BombId: id.Value,
                    ContextSlot: _battle.ContextSlot,
                    IsSquareExplosion: 1,
                    BombFlags: effectivePower));
                packets.Add(new SetBombStateBatchPacket([id.Value]));
            }
        }
        else
        {
            var id = _battle.RegisterMonsterBomb(row: row, col: col, isMoving: false, fuseMs: _battle.Config.Sim.BombFuseMs);
            if (id is not null)
            {
                packets.Add(new SetBomberEventPacket(
                    SlotId: BombFlag.MonsterBombSlot,
                    OriginGridX: row,
                    OriginGridY: col,
                    BombToken: id.Value,
                    BombId: id.Value,
                    ContextSlot: _battle.ContextSlot,
                    IsSquareExplosion: 0,
                    BombFlags: effectivePower));
            }
        }

        _battle.Broadcast(packets.ToArray());
    }

    /// <summary>
    /// C→S op 117 kind=6（bombMissile 碰撞自爆）：实测顺序 C114(自伤死) → C117(kind=6) → C137，
    /// 必须允许已 defeated 但尚未 released 的导弹触发单次瞬爆。
    /// </summary>
    public void OnMissileImpact(int objectId, int power, int row, int col)
    {
        _battle.AssertInEventLoop();
        if (!AcceptsEventContext(objectId) || power is < 0 or > 14 || !ValidCell(col, row))
        {
            return;
        }

        if (!_spawnedObjects.TryGetValue(objectId, out var actor))
        {
            return;
        }

        if (!string.Equals(actor.Type, "bombMissile", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(actor.Type, "bombMissile2", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (!_detonatedMissiles.Add(objectId))
        {
            return;
        }

        var id = _battle.AllocateMonsterBombId();
        if (id is null)
        {
            return;
        }

        var needsDeath = _defeatedObjects.Add(objectId);
        var packets = new List<OutboundPacket>
        {
            new SetBomberEventPacket(
                SlotId: BombFlag.MonsterBombSlot,
                OriginGridX: row,
                OriginGridY: col,
                BombToken: id.Value,
                BombId: id.Value,
                ContextSlot: _battle.ContextSlot,
                IsSquareExplosion: 1,
                BombFlags: Math.Clamp(power, 0, 15)),
            new SetBombStateBatchPacket([id.Value]),
        };
        if (needsDeath)
        {
            packets.Add(new MonsterStageEventPacket(objectId, 4));
        }

        _battle.Broadcast(packets.ToArray());
    }

    /// <summary>C→S op 155（MonsterLaserReq）→ S→C op 268（MonsterLaser）。</summary>
    public void OnLaser(
        int objectId, int row, int col, int kind, int direction, int color, int width, int length, int durationMs)
    {
        _battle.AssertInEventLoop();
        if (!AcceptsEvent(objectId) || _lockedBossObjects.Contains(objectId))
        {
            return;
        }

        var definition = DefinitionOf(objectId);
        if (definition is null ||
            !string.Equals(definition.Type, "bossRobot", StringComparison.OrdinalIgnoreCase) ||
            !ValidCell(col, row))
        {
            return;
        }

        if (kind is < 1 or > 2 || direction is < 1 or > 3 || color is < 1 or > 2 ||
            width is < 1 or > 15 || length is < 1 or > 15 || durationMs is < 1 or > 10_000)
        {
            return;
        }

        _battle.Broadcast(new MonsterLaserPacket(row, col, kind, direction, color, width, length, durationMs));
    }

    /// <summary>C→S op 168（MonsterKickReq）→ S→C op 151 event 22（海星壳踢出，80ms 去重 + 清冰冻态）。</summary>
    public void OnKick(int objectId, byte[] rawPayload18, ClientSession client)
    {
        _battle.AssertInEventLoop();
        if (!AcceptsEvent(objectId) || rawPayload18.Length != 18)
        {
            return;
        }

        var definition = DefinitionOf(objectId);
        if (definition is null ||
            !string.Equals(definition.Type, "starFishMon", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var direction = Decode1(rawPayload18[0]);
        var reportedSlot = Decode1(rawPayload18[17]);
        var slot = ResolveHumanSlot(client, reportedSlot);
        if (slot is null || direction is < 0 or > 3 || !IsHumanSlot(slot.Value))
        {
            return;
        }

        var (mapW, mapH) = MapDimensions();
        var maxPxX = mapW * 40;
        var maxPxY = mapH * 40;
        var c0 = Decode4(rawPayload18, 1);
        var c1 = Decode4(rawPayload18, 5);
        var c2 = Decode4(rawPayload18, 9);
        var c3 = Decode4(rawPayload18, 13);
        if (c0 < 0 || c0 >= maxPxX || c1 < 0 || c1 >= maxPxY)
        {
            return;
        }

        if (c2 != -1 && (c2 < 0 || c2 >= maxPxX))
        {
            return;
        }

        if (c3 != -1 && (c3 < 0 || c3 >= maxPxY))
        {
            return;
        }

        var now = _battle.NowMs();
        if (_kickRequests.TryGetValue(objectId, out var prev) &&
            prev.Payload.AsSpan().SequenceEqual(rawPayload18) && now - prev.AtMs < KickDedupeWindowMs)
        {
            return;
        }

        _kickRequests[objectId] = (rawPayload18.ToArray(), now);
        // 踢出滚动脱离锁壳态，停下后被炸必须允许重新冰冻
        _frozenObjects.Remove(objectId);

        var response = rawPayload18.ToArray();
        response[17] = (byte)(slot.Value ^ XorByteMask);
        _battle.Broadcast(new MonsterStageEventPacket(objectId, 22, EncodedPayload: response));
    }

    /// <summary>C→S op 141（MonsterDropItemReq）→ S→C op 183（MonsterDropItem），坐标序 (row, col)。</summary>
    public void OnDropItem(int itemType, int row, int col)
    {
        _battle.AssertInEventLoop();
        if (_battle.IsDestroyed || _battle.GameOverSent || TransitionPending || BoardLoadPending || !ControlGranted)
        {
            return;
        }

        if (!ValidCell(col, row))
        {
            return;
        }

        var itemSeq = _battle.AllocateDynamicItemSeq();
        _battle.Sim.Board.AddGroundItem(itemSeq: itemSeq, row: row, col: col, itemType: itemType, nowMs: _battle.NowMs());
        _battle.Broadcast(new MonsterDropItemPacket(itemSeq, itemType, row, col));
    }

    /// <summary>C→S op 131（MonsterBoardLoadedReq）：客户端换盘加载完成，下发 S136 + S178。</summary>
    public void OnBoardLoaded(ClientSession client)
    {
        _battle.AssertInEventLoop();
        if (_battle.IsDestroyed || !BoardLoadPending || BoardStartSent)
        {
            return;
        }

        if (!_battle.IsActiveClient(client))
        {
            return;
        }

        BoardStartSent = true;
        BoardLoadPending = false;
        var playTimeMs = CurrentStage.PlayTimeMs;

        var activeSlots = _battle.SlotStates.Where(s => s.HasSeat).Select(s => s.SlotId).ToArray();
        if (activeSlots.Length == 0)
        {
            activeSlots = [_chiefSlotProvider()];
        }

        var packets = new List<OutboundPacket>
        {
            new GameStartPacket(
                Peers: activeSlots.Select(s => new GameStartPeer(s)).ToArray(),
                TimerASec: (int)(playTimeMs / 1000L),
                TimerBSec: 0),
        };
        packets.AddRange(GrantInitialControlPackets());
        _battle.ResumeAfterStageTransition(playTimeMs);
        _battle.Broadcast(packets.ToArray());
        Logger?.LogInformation(
            "[Monster] 换盘加载完成，已发 GameStart + MonsterControl map={Map}", CurrentStage.MapName);
    }

    /// <summary>检查当前小关全部目标是否清空：末关触发最终胜利，中间关触发无缝换盘。</summary>
    private void CheckStageClear()
    {
        if (_battle.IsDestroyed || _battle.GameOverSent || TransitionPending || BoardLoadPending)
        {
            return;
        }

        if (_stageObjectives.Count == 0)
        {
            return;
        }

        var allCleared = _stageObjectives.All(id =>
            _defeatedObjects.Contains(id) &&
            (_releasedObjects.Contains(id) ||
             (_spawnedObjects.TryGetValue(id, out var spawned) && spawned.SettlesOnDefeat)));
        if (!allCleared)
        {
            return;
        }

        var stageSnapshot = CurrentStage;
        var nextBoardRef = MapCatalog.NextMonsterBoard(stageSnapshot.MapName);
        var nextStageSpec = nextBoardRef is null ? null : MapCatalog.Of(nextBoardRef.MapId)?.MonsterStage;
        var winnerSlot = _battle.SlotStates.FirstOrDefault(s => s.Actor is BattleActor.Human)?.SlotId
            ?? _chiefSlotProvider();

        if (nextBoardRef is null)
        {
            Logger?.LogInformation("[Monster] 最终关通关: {Map}", stageSnapshot.MapName);
            _battle.FinishMonsterVictory(winnerSlot, $"怪物关卡全部通关({stageSnapshot.MapName})");
            return;
        }

        if (nextStageSpec is null)
        {
            Logger?.LogWarning(
                "[Monster] 下一关 {Next} 缺少 StageClearScript，改按最终关结算", nextBoardRef.Name);
            _battle.FinishMonsterVictory(winnerSlot, $"怪物关通关({stageSnapshot.MapName})");
            return;
        }

        TransitionPending = true;
        // 客户端换盘时会释放旧地图但不清空活怪表；必须在发换盘包前对所有未释放怪补发 S179，
        // 防止旧怪持悬空地图指针跨关崩溃。
        var remaining = new SortedSet<int>();
        for (var id = 0; id < stageSnapshot.InitialCount; id++)
        {
            if (!_releasedObjects.Contains(id))
            {
                remaining.Add(id);
            }
        }

        foreach (var id in _spawnedObjects.Keys)
        {
            if (!_releasedObjects.Contains(id))
            {
                remaining.Add(id);
            }
        }

        foreach (var id in _projectileObjects)
        {
            if (!_releasedObjects.Contains(id))
            {
                remaining.Add(id);
            }
        }

        var despawnIds = remaining.ToArray();
        foreach (var id in despawnIds)
        {
            _releasedObjects.Add(id);
            _spawnedObjects.Remove(id);
            _projectileObjects.Remove(id);
        }

        Logger?.LogInformation(
            "[Monster] 中间关通关: {Map} -> 即将切换至 {Next} (nativeMapId={Native})",
            stageSnapshot.MapName, nextBoardRef.Name, nextBoardRef.ThemeId);
        _battle.PauseForStageTransition();
        var intermediateOutcome = new BattleSession.MatchOutcome.TeamWin(GameResultPacket.WinnerTeamHuman);
        var settlement = _battle.SettleIntermediateStage();
        var transitionPackets = new List<OutboundPacket>(despawnIds.Length + 2);
        foreach (var id in despawnIds)
        {
            transitionPackets.Add(new MonsterDespawnPacket(id, 1));
        }

        transitionPackets.Add(new InitGameResultPacket(Mode: 0, MapId: 0));
        transitionPackets.Add(_battle.BuildGameResultPacket(
            intermediateOutcome, settlement, delayMs: 500, missionClear: false));
        _battle.Broadcast(transitionPackets.ToArray());

        var waitMs = _battle.Config.MonsterStageTransitionDelayOverrideMs >= 0L
            ? _battle.Config.MonsterStageTransitionDelayOverrideMs
            : stageSnapshot.GameEndWaitMs;
        _battle.ScheduleManagedTask(waitMs, () =>
        {
            if (_battle.IsDestroyed || !TransitionPending)
            {
                return;
            }

            ResetForNextBoard(nextBoardRef.MapId, nextStageSpec);
            _onBoardChanged(nextBoardRef);
            _battle.Broadcast(new MonsterNextBoardPacket(
                NativeMapId: nextBoardRef.ThemeId,
                RandomSeed: Random.Shared.Next(0x7FFFFFFF)));
            Logger?.LogInformation(
                "[Monster] 已下发 S169 mode=2 MonsterNextBoard map={Map} nativeId={Native}",
                nextBoardRef.Name, nextBoardRef.ThemeId);
        });
    }

    private void ResetForNextBoard(int nextMapId, MonsterStageSpec nextStage)
    {
        CurrentMapId = nextMapId;
        CurrentStage = nextStage;
        ControlGranted = false;
        TransitionPending = false;
        BoardLoadPending = true;
        BoardStartSent = false;

        _releasedObjects.Clear();
        _frozenObjects.Clear();
        _shrunkenObjects.Clear();
        _defeatedObjects.Clear();
        _detonatedMissiles.Clear();
        _angryBossObjects.Clear();
        _lockedBossObjects.Clear();
        _spawnedObjects.Clear();
        _projectileObjects.Clear();
        _monsterHealth.Clear();
        _stageObjectives.Clear();
        foreach (var objective in nextStage.Objectives)
        {
            _stageObjectives.Add(objective);
        }

        _robotReady.Clear();
        _robotReadyHealth.Clear();
        _robotMergeAnnounced = false;
        _robotTransformed = false;
        _kickRequests.Clear();
        _battle.ResetDynamicItemSeq();
    }

    private static int Decode1(byte value) => value ^ XorByteMask;

    private static int Decode2(byte[] buf, int offset) =>
        (((buf[offset] << 8) | buf[offset + 1]) ^ XorShortMask);

    // 原版 ByteBuffer.wrap(buf, offset, 4).int xor XOR_INT_MASK：大端读 4B 后异或。
    private static int Decode4(byte[] buf, int offset)
    {
        var be = (buf[offset] << 24) | (buf[offset + 1] << 16) | (buf[offset + 2] << 8) | buf[offset + 3];
        return be ^ XorIntMask;
    }
}
