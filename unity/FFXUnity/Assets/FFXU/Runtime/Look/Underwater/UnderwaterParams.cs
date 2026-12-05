#nullable enable
using UnityEngine;

namespace FFXU.Runtime.Looks.Underwater
{
    /// <summary>
    /// Lane R8: the underwater look's numbers. World units are the game's (a character stands about 15 tall), so
    /// distances here are in those. Colours are linear.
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
        /// <summary>The light from the surface: its colour, its direction (towards the scene, world), its fade per unit
        /// of depth below the surface.</summary>
        public Color LightColour; public Vector3 LightDirection; public float DepthFade;
        /// <summary>Caustics: field units per world unit, strength, how much they add light of their own, and how
        /// sharply they favour up-facing surfaces.</summary>
        public float CausticScale, CausticStrength, CausticTint, CausticFacing;
        /// <summary>Shafts: strength, columns per world unit, march length (world units), samples.</summary>
        public float ShaftStrength, ShaftScale, ShaftLength; public int ShaftSamples;
        /// <summary>Wobble: amplitude (fraction of the picture's height), waves across the height, speed.</summary>
        public float WobbleAmplitude, WobbleWaves, WobbleSpeed;
        /// <summary>Motes: how many, the box around the camera (world), each one's size, brightness, drift speed.</summary>
        public int Motes; public float MoteBox, MoteSize, MoteBrightness, MoteDrift; public Color MoteColour;
        /// <summary>How much of the fog colour the sky (no depth) takes.</summary>
        public float SkyFog;

        /// <summary>
        /// The defaults: a cool blue-green water, gentle caustics, soft shafts, a few hundred motes. Picked against
        /// the Besaid fight and Baaj (README: Look).
        /// </summary>
        public static UnderwaterParams Default => new UnderwaterParams
        {
            FogColour = new Color(0.004f, 0.020f, 0.036f), FogAmount = 1f,
            Absorb = new Vector3(0.0055f, 0.0024f, 0.0017f),
            FogStart = 60f,
            LightColour = new Color(0.55f, 0.85f, 0.95f), LightDirection = new Vector3(0.25f, -1f, 0.15f).normalized, DepthFade = 0.004f,
            CausticScale = 0.012f, CausticStrength = 0.9f, CausticTint = 0.6f, CausticFacing = 1.5f,
            ShaftStrength = 0.10f, ShaftScale = 0.045f, ShaftLength = 260f, ShaftSamples = 6,
            WobbleAmplitude = 0.0018f, WobbleWaves = 2.2f, WobbleSpeed = 1.1f,
            Motes = 320, MoteBox = 120f, MoteSize = 0.22f, MoteBrightness = 0.55f, MoteDrift = 1f, MoteColour = new Color(0.65f, 0.85f, 0.9f),
            SkyFog = 1f,
        };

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
            MotesId = Shader.PropertyToID("_UwMotes"), MoteColourId = Shader.PropertyToID("_UwMoteColour"), DebugId = Shader.PropertyToID("_UwDebug");
        private static readonly float Debug = GameSettings.Int("underwater-debug", 0);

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
            m.SetVector(LightId, LightDirection);
            m.SetVector(CausticId, new Vector4(CausticScale, CausticStrength, CausticTint, CausticFacing));
            m.SetVector(ShaftsId, new Vector4(ShaftStrength, ShaftScale, ShaftLength, ShaftSamples));
            m.SetVector(WobbleId, new Vector4(WobbleAmplitude, WobbleWaves, WobbleSpeed, 0));
            m.SetColor(LightColourId, LightColour);
            m.SetVector(MotesId, new Vector4(MoteBox, MoteSize, MoteBrightness, MoteDrift));
            m.SetColor(MoteColourId, MoteColour);
            m.SetFloat(DebugId, Debug);
        }
    }
}
