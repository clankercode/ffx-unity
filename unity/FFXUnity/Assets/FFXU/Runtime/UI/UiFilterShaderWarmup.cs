// FFXU (lane B491, boss-bars-nits): UI Toolkit draws a VisualElement's style.filter (the boss bars' FINAL FORM
// watermark blur, menu blur) through two built-in hidden shaders that it finds by name at run time. Nothing else
// references them, so a player compiles their variants the first time a filtered element is drawn: a possible hitch
// at the first FINAL FORM. This warms both at boot, next to the other prewarmed shaders (RebuiltRoom.PrewarmShaders),
// and keeps the collection for the session. The boot log names both (the brief's check).
using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.UI
{
    internal static class UiFilterShaderWarmup
    {
        /// <summary>The shader a blur filter draws its passes with.</summary>
        internal const string BlurShaderName = "Hidden/UIR/GaussianBlur";
        /// <summary>The shader a colour filter (tint, brightness, contrast, opacity...) draws with.</summary>
        internal const string ColorShaderName = "Hidden/UIR/ColorEffect";

        /// <summary>True once the blur shader's variants are compiled and kept.</summary>
        internal static bool BlurWarmed { get; private set; }
        /// <summary>True once the colour shader's variants are compiled and kept.</summary>
        internal static bool ColorWarmed { get; private set; }
        /// <summary>How many variants the kept collection holds.</summary>
        internal static int VariantCount { get; private set; }
        /// <summary>How long the warm-up took; 0 before it ran.</summary>
        internal static float Milliseconds { get; private set; }
        /// <summary>What the boot line reports: each shader warmed or missing, the variant count and the time.</summary>
        internal static string Status { get; private set; } = "not warmed";

        private static ShaderVariantCollection _kept;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            WarmUp();
            Debug.Log(BootLine());
        }

        /// <summary>The boot log line.</summary>
        internal static string BootLine() => "ffx ui: UI filter shaders " + Status;

        /// <summary>
        /// Compiles both shaders' variants once and keeps them. True when both are warmed. A missing shader is
        /// reported and looked for again on a later call; a failure never stops the game: the first filtered element
        /// then compiles its variant as before.
        /// </summary>
        internal static bool WarmUp()
        {
            if (BlurWarmed && ColorWarmed) return true;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            int blurAdded = 0, colorAdded = 0, variants = 0;
            string blurState = "NOT FOUND", colorState = "NOT FOUND", failure = null;
            try
            {
                var collection = new ShaderVariantCollection
                    { name = "FFXU UI filter shader warmup", hideFlags = HideFlags.HideAndDontSave };
                Shader blur = Shader.Find(BlurShaderName);
                Shader color = Shader.Find(ColorShaderName);
                if (blur != null) blurAdded = AddEveryPassType(collection, blur);
                if (color != null) colorAdded = AddEveryPassType(collection, color);
                variants = collection.variantCount;
                if (variants > 0) collection.WarmUp();
                _kept = collection;
                BlurWarmed = blurAdded > 0;
                ColorWarmed = colorAdded > 0;
                blurState = blur == null ? "NOT FOUND" : blurAdded > 0 ? "warmed" : "NO PASS";
                colorState = color == null ? "NOT FOUND" : colorAdded > 0 ? "warmed" : "NO PASS";
            }
            catch (Exception e)
            {
                failure = e.GetType().Name + ": " + e.Message;
                Debug.LogWarning("ffx ui: UI filter shader warm-up failed: " + e);
            }
            VariantCount = variants;
            Milliseconds = (float)watch.Elapsed.TotalMilliseconds;
            Status = BlurShaderName + " " + blurState + ", " + ColorShaderName + " " + colorState +
                " (" + variants.ToString(CultureInfo.InvariantCulture) + " variants, " +
                Milliseconds.ToString("0.0", CultureInfo.InvariantCulture) + " ms)" +
                (failure == null ? "" : "; failed: " + failure);
            Status += KeywordNote;
            return BlurWarmed && ColorWarmed;
        }

        // Shader exposes no list of a shader's keywords at run time, so nothing can say which keyword variants a
        // filter draws with; the variants are warmed with none set, and the boot line says so.
        private const string KeywordNote = "; warmed with no keywords (a shader's keywords cannot be read at run time)";

        /// <summary>
        /// Adds a variant for every pass type the shader has, with no keywords: the pass types and the keyword space of
        /// a built-in shader cannot be read at run time, and Unity refusing a variant for a pass type the shader lacks is
        /// the only probe (a refused pass type has nothing to warm). Returns how many variants were added.
        /// </summary>
        private static int AddEveryPassType(ShaderVariantCollection collection, Shader shader)
        {
            int added = 0;
            foreach (PassType pass in (PassType[])Enum.GetValues(typeof(PassType)))
                if (TryAdd(collection, shader, pass, Array.Empty<string>())) added++;
            return added;
        }

        /// <summary>Adds the variant; false when the shader has no pass of that type.</summary>
        private static bool TryAdd(ShaderVariantCollection collection, Shader shader, PassType pass, string[] keywords)
        {
            try
            {
                collection.Add(new ShaderVariantCollection.ShaderVariant(shader, pass, keywords));
                return true;
            }
            catch (Exception)
            {
                return false; // no pass of this type in this shader
            }
        }
    }
}
