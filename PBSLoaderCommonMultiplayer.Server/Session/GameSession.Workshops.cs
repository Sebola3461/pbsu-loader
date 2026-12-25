using System;
using System.Linq;
using PBSLoaderCommonMultiplayer.Protocol.Messages;

namespace PBSLoaderCommonMultiplayer.Server.Session
{
    /// <summary>Falhas do veículo: as regras da sessão e o conserto do ônibus de outro jogador, com registro de quem fez.</summary>
    internal sealed partial class GameSession
    {
        readonly ulong _failureSeed = (ulong)Random.Shared.NextInt64();

        void SendWorkshopsTo(PlayerSlot slot)
        {
            Send(slot, _config.Failures.ToRules(_failureSeed).Encode());
            foreach (BusSheet sheet in _workshops.Sheets) Send(slot, sheet.Encode());
        }

        void DispatchWorkshop(PlayerSlot slot, MessageType type, ReadOnlySpan<byte> packet, long nowMs)
        {
            switch (type)
            {
                case MessageType.BusSheet:
                    HandleBusSheet(slot, BusSheet.Decode(packet) with { PlayerId = slot.PlayerId });
                    break;
                case MessageType.RepairPart:
                    HandleRepair(slot, RepairPart.Decode(packet) with { MechanicId = slot.PlayerId }, nowMs);
                    break;
                case MessageType.RepairAnswer:
                    HandleRepairAnswer(slot, RepairAnswer.Decode(packet) with { OwnerId = slot.PlayerId });
                    break;
            }
        }

        void HandleBusSheet(PlayerSlot slot, BusSheet sheet)
        {
            if (_workshops.Set(sheet)) Log("bus_fault", slot, reason: sheet.HasFault ? "on" : "off");
            Broadcast(sheet.Encode(), except: slot);
        }

        void HandleRepair(PlayerSlot mechanic, RepairPart repair, long nowMs)
        {
            PlayerSlot? owner = Joined().FirstOrDefault(s => s.PlayerId == repair.OwnerId);
            if (_workshops.Refuse(repair, owner?.LastSnapshot, mechanic.LastWalker, nowMs) is { } refusal)
            {
                Finish(mechanic, new RepairAnswer(repair.MechanicId, repair.OwnerId, repair.Kind, repair.Index, refusal));
                return;
            }
            Log("repair_requested", mechanic, reason: Describe(repair.OwnerId, repair.Kind, repair.Index));
            Send(owner!, repair.Encode());
        }

        // Resposta sem pedido não é falta: o mecânico pode ter saído enquanto ela vinha.
        void HandleRepairAnswer(PlayerSlot owner, RepairAnswer answer)
        {
            if (_workshops.Settle(answer) && Joined().FirstOrDefault(s => s.PlayerId == answer.MechanicId) is { } mechanic) Finish(mechanic, answer);
        }

        void Finish(PlayerSlot mechanic, RepairAnswer answer)
        {
            Send(mechanic, answer.Encode());
            string what = Describe(answer.OwnerId, answer.Kind, answer.Index);
            if (answer.Outcome == RepairOutcome.Done) Log("repair_done", mechanic, reason: what);
            else Log("repair_refused", mechanic, reason: $"{what}: {answer.Outcome}");
        }

        static string Describe(ushort ownerId, byte kind, byte index) => $"owner {ownerId} part {kind}/{index}";
    }
}
