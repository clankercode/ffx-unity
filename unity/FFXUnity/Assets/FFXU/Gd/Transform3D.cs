using UnityEngine;

namespace FFXU.Gd
{
    /// <summary>Basis columns, as in Godot; used for the normalized snapshot transforms.</summary>
    public readonly struct Basis
    {
        public readonly Vector3 X, Y, Z;
        public Basis(Vector3 x, Vector3 y, Vector3 z) { X = x; Y = y; Z = z; }
        public Basis(Quaternion rotation) : this(rotation * Vector3.right, rotation * Vector3.up, rotation * Vector3.forward) { }
        public static Basis Identity => new(Vector3.right, Vector3.up, Vector3.forward);
        public float Determinant() => Vector3.Dot(X, Vector3.Cross(Y, Z));
        public Quaternion GetRotationQuaternion()
        {
            var x = X.normalized;
            var y = (Y - x * Vector3.Dot(x, Y)).normalized;
            var z = Vector3.Cross(x, y);
            if (z.sqrMagnitude < 1e-6f) return Quaternion.identity;
            // Godot's rotation extraction orthonormalizes and negates all axes for a negative determinant.
            return Vector3.Dot(z, Z) < 0 ? Quaternion.LookRotation(z, -y) : Quaternion.LookRotation(z, y);
        }
        public Matrix4x4 ToMatrix(Vector3 origin) => new(
            new Vector4(X.x, X.y, X.z, 0), new Vector4(Y.x, Y.y, Y.z, 0),
            new Vector4(Z.x, Z.y, Z.z, 0), new Vector4(origin.x, origin.y, origin.z, 1));
    }

    public readonly struct Transform3D
    {
        public readonly Basis Basis;
        public readonly Vector3 Origin;
        public Transform3D(Basis basis, Vector3 origin) { Basis = basis; Origin = origin; }
        public Quaternion Rotation => Basis.GetRotationQuaternion();
        public Matrix4x4 Matrix => Basis.ToMatrix(Origin);
        public Transform3D InterpolateWith(Transform3D target, float alpha) => new(
            new Basis(Quaternion.Slerp(Rotation, target.Rotation, alpha)), Vector3.Lerp(Origin, target.Origin, alpha));
    }
}
