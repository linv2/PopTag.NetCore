using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using BnbEmu.Server.Networking;
using BnbEmu.Server.Packets;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Handlers;

// C→S op 97：舞台状态同步 / 退出当前舞台请求，body = E1(stageState)。
// - stageState=1：已进入商城舞台的上报，客户端不等待回应；
// - stageState=0：退出商城，商城舞台等待服务端下发 S→C op 97 ChangeStage(stageId) 决定去向
//   （房间舞台 12/16/17/18 → 发 C→S op 80 后回房间；否则回大厅 11 + 自动补发 op 78）。
//   「回大厅还是回房间」完全由服务端这个 stageId 决定，来源见 EnterShopReq 记录的 ShopReturnStage，
//   不能固定回 11。空载荷直接忽略（原版宽容语义）。
public sealed record StageStateSyncRequest(int? StageState) : IInboundPacket<StageStateSyncRequest>
{
    public static StageStateSyncRequest Parse(ref PacketReader reader) =>
        new(reader.Remaining >= 1 ? reader.ReadByte() : null);
}

public sealed class StageStateSyncHandler(GameContext game, ILogger<StageStateSyncHandler>? logger = null)
    : IPacketHandler<StageStateSyncRequest>
{
    private readonly ILogger _logger = logger ?? NullLogger<StageStateSyncHandler>.Instance;

    public void Handle(ClientSession session, StageStateSyncRequest request)
    {
        _ = game;
        switch (request.StageState)
        {
            case null:
                return;
            case 0:
            {
                var target = HandlerSupport.IsRoomStage(session.ShopReturnStage)
                    ? session.ShopReturnStage
                    : HandlerSupport.LobbyStage;
                _logger.LogInformation(
                    "StageStateSyncReq -> stageState=0 (退出商城舞台), 来源={Source}, 回 ChangeStage({Target}) [{Kind}]",
                    session.ShopReturnStage, target, target == HandlerSupport.LobbyStage ? "大厅" : "房间");
                session.Stage = target;
                session.Send(new ChangeStagePacket(StageId: target));
                break;
            }
            case 1:
                session.Stage = HandlerSupport.ShopStage;
                _logger.LogDebug("StageStateSyncReq -> stageState=1 (仅上报, 无回应)");
                break;
            default:
                _logger.LogWarning(
                    "StageStateSyncReq -> stageState={StageState} (未知状态, 仅上报, 无回应)", request.StageState);
                break;
        }
    }
}
