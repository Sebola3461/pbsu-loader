using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using PBSLoaderCommonMultiplayer.Protocol.Messages;

namespace PBSLoaderCommonMultiplayer.Protocol.Sync
{
    /// <summary>Quem anda dentro do ônibus de quem, com as mesmas regras no servidor dedicado e no host P2P.</summary>
    public sealed class InteriorBook
    {
        const float BodyMarginMetres = 1f;

        readonly Dictionary<ushort, VehicleInterior> _interiors = new();
        readonly Dictionary<ushort, ushort> _ownerByWalker = new();

        public IEnumerable<VehicleInterior> Interiors => _interiors.Values;

        public void Set(VehicleInterior interior) => _interiors[interior.PlayerId] = interior;

        /// <summary>
        /// Onde <paramref name="walker"/> está no mapa, ou null se não pode estar ali. Só se entra a pé, de perto e com porta
        /// aberta; quem já está dentro continua, mesmo que a porta feche.
        /// </summary>
        public PlayerWalkerState? Admit(WalkerAboard walker, VehicleSnapshot? ownerSnapshot, PlayerWalkerState? before)
        {
            if (walker.OwnerId == walker.PlayerId || ownerSnapshot == null) return null;
            if (!_interiors.TryGetValue(walker.OwnerId, out VehicleInterior? interior) || !IsInside(interior, walker.Local)) return null;
            bool alreadyInside = _ownerByWalker.TryGetValue(walker.PlayerId, out ushort owner) && owner == walker.OwnerId;
            if (!alreadyInside && !CanEnter(ownerSnapshot, before)) return null;
            _ownerByWalker[walker.PlayerId] = walker.OwnerId;
            SectionPose front = ownerSnapshot.Sections[0];
            return new PlayerWalkerState(walker.PlayerId, walker.Flags | WalkerFlags.Active,
                front.Position + Vector3.Transform(walker.Local, front.Rotation), walker.YawDegrees, walker.SpeedMs);
        }

        public ushort? OwnerOfBusWith(ushort walkerId) => _ownerByWalker.TryGetValue(walkerId, out ushort owner) ? owner : null;

        public void StepOff(ushort walkerId) => _ownerByWalker.Remove(walkerId);

        /// <summary>O jogador trocou de ônibus ou saiu: o interior antigo não vale mais, e ninguém está nele.</summary>
        public void Forget(ushort playerId)
        {
            _interiors.Remove(playerId);
            _ownerByWalker.Remove(playerId);
            foreach (ushort walker in _ownerByWalker.Where(p => p.Value == playerId).Select(p => p.Key).ToList()) _ownerByWalker.Remove(walker);
        }

        static bool CanEnter(VehicleSnapshot ownerSnapshot, PlayerWalkerState? before) =>
            ownerSnapshot.DoorsOpenMask != 0 && before is { IsActive: true }
            && RideBook.IsWithinBoardingReach(before.Position, ownerSnapshot.Sections.Select(s => s.Position));

        static bool IsInside(VehicleInterior interior, Vector3 local)
        {
            Vector3 low = interior.BodyMin - new Vector3(BodyMarginMetres), high = interior.BodyMax + new Vector3(BodyMarginMetres);
            return Vector3.Clamp(local, low, high) == local;
        }
    }
}
