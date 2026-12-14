using BnbEmu.Server.Configuration;
using Xunit;

namespace BnbEmu.Server.Tests.Configuration;

/// <summary>Config.yaml 兼容解析：缺省回落、未知键忽略、单字段错误回落、clamp、battle 组合。</summary>
public class ConfigLoaderTest
{
    [Fact]
    public void EmptyYamlFallsBackToDefaults()
    {
        var config = ConfigLoader.ParseYaml("");
        Assert.Equal(new AppConfig(), config);
        Assert.True(config.DebugMode);
        Assert.Equal("./bnb.db", config.Database.Path);
        Assert.Equal(1234567, config.Player.DefaultLucci);
        Assert.Equal(5, config.Player.DefaultLevel);
        Assert.Equal(3840, config.Network.BattleUdpBasePort);
        Assert.Equal(3, config.Room.AutoBotCount);
        Assert.Equal("tactical", config.Room.AutoBotBrain);
        Assert.Equal(10, config.Room.AutoBotBomber);
        Assert.False(config.Gm.Enabled);
        Assert.Equal("", config.Gm.Token);
        // 在线 Sim 预设
        Assert.Equal(1000, config.Battle.Sim.GameOverDelayMs);
        Assert.True(config.Battle.Sim.EnableChainDetonation);
        Assert.False(config.Battle.Sim.EnableAutoOutcome);
        Assert.Equal(2800, config.Battle.Sim.BombFuseMs);
    }

    [Fact]
    public void ParsesAllSectionsAndIgnoresUnknownKeys()
    {
        var config = ConfigLoader.ParseYaml("""
            debugMode: false
            showDecValue: true
            unknownTop: whatever
            database:
              path: "./custom.db"
            network:
              serverIp: "203.0.113.7"
              battleUdpHost: "203.0.113.7"
              battleUdpBasePort: 5000
            player:
              defaultLucci: 777
              defaultCash: 88
              defaultLevel: 9
            room:
              autoBotCount: 99
              autoBotBrain: basic
              autoBotBomber: 99
            battle:
              matchTimeoutMs: 60000
              gameOverDelayMs: 0
              resultReturnDelayMs: -1
              reenterRoomAfterBack: false
              enableDeathItemDrop: false
              deathDropPercent: 30
              winLucci: 200
            gm:
              enabled: true
              host: "0.0.0.0"
              port: 19090
            """);

        Assert.False(config.DebugMode);
        Assert.True(config.ShowDecValue);
        Assert.Equal("./custom.db", config.Database.Path);
        Assert.Equal("203.0.113.7", config.Network.ServerIp);
        Assert.Equal(5000, config.Network.BattleUdpBasePort);
        Assert.Equal(777, config.Player.DefaultLucci);
        Assert.Equal(88, config.Player.DefaultCash);
        Assert.Equal(9, config.Player.DefaultLevel);
        Assert.Equal(7, config.Room.AutoBotCount); // clamp 0..7
        Assert.Equal("basic", config.Room.AutoBotBrain);
        Assert.Equal(32, config.Room.AutoBotBomber); // clamp 0..32
        Assert.Equal(60000, config.Battle.Sim.MatchTimeoutMs);
        Assert.Equal(0, config.Battle.Sim.GameOverDelayMs);
        Assert.Equal(-1, config.Battle.ResultReturnDelayMs);
        Assert.False(config.Battle.ReenterRoomAfterBack);
        Assert.False(config.Battle.Sim.EnableDeathItemDrop);
        Assert.Equal(30, config.Battle.Sim.DeathDropPercent);
        Assert.Equal(200, config.Battle.WinLucci);
        Assert.True(config.Gm.Enabled);
        Assert.Equal(19090, config.Gm.Port);
    }

    [Fact]
    public void InvalidFieldFallsBackIndividually()
    {
        var config = ConfigLoader.ParseYaml("""
            debugMode: maybe
            player:
              defaultLucci: not-a-number
              defaultLevel: 12
            """);
        Assert.True(config.DebugMode); // 回落默认
        Assert.Equal(1234567, config.Player.DefaultLucci); // 回落默认
        Assert.Equal(12, config.Player.DefaultLevel); // 正常字段不受影响
    }

    [Fact]
    public void GmTokenNeverPrinted()
    {
        var config = new AppConfig { Gm = new GmConfig { Token = "super-secret-value" } };
        Assert.DoesNotContain("super-secret-value", config.Gm.ToString());
    }
}
