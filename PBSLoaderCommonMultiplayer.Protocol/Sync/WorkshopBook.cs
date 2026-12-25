using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using PBSLoaderCommonMultiplayer.Protocol.Messages;

namespace PBSLoaderCommonMultiplayer.Protocol.Sync
{
    /// <summary>Quem pode consertar o ônibus de quem, com as mesmas regras no servidor dedicado e no host P2P.</summary>
    public sealed class WorkshopBook
    {
        /// <summary>Alcance do mecânico (2,4 m) com folga para a posição a pé, que chega atrasada.</summary>
        public const float ReachMetres = 5f;

        /// <summary>Menos que a receita mais curta: só segura quem manda conserto em rajada.</summary>
        const long MinMsBetweenRepairs = 5_000;

        readonly Dictionary<ushort, BusSheet> _sheets = new();
        readonly Dictionary<ushort, long> _lastRepairMs = new();
        readonly HashSet<(ushort Mechanic, ushort Owner, byte Kind, byte Index)> _pending = new();
        readonly int _repairTimePercent;

        public WorkshopBook(int repairTimePercent = 100) => _repairTimePercent = repairTimePercent;

        public IEnumerable<BusSheet> Sheets => _sheets.Values;

        /// <summary>Guarda a ficha e diz se a luz de manutenção mudou.</summary>
        public bool Set(BusSheet sheet)
        {
            bool hadFault = _sheets.TryGetValue(sheet.PlayerId, out BusSheet? before) && before.HasFault;
            _sheets[sheet.PlayerId] = sheet;
            return hadFault != sheet.HasFault;
        }

        /// <summary>O motivo da recusa, ou null se o pedido pode ir para o dono, que responde com <see cref="RepairAnswer"/>.</summary>
        public RepairOutcome? Refuse(RepairPart repair, VehicleSnapshot? ownerSnapshot, PlayerWalkerState? mechanic, long nowMs)
        {
            if (repair.OwnerId == repair.MechanicId || ownerSnapshot == null || !_sheets.TryGetValue(repair.OwnerId, out BusSheet? sheet)
                || !sheet.AcceptsMechanic || sheet.Find(repair.Kind, repair.Index) is not { } part)
                return RepairOutcome.NotAccepted;
            if (mechanic is not { IsActive: true } || !IsWithinReach(part, ownerSnapshot.Sections[0], mechanic.Position)) return RepairOutcome.TooFar;
            if (_lastRepairMs.TryGetValue(repair.MechanicId, out long last) && nowMs - last < MinMsBetweenRepairs * _repairTimePercent / 100) return RepairOutcome.TooSoon;
            _lastRepairMs[repair.MechanicId] = nowMs;
            _pending.Add((repair.MechanicId, repair.OwnerId, repair.Kind, repair.Index));
            return null;
        }

        /// <summary>Falso para resposta a um conserto que ninguém pediu.</summary>
        public bool Settle(RepairAnswer answer) => _pending.Remove((answer.MechanicId, answer.OwnerId, answer.Kind, answer.Index));

        /// <summary>O jogador trocou de ônibus ou saiu: a ficha antiga não vale mais.</summary>
        public void Forget(ushort playerId)
        {
            _sheets.Remove(playerId);
            _lastRepairMs.Remove(playerId);
            _pending.RemoveWhere(p => p.Mechanic == playerId || p.Owner == playerId);
        }

        static bool IsWithinReach(SheetPart part, SectionPose front, Vector3 feet)
        {
            Vector3 local = Vector3.Transform(feet - front.Position, Quaternion.Inverse(front.Rotation));
            Vector3 half = part.Size / 2f;
            return Vector3.Distance(local, Vector3.Clamp(local, part.Center - half, part.Center + half)) <= ReachMetres;
        }
    }
}
