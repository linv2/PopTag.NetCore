// 移植自 BnbEmu main/kotlin/bnbemu/server/ChatDebugCommands.kt（基线 e5f5491），逐函数对照。
// 回执文本保持英文：EN 客户端非 ASCII 显示乱码；代码注释为简体中文。
using System.Text.RegularExpressions;
using BnbEmu.Server.Data;
using BnbEmu.Server.Domain;
using BnbEmu.Server.Game.Bot;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets;
using BnbEmu.Server.Packets.Battle;
using BnbEmu.Server.Packets.Room;
using BnbEmu.Server.Packets.User;

namespace BnbEmu.Server.Game;

/// <summary>
/// 聊天调试命令（! # @ ~ 前缀；/ 开头会被客户端本地吃掉，不处理）。
/// 必须在游戏逻辑线程调用（handler 已投递到 GameExecutor）。
/// </summary>
public static class ChatDebugCommands
{
    private static readonly char[] Prefixes = ['!', '#', '@', '~'];

    // 坐骑道具名 → itemType
    private static readonly IReadOnlyDictionary<string, int> RideItems = new Dictionary<string, int>
    {
        ["airship"] = 25,
        ["owl"] = 26,
        ["turtle"] = 27,
        ["turtle0"] = 27,
        ["turtle1"] = 28,
        ["airshipbroken"] = 29,
        ["octopus"] = 30,
        ["octopus0"] = 30,
        ["octopus1"] = 31,
        ["railcar"] = 32,
        ["chicken"] = 33,
        ["kart"] = 34,
        ["kart0"] = 35,
        ["tank"] = 36,
        ["larva"] = 37,
    };

    private sealed class Args
    {
        private readonly string[] _parts;

        public Args(string raw)
        {
            _parts = raw.Split([',', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        }

        public bool Has(int index) => index >= 0 && index < _parts.Length;

        public string Str(int index) =>
            Has(index) ? _parts[index] : throw new InvalidOperationException($"missing arg {index + 1}");

        public int Int(int index)
        {
            var text = Str(index);
            return int.TryParse(text, out var value)
                ? value
                : throw new InvalidOperationException($"arg {index + 1} is not a number: {text}");
        }

        public int Int(int index, int fallback) => Has(index) ? Int(index) : fallback;

        public IReadOnlyList<int> Ints()
        {
            if (_parts.Length == 0)
            {
                throw new InvalidOperationException("missing slot list");
            }

            return _parts.Select((_, i) => Int(i)).ToArray();
        }
    }

    private sealed class CommandContext
    {
        public CommandContext(GameContext game, ClientSession client, string rawArgs)
        {
            Game = game;
            Client = client;
            RawArgs = rawArgs;
            Args = new Args(rawArgs);
            Room = client.Room as Room ??
                   game.AllRooms().FirstOrDefault(r =>
                       r.Slots.Any(s => ReferenceEquals(s.HumanClient, client)));
        }

        public GameContext Game { get; }

        public ClientSession Client { get; }

        public string RawArgs { get; }

        public Args Args { get; }

        public Room? Room { get; }

        public BattleSession? Battle => Room?.Battle;

        public void Reply(string text) =>
            Client.Send(new ChatMessagePacket(ChatLine.SystemChatSender, text));

        public BattleSession BattleOrFail() =>
            Battle ?? throw new InvalidOperationException("not in a battle (no active room)");

        public BattleSlotState RequireSeat(int slotId)
        {
            var battle = BattleOrFail();
            var seat = battle.SlotState(slotId);
            if (seat is null || !seat.HasSeat)
            {
                throw new InvalidOperationException($"slot {slotId} has no seat in this battle");
            }

            return seat;
        }
    }

    private sealed record Command(string Name, string Usage, string Description, Action<CommandContext> Run);

    // 注册顺序即 !help 输出顺序
    private static readonly IReadOnlyList<Command> Commands =
    [
        new("die", "<slot...>", "kill slots", ctx =>
        {
            var slots = ctx.Args.Ints();
            foreach (var slot in slots)
            {
                ctx.RequireSeat(slot);
            }

            ctx.BattleOrFail().BroadcastDeathList(slots, debug: true);
            ctx.Reply($"die: slots {string.Join(",", slots)}");
        }),
        new("trap", "<slot>", "trap slot in bubble", ctx =>
        {
            var slot = ctx.Args.Int(0);
            var seat = ctx.RequireSeat(slot);
            var battle = ctx.BattleOrFail();
            var ok = seat.Actor is BattleActor.ServerBot
                ? battle.TrapBotSlot(slot, seat.PosX, seat.PosY)
                : battle.TrapBomber(slot, seat.PosX, seat.PosY);
            if (!ok)
            {
                throw new InvalidOperationException($"trap failed for slot {slot}");
            }

            ctx.Reply($"trap: slot {slot} at ({seat.PosX},{seat.PosY})");
        }),
        new("free", "<slot> [saverSlot]", "free trapped slot", ctx =>
        {
            var slot = ctx.Args.Int(0);
            ctx.RequireSeat(slot);
            var saver = ctx.Args.Int(1, -1);
            if (!ctx.BattleOrFail().FreeBomber(slot, saver))
            {
                throw new InvalidOperationException($"free failed for slot {slot}");
            }

            ctx.Reply($"free: slot {slot}");
        }),
        new("shield", "<slot>", "activate shield", ctx =>
        {
            var slot = ctx.Args.Int(0);
            ctx.RequireSeat(slot);
            ctx.BattleOrFail().SetBomberState(slot, BomberState.Shield, -1, -1);
            ctx.Reply($"shield: slot {slot}");
        }),
        new("detonate", "[slot]", "detonate remote bomb", ctx =>
        {
            int slot;
            if (ctx.Args.Has(0))
            {
                slot = ctx.Args.Int(0);
            }
            else
            {
                var room = ctx.Room ?? throw new InvalidOperationException("not in a room");
                slot = Enumerable.Range(0, room.Slots.Length)
                    .FirstOrDefault(i => ReferenceEquals(room.Slots[i].HumanClient, ctx.Client), -1);
                if (slot < 0)
                {
                    throw new InvalidOperationException("cannot find your slot");
                }
            }

            ctx.RequireSeat(slot);
            ctx.BattleOrFail().DetonateRemoteBomb(slot);
            ctx.Reply($"detonate: slot {slot}");
        }),
        new("st", "<state> <slot> [x y]", "send SetBomberState", ctx =>
        {
            var state = ctx.Args.Int(0);
            var slot = ctx.Args.Int(1);
            if (state is < 0 or > 13)
            {
                throw new InvalidOperationException($"state {state} out of range 0..13");
            }

            ctx.RequireSeat(slot);
            var x = ctx.Args.Int(2, -1);
            var y = ctx.Args.Int(3, -1);
            ctx.BattleOrFail().SetBomberState(slot, state, x, y);
            ctx.Reply($"st: state {state} slot {slot} ({x},{y})");
        }),
        new("notice", "<text>", "broadcast stage notice", ctx =>
        {
            var text = ctx.RawArgs.Trim();
            if (text.Length == 0 || text.Length > 120)
            {
                throw new InvalidOperationException("notice text must be 1..120 chars");
            }

            var targets = ctx.Room?.UniqueClients.ToArray() ?? [ctx.Client];
            foreach (var target in targets)
            {
                target.Send(new StageNoticePacket(text));
            }

            ctx.Reply($"notice: sent to {targets.Length} client(s)");
        }),
        new("char", "<id>", "force set current bomber", ctx =>
            ForceSetCurrentBomber(ctx.Game, ctx.Client, ctx.Args.Int(0))),
        new("ride", "<vehicle> [row col]", "spawn ride item", SpawnRideItem),
        new("bot", "<add|team|ready|trap|kill|brains> ...", "server bot control", BotCommand),
        new("help", "", "list debug commands", ctx =>
        {
            ctx.Reply("Debug commands:");
            foreach (var command in Commands!)
            {
                ctx.Reply($"!{command.Name} {command.Usage} - {command.Description}".Trim());
            }
        }),
    ];

    /// <summary>分发聊天文本；不是调试命令返回 false，已处理（含未知命令/报错回执）返回 true。</summary>
    public static bool Dispatch(GameContext game, ClientSession client, string text)
    {
        var trimmed = text.Trim();
        if (trimmed.Length == 0 || !Prefixes.Contains(trimmed[0]))
        {
            return false;
        }

        var body = trimmed.TrimStart(Prefixes).TrimStart();
        if (body.Length == 0)
        {
            return false;
        }

        var splitAt = body.IndexOfAny([' ', '\t']);
        var name = (splitAt < 0 ? body : body[..splitAt]).ToLowerInvariant();
        var rawArgs = splitAt < 0 ? "" : body[(splitAt + 1)..].Trim();
        var command = Commands.FirstOrDefault(c => c.Name == name);
        var ctx = new CommandContext(game, client, rawArgs);
        if (command is null)
        {
            ctx.Reply($"Unknown command:!{name} (type!help)");
            return true;
        }

        try
        {
            command.Run(ctx);
        }
        catch (Exception ex)
        {
            ctx.Reply($"!{name}: {ex.Message}");
        }

        return true;
    }

    /// <summary>强制切换当前角色并同步 op 20/105（!char 命令与 GM 共用）。</summary>
    public static void ForceSetCurrentBomber(GameContext game, ClientSession client, int bomber)
    {
        void Reply(string text) => client.Send(new ChatMessagePacket(ChatLine.SystemChatSender, text));

        if (bomber is < 0 or > DomainConstants.MaxBomberId)
        {
            Reply($"char: bomber {bomber} out of range 0..{DomainConstants.MaxBomberId}");
            return;
        }

        var player = game.Players.CurrentPlayer(client);
        if (player is null)
        {
            Reply("char: no player bound to this connection");
            return;
        }

        var before = player.Bomber;
        game.Players.SelectBomber(player.UserId, bomber);
        player.Bomber = bomber;

        var room = client.Room as Room ??
                   game.AllRooms().FirstOrDefault(r =>
                       r.Slots.Any(s => ReferenceEquals(s.HumanClient, client) || s.HumanUserId == player.UserId));
        var slotIdx = room is null
            ? -1
            : Enumerable.Range(0, room.Slots.Length).FirstOrDefault(
                i => ReferenceEquals(room.Slots[i].HumanClient, client) ||
                     room.Slots[i].HumanUserId == player.UserId,
                -1);
        if (room is not null && slotIdx >= 0)
        {
            room.Slots[slotIdx].Bomber = bomber;
        }

        // 必须带 lucci，否则客户端清零显示
        client.Send(new UserDynamicInfoPacket(
            Bomber: bomber,
            Level: player.Level,
            Lucci: player.Lucci,
            Win: player.Win,
            Lose: player.Lose,
            Draw: player.Draw));

        string where;
        if (room is null || slotIdx < 0)
        {
            where = "not in a room, op105 skipped";
        }
        else if (ClientStageRules.RoomStageIds.Contains(client.Stage))
        {
            var packet = new SlotBomberPacket(slotIdx, bomber);
            if (room.UniqueClients.Count > 0)
            {
                room.BC(packet);
            }
            else
            {
                client.Send(packet);
            }

            where = $"room stage broadcast op105 slot {slotIdx}";
        }
        else if (client.Stage == (int)ClientStage.Game)
        {
            where = "in battle, op105 skipped";
        }
        else
        {
            where = $"stage {client.Stage}, op105 skipped";
        }

        Reply(
            $"char: {before} ({BomberLabel(before)}) -> {bomber} ({BomberLabel(bomber)}), " +
            $"server bomber={player.Bomber}, equips={player.Equips.Count}, op20 sent, {where}");
        if (!Enum.IsDefined(typeof(CharacterType), bomber))
        {
            Reply($"char: warning bomber {bomber} is not a known CharacterType");
        }
    }

    private static string BomberLabel(int bomber) =>
        Enum.IsDefined(typeof(CharacterType), bomber)
            ? ((CharacterType)bomber).ToString()
            : "undefined";

    private static void SpawnRideItem(CommandContext ctx)
    {
        var battle = ctx.BattleOrFail();
        var room = ctx.Room ?? throw new InvalidOperationException("not in a room");
        var slot = Enumerable.Range(0, room.Slots.Length)
            .FirstOrDefault(i => ReferenceEquals(room.Slots[i].HumanClient, ctx.Client), -1);
        if (slot < 0)
        {
            throw new InvalidOperationException("cannot find your slot");
        }

        var seat = ctx.RequireSeat(slot);
        var spec = ctx.Args.Str(0).ToLowerInvariant();
        int itemType;
        if (RideItems.TryGetValue(spec, out var named))
        {
            itemType = named;
        }
        else if (int.TryParse(spec, out var numeric) && RideItems.Values.Contains(numeric))
        {
            itemType = numeric;
        }
        else
        {
            throw new InvalidOperationException(
                $"unknown ride '{spec}', known: {string.Join(",", RideItems.Keys.OrderBy(k => k))}");
        }

        var hasRow = ctx.Args.Has(1);
        var hasCol = ctx.Args.Has(2);
        if (hasRow != hasCol)
        {
            throw new InvalidOperationException("row and col must be given together");
        }

        var row = hasRow ? ctx.Args.Int(1) : seat.GridX;
        var col = hasCol ? ctx.Args.Int(2) : seat.GridY;
        if (row is < 0 or > 12 || col is < 0 or > 14 ||
            MapCatalog.Of(room.ActiveMapId)?.ContainsCell(col, row) == false)
        {
            throw new InvalidOperationException($"cell ({row},{col}) out of map");
        }

        var itemSeq = battle.AllocateDynamicItemSeq();
        battle.Sim.Board.AddGroundItem(itemSeq: itemSeq, row: row, col: col, itemType: itemType, nowMs: battle.NowMs());
        battle.Broadcast(new DynamicItemDropPacket(
            ItemId: itemType,
            SourceX: col * 40 + 20,
            SourceY: row * 40 + 39,
            Drops: [new ItemDropEntry(itemSeq, row, col)]));
        ctx.Reply($"ride: {spec} type {itemType} at ({row},{col}) seq {itemSeq}");
        if (!hasRow && row == 0 && col == 0)
        {
            ctx.Reply("ride: note position not reported yet, spawned at (0,0)");
        }
    }

    private static void BotCommand(CommandContext ctx)
    {
        var sub = ctx.Args.Has(0) ? ctx.Args.Str(0).ToLowerInvariant() : "";
        switch (sub)
        {
            case "brains":
                ctx.Reply($"bot brains: {string.Join(",", BotBrainRegistry.RegisteredIds().OrderBy(x => x))}");
                return;
            case "add":
            {
                var room = ctx.Room ?? throw new InvalidOperationException("not in a room");
                if (!room.IsNormalPvp)
                {
                    throw new InvalidOperationException("bot add only works in normal PvP rooms");
                }

                if (room.Battle is not null)
                {
                    throw new InvalidOperationException("battle already started");
                }

                var count = Math.Clamp(ctx.Args.Int(1, 1), 1, 7);
                var brain = (ctx.Args.Has(2) ? ctx.Args.Str(2) : TacticalBotBrain.BrainId).ToLowerInvariant();
                if (!BotBrainRegistry.Exists(brain))
                {
                    throw new InvalidOperationException($"unknown brain '{brain}' (try !bot brains)");
                }

                var seated = new List<int>();
                for (var i = 0; i < count; i++)
                {
                    var slot = room.AddServerBot(brainId: brain, bomber: (int)CharacterType.PoshEvie);
                    if (slot is null)
                    {
                        break;
                    }

                    seated.Add(slot.Value);
                }

                if (seated.Count == 0)
                {
                    throw new InvalidOperationException("no free slot for bot");
                }

                ctx.Reply($"bot add: slots {string.Join(",", seated)} brain {brain}");
                return;
            }
            case "team":
            {
                var room = ctx.Room ?? throw new InvalidOperationException("not in a room");
                var slot = ctx.Args.Int(1);
                RequireBotSlot(room, slot);
                var color = ctx.Args.Int(2);
                room.SetSlotColor(slot, color);
                ctx.Reply($"bot team: slot {slot} color {color}");
                return;
            }
            case "ready":
            {
                var room = ctx.Room ?? throw new InvalidOperationException("not in a room");
                var slot = ctx.Args.Int(1);
                RequireBotSlot(room, slot);
                var ready = ctx.Args.Int(2, 1) != 0;
                room.SetSlotReady(slot, ready);
                ctx.Reply($"bot ready: slot {slot} ready {ready}");
                return;
            }
            case "trap":
            {
                var slot = ctx.Args.Int(1);
                var seat = ctx.RequireSeat(slot);
                if (seat.Actor is not BattleActor.ServerBot)
                {
                    throw new InvalidOperationException($"slot {slot} is not a server bot");
                }

                if (!ctx.BattleOrFail().TrapBotSlot(slot, seat.PosX, seat.PosY))
                {
                    throw new InvalidOperationException($"trap failed for slot {slot}");
                }

                ctx.Reply($"bot trap: slot {slot}");
                return;
            }
            case "kill":
            {
                var slot = ctx.Args.Int(1);
                var seat = ctx.RequireSeat(slot);
                if (seat.Actor is not BattleActor.ServerBot)
                {
                    throw new InvalidOperationException($"slot {slot} is not a server bot");
                }

                ctx.BattleOrFail().OnBomberDie(slot);
                ctx.Reply($"bot kill: slot {slot}");
                return;
            }
            default:
                throw new InvalidOperationException(
                    $"unknown bot subcommand '{sub}', use add|team|ready|trap|kill|brains");
        }
    }

    private static void RequireBotSlot(Room room, int slot)
    {
        if (slot < 0 || slot >= room.Slots.Length || room.Slots[slot].Occupant is not SlotOccupant.ServerBot)
        {
            throw new InvalidOperationException($"slot {slot} is not a server bot");
        }
    }
}
