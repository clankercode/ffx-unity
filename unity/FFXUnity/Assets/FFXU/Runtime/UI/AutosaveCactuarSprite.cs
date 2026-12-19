// FFXU (lanes B555 cactuar-autosave and B560 cactuar-cute): original procedural chibi cactuar for the desert autosave
// indicator. Drawn only from math primitives (signed distance fields with analytic anti-aliasing): nothing in it comes
// from the game's files, renders or any other art.
#nullable enable
using System;
using UnityEngine;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// Lane B555 (owner 2026-12-18, replacing B526's capsule): a chibi cactuar that sprints in place in Sanubia
    /// (<c>bika*</c> rooms). Same sheet as the chocobo (10 frames of 160x128, the same clock, mips and quad): a plump
    /// body with a big face (two dark eyes and an "o" mouth), three bristle tufts on top, and thin limbs that bend at
    /// sharp right angles. The run is two stiff poses (one arm up and one down, one knee high and one foot kicked out)
    /// that snap from one to the other on the landing frame and then hold while the body hops. Pure math, no Unity
    /// objects, so it runs on a worker thread like the chocobo's sheet.
    /// Lane B560 (cactuar-cute) keeps that sprint and ships <see cref="Look.Button"/>: a rounder body with big glossy
    /// eyes, blush and three yellow quills. The game only ever draws <see cref="Shipped"/> (one sheet, on the worker);
    /// the other looks exist for tests and for comparison.
    /// </summary>
    internal static class AutosaveCactuarSprite
    {
        internal const int FrameWidth = AutosaveChocoboSprite.FrameWidth;
        internal const int FrameHeight = AutosaveChocoboSprite.FrameHeight;
        internal const int FrameCount = AutosaveChocoboSprite.FrameCount;
        internal const int SheetWidth = AutosaveChocoboSprite.SheetWidth;
        internal const int SheetHeight = AutosaveChocoboSprite.SheetHeight;

        /// <summary>Frames per step: each half of the cycle is one step (the landing snap, then the held pose).</summary>
        internal const int StepFrames = FrameCount / 2;

        /// <summary>The designs, all sharing one painter. <see cref="Look.Sprint"/> is B555's pick as it first shipped
        /// (kept for comparison and a one-line swap back); the others are B560's cuter front-on takes on it (owner
        /// 2026-12-19: "make it cuter ... looking mostly at the camera ... the lens could be bigger").</summary>
        internal enum Look
        {
            Sprint = 0,
            Button = 1,
            Plush = 2,
            Haniwa = 3,
        }

        /// <summary>Every look, for tests and the design harness.</summary>
        internal static readonly Look[] Looks = { Look.Sprint, Look.Button, Look.Plush, Look.Haniwa };

        /// <summary>B560 pick: Button reads cutest at the real 64x51 px size (big lensed eyes with glints, blush and
        /// yellow quills survive the mips; the ball silhouette stays clean). Plush washes out pale on sand, and Haniwa
        /// is darker and more stern.</summary>
        internal const Look Shipped = Look.Button;

        /// <summary>Draws the shipped look's 10-frame horizontal sheet (row 0 is the bottom, as Texture2D wants).</summary>
        internal static Color32[] BuildPixels() => BuildPixels(Shipped);

        internal static Color32[] BuildPixels(Look look)
        {
            var style = StyleFor(look);
            var pixels = new Color32[SheetWidth * SheetHeight];
            var painter = new Painter(style);
            for (int f = 0; f < FrameCount; f++)
            {
                painter.Paint(PoseAt(style, f));
                painter.Blit(pixels, f);
            }
            return pixels;
        }

        /// <summary>Main thread: uploads <see cref="BuildPixels()"/>'s result as the mipmapped, trilinear sheet.</summary>
        internal static Texture2D CreateTexture(Color32[] pixels)
        {
            var tex = new Texture2D(SheetWidth, SheetHeight, TextureFormat.RGBA32, AutosaveChocoboSprite.MipCount, false)
            {
                name = "FFXU_AutosaveCactuarSheet",
                filterMode = FilterMode.Trilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
            };
            tex.SetPixels32(pixels);
            tex.Apply(true, true);
            return tex;
        }

        /// <summary>Tests: how far each limb bends at its joint on <paramref name="frame"/> (lower segment's direction
        /// minus the upper's, radians) as near arm, far arm, near leg, far leg. The arm lift turns both segments
        /// together, so this is the drawn joint.</summary>
        internal static Vector4 JointTurnsForTest(Look look, int frame)
        {
            var l = PoseAt(StyleFor(look), frame).Limbs;
            return new Vector4(l.NearArm.Lower - l.NearArm.Upper, l.FarArm.Lower - l.FarArm.Upper,
                l.NearLeg.Lower - l.NearLeg.Upper, l.FarLeg.Lower - l.FarLeg.Upper);
        }

        /// <summary>Tests (review): where frame <paramref name="frame"/>'s limbs are drawn, in sheet pixels of that frame's
        /// cell: root, joint and end of the near arm, far arm, near leg and far leg (12 points), from the same code
        /// that paints them (after the lean, squash and arm lift).</summary>
        internal static Vector2[] DrawnLimbPointsForTest(Look look, int frame)
        {
            var style = StyleFor(look);
            var painter = new Painter(style);
            painter.SetPose(PoseAt(style, frame));
            var points = new Vector2[12];
            for (int i = 0; i < 4; i++)
            {
                painter.LimbGeometry(i < 2, i % 2 == 0, out var a, out var j, out var e);
                points[i * 3] = a;
                points[i * 3 + 1] = j;
                points[i * 3 + 2] = e;
            }
            return points;
        }

        // ---- Poses ---------------------------------------------------------------------------------------------

        /// <summary>One limb: the upper segment's and the lower segment's direction (radians, 0 = +x, pi/2 = up), in
        /// the body's own space.</summary>
        private struct Limb
        {
            internal float Upper, Lower;
            internal Limb(float upper, float lower) { Upper = upper; Lower = lower; }

            /// <summary>The upper segment at <paramref name="upper"/>, the lower one a right angle from it.</summary>
            internal static Limb Bent(float upper, int turn) => new Limb(upper, upper + turn * HalfPi);

            internal Limb Mirrored => new Limb(Pi - Upper, Pi - Lower);

            internal static Limb Lerp(Limb a, Limb b, float t) =>
                new Limb(Mathf.LerpUnclamped(a.Upper, b.Upper, t), Mathf.LerpUnclamped(a.Lower, b.Lower, t));
        }

        /// <summary>A key pose: the near (drawn over the body) and far (behind it) arm and leg.</summary>
        private struct KeyPose
        {
            internal Limb NearArm, FarArm, NearLeg, FarLeg;

            /// <summary>The mirror image, for a body that faces the viewer: the screen-left limbs are always the near
            /// ones, so near and far trade too (the cactuar's flat, posed sprint: the two poses swap sides).</summary>
            internal KeyPose Mirrored => new KeyPose
            {
                NearArm = FarArm.Mirrored, FarArm = NearArm.Mirrored,
                NearLeg = FarLeg.Mirrored, FarLeg = NearLeg.Mirrored,
            };

            internal static KeyPose Lerp(KeyPose a, KeyPose b, float t) => new KeyPose
            {
                NearArm = Limb.Lerp(a.NearArm, b.NearArm, t),
                FarArm = Limb.Lerp(a.FarArm, b.FarArm, t),
                NearLeg = Limb.Lerp(a.NearLeg, b.NearLeg, t),
                FarLeg = Limb.Lerp(a.FarLeg, b.FarLeg, t),
            };
        }

        private const float Pi = Mathf.PI;
        private const float HalfPi = Mathf.PI * 0.5f;

        /// <summary>One frame: where the body is, how it leans and squashes, and its limbs.</summary>
        private struct Pose
        {
            internal float X, Y, Lean, Sx, Sy, Hop, TuftLag, ArmLift;
            internal KeyPose Limbs;
            internal int Step, StepFrame;
        }

        // ---- Looks ---------------------------------------------------------------------------------------------

        /// <summary>Everything a look sets. Body space: origin at the bottom of the body, y up, +x to the right (the
        /// way it runs); lengths in sheet pixels (the sprite shows at about a third to half of this size).</summary>
        private sealed class Style
        {
            internal float CenterX = 80f, Ground = 12f;
            internal float BodyHeight = 70f, BottomRadius = 21.5f, TopRadius = 26f;
            internal float OutlineWidth = 3.4f, LimbOutline = 2.7f;

            /// <summary>How far the body turns toward the way it runs (radians; 0 faces the viewer).</summary>
            internal float Turn = 0.10f;

            internal float ShoulderY = 33f, ArmRadius = 2.9f, HandRadius = 3.9f, UpperArm = 13f, Forearm = 13.5f;
            internal float HipX = 9.5f, HipY = 5f, LegRadius = 3.2f, FootRadius = 4.3f, Thigh = 12f, Shin = 12.5f;
            /// <summary>Joint corner rounding: 0 is a sharp square elbow.</summary>
            internal float JointRound = 1.0f;

            internal float EyeY = 49f, EyeSpread = 0.42f, EyeRx = 4.8f, EyeRy = 6.9f;
            internal float MouthY = 36f, MouthRx = 3.7f, MouthRy = 4.4f;
            internal float Glint = 1f, Blush;

            /// <summary>The "lens" (B560): a second, small catchlight low in each eye (0 = none), and a lighter crescent
            /// along the eye's bottom (0 = a flat dot eye), so the eyes read as glossy and round, not as holes.</summary>
            internal float Glint2, EyeLens;
            /// <summary>Where the main catchlight sits in the eye (fractions of its radii, toward the upper left) and how
            /// big it is (fraction of the eye's width).</summary>
            internal float GlintX = -0.28f, GlintY = 0.36f, GlintSize;
            /// <summary>Blush placement under and outside each eye (body pixels) and its half-size.</summary>
            internal float BlushDx = 2.0f, BlushDy = -7.8f, BlushRx = 1.15f, BlushRy = 2.4f;
            /// <summary>A soft paler patch on the belly/face (0 = none): reads as a plush or a cactus's lighter flesh.</summary>
            internal float Belly;
            /// <summary>Faint vertical cactus ribs (0 = none).</summary>
            internal float Ribs;

            internal float TuftLength = 10f, TuftRadius = 3.4f, TuftSpread = 0.40f;

            internal Color Outline = Rgb(0x16260F);
            internal Color Deep = Rgb(0x2E6526);
            internal Color Shade = Rgb(0x3F8730);
            internal Color Base = Rgb(0x68B23C);
            internal Color Light = Rgb(0x96D255);
            internal Color Highlight = Rgb(0xDDF3A0);
            internal Color TuftTip = Rgb(0xC9E07A);
            /// <summary>Quills in their own colours (B560: the series' three yellow quills); off, they are body green.</summary>
            internal bool YellowQuills;
            internal Color QuillDeep = Rgb(0xB57A0E), QuillBase = Rgb(0xF5C22A), QuillLight = Rgb(0xFFEC8A);
            internal Color EyeLensColor = Rgb(0x2F5A50);
            internal Color BellyColor = Rgb(0xC8EC8A);
            internal Color Eye = Rgb(0x14170E);
            internal Color Mouth = Rgb(0x2B140C);
            internal Color BlushColor = new Color(1f, 0.45f, 0.48f, 0.80f);

            /// <summary>Pose A, the first step's held pose. The second step holds its mirror image (the flat, posed
            /// sprint: the limbs swap sides).</summary>
            internal KeyPose PoseA;

            /// <summary>Per frame of a step (StepFrames values): how far the limbs have gone from the last step's pose
            /// to this one's (1 = there, &gt;1 overshoots), the body's hop and squash, its extra lean and the tufts'
            /// lag. The first frame is the landing: nearly in the new pose and squashed, so the swap reads as a snap.
            /// </summary>
            internal float[] Blend = { 1f, 1f, 1f, 1f, 1f };
            /// <summary>Per frame of a step: the arms' lift (radians; they lag the hop, low at the landing).</summary>
            internal float[] ArmLift = { -0.16f, 0.02f, 0.12f, 0.10f, 0.02f };
            internal float[] Bob = { 0f, 4.6f, 6.6f, 6.0f, 3.4f };
            internal float[] Squash = { -0.08f, 0.06f, 0.02f, 0f, -0.01f };
            internal float[] Lean = { -0.02f, 0.03f, 0.02f, 0f, -0.01f };
            internal float[] TuftLag = { 0.30f, -0.34f, -0.16f, 0.04f, 0.12f };
            internal float BaseLean = 0.08f;

            internal float Dust = 1f;
            internal float ShadowRx = 25f;
        }

        private static Style StyleFor(Look look)
        {
            Style s;
            switch (look)
            {
                case Look.Button:
                    // a round "button" cactuar: a near-ball body, very big glossy eyes set wide and low, a small "o"
                    // mouth tucked under them, rosy cheeks, stubby limbs and three big yellow quills
                    s = new Style
                    {
                        BodyHeight = 64f, BottomRadius = 29.5f, TopRadius = 30.5f, Turn = 0.04f,
                        ShoulderY = 27f, ArmRadius = 3.6f, HandRadius = 5.0f, UpperArm = 10.5f, Forearm = 11f,
                        HipX = 11.5f, HipY = 6f, LegRadius = 3.9f, FootRadius = 5.4f, Thigh = 9.5f, Shin = 10f,
                        JointRound = 1.6f,
                        EyeY = 35f, EyeSpread = 0.43f, EyeRx = 7.8f, EyeRy = 9.6f,
                        MouthY = 22f, MouthRx = 2.9f, MouthRy = 3.9f,
                        Glint = 1f, GlintSize = 0.36f, Glint2 = 1f, EyeLens = 1f, Blush = 1.35f,
                        BlushDx = 3.6f, BlushDy = -10.2f, BlushRx = 0.95f, BlushRy = 3.0f,
                        TuftLength = 11.5f, TuftRadius = 3.9f, TuftSpread = 0.42f, YellowQuills = true,
                        Outline = Rgb(0x183011), Deep = Rgb(0x4A8A38), Shade = Rgb(0x5AA644), Base = Rgb(0x7CC84E),
                        Light = Rgb(0xA8E06C), Highlight = Rgb(0xEAF8BE),
                        Bob = new[] { 0f, 5.6f, 8.0f, 7.0f, 3.8f },
                        Squash = new[] { -0.11f, 0.08f, 0.03f, 0f, -0.02f },
                        TuftLag = new[] { 0.36f, -0.40f, -0.20f, 0.05f, 0.14f },
                        BaseLean = 0.05f, ShadowRx = 29f,
                    };
                    break;
                case Look.Plush:
                    // a plush toy: a pear body (wide bottom), a paler belly, softer ink, thick stubby limbs with
                    // rounded corners, big soft eyes with two catchlights and wide rosy cheeks
                    s = new Style
                    {
                        BodyHeight = 64f, BottomRadius = 31f, TopRadius = 26f, Turn = 0.03f,
                        OutlineWidth = 3.3f, LimbOutline = 2.7f,
                        ShoulderY = 26f, ArmRadius = 4.3f, HandRadius = 5.6f, UpperArm = 9.5f, Forearm = 10f,
                        HipX = 12.5f, HipY = 6f, LegRadius = 4.6f, FootRadius = 6.0f, Thigh = 8.5f, Shin = 9f,
                        JointRound = 2.6f,
                        EyeY = 37f, EyeSpread = 0.47f, EyeRx = 7.2f, EyeRy = 8.6f,
                        MouthY = 25f, MouthRx = 2.6f, MouthRy = 2.9f,
                        Glint = 1f, GlintSize = 0.34f, Glint2 = 1f, EyeLens = 0.8f, Blush = 1.4f,
                        BlushDx = 3.4f, BlushDy = -9.6f, BlushRx = 1.05f, BlushRy = 3.1f,
                        Belly = 1f,
                        TuftLength = 10f, TuftRadius = 4.0f, TuftSpread = 0.44f, YellowQuills = true,
                        Outline = Rgb(0x23401A), Deep = Rgb(0x51963F), Shade = Rgb(0x63AE4C), Base = Rgb(0x86CE5A),
                        Light = Rgb(0xB2E57C), Highlight = Rgb(0xF0FACB),
                        Bob = new[] { 0f, 5.8f, 8.4f, 7.2f, 3.8f },
                        Squash = new[] { -0.13f, 0.09f, 0.03f, 0f, -0.03f },
                        TuftLag = new[] { 0.40f, -0.42f, -0.22f, 0.06f, 0.16f },
                        BaseLean = 0.04f, ShadowRx = 29f,
                    };
                    break;
                case Look.Haniwa:
                    // closest to the series: a taller cactus body with faint ribs, the haniwa face (two round dark
                    // eyes over an oblong "o" mouth) made big and glossy, rosy cheeks, three big yellow quills
                    s = new Style
                    {
                        BodyHeight = 70f, BottomRadius = 26f, TopRadius = 29f, Turn = 0.05f,
                        ShoulderY = 30f, ArmRadius = 3.3f, HandRadius = 4.6f, UpperArm = 11.5f, Forearm = 12f,
                        HipX = 10.5f, HipY = 5.5f, LegRadius = 3.6f, FootRadius = 5.0f, Thigh = 10f, Shin = 10.5f,
                        JointRound = 1.2f,
                        EyeY = 41f, EyeSpread = 0.43f, EyeRx = 7.2f, EyeRy = 9.4f,
                        MouthY = 26f, MouthRx = 3.6f, MouthRy = 5.4f,
                        Glint = 1f, GlintSize = 0.34f, Glint2 = 0.9f, EyeLens = 0.8f, Blush = 1.0f,
                        BlushDx = 3.8f, BlushDy = -10.6f, BlushRx = 0.9f, BlushRy = 2.6f,
                        Ribs = 1f,
                        TuftLength = 12f, TuftRadius = 3.7f, TuftSpread = 0.40f, YellowQuills = true,
                        Deep = Rgb(0x3D7A30), Shade = Rgb(0x4F9A3C),
                        Bob = new[] { 0f, 5.0f, 7.2f, 6.4f, 3.6f },
                        Squash = new[] { -0.10f, 0.07f, 0.02f, 0f, -0.02f },
                        BaseLean = 0.06f, ShadowRx = 27f,
                    };
                    break;
                default:
                    s = new Style();
                    break;
            }

            // the cactuar's flat sprint, every joint a right angle: the screen-left arm out with its forearm up and
            // the right one out with it down; the right knee raised out to its side with the shin hanging, the left
            // leg planted with its foot turned out (the next step is the mirror image)
            s.PoseA = new KeyPose
            {
                NearArm = Limb.Bent(Pi - 0.10f, -1),
                FarArm = Limb.Bent(-0.08f, -1),
                NearLeg = Limb.Bent(-HalfPi + 0.14f, -1),
                FarLeg = Limb.Bent(0.10f, -1),
            };
            return s;
        }

        private static Color Rgb(int hex) =>
            new Color(((hex >> 16) & 0xFF) / 255f, ((hex >> 8) & 0xFF) / 255f, (hex & 0xFF) / 255f, 1f);

        /// <summary>Frame <paramref name="frame"/>'s pose: step 0 snaps from pose B to A, step 1 back to B; the body
        /// is set so the held pose's lowest foot stands on the ground at the bottom of the hop.</summary>
        private static Pose PoseAt(Style s, int frame)
        {
            int step = frame / StepFrames;
            int k = frame % StepFrames;
            var poseB = s.PoseA.Mirrored;
            var target = step == 0 ? s.PoseA : poseB;
            var last = step == 0 ? poseB : s.PoseA;
            float standY = s.Ground - LowestFoot(s, s.PoseA);
            return new Pose
            {
                Step = step,
                StepFrame = k,
                Limbs = KeyPose.Lerp(last, target, s.Blend[k]),
                X = s.CenterX,
                Y = standY + s.Bob[k],
                Hop = s.Bob[k],
                Lean = s.BaseLean + s.Lean[k],
                Sy = 1f + s.Squash[k],
                Sx = 1f - 0.6f * s.Squash[k],
                TuftLag = s.TuftLag[k],
                ArmLift = s.ArmLift[k],
            };
        }

        /// <summary>The lowest point of either foot of <paramref name="p"/>, in body space (no lean).</summary>
        private static float LowestFoot(Style s, KeyPose p)
        {
            float a = s.HipY + s.Thigh * Mathf.Sin(p.NearLeg.Upper) + s.Shin * Mathf.Sin(p.NearLeg.Lower);
            float b = s.HipY + s.Thigh * Mathf.Sin(p.FarLeg.Upper) + s.Shin * Mathf.Sin(p.FarLeg.Lower);
            return Mathf.Min(a, b) - s.FootRadius - s.OutlineWidth * 0.5f;
        }

        // ---- Painter -------------------------------------------------------------------------------------------

        private sealed class Painter
        {
            private const int W = FrameWidth;
            private const int H = FrameHeight;
            private static readonly Vector3 LightDir = Normalize(new Vector3(-0.45f, 0.62f, 0.64f));

            private readonly Style _s;
            private readonly float[] _buf = new float[W * H * 4];
            private Pose _p;
            private float _cos, _sin;

            internal Painter(Style s) { _s = s; }

            internal void SetPose(Pose pose)
            {
                _p = pose;
                _cos = Mathf.Cos(pose.Lean);
                _sin = Mathf.Sin(pose.Lean);
            }

            internal void Paint(Pose pose)
            {
                Array.Clear(_buf, 0, _buf.Length);
                SetPose(pose);

                DrawShadow();
                if (_s.Dust > 0f) DrawDust();
                // far limbs behind the body, near limbs over it
                DrawArm(false);
                DrawLeg(false);
                DrawBody();
                DrawLeg(true);
                DrawArm(true);
            }

            internal void Blit(Color32[] dst, int frame)
            {
                int xOff = frame * W;
                for (int y = 0; y < H; y++)
                {
                    for (int x = 0; x < W; x++)
                    {
                        int si = (y * W + x) * 4;
                        float a = Mathf.Clamp01(_buf[si + 3]);
                        if (a <= 0.0005f)
                        {
                            dst[y * SheetWidth + xOff + x] = new Color32(0, 0, 0, 0);
                            continue;
                        }
                        float inv = 1f / a;
                        dst[y * SheetWidth + xOff + x] = new Color32(
                            ToByte(_buf[si] * inv), ToByte(_buf[si + 1] * inv), ToByte(_buf[si + 2] * inv), ToByte(a));
                    }
                }
            }

            private static byte ToByte(float v) => (byte)Mathf.Clamp(Mathf.RoundToInt(v * 255f), 0, 255);

            // -- transforms: body space <-> sheet space (squash, then lean clockwise, then place) --

            private Vector2 ToWorld(Vector2 l)
            {
                float x = l.x * _p.Sx, y = l.y * _p.Sy;
                return new Vector2(_p.X + x * _cos + y * _sin, _p.Y - x * _sin + y * _cos);
            }

            private Vector2 ToLocal(Vector2 w)
            {
                float dx = w.x - _p.X, dy = w.y - _p.Y;
                return new Vector2((dx * _cos - dy * _sin) / _p.Sx, (dx * _sin + dy * _cos) / _p.Sy);
            }

            /// <summary>A body-space direction (radians) in sheet space: turned by the lean.</summary>
            private float WorldAngle(float local) => local - _p.Lean;

            // -- compositing (premultiplied "over") --

            private void Blend(int x, int y, Color c, float cov)
            {
                float a = c.a * cov;
                if (a <= 0.0001f) return;
                int i = (y * W + x) * 4;
                float inv = 1f - a;
                _buf[i] = c.r * a + _buf[i] * inv;
                _buf[i + 1] = c.g * a + _buf[i + 1] * inv;
                _buf[i + 2] = c.b * a + _buf[i + 2] * inv;
                _buf[i + 3] = a + _buf[i + 3] * inv;
            }

            /// <summary>Fill inside d &lt; 0, a dark outline band <paramref name="outline"/> wide outside it.</summary>
            private void Outlined(int x, int y, float d, Color fill, float outline)
            {
                float outer = Mathf.Clamp01(0.5f - (d - outline));
                if (outer <= 0.0001f) return;
                float inner = Mathf.Clamp01(0.5f - d);
                Blend(x, y, Color.Lerp(_s.Outline, fill, inner), outer);
            }

            // -- shading: cel bands from a 3D normal (deep, shade, base, light and a small highlight) --

            private Color Tone(Vector3 n, float darken)
            {
                float lam = Dot(n, LightDir) - darken;
                Color c = Color.Lerp(_s.Deep, _s.Shade, SmoothStep((lam + 0.20f) / 0.12f));
                c = Color.Lerp(c, _s.Base, SmoothStep((lam - 0.16f) / 0.10f));
                c = Color.Lerp(c, _s.Light, SmoothStep((lam - 0.62f) / 0.08f));
                c = Color.Lerp(c, _s.Highlight, SmoothStep((lam - 0.93f) / 0.04f) * 0.55f);
                return c;
            }

            private Color QuillTone(Vector3 n)
            {
                float lam = Dot(n, LightDir);
                Color c = Color.Lerp(_s.QuillDeep, _s.QuillBase, SmoothStep((lam + 0.05f) / 0.15f));
                return Color.Lerp(c, _s.QuillLight, SmoothStep((lam - 0.60f) / 0.12f));
            }

            // -- body --

            /// <summary>Exact distance to the body's rounded cone (bottom circle r1 at (0, r1), top circle r2 at
            /// (0, h - r2)), in body space.</summary>
            private float SdBody(Vector2 l)
            {
                float r1 = _s.BottomRadius, r2 = _s.TopRadius, h = _s.BodyHeight - r1 - r2;
                float px = Mathf.Abs(l.x), py = l.y - r1;
                float b = (r1 - r2) / h;
                float a = Mathf.Sqrt(1f - b * b);
                float k = -b * px + a * py;
                if (k < 0f) return Mathf.Sqrt(px * px + py * py) - r1;
                if (k > a * h) return Mathf.Sqrt(px * px + (py - h) * (py - h)) - r2;
                return px * a + py * b - r1;
            }

            /// <summary>The body's half-width at body-space height <paramref name="ly"/> and the outline's normal there
            /// (right side), for the face's placement and the shading of a body of revolution.</summary>
            private float HalfWidth(float ly, out Vector2 profileNormal)
            {
                float r1 = _s.BottomRadius, r2 = _s.TopRadius, h = _s.BodyHeight - r1 - r2;
                float b = (r1 - r2) / h;
                float a = Mathf.Sqrt(1f - b * b);
                float y = ly - r1;
                if (y < r1 * b)
                {
                    float yy = Mathf.Max(-r1, y);
                    float x = Mathf.Sqrt(Mathf.Max(0f, r1 * r1 - yy * yy));
                    profileNormal = new Vector2(x / r1, yy / r1);
                    return x;
                }
                if (y > h + r2 * b)
                {
                    float yy = Mathf.Min(r2, y - h);
                    float x = Mathf.Sqrt(Mathf.Max(0f, r2 * r2 - yy * yy));
                    profileNormal = new Vector2(x / r2, yy / r2);
                    return x;
                }
                profileNormal = new Vector2(a, b);
                return (r1 - b * y) / a;
            }

            /// <summary>A point on the body's round at azimuth <paramref name="phi"/> (0 faces the viewer, +pi/2 the
            /// right edge) and height <paramref name="ly"/>, as seen from the front.</summary>
            private Vector2 OnBody(float phi, float ly) => new Vector2(HalfWidth(ly, out _) * Mathf.Sin(phi), ly);

            private void Tuft(int i, out Vector2 root, out Vector2 tip, out float radius)
            {
                // three bristle tufts on the crown, leaning toward the face, the middle one tallest; they lag the hop
                float c = _s.BodyHeight - _s.TopRadius;
                float a = HalfPi - 0.25f * _s.Turn + (i - 1) * _s.TuftSpread;
                float len = _s.TuftLength * (i == 1 ? 1f : 0.80f);
                float bend = _p.TuftLag * (0.75f + 0.25f * i) + 0.10f * (1 - i);
                var dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                root = new Vector2(0f, c) + dir * (_s.TopRadius - 2.5f);
                float ta = a + bend;
                tip = root + dir * 1.5f + new Vector2(Mathf.Cos(ta), Mathf.Sin(ta)) * len;
                radius = _s.TuftRadius * (i == 1 ? 1f : 0.88f);
            }

            private void DrawBody()
            {
                var s = _s;
                Tuft(0, out var t0, out var tip0, out float r0);
                Tuft(1, out var t1, out var tip1, out float r1);
                Tuft(2, out var t2, out var tip2, out float r2);

                // the face on the body's round, foreshortened by the turn
                var eyeNear = OnBody(s.Turn - s.EyeSpread, s.EyeY);
                var eyeFar = OnBody(s.Turn + s.EyeSpread, s.EyeY);
                float eyeNearRx = s.EyeRx * Mathf.Max(0.35f, Mathf.Cos(s.Turn - s.EyeSpread));
                float eyeFarRx = s.EyeRx * Mathf.Max(0.35f, Mathf.Cos(s.Turn + s.EyeSpread));
                var mouth = OnBody(s.Turn, s.MouthY);
                float mouthRx = s.MouthRx * Mathf.Max(0.45f, Mathf.Cos(s.Turn));

                float scale = Mathf.Min(_p.Sx, _p.Sy);
                float reach = s.TopRadius + s.TuftLength + s.OutlineWidth + 8f;
                var top = ToWorld(new Vector2(0f, s.BodyHeight));
                int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(_p.X, top.x) - reach));
                int x1 = Mathf.Min(W - 1, Mathf.CeilToInt(Mathf.Max(_p.X, top.x) + reach));
                int y0 = Mathf.Max(0, Mathf.FloorToInt(_p.Y - s.OutlineWidth - 4f));
                int y1 = Mathf.Min(H - 1, Mathf.CeilToInt(top.y + s.TuftLength + s.OutlineWidth + 6f));

                for (int y = y0; y <= y1; y++)
                {
                    for (int x = x0; x <= x1; x++)
                    {
                        var l = ToLocal(new Vector2(x + 0.5f, y + 0.5f));
                        float dBody = SdBody(l) * scale;
                        float dT0 = SdTapered(l, t0, tip0, r0, 0.55f, out var c0) * scale;
                        float dT1 = SdTapered(l, t1, tip1, r1, 0.55f, out var c1) * scale;
                        float dT2 = SdTapered(l, t2, tip2, r2, 0.55f, out var c2) * scale;
                        float dTuft = Mathf.Min(dT0, Mathf.Min(dT1, dT2));
                        float d = SmoothMin(dBody, dTuft, 1.6f);
                        if (d - s.OutlineWidth > 0.5f) continue;

                        Color fill;
                        if (dTuft < dBody && dTuft < 0.5f)
                        {
                            // a tuft: shaded as a little tube, paler toward its tip
                            int i = dTuft == dT0 ? 0 : dTuft == dT1 ? 1 : 2;
                            var cl = i == 0 ? c0 : i == 1 ? c1 : c2;
                            var root = i == 0 ? t0 : i == 1 ? t1 : t2;
                            var tip = i == 0 ? tip0 : i == 1 ? tip1 : tip2;
                            float rr = i == 0 ? r0 : i == 1 ? r1 : r2;
                            var tn = TubeNormal(l, cl, rr);
                            float along = Mathf.Clamp01(Vector2.Dot(l - root, tip - root) / Mathf.Max(1f, (tip - root).sqrMagnitude));
                            if (s.YellowQuills)
                            {
                                // the series' yellow quills, greener where they grow out of the body
                                fill = QuillTone(tn);
                                fill = Color.Lerp(Tone(tn, 0.05f), fill, SmoothStep((along - 0.05f) / 0.35f));
                            }
                            else
                            {
                                fill = Tone(tn, 0.05f);
                                fill = Color.Lerp(fill, s.TuftTip, SmoothStep((along - 0.45f) / 0.5f) * 0.8f);
                            }
                        }
                        else
                        {
                            float w = HalfWidth(l.y, out var pn);
                            float sn = w > 0.01f ? Mathf.Clamp(l.x / w, -1f, 1f) : 0f;
                            float cs = Mathf.Sqrt(Mathf.Max(0f, 1f - sn * sn));
                            fill = Tone(new Vector3(pn.x * sn, pn.y, pn.x * cs), 0f);
                            if (s.Ribs > 0f) fill = RibsAt(fill, l, sn);
                            if (s.Belly > 0f) fill = BellyAt(fill, l, cs);
                            fill = Face(fill, l, eyeNear, eyeNearRx, eyeFar, eyeFarRx, mouth, mouthRx, scale);
                        }
                        Outlined(x, y, d, fill, s.OutlineWidth);
                    }
                }
            }

            private Color Face(Color c, Vector2 l, Vector2 eyeNear, float eyeNearRx, Vector2 eyeFar, float eyeFarRx,
                Vector2 mouth, float mouthRx, float scale)
            {
                var s = _s;
                if (s.Blush > 0f)
                {
                    c = BlushAt(c, l, eyeNear + new Vector2(-s.BlushDx, s.BlushDy), eyeNearRx * s.BlushRx);
                    c = BlushAt(c, l, eyeFar + new Vector2(s.BlushDx, s.BlushDy), eyeFarRx * s.BlushRx);
                }
                c = EyeAt(c, l, eyeNear, eyeNearRx, s.EyeRy, scale);
                c = EyeAt(c, l, eyeFar, eyeFarRx, s.EyeRy, scale);
                float dm = SdEllipse(l, mouth, mouthRx, s.MouthRy) * scale;
                float cm = Mathf.Clamp01(0.5f - dm);
                if (cm > 0f) c = Color.Lerp(c, s.Mouth, cm);
                return c;
            }

            private Color BlushAt(Color c, Vector2 l, Vector2 centre, float rx)
            {
                float dx = (l.x - centre.x) / (rx * 1.1f), dy = (l.y - centre.y) / _s.BlushRy;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float a = SmoothStep(1f - r) * _s.Blush * _s.BlushColor.a;
                return a > 0f ? Color.Lerp(c, new Color(_s.BlushColor.r, _s.BlushColor.g, _s.BlushColor.b, 1f), a) : c;
            }

            private Color EyeAt(Color c, Vector2 l, Vector2 centre, float rx, float ry, float scale)
            {
                var s = _s;
                float d = SdEllipse(l, centre, rx, ry) * scale;
                float cov = Mathf.Clamp01(0.5f - d);
                if (cov <= 0f) return c;
                Color eye = s.Eye;
                if (s.EyeLens > 0f)
                {
                    // the lens: a lighter crescent along the eye's bottom (inside the eye, outside the same ellipse
                    // moved up), so the eye reads as a glossy ball
                    float dIn = SdEllipse(l, centre + new Vector2(0.06f * rx, 0.30f * ry), rx * 0.98f, ry * 0.92f) * scale;
                    float crescent = Mathf.Clamp01(0.5f + dIn) * Mathf.Clamp01(1.5f - d * -0.6f);
                    float lowFade = SmoothStep((centre.y - l.y) / (0.55f * ry) + 0.15f);
                    eye = Color.Lerp(eye, s.EyeLensColor, Mathf.Clamp01(crescent * lowFade) * s.EyeLens);
                }
                c = Color.Lerp(c, eye, cov);
                if (s.Glint > 0f)
                {
                    // a catchlight toward the light, inside the eye
                    var g = centre + new Vector2(s.GlintX * rx, s.GlintY * ry);
                    float gr = s.GlintSize > 0f ? s.GlintSize * rx : 1.35f * s.Glint * Mathf.Min(1f, rx / 3.2f);
                    float dg = ((l - g).magnitude - gr) * scale;
                    float cg = Mathf.Clamp01(0.5f - dg) * cov;
                    if (cg > 0f) c = Color.Lerp(c, Color.white, cg * 0.97f);
                }
                if (s.Glint2 > 0f)
                {
                    // a second, small catchlight low on the other side
                    var g2 = centre + new Vector2(0.34f * rx, -0.40f * ry);
                    float dg2 = ((l - g2).magnitude - 0.15f * rx) * scale;
                    float cg2 = Mathf.Clamp01(0.5f - dg2) * cov * s.Glint2;
                    if (cg2 > 0f) c = Color.Lerp(c, Color.white, cg2 * 0.85f);
                }
                return c;
            }

            /// <summary>A soft paler patch on the lower front of the body (the plush's belly).</summary>
            private Color BellyAt(Color c, Vector2 l, float facing)
            {
                float cy = _s.BodyHeight * 0.30f, ry = _s.BodyHeight * 0.30f, rx = _s.BottomRadius * 0.72f;
                float dx = l.x / rx, dy = (l.y - cy) / ry;
                float a = SmoothStep((1f - Mathf.Sqrt(dx * dx + dy * dy)) / 0.35f) * SmoothStep(facing / 0.6f);
                return a > 0f ? Color.Lerp(c, _s.BellyColor, a * 0.55f * _s.Belly) : c;
            }

            /// <summary>Faint vertical ribs on the body's sides (a cactus's pleats), kept off the face.</summary>
            private Color RibsAt(Color c, Vector2 l, float sideSine)
            {
                float phi = Mathf.Asin(Mathf.Clamp(sideSine, -1f, 1f));
                float k = Mathf.Abs(Mathf.Sin(phi * 3.2f + 0.2f));
                float line = SmoothStep((0.16f - k) / 0.12f);
                float side = SmoothStep((Mathf.Abs(sideSine) - 0.50f) / 0.20f);
                float a = line * side * 0.28f * _s.Ribs;
                return a > 0f ? Color.Lerp(c, _s.Deep, a) : c;
            }

            // -- limbs: two straight segments meeting at a square joint, with a rounded paw or foot at the end --

            private void DrawArm(bool near) => DrawLimb(true, near);

            private void DrawLeg(bool near) => DrawLimb(false, near);

            /// <summary>Where a limb's root, joint and end are drawn this frame (sheet pixels). The one source for both
            /// the painter and <see cref="DrawnLimbPointsForTest"/>.</summary>
            internal void LimbGeometry(bool arm, bool near, out Vector2 a, out Vector2 j, out Vector2 e) =>
                LimbGeometry(arm, near, out a, out j, out e, out _, out _);

            private void LimbGeometry(bool arm, bool near, out Vector2 a, out Vector2 j, out Vector2 e, out Vector2 u1,
                out Vector2 u2)
            {
                var s = _s;
                Limb limb;
                float upperLen, lowerLen;
                if (arm)
                {
                    // the shoulders sit on the body's round, a quarter turn either side of the face
                    float phi = near ? s.Turn - HalfPi : s.Turn + HalfPi;
                    a = ToWorld(OnBody(phi, s.ShoulderY) * 0.92f + new Vector2(0f, s.ShoulderY * 0.08f));
                    limb = near ? _p.Limbs.NearArm : _p.Limbs.FarArm;
                    // lift turns an arm that points left clockwise and one that points right anticlockwise (both up)
                    float lift = (Mathf.Cos(limb.Upper) < 0f ? -1f : 1f) * _p.ArmLift;
                    limb = new Limb(limb.Upper + lift, limb.Lower + lift);
                    upperLen = s.UpperArm;
                    lowerLen = s.Forearm;
                }
                else
                {
                    float side = near ? -1f : 1f;
                    a = ToWorld(new Vector2(side * s.HipX * Mathf.Cos(s.Turn), s.HipY));
                    limb = near ? _p.Limbs.NearLeg : _p.Limbs.FarLeg;
                    upperLen = s.Thigh;
                    lowerLen = s.Shin;
                }
                u1 = Dir(WorldAngle(limb.Upper));
                u2 = Dir(WorldAngle(limb.Lower));
                j = a + u1 * upperLen;
                e = j + u2 * lowerLen;
            }

            private void DrawLimb(bool arm, bool near)
            {
                var s = _s;
                LimbGeometry(arm, near, out var a, out var j, out var e, out var u1, out var u2);
                float r = arm ? s.ArmRadius : s.LegRadius;
                float rEnd = arm ? s.HandRadius : s.FootRadius;
                float darken = near ? 0f : 0.30f;
                float pad = Mathf.Max(r, rEnd) + s.OutlineWidth + 2f;
                int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(j.x, e.x)) - pad));
                int x1 = Mathf.Min(W - 1, Mathf.CeilToInt(Mathf.Max(a.x, Mathf.Max(j.x, e.x)) + pad));
                int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.y, Mathf.Min(j.y, e.y)) - pad));
                int y1 = Mathf.Min(H - 1, Mathf.CeilToInt(Mathf.Max(a.y, Mathf.Max(j.y, e.y)) + pad));
                float rc = Mathf.Min(s.JointRound, r - 0.5f);
                for (int y = y0; y <= y1; y++)
                {
                    for (int x = x0; x <= x1; x++)
                    {
                        var p = new Vector2(x + 0.5f, y + 0.5f);
                        // each segment a box running past the joint by its half-width, so the joint's corner is square
                        float d1 = SdSegmentBox(p, a, j, u1, r, 0f, r, rc);
                        float d2 = SdSegmentBox(p, j, e, u2, r, r, 0f, rc);
                        float dRoot = (p - a).magnitude - r;
                        float dEnd = (p - e).magnitude - rEnd;
                        float d = Mathf.Min(Mathf.Min(d1, d2), Mathf.Min(dRoot, SmoothMin(d2, dEnd, 1.2f)));
                        if (d - s.OutlineWidth > 0.5f) continue;
                        Vector3 n;
                        if (dEnd <= Mathf.Min(d1, d2) + 0.6f) n = TubeNormal(p, e, rEnd);
                        else
                        {
                            // blend the two segments' shading across the joint (B560: no hard seam at the elbow)
                            float w = SmoothStep(0.5f + (d1 - d2) / 3f);
                            var n1 = CylinderNormal(p, a, u1, r);
                            var n2 = CylinderNormal(p, j, u2, r);
                            n = Normalize(new Vector3(n1.x + (n2.x - n1.x) * w, n1.y + (n2.y - n1.y) * w,
                                n1.z + (n2.z - n1.z) * w));
                        }
                        Outlined(x, y, d, Tone(n, darken), s.LimbOutline);
                    }
                }
            }

            // -- ground: the shadow, and the dust kicked up on the landing --

            private void DrawShadow()
            {
                var s = _s;
                float lift = Mathf.Max(0f, _p.Hop);
                float rx = s.ShadowRx - lift * 0.6f, ry = 4.4f - lift * 0.10f;
                float cx = _p.X + 2f, cy = s.Ground;
                float alpha = 0.34f - lift * 0.010f;
                for (int y = Mathf.Max(0, (int)(cy - ry - 3)); y <= Mathf.Min(H - 1, (int)(cy + ry + 3)); y++)
                {
                    for (int x = Mathf.Max(0, (int)(cx - rx - 3)); x <= Mathf.Min(W - 1, (int)(cx + rx + 3)); x++)
                    {
                        float dx = (x + 0.5f - cx) / rx, dy = (y + 0.5f - cy) / ry;
                        float r = Mathf.Sqrt(dx * dx + dy * dy);
                        float a = SmoothStep((1.08f - r) / 0.5f);
                        if (a > 0f) Blend(x, y, new Color(0.09f, 0.06f, 0.03f, alpha), a);
                    }
                }
            }

            private void DrawDust()
            {
                // a puff from each landing, drifting back (left) and fading through the step
                int age = _p.StepFrame;
                if (age > 3) return;
                float u = age / 4f;
                float cx = _p.X - 20f - age * 6.5f, cy = _s.Ground + 3f + age * 1.8f;
                float sc = Mathf.Lerp(0.75f, 1.3f, u);
                float alpha = (1f - u) * _s.Dust;
                Puff(cx, cy, 4.6f * sc, alpha);
                Puff(cx - 6.5f * sc, cy + 1.8f * sc, 3.2f * sc, alpha);
                Puff(cx + 5f * sc, cy - 0.8f * sc, 2.6f * sc, alpha);
            }

            private void Puff(float cx, float cy, float r, float alpha)
            {
                var c = new Vector2(cx, cy);
                for (int y = Mathf.Max(0, (int)(cy - r - 3)); y <= Mathf.Min(H - 1, (int)(cy + r + 3)); y++)
                {
                    for (int x = Mathf.Max(0, (int)(cx - r - 3)); x <= Mathf.Min(W - 1, (int)(cx + r + 3)); x++)
                    {
                        float d = (new Vector2(x + 0.5f, y + 0.5f) - c).magnitude - r;
                        float outer = Mathf.Clamp01(0.5f - (d - 1.4f));
                        if (outer <= 0f) continue;
                        float inner = Mathf.Clamp01(0.5f - d);
                        var col = Color.Lerp(new Color(0.42f, 0.32f, 0.18f, 0.55f), new Color(1f, 0.98f, 0.9f, 0.92f), inner);
                        Blend(x, y, col, outer * alpha);
                    }
                }
            }
        }

        // ---- SDF helpers ----------------------------------------------------------------------------------------

        private static Vector2 Dir(float angle) => new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));

        /// <summary>The normal of an endless cylinder of radius <paramref name="r"/> along <paramref name="u"/>
        /// through <paramref name="a"/>: shading that runs unbroken along a limb, past its joint.</summary>
        private static Vector3 CylinderNormal(Vector2 p, Vector2 a, Vector2 u, float r)
        {
            var q = p - a;
            float side = Mathf.Clamp((-q.x * u.y + q.y * u.x) / Mathf.Max(0.5f, r), -1f, 1f);
            return new Vector3(-u.y * side, u.x * side, Mathf.Sqrt(1f - side * side));
        }

        /// <summary>A box along a→b (unit direction <paramref name="u"/>), <paramref name="r"/> either side of it,
        /// running on past a by <paramref name="extA"/> and past b by <paramref name="extB"/>, its corners rounded by
        /// <paramref name="rc"/>.</summary>
        private static float SdSegmentBox(Vector2 p, Vector2 a, Vector2 b, Vector2 u, float r, float extA, float extB, float rc)
        {
            float len = (b - a).magnitude;
            float half = 0.5f * (len + extA + extB);
            var c = a + u * (0.5f * (len + extB - extA));
            var q = p - c;
            float lx = Mathf.Abs(q.x * u.x + q.y * u.y) - (half - rc);
            float ly = Mathf.Abs(-q.x * u.y + q.y * u.x) - (r - rc);
            float ox = Mathf.Max(lx, 0f), oy = Mathf.Max(ly, 0f);
            return Mathf.Sqrt(ox * ox + oy * oy) + Mathf.Min(Mathf.Max(lx, ly), 0f) - rc;
        }

        /// <summary>Distance to a capsule whose radius runs from <paramref name="ra"/> to <paramref name="rb"/>, and the
        /// closest point on its axis.</summary>
        private static float SdTapered(Vector2 p, Vector2 a, Vector2 b, float ra, float rb, out Vector2 closest)
        {
            Vector2 ba = b - a;
            float l2 = Vector2.Dot(ba, ba);
            float h = l2 < 1e-5f ? 0f : Mathf.Clamp01(Vector2.Dot(p - a, ba) / l2);
            closest = a + ba * h;
            return (p - closest).magnitude - Mathf.Lerp(ra, rb, h);
        }

        /// <summary>The normal of a tube of radius <paramref name="r"/> around its axis point <paramref name="c"/>.</summary>
        private static Vector3 TubeNormal(Vector2 p, Vector2 c, float r)
        {
            var q = (p - c) / Mathf.Max(0.5f, r);
            float m2 = q.x * q.x + q.y * q.y;
            if (m2 > 1f)
            {
                float m = Mathf.Sqrt(m2);
                return new Vector3(q.x / m, q.y / m, 0f);
            }
            return new Vector3(q.x, q.y, Mathf.Sqrt(1f - m2));
        }

        private static float SdEllipse(Vector2 p, Vector2 c, float rx, float ry)
        {
            float lx = p.x - c.x, ly = p.y - c.y;
            float qx = lx / rx, qy = ly / ry;
            float k0 = Mathf.Sqrt(qx * qx + qy * qy);
            if (k0 < 1e-5f) return -Mathf.Min(rx, ry);
            float gx = lx / (rx * rx), gy = ly / (ry * ry);
            float k1 = Mathf.Sqrt(gx * gx + gy * gy);
            return k0 * (k0 - 1f) / k1;
        }

        private static float SmoothMin(float a, float b, float k)
        {
            float h = Mathf.Clamp01(0.5f + 0.5f * (b - a) / k);
            return Mathf.Lerp(b, a, h) - k * h * (1f - h);
        }

        private static float SmoothStep(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }

        private static float Dot(Vector3 a, Vector3 b) => a.x * b.x + a.y * b.y + a.z * b.z;

        private static Vector3 Normalize(Vector3 v)
        {
            float m = Mathf.Sqrt(v.x * v.x + v.y * v.y + v.z * v.z);
            return new Vector3(v.x / m, v.y / m, v.z / m);
        }
    }
}
