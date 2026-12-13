// FFXU (lane B161, fire-fixes; lane B178, battle-fire): Remastered battle weapon/gear fire tracker.
// Detects active Firestrike (part 0x3c, KIND_WEAPON_FIRE) classic draws per battle character, binds each fire
// into the wielding weapon's local Transform space via StateView3D, and places Remastered flames every rendered
// frame (60/90/144 fps) so flames follow the weapon without 30 Hz stepping or allocation.
//
// Lane B178 (owner reports 2026-12-09, Mi'ihen): flames landed on Tidus's head, in the grass, beside Lulu's moogle,
// off Auron's sword and in front of a Dual Horn's face. Two causes, both fixed here for every weapon:
//  1. The capture's unset placeholder vertices (colour out of range, or a point the decode moved to the origin)
//     were measured as fire. The fire's bounds then stretched from the weapon to the battle's origin, and the blade
//     rule spread 2-3 plumes along that false axis. Only drawn vertices (EffectDrawView.Blendable) near the weapon's
//     own shown mesh count now.
//  2. A weapon the game's camera culls stays posed on StateView3D.HiddenLayer for its CTB portrait; its fire was
//     still placed in the world (Auron behind the camera: the plume stood in the Dual Horn's face). A weapon that
//     is not shown places no flame, and its classic sprites stay the game's own.
// Kinds: a long weapon (sword, staff, spear: its mesh at least BladeElongation times longer than wide) burns along
// its measured line, several plumes from grip to tip; compact gear (Lulu's dolls, Wakka's ball, Rikku's claws) gets
// one plume on the fire's centre. A character whose fire is not placed keeps the classic sprites (TakenMask).
// Review fixes (all weapons): armour pieces (w066..w098) never hold the fire, and of a character's weapons the one
// whose shown box holds the most drawn fire points wins; a blade stays a blade (its kind comes from its mesh only), a
// run that misses the blade keeps the settled flame instead of a large plume off it; a character whose fire is drawn
// but not placed this capture (too few points, hidden, no weapon) is dropped at once, so its classic sprites return.
//
// Lane B253 (owner report 2026-12-13 kami00_a, "the flames on Auron's sword kinda look garbage"): the blade's up to 4
// plumes read as separate upright cones along the blade and at the hilt. A blade now burns as one continuous sheet
// (FireSource.BladeSheet): one source spanning grip to tip, drawn by FireReplacement as a single ribbon whose tongues
// rise from the whole edge along world up and lean back against the blade's measured motion (the swing trails fire).
// The B178 plumes stay as BladeFireStyle.Plumes (--blade-fire-style=plumes, ffxu.fire.tune{blade_style="plumes"}).
//
// Lane B276 (owner report 2026-12-13 kami00_a, x1.5: Auron's fire "doesn't stick to the sword, and sometimes it seems
// to overreact to small movements"). Two causes, fixed for every weapon flame (blades and gear, party and enemy):
//  1. The anchor came from the game's sprites, re-measured every capture: the sprites are posed at the capture's
//     update, the weapon is drawn between the last two updates, so each capture put the flame where the sprites led
//     (or trailed) the drawn weapon, and the anchor settled after it. Now a flame is placed on the weapon's own mesh as
//     drawn (StateView3D.WeaponLine): a blade's sheet runs along the mesh's long axis from grip to tip, the sprites
//     telling only how far along it the fire reaches (a distance along a blade turning about the hand barely changes
//     with the lag); gear burns from its mesh's centre.
//  2. The trail was the frame-to-frame change of that re-measured anchor over the effects' update clock (updates, not
//     game time): every re-measure was a jolt, and above x1 a faster swing trailed further. The trail now follows the
//     blade's own middle on blended game time (GameMoment), so it is the same at x1, x1.5, x2 and x4 and at any frame
//     rate, and a cut or a game-time jump starts it over. --weapon-flame-legacy keeps B253's way (the before clip).
//
// Lane B300 (owner report 2026-12-13_2358 mtgz01_a, "Rikku's flame weapon in Remastered: the fire is too big, swallows
// her and misses the hand"). Compact gear (claws, dolls, balls, an enemy's burning club) was sized from the classic
// sprites' spread with large floors (radius >= 0.9, height >= 2.2, up to 2.2/5.2) and its plume stood on the mesh's
// centre, rising from there: Rikku's claw hangs below her hand, so a 5.2-tall plume from its centre covered her hip and
// chest while the claw itself showed under it. Now every compact flame takes its size from the gear's own shown mesh
// (GearFlameSize: a share of its middle extent, small floors) and its middle sits where the game's own fire burns on the
// gear (the captured sprites' centre in the gear's part space, kept only when inside the gear's shown box, else the
// mesh centre), placed on the gear as drawn this frame with the base GearMiddle of the height below it, so the gear
// burns, not the body above it (and a ball burns on its surface, not hidden inside it). Blades are unchanged.
#nullable enable
using System;
using System.Collections.Generic;
using System.Text;
using FFXU.Api;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Effects.Remaster;
using UnityEngine;

namespace FFXU.Runtime.Looks.Fire
{
    /// <summary>
    /// Lane B178: whether weapon actor <paramref name="slot"/> is drawn in the world (not hidden, not only posed for a
    /// CTB portrait), with its shown renderers' world bounds and how elongated its largest mesh is (longest local
    /// extent over the middle one; 1 for a cube).
    /// </summary>
    internal delegate bool WeaponShownFn(ushort slot, out Bounds worldBounds, out float elongation);

    /// <summary>
    /// Lane B276: weapon actor <paramref name="slot"/>'s own line as drawn: the transform of its largest shown mesh and,
    /// in that transform's space, the mesh's long axis from grip (the end by the hand) to tip, and its centre.
    /// </summary>
    internal delegate bool WeaponLineFn(ushort slot, out Transform? part, out Vector3 localGrip, out Vector3 localTip, out Vector3 localCentre);

    /// <summary>
    /// Lane B276: where the drawn frame is in game time: the last two snapshots' game clocks and the blend between them,
    /// whether the game is paused (no time passes) and whether the view cut this update (a trail starts over).
    /// </summary>
    internal readonly struct GameMoment
    {
        public readonly double Previous, Current;
        public readonly float Alpha;
        public readonly bool Paused, Cut, Valid;
        public GameMoment(double previous, double current, float alpha, bool paused, bool cut)
        { Previous = previous; Current = current; Alpha = alpha; Paused = paused; Cut = cut; Valid = true; }
    }

    internal sealed class WeaponFireTracker
    {
        internal const int MaxTrackedWeapons = 8;
        internal const int MaxWeaponSources = 12;
        internal const int MissCapturesToDrop = 4;
        private const int SettleCap = 8;
        private const ushort UnknownSlot = 0xFFFF;
        /// <summary>A weapon whose largest mesh is this many times longer than wide burns along its line.</summary>
        internal const float BladeElongation = 2.5f;
        /// <summary>Lane B300: a compact flame's height and radius as shares of its gear's middle shown extent.</summary>
        internal const float GearHeightShare = 0.55f, GearRadiusShare = 0.15f;
        /// <summary>Lane B300: a compact flame's bounds (world units): never a bonfire, never a speck.</summary>
        internal const float GearMinHeight = 0.6f, GearMaxHeight = 3.6f, GearMinRadius = 0.25f, GearMaxRadius = 1.0f;
        /// <summary>Lane B300: where a compact flame's middle is, as a share of its height above its base (the plume's
        /// bright body spans about 0..0.9 of it); that middle sits where the game's fire burns on the gear.</summary>
        internal const float GearMiddle = 0.45f;
        /// <summary>Plumes along a blade: at most this many, about one per <see cref="BladePlumeSpacing"/> units.</summary>
        internal const int MaxBladePlumes = 4;
        internal const float BladePlumeSpacing = 1.6f;
        /// <summary>Without renderer bounds (tests), fire points farther than this from the weapon's root are not its own.</summary>
        internal const float FallbackReach = 10f;
        /// <summary>How far past the weapon's shown box a blade's fire run may reach (each side).</summary>
        internal const float BladeRunSlack = 0.25f;
        /// <summary>A blade's fire run shorter than this (world units, end to end) burns as one small plume.</summary>
        internal const float ShortBladeRun = 1.5f;
        /// <summary>Lane B253: how far a blade sheet takes on the classic sprites' hue (0: the flame ramp's orange).</summary>
        internal const float SheetTint = 0.3f;
        /// <summary>Lane B253: a blade sheet is never shorter than this each side of its middle (world units).</summary>
        internal const float MinSheetHalf = 0.45f;
        /// <summary>Lane B253: how far (world units) the sheet's tops trail per unit/s of the blade's motion.</summary>
        internal const float LeanPerSpeed = 0.045f;
        /// <summary>Lane B253: the trail never reaches past this share of the flames' height.</summary>
        internal const float MaxLeanShare = 0.85f;
        /// <summary>Lane B253: a blade that moves farther than this in one frame was cut to, not swung (no trail).</summary>
        internal const float LeanJump = 6f;
        /// <summary>Lane B276: a blade's middle moving faster than this (world units per game second) jumped, not swung.</summary>
        internal const float LeanJumpSpeed = 600f;
        /// <summary>Lane B276: how fast the trail follows the swing (per game second): about a twelfth of a second.</summary>
        internal const float LeanRate = 12f;
        /// <summary>Lane B276: <c>--weapon-flame-legacy</c>: B253's sprite-measured anchor and update-clock trail (the before clip).</summary>
        internal static bool Legacy = GameSettings.Flag("weapon-flame-legacy");

        internal enum Kind : byte { None, Compact, Blade }

        /// <summary>Why a character's weapon fire was not placed on the last capture (the census).</summary>
        internal enum Miss : byte { None, UnknownOwner, NoWeapon, WeaponHidden, TooFewPoints, OffWeapon }

        private struct WeaponSlot
        {
            public bool Active;
            public ushort ChrSlot;
            public ushort WeaponSlotId;
            public Transform? WeaponTransform;
            public string? WeaponModel;
            public Kind Kind;
            public Vector3 LocalBase;
            public Vector3 LocalAxis;
            public float LocalHalfLen;
            public float Radius;
            public float Height;
            public float Brightness;
            public int Samples;
            public int MissedCaptures;
            public bool SeenThisCapture;
            // lane B253: the sheet's middle last frame and its trail (world), for the lean against the swing
            public Vector3 PrevMid;
            public bool HasPrevMid;
            public Vector3 Lean;
            // B253 review: the EmitSources call that last drew this sheet; a gap (hidden, Plumes, kind off) restarts
            // the trail, so a stale middle never throws the flames sideways when the sheet comes back
            public int LastSheetEmit;
            // lane B253: the classic sprites' hue (largest channel 1; zero when unmeasured)
            public Vector3 Hue;
            // lane B276: the weapon's own mesh line (part space) and how far along it the fire runs (0 grip, 1 tip)
            public Transform? LinePart;
            public Vector3 LineGrip, LineTip, LineCentre;
            public float RunFrom, RunTo;
            // lane B300: where the game's own fire burns on compact gear, part space, from the mesh centre (Wakka's
            // ball burns on its surface: a plume on the centre was hidden inside it)
            public Vector3 FireOffset;
        }

        private readonly WeaponSlot[] _slots = new WeaponSlot[MaxTrackedWeapons];
        private int _emitCount;
        private readonly FireSource[] _sources = new FireSource[MaxWeaponSources];
        private readonly ushort[] _chrs = new ushort[MaxTrackedWeapons];
        private readonly Miss[] _chrMiss = new Miss[MaxTrackedWeapons];
        private readonly int[] _chrRejected = new int[MaxTrackedWeapons];
        private readonly int[] _chrKept = new int[MaxTrackedWeapons];
        private int _chrCount;
        private int _lastRevision = -1;
        private int _activeCount;
        // lane B276: blended game time for the trail
        private ReserveIdle.Clock _clock;
        // the characters whose weapon fire is drawn Remastered this frame (bit = g_ChrArray slot, 0..255)
        private readonly ulong[] _taken = new ulong[4];

        internal int ActiveWeapons => _activeCount;
        internal int LastEmittedSources { get; private set; }
        /// <summary>Lane B178: vertices of the last capture's weapon-fire draws left out as not drawn or not near the weapon.</summary>
        internal int LastRejectedVertices { get; private set; }
        /// <summary>Lane B178: the characters whose fire <see cref="EmitSources"/> placed this frame (bit per g_ChrArray slot).</summary>
        internal ulong[] TakenMask => _taken;

        internal void Reset()
        {
            for (int i = 0; i < _slots.Length; i++) _slots[i] = default;
            _clock = default;
            Array.Clear(_taken, 0, _taken.Length);
            _lastRevision = -1;
            _activeCount = 0;
            _chrCount = 0;
            LastEmittedSources = 0;
            LastRejectedVertices = 0;
        }

        internal static bool Taken(ulong[] mask, int chrSlot) =>
            chrSlot >= 0 && chrSlot < 256 && (mask[chrSlot >> 6] & (1UL << (chrSlot & 63))) != 0;

        /// <summary>
        /// Inspects one capture for <see cref="EffectReplacements.KindWeaponFire"/> draws and updates per-weapon
        /// local-space anchors and sizes. Zero per-frame allocations.
        /// </summary>
        internal void ObserveCapture(EffectDrawView.Frame frame, int revision, Func<int, uint> fxOwnerOf,
            IReadOnlyList<Actor>? actors, Func<ushort, Transform?> actorRootOf, WeaponShownFn? shown = null,
            WeaponLineFn? line = null)
        {
            if (revision == _lastRevision) return;
            _lastRevision = revision;

            for (int i = 0; i < _slots.Length; i++)
                if (_slots[i].Active) _slots[i].SeenThisCapture = false;

            // 1. the characters with weapon fire in this capture
            _chrCount = 0;
            for (int i = 0; i < frame.Draws.Count; i++)
            {
                uint owner = fxOwnerOf(i);
                if (owner == 0 || (owner >> 24) != EffectReplacements.KindWeaponFire) continue;
                ushort raw = (ushort)(owner & 0xFFu);
                ushort chr = raw == 0xFF ? UnknownSlot : raw;
                int k = 0;
                while (k < _chrCount && _chrs[k] != chr) k++;
                if (k == _chrCount && _chrCount < _chrs.Length)
                {
                    _chrs[_chrCount] = chr;
                    _chrMiss[_chrCount] = Miss.None;
                    _chrRejected[_chrCount] = 0;
                    _chrKept[_chrCount] = 0;
                    _chrCount++;
                }
            }

            int rejectedTotal = 0;
            for (int k = 0; k < _chrCount; k++)
            {
                ushort chr = _chrs[k];
                if (chr == UnknownSlot) { _chrMiss[k] = Miss.UnknownOwner; continue; }

                // 2. a rough centre of the drawn fire, to choose between a character's weapons (Lulu holds two)
                RoughCentre(frame, fxOwnerOf, chr, out Vector3 rough, out bool hasRough);
                ushort wepSlot = FindWeapon(frame, fxOwnerOf, chr, rough, hasRough, actors, actorRootOf, shown,
                    out Transform? wep, out string? wepModel, out Bounds wb, out bool hasBounds, out float elongation, out bool anyWeapon);
                if (wep == null) { _chrMiss[k] = anyWeapon ? Miss.WeaponHidden : Miss.NoWeapon; Drop(chr); continue; }
                // lane B276: the weapon's own line as drawn; the fire is placed on it, the sprites give only its reach
                Transform? linePart = null;
                Vector3 lineGrip = default, lineTip = default, lineCentre = default;
                bool hasLine = !Legacy && line != null && line(wepSlot, out linePart, out lineGrip, out lineTip, out lineCentre)
                    && linePart != null && (lineTip - lineGrip).sqrMagnitude > 1e-6f;
                Matrix4x4 p2l = hasLine ? linePart!.worldToLocalMatrix : Matrix4x4.identity;
                Vector3 lineAxis = lineTip - lineGrip;
                float lineLen2 = hasLine ? lineAxis.sqrMagnitude : 1f;
                float tSum = 0f, tSq = 0f;
                Vector3 pSum = Vector3.zero; // lane B300: the kept points in the part's space

                // 3. the fire's drawn points near the weapon, in the weapon's own space
                float weaponDiag = hasBounds ? wb.size.magnitude : 0f;
                Bounds shownBounds = wb;
                Bounds wb0 = wb; // the weapon's shown box, unexpanded
                if (hasBounds) wb = ReachBox(wb);
                Matrix4x4 w2l = wep.worldToLocalMatrix;
                Vector3 wepPos = wep.position;
                Vector3 lSum = Vector3.zero;
                float xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
                float minWorldY = float.MaxValue, maxWorldY = float.MinValue, sumWorldY = 0f;
                Vector3 wMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                Vector3 wMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                float lumSum = 0f, peakLum = 0f;
                Vector3 colSum = Vector3.zero; // lane B253: the classic sprites' colour, for the sheet's hue
                int kept = 0, rejected = 0;
                int vertLimit = Math.Min(frame.VertexCount, Math.Min(frame.Positions.Length, frame.Colours.Length));
                for (int i = 0; i < frame.Draws.Count; i++)
                {
                    if (!OwnedBy(fxOwnerOf(i), chr)) continue;
                    var d = frame.Draws[i];
                    int visible = d.VisibleVertices;
                    if (d.Pass > EffectDrawView.PassDtt || visible <= 0 || d.First < 0) continue;
                    int end = Math.Min(d.First + visible, vertLimit);
                    for (int v = d.First; v < end; v++)
                    {
                        Vector3 p = frame.Positions[v];
                        Color c = frame.Colours[v];
                        if (!Drawn(p, c)
                            || (hasBounds ? !wb.Contains(p) : (p - wepPos).sqrMagnitude > FallbackReach * FallbackReach))
                        { rejected++; continue; }
                        kept++;
                        if (hasLine)
                        {
                            Vector3 pl = p2l.MultiplyPoint3x4(p);
                            pSum += pl;
                            float t = Vector3.Dot(pl - lineGrip, lineAxis) / lineLen2;
                            tSum += t; tSq += t * t;
                        }
                        Vector3 l = w2l.MultiplyPoint3x4(p);
                        lSum += l;
                        xx += l.x * l.x; xy += l.x * l.y; xz += l.x * l.z;
                        yy += l.y * l.y; yz += l.y * l.z; zz += l.z * l.z;
                        wMin = Vector3.Min(wMin, p);
                        wMax = Vector3.Max(wMax, p);
                        if (p.y < minWorldY) minWorldY = p.y;
                        if (p.y > maxWorldY) maxWorldY = p.y;
                        sumWorldY += p.y;
                        float cr = Mathf.Clamp01(c.r * 2f), cg = Mathf.Clamp01(c.g * 2f), cb = Mathf.Clamp01(c.b * 2f);
                        colSum += new Vector3(cr, cg, cb);
                        float lum = FireDetector.Luminance(cr, cg, cb) * Mathf.Max(Mathf.Clamp01(c.a * 2f), 0.35f);
                        lumSum += lum;
                        if (lum > peakLum) peakLum = lum;
                    }
                }
                rejectedTotal += rejected;
                _chrRejected[k] = rejected;
                _chrKept[k] = kept;
                if (kept < 3) { _chrMiss[k] = Miss.TooFewPoints; Drop(chr); continue; }

                Vector3 lc = lSum / kept;
                // covariance of the local points (about their centre)
                float cxx = xx / kept - lc.x * lc.x, cxy = xy / kept - lc.x * lc.y, cxz = xz / kept - lc.x * lc.z;
                float cyy = yy / kept - lc.y * lc.y, cyz = yz / kept - lc.y * lc.z, czz = zz / kept - lc.z * lc.z;
                Vector3 axis = PrincipalAxis(cxx, cxy, cxz, cyy, cyz, czz, out float along, out float across);

                // the kind comes from the weapon's mesh alone, so it never flips between captures (a flip restarts
                // the slot's smoothing)
                Kind kind = elongation >= BladeElongation ? Kind.Blade : Kind.Compact;
                float meanLum = lumSum / kept;
                Vector3 hue = HueOf(colSum / kept);
                float brightness = Mathf.Clamp01(0.55f * meanLum + 0.45f * peakLum);
                Vector3 localBase;
                float radius, height, halfLen = 0f;
                Vector3 worldAxis = wep.TransformVector(axis); // carries the weapon's scale (local units → world)
                float scale = worldAxis.magnitude > 1e-5f ? worldAxis.magnitude : 1f;
                float runFrom = 0f, runTo = 1f;
                if (hasLine)
                {
                    // lane B276: the fire's reach along the blade (a uniform run's mean ± 1.73 standard deviations is its two
                    // ends), never off the blade; never shorter than a fifth of it
                    float tm = tSum / kept;
                    float ts = Mathf.Sqrt(Mathf.Max(tSq / kept - tm * tm, 0f)) * 1.73f;
                    runFrom = Mathf.Clamp01(tm - ts);
                    runTo = Mathf.Clamp01(tm + ts);
                    if (runTo - runFrom < 0.2f)
                    {
                        float c = Mathf.Clamp(0.5f * (runFrom + runTo), 0.1f, 0.9f);
                        runFrom = c - 0.1f; runTo = c + 0.1f;
                    }
                }
                if (kind == Kind.Blade && hasLine)
                {
                    // lane B276: placed on the mesh line at emit time; the sprites give its thickness and flame height
                    localBase = lc;
                    float thick = Mathf.Sqrt(Mathf.Max(across, 0f)) * scale;
                    radius = Mathf.Clamp(thick * 1.6f, 0.45f, 1.10f);
                    height = Mathf.Clamp(Mathf.Max(maxWorldY - minWorldY, 0f) * 0.45f + 1.2f, 1.40f, 2.80f);
                }
                else if (kind == Kind.Blade)
                {
                    // the fire's spread along the blade (two standard deviations each way covers a uniform run of
                    // sprites end to end), never longer than the weapon's own shown size
                    halfLen = Mathf.Sqrt(Mathf.Max(along, 0f)) * 1.73f;
                    if (hasBounds) halfLen = Mathf.Min(halfLen, 0.5f * weaponDiag / scale);
                    localBase = lc;
                    float thick = Mathf.Sqrt(Mathf.Max(across, 0f)) * scale;
                    radius = Mathf.Clamp(thick * 1.6f, 0.45f, 1.10f);
                    height = Mathf.Clamp(Mathf.Max(maxWorldY - minWorldY, 0f) * 0.45f + 1.2f, 1.40f, 2.80f);
                    if (hasBounds)
                    {
                        // keep the run on the blade: mid-swing the sprites trail behind it, so the fire's centre and
                        // spread overshoot the tip; clip grip-to-tip to the weapon's own shown box (+BladeRunSlack)
                        Vector3 wc = wep.localToWorldMatrix.MultiplyPoint3x4(lc);
                        Vector3 dir = worldAxis / scale;
                        shownBounds.Expand(2f * BladeRunSlack);
                        if (ClipRun(wc, dir, halfLen * scale, shownBounds, out float t0, out float t1))
                        {
                            localBase = w2l.MultiplyPoint3x4(wc + dir * (0.5f * (t0 + t1)));
                            halfLen = 0.5f * (t1 - t0) / scale;
                        }
                        else
                        {
                            // the run misses the blade (the sprites trail it mid-swing): keep the settled flame on the
                            // blade if there is one, never a plume where the sprites are
                            _chrMiss[k] = Miss.OffWeapon;
                            int held = FindSlot(chr);
                            if (held >= 0 && _slots[held].WeaponSlotId == wepSlot
                                && ReferenceEquals(_slots[held].WeaponTransform, wep)
                                && string.Equals(_slots[held].WeaponModel, wepModel, StringComparison.Ordinal)
                                && _slots[held].Kind == Kind.Blade)
                            {
                                _slots[held].SeenThisCapture = true;
                                _slots[held].MissedCaptures = 0;
                            }
                            else Drop(chr);
                            continue;
                        }
                    }
                    // a short run stays a blade flame (one small plume, see EmitSources), never the gear's bonfire
                }
                else
                {
                    localBase = lc;
                    radius = 0f; height = 0f;
                }
                if (kind == Kind.Compact)
                {
                    // one plume, its base a little below the fire's centre (the sprites rise from the gear)
                    float cy = sumWorldY / kept;
                    Vector3 worldCentre = wep.localToWorldMatrix.MultiplyPoint3x4(lc);
                    worldCentre.y = Mathf.Lerp(minWorldY, cy, 0.55f);
                    // the plume stands on its gear: mid-swing the sprites trail behind the weapon, so their centre can
                    // sit metres off it; keep the base in the weapon's own shown box (+BladeRunSlack)
                    if (hasBounds) worldCentre = ClampToBox(worldCentre, wb0, BladeRunSlack);
                    localBase = w2l.MultiplyPoint3x4(worldCentre);
                    if (!Legacy && hasBounds)
                    {
                        // lane B300: the gear's own size, not how far the classic sprites spread about it
                        GearFlameSize(wb0.size, out radius, out height);
                    }
                    else
                    {
                        float spanX = wMax.x - wMin.x, spanY = wMax.y - wMin.y, spanZ = wMax.z - wMin.z;
                        float horiz = Mathf.Sqrt(spanX * spanX + spanZ * spanZ);
                        radius = Mathf.Clamp(horiz * 0.48f, 0.90f, 2.20f);
                        height = Mathf.Clamp(Mathf.Max(spanY * 0.85f, horiz * 1.05f), 2.20f, 5.20f);
                    }
                    halfLen = 0f;
                }
                // lane B300: compact gear burns where the game's fire burns on it (the ball's surface, the claw's
                // blades); a fire centre outside the gear's shown box is a trail mid-swing and says nothing of where on
                // the gear it burns, so that capture leaves the settled place alone
                Vector3 fireOffset = Vector3.zero;
                bool fireOnGear = false;
                if (kind == Kind.Compact && hasLine && hasBounds)
                {
                    Vector3 firePart = pSum / kept;
                    fireOnGear = wb0.Contains(linePart!.localToWorldMatrix.MultiplyPoint3x4(firePart));
                    if (fireOnGear) fireOffset = firePart - lineCentre;
                }

                int slotIdx = FindOrAllocateSlot(chr);
                if (slotIdx < 0) continue;
                ref var s = ref _slots[slotIdx];
                if (!s.Active || s.WeaponSlotId != wepSlot || s.Kind != kind
                    || !ReferenceEquals(s.WeaponTransform, wep)
                    || !string.Equals(s.WeaponModel, wepModel, StringComparison.Ordinal))
                {
                    s = default;
                    s.Active = true;
                    s.ChrSlot = chr;
                    s.WeaponSlotId = wepSlot;
                    s.WeaponTransform = wep;
                    s.WeaponModel = wepModel;
                    s.Kind = kind;
                }
                s.SeenThisCapture = true;
                s.MissedCaptures = 0;
                s.Samples++;
                bool lineChanged = !ReferenceEquals(s.LinePart, hasLine ? linePart : null);
                s.LinePart = hasLine ? linePart : null;
                s.LineGrip = lineGrip; s.LineTip = lineTip; s.LineCentre = lineCentre;
                if (s.Samples == 1 || lineChanged) { s.RunFrom = runFrom; s.RunTo = runTo; s.FireOffset = fireOffset; }
                else
                {
                    float wr = 1f / Mathf.Min(s.Samples, SettleCap);
                    s.RunFrom = Mathf.Lerp(s.RunFrom, runFrom, wr);
                    s.RunTo = Mathf.Lerp(s.RunTo, runTo, wr);
                    if (fireOnGear) s.FireOffset = Vector3.Lerp(s.FireOffset, fireOffset, wr);
                }
                if (s.Samples == 1)
                {
                    s.LocalBase = localBase;
                    s.LocalAxis = axis;
                    s.LocalHalfLen = halfLen;
                    s.Radius = radius;
                    s.Height = height;
                    s.Brightness = brightness;
                    s.Hue = hue;
                }
                else
                {
                    // settle in the weapon's own space: the classic sprites flicker about the weapon, the weapon moves
                    float w = 1f / Mathf.Min(s.Samples, SettleCap);
                    if (Vector3.Dot(s.LocalAxis, axis) < 0f) axis = -axis;
                    s.LocalBase = Vector3.Lerp(s.LocalBase, localBase, w);
                    s.LocalAxis = Vector3.Lerp(s.LocalAxis, axis, w).normalized;
                    s.LocalHalfLen = Mathf.Lerp(s.LocalHalfLen, halfLen, w);
                    s.Radius = Mathf.Lerp(s.Radius, radius, w);
                    s.Height = Mathf.Lerp(s.Height, height, w);
                    s.Brightness = Mathf.Lerp(s.Brightness, brightness, w);
                    s.Hue = Vector3.Lerp(s.Hue, hue, w);
                }
            }
            LastRejectedVertices = rejectedTotal;

            _activeCount = 0;
            for (int i = 0; i < _slots.Length; i++)
            {
                if (!_slots[i].Active) continue;
                if (!_slots[i].SeenThisCapture)
                {
                    _slots[i].MissedCaptures++;
                    if (_slots[i].MissedCaptures >= MissCapturesToDrop)
                    {
                        _slots[i] = default;
                        continue;
                    }
                }
                _activeCount++;
            }
        }

        /// <summary>
        /// Evaluates every active weapon fire's current world position from its weapon's live interpolated
        /// <see cref="Transform"/> and writes the resulting <see cref="FireSource"/> entries into <paramref name="dest"/>.
        /// Called every rendered frame right before <see cref="FireReplacement"/> builds its mesh (zero frame lag).
        /// A weapon not shown this frame (hidden, or posed only for its CTB portrait) places nothing and its character
        /// is left out of <see cref="TakenMask"/>, so the game's own sprites stay.
        /// </summary>
        internal int EmitSources(Func<ushort, Transform?> actorRootOf, FireSource[] dest, WeaponShownFn? shown = null,
            Func<ushort, bool>? isShown = null, float dt = 0f, in GameMoment moment = default, WeaponLineFn? line = null)
        {
            Array.Clear(_taken, 0, _taken.Length);
            int count = 0;
            int limit = Math.Min(dest.Length, MaxWeaponSources);
            int emit = ++_emitCount;
            // lane B276: the trail runs on blended game time (the same at every speed and frame rate); without a moment
            // (B253's callers, --weapon-flame-legacy) on the frame's dt as before
            bool gameTime = moment.Valid && !Legacy;
            bool cut = false;
            if (gameTime)
            {
                double before = _clock.Seconds;
                _clock.Advance(moment.Previous, moment.Current, true, moment.Alpha, moment.Paused);
                dt = (float)(_clock.Seconds - before);
                cut = moment.Cut;
            }
            for (int i = 0; i < _slots.Length && count < limit; i++)
            {
                ref var s = ref _slots[i];
                if (!s.Active) continue;
                Transform? wep = actorRootOf(s.WeaponSlotId);
                if (wep == null || !ReferenceEquals(wep, s.WeaponTransform) || !wep.gameObject.activeInHierarchy) continue;
                if (isShown != null) { if (!isShown(s.WeaponSlotId)) continue; }
                else if (shown != null && !shown(s.WeaponSlotId, out _, out _)) continue;
                // the owner's choice per kind: a kind left Classic keeps the game's own sprites (not taken)
                if (!(s.Kind == Kind.Blade ? FireLook.BladeFireEnabled : FireLook.GearFireEnabled)) continue;

                uint seed = 0x57455000u ^ ((uint)s.ChrSlot << 8) ^ s.WeaponSlotId;
                float intensity = Mathf.Lerp(1.30f, 1.75f, s.Brightness);
                float lightRad = Mathf.Clamp(Mathf.Max(s.Radius, 1f) * 5.0f, 8.0f, 18.0f);
                float lightReach = Mathf.Clamp(Mathf.Max(s.Radius, 1f) * 3.8f, 6.0f, 14.0f);
                Vector3 basePos = wep.TransformPoint(s.LocalBase);
                // lane B276: on the weapon's own mesh as drawn this frame
                Transform? part = s.LinePart;
                bool onLine = part != null && part.gameObject.activeInHierarchy;
                // review B276: the line as drawn this frame (a skinned gear's bounds move about its part between captures:
                // Lulu's doll sat 0.29 off on the second frame of an update); a different part waits for the next capture
                if (onLine && line != null && line(s.WeaponSlotId, out Transform? nowPart, out Vector3 nowGrip, out Vector3 nowTip,
                        out Vector3 nowCentre) && ReferenceEquals(nowPart, part) && (nowTip - nowGrip).sqrMagnitude > 1e-6f)
                {
                    s.LineGrip = nowGrip; s.LineTip = nowTip; s.LineCentre = nowCentre;
                }
                if (onLine && s.Kind != Kind.Blade)
                {
                    // lane B300: the plume's middle where the game's fire burns on the gear (its surface for a ball), not
                    // its base on the centre (it rose over the body above, or hid inside the ball)
                    basePos = part!.TransformPoint(s.LineCentre + s.FireOffset);
                    if (!Legacy) basePos.y -= GearMiddle * s.Height;
                }

                if (s.Kind == Kind.Blade && FireLook.BladeStyle == BladeFireStyle.Sheet && onLine)
                {
                    Vector3 root = part!.TransformPoint(Vector3.LerpUnclamped(s.LineGrip, s.LineTip, s.RunFrom));
                    Vector3 tipEnd = part.TransformPoint(Vector3.LerpUnclamped(s.LineGrip, s.LineTip, s.RunTo));
                    Vector3 bladeMid = part.TransformPoint(0.5f * (s.LineGrip + s.LineTip));
                    Vector3 half = 0.5f * (tipEnd - root);
                    float worldHalf = half.magnitude;
                    if (worldHalf < MinSheetHalf) half = worldHalf > 1e-5f ? half * (MinSheetHalf / worldHalf) : Vector3.up * MinSheetHalf;
                    worldHalf = Mathf.Max(worldHalf, MinSheetHalf);
                    float height = SheetHeight(s.Height, worldHalf);
                    if (s.LastSheetEmit != emit - 1) s.HasPrevMid = false;
                    s.LastSheetEmit = emit;
                    s.Lean = gameTime ? StepLeanGame(ref s, bladeMid, dt, height, cut) : StepLean(ref s, bladeMid, dt, height);
                    dest[count++] = SheetSource(0.5f * (root + tipEnd), half, s.Lean, s, height, worldHalf, seed, intensity, lightRad, lightReach);
                }
                else if (s.Kind == Kind.Blade && FireLook.BladeStyle == BladeFireStyle.Sheet)
                {
                    // lane B253: one continuous sheet along the whole run, grip to tip
                    Vector3 worldAxis = wep.TransformVector(s.LocalAxis);
                    float axisLen = worldAxis.magnitude;
                    Vector3 dir = axisLen > 1e-5f ? worldAxis / axisLen : Vector3.up;
                    float worldHalf = Mathf.Max(s.LocalHalfLen * axisLen, MinSheetHalf);
                    // review B253: the run was clipped to the weapon at capture time, but its smoothed length can
                    // lag a fast swing; clip it again to the weapon's box as drawn now (+BladeRunSlack), so neither
                    // end of the sheet sits off the blade (census 04: 1.06 outside). Sheets only: a few per battle.
                    Vector3 sheetBase = basePos;
                    if (shown != null && shown(s.WeaponSlotId, out Bounds nowBox, out _))
                    {
                        nowBox.Expand(2f * BladeRunSlack);
                        if (ClipRun(basePos, dir, worldHalf, nowBox, out float c0, out float c1) && c1 - c0 > 1e-3f)
                        {
                            sheetBase = basePos + dir * (0.5f * (c0 + c1));
                            worldHalf = Mathf.Max(0.5f * (c1 - c0), MinSheetHalf);
                        }
                    }
                    float height = SheetHeight(s.Height, worldHalf);
                    if (s.LastSheetEmit != emit - 1) s.HasPrevMid = false; // not drawn last call: no trail to carry
                    s.LastSheetEmit = emit;
                    s.Lean = StepLean(ref s, basePos, dt, height);
                    dest[count++] = new FireSource
                    {
                        Base = sheetBase,
                        BladeHalf = dir * worldHalf,
                        Lean = s.Lean,
                        BladeSheet = true,
                        Radius = SheetTongueWidth(s.Radius),
                        Height = height,
                        LightRadius = lightRad,
                        LightReach = lightReach,
                        LightPower = 0.30f,
                        Seed = seed,
                        Intensity = intensity,
                        TintR = s.Hue.x,
                        TintG = s.Hue.y,
                        TintB = s.Hue.z,
                        TintAmount = s.Hue.sqrMagnitude > 0f ? SheetTint : 0f,
                        Alpha = 0.94f,
                        TempScale = 1.00f,
                        SmokeShare = 0f,
                        FlickerAmp = 0.16f,
                        FlameTaper = 0.66f,
                        Turbulence = 1.15f,
                        EmberCount = Mathf.Clamp(Mathf.RoundToInt(worldHalf * 1.2f), 3, 9),
                        EmberScale = 0.40f,
                        HasLookStyle = true,
                        IsWeaponFire = true,
                    };
                }
                else if (s.Kind == Kind.Blade)
                {
                    Vector3 worldAxis = wep.TransformVector(s.LocalAxis);
                    float worldHalf = onLine
                        ? 0.5f * (s.RunTo - s.RunFrom) * part!.TransformVector(s.LineTip - s.LineGrip).magnitude
                        : s.LocalHalfLen * worldAxis.magnitude;
                    // a short run (under ShortBladeRun end to end): one small plume on its centre
                    int plumes = 2f * worldHalf < ShortBladeRun ? 1
                        : Mathf.Clamp(Mathf.RoundToInt(2f * worldHalf / BladePlumeSpacing) + 1, 2, MaxBladePlumes);
                    if (count + plumes > limit) plumes = limit - count;
                    for (int p = 0; p < plumes; p++)
                    {
                        // evenly from grip to tip; the middle plumes a little taller (the blade's hottest run)
                        float f = plumes > 1 ? p / (float)(plumes - 1) * 2f - 1f : 0f;
                        float mid = 1f - 0.25f * f * f;
                        dest[count++] = new FireSource
                        {
                            Base = onLine
                                ? part!.TransformPoint(Vector3.LerpUnclamped(s.LineGrip, s.LineTip, Mathf.Lerp(s.RunFrom, s.RunTo, 0.5f * (f + 1f))))
                                : wep.TransformPoint(s.LocalBase + s.LocalAxis * (f * s.LocalHalfLen)),
                            Radius = s.Radius,
                            Height = s.Height * mid,
                            LightRadius = p == 0 ? lightRad : 0f,
                            LightReach = p == 0 ? lightReach : 0f,
                            LightPower = p == 0 ? 0.28f : 0f,
                            Seed = seed ^ ((uint)(p + 1) * 2654435761u),
                            Intensity = intensity,
                            Alpha = 0.94f,
                            TempScale = 1.00f,
                            SmokeShare = 0f,
                            FlickerAmp = 0.18f,
                            FlameTaper = 0.62f,
                            Turbulence = 1.20f,
                            EmberCount = p == 0 ? 5 : 2,
                            EmberScale = 0.40f,
                            HasLookStyle = true,
                            IsWeaponFire = true,
                        };
                    }
                }
                else
                {
                    dest[count++] = new FireSource
                    {
                        Base = basePos,
                        Radius = s.Radius,
                        Height = s.Height,
                        LightRadius = lightRad,
                        LightReach = lightReach,
                        LightPower = 0.28f,
                        Seed = seed,
                        Intensity = intensity,
                        Alpha = 0.95f,
                        TempScale = 1.00f,
                        SmokeShare = 0f,
                        FlickerAmp = 0.14f,
                        FlameTaper = 0.48f,
                        Turbulence = 1.12f,
                        EmberCount = 6,
                        EmberScale = 0.45f,
                        HasLookStyle = true,
                        IsWeaponFire = true,
                    };
                }
                if (s.ChrSlot < 256) _taken[s.ChrSlot >> 6] |= 1UL << (s.ChrSlot & 63);
            }
            LastEmittedSources = count;
            return count;
        }

        internal FireSource[] ScratchSources => _sources;

        /// <summary>Lane B253/B276: one blade sheet's source (its look; where and how it leans come from the caller).</summary>
        private static FireSource SheetSource(Vector3 mid, Vector3 half, Vector3 lean, in WeaponSlot s, float height, float worldHalf,
            uint seed, float intensity, float lightRad, float lightReach) => new FireSource
        {
            Base = mid,
            BladeHalf = half,
            Lean = lean,
            BladeSheet = true,
            Radius = SheetTongueWidth(s.Radius),
            Height = height,
            LightRadius = lightRad,
            LightReach = lightReach,
            LightPower = 0.30f,
            Seed = seed,
            Intensity = intensity,
            TintR = s.Hue.x,
            TintG = s.Hue.y,
            TintB = s.Hue.z,
            TintAmount = s.Hue.sqrMagnitude > 0f ? SheetTint : 0f,
            Alpha = 0.94f,
            TempScale = 1.00f,
            SmokeShare = 0f,
            FlickerAmp = 0.16f,
            FlameTaper = 0.66f,
            Turbulence = 1.15f,
            EmberCount = Mathf.Clamp(Mathf.RoundToInt(worldHalf * 1.2f), 3, 9),
            EmberScale = 0.40f,
            HasLookStyle = true,
            IsWeaponFire = true,
        };

        /// <summary>
        /// Lane B276: the sheet's trail on game time. <paramref name="mid"/> is the blade's own middle as drawn and
        /// <paramref name="gameDt"/> the game seconds since the last frame (0 while paused: the trail holds). The tops lean
        /// back against the blade's motion per game second, follow it over about <c>1/LeanRate</c> game seconds and never
        /// reach past <see cref="MaxLeanShare"/> of the flame's height, so a swing trails the same at every speed and frame
        /// rate. A cut, or a middle faster than <see cref="LeanJumpSpeed"/>, starts over with none.
        /// </summary>
        private static Vector3 StepLeanGame(ref WeaponSlot s, Vector3 mid, float gameDt, float height, bool cut)
        {
            if (!s.HasPrevMid || cut)
            {
                s.PrevMid = mid;
                s.HasPrevMid = true;
                return Vector3.zero;
            }
            Vector3 moved = mid - s.PrevMid;
            s.PrevMid = mid;
            if (!(gameDt > 0f)) return moved.sqrMagnitude > 1f ? Vector3.zero : s.Lean;
            float reach = LeanJumpSpeed * gameDt + 0.5f;
            if (moved.sqrMagnitude > reach * reach) return Vector3.zero;
            Vector3 target = -moved / gameDt * LeanPerSpeed;
            float max = MaxLeanShare * height;
            if (target.sqrMagnitude > max * max) target = target.normalized * max;
            return Vector3.Lerp(s.Lean, target, 1f - Mathf.Exp(-gameDt * LeanRate));
        }

        /// <summary>Lane B253: a colour's hue with its largest channel at 1 (zero for black).</summary>
        internal static Vector3 HueOf(Vector3 c)
        {
            float m = Mathf.Max(c.x, Mathf.Max(c.y, c.z));
            return m > 1e-3f ? c / m : Vector3.zero;
        }

        /// <summary>
        /// Lane B300: a compact flame's radius and height from its gear's shown size (world box): shares of the box's
        /// middle side (steady as the gear turns, unlike its longest or shortest), within the gear bounds.
        /// </summary>
        internal static void GearFlameSize(Vector3 shownSize, out float radius, out float height)
        {
            float a = Mathf.Abs(shownSize.x), b = Mathf.Abs(shownSize.y), c = Mathf.Abs(shownSize.z);
            float mid = a + b + c - Mathf.Max(a, Mathf.Max(b, c)) - Mathf.Min(a, Mathf.Min(b, c));
            radius = Mathf.Clamp(mid * GearRadiusShare, GearMinRadius, GearMaxRadius);
            height = Mathf.Clamp(mid * GearHeightShare, GearMinHeight, GearMaxHeight);
        }

        /// <summary>Lane B253: a sheet's flame height: the blade's measured height, never taller than the run is long.</summary>
        internal static float SheetHeight(float measured, float worldHalf) =>
            Mathf.Clamp(Mathf.Min(measured * 0.85f, 0.75f + worldHalf * 0.55f), 0.9f, 2.6f);

        /// <summary>Lane B253: one tongue's width in a sheet (the blade's measured thickness; tongues overlap along it).</summary>
        internal static float SheetTongueWidth(float measuredRadius) => Mathf.Clamp(measuredRadius * 0.62f, 0.32f, 0.72f);

        /// <summary>
        /// Lane B253: the sheet's trail this frame. The tops lean back against the blade's motion (a swing trails fire),
        /// smoothed over about a tenth of a second, at most <see cref="MaxLeanShare"/> of the flame's height. A paused or
        /// still blade stands its flames up again; a jump (a camera cut or a new pose) starts over with none.
        /// </summary>
        private static Vector3 StepLean(ref WeaponSlot s, Vector3 mid, float dt, float height)
        {
            if (!s.HasPrevMid || dt <= 0f || float.IsNaN(dt))
            {
                if (!s.HasPrevMid) s.Lean = Vector3.zero;
                s.PrevMid = mid;
                s.HasPrevMid = true;
                return s.Lean;
            }
            Vector3 moved = mid - s.PrevMid;
            s.PrevMid = mid;
            if (moved.sqrMagnitude > LeanJump * LeanJump) return Vector3.zero;
            Vector3 target = -moved / Mathf.Max(dt, 1e-3f) * LeanPerSpeed;
            float max = MaxLeanShare * height;
            if (target.sqrMagnitude > max * max) target = target.normalized * max;
            float k = 1f - Mathf.Exp(-dt * 12f);
            return Vector3.Lerp(s.Lean, target, k);
        }

        /// <summary>Lane B178 (census): one line per character with weapon fire in the last capture.</summary>
        internal void Describe(StringBuilder sb)
        {
            for (int k = 0; k < _chrCount; k++)
            {
                ushort chr = _chrs[k];
                int slot = -1;
                for (int i = 0; i < _slots.Length; i++)
                    if (_slots[i].Active && _slots[i].ChrSlot == chr) { slot = i; break; }
                sb.Append("weapon-fire chr=").Append(chr == UnknownSlot ? "unknown" : chr.ToString())
                    .Append(" kept=").Append(_chrKept[k]).Append(" rejected=").Append(_chrRejected[k])
                    .Append(" miss=").Append(_chrMiss[k]);
                if (slot >= 0)
                {
                    var s = _slots[slot];
                    sb.Append(" weapon=").Append(s.WeaponSlotId).Append(" kind=").Append(s.Kind)
                        .Append(" half=").Append(s.LocalHalfLen.ToString("F2", System.Globalization.CultureInfo.InvariantCulture))
                        .Append(" r=").Append(s.Radius.ToString("F2", System.Globalization.CultureInfo.InvariantCulture))
                        .Append(" h=").Append(s.Height.ToString("F2", System.Globalization.CultureInfo.InvariantCulture))
                        .Append(" taken=").Append(Taken(_taken, chr) ? 1 : 0);
                }
                sb.AppendLine();
            }
        }

        private static bool OwnedBy(uint owner, ushort chr) =>
            owner != 0 && (owner >> 24) == EffectReplacements.KindWeaponFire && (owner & 0xFFu) == chr;

        /// <summary>A vertex the effect draw really shows: a valid point and a set colour (not a placeholder).
        /// The decode moves an invalid point to exactly the origin (and marks it valid), so that point is never drawn fire.</summary>
        private static bool Drawn(Vector3 p, Color c) =>
            EffectDrawView.ValidPoint(p) && !EffectDrawView.Unset(c)
            && !float.IsNaN(p.x) && !float.IsNaN(p.y) && !float.IsNaN(p.z)
            && !(p.x == 0f && p.y == 0f && p.z == 0f);

        private static void RoughCentre(EffectDrawView.Frame frame, Func<int, uint> fxOwnerOf, ushort chr,
            out Vector3 centre, out bool any)
        {
            Vector3 sum = Vector3.zero;
            int n = 0;
            int vertLimit = Math.Min(frame.VertexCount, Math.Min(frame.Positions.Length, frame.Colours.Length));
            for (int i = 0; i < frame.Draws.Count; i++)
            {
                if (!OwnedBy(fxOwnerOf(i), chr)) continue;
                var d = frame.Draws[i];
                int visible = d.VisibleVertices;
                if (d.Pass > EffectDrawView.PassDtt || visible <= 0 || d.First < 0) continue;
                int end = Math.Min(d.First + visible, vertLimit);
                for (int v = d.First; v < end; v++)
                    if (Drawn(frame.Positions[v], frame.Colours[v])) { sum += frame.Positions[v]; n++; }
            }
            any = n > 0;
            centre = any ? sum / n : Vector3.zero;
        }

        private int FindSlot(ushort chrSlot)
        {
            for (int i = 0; i < _slots.Length; i++)
                if (_slots[i].Active && _slots[i].ChrSlot == chrSlot) return i;
            return -1;
        }

        /// <summary>The character's fire is drawn this capture but not placed: drop its flame now (its sprites return).</summary>
        private void Drop(ushort chrSlot)
        {
            int i = FindSlot(chrSlot);
            if (i >= 0) _slots[i] = default;
        }

        /// <summary>The weapon's shown box grown by its reach margin (half its largest side, 2-6 units) on each side.</summary>
        internal static Bounds ReachBox(Bounds shown)
        {
            float margin = Mathf.Clamp(0.5f * MaxComponent(shown.size), 2.0f, 6.0f);
            shown.Expand(2f * margin);
            return shown;
        }

        /// <summary>Lane B178: an armour model (<c>w066..w098</c>: shields, forearm pieces), never the fire's weapon.</summary>
        internal static bool IsArmourModel(string? model)
        {
            if (model == null || model.Length != 4 || (model[0] != 'w' && model[0] != 'W')) return false;
            int n = 0;
            for (int i = 1; i < 4; i++)
            {
                char c = model[i];
                if (c < '0' || c > '9') return false;
                n = n * 10 + (c - '0');
            }
            return FFXU.Runtime.UI.Battle.SpoilsModelResolver.IsArmorModel(FFXU.Runtime.UI.Battle.SpoilsModelResolver.WeaponModelPrefix | n);
        }

        private static int CountInside(EffectDrawView.Frame frame, Func<int, uint> fxOwnerOf, ushort chr, Bounds box)
        {
            int n = 0;
            int vertLimit = Math.Min(frame.VertexCount, Math.Min(frame.Positions.Length, frame.Colours.Length));
            for (int i = 0; i < frame.Draws.Count; i++)
            {
                if (!OwnedBy(fxOwnerOf(i), chr)) continue;
                var d = frame.Draws[i];
                int visible = d.VisibleVertices;
                if (d.Pass > EffectDrawView.PassDtt || visible <= 0 || d.First < 0) continue;
                int end = Math.Min(d.First + visible, vertLimit);
                for (int v = d.First; v < end; v++)
                    if (Drawn(frame.Positions[v], frame.Colours[v]) && box.Contains(frame.Positions[v])) n++;
            }
            return n;
        }

        private int FindOrAllocateSlot(ushort chrSlot)
        {
            for (int i = 0; i < _slots.Length; i++)
                if (_slots[i].Active && _slots[i].ChrSlot == chrSlot) return i;
            for (int i = 0; i < _slots.Length; i++)
                if (!_slots[i].Active) return i;
            return -1;
        }

        /// <summary>
        /// The shown weapon (actor kind 4, not an armour model) held by <paramref name="chrSlot"/> whose reach box holds
        /// the most of the fire's drawn points (ties: nearest the fire's rough centre). Never the character's own root: a
        /// fire placed there sat on a head; never a forearm piece by the grip (the sword's fire went to the arm).
        /// <paramref name="anyWeapon"/>: one is held, shown or not.
        /// </summary>
        private static ushort FindWeapon(EffectDrawView.Frame frame, Func<int, uint> fxOwnerOf, ushort chrSlot,
            Vector3 rough, bool hasRough, IReadOnlyList<Actor>? actors,
            Func<ushort, Transform?> actorRootOf, WeaponShownFn? shown, out Transform? best, out string? bestModel,
            out Bounds bestBounds, out bool bestHasBounds, out float bestElongation, out bool anyWeapon)
        {
            best = null; bestModel = null; bestBounds = default; bestHasBounds = false; bestElongation = 1f; anyWeapon = false;
            if (actors == null) return UnknownSlot;
            ushort bestSlot = UnknownSlot;
            float bestDist = float.MaxValue;
            int bestCount = -1;
            for (int i = 0; i < actors.Count; i++)
            {
                var a = actors[i];
                if (a.Kind != 4 || a.Parent != chrSlot || IsArmourModel(a.Model)) continue;
                var tr = actorRootOf(a.Slot);
                if (tr == null) continue;
                anyWeapon = true;
                if (!tr.gameObject.activeInHierarchy) continue;
                Bounds b = default;
                float elong = 1f;
                bool hasBounds = false;
                if (shown != null)
                {
                    if (!shown(a.Slot, out b, out elong)) continue;
                    hasBounds = true;
                }
                int count = hasBounds ? CountInside(frame, fxOwnerOf, chrSlot, ReachBox(b)) : 0;
                float d = !hasRough ? 0f : hasBounds ? b.SqrDistance(rough) : (tr.position - rough).sqrMagnitude;
                if (count > bestCount || (count == bestCount && d < bestDist))
                {
                    bestCount = count;
                    bestDist = d;
                    bestSlot = a.Slot;
                    best = tr;
                    bestModel = a.Model;
                    bestBounds = b;
                    bestHasBounds = hasBounds;
                    bestElongation = elong;
                }
            }
            return bestSlot;
        }

        /// <summary>
        /// The main axis of a symmetric 3×3 covariance (power iteration from its widest diagonal axis), the variance
        /// along it and the largest variance across it.
        /// </summary>
        internal static Vector3 PrincipalAxis(float xx, float xy, float xz, float yy, float yz, float zz,
            out float along, out float across)
        {
            Vector3 v = xx >= yy && xx >= zz ? Vector3.right : yy >= zz ? Vector3.up : Vector3.forward;
            for (int it = 0; it < 12; it++)
            {
                var n = new Vector3(
                    xx * v.x + xy * v.y + xz * v.z,
                    xy * v.x + yy * v.y + yz * v.z,
                    xz * v.x + yz * v.y + zz * v.z);
                float m = n.magnitude;
                if (m < 1e-9f) break;
                v = n / m;
            }
            along = v.x * (xx * v.x + xy * v.y + xz * v.z) + v.y * (xy * v.x + yy * v.y + yz * v.z) + v.z * (xz * v.x + yz * v.y + zz * v.z);
            float trace = xx + yy + zz;
            across = Mathf.Max(0f, (trace - along) * 0.5f);
            return v;
        }

        private static float MaxComponent(Vector3 v) => Mathf.Max(v.x, Mathf.Max(v.y, v.z));

        /// <summary>Lane B178: <paramref name="p"/> moved to the nearest point of <paramref name="box"/> grown by <paramref name="slack"/> each side.</summary>
        internal static Vector3 ClampToBox(Vector3 p, Bounds box, float slack)
        {
            Vector3 min = box.min - new Vector3(slack, slack, slack), max = box.max + new Vector3(slack, slack, slack);
            return new Vector3(Mathf.Clamp(p.x, min.x, max.x), Mathf.Clamp(p.y, min.y, max.y), Mathf.Clamp(p.z, min.z, max.z));
        }

        /// <summary>
        /// Lane B178: the part of the run <paramref name="centre"/> ± <paramref name="dir"/>·<paramref name="half"/>
        /// (dir a unit vector) inside <paramref name="box"/>, as distances along dir from the centre; false when the
        /// run misses the box. Slab clipping, no allocation.
        /// </summary>
        internal static bool ClipRun(Vector3 centre, Vector3 dir, float half, Bounds box, out float t0, out float t1)
        {
            t0 = -half; t1 = half;
            Vector3 min = box.min, max = box.max;
            for (int a = 0; a < 3; a++)
            {
                float o = centre[a], d = dir[a];
                if (Mathf.Abs(d) < 1e-6f)
                {
                    if (o < min[a] || o > max[a]) return false;
                    continue;
                }
                float n = (min[a] - o) / d, f = (max[a] - o) / d;
                if (n > f) (n, f) = (f, n);
                if (n > t0) t0 = n;
                if (f < t1) t1 = f;
                if (t0 > t1) return false;
            }
            return true;
        }
    }
}
