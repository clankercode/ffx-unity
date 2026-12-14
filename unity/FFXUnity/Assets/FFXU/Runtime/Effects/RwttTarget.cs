// FFXU (lane B354, ground-effects): Render World To Texture ("RWTT") orthographic floor snapshot.
using System;
using System.Buffers.Binary;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Effects
{
    /// <summary>
    /// Decoded snapshot of <c>g_PhyreScene</c>'s RWTT camera parameters (<c>ffxu_fx_rwtt</c>, 96 bytes).
    /// </summary>
    public struct RwttState
    {
        public const int WireLength = 96;
        private const uint Magic = 0x54545752u; // "RWTT"

        public uint Generation;
        public bool Enabled;
        public uint MapCode;
        public float[] Matrix; // 16 row-major floats (scene + 0xfc04)
        public float Left, Right, Bottom, Top;

        public static bool Decode(ReadOnlySpan<byte> bytes, ref RwttState state)
        {
            if (bytes.Length < WireLength) return false;
            if (BinaryPrimitives.ReadUInt32LittleEndian(bytes) != Magic) return false;
            state.Generation = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(4));
            state.Enabled = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(8)) != 0;
            state.MapCode = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(12));
            if (state.Matrix == null || state.Matrix.Length < 16) state.Matrix = new float[16];
            for (int i = 0; i < 16; i++)
                state.Matrix[i] = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(16 + 4 * i)));
            state.Left = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(80)));
            state.Right = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(84)));
            state.Bottom = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(88)));
            state.Top = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(92)));
            return true;
        }
    }

    /// <summary>
    /// Pure camera math reproducing <c>PostProcessManager_renderHDAO</c>'s <c>build_camera</c>
    /// (<c>ffx-prender::h3_glue63</c>) in Unity's X-mirrored render space.
    /// </summary>
    internal static class RwttCamera
    {
        public const float CameraHeight = 40f;
        public const float Scale = 10f;
        public const float NearPlane = 1f;
        public const float FarPlane = 100000f;

        // Phyre row-vector basis looking straight down (-Y) before the quarter-turn Y rotation:
        // rows (0, 0, -1, 0), (-1, 0, 0, 0), (0, 1, 0, 0), (0, 0, 0, 1).
        private static readonly float[] View0 =
        {
             0f,  0f, -1f, 0f,
            -1f,  0f,  0f, 0f,
             0f,  1f,  0f, 0f,
             0f,  0f,  0f, 1f,
        };

        // Matrix_RotationY(pi/2): rows (0, 0, -1, 0), (0, 1, 0, 0), (1, 0, 0, 0), (0, 0, 0, 1).
        private static readonly float[] RotYHalfPi =
        {
            0f, 0f, -1f, 0f,
            0f, 1f,  0f, 0f,
            1f, 0f,  0f, 0f,
            0f, 0f,  0f, 1f,
        };

        /// <summary>
        /// Builds the Unity view matrix, orthographic projection matrix, and camera eye position
        /// matching <c>h3_glue63::build_camera</c>.
        /// </summary>
        public static void Build(
            in RwttState state,
            out Matrix4x4 view,
            out Matrix4x4 projection,
            out Vector3 eye,
            out float orthoSize)
        {
            float[] m = state.Matrix;
            float[] a = new float[16];
            if (m != null && m.Length >= 16)
            {
                for (int i = 0; i < 12; i++) a[i] = float.IsFinite(m[i]) ? m[i] : (i % 5 == 0 ? 1f : 0f);
            }
            else
            {
                a[0] = a[5] = a[10] = 1f;
            }
            a[12] = a[13] = a[14] = 0f;
            a[15] = 1f;

            // h3_glue63: product = MulThis(matrix, view0) = view0 * A;
            //            rotated = Multiply(rotY(pi/2), product) = product * rotY(pi/2).
            float[] tmp = new float[16];
            float[] vrot = new float[16];
            MulRowMajor(View0, a, tmp);
            MulRowMajor(tmp, RotYHalfPi, vrot);

            float tx = m != null && m.Length >= 15 && float.IsFinite(m[12]) ? m[12] : 0f;
            float ty = m != null && m.Length >= 15 && float.IsFinite(m[13]) ? m[13] : 0f;
            float tz = m != null && m.Length >= 15 && float.IsFinite(m[14]) ? m[14] : 0f;
            if (state.MapCode == 0x0c04u || state.MapCode == 0x0b48u)
            {
                tz = tx;
                tx = ty;
            }

            Vector3 upGame = new Vector3(vrot[4], vrot[5], vrot[6]);
            Vector3 backGame = new Vector3(vrot[8], vrot[9], vrot[10]);
            Vector3 posGame = new Vector3(tx * Scale, CameraHeight, -tz * Scale);

            eye = Gd.Space.Point(posGame);
            Vector3 forward = Gd.Space.Direction(-backGame);
            Vector3 up = Gd.Space.Direction(upGame);
            if (forward.sqrMagnitude < 1e-6f) forward = Vector3.down;
            if (up.sqrMagnitude < 1e-6f || Vector3.Cross(forward, up).sqrMagnitude < 1e-6f) up = Vector3.forward;

            Quaternion rot = Quaternion.LookRotation(forward.normalized, up.normalized);
            view = StateView3D.WorldToCameraOf(eye, rot);

            float left = float.IsFinite(state.Left) ? state.Left * Scale : -100f;
            float right = float.IsFinite(state.Right) ? state.Right * Scale : 100f;
            float bottom = float.IsFinite(state.Bottom) ? state.Bottom * Scale : -100f;
            float top = float.IsFinite(state.Top) ? state.Top * Scale : 100f;
            if (Mathf.Abs(right - left) < 1e-3f) { left = -100f; right = 100f; }
            if (Mathf.Abs(top - bottom) < 1e-3f) { bottom = -100f; top = 100f; }

            projection = Matrix4x4.Ortho(left, right, bottom, top, NearPlane, FarPlane);
            orthoSize = Mathf.Abs(top - bottom) * 0.5f;
        }

        private static void MulRowMajor(float[] lhs, float[] rhs, float[] dst)
        {
            for (int r = 0; r < 4; r++)
            {
                int ro = r * 4;
                for (int c = 0; c < 4; c++)
                {
                    dst[ro + c] =
                        lhs[ro + 0] * rhs[0 + c] +
                        lhs[ro + 1] * rhs[4 + c] +
                        lhs[ro + 2] * rhs[8 + c] +
                        lhs[ro + 3] * rhs[12 + c];
                }
            }
        }
    }

    /// <summary>
    /// Lazy 512x512 RenderTexture holding the current battle map's RWTT top-down floor snapshot.
    /// Allocated only when a battle effect actually references <c>"RWTT"</c>, and rendered only when
    /// the native RWTT generation, active map, or look (Classic/Remastered) changes.
    /// </summary>
    internal sealed class RwttTarget : IDisposable
    {
        public const int Size = 512;

        private RTHandle _color;
        private byte[] _wire = Array.Empty<byte>();
        private RwttState _state;
        private uint _renderedGeneration;
        private string _renderedLevel = "";
        private bool _renderedClassic;
        private bool _hasRendered;
        private bool _activeInCapture;

        public RwttState State => _state;
        public RTHandle ColorHandle => _color;
        public RenderTexture Texture => _color != null ? _color.rt : null;
        public bool IsAllocated => _color != null && _color.rt != null;
        public bool ActiveInCapture => _activeInCapture;

        public void SetActiveInCapture(bool active) => _activeInCapture = active;

        public bool NeedsRender
        {
            get
            {
                if (!_activeInCapture || !_state.Enabled || _state.Generation == 0) return false;
                var world = StateView3D.Instance;
                if (world == null || world.MapParts.Count == 0) return false;
                string level = world.MapLevel ?? "";
                bool classic = Looks.LiveLook.Classic;
                return !_hasRendered
                    || _color == null
                    || _color.rt == null
                    || _renderedGeneration != _state.Generation
                    || !string.Equals(_renderedLevel, level, StringComparison.Ordinal)
                    || _renderedClassic != classic;
            }
        }

        /// <summary>Polls native RWTT camera state (called only when the active capture references RWTT).</summary>
        public void Poll()
        {
            var game = GameHost.Instance?.Game;
            if (game == null) return;
            int n = game.FxRwttInto(ref _wire);
            if (n >= RwttState.WireLength)
                RwttState.Decode(_wire.AsSpan(0, n), ref _state);
        }

        public RTHandle EnsureColorHandle()
        {
            if (_color == null || _color.rt == null)
            {
                _color?.Release();
                _color = RTHandles.Alloc(
                    Size, Size,
                    colorFormat: GraphicsFormat.R8G8B8A8_UNorm,
                    filterMode: FilterMode.Bilinear,
                    wrapMode: TextureWrapMode.Clamp,
                    name: "FFXU RWTT");
            }
            return _color;
        }

        public void MarkRendered(uint generation, string level, bool classic)
        {
            _renderedGeneration = generation;
            _renderedLevel = level ?? "";
            _renderedClassic = classic;
            _hasRendered = true;
        }

        /// <summary>
        /// Releases the 512x512 RWTT render texture (battle end, room change, look switch, resolution change,
        /// RWTT deactivation, or quit). When <paramref name="clearState"/> is true, also clears the cached
        /// native enabled/generation state so a later room or look switch cannot trigger a stale render.
        /// </summary>
        public void Release(bool clearState = false)
        {
            _color?.Release();
            _color = null;
            _hasRendered = false;
            _renderedGeneration = 0;
            _renderedLevel = "";
            if (clearState)
            {
                _activeInCapture = false;
                _state.Enabled = false;
                _state.Generation = 0;
            }
        }

        public void Reset() => Release(clearState: true);

        public void Dispose() => Release(clearState: true);

        internal void SetStateForTest(in RwttState state) => _state = state;
    }
}
