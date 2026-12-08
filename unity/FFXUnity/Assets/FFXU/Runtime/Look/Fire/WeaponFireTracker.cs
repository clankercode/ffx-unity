// FFXU (lane B161, fire-fixes): Remastered battle weapon/gear fire tracker.
// Detects active Firestrike (part 0x3c, KIND_WEAPON_FIRE) classic draws per battle character, binds each fire
// into the wielding weapon's local Transform space via StateView3D, and updates Remastered flame placement every
// rendered frame (60/90/144 fps) so flames track smoothly without 30 Hz stepping or allocation.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Effects.Remaster;
using UnityEngine;

namespace FFXU.Runtime.Looks.Fire
{
    internal sealed class WeaponFireTracker
    {
        internal const int MaxTrackedWeapons = 8;
        internal const int MaxWeaponSources = 12;
        internal const int MissCapturesToDrop = 4;
        private const int SettleCap = 8;
        private const ushort UnknownSlot = 0xFFFF;

        private struct ObservedWeapon
        {
            public ushort ChrSlot;
            public Vector3 Min;
            public Vector3 Max;
            public Vector3 Sum;
            public int Verts;
            public float LumSum;
            public float PeakLum;
            public int ColorVerts;
        }

        private struct WeaponSlot
        {
            public bool Active;
            public ushort ChrSlot;
            public ushort WeaponSlotId;
            public bool HasLocalAnchor;
            public Vector3 LocalBase;
            public Vector3 LocalAxis;
            public float LocalAxisHalfLen;
            public Vector3 WorldBase;
            public float Radius;
            public float Height;
            public float Brightness;
            public int Samples;
            public int MissedCaptures;
            public bool SeenThisCapture;
        }

        private readonly ObservedWeapon[] _obs = new ObservedWeapon[MaxTrackedWeapons];
        private readonly WeaponSlot[] _slots = new WeaponSlot[MaxTrackedWeapons];
        private readonly FireSource[] _sources = new FireSource[MaxWeaponSources];
        private int _lastRevision = -1;
        private int _activeCount;

        internal int ActiveWeapons => _activeCount;
        internal int LastEmittedSources { get; private set; }

        internal void Reset()
        {
            for (int i = 0; i < _slots.Length; i++) _slots[i] = default;
            _lastRevision = -1;
            _activeCount = 0;
            LastEmittedSources = 0;
        }

        /// <summary>
        /// Inspects one capture for <see cref="EffectReplacements.KindWeaponFire"/> draws and updates per-weapon
        /// local-space anchors and sizes. Zero per-frame allocations.
        /// </summary>
        internal void ObserveCapture(EffectDrawView.Frame frame, int revision, Func<int, uint> fxOwnerOf,
            IReadOnlyList<Actor>? actors, Func<ushort, Transform?> actorRootOf)
        {
            if (revision == _lastRevision) return;
            _lastRevision = revision;

            for (int i = 0; i < _slots.Length; i++)
                if (_slots[i].Active) _slots[i].SeenThisCapture = false;

            int obsCount = 0;
            int vertLimit = Math.Min(frame.VertexCount, Math.Min(frame.Positions.Length, frame.Colours.Length));
            for (int i = 0; i < frame.Draws.Count; i++)
            {
                uint owner = fxOwnerOf(i);
                if (owner == 0 || (owner >> 24) != EffectReplacements.KindWeaponFire) continue;
                var d = frame.Draws[i];
                if (d.Pass > EffectDrawView.PassDtt || d.Vertices <= 0 || d.First < 0) continue;

                ushort rawSlot = (ushort)(owner & 0xFFu);
                ushort chrSlot = rawSlot == 0xFF ? UnknownSlot : rawSlot;

                int idx = -1;
                for (int k = 0; k < obsCount; k++)
                {
                    if (_obs[k].ChrSlot == chrSlot) { idx = k; break; }
                }
                if (idx < 0)
                {
                    if (obsCount >= _obs.Length) continue;
                    idx = obsCount++;
                    _obs[idx] = new ObservedWeapon
                    {
                        ChrSlot = chrSlot,
                        Min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue),
                        Max = new Vector3(float.MinValue, float.MinValue, float.MinValue),
                    };
                }

                ref var o = ref _obs[idx];
                int end = Math.Min(d.First + d.Vertices, vertLimit);
                for (int v = d.First; v < end; v++)
                {
                    Vector3 p = frame.Positions[v];
                    if (float.IsNaN(p.x) || float.IsNaN(p.y) || float.IsNaN(p.z)
                        || float.IsInfinity(p.x) || float.IsInfinity(p.y) || float.IsInfinity(p.z)
                        || Math.Abs(p.x) > 1e5f || Math.Abs(p.y) > 1e5f || Math.Abs(p.z) > 1e5f)
                        continue;
                    if (p.x < o.Min.x) o.Min.x = p.x;
                    if (p.y < o.Min.y) o.Min.y = p.y;
                    if (p.z < o.Min.z) o.Min.z = p.z;
                    if (p.x > o.Max.x) o.Max.x = p.x;
                    if (p.y > o.Max.y) o.Max.y = p.y;
                    if (p.z > o.Max.z) o.Max.z = p.z;
                    o.Sum += p;
                    o.Verts++;

                    Color c = frame.Colours[v];
                    if (!EffectDrawView.Unset(c))
                    {
                        float r = Mathf.Clamp01(c.r * 2f);
                        float g = Mathf.Clamp01(c.g * 2f);
                        float b = Mathf.Clamp01(c.b * 2f);
                        float a = Mathf.Clamp01(c.a * 2f);
                        float lum = FireDetector.Luminance(r, g, b) * Mathf.Max(a, 0.35f);
                        o.LumSum += lum;
                        if (lum > o.PeakLum) o.PeakLum = lum;
                        o.ColorVerts++;
                    }
                }
            }

            for (int k = 0; k < obsCount; k++)
            {
                ref var o = ref _obs[k];
                if (o.Verts < 3) continue;

                Vector3 centroid = o.Sum / o.Verts;
                float spanX = o.Max.x - o.Min.x;
                float spanY = o.Max.y - o.Min.y;
                float spanZ = o.Max.z - o.Min.z;
                float horiz = Mathf.Sqrt(spanX * spanX + spanZ * spanZ);
                Vector3 worldBase = new Vector3(centroid.x, Mathf.Lerp(o.Min.y, centroid.y, 0.30f), centroid.z);
                float radius = Mathf.Clamp(horiz * 0.42f, 0.90f, 2.20f);
                float height = Mathf.Clamp(Mathf.Max(spanY * 0.52f, horiz * 0.65f), 1.80f, 3.80f);
                float meanLum = o.ColorVerts > 0 ? o.LumSum / o.ColorVerts : 0.65f;
                float brightness = Mathf.Clamp01(0.55f * meanLum + 0.45f * o.PeakLum);

                ushort wepSlot = FindWeaponSlot(o.ChrSlot, centroid, actors, actorRootOf, out Transform? wepRoot);
                int slotIdx = FindOrAllocateSlot(o.ChrSlot);
                if (slotIdx < 0) continue;

                ref var s = ref _slots[slotIdx];
                bool resetLocal = !s.Active || (wepSlot != UnknownSlot && s.WeaponSlotId != UnknownSlot && s.WeaponSlotId != wepSlot);
                if (resetLocal)
                {
                    s = default;
                    s.Active = true;
                    s.ChrSlot = o.ChrSlot;
                }
                s.SeenThisCapture = true;
                s.MissedCaptures = 0;
                s.WorldBase = worldBase;
                s.Samples++;
                float w = 1f / Mathf.Min(s.Samples, SettleCap);

                if (s.Samples == 1)
                {
                    s.Radius = radius;
                    s.Height = height;
                    s.Brightness = brightness;
                }
                else
                {
                    s.Radius = Mathf.Lerp(s.Radius, radius, w);
                    s.Height = Mathf.Lerp(s.Height, height, w);
                    s.Brightness = Mathf.Lerp(s.Brightness, brightness, w);
                }

                if (wepRoot != null && wepSlot != UnknownSlot)
                {
                    Vector3 localBase = wepRoot.InverseTransformPoint(worldBase);
                    MeasureLocalBladeAxis(frame, fxOwnerOf, o.ChrSlot, wepRoot, out Vector3 localAxis, out float axisHalfLen);
                    if (!s.HasLocalAnchor || s.WeaponSlotId != wepSlot)
                    {
                        s.WeaponSlotId = wepSlot;
                        s.HasLocalAnchor = true;
                        s.LocalBase = localBase;
                        s.LocalAxis = localAxis;
                        s.LocalAxisHalfLen = axisHalfLen;
                    }
                    else
                    {
                        s.LocalBase = Vector3.Lerp(s.LocalBase, localBase, w);
                        if (axisHalfLen > 0f)
                        {
                            if (s.LocalAxisHalfLen <= 0f)
                            {
                                s.LocalAxis = localAxis;
                                s.LocalAxisHalfLen = axisHalfLen;
                            }
                            else
                            {
                                if (Vector3.Dot(s.LocalAxis, localAxis) < 0f) localAxis = -localAxis;
                                s.LocalAxis = Vector3.Lerp(s.LocalAxis, localAxis, w).normalized;
                                s.LocalAxisHalfLen = Mathf.Lerp(s.LocalAxisHalfLen, axisHalfLen, w);
                            }
                        }
                    }
                }
            }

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
        /// </summary>
        internal int EmitSources(Func<ushort, Transform?> actorRootOf, FireSource[] dest)
        {
            int count = 0;
            int limit = Math.Min(dest.Length, MaxWeaponSources);
            for (int i = 0; i < _slots.Length && count < limit; i++)
            {
                ref var s = ref _slots[i];
                if (!s.Active) continue;

                Transform? wep = s.HasLocalAnchor && s.WeaponSlotId != UnknownSlot ? actorRootOf(s.WeaponSlotId) : null;
                if (s.HasLocalAnchor && (wep == null || !wep.gameObject.activeInHierarchy)) continue;

                Vector3 basePos = wep != null ? wep.TransformPoint(s.LocalBase) : s.WorldBase;
                uint seed = 0x57455000u ^ ((uint)s.ChrSlot << 8) ^ s.WeaponSlotId;
                float intensity = Mathf.Lerp(1.10f, 1.55f, s.Brightness);
                float lightRad = Mathf.Clamp(s.Radius * 5.0f, 8.0f, 18.0f);
                float lightReach = Mathf.Clamp(s.Radius * 3.8f, 6.0f, 14.0f);

                if (wep != null && s.LocalAxisHalfLen >= 1.5f)
                {
                    Vector3 worldAxis = wep.TransformDirection(s.LocalAxis);
                    float axisMag = worldAxis.magnitude;
                    if (axisMag > 1e-4f) worldAxis /= axisMag;
                    // Never split a rising vertical flame column into stacked plumes below the weapon (e.g. Lulu's moogle).
                    if (Mathf.Abs(Vector3.Dot(worldAxis, Vector3.up)) >= 0.82f)
                        goto SinglePlume;
                    int plumes = s.LocalAxisHalfLen >= 3.2f ? 3 : 2;
                    float worldHalfLen = s.LocalAxisHalfLen * axisMag;
                    float subRad = Mathf.Clamp(s.Radius * 0.72f, 0.70f, 1.80f);
                    float subHeight = Mathf.Clamp(s.Height * 0.85f, 1.60f, 3.40f);
                    for (int p = 0; p < plumes && count < limit; p++)
                    {
                        float f = plumes > 1 ? (p / (float)(plumes - 1)) * 2f - 1f : 0f;
                        dest[count++] = new FireSource
                        {
                            Base = basePos + worldAxis * (f * worldHalfLen),
                            Radius = subRad,
                            Height = subHeight,
                            LightRadius = p == 0 ? lightRad : 0f,
                            LightReach = p == 0 ? lightReach : 0f,
                            LightPower = p == 0 ? 0.28f : 0f,
                            Seed = seed ^ ((uint)(p + 1) * 2654435761u),
                            Intensity = intensity,
                            Alpha = 0.94f,
                            TempScale = 0.92f,
                            SmokeShare = 0f,
                            FlickerAmp = 0.14f,
                            FlameTaper = 0.48f,
                            Turbulence = 1.15f,
                            EmberCount = p == 0 ? 6 : 3,
                            EmberScale = 0.45f,
                            HasLookStyle = true,
                            IsWeaponFire = true,
                        };
                    }
                    continue;
                }
                SinglePlume:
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
                    TempScale = 0.92f,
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
            LastEmittedSources = count;
            return count;
        }

        internal FireSource[] ScratchSources => _sources;

        private int FindOrAllocateSlot(ushort chrSlot)
        {
            for (int i = 0; i < _slots.Length; i++)
                if (_slots[i].Active && _slots[i].ChrSlot == chrSlot) return i;
            for (int i = 0; i < _slots.Length; i++)
                if (!_slots[i].Active) return i;
            return -1;
        }

        private static ushort FindWeaponSlot(ushort chrSlot, Vector3 worldCentroid,
            IReadOnlyList<Actor>? actors, Func<ushort, Transform?> actorRootOf, out Transform? bestTransform)
        {
            bestTransform = null;
            if (chrSlot == UnknownSlot || actors == null) return UnknownSlot;
            ushort bestSlot = UnknownSlot;
            float bestDistSq = float.MaxValue;
            for (int i = 0; i < actors.Count; i++)
            {
                var a = actors[i];
                if (a.Kind != 4 || a.Parent != chrSlot) continue;
                var tr = actorRootOf(a.Slot);
                if (tr == null || !tr.gameObject.activeInHierarchy) continue;
                float d2 = (tr.position - worldCentroid).sqrMagnitude;
                if (d2 < bestDistSq)
                {
                    bestDistSq = d2;
                    bestSlot = a.Slot;
                    bestTransform = tr;
                }
            }
            if (bestTransform != null) return bestSlot;

            // Fallback: bind directly to the wielding character's root if the weapon actor is not yet spawned.
            var chrTr = actorRootOf(chrSlot);
            if (chrTr != null && chrTr.gameObject.activeInHierarchy)
            {
                bestTransform = chrTr;
                return chrSlot;
            }
            return UnknownSlot;
        }

        private static void MeasureLocalBladeAxis(EffectDrawView.Frame frame, Func<int, uint> fxOwnerOf,
            ushort chrSlot, Transform wepRoot, out Vector3 localAxis, out float halfLen)
        {
            localAxis = Vector3.up;
            halfLen = 0f;
            Vector3 lMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            Vector3 lMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            int verts = 0;
            int vertLimit = Math.Min(frame.VertexCount, frame.Positions.Length);
            Matrix4x4 w2l = wepRoot.worldToLocalMatrix;
            for (int i = 0; i < frame.Draws.Count; i++)
            {
                uint owner = fxOwnerOf(i);
                if (owner == 0 || (owner >> 24) != EffectReplacements.KindWeaponFire) continue;
                ushort raw = (ushort)(owner & 0xFFu);
                ushort slot = raw == 0xFF ? UnknownSlot : raw;
                if (slot != chrSlot) continue;
                var d = frame.Draws[i];
                if (d.Pass > EffectDrawView.PassDtt || d.Vertices <= 0 || d.First < 0) continue;
                int end = Math.Min(d.First + d.Vertices, vertLimit);
                for (int v = d.First; v < end; v++)
                {
                    Vector3 p = frame.Positions[v];
                    if (float.IsNaN(p.x) || float.IsNaN(p.y) || float.IsNaN(p.z)
                        || float.IsInfinity(p.x) || float.IsInfinity(p.y) || float.IsInfinity(p.z))
                        continue;
                    Vector3 lp = w2l.MultiplyPoint3x4(p);
                    if (lp.x < lMin.x) lMin.x = lp.x;
                    if (lp.y < lMin.y) lMin.y = lp.y;
                    if (lp.z < lMin.z) lMin.z = lp.z;
                    if (lp.x > lMax.x) lMax.x = lp.x;
                    if (lp.y > lMax.y) lMax.y = lp.y;
                    if (lp.z > lMax.z) lMax.z = lp.z;
                    verts++;
                }
            }
            if (verts < 4) return;
            float sx = lMax.x - lMin.x;
            float sy = lMax.y - lMin.y;
            float sz = lMax.z - lMin.z;
            float major, second;
            if (sx >= sy && sx >= sz) { major = sx; second = Mathf.Max(sy, sz); localAxis = Vector3.right; }
            else if (sy >= sx && sy >= sz) { major = sy; second = Mathf.Max(sx, sz); localAxis = Vector3.up; }
            else { major = sz; second = Mathf.Max(sx, sy); localAxis = Vector3.forward; }
            Vector3 worldMajor = wepRoot.TransformDirection(localAxis);
            if (worldMajor.sqrMagnitude > 1e-6f && Mathf.Abs(Vector3.Dot(worldMajor.normalized, Vector3.up)) >= 0.82f)
                return; // vertical rising flame particles, not a horizontal/angled blade
            if (major >= 4.5f && major >= second * 1.85f)
                halfLen = major * 0.34f;
        }
    }
}
