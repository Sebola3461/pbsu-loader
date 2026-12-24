using System;
using UnityEngine;

namespace PBSLoaderCommonUtils.Partida
{
    /// <summary>
    /// Um ônibus em que dá para entrar a pé: o do jogador ou o de outro jogador, registrado com
    /// <see cref="AndarAPe.AddGuestBus"/>. As posições do <see cref="Map"/> são coordenadas de <see cref="Root"/>.
    /// </summary>
    public sealed class WalkableBus
    {
        readonly Func<int, bool> _isDoorOpen;

        public WalkableBus(Transform root, InteriorMap map, Func<int, bool> isDoorOpen) => (Root, Map, _isDoorOpen) = (root, map, isDoorOpen);

        public Transform Root { get; }

        public InteriorMap Map { get; }

        public bool Exists => Root != null && !Root.WasCollected;

        /// <param name="door"><see cref="InteriorDoorway.Index"/> da porta.</param>
        public bool IsDoorOpen(int door) => _isDoorOpen(door);

        internal InteriorDoorway OpenDoorAt(float z)
        {
            foreach (InteriorDoorway door in Map.Doors)
                if (door.Spans(z) && IsDoorOpen(door.Index)) return door;
            return null;
        }

        internal float Yaw()
        {
            var forward = Vector3.ProjectOnPlane(Root.forward, Vector3.up);
            return forward.sqrMagnitude < 1e-4f ? 0f : Quaternion.LookRotation(forward).eulerAngles.y;
        }

        public Vector3 ToWorld(Vector3 local) => Root.TransformPoint(local);

        public Vector3 ToLocal(Vector3 world) => Root.InverseTransformPoint(world);
    }

    internal static class InteriorVectors
    {
        internal static System.Numerics.Vector3 ToNumerics(this Vector3 v) => new(v.x, v.y, v.z);

        internal static Vector3 ToUnity(this System.Numerics.Vector3 v) => new(v.X, v.Y, v.Z);
    }
}
