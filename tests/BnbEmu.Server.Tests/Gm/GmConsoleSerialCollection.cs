using Xunit;

namespace BnbEmu.Server.Tests.Gm;

/// <summary>
/// GM 控制台测试串行集合：固定已批准端口 18099 复用，禁止并行与随机端口
/// （随机 127.0.0.1 端口会逐个触发网络批准卡，用户规则 2026-12-14）。
/// </summary>
[CollectionDefinition("GmConsoleSerial", DisableParallelization = true)]
public sealed class GmConsoleSerialCollection
{
}
