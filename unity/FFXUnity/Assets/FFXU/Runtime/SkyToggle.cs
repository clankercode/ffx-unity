#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B88 (<c>sky-toggle</c>): a developer view that stops drawing the room's sky, so water and falls in front of
    /// it can be seen (F12's panel, or <c>--no-sky</c> for pictures). Off by default and not saved, as the FPS HUD and
    /// the frame times. While it is on, the sky's renderers are kept from drawing (<see cref="Renderer.forceRenderingOff"/>,
    /// so nothing else's <c>enabled</c> is touched) and the camera clears to <see cref="Clear"/> instead of the look's
    /// background colour. It applies live: <see cref="StateView3D"/> re-applies it when it changes or a room is shown.
    /// <para>
    /// What counts as sky comes from the map's own marks, not room names (see <see cref="IsSky"/>): the game's far
    /// background class (<c>m_DObjKind == 1</c>, which also holds far water planes and Zanarkand's distant city, so only
    /// its large, tall, non-water meshes), and the UV-scrolled cloud domes some rooms draw outside that class (Besaid's
    /// falls, <c>bsil05</c>). 2D painted rooms (<see cref="MapLayers"/>) have no separate sky and are left as they are.
    /// </para>
    /// </summary>
    internal static class SkyToggle
    {
        /// <summary>The flat clear colour while the sky is hidden: a neutral dark grey (sRGB 64/255), dark enough for
        /// pale water and spray to read against it, and not black, so black outlines and shadows stay visible.</summary>
        internal static readonly Color Clear = new Color32(64, 64, 64, 255);

        private static bool _hidden = ParseFlag(Environment.GetCommandLineArgs());

        /// <summary>The sky is hidden (the F12 toggle; starts as <c>--no-sky</c> says).</summary>
        internal static bool Hidden
        {
            get => _hidden;
            set { if (_hidden == value) return; _hidden = value; Version++; }
        }

        /// <summary>Grows with every change of <see cref="Hidden"/>, so the world view re-applies it once.</summary>
        internal static int Version { get; private set; }

        /// <summary><c>--no-sky</c> among <paramref name="args"/> (exactly; <c>--no-sky=...</c> is not the flag).</summary>
        internal static bool ParseFlag(string[] args) => Array.IndexOf(args, "--no-sky") >= 0;

        /// <summary>
        /// The camera's clear colour: <see cref="Clear"/> while the sky is hidden, else the look's background. Both go in
        /// as the look's does (<c>.gamma</c>): Unity turns the camera colour to linear, and the Classic target stores
        /// the game's gamma values, so <see cref="Clear"/> shows as written (64/255, not 13/255).
        /// </summary>
        internal static Color Background(Color look) => _hidden ? Clear.gamma : look;

        /// <summary>
        /// Whether one map mesh is sky. <paramref name="bounds"/> is the mesh's own (the map's space, about the room's
        /// origin) and <paramref name="roomWidth"/> the room's widest horizontal span (twice the farthest x or z of any
        /// mesh). Never water (the falls and the sea are kept), and never flat (a ground or sea plane, height under 5%
        /// of the width). Then either the game's far background class (<c>m_DObjKind == 1</c>) at 30% of the room or
        /// wider (smaller kind-1 pieces are distant scenery, such as Zanarkand's city), or a UV-scrolled mesh centred
        /// on the room's origin that spans at least 75% of it (a cloud dome the game doesn't mark).
        /// </summary>
        internal static bool IsSky(bool farBackground, bool uvScrolled, bool water, Bounds bounds, float roomWidth)
        {
            if (water || roomWidth <= 0) return false;
            var size = bounds.size;
            float width = Mathf.Max(size.x, size.z);
            if (!(width > 0) || size.y < .05f * width) return false;
            if (farBackground) return width >= .3f * roomWidth;
            if (!uvScrolled || width < .75f * roomWidth) return false;
            var c = bounds.center;
            return Mathf.Abs(c.x) <= .1f * width && Mathf.Abs(c.z) <= .1f * width;
        }

        /// <summary>The room's widest horizontal span: twice the farthest x or z any of <paramref name="parts"/> reach.</summary>
        internal static float RoomWidth(IReadOnlyList<ClassicLibrary.Part> parts)
        {
            float far = 0;
            foreach (var p in parts)
            {
                if (p.Mesh == null) continue;
                var b = p.Mesh.bounds;
                far = Mathf.Max(far, Mathf.Max(Mathf.Max(Mathf.Abs(b.min.x), Mathf.Abs(b.max.x)),
                    Mathf.Max(Mathf.Abs(b.min.z), Mathf.Abs(b.max.z))));
            }
            return 2 * far;
        }

        /// <summary>Adds the sky renderers among a shown map's <paramref name="parts"/> to <paramref name="into"/>.</summary>
        internal static void FindSky(IReadOnlyList<ClassicLibrary.Part> parts, List<Renderer> into)
        {
            float room = RoomWidth(parts);
            foreach (var p in parts)
            {
                if (p.Renderer == null || p.Mesh == null) continue;
                bool water = false, uv = false;
                // a map material is named after its game effect (ClassicMaterials.Apply), as IsWater reads it
                foreach (var m in p.Renderer.sharedMaterials)
                {
                    if (m == null) continue;
                    string n = m.name;
                    if (n.IndexOf("water", StringComparison.OrdinalIgnoreCase) >= 0
                        || n.IndexOf("wave", StringComparison.OrdinalIgnoreCase) >= 0) water = true;
                    if (n.IndexOf("UVAnimation", StringComparison.OrdinalIgnoreCase) >= 0) uv = true;
                }
                if (IsSky(p.Meta.DobjKind == 1, uv, water, p.Mesh.bounds, room)) into.Add(p.Renderer);
            }
        }

        /// <summary>Keeps <paramref name="sky"/> from drawing while <see cref="Hidden"/>, and lets it draw again otherwise.</summary>
        internal static void Apply(List<Renderer> sky)
        {
            foreach (var r in sky) if (r != null) r.forceRenderingOff = _hidden;
        }
    }
}
