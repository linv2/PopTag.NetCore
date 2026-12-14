using BnbEmu.Server.Codec;
using BnbEmu.Server.Protocol;

namespace BnbEmu.Server.Packets.Lobby;

// 房间增量条目：字段为 null 表示本次不更新，按位组成 Mask。
// Name/HasPassword/SessionType/Unk54 四者齐备时走 0x100 组合位（替代 0x020/0x040）。
public sealed record RoomListUpdateEntry(
    int RoomId,
    int Handle,
    bool? IsPlaying = null,
    int? Unk78 = null,
    int? MapId = null,
    int? CurPlusClosed = null,
    int? ClosedSlots = null,
    int? MaxPlusClosed = null,
    string? Name = null,
    bool? HasPassword = null,
    int? UnkA8 = null,
    int? SessionType = null,
    int? Unk54 = null,
    int? Feature67 = null)
{
    public int Mask
    {
        get
        {
            var mask = 0;
            if (IsPlaying is not null) mask |= 0x001;
            if (Unk78 is not null || MapId is not null) mask |= 0x002;
            if (CurPlusClosed is not null) mask |= 0x004;
            if (ClosedSlots is not null) mask |= 0x008;
            if (MaxPlusClosed is not null) mask |= 0x010;
            if (Name is not null) mask |= 0x020;
            if (HasPassword is not null) mask |= 0x040;
            if (UnkA8 is not null) mask |= 0x080;
            if (Name is not null && HasPassword is not null && SessionType is not null && Unk54 is not null)
            {
                mask = (mask | 0x100) & ~0x020 & ~0x040;
            }

            if (Feature67 is not null) mask |= 0x200;
            return mask;
        }
    }

    // 由旧/新条目算最小 Mask 更新；无变化返回 null。
    public static RoomListUpdateEntry? Diff(RoomEntry oldEntry, RoomEntry newEntry)
    {
        if (oldEntry == newEntry)
        {
            return null;
        }

        var fullMetaChanged = oldEntry.Name != newEntry.Name
            || oldEntry.HasPassword != newEntry.HasPassword
            || oldEntry.SessionType != newEntry.SessionType
            || oldEntry.Unk54 != newEntry.Unk54;
        var entry = new RoomListUpdateEntry(
            RoomId: newEntry.RoomId,
            Handle: newEntry.Handle,
            IsPlaying: newEntry.IsPlaying != oldEntry.IsPlaying ? newEntry.IsPlaying : null,
            Unk78: newEntry.Unk78 != oldEntry.Unk78 || newEntry.MapId != oldEntry.MapId ? newEntry.Unk78 : null,
            MapId: newEntry.MapId != oldEntry.MapId || newEntry.Unk78 != oldEntry.Unk78 ? newEntry.MapId : null,
            CurPlusClosed: newEntry.CurPlusClosed != oldEntry.CurPlusClosed ? newEntry.CurPlusClosed : null,
            ClosedSlots: newEntry.ClosedSlots != oldEntry.ClosedSlots ? newEntry.ClosedSlots : null,
            MaxPlusClosed: newEntry.MaxPlusClosed != oldEntry.MaxPlusClosed ? newEntry.MaxPlusClosed : null,
            Name: fullMetaChanged ? newEntry.Name : null,
            HasPassword: fullMetaChanged ? newEntry.HasPassword : null,
            SessionType: fullMetaChanged ? newEntry.SessionType : null,
            Unk54: fullMetaChanged ? newEntry.Unk54 : null,
            UnkA8: newEntry.UnkA8 != oldEntry.UnkA8 ? newEntry.UnkA8 : null,
            Feature67: newEntry.Feature67 != oldEntry.Feature67 ? newEntry.Feature67 : null);
        return entry.Mask != 0 ? entry : null;
    }
}

// 增删段中的一条删房记录（Handle 须与客户端本地槽匹配才清空）。
public sealed record RoomListRemove(int RoomId, int Handle);

// S→C op 86：大厅房间列表增量更新（与 op 87 全量成对；处理 sub_510078）。
// E2(updateCount) + E2(addRemoveCount)，各段非空时跟 E4(块长)+SSD 块；
// 两段可独立为空也可同包合并（客户端先增量后增删再刷新 UI）。
public sealed record RoomListUpdatePacket(
    IReadOnlyList<RoomListUpdateEntry>? Updates = null,
    IReadOnlyList<RoomEntry>? Adds = null,
    IReadOnlyList<RoomListRemove>? Removes = null) : OutboundPacket
{
    public IReadOnlyList<RoomListUpdateEntry> Updates { get; init; } =
        Updates?.ToArray() ?? Array.Empty<RoomListUpdateEntry>();

    public IReadOnlyList<RoomEntry> Adds { get; init; } = Adds?.ToArray() ?? Array.Empty<RoomEntry>();

    public IReadOnlyList<RoomListRemove> Removes { get; init; } =
        Removes?.ToArray() ?? Array.Empty<RoomListRemove>();

    internal static byte[] BuildUpdateStream(IReadOnlyList<RoomListUpdateEntry> updates) =>
        PacketEncoding.BuildPlain(w =>
        {
            foreach (var update in updates)
            {
                w.WriteUInt16LittleEndian(update.RoomId);
                w.WriteUInt32LittleEndian(update.Handle);
                var mask = update.Mask;
                w.WriteUInt16LittleEndian(mask);
                if ((mask & 0x001) != 0) w.WriteUInt8(update.IsPlaying == true ? 1 : 0);
                if ((mask & 0x002) != 0)
                {
                    w.WriteUInt16LittleEndian(update.Unk78 ?? 0);
                    w.WriteUInt32LittleEndian(update.MapId ?? 0);
                }

                if ((mask & 0x004) != 0) w.WriteUInt8(update.CurPlusClosed ?? 0);
                if ((mask & 0x008) != 0) w.WriteUInt8(update.ClosedSlots ?? 0);
                if ((mask & 0x010) != 0) w.WriteUInt8(update.MaxPlusClosed ?? 0);
                if ((mask & 0x020) != 0) w.WriteSmartString(update.Name ?? "");
                if ((mask & 0x040) != 0) w.WriteUInt8(update.HasPassword == true ? 1 : 0);
                if ((mask & 0x080) != 0) w.WriteUInt8(update.UnkA8 ?? 0);
                if ((mask & 0x100) != 0)
                {
                    w.WriteSmartString(update.Name ?? "");
                    w.WriteUInt8(update.HasPassword == true ? 1 : 0);
                    w.WriteUInt8(update.SessionType ?? 0);
                    w.WriteUInt8(update.Unk54 ?? 0);
                }

                if ((mask & 0x200) != 0) w.WriteUInt8(update.Feature67 ?? 0);
            }
        });

    internal static byte[] BuildAddRemoveStream(
        IReadOnlyList<RoomEntry> adds, IReadOnlyList<RoomListRemove> removes) =>
        PacketEncoding.BuildPlain(w =>
        {
            foreach (var remove in removes)
            {
                w.WriteUInt8(0);
                w.WriteUInt16LittleEndian(remove.RoomId);
                w.WriteUInt32LittleEndian(remove.Handle);
            }

            foreach (var add in adds)
            {
                w.WriteUInt8(1);
                w.WriteUInt16LittleEndian(add.RoomId);
                w.WriteUInt32LittleEndian(add.Handle);
                w.WriteSmartString(add.Name);
                w.WriteUInt8(add.HasPassword ? 1 : 0);
                w.WriteUInt8(add.Unk54);
                w.WriteUInt8(add.CurPlusClosed);
                w.WriteUInt8(add.ClosedSlots);
                w.WriteUInt8(add.MaxPlusClosed);
                w.WriteUInt8(add.SessionType);
                w.WriteUInt32LittleEndian(add.MapId);
                w.WriteUInt8(add.UnkA8);
                w.WriteUInt8(add.Feature67);
            }
        });

    public override void Write(ref PacketWriter writer)
    {
        var addRemoveCount = Adds.Count + Removes.Count;
        writer.WriteUInt16(Updates.Count);
        writer.WriteUInt16(addRemoveCount);
        if (Updates.Count > 0)
        {
            var enc = PacketEncoding.SsdBlob(BuildUpdateStream(Updates));
            writer.WriteInt32(enc.Length);
            writer.WriteRawBytes(enc);
        }

        if (addRemoveCount != 0)
        {
            var enc = PacketEncoding.SsdBlob(BuildAddRemoveStream(Adds, Removes));
            writer.WriteInt32(enc.Length);
            writer.WriteRawBytes(enc);
        }
    }
}
