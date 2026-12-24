using System;
using System.Collections.Generic;
using System.Numerics;

namespace PBSLoaderCommonMultiplayer.Protocol.Traffic
{
    public readonly record struct TrafficProbe(Vector3 Position, Vector3 Forward, float SpeedMs, float HalfLength, float HalfWidth);

    /// <summary>
    /// Ônibus no caminho: distância livre do para-choque até ele e a velocidade dele no sentido do carro (zero se parado,
    /// atravessado ou na contramão).
    /// </summary>
    public readonly record struct ObstacleAhead(float GapMetres, float SpeedAlongMs);

    /// <summary>
    /// Regra única para o tráfego não bater em ônibus de jogador, usada pelo <see cref="TrafficSimulator"/> e pelo tráfego
    /// nativo do jogo na sala P2P: percorre o caminho do carro e compara com a área ocupada por cada ônibus.
    /// </summary>
    public static class VehicleAvoidance
    {
        /// <summary>
        /// Distância em que o carro para. Folgada porque os caminhões dividem a lista de modelos com os carros e passam da
        /// meia medida usada na conta.
        /// </summary>
        public const float StopGapMetres = 3.5f;

        public const float ComfortBrakeMs2 = 4f;

        public const float CarHalfLength = 2.4f;
        public const float CarHalfWidth = 1.05f;
        public const float BusHalfLength = 6.2f;
        public const float BusHalfWidth = 1.35f;

        const float SideClearanceMetres = 0.2f;
        const float ExtraReachMetres = 3f;
        const float MaxReachMetres = 60f;
        const float SampleStepMetres = 1.5f;
        const float LargestBoxRadius = 25f;
        const float MinPredictedSpeedMs = 0.5f;
        const float PredictionSeconds = 0.7f;

        public static float ReachMetres(float speedMs) =>
            Math.Min(MaxReachMetres, StopGapMetres + ExtraReachMetres + speedMs * speedMs / (2f * ComfortBrakeMs2));

        /// <summary>
        /// Primeiro ônibus no caminho do carro, ou null com o trecho livre. <paramref name="pathAhead"/> recebe metros a
        /// partir do centro do carro.
        /// </summary>
        public static ObstacleAhead? FindAhead(IReadOnlyList<FootprintBox> boxes, in TrafficProbe car, Func<float, Vector3> pathAhead)
        {
            float reach = ReachMetres(car.SpeedMs);
            if (!AnyWithin(boxes, car.Position, car.HalfLength + reach + LargestBoxRadius)) return null;
            float margin = car.HalfWidth + SideClearanceMetres;
            for (float gap = 0f; gap <= reach; gap += SampleStepMetres)
            {
                Vector3 point = pathAhead(car.HalfLength + gap);
                for (int b = 0; b < boxes.Count; b++)
                {
                    FootprintBox box = boxes[b];
                    if (!box.Covers(point, margin) && !WillCover(box, car, point, margin)) continue;
                    float along = box.Velocity.X * car.Forward.X + box.Velocity.Z * car.Forward.Z;
                    return new ObstacleAhead(gap, Math.Max(0f, along));
                }
            }
            return null;
        }

        /// <summary>Maior velocidade com que o carro ainda para antes do ônibus, ou o acompanha se ele estiver andando.</summary>
        public static float AllowedSpeedMs(ObstacleAhead obstacle)
        {
            float room = obstacle.GapMetres - StopGapMetres;
            if (room > 0f) return MathF.Sqrt(obstacle.SpeedAlongMs * obstacle.SpeedAlongMs + 2f * ComfortBrakeMs2 * room);
            return obstacle.GapMetres < SampleStepMetres ? 0f : obstacle.SpeedAlongMs * 0.8f;
        }

        // Ônibus entrando na faixa: vale também onde ele estará em instantes. Quem vem atrás do carro fica de fora, senão a
        // previsão passaria por cima do carro e o faria frear na frente do ônibus.
        static bool WillCover(in FootprintBox box, in TrafficProbe car, Vector3 point, float margin)
        {
            var flatVelocity = new Vector3(box.Velocity.X, 0f, box.Velocity.Z);
            if (flatVelocity.LengthSquared() < MinPredictedSpeedMs * MinPredictedSpeedMs) return false;
            Vector3 toBox = box.Center - car.Position;
            if (toBox.X * car.Forward.X + toBox.Z * car.Forward.Z <= 0f) return false;
            return (box with { Center = box.Center + flatVelocity * PredictionSeconds }).Covers(point, margin);
        }

        static bool AnyWithin(IReadOnlyList<FootprintBox> boxes, Vector3 position, float radius)
        {
            for (int b = 0; b < boxes.Count; b++)
            {
                float dx = boxes[b].Center.X - position.X, dz = boxes[b].Center.Z - position.Z;
                if (dx * dx + dz * dz <= radius * radius) return true;
            }
            return false;
        }
    }
}
