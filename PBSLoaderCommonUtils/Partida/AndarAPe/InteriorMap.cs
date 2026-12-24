using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace PBSLoaderCommonUtils.Partida
{
    /// <summary>Vão de porta ao longo do ônibus. <see cref="Side"/> é +1 na direita (+x) e -1 na esquerda.</summary>
    public sealed record InteriorDoorway(int Index, float Side, float MinZ, float MaxZ, string Name)
    {
        public float CenterZ => (MinZ + MaxZ) / 2f;

        public bool Spans(float z) => z >= MinZ && z <= MaxZ;
    }

    /// <summary>
    /// Por onde dá para andar dentro de um ônibus, nas coordenadas dele. Não há colisor de piso nem de bancos: o piso e o
    /// corredor vêm dos caminhos que os passageiros do jogo seguem, da calçada até o salão, na altura dos pés.
    /// </summary>
    public sealed class InteriorMap
    {
        // Até esta distância da parede, um ponto de caminho é degrau de porta.
        internal const float DoorStepMetres = 0.8f;
        const float FloorAboveBodyMetres = 0.7f, MinSegmentMetres = 0.02f;

        readonly List<(Vector3 From, Vector3 To)> _segments = new();
        readonly List<Vector3> _saloon;

        public InteriorMap(Vector3 min, Vector3 max, IReadOnlyList<IReadOnlyList<Vector3>> paths, IReadOnlyList<InteriorDoorway> doors)
        {
            (Min, Max, Paths, Doors) = (min, max, paths, doors);
            foreach (IReadOnlyList<Vector3> path in paths)
                for (int i = 1; i < path.Count; i++)
                    // Trechos verticais (degrau) não têm extensão no chão: o piso vem dos vizinhos.
                    if ((Flat(path[i]) - Flat(path[i - 1])).Length() > MinSegmentMetres) _segments.Add((path[i - 1], path[i]));
            List<Vector3> points = paths.SelectMany(p => p).ToList();
            SaloonFloor = points.Count > 0 ? points.Max(p => p.Y) : min.Y + FloorAboveBodyMetres;
            _saloon = SaloonPoints(points);
        }

        public Vector3 Min { get; }
        public Vector3 Max { get; }
        public Vector3 Center => (Min + Max) / 2f;
        public IReadOnlyList<IReadOnlyList<Vector3>> Paths { get; }
        public IReadOnlyList<InteriorDoorway> Doors { get; }
        public float SaloonFloor { get; }

        /// <summary>Falso no ônibus sem caminhos de passageiros, em que não dá para andar por dentro.</summary>
        public bool HasPaths => _segments.Count > 0;

        internal int SegmentCount => _segments.Count;

        public float Wall(float side) => side > 0f ? Max.X : Min.X;

        // Ônibus de piso baixo ou motor traseiro têm degrau elevado no fundo; filtrar só pelo piso do salão descartava todo o
        // corredor dianteiro e fazia o jogador nascer no fundo do ônibus.
        List<Vector3> SaloonPoints(List<Vector3> points)
        {
            float lowest = MathF.Min(SaloonFloor - 0.08f, Min.Y + 0.25f);
            List<Vector3> saloon = points.Where(p => p.Y >= lowest && ContainsXZ(p, 0.12f)).ToList();
            return saloon.Count > 0 ? saloon : points.Where(p => ContainsXZ(p, 0.05f)).ToList();
        }

        public bool ContainsXZ(Vector3 local, float margin) =>
            local.X > Min.X + margin && local.X < Max.X - margin && local.Z > Min.Z + margin && local.Z < Max.Z - margin;

        /// <summary>Altura do piso no trecho de caminho mais próximo no plano.</summary>
        public float FloorAt(Vector3 local) =>
            NearestOnPaths(local) is var (_, height, distance) && distance < float.MaxValue ? height : SaloonFloor;

        /// <summary>
        /// Prende um ponto ao corredor dos passageiros: no máximo <paramref name="radius"/> do caminho mais perto, no plano.
        /// Fora dele há bancos, painel e para-brisa, sem colisão.
        /// </summary>
        public Vector3 ClampToAisle(Vector3 local, float radius)
        {
            var (near, _, distance) = NearestOnPaths(local);
            if (!HasPaths || distance <= radius) return local;
            Vector2 held = near + (Flat(local) - near) / distance * radius;
            return new Vector3(held.X, local.Y, held.Y);
        }

        (Vector2 Near, float Height, float Distance) NearestOnPaths(Vector3 local)
        {
            (Vector2 Near, float Height, float Distance) best = (default, SaloonFloor, float.MaxValue);
            Vector2 at = Flat(local);
            foreach (var (from, to) in _segments)
            {
                Vector2 start = Flat(from), along = Flat(to) - start;
                float t = Math.Clamp(Vector2.Dot(at - start, along) / along.LengthSquared(), 0f, 1f);
                Vector2 near = start + along * t;
                float distance = Vector2.Distance(near, at);
                if (distance < best.Distance) best = (near, from.Y + (to.Y - from.Y) * t, distance);
            }
            return best;
        }

        /// <summary>Ponto do salão mais perto, ou null se nenhum caminho passa por dentro.</summary>
        public Vector3? NearestSaloonPoint(Vector3 local) => Nearest(_saloon, local);

        /// <summary>Como <see cref="NearestSaloonPoint"/>, mas sem os pontos junto à parede, que são degraus de porta.</summary>
        public Vector3? NearestAisle(Vector3 local) =>
            Nearest(_saloon.Where(p => MathF.Abs(p.X - Center.X) <= (Max.X - Min.X) / 2f - DoorStepMetres), local);

        static Vector3? Nearest(IEnumerable<Vector3> points, Vector3 local)
        {
            Vector3? nearest = null;
            float best = float.MaxValue;
            foreach (Vector3 point in points)
            {
                float distance = Vector2.DistanceSquared(Flat(point), Flat(local));
                if (distance < best) (best, nearest) = (distance, point);
            }
            return nearest;
        }

        /// <summary>
        /// A porta aberta por onde alguém de fora, andando na direção <paramref name="heading"/>, entra no ônibus: encostado
        /// no vão, na altura do chão e indo para dentro.
        /// </summary>
        public InteriorDoorway EnteringDoor(Vector3 local, Vector3 heading, Func<int, bool> isOpen) => Doors.FirstOrDefault(door =>
        {
            float outside = door.Side * (local.X - Center.X) - (Max.X - Min.X) / 2f;
            return isOpen(door.Index)
                && outside is <= 0.8f and >= -0.4f
                && local.Z >= door.MinZ + 0.1f && local.Z <= door.MaxZ - 0.1f
                && local.Y >= Min.Y - 1.5f && local.Y <= Min.Y + 1.2f
                && -door.Side * heading.X >= 0.3f * heading.Length();
        });

        /// <summary>Onde fica quem acabou de passar pela porta.</summary>
        public Vector3 JustInside(InteriorDoorway door, Vector3 local) =>
            new(Wall(door.Side) - door.Side * 0.2f, local.Y, Math.Clamp(local.Z, door.MinZ + 0.15f, door.MaxZ - 0.15f));

        /// <summary>As portas da mais perto de <paramref name="local"/> para a mais longe.</summary>
        public IEnumerable<InteriorDoorway> DoorsByDistance(Vector3 local) => Doors.OrderBy(d => Vector2.Distance(new Vector2(Wall(d.Side), d.CenterZ), Flat(local)));

        static Vector2 Flat(Vector3 v) => new(v.X, v.Z);
    }
}
