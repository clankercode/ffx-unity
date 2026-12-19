// Review harness only: the few UnityEngine maths types the cactuar painter uses, with Unity's formulas.
using System;
namespace UnityEngine
{
    public static class Mathf
    {
        public const float PI = 3.14159274f;
        public static float Sin(float f) => (float)Math.Sin(f);
        public static float Cos(float f) => (float)Math.Cos(f);
        public static float Sqrt(float f) => (float)Math.Sqrt(f);
        public static float Asin(float f) => (float)Math.Asin(f);
        public static float Abs(float f) => Math.Abs(f);
        public static float Min(float a, float b) => a < b ? a : b;
        public static float Max(float a, float b) => a > b ? a : b;
        public static int Min(int a, int b) => a < b ? a : b;
        public static int Max(int a, int b) => a > b ? a : b;
        public static int FloorToInt(float f) => (int)Math.Floor(f);
        public static int CeilToInt(float f) => (int)Math.Ceiling(f);
        public static int RoundToInt(float f) => (int)Math.Round(f);
        public static float Clamp(float v, float min, float max) => v < min ? min : v > max ? max : v;
        public static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
        public static int Clamp(int v, int min, int max) => v < min ? min : v > max ? max : v;
        public static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
        public static float LerpUnclamped(float a, float b, float t) => a + (b - a) * t;
    }
    public struct Vector2
    {
        public float x, y;
        public Vector2(float x, float y) { this.x = x; this.y = y; }
        public float sqrMagnitude => x * x + y * y;
        public float magnitude => (float)Math.Sqrt((double)x * x + (double)y * y);
        public static Vector2 operator +(Vector2 a, Vector2 b) => new Vector2(a.x + b.x, a.y + b.y);
        public static Vector2 operator -(Vector2 a, Vector2 b) => new Vector2(a.x - b.x, a.y - b.y);
        public static Vector2 operator *(Vector2 a, float d) => new Vector2(a.x * d, a.y * d);
        public static float Dot(Vector2 a, Vector2 b) => a.x * b.x + a.y * b.y;
        public static Vector2 operator /(Vector2 a, float d) => new Vector2(a.x / d, a.y / d);
        public static Vector2 operator *(float d, Vector2 a) => new Vector2(a.x * d, a.y * d);
        public static Vector2 operator -(Vector2 a) => new Vector2(-a.x, -a.y);
        public static bool operator ==(Vector2 a, Vector2 b) => a.x == b.x && a.y == b.y;
        public static bool operator !=(Vector2 a, Vector2 b) => !(a == b);
        public override bool Equals(object o) => o is Vector2 v && this == v;
        public override int GetHashCode() => x.GetHashCode() ^ y.GetHashCode();
    }
    public struct Vector3
    {
        public float x, y, z;
        public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
    }
    public struct Vector4 { public float x, y, z, w; public Vector4(float x, float y, float z, float w) { this.x = x; this.y = y; this.z = z; this.w = w; } }
    public struct Color
    {
        public float r, g, b, a;
        public Color(float r, float g, float b, float a) { this.r = r; this.g = g; this.b = b; this.a = a; }
        public static Color white => new Color(1f, 1f, 1f, 1f);
        public static Color Lerp(Color x, Color y, float t) { t = Mathf.Clamp01(t); return new Color(x.r + (y.r - x.r) * t, x.g + (y.g - x.g) * t, x.b + (y.b - x.b) * t, x.a + (y.a - x.a) * t); }
    }
    public struct Color32
    {
        public byte r, g, b, a;
        public Color32(byte r, byte g, byte b, byte a) { this.r = r; this.g = g; this.b = b; this.a = a; }
    }
    public enum FilterMode { Point, Bilinear, Trilinear }
    public enum TextureWrapMode { Repeat, Clamp }
    public enum TextureFormat { RGBA32 = 4 }
    public enum HideFlags { None = 0, HideAndDontSave = 61 }
    public sealed class Texture2D
    {
        public Texture2D(int width, int height, TextureFormat format, int mipCount, bool linear) { }
        public string name = "";
        public FilterMode filterMode;
        public TextureWrapMode wrapMode;
        public HideFlags hideFlags;
        public void SetPixels32(Color32[] colors) { }
        public void Apply(bool updateMipmaps, bool makeNoLongerReadable) { }
    }
}
namespace FFXU.Runtime.UI
{
    internal static class AutosaveChocoboSprite
    {
        internal const int FrameCount = 10, FrameWidth = 160, FrameHeight = 128, SheetWidth = 1600, SheetHeight = 128, MipCount = 3;
    }
}
namespace Harness
{
    public static class Stats
    {
        public static long Calls, NonFinite, OutOfBounds, BlendCalls;
        public static double ToByteMin = double.PositiveInfinity, ToByteMax = double.NegativeInfinity;
        public static double CovMin = double.PositiveInfinity, CovMax = double.NegativeInfinity;
        public static double ColMin = double.PositiveInfinity, ColMax = double.NegativeInfinity, AlphaMax = double.NegativeInfinity;
        public static double BlushMax = double.NegativeInfinity;
        public static void Reset() { Calls = NonFinite = OutOfBounds = BlendCalls = 0; ToByteMin = CovMin = ColMin = double.PositiveInfinity; ToByteMax = CovMax = ColMax = AlphaMax = BlushMax = double.NegativeInfinity; }
        static bool Fin(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        public static void ToByte_(float v)
        {
            Calls++;
            if (!Fin(v)) { NonFinite++; return; }
            if (v < ToByteMin) ToByteMin = v;
            if (v > ToByteMax) ToByteMax = v;
        }
        public static void Blend_(int x, int y, float r, float g, float b, float a, float ca, float cov)
        {
            BlendCalls++;
            if (x < 0 || y < 0 || x >= 160 || y >= 128) OutOfBounds++;
            if (!Fin(r) || !Fin(g) || !Fin(b) || !Fin(a) || !Fin(cov)) NonFinite++;
            foreach (var v in new[] { r, g, b })
            {
                if (v < ColMin) ColMin = v;
                if (v > ColMax) ColMax = v;
            }
            if (cov < CovMin) CovMin = cov;
            if (cov > CovMax) CovMax = cov;
            if (ca > AlphaMax) AlphaMax = ca;
        }
        public static void Blush_(float a) { if (a > BlushMax) BlushMax = a; }
        public static string Line(string look, int frames)
        {
            return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "{0}: bytes={1} nonfinite={2} oob={3} v*255=[{4:F2},{5:F2}] colour=[{6:F4},{7:F4}] cov=[{8:F4},{9:F4}] alpha<={10:F3} blush<={11:F3}",
                look, Calls, NonFinite, OutOfBounds, ToByteMin, ToByteMax, ColMin, ColMax, CovMin, CovMax, AlphaMax, BlushMax);
        }
    }
}
