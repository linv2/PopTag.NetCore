using Microsoft.Extensions.Logging;
using YamlDotNet.RepresentationModel;

namespace BnbEmu.Server.Configuration;

/// <summary>
/// Config.yaml 加载（对照原 utils/ServerConfig.kt 的宽容解析语义）：
/// 键完全兼容、未知键忽略、缺省/空文件/解析失败回落默认值、单字段类型错误只回落该字段并告警。
/// 覆盖顺序（后者优先）：代码默认值 &lt; Config.yaml &lt; 环境变量（BNBEMU_*，见 ApplyEnvironmentOverrides）。
/// 原版无环境变量覆盖，此层为 .NET 版新增，部署时免改文件；不设环境变量时行为与原版一致。
/// </summary>
public static class ConfigLoader
{
    public const string DefaultPath = "Config.yaml";

    /// <summary>从工作目录 Config.yaml 加载（原版约定：必须在项目根目录启动）；文件缺失回落默认。</summary>
    public static AppConfig Load(string path = DefaultPath, ILogger? logger = null)
    {
        AppConfig config;
        if (!File.Exists(path))
        {
            logger?.LogInformation("[Config] 未找到 {Path}，使用默认单机配置", Path.GetFullPath(path));
            config = new AppConfig();
        }
        else
        {
            try
            {
                config = ParseYaml(File.ReadAllText(path), path, logger);
                logger?.LogInformation(
                    "[Config] 已加载 {Path} | debugMode={DebugMode} showDecValue={ShowDecValue} db={Db} defaultLucci={Lucci} defaultLevel={Level}",
                    path, config.DebugMode, config.ShowDecValue, config.Database.Path,
                    config.Player.DefaultLucci, config.Player.DefaultLevel);
            }
            catch (Exception ex)
            {
                logger?.LogWarning("[Config] 解析 {Path} 失败，回落默认配置: {Message}", path, ex.Message);
                config = new AppConfig();
            }
        }

        return ApplyEnvironmentOverrides(config, logger);
    }

    /// <summary>解析 YAML 文本（测试与内联配置用），语义同 <see cref="Load"/> 的文件解析段。</summary>
    public static AppConfig ParseYaml(string yamlText, string sourceName = DefaultPath, ILogger? logger = null)
    {
        if (string.IsNullOrWhiteSpace(yamlText))
        {
            return new AppConfig();
        }

        var stream = new YamlStream();
        stream.Load(new StringReader(yamlText));
        if (stream.Documents.Count == 0 || stream.Documents[0].RootNode is YamlScalarNode { Value: null or "~" })
        {
            return new AppConfig();
        }

        if (stream.Documents[0].RootNode is not YamlMappingNode root)
        {
            logger?.LogWarning("[Config] {Source} 根节点不是 YAML Map，回落默认配置", sourceName);
            return new AppConfig();
        }

        var defaults = new AppConfig();
        var database = ChildMap(root, "database");
        var player = ChildMap(root, "player");
        var battle = ChildMap(root, "battle");
        var network = ChildMap(root, "network");
        var room = ChildMap(root, "room");
        var gm = ChildMap(root, "gm");

        return new AppConfig
        {
            DebugMode = Bool(root, "debugMode", defaults.DebugMode, sourceName, logger),
            ShowDecValue = Bool(root, "showDecValue", defaults.ShowDecValue, sourceName, logger),
            Database = new DatabaseConfig
            {
                Path = Str(database, "path", defaults.Database.Path),
            },
            Player = new PlayerDefaultsConfig
            {
                DefaultLucci = Int(player, "defaultLucci", defaults.Player.DefaultLucci, sourceName, logger),
                DefaultCash = Int(player, "defaultCash", defaults.Player.DefaultCash, sourceName, logger),
                DefaultLevel = Int(player, "defaultLevel", defaults.Player.DefaultLevel, sourceName, logger),
            },
            Battle = ParseBattle(battle, defaults.Battle, sourceName, logger),
            Network = new NetworkConfig
            {
                ServerIp = Str(network, "serverIp", defaults.Network.ServerIp),
                BattleUdpHost = Str(network, "battleUdpHost", defaults.Network.BattleUdpHost),
                BattleUdpBasePort = Math.Clamp(
                    Int(network, "battleUdpBasePort", defaults.Network.BattleUdpBasePort, sourceName, logger),
                    1024, 65500),
            },
            Room = new RoomConfig
            {
                AutoBotCount = Math.Clamp(Int(room, "autoBotCount", defaults.Room.AutoBotCount, sourceName, logger), 0, 7),
                AutoBotBrain = Str(room, "autoBotBrain", defaults.Room.AutoBotBrain),
                AutoBotBomber = Math.Clamp(Int(room, "autoBotBomber", defaults.Room.AutoBotBomber, sourceName, logger), 0, 32),
            },
            Gm = new GmConfig
            {
                Enabled = Bool(gm, "enabled", defaults.Gm.Enabled, sourceName, logger),
                Host = Str(gm, "host", defaults.Gm.Host),
                Port = Math.Clamp(Int(gm, "port", defaults.Gm.Port, sourceName, logger), 1, 65535),
                Token = Str(gm, "token", defaults.Gm.Token, allowBlank: true),
            },
        };
    }

    private static BattleConfig ParseBattle(
        YamlMappingNode? map, BattleConfig defaults, string sourceName, ILogger? logger) => new()
    {
        Sim = defaults.Sim with
        {
            BombFuseMs = Long(map, "bombFuseMs", defaults.Sim.BombFuseMs, sourceName, logger),
            LaunchedBombActivationDelayMs = Long(
                map, "launchedBombActivationDelayMs", defaults.Sim.LaunchedBombActivationDelayMs, sourceName, logger),
            MatchTimeoutMs = Long(map, "matchTimeoutMs", defaults.Sim.MatchTimeoutMs, sourceName, logger),
            GameOverDelayMs = Long(map, "gameOverDelayMs", defaults.Sim.GameOverDelayMs, sourceName, logger),
            EnableDeathItemDrop = Bool(map, "enableDeathItemDrop", defaults.Sim.EnableDeathItemDrop, sourceName, logger),
            DeathDropPercent = Int(map, "deathDropPercent", defaults.Sim.DeathDropPercent, sourceName, logger),
        },
        ResultReturnDelayMs = Long(map, "resultReturnDelayMs", defaults.ResultReturnDelayMs, sourceName, logger),
        ReenterRoomAfterBack = Bool(map, "reenterRoomAfterBack", defaults.ReenterRoomAfterBack, sourceName, logger),
        MovableBoxDedupeWindowMs = Long(map, "movableBoxDedupeWindowMs", defaults.MovableBoxDedupeWindowMs, sourceName, logger),
        BombMoveDedupeWindowMs = Long(map, "bombMoveDedupeWindowMs", defaults.BombMoveDedupeWindowMs, sourceName, logger),
        DartDetonationMaxDelayMs = Long(map, "dartDetonationMaxDelayMs", defaults.DartDetonationMaxDelayMs, sourceName, logger),
        WinExpAfter = Int(map, "winExpAfter", defaults.WinExpAfter, sourceName, logger),
        LoseExpAfter = Int(map, "loseExpAfter", defaults.LoseExpAfter, sourceName, logger),
        DrawExpAfter = Int(map, "drawExpAfter", defaults.DrawExpAfter, sourceName, logger),
        WinLucci = Int(map, "winLucci", defaults.WinLucci, sourceName, logger),
        LoseLucci = Int(map, "loseLucci", defaults.LoseLucci, sourceName, logger),
        DrawLucci = Int(map, "drawLucci", defaults.DrawLucci, sourceName, logger),
    };

    /// <summary>
    /// 环境变量覆盖（优先级最高）：BNBEMU_DEBUG_MODE / BNBEMU_SHOW_DEC_VALUE / BNBEMU_DATABASE_PATH /
    /// BNBEMU_SERVER_IP / BNBEMU_BATTLE_UDP_HOST / BNBEMU_BATTLE_UDP_BASE_PORT /
    /// BNBEMU_GM_ENABLED / BNBEMU_GM_HOST / BNBEMU_GM_PORT / BNBEMU_GM_TOKEN。
    /// 值解析失败时忽略该项并告警（token 永不入日志）。
    /// </summary>
    public static AppConfig ApplyEnvironmentOverrides(AppConfig config, ILogger? logger = null)
    {
        string? Env(string name) => Environment.GetEnvironmentVariable(name);

        if (Env("BNBEMU_DEBUG_MODE") is { } debug && TryParseBool(debug, out var debugValue))
        {
            config = config with { DebugMode = debugValue };
        }

        if (Env("BNBEMU_SHOW_DEC_VALUE") is { } showDec && TryParseBool(showDec, out var showDecValue))
        {
            config = config with { ShowDecValue = showDecValue };
        }

        if (Env("BNBEMU_DATABASE_PATH") is { Length: > 0 } dbPath)
        {
            config = config with { Database = config.Database with { Path = dbPath } };
        }

        if (Env("BNBEMU_SERVER_IP") is { Length: > 0 } serverIp)
        {
            config = config with { Network = config.Network with { ServerIp = serverIp } };
        }

        if (Env("BNBEMU_BATTLE_UDP_HOST") is { Length: > 0 } udpHost)
        {
            config = config with { Network = config.Network with { BattleUdpHost = udpHost } };
        }

        if (Env("BNBEMU_BATTLE_UDP_BASE_PORT") is { } udpPortRaw
            && int.TryParse(udpPortRaw.Trim(), out var udpPort))
        {
            config = config with
            {
                Network = config.Network with { BattleUdpBasePort = Math.Clamp(udpPort, 1024, 65500) },
            };
        }

        var gm = config.Gm;
        if (Env("BNBEMU_GM_ENABLED") is { } gmEnabled && TryParseBool(gmEnabled, out var gmEnabledValue))
        {
            gm = gm with { Enabled = gmEnabledValue };
        }

        if (Env("BNBEMU_GM_HOST") is { Length: > 0 } gmHost)
        {
            gm = gm with { Host = gmHost };
        }

        if (Env("BNBEMU_GM_PORT") is { } gmPortRaw && int.TryParse(gmPortRaw.Trim(), out var gmPort))
        {
            gm = gm with { Port = Math.Clamp(gmPort, 1, 65535) };
        }

        if (Env("BNBEMU_GM_TOKEN") is { } gmToken)
        {
            gm = gm with { Token = gmToken };
        }

        if (!ReferenceEquals(gm, config.Gm))
        {
            config = config with { Gm = gm };
        }

        return config;
    }

    private static bool TryParseBool(string raw, out bool value)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "true" or "yes" or "on" or "1":
                value = true;
                return true;
            case "false" or "no" or "off" or "0":
                value = false;
                return true;
            default:
                value = false;
                return false;
        }
    }

    private static YamlMappingNode? ChildMap(YamlMappingNode? parent, string key)
    {
        if (parent is null)
        {
            return null;
        }

        foreach (var (k, v) in parent.Children)
        {
            if (k is YamlScalarNode { Value: var name } && name == key)
            {
                return v as YamlMappingNode;
            }
        }

        return null;
    }

    private static string? Scalar(YamlMappingNode? map, string key)
    {
        if (map is null)
        {
            return null;
        }

        foreach (var (k, v) in map.Children)
        {
            if (k is YamlScalarNode { Value: var name } && name == key)
            {
                return v is YamlScalarNode scalar && scalar.Value is not (null or "~") ? scalar.Value : null;
            }
        }

        return null;
    }

    private static bool Bool(YamlMappingNode? map, string key, bool fallback, string sourceName, ILogger? logger)
    {
        var raw = Scalar(map, key);
        if (raw is null)
        {
            return fallback;
        }

        if (TryParseBool(raw, out var value))
        {
            return value;
        }

        logger?.LogWarning("[Config] {Source} 字段 {Key}='{Raw}' 不是有效布尔值，回落默认 {Default}",
            sourceName, key, raw, fallback);
        return fallback;
    }

    private static int Int(YamlMappingNode? map, string key, int fallback, string sourceName, ILogger? logger)
    {
        var raw = Scalar(map, key);
        if (raw is null)
        {
            return fallback;
        }

        if (int.TryParse(raw.Trim(), out var value))
        {
            return value;
        }

        logger?.LogWarning("[Config] {Source} 字段 {Key}='{Raw}' 不是有效整数，回落默认 {Default}",
            sourceName, key, raw, fallback);
        return fallback;
    }

    private static long Long(YamlMappingNode? map, string key, long fallback, string sourceName, ILogger? logger)
    {
        var raw = Scalar(map, key);
        if (raw is null)
        {
            return fallback;
        }

        if (long.TryParse(raw.Trim(), out var value))
        {
            return value;
        }

        logger?.LogWarning("[Config] {Source} 字段 {Key}='{Raw}' 不是有效长整数，回落默认 {Default}",
            sourceName, key, raw, fallback);
        return fallback;
    }

    private static string Str(YamlMappingNode? map, string key, string fallback, bool allowBlank = false)
    {
        var raw = Scalar(map, key);
        if (raw is null || (!allowBlank && string.IsNullOrWhiteSpace(raw)))
        {
            return fallback;
        }

        return raw;
    }
}
