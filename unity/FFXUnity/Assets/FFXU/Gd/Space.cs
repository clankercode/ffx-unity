using UnityEngine;

namespace FFXU.Gd
{
    /// <summary>Converts game render space (right-handed, Y up) to Unity. Do not apply to loaded glTF.</summary>
    public static class Space
    {
        private static readonly Matrix4x4 Mirror = Matrix4x4.Scale(new Vector3(-1, 1, 1));
        public static Vector3 Point(Vector3 game) => new(-game.x, game.y, game.z);
        public static Vector3 Direction(Vector3 game) => Point(game);
        public static Quaternion Rotation(Quaternion game) => new(game.x, -game.y, -game.z, game.w);
        public static Matrix4x4 Matrix(Matrix4x4 game) => Mirror * game * Mirror;
        public static (Vector3 Position, Quaternion Rotation) Camera(Matrix4x4 world) =>
            (Point(world.GetColumn(3)), Quaternion.LookRotation(Direction(-world.GetColumn(2)), Direction(world.GetColumn(1))));
    }
}
