using System;
using System.Collections.Generic;
using System.Linq;
using PBSLoaderCommonFailuresSimulation.Core.Repair;
using PBSLoaderCommonInterface.Localization;
using PBSLoaderCommonUtils.Partida;
using UnityEngine;

namespace PBSLoaderCommonFailuresSimulation.Mechanic
{
    /// <summary>The bus of another player, known by the sheet they send. They apply the replacement and answer.</summary>
    internal sealed class RemoteBus : ServicedBus, IDisposable
    {
        const float WheelSlackMetres = 0.15f;

        readonly GuestWorkshop _guest;
        readonly Dictionary<VehiclePart, Action<RepairVerdict>> _waiting = new();

        public RemoteBus(GuestWorkshop guest) : base(guest.Root, SpotsOf(guest.Sheet))
        {
            _guest = guest;
            _guest.Answered += Answered;
        }

        public GuestWorkshop Guest => _guest;

        public override bool Exists => base.Exists && BusWorkshop.Guests.Contains(_guest) && _guest.Sheet.AcceptsMechanic;

        public override bool Secured => _guest.Sheet.IsSecured;

        protected override Bounds Body => _guest.Sheet.Body;

        public void Dispose() => _guest.Answered -= Answered;

        // A ficha vem pela rede, talvez de uma versão mais nova do mod: peça desconhecida fica de fora.
        static IReadOnlyList<PartSpot> SpotsOf(WorkshopSheet sheet) => sheet.Parts.Where(p => Enum.IsDefined((PartKind)p.Kind))
            .GroupBy(p => (p.Kind, p.Index)).Select(same => same.First())
            .Select(p => new PartSpot(new VehiclePart((PartKind)p.Kind, p.Index), new PartBox(p.Center.ToNumerics(), p.Size.ToNumerics()))).ToList();

        protected override float GroundHeight() => Spots.Where(s => s.Part.Kind == PartKind.Wheel).Select(s => s.Box.Center.Y - s.Box.Size.Y / 2f).DefaultIfEmpty(0f).Min();

        protected override PartPieces? WheelPieces(int index)
        {
            PartBox box = Spots.First(s => s.Part == new VehiclePart(PartKind.Wheel, index)).Box;
            var place = new Bounds(box.Center.ToUnity(), box.Size.ToUnity() + Vector3.one * WheelSlackMetres);
            float largest = box.Size.Y + WheelSlackMetres;
            return SidePieces(Root.GetComponentsInChildren<MeshRenderer>().Where(r => FitsIn(r.bounds)), box.Center.ToUnity(), box.Size.Y / 2f);

            bool FitsIn(Bounds piece) => piece.size.y <= largest && place.Contains(Root.InverseTransformPoint(piece.center));
        }

        // As posições do limpador chegam juntas numa malha só, e a troca fica sem animação.
        protected override PartPieces? WiperPieces() => null;

        // O dono manda a posição do ônibus a cada quadro; levantar só na tela do mecânico tremeria.
        public override void Raise(VehiclePart wheel, float amount) { }

        public override PartReading Read(VehiclePart part)
        {
            foreach (WorkshopPart known in _guest.Sheet.Parts)
                if (known.Kind == (byte)part.Kind && known.Index == part.Index) return new PartReading(known.Reading, PartMeter.NormalOf(part.Kind));
            return new PartReading(0, PartMeter.NormalOf(part.Kind));
        }

        public override void Replace(VehiclePart part, Action<RepairVerdict> answered)
        {
            _waiting[part] = answered;
            _guest.Repair((byte)part.Kind, (byte)part.Index);
        }

        void Answered(byte kind, byte index, RepairVerdict verdict)
        {
            if (_waiting.Remove(new VehiclePart((PartKind)kind, index), out Action<RepairVerdict>? answered)) answered(verdict);
        }

        public override string NameOf(VehiclePart part)
        {
            if (!part.IsNumbered) return FailureTexts.SystemName(part.Kind);
            PartOrder order = PartOrder.Of(part, Spots);
            string side = UiText.Get(order.IsLeft ? "failures.side.left" : "failures.side.right");
            return part.Kind == PartKind.Wheel ? UiText.Format("failures.detail.wheel", side, order.FromFront) : UiText.Format("failures.detail.door", order.FromFront, side);
        }
    }
}
