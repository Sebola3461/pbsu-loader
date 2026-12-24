using System.Collections.Generic;
using System.Numerics;

namespace PBSLoaderCommonFailuresSimulation.Core.Repair
{
    /// <summary>The twelve edges of a box as thin solid beams, because 1 px lines vanish at high resolutions.</summary>
    public static class BoxWire
    {
        static readonly int[] CubeTriangles =
        {
            0, 2, 1, 1, 2, 3, 4, 5, 6, 5, 7, 6, 0, 1, 4, 1, 5, 4, 2, 6, 3, 3, 6, 7, 0, 4, 2, 2, 4, 6, 1, 3, 5, 3, 7, 5,
        };

        /// <summary>Centered at the origin.</summary>
        public static (Vector3[] Vertices, int[] Triangles) Build(Vector3 size, float beam)
        {
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            for (int axis = 0; axis < 3; axis++)
                for (int corner = 0; corner < 4; corner++)
                {
                    float a = (corner & 1) == 0 ? -0.5f : 0.5f, b = (corner & 2) == 0 ? -0.5f : 0.5f;
                    (Vector3 center, Vector3 extent) = axis switch
                    {
                        0 => (new Vector3(0, a * size.Y, b * size.Z), new Vector3(size.X + beam, beam, beam)),
                        1 => (new Vector3(a * size.X, 0, b * size.Z), new Vector3(beam, size.Y + beam, beam)),
                        _ => (new Vector3(a * size.X, b * size.Y, 0), new Vector3(beam, beam, size.Z + beam)),
                    };
                    AddCube(vertices, triangles, center, extent);
                }
            return (vertices.ToArray(), triangles.ToArray());
        }

        static void AddCube(List<Vector3> vertices, List<int> triangles, Vector3 center, Vector3 size)
        {
            int first = vertices.Count;
            for (int i = 0; i < 8; i++)
                vertices.Add(center + size * new Vector3((i & 1) - 0.5f, ((i >> 1) & 1) - 0.5f, ((i >> 2) & 1) - 0.5f));
            foreach (int index in CubeTriangles) triangles.Add(first + index);
        }
    }
}
