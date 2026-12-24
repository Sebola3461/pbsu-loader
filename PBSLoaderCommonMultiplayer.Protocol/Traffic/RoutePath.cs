using System.Collections.Generic;
using System.Numerics;

namespace PBSLoaderCommonMultiplayer.Protocol.Traffic
{
    /// <summary>Caminho de um carro em trechos retos, consultado pela distância a partir do início.</summary>
    public sealed class RoutePath
    {
        const float MinSegmentMetres = 0.01f;

        readonly List<LanePoint> _points = new();

        public float Length => _points.Count == 0 ? 0f : _points[^1].Distance;

        public void Restart(Vector3 start)
        {
            _points.Clear();
            _points.Add(new LanePoint(start, 0f, 1f, Messages.TrafficFlags.None));
        }

        public void Add(Vector3 point)
        {
            LanePoint last = _points[^1];
            float segment = Vector3.Distance(last.Position, point);
            if (segment >= MinSegmentMetres) _points.Add(new LanePoint(point, last.Distance + segment, 1f, Messages.TrafficFlags.None));
        }

        /// <summary>Ponto a esta distância do início; depois do fim, o último ponto.</summary>
        public Vector3 At(float distance)
        {
            for (int i = 1; i < _points.Count; i++)
            {
                LanePoint from = _points[i - 1], to = _points[i];
                if (distance <= to.Distance)
                    return Vector3.Lerp(from.Position, to.Position, (distance - from.Distance) / (to.Distance - from.Distance));
            }
            return _points[^1].Position;
        }
    }
}
