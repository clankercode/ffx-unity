using System;

namespace FFXU.Runtime.Looks
{
    /// <summary>
    /// The shape of a caustics field (<see cref="CausticsField"/>): the pattern of light through a rippling water
    /// surface. A plain value: two equal settings and times give the same picture on every machine.
    /// </summary>
    [Serializable]
    public struct CausticsSettings : IEquatable<CausticsSettings>
    {
        /// <summary>Wave cycles across one unit of V (the field's height): larger is a finer net.</summary>
        public float Scale;
        /// <summary>Time scale of the whole field; 1 is a calm pool. The user's clock is multiplied by it.</summary>
        public float Speed;
        /// <summary>0..1: how thin the bright filaments are (0 soft glows, 1 hairlines).</summary>
        public float Sharpness;
        /// <summary>Gain on the result before it is clamped to 0..1.</summary>
        public float Brightness;
        /// <summary>Exponent on the result: above 1 darkens the field between the filaments.</summary>
        public float Contrast;
        /// <summary>How much the net is bent out of its regular shape (a slow domain warp); 0 is none.</summary>
        public float Distortion;
        /// <summary>How strongly the surface focuses the light: higher folds more of the field into filaments.</summary>
        public float Focus;
        /// <summary>The first wave layer's drift: direction in degrees and speed in field heights a second.</summary>
        public float Layer1Angle, Layer1Drift;
        /// <summary>The second wave layer: its scale relative to the first, its weight, and its own drift.</summary>
        public float Layer2Scale, Layer2Weight, Layer2Angle, Layer2Drift;
        /// <summary>Width over height of the area the field covers, so a stretched texture keeps round cells.</summary>
        public float Aspect;
        /// <summary>Picks the waves' directions, lengths and phases.</summary>
        public int Seed;
        /// <summary>Whole wave cycles across the field, so a texture of it repeats without a seam.</summary>
        public bool Tileable;

        public static CausticsSettings Default => new CausticsSettings
        {
            Scale = 2f, Speed = 1f, Sharpness = .5f, Brightness = 1f, Contrast = 1f, Distortion = 1f, Focus = 1.2f,
            Layer1Angle = 35f, Layer1Drift = .02f,
            Layer2Scale = 1.83f, Layer2Weight = .8f, Layer2Angle = 140f, Layer2Drift = .035f,
            Aspect = 1f, Seed = 1, Tileable = false,
        };

        public bool Equals(CausticsSettings o) =>
            Scale == o.Scale && Speed == o.Speed && Sharpness == o.Sharpness && Brightness == o.Brightness
            && Contrast == o.Contrast && Distortion == o.Distortion && Focus == o.Focus
            && Layer1Angle == o.Layer1Angle && Layer1Drift == o.Layer1Drift && Layer2Scale == o.Layer2Scale
            && Layer2Weight == o.Layer2Weight && Layer2Angle == o.Layer2Angle && Layer2Drift == o.Layer2Drift
            && Aspect == o.Aspect && Seed == o.Seed && Tileable == o.Tileable;
        public override bool Equals(object o) => o is CausticsSettings other && Equals(other);
        public override int GetHashCode() => (Scale, Speed, Sharpness, Seed, Layer2Scale, Aspect).GetHashCode();
    }
}
