using System;
using System.Numerics;

namespace PBSLoaderCommonExtra.Core.Shell;

/// <summary>Ângulos de Euler na ordem da Unity (Z, depois X, depois Y), que o jogo usa em <c>rotX/rotY/rotZ</c>.</summary>
internal static class UnityEuler
{
    const float GimbalLockSine = 0.99999f;

    /// <summary>Graus de −180 a 180 em cada eixo.</summary>
    public static Vector3 FromQuaternion(Quaternion q)
    {
        q = Quaternion.Normalize(q);
        float sinX = Math.Clamp(2f * (q.W * q.X - q.Y * q.Z), -1f, 1f);
        float x = MathF.Asin(sinX);

        // Com X em ±90° (gimbal lock), Y e Z giram no mesmo eixo e só a soma deles existe; Z fica 0 e Y leva tudo.
        if (MathF.Abs(sinX) > GimbalLockSine)
        {
            float lockedY = MathF.Atan2(2f * (q.W * q.Y - q.X * q.Z), 1f - 2f * (q.Y * q.Y + q.Z * q.Z));
            return new Vector3(Degrees(x), Degrees(lockedY), 0f);
        }

        float y = MathF.Atan2(2f * (q.W * q.Y + q.X * q.Z), 1f - 2f * (q.X * q.X + q.Y * q.Y));
        float z = MathF.Atan2(2f * (q.W * q.Z + q.X * q.Y), 1f - 2f * (q.X * q.X + q.Z * q.Z));
        return new Vector3(Degrees(x), Degrees(y), Degrees(z));
    }

    static float Degrees(float radians) => radians * (180f / MathF.PI);
}
