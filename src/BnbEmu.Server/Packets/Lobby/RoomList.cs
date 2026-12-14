using System.Buffers;
using BnbEmu.Server.Codec;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Lobby;

// 房间列表条目（客户端 CGameSessionSlot）：人数显示 = CurPlusClosed-ClosedSlots，
// 上限 = MaxPlusClosed-ClosedSlots。Unk54/Unk78/UnkA8/Feature67 语义未钉死（TODO 待逆向确认），
// 抓包值原样保留。SessionType 见 SessionKind。
public sealed record RoomEntry(
    int RoomId,
    int Handle,
    string Name,
    bool HasPassword = false,
    int Unk54 = 0,
    bool IsPlaying = false,
    int Unk78 = 0,
    int CurPlusClosed = 1,
    int ClosedSlots = 0,
    int MaxPlusClosed = 8,
    int SessionType = SessionKind.Normal,
    int MapId = 0,
    int UnkA8 = 0,
    int Feature67 = 0)
{
    internal void WritePlain(ArrayBufferWriter<byte> writer)
    {
        writer.WriteUInt16LittleEndian(RoomId);
        writer.WriteUInt32LittleEndian(Handle);
        writer.WriteSmartString(Name);
        writer.WriteUInt8(HasPassword ? 1 : 0);
        writer.WriteUInt8(Unk54);
        writer.WriteUInt8(IsPlaying ? 1 : 0);
        writer.WriteUInt16LittleEndian(Unk78);
        writer.WriteUInt8(CurPlusClosed);
        writer.WriteUInt8(ClosedSlots);
        writer.WriteUInt8(MaxPlusClosed);
        writer.WriteUInt8(SessionType);
        writer.WriteUInt32LittleEndian(MapId);
        writer.WriteUInt8(UnkA8);
        writer.WriteUInt8(Feature67);
    }
}

// S→C op 87：房间列表（CLobbyStage case 0x57 → sub_50FF27）。
// E2(房间数) + 非空时 E4(块长)+SSD 块；全部条目顺序写入同一明文小端流再包一层 SSD，
// 不是每间房各包一层。默认下发抓包样本房以与回放逐字节一致。
public sealed record RoomListPacket(
    IReadOnlyList<RoomEntry>? Rooms = null,
    bool Compress = true) : OutboundPacket
{
    // enter-channel.pcap 样本房（1/1 人、激战、mapId=4）。
    public static readonly IReadOnlyList<RoomEntry> SampleRooms = new[]
    {
        new RoomEntry(
            RoomId: 61, Handle: 119, Name: "rd", Unk54: 0x90,
            CurPlusClosed: 8, ClosedSlots: 7, MaxPlusClosed: 8,
            SessionType: SessionKind.Battle, MapId: 4),
    };

    public IReadOnlyList<RoomEntry> Rooms { get; init; } = Rooms?.ToArray() ?? SampleRooms.ToArray();

    // 组装条目明文流（校验房间数 u16 上限）。
    internal static byte[] BuildStream(IReadOnlyList<RoomEntry> rooms)
    {
        if (rooms.Count > 0xFFFF)
        {
            throw new ArgumentException($"RoomList 房间数 {rooms.Count} 超出 u16 上限", nameof(rooms));
        }

        return PacketEncoding.BuildPlain(w =>
        {
            foreach (var room in rooms)
            {
                room.WritePlain(w);
            }
        });
    }

    public override void Write(ref PacketWriter writer)
    {
        writer.WriteUInt16(Rooms.Count);
        if (Rooms.Count > 0)
        {
            var enc = PacketEncoding.SsdBlob(BuildStream(Rooms), Compress);
            writer.WriteInt32(enc.Length);
            writer.WriteRawBytes(enc);
        }
    }
}
