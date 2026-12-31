// FFXU (lane B602, mp-world-marks): the labels Lua mods stand in the 3D field (ffxu.world.label, mod API 62): what a mod
// holds, and the rules for when and where one is drawn. The drawing is ModWorldLabelsView.cs.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime.RoomMap;
using FFXU.Runtime.UI;
using UnityEngine;

namespace FFXU.Modding
{
    /// <summary>One label a mod stands in the field: a short text, an icon or both, over a point of one room.</summary>
    public sealed class ModWorldLabel
    {
        public string ModId = "";
        /// <summary>The room it stands in (<c>ffxu.state.map</c>); in any other it is held and not drawn.</summary>
        public int Room;
        /// <summary>The point it stands over as the mod gave it: the game's field space (y down).</summary>
        public Vector3 Field;
        /// <summary>The same point in Unity space.</summary>
        public Vector3 World;
        /// <summary>Its text ("" for none), already cut.</summary>
        public string Text = "";
        /// <summary>Its icon (<see cref="MapMarkers.TryModIcon"/>'s look); <see cref="MarkerKind.None"/> for none.</summary>
        public MarkerKind Icon;
        public uint Rgb = ModWorldLabelRules.DefaultRgb;
        /// <summary>Its size against the usual one (0.5..2).</summary>
        public float Size = 1;
        /// <summary>Taken away: a handle the mod still has does nothing more.</summary>
        public bool Removed;
        /// <summary>Goes up when its text, icon or colour changes (the view restyles it then, not each frame).</summary>
        public int Look;
    }

    /// <summary>Every mod's world labels, owned by <see cref="ModHost"/>. A mod reaches only its own.</summary>
    public sealed class ModWorldLabelRegistry
    {
        /// <summary>At most this many labels a mod, over every room.</summary>
        public const int MaxPerMod = 32;

        private readonly List<ModWorldLabel> _labels = new List<ModWorldLabel>();

        public IReadOnlyList<ModWorldLabel> Labels => _labels;
        /// <summary>Goes up when a label is added or taken away.</summary>
        public int Version { get; private set; }

        public int CountForMod(string modId)
        {
            int n = 0;
            for (int i = 0; i < _labels.Count; i++) if (string.Equals(_labels[i].ModId, modId, StringComparison.Ordinal)) n++;
            return n;
        }

        public void Add(ModWorldLabel label) { _labels.Add(label); Version++; }

        /// <summary>False when it was taken away already.</summary>
        public bool Remove(ModWorldLabel label)
        {
            if (label.Removed) return false;
            label.Removed = true;
            _labels.Remove(label);
            Version++;
            return true;
        }

        /// <summary>Takes every label of mod <paramref name="modId"/>; returns how many there were.</summary>
        public int ClearMod(string modId)
        {
            int n = 0;
            for (int i = _labels.Count - 1; i >= 0; i--)
            {
                if (!string.Equals(_labels[i].ModId, modId, StringComparison.Ordinal)) continue;
                _labels[i].Removed = true;
                _labels.RemoveAt(i);
                n++;
            }
            if (n > 0) Version++;
            return n;
        }
    }

    /// <summary>What the game shows now, as far as it decides whether the field's labels are drawn.</summary>
    public struct ModWorldLabelScene
    {
        /// <summary>A battle, or its results.</summary>
        public bool Battle;
        /// <summary>A menu, the room map, a movie, a save screen, name entry: something that covers the field.</summary>
        public bool Covered;
        /// <summary>The room is being changed or loaded.</summary>
        public bool Loading;
        /// <summary>The player walks: no cutscene, no talk.</summary>
        public bool Control;
    }

    /// <summary>When and where a world label is drawn. Pure; allocates nothing.</summary>
    public static class ModWorldLabelRules
    {
        public const uint DefaultRgb = 0xF1F6F7;
        /// <summary>Full size up to this far from the camera (field units: a person is about 18 tall), then smaller with the distance.</summary>
        public const float FullSizeDepth = 160;
        /// <summary>Never smaller than this: a name must stay readable.</summary>
        public const float SmallestScale = .6f;
        /// <summary>How far over its point a label's lower edge is, in panel units at full size.</summary>
        public const float Lift = 6;
        /// <summary>Free panel units between two labels that stand over one another.</summary>
        public const float StackGap = 2;
        /// <summary>How much further from the HUD a hidden label must be to come back than a shown one to stay.</summary>
        public const float HudHysteresis = 4;
        /// <summary>A cutscene fades the labels out, and control given back fades them in, over this many seconds.</summary>
        public const float FadeSeconds = .2f;

        /// <summary>
        /// Whether the room is being changed. The 3D view keeps the room left on the screen, with its camera, until the next
        /// one can be shown; by then the game may be in the next room with control given back and no load flag set, so the
        /// level drawn (<paramref name="drawn"/>, null without a 3D view) must be the game's too.
        /// <paramref name="room"/>: the room the mods' state holds.
        /// </summary>
        public static bool IsLoading(World w, bool screen, int room, string? drawn) =>
            ModScene.IsLoading(w, screen) || w.Map != room || drawn != null && drawn != w.Level;

        /// <summary>
        /// The labels' alpha on the next frame. A battle, a covering screen and a room change take them at once; a cutscene or
        /// a talk fades them, so an update or two without control (a script that blinks it) does not blink every name.
        /// </summary>
        public static float NextAlpha(float alpha, in ModWorldLabelScene scene, float seconds)
        {
            if (scene.Battle || scene.Covered || scene.Loading) return 0;
            float step = seconds > 0 ? seconds / FadeSeconds : 0;
            return scene.Control ? Math.Min(1, alpha + step) : Math.Max(0, alpha - step);
        }

        /// <summary>The alpha the labels are drawn with: <paramref name="alpha"/> (<see cref="NextAlpha"/>) as far as the picture
        /// under them is seen. <paramref name="cover"/>: how much of it a fade or a black covers, 0 to 1.</summary>
        public static float DrawnAlpha(float alpha, float cover) => alpha * (1 - Mathf.Clamp01(cover));

        /// <summary>A label's scale <paramref name="depth"/> units before the camera.</summary>
        public static float ScaleAt(float depth) =>
            depth <= FullSizeDepth ? 1 : Math.Max(SmallestScale, FullSizeDepth / depth);

        /// <summary>
        /// Where a label of <paramref name="size"/> goes over the point <paramref name="viewport"/> (0..1 from the bottom left, z the
        /// depth, as the camera gives it), on a layer of <paramref name="layer"/>. False when it is not drawn: the point is
        /// behind the camera or off the picture, or the label would lie on a part of the HUD. It is never moved aside: a
        /// label beside its point would name something else. <paramref name="clear"/>: how far from the HUD it must be.
        /// </summary>
        public static bool TryPlace(Vector3 viewport, Vector2 size, float scale, Vector2 layer, HudKeepOut[] keepOuts, int count, out Rect at, float clear = 0)
        {
            at = default;
            if (!(viewport.z > 0) || !(viewport.x >= 0 && viewport.x <= 1 && viewport.y >= 0 && viewport.y <= 1)) return false;
            float w = size.x * scale, h = size.y * scale;
            at = new Rect(viewport.x * layer.x - w * .5f, (1 - viewport.y) * layer.y - Lift * scale - h, w, h);
            return ClearOfHud(at, keepOuts, count, clear);
        }

        /// <summary>Whether a label at <paramref name="at"/> is at least <paramref name="clear"/> from every part of the HUD.</summary>
        internal static bool ClearOfHud(Rect at, HudKeepOut[] keepOuts, int count, float clear)
        {
            var kept = new Rect(at.x - clear, at.y - clear, at.width + clear * 2, at.height + clear * 2);
            for (int i = 0; i < count; i++)
                if (keepOuts[i].IsValid && keepOuts[i].Bounds.Overlaps(kept)) return false;
            return true;
        }

        /// <summary>
        /// Lane B617: <paramref name="at"/>, raised over the labels drawn before it that it would lie on (a ping on a waypoint is on the
        /// same spot). Only ever straight up, so it stays over its own point and passes each of them once.
        /// </summary>
        internal static Rect Stacked(Rect at, List<Rect> drawn)
        {
            for (int i = 0; i < drawn.Count; i++)
            {
                if (!at.Overlaps(drawn[i])) continue;
                at.y = drawn[i].yMin - StackGap - at.height;
                i = -1; // higher up it may lie on one it was clear of
            }
            return at;
        }
    }
}
