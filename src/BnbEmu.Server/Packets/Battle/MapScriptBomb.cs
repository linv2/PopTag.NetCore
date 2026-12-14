using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Battle;

// 地图脚本炮台水泡广播（S→C op 139 变体，yaml 无此名，注册时显式映射 SetBomberEvent）。
// 客户端挑空格发 C→S op 133 上报，服务端翻成 op 139 广播（含发起者，本地不预建泡）：
// SlotId=8 炮台槽、必须带炮口像素 SourceX/Y 才有起飞动画、BombFlags 低 4 位为 power 不置 0x20；
// BombToken 用负数哨兵 -9 与玩家 token 不撞；BombId 取 600..999 动态段。
// Row/Col 顺序即 op 133 格子字节序（第 6 栏行、第 7 栏列），不要按 (col,row) 填。
public sealed record MapScriptBombPacket(
    int Power,
    int BombId,
    int SourceX,
    int SourceY,
    int Row,
    int Col,
    int InitialState = 0,
    int ContextSlot = 0) : OutboundPacket
{
    public const int MapScriptSlot = 8;
    public const int MapScriptBombToken = -9;
    public const int MapScriptBombIdFirst = 600;
    public const int MapScriptBombIdLast = 999;

    public override void Write(ref PacketWriter writer) =>
        new SetBomberEventPacket(
            SlotId: MapScriptSlot,
            OriginGridX: Row,
            OriginGridY: Col,
            BombToken: MapScriptBombToken,
            BombId: BombId,
            ContextSlot: ContextSlot,
            BombFlags: Power & 0x0F,
            SourceX: SourceX,
            SourceY: SourceY,
            InitialState: InitialState).Write(ref writer);
}
