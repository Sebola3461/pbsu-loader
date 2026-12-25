using System;
using System.Linq;
using PBSLoaderCommonMultiplayer.Protocol.Messages;

namespace PBSLoaderCommonMultiplayer.Protocol.Host
{
    /// <summary>Conserto do ônibus de outro jogador na sala P2P. As regras de falha são as de cada jogador.</summary>
    public sealed partial class PrivateRoomEngine
    {
        void DispatchWorkshop(Slot slot, MessageType type, ReadOnlySpan<byte> packet, long nowMs)
        {
            switch (type)
            {
                case MessageType.BusSheet:
                    BusSheet sheet = BusSheet.Decode(packet) with { PlayerId = slot.PlayerId };
                    _workshops.Set(sheet);
                    BroadcastExcept(slot.PeerId, sheet.Encode(), reliable: true);
                    break;
                case MessageType.RepairPart:
                    HandleRepair(slot, RepairPart.Decode(packet) with { MechanicId = slot.PlayerId }, nowMs);
                    break;
                case MessageType.RepairAnswer:
                    RepairAnswer answer = RepairAnswer.Decode(packet) with { OwnerId = slot.PlayerId };
                    if (_workshops.Settle(answer) && SlotOf(answer.MechanicId) is { } mechanic) _transport.Send(mechanic.PeerId, answer.Encode(), reliable: true);
                    break;
            }
        }

        void HandleRepair(Slot mechanic, RepairPart repair, long nowMs)
        {
            Slot? owner = SlotOf(repair.OwnerId);
            if (_workshops.Refuse(repair, owner?.LatestSnapshot, mechanic.LatestWalker, nowMs) is { } refusal)
                _transport.Send(mechanic.PeerId, new RepairAnswer(repair.MechanicId, repair.OwnerId, repair.Kind, repair.Index, refusal).Encode(), reliable: true);
            else
                _transport.Send(owner!.PeerId, repair.Encode(), reliable: true);
        }

        Slot? SlotOf(ushort playerId) => _slots.Values.FirstOrDefault(s => s.Joined && s.PlayerId == playerId);
    }
}
