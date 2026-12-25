using System;
using System.Collections.Generic;
using UnityEngine;

namespace PBSLoaderCommonUtils.Partida
{
    /// <summary>Uma peça que o mecânico mede e troca. <see cref="Kind"/> é do mod de falhas; o lugar, em coordenadas do ônibus.</summary>
    public readonly record struct WorkshopPart(byte Kind, byte Index, Vector3 Center, Vector3 Size, float Reading);

    /// <summary>
    /// O que um mecânico enxerga de um ônibus. Leva a leitura do instrumento em cada peça, e não quais quebraram.
    /// <paramref name="IsSecured"/>: parado, com motor desligado e freio de mão puxado. <paramref name="LeakLoudness"/>: chiado
    /// do vazamento de ar, de 0 a 1.
    /// </summary>
    public sealed record WorkshopSheet(bool AcceptsMechanic, bool HasFault, bool IsSecured, float LeakLoudness, Bounds Body, IReadOnlyList<WorkshopPart> Parts);

    /// <summary>
    /// Regras de falha que valem para a sessão no lugar das opções do jogador. <paramref name="RepairTime"/> multiplica o tempo
    /// de cada passo do conserto.
    /// </summary>
    public sealed record WorkshopRules(ulong Seed, ushort PlayerId, bool Enabled, byte Frequency, ushort Allowed, float RepairTime);

    public enum RepairVerdict { Done, NotAccepted, TooFar, NotSecured, TooSoon }

    /// <summary>O ônibus de outro jogador, publicado por quem o conhece (o Multiplayer).</summary>
    public sealed class GuestWorkshop
    {
        readonly Action<byte, byte> _repair;

        /// <param name="repair">Leva ao dono a troca de uma peça (tipo e índice). A resposta volta por <see cref="Answer"/>.</param>
        public GuestWorkshop(string ownerName, Transform root, WorkshopSheet sheet, Action<byte, byte> repair) => (OwnerName, Root, Sheet, _repair) = (ownerName, root, sheet, repair);

        public string OwnerName { get; }

        public Transform Root { get; }

        public WorkshopSheet Sheet { get; set; }

        public bool Exists => Root != null && !Root.WasCollected;

        /// <summary>O dono, ou o servidor, respondeu a um conserto: tipo da peça, índice e veredito.</summary>
        public event Action<byte, byte, RepairVerdict> Answered;

        public void Repair(byte kind, byte index) => _repair(kind, index);

        public void Answer(byte kind, byte index, RepairVerdict verdict) => Answered?.Invoke(kind, index, verdict);
    }

    /// <summary>
    /// Onde o mod de falhas e o Multiplayer se encontram, sem um depender do outro. O de falhas publica o ônibus do jogador; o
    /// Multiplayer publica os dos outros e as regras da sessão. Sem um dos dois, o lado dele fica vazio.
    /// </summary>
    public static class BusWorkshop
    {
        static readonly List<GuestWorkshop> _guests = new();
        static WorkshopRules _sessionRules;

        /// <summary>O ônibus do jogador visto por um mecânico. Devolve null enquanto as falhas dele não são simuladas.</summary>
        public static Func<WorkshopSheet> OwnSheet { get; set; }

        /// <summary>Outro jogador trocou uma peça do ônibus do jogador: tipo, índice e nome do mecânico.</summary>
        public static Func<byte, byte, string, RepairVerdict> RepairOwn { get; set; }

        /// <summary>
        /// As falhas que o jogador permite (um bit por falha do mod de falhas), para a sala que ele abrir. Null sem o mod de
        /// falhas instalado.
        /// </summary>
        public static Func<ushort> AllowedFailures { get; set; }

        /// <summary>Null fora de uma sessão com regras próprias.</summary>
        public static WorkshopRules SessionRules
        {
            get => _sessionRules;
            set
            {
                if (_sessionRules == value) return;
                _sessionRules = value;
                SessionRulesChanged?.Invoke();
            }
        }

        public static event Action SessionRulesChanged;

        public static IReadOnlyList<GuestWorkshop> Guests => _guests;

        public static void Add(GuestWorkshop guest) => _guests.Add(guest);

        public static void Remove(GuestWorkshop guest) => _guests.Remove(guest);
    }
}
