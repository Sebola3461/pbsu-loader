using System;
using System.Collections.Generic;
using System.Numerics;
using PBSLoaderCommonMultiplayer.Protocol.Messages;
using PBSLoaderCommonMultiplayer.Protocol.Visual;

namespace PBSLoaderCommonMultiplayer.Protocol.Traffic
{
    /// <summary>
    /// Área que uma seção de ônibus ocupa na pista, em coordenadas de mapa: retângulo orientado visto de cima.
    /// <see cref="Center"/> leva a altura da seção e <see cref="Forward"/> é horizontal e unitário.
    /// </summary>
    public readonly record struct FootprintBox(Vector3 Center, Vector3 Forward, float HalfLength, float HalfWidth, Vector3 Velocity)
    {
        public bool Covers(Vector3 point, float marginMetres)
        {
            Vector3 d = point - Center;
            if (MathF.Abs(d.Y) > VehicleFootprint.MaxHeightGapMetres) return false;
            float along = MathF.Abs(d.X * Forward.X + d.Z * Forward.Z);
            float lateral = MathF.Abs(d.X * Forward.Z - d.Z * Forward.X);
            return along <= HalfLength + marginMetres && lateral <= HalfWidth + marginMetres;
        }
    }

    /// <summary>Área ocupada pelo ônibus de um jogador, uma caixa por seção.</summary>
    public static class VehicleFootprint
    {
        /// <summary>Diferença de altura em que o ônibus já está em outra via (viaduto ou passagem inferior).</summary>
        public const float MaxHeightGapMetres = 4.5f;

        // A lista de colisores vem do outro jogador: sem teto, uma caixa enorme pararia o trânsito da sala inteira.
        const float MaxHalfLength = 10f;
        const float MaxHalfWidth = 1.6f;
        const float MinHalfSide = 0.5f;

        /// <param name="sections">Seções em coordenadas de mapa.</param>
        /// <param name="layout">Colisores reais do ônibus; sem eles cada seção usa <see cref="PuppetBounds.Default"/>.</param>
        /// <param name="into">Lista que recebe as caixas; o conteúdo anterior fica.</param>
        public static void AddTo(IReadOnlyList<SectionPose> sections, VehicleLayout? layout, List<FootprintBox> into)
        {
            for (int s = 0; s < sections.Count; s++)
            {
                SectionPose pose = sections[s];
                SectionBox local = LocalBox(s, layout);
                Vector3 center = pose.Position + Vector3.Transform(local.Center, pose.Rotation);
                into.Add(new FootprintBox(
                    new Vector3(center.X, pose.Position.Y, center.Z),
                    Heading(pose.Rotation),
                    Math.Clamp(local.Size.Z * 0.5f, MinHalfSide, MaxHalfLength),
                    Math.Clamp(local.Size.X * 0.5f, MinHalfSide, MaxHalfWidth),
                    pose.Velocity));
            }
        }

        static SectionBox LocalBox(int section, VehicleLayout? layout)
        {
            if (layout == null) return PuppetBounds.Default;
            Vector3 min = new(float.MaxValue), max = new(float.MinValue);
            bool found = false;
            foreach (ColliderBox box in layout.Colliders)
            {
                if (box.Section != section) continue;
                found = true;
                min = Vector3.Min(min, box.Center - box.Size * 0.5f);
                max = Vector3.Max(max, box.Center + box.Size * 0.5f);
            }
            return found ? new SectionBox(min, max) : PuppetBounds.Default;
        }

        static Vector3 Heading(Quaternion rotation)
        {
            Vector3 forward = Vector3.Transform(Vector3.UnitZ, rotation);
            var flat = new Vector3(forward.X, 0f, forward.Z);
            float length = flat.Length();
            return length > 1e-3f ? flat / length : Vector3.UnitZ;
        }
    }
}
