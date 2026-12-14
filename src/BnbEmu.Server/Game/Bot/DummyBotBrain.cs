// 移植自 BnbEmu main/kotlin/bnbemu/server/bot/DummyBotBrain.kt（基线 e5f5491），逐函数对照，数值/随机/时序语义与原版一致。
using System;
using BnbEmu.Server.Game.Sim;

namespace BnbEmu.Server.Game.Bot;

//
// 第一阶段协议冒烟用极简脚本大脑：
// - 房间阶段：自动准备；
// - 对局阶段：按固定节拍在原地小范围来回踱步，并每隔一段间隔放一颗水泡。
//
// 仅依赖 [BattleObservationView] / [BotBattleIntent]，完全不接触协议与网络层，
// 走零堆分配路径，可直接用于在线对战、高速无头压测与进化基线对照。
//
public sealed class DummyBotBrain : BotBrain {
    private readonly long _stepPeriodMs;

    private readonly long _bombIntervalMs;

    public DummyBotBrain(long stepPeriodMs = 1_200L, long bombIntervalMs = 4_500L) {
        _stepPeriodMs = stepPeriodMs;
        _bombIntervalMs = bombIntervalMs;
        Id = BotBrainRegistry.DefaultBrainId;
        _lastBombAtMs = -1L;
        _activeDir = BotMoveDirection.None;
        _targetRow = -1;
        _targetCol = -1;
        _lastPosX = int.MinValue;
        _lastPosY = int.MinValue;
        _stalledTicks = 0;
    }

    public string Id { get; }

    private long _lastBombAtMs;

    private BotMoveDirection _activeDir;

    private int _targetRow;

    private int _targetCol;

    private int _lastPosX;

    private int _lastPosY;

    private int _stalledTicks;

    public void Reset() {
        _lastBombAtMs = -1L;
        _activeDir = BotMoveDirection.None;
        _targetRow = -1;
        _targetCol = -1;
        _lastPosX = int.MinValue;
        _lastPosY = int.MinValue;
        _stalledTicks = 0;
    }

    public BotRoomIntent DecideRoom(BotRoomObservation obs) => (!obs.SelfReady ? new BotRoomIntent(ready: true) : new BotRoomIntent());

    public BotBattleIntent DecideBattle(BattleObservationView obs) {
        if (!obs.SelfHasSeat || !obs.SelfIsAlive || obs.SelfIsTrapped) {
            ClearMoveTarget();
            return _idleIntent;
        }
        var selfPosX = obs.SelfPosX;
        var selfPosY = obs.SelfPosY;
        var selfRow = obs.SelfGridRow;
        var selfCol = obs.SelfGridCol;
        if (_activeDir != BotMoveDirection.None && _targetRow >= 0 && _targetCol >= 0) {
            var targetX = _targetCol * CellPx;
            var targetY = _targetRow * CellPx + CellOffsetY;
            var reachedTarget = ((Func<bool>)(() => {
            var whenSubject = _activeDir;
            if (whenSubject == BotMoveDirection.Right) {
            return selfPosX >= targetX;
            }
            if (whenSubject == BotMoveDirection.Left) {
            return selfPosX <= targetX;
            }
            if (whenSubject == BotMoveDirection.Down) {
            return selfPosY >= targetY;
            }
            if (whenSubject == BotMoveDirection.Up) {
            return selfPosY <= targetY;
            }
            if (whenSubject == BotMoveDirection.None) {
            return true;
            }
            throw new InvalidOperationException();
            }))();
            var notYetInTargetCell = selfRow != _targetRow || selfCol != _targetCol;
            var targetBlockedBeforeEntry = notYetInTargetCell && !obs.IsWalkableCell(_targetRow, _targetCol);
            if (selfPosX == _lastPosX && selfPosY == _lastPosY) {
                _stalledTicks++;
            } else {
                _stalledTicks = 0;
            }
            if (reachedTarget || targetBlockedBeforeEntry || _stalledTicks >= MaxStalledTicks) {
                ClearMoveTarget();
            }
        }
        if (_activeDir == BotMoveDirection.None) {
            var cycle = (int)(((obs.ElapsedMs / Math.Max(_stepPeriodMs, 100L)) % 4L));
            // 优先走当前节拍方向，若前方有墙/方块/水泡则顺延选一个可通行邻格并锁定走完一整格
            var chosen = BotMoveDirection.None;
            for (int offset = 0, offsetLimit = 4; offset < offsetLimit; offset++) {
                var d = _orderedDirs[(cycle + offset) & 3];
                if (obs.IsWalkableCell(selfRow + d.Dy, selfCol + d.Dx)) {
                    chosen = d;
                    break;
                }
            }
            if (chosen != BotMoveDirection.None) {
                _activeDir = chosen;
                _targetRow = selfRow + chosen.Dy;
                _targetCol = selfCol + chosen.Dx;
                _stalledTicks = 0;
            }
        }
        _lastPosX = selfPosX;
        _lastPosY = selfPosY;
        var dir = _activeDir;
        var canPlaceHere = !obs.IsCellBlocked(selfRow, selfCol) && !obs.HasBombAt(selfRow, selfCol);
        var shouldBomb = (_bombIntervalMs > 0L && canPlaceHere ? (_lastBombAtMs < 0L ? ((Func<bool>)(() => {
        if (obs.ElapsedMs >= 1_500L) {
        _lastBombAtMs = obs.NowMs;
        return true;
        } else {
        return false;
        }
        }))() : ((Func<bool>)(() => {
        if (obs.NowMs - _lastBombAtMs >= _bombIntervalMs) {
        _lastBombAtMs = obs.NowMs;
        return true;
        } else {
        return false;
        }
        }))()) : false);
        return CachedIntent(dir, shouldBomb);
    }

    private void ClearMoveTarget() {
        _activeDir = BotMoveDirection.None;
        _targetRow = -1;
        _targetCol = -1;
        _stalledTicks = 0;
    }

    private const int CellPx = 40;

    private const int CellOffsetY = CellPx - 1;

    private const int MaxStalledTicks = 2;

    private static readonly BotMoveDirection[] _orderedDirs = new[] { BotMoveDirection.Right, BotMoveDirection.Down, BotMoveDirection.Left, BotMoveDirection.Up };

    private static readonly BotBattleIntent _idleIntent = new BotBattleIntent(BotMoveDirection.None, false);

    private static readonly BotBattleIntent[] _intentsNoBomb = Enumerable.Range(0, 5).Select(it => new BotBattleIntent(BotMoveDirection.Entries[it], false)).ToArray();

    private static readonly BotBattleIntent[] _intentsWithBomb = Enumerable.Range(0, 5).Select(it => new BotBattleIntent(BotMoveDirection.Entries[it], true)).ToArray();

    private static BotBattleIntent CachedIntent(BotMoveDirection dir, bool placeBomb) => (placeBomb ? _intentsWithBomb[dir.Ordinal] : _intentsNoBomb[dir.Ordinal]);
}
