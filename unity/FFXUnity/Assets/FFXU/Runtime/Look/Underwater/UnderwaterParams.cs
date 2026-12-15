#nullable enable
using UnityEngine;

namespace FFXU.Runtime.Looks.Underwater
{
    /// <summary>
    /// Lane B93: which set of the look's numbers is drawn. <see cref="Clear"/> and <see cref="Atmospheric"/> are the
    /// player's choices (Settings › Graphics › Underwater); <see cref="R8"/> is lane R8's look as it landed, kept for
    /// before-and-after pictures and cost runs (<c>--underwater-preset=r8</c>, developer builds).
    /// </summary>
    public enum UnderwaterPreset { Clear = 0, Atmospheric = 1, R8 = 2 }

    /// <summary>
    /// Lanes R8 and B93: the underwater look's numbers. World units are the game's (a character stands about 15 tall;
    /// 10 units a metre), so distances here are in those. Colours are linear.
    /// </summary>
    public struct UnderwaterParams
    {
        /// <summary>The water's colour where it is deepest, and how much a far pixel takes of it.</summary>
        public Color FogColour; public float FogAmount;
        /// <summary>Extinction per world unit for red, green, blue: red goes first, blue carries furthest.</summary>
        public Vector3 Absorb;
        /// <summary>
        /// Distance before the fog starts (world units, 10 a metre): the near field stays clear so the fighters keep
        /// their warmth and contrast; the fog eases in over as much again.
        /// </summary>
        public float FogStart;
        /// <summary>
        /// Lane B93: the gentle colour, a multiply and a lift over the world (linear). (1, 1, 1) and 0 leave the picture
        /// as it is (R8). A light blue-green: red a little down, blue and green kept, a small cool lift.
        /// </summary>
        public Color Grade, Lift;
        /// <summary>The light from the surface: its colour, its direction (towards the scene, world), its fade per unit
        /// of depth below the surface.</summary>
        public Color LightColour; public Vector3 LightDirection; public float DepthFade;
        /// <summary>Caustics: field units per world unit, strength, how much they add light of their own, and how
        /// sharply they favour up-facing surfaces.</summary>
        public float CausticScale, CausticStrength, CausticTint, CausticFacing;
        /// <summary>Shafts: strength, columns per world unit, march length (world units), samples.</summary>
        public float ShaftStrength, ShaftScale, ShaftLength; public int ShaftSamples;
        /// <summary>
        /// Wobble: amplitude (fraction of the picture's height), waves across the height, speed, and (lane B93) the
        /// distance it starts at: nearer pixels are never bent, and a bent pixel never takes a nearer one's colour, so
        /// the fighters, their outlines and the UI stay put. 0 for the start bends the whole picture (R8).
        /// </summary>
        public float WobbleAmplitude, WobbleWaves, WobbleSpeed, WobbleStart;
        /// <summary>Motes: how many, the box around the camera (world), each one's size, brightness, drift speed.</summary>
        public int Motes; public float MoteBox, MoteSize, MoteBrightness, MoteDrift; public Color MoteColour;
        /// <summary>How much of the fog colour the sky (no depth) takes.</summary>
        public float SkyFog;

        /// <summary>
        /// Lane R8's look as it landed: a cool, dark blue-green water, fog from 6 m, gentle caustics, soft shafts, a few
        /// hundred motes and a full-screen wobble. Kept as <see cref="UnderwaterPreset.R8"/> (the "before").
        /// </summary>
        public static UnderwaterParams Default => new UnderwaterParams
        {
            FogColour = new Color(0.004f, 0.020f, 0.036f), FogAmount = 1f,
            Absorb = new Vector3(0.0055f, 0.0024f, 0.0017f),
            FogStart = 60f,
            Grade = Color.white, Lift = Color.clear,
            LightColour = new Color(0.55f, 0.85f, 0.95f), LightDirection = new Vector3(0.25f, -1f, 0.15f).normalized, DepthFade = 0.004f,
            CausticScale = 0.012f, CausticStrength = 0.9f, CausticTint = 0.6f, CausticFacing = 1.5f,
            ShaftStrength = 0.10f, ShaftScale = 0.045f, ShaftLength = 260f, ShaftSamples = 6,
            WobbleAmplitude = 0.0018f, WobbleWaves = 2.2f, WobbleSpeed = 1.1f, WobbleStart = 0f,
            Motes = 320, MoteBox = 120f, MoteSize = 0.22f, MoteBrightness = 0.55f, MoteDrift = 1f, MoteColour = new Color(0.65f, 0.85f, 0.9f),
            SkyFog = 1f,
        };

        /// <summary>
        /// Lane B93: the numbers for a scene. A battle must read as easily as on land (the owner, 2026-12-06: "should
        /// stay fairly clear ... easy to see for battle screens"), so in a battle there is no fog within the battle's
        /// distance, no bend of the picture, a light tint and soft caustics; the field and its cutscenes may be a little
        /// moodier. <see cref="UnderwaterPreset.Atmospheric"/> is moodier again, still lighter than R8.
        /// </summary>
        public static UnderwaterParams For(UnderwaterPreset preset, bool battle)
        {
            if (preset == UnderwaterPreset.R8) return Default;
            var p = Default;
            bool clear = preset == UnderwaterPreset.Clear;
            // a lighter, greener water than R8's near-black blue: the far rocks fade to it, never the fighters
            p.FogColour = clear ? new Color(0.020f, 0.070f, 0.085f) : new Color(0.012f, 0.045f, 0.065f);
            p.LightColour = new Color(0.60f, 0.90f, 0.95f);
            if (battle)
            {
                // the battle's distance stays clear: the camera sits 15-40 m from the fighters; the fog only takes the
                // far walls and the open water behind them, and never all of it
                p.FogStart = clear ? 450f : 300f;
                p.FogAmount = clear ? 0.55f : 0.75f;
                p.Absorb = clear ? new Vector3(0.0022f, 0.0010f, 0.0008f) : new Vector3(0.0035f, 0.0016f, 0.0012f);
                p.Grade = clear ? new Color(0.95f, 1.0f, 1.02f) : new Color(0.90f, 0.98f, 1.02f);
                p.Lift = clear ? new Color(0f, 0.004f, 0.006f) : new Color(0f, 0.006f, 0.010f);
                p.CausticStrength = clear ? 0.45f : 0.7f; p.CausticTint = clear ? 0.35f : 0.5f;
                p.ShaftStrength = clear ? 0.035f : 0.06f; p.ShaftSamples = 4;
                p.WobbleAmplitude = 0f; // never bend a battle: the outlines, numbers and UI are drawn unbent (B85)
                p.Motes = clear ? 110 : 180; p.MoteBrightness = clear ? 0.4f : 0.5f;
                p.SkyFog = clear ? 0.6f : 0.8f;
            }
            else
            {
                p.FogStart = clear ? 180f : 100f;
                p.FogAmount = clear ? 0.7f : 0.9f;
                p.Absorb = clear ? new Vector3(0.0030f, 0.0014f, 0.0010f) : new Vector3(0.0045f, 0.0020f, 0.0014f);
                p.Grade = clear ? new Color(0.93f, 0.99f, 1.02f) : new Color(0.87f, 0.97f, 1.02f);
                p.Lift = clear ? new Color(0f, 0.005f, 0.008f) : new Color(0f, 0.008f, 0.012f);
                p.CausticStrength = clear ? 0.6f : 0.85f; p.CausticTint = clear ? 0.45f : 0.6f;
                p.ShaftStrength = clear ? 0.05f : 0.09f; p.ShaftSamples = clear ? 4 : 6;
                // Atmospheric bends only the far water (beyond 30 m), never a nearer pixel; Clear never bends
                p.WobbleAmplitude = clear ? 0f : 0.0015f; p.WobbleStart = 300f;
                p.Motes = clear ? 160 : 260; p.MoteBrightness = clear ? 0.45f : 0.55f;
                p.SkyFog = clear ? 0.7f : 0.9f;
            }
            return p;
        }

        /// <summary>The caustics' own pattern (FFXU's caustics field): a calm, fine net.</summary>
        public static CausticsSettings CausticsLook
        {
            get
            {
                var c = CausticsSettings.Default;
                c.Scale = 1f; c.Speed = .55f; c.Sharpness = .55f; c.Brightness = 1.2f; c.Contrast = 1.3f; c.Tileable = false; c.Aspect = 1;
                return c;
            }
        }

        private static readonly int StrengthId = Shader.PropertyToID("_UwStrength"), TimeId = Shader.PropertyToID("_UwTime"),
            GammaId = Shader.PropertyToID("_UwGamma"), FogId = Shader.PropertyToID("_UwFogColour"), AbsorbId = Shader.PropertyToID("_UwAbsorb"),
            SurfaceId = Shader.PropertyToID("_UwSurface"), LightId = Shader.PropertyToID("_UwLight"), CausticId = Shader.PropertyToID("_UwCaustic"),
            ShaftsId = Shader.PropertyToID("_UwShafts"), WobbleId = Shader.PropertyToID("_UwWobble"), LightColourId = Shader.PropertyToID("_UwLightColour"),
            MotesId = Shader.PropertyToID("_UwMotes"), MoteColourId = Shader.PropertyToID("_UwMoteColour"), DebugId = Shader.PropertyToID("_UwDebug"),
            GradeId = Shader.PropertyToID("_UwGrade"), LiftId = Shader.PropertyToID("_UwLift"), GateId = Shader.PropertyToID("_UwGate");
        // --underwater-debug: developer builds only (R8's review follow-up)
        private static readonly float Debug = BuildFlavor.IsDev ? GameSettings.Int("underwater-debug", 0) : 0;

        /// <summary>Lane B381: the soft band around the surface (world units) over which the held look fades.</summary>
        public const float GateSoft = 3f;

        /// <summary>
        /// Lane B381: how much of the look a point gets when it is held below the surface (the shader's <c>Wet</c>, kept
        /// the same): with the eye above the water, 1 below the surface and 0 above it, eased over <see cref="GateSoft"/>
        /// each side; with the eye under water, all of it (everything is seen through water). The eye's side is eased over
        /// the same band, so a camera crossing the surface never switches the look at once (the steady rule). 1 when not
        /// held.
        /// </summary>
        public static float Wet(bool gate, float surface, float eyeY, float pointY)
        {
            if (!gate) return 1f;
            float held = Ease((surface + GateSoft - pointY) / (2f * GateSoft));
            float under = Ease((surface + GateSoft - eyeY) / (2f * GateSoft));
            return held + (1f - held) * under;
        }

        private static float Ease(float x)
        {
            float t = Mathf.Clamp01(x);
            return t * t * (3f - 2f * t);
        }

        /// <summary>Lane B381: the shader's <c>_UwGate</c>: (held, soft band, 0, 0).</summary>
        public static Vector4 GateOf(UnderwaterSense sense) =>
            !GateOff && UnderwaterSense.GatesBySurface(sense.Why, sense.Surface) ? new Vector4(1f, GateSoft, 0f, 0f) : Vector4.zero;

        /// <summary>Lane B381, developer builds: <c>--underwater-gate=off</c> draws the look as before the gate (before
        /// and after pictures and cost from one build).</summary>
        private static readonly bool GateOff = BuildFlavor.IsDev && GameSettings.Arg("underwater-gate") == "off";

        /// <summary>Sets the material's values for this frame.</summary>
        public void Apply(Material m, UnderwaterSense sense, float strength, float time)
        {
            var camera = StateView3D.ClassicCamera;
            m.SetFloat(StrengthId, strength);
            m.SetFloat(TimeId, time);
            // the classic path draws into a gamma (display-valued) target; the HDR remaster path into a linear one
            m.SetFloat(GammaId, camera != null && !camera.allowHDR ? 1 : 0);
            m.SetVector(FogId, new Vector4(FogColour.r, FogColour.g, FogColour.b, FogAmount));
            m.SetVector(AbsorbId, new Vector4(Absorb.x, Absorb.y, Absorb.z, FogStart));
            m.SetVector(SurfaceId, new Vector4(sense.Surface ?? 0, sense.Surface.HasValue ? 1 : 0, DepthFade, SkyFog));
            m.SetVector(GateId, GateOf(sense));
            m.SetVector(LightId, LightDirection);
            m.SetVector(CausticId, new Vector4(CausticScale, CausticStrength, CausticTint, CausticFacing));
            m.SetVector(ShaftsId, new Vector4(ShaftStrength, ShaftScale, ShaftLength, ShaftSamples));
            m.SetVector(WobbleId, new Vector4(WobbleAmplitude, WobbleWaves, WobbleSpeed, WobbleStart));
            m.SetVector(GradeId, new Vector4(Grade.r, Grade.g, Grade.b, 0));
            m.SetVector(LiftId, new Vector4(Lift.r, Lift.g, Lift.b, 0));
            m.SetColor(LightColourId, LightColour);
            m.SetVector(MotesId, new Vector4(MoteBox, MoteSize, MoteBrightness, MoteDrift));
            m.SetColor(MoteColourId, MoteColour);
            m.SetFloat(DebugId, Debug);
        }
    }
}
