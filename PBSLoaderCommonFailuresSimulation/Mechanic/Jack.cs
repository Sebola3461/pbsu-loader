using System;
using PBSLoaderCommonFailuresSimulation.Core.Repair;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PBSLoaderCommonFailuresSimulation.Mechanic
{
    /// <summary>
    /// Where the jack stands, in coordinates of the bus: on the ground, with the chassis <paramref name="Reach"/> metres above.
    /// <paramref name="Side"/> is +1 on the right of the bus and -1 on the left.
    /// </summary>
    internal readonly record struct JackPlace(Vector3 Ground, float Reach, float Side);

    /// <summary>Bottle jack. It stands on the ground of the map, so it stays put while the bus goes up.</summary>
    internal sealed class Jack : IDisposable
    {
        const float SlideMetres = 0.8f, ClosedMetres = 0.24f, BodyMetres = 0.2f, LeverMetres = 0.5f;

        readonly GameObject _root;
        readonly Transform _piston, _saddle, _lever;
        readonly Vector3 _place, _outward;
        readonly float _reach;
        readonly Material _paint, _steel;

        public Jack(Transform bus, JackPlace place)
        {
            _place = bus.TransformPoint(place.Ground);
            _outward = bus.right * place.Side;
            _reach = Mathf.Max(ClosedMetres, place.Reach);
            _paint = NewMaterial(new Color(0.75f, 0.08f, 0.06f));
            _steel = NewMaterial(new Color(0.55f, 0.56f, 0.58f));

            _root = new GameObject("PBSLoaderCommonFailuresSimulation_Jack");
            _root.transform.rotation = Quaternion.LookRotation(_outward, bus.up);
            Piece(PrimitiveType.Cube, _paint, new Vector3(0f, 0.015f, 0f), new Vector3(0.24f, 0.03f, 0.24f));
            Piece(PrimitiveType.Cylinder, _paint, new Vector3(0f, BodyMetres / 2f, 0f), new Vector3(0.17f, BodyMetres / 2f, 0.17f));
            _piston = Piece(PrimitiveType.Cylinder, _steel, Vector3.zero, Vector3.one);
            _saddle = Piece(PrimitiveType.Cylinder, _steel, Vector3.zero, new Vector3(0.11f, 0.012f, 0.11f));
            _lever = new GameObject("Lever").transform;
            _lever.SetParent(_root.transform, false);
            _lever.localPosition = new Vector3(0f, 0.09f, 0.08f);
            Transform bar = Piece(PrimitiveType.Cylinder, _steel, Vector3.zero, new Vector3(0.025f, LeverMetres / 2f, 0.025f));
            bar.SetParent(_lever, false);
            bar.localPosition = new Vector3(0f, 0f, LeverMetres / 2f);
            bar.localRotation = Quaternion.Euler(90f, 0f, 0f);
        }

        public void Pose(JackPose pose)
        {
            if (_root == null || _root.WasCollected) return;
            bool visible = pose.Scale > 0.001f;
            if (_root.activeSelf != visible) _root.SetActive(visible);
            if (!visible) return;
            _root.transform.position = _place + _outward * (SlideMetres * pose.Outside);
            _root.transform.localScale = Vector3.one * pose.Scale;
            float height = Mathf.Lerp(ClosedMetres, _reach, pose.Extended);
            _piston.localPosition = new Vector3(0f, height / 2f, 0f);
            _piston.localScale = new Vector3(0.07f, height / 2f, 0.07f);
            _saddle.localPosition = new Vector3(0f, height, 0f);
            _lever.localRotation = Quaternion.Euler(-pose.LeverDegrees, 0f, 0f);
        }

        public void Dispose()
        {
            if (_root != null && !_root.WasCollected) Object.Destroy(_root);
            Object.Destroy(_paint);
            Object.Destroy(_steel);
        }

        Transform Piece(PrimitiveType shape, Material material, Vector3 position, Vector3 scale)
        {
            GameObject piece = GameObject.CreatePrimitive(shape);
            // Um colisor aqui empurraria o ônibus e o mecânico.
            Object.DestroyImmediate(piece.GetComponent<Collider>());
            piece.GetComponent<MeshRenderer>().sharedMaterial = material;
            piece.transform.SetParent(_root.transform, false);
            piece.transform.localPosition = position;
            piece.transform.localScale = scale;
            return piece.transform;
        }

        static Material NewMaterial(Color color)
        {
            var material = new Material(Shader.Find("Standard") ?? Shader.Find("Sprites/Default")!);
            if (material.HasProperty("_Color")) material.color = color;
            return material;
        }
    }
}
