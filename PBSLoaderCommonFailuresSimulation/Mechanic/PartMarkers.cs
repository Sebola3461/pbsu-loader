using System.Collections.Generic;
using System.Linq;
using PBSLoaderCommonFailuresSimulation.Core.Repair;
using UnityEngine;

namespace PBSLoaderCommonFailuresSimulation.Mechanic
{
    /// <summary>
    /// Glowing boxes over every part, visible through the body. They all look the same on purpose: only the one the
    /// mechanic aims at gets brighter.
    /// </summary>
    internal sealed class PartMarkers
    {
        const float BeamMetres = 0.02f;
        const float VisibleMetres = 9f;
        const float IdleAlpha = 0.55f, AimedAlpha = 1f;
        static readonly Color Tone = new(0.35f, 0.82f, 1f);

        readonly Dictionary<VehiclePart, GameObject> _objects = new();
        readonly List<Mesh> _meshes = new();
        readonly Material _idle, _aimed;
        VehiclePart? _highlighted;

        public PartMarkers(IServicedBus bus)
        {
            Shader shader = Shader.Find("UI/Default");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            _idle = NewMaterial(shader, IdleAlpha);
            _aimed = NewMaterial(shader, AimedAlpha);
            foreach (PartSpot spot in bus.Spots) _objects[spot.Part] = Build(bus.Root, spot);
        }

        public void Highlight(VehiclePart? part)
        {
            if (part == _highlighted) return;
            Paint(_highlighted, _idle);
            _highlighted = part;
            Paint(part, _aimed);
        }

        /// <summary>Hides the far ones: seen through the whole bus, they pile up behind the part being worked on.</summary>
        public void ShowNear(Vector3 eye)
        {
            foreach (GameObject marker in _objects.Values)
            {
                if (marker == null || marker.WasCollected) continue;
                bool near = (marker.transform.position - eye).sqrMagnitude < VisibleMetres * VisibleMetres;
                if (marker.activeSelf != near) marker.SetActive(near);
            }
        }

        public void Destroy()
        {
            foreach (GameObject marker in _objects.Values) Drop(marker);
            foreach (Mesh mesh in _meshes) Drop(mesh);
            Drop(_idle);
            Drop(_aimed);
            _objects.Clear();
            _meshes.Clear();
        }

        static void Drop(Object item)
        {
            if (item != null && !item.WasCollected) Object.Destroy(item);
        }

        void Paint(VehiclePart? part, Material material)
        {
            if (part is VehiclePart p && _objects.TryGetValue(p, out GameObject? marker) && marker != null) marker.GetComponent<MeshRenderer>().sharedMaterial = material;
        }

        static Material NewMaterial(Shader shader, float alpha)
        {
            var material = new Material(shader) { hideFlags = HideFlags.DontUnloadUnusedAsset, renderQueue = 4000 };
            // O UI/Default lê daqui o teste de profundidade; "sempre" faz a peça aparecer através da lataria.
            material.SetFloat("unity_GUIZTestMode", (float)UnityEngine.Rendering.CompareFunction.Always);
            material.color = new Color(Tone.r, Tone.g, Tone.b, alpha);
            return material;
        }

        GameObject Build(Transform root, PartSpot spot)
        {
            (System.Numerics.Vector3[] vertices, int[] triangles) = BoxWire.Build(spot.Box.Size, BeamMetres);
            var mesh = new Mesh { hideFlags = HideFlags.DontUnloadUnusedAsset };
            mesh.vertices = vertices.Select(v => v.ToUnity()).ToArray();
            mesh.colors = Enumerable.Repeat(Color.white, vertices.Length).ToArray();
            mesh.triangles = triangles;
            mesh.RecalculateBounds();
            _meshes.Add(mesh);

            var marker = new GameObject("PBSLoaderCommonFailuresSimulation_" + spot.Part.Kind + spot.Part.Index);
            marker.transform.SetParent(root, false);
            marker.transform.localPosition = spot.Box.Center.ToUnity();
            marker.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = marker.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = _idle;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return marker;
        }
    }
}
