// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/ClassicMaterials.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: fixed shaders with pass-state material properties; character
// cards drawn as the game draws them (lane B225).
#nullable enable
using System;
using System.Linq;
using FFXU.Api;
using FFXU.Gd;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime
{
    public static class ClassicMaterials
    {
        private static readonly string[] PassOrder = { "OpaqueNoMSAA", "TransparentNoMSAA", "postTransparent", "Opaque", "Transparent" };
        private static readonly float[] One = { 1, 1, 1, 1 }, Zero = { 0, 0, 0, 0 };
        private static readonly Vector4[] Directions = new Vector4[3], Colours = new Vector4[3];
        public struct State
        {
            public CullMode Cull;
            public CompareFunction Test;
            public bool Write, Blend, Post;
            public BlendMode Src, Dst;
            public BlendOp Op;
        }
        private static PassStates? MapPass(MaterialExtras extras)
        {
            if (extras.Passes == null) return null;
            foreach (var name in PassOrder)
                foreach (var pass in extras.Passes)
                    if (pass.Name == name) return pass;
            return extras.Passes.FirstOrDefault();
        }
        private static BlendMode Factor(string? name, BlendMode fallback) => name switch {
            "ZERO" => BlendMode.Zero, "ONE" => BlendMode.One,
            "SRC_ALPHA" => BlendMode.SrcAlpha, "INV_SRC_ALPHA" => BlendMode.OneMinusSrcAlpha,
            "DEST_ALPHA" => BlendMode.DstAlpha, "INV_DEST_ALPHA" => BlendMode.OneMinusDstAlpha,
            "SRC_COLOR" => BlendMode.SrcColor, "INV_SRC_COLOR" => BlendMode.OneMinusSrcColor,
            "DEST_COLOR" => BlendMode.DstColor, "INV_DEST_COLOR" => BlendMode.OneMinusDstColor,
            "SRC_ALPHA_SAT" => BlendMode.SrcAlphaSaturate, _ => fallback
        };
        public static State StateOf(MaterialExtras extras, bool forceBlend)
        {
            var pass = MapPass(extras);
            bool ccw = pass?.FrontCcw ?? false;
            bool blend = forceBlend || pass?.Blend != null;
            return new State {
                Cull = pass == null ? (extras.AlphaMode == "MASK" ? CullMode.Off : CullMode.Back) : pass.Cull switch {
                    "NONE" => CullMode.Off, "FRONT" => ccw ? CullMode.Front : CullMode.Back,
                    _ => ccw ? CullMode.Back : CullMode.Front
                },
                Test = pass?.DepthTest == false ? CompareFunction.Always : pass?.DepthFunc switch {
                    "NEVER" => CompareFunction.Never, "LESS" => CompareFunction.Less, "EQUAL" => CompareFunction.Equal,
                    "GREATER" => CompareFunction.Greater, "GREATER_EQUAL" => CompareFunction.GreaterEqual,
                    "NOT_EQUAL" => CompareFunction.NotEqual, "ALWAYS" => CompareFunction.Always, _ => CompareFunction.LessEqual
                },
                Write = pass?.DepthWrite ?? !forceBlend, Blend = blend, Post = pass?.Name == "postTransparent",
                Src = Factor(pass?.Blend?.Src, blend ? BlendMode.SrcAlpha : BlendMode.One),
                Dst = Factor(pass?.Blend?.Dst, blend ? BlendMode.OneMinusSrcAlpha : BlendMode.Zero),
                Op = pass?.Blend?.Op switch { "REV_SUBTRACT" => BlendOp.ReverseSubtract, "SUBTRACT" => BlendOp.Subtract,
                    "MIN" => BlendOp.Min, "MAX" => BlendOp.Max, _ => BlendOp.Add }
            };
        }
        /// <summary>
        /// Lane B174: the face culling the game draws a character material with: its mapped pass's cull and front-face
        /// order (<see cref="StateOf"/>), Back when the import wrote no passes. The material is cut and blended as its
        /// card rules say (<see cref="IsCharacterCard"/>), but which faces show is the game's: a <c>DOUBLE_SIDED</c>
        /// variant (pass cull <c>NONE</c>) is drawn from both sides (Off), so a two-sided body such as a flan's innards,
        /// wound inward, shows its near wall and not only the far one.
        /// </summary>
        internal static CullMode CharacterCull(MaterialExtras x) => MapPass(x) == null ? CullMode.Back : StateOf(x, false).Cull;

        /// <summary>
        /// Lane B225: a character material whose mapped pass blends (the <c>ALPHA_ENABLED</c> variants: hair cards,
        /// cloth fringes, lenses): the game draws it in its Transparent pass over what is behind, with the depth write,
        /// the cut and the alpha that pass has. Lane B40 drew only the lens subset (<see cref="IsCharacterGlass"/>) that
        /// way and every other one opaque with the cut, which hardens each card's edge.
        /// </summary>
        internal static bool IsCharacterBlended(MaterialExtras x) => MapPass(x)?.Blend != null;

        /// <summary>Lane B40: the lens subset of <see cref="IsCharacterBlended"/> (<c>SPECULAR_SUGIMOTO</c> with it).</summary>
        internal static bool IsCharacterGlass(MaterialExtras x) =>
            x.Switches.Contains("ALPHA_ENABLED") && x.Switches.Contains("SPECULAR_SUGIMOTO") && MapPass(x)?.Blend != null;

        /// <summary>
        /// Lane B225: a character material whose mapped pass is unblended under <c>alpha_to_coverage</c> while its pixel
        /// program never reads <c>AlphaThreshold</c> (the high-detail field models' hair and head parts, c102 material 22):
        /// the game has no alpha test there, the texture's alpha is sample coverage, so the card's edge is soft. FFXU cut
        /// every character material at <c>AlphaThreshold</c> (0.8 there), which took the strands' edges away: over the
        /// covered texels of c102's hair 4.7 % lie between 0.05 and the cut, 18 % for c006's material 5.
        /// </summary>
        internal static bool IsCharacterCoverage(MaterialExtras x)
        {
            var pass = MapPass(x);
            return pass != null && pass.Blend == null && pass.AlphaToCoverage == true
                && (pass.PsReads?.Contains("AlphaThreshold") != true);
        }

        /// <summary>
        /// Lane B225: a character card: a material the game draws with a soft edge, blended with its own alpha
        /// (<see cref="IsCharacterBlended"/>, or coverage emulated by blending: <see cref="IsCharacterCoverage"/>).
        /// Cards draw after the opaque parts, each at its own queue (<see cref="CardQueue"/>).
        /// </summary>
        internal static bool IsCharacterCard(MaterialExtras x) => IsCharacterBlended(x) || IsCharacterCoverage(x);

        /// <summary>
        /// Lane B225 review: a card that takes a queue of its own (<see cref="CardQueue"/>). Not a lens
        /// (<see cref="IsCharacterGlass"/>): the 86 lenses keep what lane B40 gave them, the game's blended queue (3100),
        /// and no real-time shadow, as before this lane.
        /// </summary>
        internal static bool IsOrderedCard(MaterialExtras x) => IsCharacterCard(x) && !IsCharacterGlass(x);

        /// <summary>
        /// The cut of a coverage card emulated by blending. Alpha-to-coverage with 4 samples covers no sample while the
        /// alpha is under 1/8 (2 samples: under 1/4), so texels under it draw nothing and write no depth; above it the
        /// resolved coverage is the alpha, which is what blending gives.
        /// </summary>
        internal const float CoverageFloor = 0.125f;

        /// <summary>Lane B225: the alpha cut of a character material: the game's, or <see cref="CoverageFloor"/> for coverage.</summary>
        internal static float CharacterCut(MaterialExtras x) => IsCharacterCoverage(x) ? CoverageFloor : Value(x, "AlphaThreshold");

        /// <summary>Lane B225: the most cards one model gets a queue of its own for.</summary>
        internal const int CardSlots = 80;

        /// <summary>
        /// Lane B336: two-pass ordered character card rendering. Solid core pixels (<c>c.a * MaterialColour.a >= CardCoreCut</c>)
        /// draw opaque with depth write in <see cref="CardCorePassName"/> (<see cref="CardCoreQueue"/>, after the opaque body and
        /// before the AfterOpaque SSAO, lane B438) so overlapping hair/cloth layers sort by real depth across submeshes and
        /// characters; the core is in the SSAO prepass too (<see cref="CardCoreDepthNormalsPassName"/>), so it takes its own
        /// occlusion, never a background wall's crease. Soft fringe pixels
        /// (<c>_AlphaThreshold &lt;= alpha &lt; CardCoreCut</c>) blend in <c>UniversalForward</c> with depth write off
        /// (<see cref="CardQueue"/>), preventing semi-transparent edges from punching depth holes through layers behind them.
        /// </summary>
        internal const string CardCorePassName = "FFXU_CardCore";
        /// <summary>
        /// Lane B438: the core's depth and normal in the SSAO depth-normals prepass. With the core drawn before the
        /// AfterOpaque SSAO (<see cref="ClassicPost.CardCoreEvent"/>) it is shaded like the opaque body round it; without
        /// it the skin by Kimahri's beard was darkened and the beard core painted over the chin was not.
        /// </summary>
        internal const string CardCoreDepthNormalsPassName = "FFXU_CardCoreDepthNormals";
        internal const int CardCoreQueue = 2450;
        internal const float CardCoreCut = 0.9f;
        internal const float CardCoreDisabled = 2f;
        internal static readonly int CardCoreCutId = Shader.PropertyToID("_CardCoreCut");

        /// <summary>
        /// Lane B459 (review): the smallest share of a card's drawn texels (alpha at or above its cut) that must reach
        /// <see cref="CardCoreCut"/> for the two-pass split. Below it the core pass draws a speck and the rest of the
        /// card is fringe that writes no depth. Census of 1,221 two-pass cards in 857 models: 6 have no core texel, 6
        /// a token one (w074 1 of 9,352 drawn texels, w092 3 of 35,175, m020 materials 0/2/3/4 78 of 262,144: 0.03 %
        /// at most); the smallest real cores are 2.3 % (m016, m232, m241) and 3.3 % (f105, f108).
        /// </summary>
        internal const float CardCoreMinShare = 0.01f;

        /// <summary>
        /// Lane B459: whether a card has a core: enough texels (<see cref="CardCoreMinShare"/> of those its cut leaves)
        /// whose alpha times <c>MaterialColour.a</c> reaches <see cref="CardCoreCut"/>. A card without (f176, the
        /// airship destination map's red route arrow, alpha 0.75 on every texel; s022, w075, w074, w092, m020) drew
        /// little or nothing in <see cref="CardCorePassName"/> and the rest as a fringe that writes no depth, so every
        /// blended draw after it (the map's sheets at 3100+, the game's refraction water at 3790/3800, FFXU's
        /// Remastered water) painted over it where the game's own pass, which writes depth, hides them. Such a card
        /// keeps the game's pass: one blended draw with its depth write. A null <paramref name="alphas"/> (a texture
        /// the classic loader did not decode) is unknown: the card is taken to have a core, as before.
        /// </summary>
        internal static bool HasCardCore(MaterialExtras x, int[]? alphas)
        {
            if (alphas == null) return true;
            float colourAlpha = x.Floats("MaterialColour", One)[3];
            float cut = CharacterCut(x);
            long drawn = 0, core = 0;
            for (int i = 0; i < 256; i++)
            {
                float a = i / 255f;
                if (alphas[i] == 0 || a < cut) continue;
                drawn += alphas[i];
                if (a * colourAlpha >= CardCoreCut) core += alphas[i];
            }
            return core > 0 && core >= CardCoreMinShare * drawn;
        }

        internal static bool UsesTwoPassCard(MaterialExtras x, bool character, State s, int[]? alphas = null) =>
            character && IsOrderedCard(x) && !s.Post && s.Write
            && s.Src == BlendMode.SrcAlpha && s.Dst == BlendMode.OneMinusSrcAlpha && s.Op == BlendOp.Add
            && HasCardCore(x, alphas);

        /// <summary>
        /// Lane B459: the alpha histogram (256 counts) of each texture the classic loader decoded (it reads every texel
        /// once, on the decode worker). Textures it did not decode are unknown, unless they are readable (tests).
        /// </summary>
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Texture2D, int[]> Alphas = new();

        internal static void NoteAlphas(Texture2D texture, int[] alphas)
        {
            Alphas.Remove(texture);
            Alphas.Add(texture, alphas);
        }

        /// <summary>Lane B459: the alpha histogram of <paramref name="texture"/>, or null when it is not known.</summary>
        internal static int[]? AlphasOf(Texture2D? texture)
        {
            if (texture == null) return null;
            if (Alphas.TryGetValue(texture, out var known)) return known;
            if (!texture.isReadable) return null;
            var counts = new int[256];
            foreach (var p in texture.GetPixels32()) counts[p.a]++;
            Alphas.Add(texture, counts);
            return counts;
        }

        /// <summary>Lane B459: the alpha histogram (256 counts) of an RGBA32 buffer.</summary>
        internal static int[] AlphasOf(byte[] rgba)
        {
            var counts = new int[256];
            for (int i = 3; i < rgba.Length; i += 4) counts[rgba[i]]++;
            return counts;
        }

        /// <summary>
        /// Lane B438: turns a material's two-pass card core on or off: the opaque core pass, its depth-normals prepass
        /// pass and the core cut together, so no caller can leave one without the other.
        /// </summary>
        internal static void SetCardCore(Material m, bool on)
        {
            m.SetShaderPassEnabled(CardCorePassName, on);
            m.SetShaderPassEnabled(CardCoreDepthNormalsPassName, on);
            if (m.HasProperty(CardCoreCutId)) m.SetFloat(CardCoreCutId, on ? CardCoreCut : CardCoreDisabled);
        }

        internal static bool TryGetCardCorePass(Material? m, out int pass)
        {
            pass = -1;
            if (m == null || !m.GetShaderPassEnabled(CardCorePassName)) return false;
            if (m.HasProperty(CardCoreCutId) && m.GetFloat(CardCoreCutId) >= 1.5f) return false;
            pass = m.FindPass(CardCorePassName);
            return pass >= 0;
        }

        /// <summary>
        /// Lane B225: the render queue of a character's card number <paramref name="rank"/> (in model order) of
        /// <paramref name="count"/>: one queue each, the first card at the top, all under the game's blended band (3100,
        /// where the other blended scene parts start). Unity sorts blended draws by queue first and by distance only at
        /// equal queues, so cards of one model keep their order however the camera turns (hair over hair never swaps), and
        /// a model's cards still draw before the map's blended parts, as the model's opaque parts do.
        /// </summary>
        internal static int CardQueue(int rank, int count) =>
            CardQueueTop - Math.Clamp(count, 1, CardSlots) + 1 + Math.Clamp(rank, 0, Math.Clamp(count, 1, CardSlots) - 1);
        private const int CardQueueTop = 3099;

        /// <summary>
        /// Lane B110: a map mesh segment whose D3D11 shader reads <c>COLOR0</c> into <c>alpha</c> under
        /// <c>alpha_to_coverage</c> (<c>Opaque</c> pass, unblended, untextured) while the mesh has no vertex colour
        /// stream. D3D11 defaults an unbound <c>COLOR0</c> to (0,0,0,0) so hardware alpha-to-coverage discards every
        /// sample (0 pixels drawn); Unity instead defaults missing <c>COLOR</c> to (1,1,1,1), turning stray Maya
        /// primitives (klyt03's <c>pConeShape1</c>, mcyt00/sins06/slik02's <c>pCircle1Shape</c>, and shadow-only
        /// floor blockers in guad07/klyt05/klyt11) into solid white geometry.
        /// </summary>
        internal static bool IsUncoloredAlphaToCoverage(bool hasVertexColor, MaterialExtras x)
        {
            if (hasVertexColor || x.Switches.Contains("TEXTURE_ENABLED") || !x.Colors.ContainsKey("COLOR0"))
                return false;
            if (x.Passes == null) return false;
            for (int i = 0; i < x.Passes.Length; i++)
            {
                var p = x.Passes[i];
                if (p.Name == "Opaque" && p.AlphaToCoverage == true && p.Blend == null)
                    return true;
            }
            return false;
        }
        /// <summary>Lane grass-cull: draws with the one shader that reads <c>_CameraOpaqueTexture</c> (the game's water; its
        /// refraction, and the Remastered water's clarity and screen reflections).</summary>
        internal static bool ReadsColourCopy(Material m) => m.shader.name == "FFXU/Classic/Water";
        internal static bool IsWater(MaterialExtras x) => Contains(x, "water") || Contains(x, "wave");
        private static bool Contains(MaterialExtras m, string text) => m.Effect?.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0;
        private static float Value(MaterialExtras m, string name, float fallback = 0) =>
            m.Parameters.TryGetValue(name, out var a) && a.Length > 0 ? a[0] : fallback;
        private static Vector4 Vector(float[] x) => new(x[0], x[1], x[2], x.Length > 3 ? x[3] : 1);
        private static int UV(MaterialExtras m, string name, int fallback = 0) =>
            m.Texcoords.TryGetValue(name, out var k) ? Mathf.Clamp(k, 0, 1) : fallback;
        private static Vector4 Scroll(MaterialExtras x, string name) => new(Value(x, name + "_X"), Value(x, name + "_Y"), 0, 0);
        private static void Keyword(Material m, string k, bool on) { if (on) m.EnableKeyword(k); }
        private static void ApplyState(Material m, State s)
        {
            m.SetFloat("_Cull", (int)s.Cull); m.SetFloat("_ZTest", (int)s.Test); m.SetFloat("_ZWrite", s.Write ? 1 : 0);
            m.SetFloat("_SrcBlend", (int)s.Src); m.SetFloat("_DstBlend", (int)s.Dst); m.SetFloat("_BlendOp", (int)s.Op);
        }
        /// <summary>
        /// Applies the game's runtime render-order class (<c>MorphManager_registerClusterMorphs</c> adds 100,000,000
        /// to every map instance with <c>m_DObjKind == 1</c>, such as Zanarkand's sky domes, so they sort first).
        /// </summary>
        internal static long EffectiveRenderOrder(long renderOrder, long dobjKind) =>
            dobjKind == 1 && renderOrder < 100_000_000L ? renderOrder + 100_000_000L : renderOrder;

        /// <summary>
        /// Maps FFX's <c>m_render_order</c> (including the 100,000,000 <c>m_DObjKind == 1</c> class) to Unity's
        /// render queue: <c>ro / 1e8 == 1</c> first (2600..3099), others second (3100..3599), ordered by
        /// <c>ro % 1000</c> ascending then <c>(ro % 100000) / 1000</c> ascending (<c>PCheckVisibleBoundsJob_compareEntries</c>).
        /// </summary>
        /// <summary>Lane B298: the queue of an opaque part in the far class (<c>m_DObjKind == 1</c>), drawn before the
        /// room's other opaque parts (2000), as the game sorts it.</summary>
        internal const int FarOpaqueQueue = 1990;

        internal static int RenderQueue(long order, bool layer, bool post, bool blend)
        {
            if (layer) return 2510;
            if (post) return order >= 100_000_000L && order / 100_000_000L == 1 ? 3790 : 3800;
            // lane B298 (azit04): the game draws the far class first among the opaque parts as well. An opaque far
            // shell shared queue 2000 with the room, where Unity's own sort decided: azit04's 160-unit shell drew after
            // three wall pieces that do not write depth (opaque, ZWrite off) and covered them in navy fog.
            if (!blend) return order >= 100_000_000L && order / 100_000_000L == 1 ? FarOpaqueQueue : 2000;
            long positive = order < 0 ? 0 : order;
            int bucket = positive / 100_000_000L == 1 ? 2600 : 3100;
            int low = (int)(positive % 1000);
            int thousands = (int)((positive % 100_000) / 1000);
            int offset = low < 50
                ? low * 8 + Math.Min(7, thousands)
                : 400 + Math.Min(99, low - 50);
            return bucket + offset;
        }

        /// <summary>
        /// Lane B100: whether a map/character material enables <c>FFX_ALPHA_TEST</c>. Characters always cut at
        /// <c>_AlphaThreshold</c> (including <see cref="HiddenParts"/>). Map materials cut whenever their chosen pass's
        /// pixel program reads <c>AlphaThreshold</c> and the material sets a positive threshold — including
        /// <c>TransparentNoMSAA</c> passes that blend AND write depth (the game's own pixel bytecode discards
        /// <c>tex.a &lt; AlphaThreshold</c> so transparent pixels on wood splinters, distant picture cards, thatch,
        /// banners, and foliage cards never write depth and punch holes through water or objects behind them).
        /// </summary>
        internal static bool UsesAlphaTest(MaterialExtras x, PassStates? pass, bool character)
        {
            if (character) return true;
            if (pass == null) return x.AlphaMode == "MASK";
            if (pass.PsReads?.Contains("AlphaThreshold") != true) return false;
            return Value(x, "AlphaThreshold") > 0f;
        }

        /// <summary>
        /// <paramref name="cardRank"/> (<paramref name="cardCount"/>): a character material's rank among its model's
        /// cards in model order, for <see cref="CardQueue"/> (lane B225; none when negative or the count is 0).
        /// </summary>
        public static Material Apply(MaterialExtras x, Texture2D? texture, long order, bool actor, bool layers,
            int cardRank = -1, int cardCount = 0)
        {
            bool water = IsWater(x);
            bool layer = layers || Contains(x, "prerendered");
            bool character = Contains(x, "chrlit") || actor && string.IsNullOrEmpty(x.Effect);
            string family = layer ? "Layer" : character ? "Character" : water ? "Water" : "Map";
            var shader = Resources.Load<Shader>("Classic" + family);
            if (shader == null) throw new InvalidOperationException("Missing classic shader: " + family);
            var m = new Material(shader) { name = x.Effect ?? family };
            var pass = MapPass(x);
            var s = StateOf(x, water && pass == null);
            // lane B225: a character card (a material the game draws with a soft edge) is blended with its own alpha. A
            // blended pass keeps its state; a coverage pass is unblended, so its blending emulates the coverage.
            // lane B336: ordered character cards split solid core (FFXU_CardCore, opaque, ZWrite On) from soft fringe
            // (UniversalForward, blended, ZWrite Off) so front cards never punch depth holes through back hair or characters.
            bool blended = character && IsCharacterBlended(x), coverage = character && IsCharacterCoverage(x);
            if (blended) s = StateOf(x, false);
            else if (layer || character) s = StateOf(new MaterialExtras(), layer);
            if (coverage) { s.Blend = true; s.Src = BlendMode.SrcAlpha; s.Dst = BlendMode.OneMinusSrcAlpha; }
            // lane B459: a card with no core (or a token one) keeps the game's single blended pass with its depth write
            bool twoPassCard = UsesTwoPassCard(x, character, s, character ? AlphasOf(texture) : null);
            if (twoPassCard) s.Write = false;
            // lane B174: every other character material keeps FFXU's opaque, alpha-cut state but takes the game's own face
            // culling from its mapped pass (the game's DOUBLE_SIDED variant is "cull NONE": the flans' innards, robes, hair).
            if (character && !blended) s.Cull = CharacterCull(x);
            if (layer) s.Cull = CullMode.Off;
            bool refract = water && x.Switches.Contains("REFRACTION_ENABLED");
            if (refract)
            {
                s.Post = true; s.Blend = true; s.Src = BlendMode.One; s.Dst = BlendMode.OneMinusSrcAlpha;
                // Unity's real depth attachment occludes the post-transparent surface behind the cliffs.
                // The reference shader's R24G8 channel read is not the camera depth test here.
            }
            ApplyState(m, s);
            if (character)
            {
                SetCardCore(m, twoPassCard);
            }
            bool ordered = cardRank >= 0 && cardCount > 0 && (blended || coverage) && !IsCharacterGlass(x);
            m.renderQueue = ordered && !s.Post ? CardQueue(cardRank, cardCount) : RenderQueue(order, layer, s.Post, s.Blend);
            if (texture != null) m.SetTexture("_Tex", texture);
            m.SetVector("_MaterialColour", Vector(x.Floats("MaterialColour", One)));
            m.SetVector("_Emissiveness", pass?.PsReads?.Contains("MaterialEmissiveness") == false ? Vector4.zero : Vector(x.Floats("MaterialEmissiveness", Zero)));
            m.SetVector("_VertexColour", Vector(x.Floats("VertexColorOrigin", One)));
            var fog = x.Floats("fgEff", One);
            m.SetFloat("_FogEffect", (fog[0] + fog[1] + fog[2]) / 3);
            m.SetFloat("_AlphaThreshold", character ? CharacterCut(x) : Value(x, "AlphaThreshold"));
            if (layer) m.SetFloat(LayerCutId, Value(x, "AlphaThreshold"));
            m.SetVector("_Scroll", Scroll(x, "ScrollSpeed"));
            m.SetFloat("_UvMorphSet", UV(x, "TEXCOORD5", 1));
            Keyword(m, "FFX_FOG", pass?.PsReads?.Contains("fgEff") != false);
            Keyword(m, "FFX_ALPHA_TEST", UsesAlphaTest(x, pass, character));
            Keyword(m, "FFX_PREMUL", s.Src == BlendMode.One && s.Dst == BlendMode.OneMinusSrcAlpha);
            Keyword(m, "FFX_UV_ANIM", Contains(x, "uvanimation"));
            Keyword(m, "FFX_UV1", UV(x, "TEXCOORD0") == 1);
            Keyword(m, "FFX_UV_MORPH", x.Switches.Contains("UV_MORPH"));
            Keyword(m, "FFX_COLOUR_MORPH", x.Switches.Contains("VERTEX_COLOR_MORPH") && x.Colors.TryGetValue("COLOR1", out int colorSet) && colorSet > 0);
            Keyword(m, "FFX_UV_SCROLL", x.Switches.Contains("UV_SCROLL"));
            Keyword(m, "FFX_TEXTURE", x.Switches.Contains("TEXTURE_ENABLED"));
            Keyword(m, "FFX_REFRACTION", refract);
            // the shader's blended character output (its own alpha; lane B40 named it for the lenses)
            Keyword(m, "FFX_CHAR_GLASS", blended || coverage);
            // lane B324: character texture animation overlay layers (faces, eyes, tears, mouths, glowing parts)
            Keyword(m, "FFX_CHAR_CTA", character && (x.Switches.Contains("CHR_TEXTURE_ANIMATION") || x.Switches.Contains("CHR_TEXTURE_ANIMATION_UV")));
            if (water)
            {
                m.SetVector("_UVSets", new Vector4(UV(x, "TEXCOORD0"), UV(x, "TEXCOORD4"), UV(x, "TEXCOORD6"), UV(x, "TEXCOORD7", 1)));
                m.SetVector("_ScrollTex0", Scroll(x, "ScrollSpeed_tex0")); m.SetVector("_ScrollTex1", Scroll(x, "ScrollSpeed_tex1"));
                m.SetVector("_ScrollN1", Scroll(x, "ScrollSpeed_nml1")); m.SetVector("_ScrollN2", Scroll(x, "ScrollSpeed_nml2"));
                m.SetVector("_SpecularColour", Vector(x.Floats("SpecularColor", new[] { .65f, .65f, .65f })));
                m.SetFloat("_Shininess", Value(x, "SpecularShininess", .59f));
                m.SetFloat("_MultiTexBlend", Value(x, "MultiTexBlendFactor", .128f));
            }
            return m;
        }
        /// <summary>The effect variant switches the 2D layers' look depends on.</summary>
        private static readonly string[] LayerSwitches = { "MASK_DEPTH", "ADDITIVE_BLENDING" };
        private static readonly System.Collections.Generic.Dictionary<string, string[]> KnownSwitches = new();

        /// <summary>
        /// A 2D layer's blend and depth write from its effect variant (gd-ffx's <c>LayerShader</c>):
        /// added (SRC_ALPHA, ONE) with <c>ADDITIVE_BLENDING</c>, else source alpha over the picture;
        /// depth written unless <c>MASK_DEPTH</c>. Main thread (the library answers there).
        /// </summary>
        public static void LayerVariant(Material m, string? effect, FFXU.Interop.FfxGame? game)
        {
            string[]? on = null;
            if (effect != null && effect.IndexOf(".fx#", StringComparison.OrdinalIgnoreCase) >= 0
                && !KnownSwitches.TryGetValue(effect, out on) && game != null)
                KnownSwitches[effect] = on = game.ClassicEffectSwitches(effect, LayerSwitches) ?? Array.Empty<string>();
            LayerVariant(m, on != null && Array.IndexOf(on, "ADDITIVE_BLENDING") >= 0, on != null && Array.IndexOf(on, "MASK_DEPTH") >= 0);
        }

        /// <summary>
        /// The material tag <c>LayerVariant(Material, bool, bool)</c> notes a layer's depth write in ("1" or "0"):
        /// the materials are the import's and outlive the model, so <c>LayerPass(Material, bool, int, bool)</c>
        /// finds it there when the layer's own pass comes back after an overlay's (lane B214).
        /// </summary>
        internal const string LayerDepthWriteTag = "FFXU.LayerDepthWrite";

        /// <summary>
        /// Review (B249): a layer's own <c>AlphaThreshold</c> (<c>_LayerCut</c>, kept from the import; <see cref="Apply"/>
        /// writes it) and the cut the layer pass applies to the texture's alpha (<c>_TexCut</c>: that threshold in the
        /// game's <c>preTransparent</c> pass, 0 in <c>preTransparentATC</c>).
        /// </summary>
        internal static readonly int LayerCutId = Shader.PropertyToID("_LayerCut"), TexCutId = Shader.PropertyToID("_TexCut");

        /// <summary>
        /// <c>LayerVariant(Material, string, FfxGame)</c> with the variant's switches known: added
        /// (<paramref name="additive"/>), depth not written (<paramref name="maskDepth"/>, <c>MASK_DEPTH</c>).
        /// </summary>
        internal static void LayerVariant(Material m, bool additive, bool maskDepth)
        {
            m.SetFloat("_SrcBlend", (int)BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (int)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
            m.SetFloat("_ZWrite", maskDepth ? 0f : 1f);
            m.SetOverrideTag(LayerDepthWriteTag, maskDepth ? "0" : "1");
        }

        /// <summary>
        /// A 2D layer's material for the map's pass (gd-ffx's <c>LayerPass</c>): in
        /// <c>preTransparentATC</c> (<paramref name="atc"/>) the layers that write depth cut at alpha
        /// 0.5; in <c>preTransparent</c> nothing is cut. In UI prerender overlay mode (<paramref name="uiOverlay"/>,
        /// lane B164: <c>PhyreScene_DrawUIPrerenderScene</c>, e.g. swin02/slik00 travel maps), layers draw on top of
        /// the 3D world with <c>preTransparent</c> (no ATC cut, <c>ZTest Always</c>, <c>ZWrite Off</c>, safe NDC z).
        /// The layer's own pass puts the variant's depth write back first (lane B214): an overlay's had turned it off.
        /// </summary>
        public static void LayerPass(Material m, bool atc, int queue) => LayerPass(m, atc, queue, uiOverlay: false);

        /// <summary>Lane B380: LightMode pass name for UI prerender overlay layers drawn after 3D VFX.</summary>
        public const string UiOverlayPassName = "FfxuUiOverlay";

        public static void LayerPass(Material m, bool atc, int queue, bool uiOverlay)
        {
            // review (B249): the game's preTransparent fragment programs (all ten phyreprerenderedshader variants'
            // ForwardRenderFP) discard where the texture's alpha is below the material's own AlphaThreshold, and the pass
            // still blends and writes depth; the ATC programs have no discard. Without the cut a blended map's clear
            // texels wrote depth and hid every faded actor and effect drawn later behind them (ikai01: Jyscal, the
            // Farplane's light).
            m.SetFloat(TexCutId, atc && !uiOverlay ? 0f : m.GetFloat(LayerCutId));
            if (uiOverlay)
            {
                m.SetFloat("_AlphaThreshold", 0f);
                m.SetFloat("_ZTest", (float)CompareFunction.Always);
                m.SetFloat("_ZWrite", 0f);
                m.SetFloat("_LayerOverlay", 1f);
            }
            else
            {
                // a material without a variant's note keeps the depth write it has
                string writes = m.GetTag(LayerDepthWriteTag, false, "");
                if (writes.Length > 0) m.SetFloat("_ZWrite", writes == "0" ? 0f : 1f);
                m.SetFloat("_AlphaThreshold", atc && m.GetFloat("_ZWrite") > .5f ? .5f : 0f);
                m.SetFloat("_ZTest", (float)CompareFunction.LessEqual);
                m.SetFloat("_LayerOverlay", 0f);
            }
            // Lane B380: route UI prerender overlays through ClassicPost.UiOverlayPass (after 3D main/DTT VFX, matching
            // FFX.exe's PhyreScene_DrawUIPrerenderScene in late()) and disable them in UniversalForward/Depth passes.
            m.SetShaderPassEnabled("UniversalForward", !uiOverlay);
            m.SetShaderPassEnabled("DepthOnly", !uiOverlay);
            m.SetShaderPassEnabled("DepthNormals", !uiOverlay);
            m.SetShaderPassEnabled(UiOverlayPassName, uiOverlay);
            m.renderQueue = queue;
        }
        public static float SetTime(Snapshot? previous, Snapshot? current, float alpha)
        {
            if (current?.Look is not { Valid: true } now) return -1;
            float t = now.GlobalTime;
            if (previous?.Look is { Valid: true } was && was.GlobalTime <= t && t - was.GlobalTime < .5f)
                t = Mathf.Lerp(was.GlobalTime, t, alpha);
            Shader.SetGlobalFloat(TimeId, t);
            return t;
        }

        /// <summary>
        /// The globals' defaults (gd-ffx's <c>Register</c>), before the first look: an unset global
        /// reads 0 in Unity, so the colour scale would black out the picture and the far fog
        /// (65536, 65537) would fog everything until the game's look arrives.
        /// </summary>
        private static readonly int ColourScaleId = Shader.PropertyToID("_ffx_colour_scale"),
            FogColourId = Shader.PropertyToID("_ffx_fog_colour"),
            FogId = Shader.PropertyToID("_ffx_fog"),
            AmbientId = Shader.PropertyToID("_ffx_ambient"),
            LightDirsId = Shader.PropertyToID("_ffx_light_dirs"),
            LightColoursId = Shader.PropertyToID("_ffx_light_colours"),
            LayerWindowId = Shader.PropertyToID("_ffx_layer_window"),
            LayerFarId = Shader.PropertyToID("_ffx_layer_far"),
            TimeId = Shader.PropertyToID("_ffx_time"),
            LinearOutId = Shader.PropertyToID("_ffx_linear_out"),
            GlowId = Shader.PropertyToID("_ffx_glow");

        public static void EnsureGlobals()
        {
            if (_globals) return;
            _globals = true;
            Shader.SetGlobalVector(ColourScaleId, Vector4.one);
            Shader.SetGlobalVector(FogColourId, Vector4.zero);
            Shader.SetGlobalVector(FogId, new Vector4(65536, 65537, 1, 0));
            Shader.SetGlobalVector(AmbientId, new Vector4(.42f, .42f, .42f, 0));
            Directions[0] = -Gd.Space.Direction(new Vector3(-.4f, .8f, .45f).normalized);
            Colours[0] = new Vector4(.75f, .75f, .75f, 0);
            Directions[1] = Directions[2] = Colours[1] = Colours[2] = Vector4.zero;
            Shader.SetGlobalVectorArray(LightDirsId, Directions);
            Shader.SetGlobalVectorArray(LightColoursId, Colours);
            Shader.SetGlobalVector(LayerWindowId, new Vector4(1f / 3f - 2f * .035f, 4f / 3f, 0, 0));
            Shader.SetGlobalFloat(LayerFarId, 19000);
            Shader.SetGlobalFloat(TimeId, 0);
            Shader.SetGlobalFloat(LinearOutId, 0);
        }
        private static bool _globals;
        public static void SetLook(Look? look) => SetLook(null, look, 1f, true, out _);

        /// <summary>Whether two valid <see cref="Look"/> snapshots differ in any blended lighting/fog/colour property.</summary>
        public static bool LookDiffers(Look? previous, Look? current)
        {
            if (previous is not { Valid: true } a || current is not { Valid: true } b || ReferenceEquals(a, b))
                return false;
            if ((a.ColourScale - b.ColourScale).sqrMagnitude > 1e-8f
                || (a.FogColour - b.FogColour).sqrMagnitude > 1e-8f
                || (a.Ambient - b.Ambient).sqrMagnitude > 1e-8f
                || (a.CharacterAmbient - b.CharacterAmbient).sqrMagnitude > 1e-8f
                || (a.Background - b.Background).sqrMagnitude > 1e-8f
                || Mathf.Abs(a.FogNear - b.FogNear) > 1e-4f
                || Mathf.Abs(a.FogFar - b.FogFar) > 1e-4f
                || Mathf.Abs(a.FogCurve - b.FogCurve) > 1e-5f
                || Mathf.Abs(a.FogLimit - b.FogLimit) > 1e-5f
                || Mathf.Abs(a.GlowNone - b.GlowNone) > 1e-5f
                || Mathf.Abs(a.GlowFull - b.GlowFull) > 1e-5f
                || Mathf.Abs(a.GlowGain - b.GlowGain) > 1e-5f
                || Mathf.Abs(a.GlowSpread - b.GlowSpread) > 1e-5f
                || a.Lights.Count != b.Lights.Count)
                return true;
            for (int i = 0; i < a.Lights.Count && i < 3; i++)
            {
                var la = a.Lights[i];
                var lb = b.Lights[i];
                if ((la.Direction - lb.Direction).sqrMagnitude > 1e-8f
                    || (la.Colour - lb.Colour).sqrMagnitude > 1e-8f
                    || Mathf.Abs(la.Yaw - lb.Yaw) > 1e-4f
                    || Mathf.Abs(la.Pitch - lb.Pitch) > 1e-4f
                    || Mathf.Abs(la.Level - lb.Level) > 1e-5f)
                    return true;
            }
            return false;
        }

        private static Vector4 LightDir(FFXU.Api.Light x) =>
            -Gd.Space.Direction(Quaternion.AngleAxis(x.Pitch, Vector3.right) * (Quaternion.AngleAxis(x.Yaw, Vector3.up) * x.Direction.normalized));

        /// <summary>
        /// Lane B195 (cutscene-smooth): blends lighting, fog, ambient, glow and clear colour between
        /// <paramref name="previous"/> and <paramref name="current"/> by <paramref name="alpha"/> so cutscene
        /// lighting/fog transitions animate smoothly at display refresh rate.
        /// </summary>
        public static void SetLook(Look? previous, Look? current, float alpha, bool cut, out Vector3 background)
        {
            background = Vector3.zero;
            if (current is not { Valid: true } l) return;
            bool blend = !cut && previous is { Valid: true } p && !ReferenceEquals(p, l) && alpha < 0.999f;
            float t = Mathf.Clamp01(alpha);
            if (!blend)
            {
                Shader.SetGlobalVector(ColourScaleId, l.ColourScale);
                Shader.SetGlobalVector(FogColourId, l.FogColour);
                Shader.SetGlobalVector(FogId, new Vector4(l.FogNear, l.FogFar, l.FogCurve, l.FogLimit));
                Shader.SetGlobalVector(AmbientId, l.Ambient + l.CharacterAmbient);
                for (int i = 0; i < 3; i++)
                {
                    if (i >= l.Lights.Count) { Directions[i] = Colours[i] = Vector4.zero; continue; }
                    var x = l.Lights[i];
                    Directions[i] = LightDir(x);
                    Colours[i] = x.Colour * x.Level;
                }
                Shader.SetGlobalVectorArray(LightDirsId, Directions);
                Shader.SetGlobalVectorArray(LightColoursId, Colours);
                Shader.SetGlobalFloat(LinearOutId, 0);
                Shader.SetGlobalVector(GlowId, new Vector4(l.GlowNone, l.GlowFull, l.GlowGain, l.GlowSpread));
                background = l.Background;
                return;
            }
            var prev = previous!;
            Shader.SetGlobalVector(ColourScaleId, Vector4.LerpUnclamped(prev.ColourScale, l.ColourScale, t));
            Shader.SetGlobalVector(FogColourId, Vector4.LerpUnclamped(prev.FogColour, l.FogColour, t));
            Shader.SetGlobalVector(FogId, new Vector4(
                Mathf.LerpUnclamped(prev.FogNear, l.FogNear, t),
                Mathf.LerpUnclamped(prev.FogFar, l.FogFar, t),
                Mathf.LerpUnclamped(prev.FogCurve, l.FogCurve, t),
                Mathf.LerpUnclamped(prev.FogLimit, l.FogLimit, t)));
            Shader.SetGlobalVector(AmbientId, Vector4.LerpUnclamped(prev.Ambient + prev.CharacterAmbient, l.Ambient + l.CharacterAmbient, t));
            for (int i = 0; i < 3; i++)
            {
                bool hasA = i < prev.Lights.Count;
                bool hasB = i < l.Lights.Count;
                if (hasA && hasB)
                {
                    Vector3 da = LightDir(prev.Lights[i]);
                    Vector3 db = LightDir(l.Lights[i]);
                    Vector3 dm = Vector3.LerpUnclamped(da, db, t);
                    Directions[i] = dm.sqrMagnitude > 1e-8f ? dm.normalized : db;
                    Colours[i] = Vector4.LerpUnclamped(prev.Lights[i].Colour * prev.Lights[i].Level, l.Lights[i].Colour * l.Lights[i].Level, t);
                }
                else if (hasB)
                {
                    Directions[i] = LightDir(l.Lights[i]);
                    Colours[i] = l.Lights[i].Colour * (l.Lights[i].Level * t);
                }
                else if (hasA)
                {
                    Directions[i] = LightDir(prev.Lights[i]);
                    Colours[i] = prev.Lights[i].Colour * (prev.Lights[i].Level * (1f - t));
                }
                else
                {
                    Directions[i] = Colours[i] = Vector4.zero;
                }
            }
            Shader.SetGlobalVectorArray(LightDirsId, Directions);
            Shader.SetGlobalVectorArray(LightColoursId, Colours);
            Shader.SetGlobalFloat(LinearOutId, 0);
            Shader.SetGlobalVector(GlowId, new Vector4(
                Mathf.LerpUnclamped(prev.GlowNone, l.GlowNone, t),
                Mathf.LerpUnclamped(prev.GlowFull, l.GlowFull, t),
                Mathf.LerpUnclamped(prev.GlowGain, l.GlowGain, t),
                Mathf.LerpUnclamped(prev.GlowSpread, l.GlowSpread, t)));
            background = Vector3.LerpUnclamped(prev.Background, l.Background, t);
        }
    }
}
