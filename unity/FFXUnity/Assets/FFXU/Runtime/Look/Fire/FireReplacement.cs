// FFXU (lane B59, intro-fire): Remastered volumetric fire replacement for the opening campfire (znkd06-fp0)
// and detected environmental braziers/flame cards. Smooth on game time at 1x, 2x and 4x; zero per-frame allocations.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Effects.Remaster;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using Camera = UnityEngine.Camera;

namespace FFXU.Runtime.Looks.Fire
{
    internal sealed class FireReplacement : EffectReplacement
    {
        internal const string CampfireKey = "znkd06-fp0";
        // the campfire, every detected fire, and battle weapon fires
        private const int MaxFires = 1 + FireDetector.MaxDetected + WeaponFireTracker.MaxWeaponSources;
        private const int FlameLayers = 5;
        private const int WallPlumeLayers = 4;
        private const int SmokyFlameLayers = 3;
        private const int SmokeLayers = 2;
        private const int EmbersPerFire = 18;
        private const int QuadsPerFire = 1 + FlameLayers + EmbersPerFire; // 1 coal glow + 5 flame tongues + up to 18 embers
        // Lane B161: extra vertex headroom for wide multi-plume FireWalls (still fits UInt16 indices comfortably).
        private const int MaxVertices = 8192;
        private const int MaxIndices = MaxVertices / 4 * 6;
        private const int MaxSmokeVertices = 2048;
        private const int MaxSmokeIndices = MaxSmokeVertices / 4 * 6;
        private const MeshUpdateFlags Quiet = MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontRecalculateBounds
            | MeshUpdateFlags.DontNotifyMeshUsers | MeshUpdateFlags.DontResetBoneBounds;

        private struct Vertex
        {
            public Vector3 Pos;
            public Vector4 A;
            public Vector4 B;
            public Vector4 C;
            // lane B136: (tint r, g, b, amount): the game fire's measured hue, 0 amount for the ramp's orange
            public Vector4 D;
        }

        private static readonly int TimeId = Shader.PropertyToID("_FireTime");
        private static readonly int GammaId = Shader.PropertyToID("_FireGamma");
        private static readonly int SceneDepthId = Shader.PropertyToID("_FireSceneDepth");
        private static readonly int LightPosRadiusId = Shader.PropertyToID("_FireLightPosRadius");
        private static readonly int LightColorPowerId = Shader.PropertyToID("_FireLightColorPower");
        private static readonly int LightSeedId = Shader.PropertyToID("_FireLightSeed");
        private static readonly int LightReachId = Shader.PropertyToID("_FireLightReach");

        private static readonly Vector4 WarmLightColor = new Vector4(0.92f, 0.42f, 0.09f, 1f);

        /// <summary>
        /// The firelight's falloff radius: the light fades from the fire to nothing at this distance (unchanged).
        /// </summary>
        internal const float CampfireLightRadius = 56f;
        /// <summary>
        /// Lane B65: how far the light pass reaches. The pass is a cube twice this wide, and every pixel it covers
        /// loads the depth and rebuilds its position. At the old reach (the falloff radius, 56) the camera, about 22
        /// units from the campfire, sat inside the cube and the pass covered the whole screen (GPU +0.557 ms with the
        /// flames). The pass now stops at <see cref="CampfireLightReach"/>, fading out over its last fifth; inside
        /// that the light is what it was, and beyond it the falloff left little (at 30 of 56: a tenth of the fire's
        /// light).
        /// </summary>
        internal const float CampfireLightReach = 30f;
        /// <summary>A detected fire's reach: at most this (lane B65; its falloff radius was up to 56 too).</summary>
        internal const float DetectedLightReachMax = 24f;
        /// <summary>Bench only (lane B65): the reach the campfire's light pass uses instead, 0 for the default.</summary>
        internal static float BenchLightReach = BuildFlavor.IsDev ? GameSettings.Int("fire-light-reach", 0) : 0f;

        private readonly Vertex[] _vertices = new Vertex[MaxVertices];
        private readonly ushort[] _indices = new ushort[MaxIndices];
        private readonly Vertex[] _smokeVertices = new Vertex[MaxSmokeVertices];
        private readonly ushort[] _smokeIndices = new ushort[MaxSmokeIndices];
        private readonly FireSource[] _sources = new FireSource[MaxFires];
        private readonly Matrix4x4[] _lightMatrices = new Matrix4x4[MaxFires];
        private readonly MaterialPropertyBlock[] _lightBlocks = new MaterialPropertyBlock[MaxFires];
        private readonly List<FireSource> _extraFires = new List<FireSource>(FireDetector.MaxDetected);
        // Lane B161: battle weapon/gear fires refreshed every rendered frame from interpolated weapon Transforms.
        private readonly FireSource[] _weaponFires = new FireSource[WeaponFireTracker.MaxWeaponSources];
        private int _weaponFireCount;
        internal Action? RefreshWeaponFires;
        /// <summary>Lane B253: this frame's fire-clock step (game time; 0 while paused), for the blade sheet's trail.</summary>
        internal float FrameDt { get; private set; }
        internal int ActiveWeaponFires => _weaponFireCount;

        /// <summary>Lane B97: consecutive captures without an effect's draws before its anchored flame is dropped.</summary>
        internal const int MissCapturesToDrop = 3;

        private struct TrackedFire
        {
            public string? Id;
            public FireAnchor Anchor;
            public FireSource Template;
            public int MissedCaptures;
            public bool SeenThisCapture;
            public bool Active;
        }

        private readonly TrackedFire[] _tracked = new TrackedFire[FireDetector.MaxDetected];
        /// <summary>
        /// Lane B110: room-lifetime parked anchors for fires that temporarily vanished from the capture (e.g. culled
        /// during a game-camera pan/cut or brief particle cycle). Cleared on room change, teardown, or cap eviction so
        /// returning fires resume their exact locked base with zero re-settle wobble and zero duplicate card set-ups.
        /// </summary>
        private readonly Dictionary<string, FireAnchor> _parkedAnchors = new Dictionary<string, FireAnchor>(FireDetector.MaxDetected, StringComparer.Ordinal);
        private int _trackedCount;
        private EffectDrawView? _cachedDraw;
        private Func<int, string?>? _cachedIdOf;
        private int _lastCampfireRevision = -1;

        private readonly LightPass _lightPass;
        private readonly FlamePass _flamePass;
        private readonly Action<ScriptableRenderContext, Camera> _enqueue;

        private Shader? _shader;
        private Mesh? _mesh;
        private Mesh? _smokeMesh;
        private Mesh? _cubeMesh;
        private Material? _material;
        private Camera? _camera;
        private UniversalAdditionalCameraData? _cameraData;

        private bool _hooked;
        private bool _disposed;
        private bool _campfireActive;
        private FireAnchor _campfireAnchor;
        private FireSource _campfire;
        // Review (B131): the campfire's look settles like a catalogued fire's (median of its first captures, then locked),
        // so its strength, alpha and ember count don't step with every capture's particle count.
        private readonly FireRuntime.MeasuredSlot _campfireLookSlot = new FireRuntime.MeasuredSlot();
        private readonly float[] _campfireLookScratch = new float[FireRuntime.MeasuredSettleSamples];
        private FireLookMetrics _campfireLook;
        private bool _hasCampfireLook;
        private int _sourceCount;
        private Vector4 _tint;
        private int _vertexCount;
        private int _indexCount;
        private int _smokeVertexCount;
        private int _smokeIndexCount;
        private int _started;
        private double _clock;

        internal enum CensusHideMode : byte { None, Flames, All }
        /// <summary>
        /// Lane B136, census only: the game's fire cards stay hidden and the Remastered flames and smoke
        /// (<see cref="CensusHideMode.Flames"/>), or those and their light too (<see cref="CensusHideMode.All"/>),
        /// are not drawn, so a screenshot shows the room with no fire: the census's backgrounds.
        /// </summary>
        internal static CensusHideMode CensusHide;

        internal int ActiveFires => _sourceCount;
        internal int Vertices => _vertexCount;
        internal int Indices => _indexCount;
        internal int SmokeVertices => _smokeVertexCount;
        internal int SmokeIndices => _smokeIndexCount;
        internal long FlamePassFrames { get; private set; }
        internal long LightPassFrames { get; private set; }
        internal double Clock => _clock;
        internal bool TryGetCampfire(out Vector3 basePos)
        {
            basePos = _campfire.Base;
            return _campfireActive;
        }
        internal bool TryGetCampfireLook(out FireLookMetrics look)
        {
            look = _campfireLook;
            return _hasCampfireLook;
        }
        internal int CopyActiveSources(FireSource[] dest)
        {
            int n = Math.Min(_sourceCount, dest.Length);
            Array.Copy(_sources, dest, n);
            return n;
        }
        public override int Started => _started;
        public override int Showing => _sourceCount;
        public override string Describe() => $"{_sourceCount} fire(s) base={_campfire.Base} r={_campfire.Radius:F2} h={_campfire.Height:F2}, {_vertexCount} verts, flame passes {FlamePassFrames}, light passes {LightPassFrames}";

        internal FireReplacement()
        {
            _lightPass = new LightPass(this);
            _flamePass = new FlamePass(this);
            _enqueue = Enqueue;
            for (int i = 0; i < MaxFires; i++) _lightBlocks[i] = new MaterialPropertyBlock();
        }

        internal void ClearExtraFires()
        {
            _extraFires.Clear();
            _parkedAnchors.Clear();
            _trackedCount = 0;
            for (int i = 0; i < _tracked.Length; i++)
            {
                _tracked[i].Active = false;
                _tracked[i].Id = null;
                _tracked[i].Anchor.Reset();
                _tracked[i].MissedCaptures = 0;
                _tracked[i].SeenThisCapture = false;
            }
        }

        /// <summary>
        /// Stops drawing extra fires without wiping their settled room anchors (used when toggling Classic/Remastered
        /// via F7 in the same room so toggling back restores the exact locked bases even on a held update).
        /// Primes parked slots to expire on the first miss upon resume so fires that went out during Classic do not
        /// reappear as ghost flames.
        /// </summary>
        internal void SuspendExtraFires()
        {
            _extraFires.Clear();
            _weaponFireCount = 0;
            for (int i = 0; i < _tracked.Length; i++)
                if (_tracked[i].Active) _tracked[i].MissedCaptures = MissCapturesToDrop - 1;
            _sourceCount = 0;
            _vertexCount = _indexCount = 0;
            _smokeVertexCount = _smokeIndexCount = 0;
        }

        /// <summary>Wipes every settled room anchor (campfire, extra fires, and weapon fires) on room change or teardown.</summary>
        internal void ResetAnchors()
        {
            _campfireActive = false;
            _campfireAnchor.Reset();
            _lastCampfireRevision = -1;
            _hasCampfireLook = false;
            _campfireLook = default;
            _campfireLookSlot.Reset();
            _weaponFireCount = 0;
            ClearExtraFires();
            _sourceCount = 0;
            _vertexCount = _indexCount = 0;
            _smokeVertexCount = _smokeIndexCount = 0;
        }

        /// <summary>Lane B161: replaces the active battle weapon fire sources for the current rendered frame.</summary>
        internal void UpdateWeaponFires(FireSource[] sources, int count)
        {
            int n = Math.Min(Math.Max(count, 0), _weaponFires.Length);
            for (int i = 0; i < n; i++) _weaponFires[i] = sources[i];
            _weaponFireCount = n;
        }

        /// <summary>Whether <paramref name="id"/> currently has a tracked anchor slot in this room.</summary>
        internal bool HasTracked(string id)
        {
            for (int i = 0; i < _tracked.Length; i++)
                if (_tracked[i].Active && string.Equals(_tracked[i].Id, id, StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>Lane B110: whether <paramref name="id"/> has a settled anchor parked for this room visit.</summary>
        internal bool HasParked(string id) => _parkedAnchors.ContainsKey(id);

        /// <summary>Lane B110: removes a parked anchor when its hidden card is released (e.g. non-fire draws appeared).</summary>
        internal void ForgetParked(string id) => _parkedAnchors.Remove(id);

        internal void SetExtraFires(List<FireSource> extras)
        {
            ClearExtraFires();
            int n = Math.Min(extras.Count, FireDetector.MaxDetected);
            for (int i = 0; i < n; i++) _extraFires.Add(extras[i]);
        }

        /// <summary>
        /// Lane B110 (addendum 4): sets active catalogued fires 1-for-1 directly from each live game fire's
        /// <c>g_FpData</c>/<c>g_FpDisp</c> transform. Stationary fires sit at their exact constant game position
        /// (zero bobbing or re-settle lag), attached fires move frame-for-frame with their display matrix, and
        /// inactive/hidden fires stop drawing immediately.
        /// </summary>
        internal void UpdateCataloguedFires(List<string> ids, List<FireSource> sources)
        {
            int count = Math.Min(Math.Min(ids.Count, sources.Count), _tracked.Length);
            _extraFires.Clear();
            _parkedAnchors.Clear();
            for (int i = 0; i < count; i++)
            {
                _tracked[i].Id = ids[i];
                _tracked[i].Template = sources[i];
                _tracked[i].Anchor.Reset();
                _tracked[i].Active = true;
                _tracked[i].SeenThisCapture = true;
                _tracked[i].MissedCaptures = 0;
                _extraFires.Add(sources[i]);
            }
            for (int i = count; i < _tracked.Length; i++)
            {
                _tracked[i].Active = false;
                _tracked[i].Id = null;
                _tracked[i].Anchor.Reset();
                _tracked[i].MissedCaptures = 0;
                _tracked[i].SeenThisCapture = false;
            }
            _trackedCount = 0; // direct source mode: SyncTrackedToExtraFires must not overwrite _extraFires
        }

        /// <summary>
        /// Lane B97: feeds the latest capture's detected fires into per-id <see cref="FireAnchor"/> slots so fixed
        /// torches/braziers hold still across game speeds while genuinely moving emitters follow smoothly.
        /// Expires stale slots before inserting new fires (evicting the stalest unseen slot if full) so a newly
        /// detected fire whose classic card is about to be hidden always gets an active slot.
        /// </summary>
        internal void UpdateExtraFires(List<string> ids, List<FireObservation> observations, List<FireSource> templates)
        {
            for (int i = 0; i < _tracked.Length; i++)
                if (_tracked[i].Active) _tracked[i].SeenThisCapture = false;

            int count = Math.Min(Math.Min(ids.Count, FireDetector.MaxDetected), Math.Min(observations.Count, templates.Count));
            ulong matchedMask = 0UL;

            // Pass 1: match already-tracked fires.
            for (int i = 0; i < count; i++)
            {
                string id = ids[i];
                for (int s = 0; s < _tracked.Length; s++)
                {
                    if (_tracked[s].Active && string.Equals(_tracked[s].Id, id, StringComparison.Ordinal))
                    {
                        _tracked[s].Anchor.Observe(observations[i]);
                        _tracked[s].Template = templates[i];
                        _tracked[s].SeenThisCapture = true;
                        _tracked[s].MissedCaptures = 0;
                        matchedMask |= 1UL << i;
                        break;
                    }
                }
            }

            // Pass 2: expire unseen slots that reached MissCapturesToDrop before inserting newcomers.
            // Park the settled anchor for the rest of this room visit so camera pans/cuts do not re-settle or churn.
            for (int s = 0; s < _tracked.Length; s++)
            {
                if (!_tracked[s].Active || _tracked[s].SeenThisCapture) continue;
                _tracked[s].MissedCaptures++;
                if (_tracked[s].MissedCaptures >= MissCapturesToDrop)
                {
                    if (!FireDetector.LegacyDetection && _tracked[s].Id is { } expiredId && _tracked[s].Anchor.IsInitialized)
                        _parkedAnchors[expiredId] = _tracked[s].Anchor;
                    _tracked[s].Active = false;
                    _tracked[s].Id = null;
                    _tracked[s].Anchor.Reset();
                    _tracked[s].MissedCaptures = 0;
                }
            }

            // Pass 3: insert unmatched newcomers into free slots (or evict the stalest unseen slot if full).
            int slotLimit = FireDetector.LegacyDetection ? Math.Min(16, _tracked.Length) : _tracked.Length;
            for (int i = 0; i < count; i++)
            {
                if ((matchedMask & (1UL << i)) != 0UL) continue;
                int slot = -1;
                for (int s = 0; s < slotLimit; s++)
                {
                    if (!_tracked[s].Active) { slot = s; break; }
                }
                if (slot < 0)
                {
                    int worstMiss = -1;
                    for (int s = 0; s < slotLimit; s++)
                    {
                        if (_tracked[s].Active && !_tracked[s].SeenThisCapture && _tracked[s].MissedCaptures > worstMiss)
                        {
                            worstMiss = _tracked[s].MissedCaptures;
                            slot = s;
                        }
                    }
                    // Cap eviction: never park an evicted slot so its classic card is restored immediately.
                    if (slot >= 0 && _tracked[slot].Id is { } evictedId)
                        _parkedAnchors.Remove(evictedId);
                }
                if (slot < 0) continue;

                string newId = ids[i];
                _tracked[slot].Id = newId;
                _tracked[slot].Template = templates[i];
                if (!FireDetector.LegacyDetection && _parkedAnchors.TryGetValue(newId, out FireAnchor parked))
                {
                    _parkedAnchors.Remove(newId);
                    _tracked[slot].Anchor = parked;
                }
                else
                {
                    _tracked[slot].Anchor.Reset();
                }
                _tracked[slot].Anchor.Observe(observations[i]);
                _tracked[slot].Active = true;
                _tracked[slot].SeenThisCapture = true;
                _tracked[slot].MissedCaptures = 0;
            }

            _trackedCount = 0;
            for (int s = 0; s < _tracked.Length; s++)
                if (_tracked[s].Active) _trackedCount++;

            SyncTrackedToExtraFires(0f);
        }

        private void SyncTrackedToExtraFires(float dt)
        {
            _extraFires.Clear();
            for (int i = 0; i < _tracked.Length; i++)
            {
                if (!_tracked[i].Active) continue;
                if (dt > 0f) _tracked[i].Anchor.Step(dt);
                ref var anchor = ref _tracked[i].Anchor;
                var src = _tracked[i].Template;
                src.Base = anchor.Base;
                src.Radius = anchor.Radius;
                src.Height = anchor.Height;
                src.LightRadius = FireDetector.LightRadiusFor(anchor.Radius);
                src.LightReach = FireDetector.LightReachFor(anchor.Radius);
                _extraFires.Add(src);
            }
        }

        public override void OnStart(string id, in EffectContext c)
        {
            if (id != CampfireKey) return;
            _campfireActive = true;
            _started++;
            UpdateCampfireBounds(c.Anchor, 0f);
        }

        public override void OnStop(string id, in EffectContext c)
        {
            if (id != CampfireKey) return;
            _campfireActive = false;
        }

        public override void Tick(string id, in EffectContext c)
        {
            if (id == CampfireKey)
            {
                _campfireActive = true;
                UpdateCampfireBounds(c.Anchor, c.Dt);
            }
            if (id != null && id != CampfireKey) return;

            _clock += c.Dt;
            FrameDt = c.Dt;

            if (!FireLook.On)
            {
                RefreshWeaponFires?.Invoke();
                _sourceCount = 0;
                _vertexCount = _indexCount = 0;
                _smokeVertexCount = _smokeIndexCount = 0;
                return;
            }

            if (_trackedCount > 0) SyncTrackedToExtraFires(c.Dt);
            if (RefreshWeaponFires != null) RefreshWeaponFires();
            else if (!FireLook.WeaponFireOn) _weaponFireCount = 0;

            _sourceCount = 0;
            if (_campfireActive) _sources[_sourceCount++] = _campfire;
            for (int i = 0; i < _extraFires.Count && _sourceCount < MaxFires; i++)
                _sources[_sourceCount++] = _extraFires[i];
            for (int i = 0; i < _weaponFireCount && _sourceCount < MaxFires; i++)
                _sources[_sourceCount++] = _weaponFires[i];

            _vertexCount = _indexCount = 0;
            _smokeVertexCount = _smokeIndexCount = 0;
            if (_sourceCount == 0 || c.Camera == null) return;
            if (!EnsureResources()) return;
            Build(c.Camera, c.Gamma);
        }

        /// <summary>Direct build entry point for EditMode verification (zero-alloc mesh generation check).</summary>
        internal void BuildForTest(FireSource source, Camera camera, float dt, bool gamma)
        {
            _clock += dt;
            _sources[0] = source;
            _sourceCount = 1;
            _vertexCount = _indexCount = 0;
            _smokeVertexCount = _smokeIndexCount = 0;
            if (!EnsureResources()) return;
            Build(camera, gamma);
        }

        private Func<int, string?> GetIdOf(EffectDrawView draw)
        {
            if (!ReferenceEquals(_cachedDraw, draw) || _cachedIdOf == null)
            {
                _cachedDraw = draw;
                _cachedIdOf = draw.IdOf;
            }
            return _cachedIdOf;
        }

        private void UpdateCampfireBounds(in Matrix4x4 anchor, float dt)
        {
            var draw = EffectsRuntime.Instance?.Draw;
            if (draw != null)
            {
                if (!_campfireAnchor.IsInitialized || draw.Revision != _lastCampfireRevision)
                {
                    if (FireDetector.MeasureEffect(draw.Capture, GetIdOf(draw), CampfireKey, out FireObservation obs))
                    {
                        _lastCampfireRevision = draw.Revision;
                        _campfireAnchor.Observe(obs, latchBottom: false);
                        if (obs.HasLook) ObserveCampfireLook(in obs.Look);
                    }
                }
            }
            if (!_campfireAnchor.IsInitialized)
            {
                Vector3 centre = anchor.GetColumn(3);
                Vector3 basePos = centre;
                basePos.y -= 2.0f;
                const float r = 2.5f;
                const float h = 5.8f;
                var fallback = new FireObservation
                {
                    Base = basePos,
                    MinY = basePos.y - h * 0.08f,
                    CenterY = centre.y,
                    BaseOffsetY = h * 0.08f,
                    Radius = r,
                    Height = h
                };
                _campfireAnchor.Observe(fallback, latchBottom: false);
            }

            _campfireAnchor.Step(dt);

            _campfire = new FireSource
            {
                Base = _campfireAnchor.Base,
                Radius = _campfireAnchor.Radius,
                Height = _campfireAnchor.Height,
                LightRadius = CampfireLightRadius,
                LightReach = CampfireLightReach,
                Seed = 0x5A4E4B44u
            };
            var campStyle = FireCatalogue.RecipeOf(FireType.HeroCampfire);
            if (_hasCampfireLook)
                FireCatalogue.ApplyStrengthRule(ref _campfire, in _campfireLook, in campStyle);
            else
                FireCatalogue.ApplyStrengthRule(ref _campfire, in FireCatalogue.UnmeasuredFallbackLook, in campStyle);
        }

        /// <summary>
        /// Review (B131): adds one capture's campfire look until it settles (<see cref="FireRuntime.MeasuredSettleSamples"/>
        /// captures, median of the latest window), then keeps it for the visit. Returns whether the sample was taken.
        /// </summary>
        internal bool ObserveCampfireLook(in FireLookMetrics look)
        {
            if (_campfireLookSlot.SampleCount >= FireRuntime.MeasuredSettleSamples) return false;
            _campfireLookSlot.Add(new FireMeasuredSize { Look = look, HasLook = true }, _campfireLookScratch);
            _campfireLook = _campfireLookSlot.Current.Look;
            _hasCampfireLook = true;
            return true;
        }

        private bool EnsureResources()
        {
            if (_disposed) return false;
            if (_shader == null) _shader = Resources.Load<Shader>("FfxuRemasterFire");
            if (_shader == null) return false;

            if (_mesh == null)
            {
                _mesh = new Mesh { name = "FFXU Remaster Fire", hideFlags = HideFlags.HideAndDontSave };
                _mesh.MarkDynamic();
                _mesh.SetVertexBufferParams(MaxVertices,
                    new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
                    new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 4),
                    new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.Float32, 4),
                    new VertexAttributeDescriptor(VertexAttribute.TexCoord2, VertexAttributeFormat.Float32, 4),
                    new VertexAttributeDescriptor(VertexAttribute.TexCoord3, VertexAttributeFormat.Float32, 4));
                _mesh.SetIndexBufferParams(MaxIndices, IndexFormat.UInt16);
                _mesh.subMeshCount = 1;
                _mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);
            }
            if (_smokeMesh == null)
            {
                _smokeMesh = new Mesh { name = "FFXU Remaster Fire Smoke", hideFlags = HideFlags.HideAndDontSave };
                _smokeMesh.MarkDynamic();
                _smokeMesh.SetVertexBufferParams(MaxSmokeVertices,
                    new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
                    new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 4),
                    new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.Float32, 4),
                    new VertexAttributeDescriptor(VertexAttribute.TexCoord2, VertexAttributeFormat.Float32, 4),
                    new VertexAttributeDescriptor(VertexAttribute.TexCoord3, VertexAttributeFormat.Float32, 4));
                _smokeMesh.SetIndexBufferParams(MaxSmokeIndices, IndexFormat.UInt16);
                _smokeMesh.subMeshCount = 1;
                _smokeMesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);
            }
            if (_cubeMesh == null) _cubeMesh = MakeUnitCube();
            if (_material == null) _material = new Material(_shader) { name = "FFXU Remaster Fire", hideFlags = HideFlags.HideAndDontSave };
            if (!_hooked && Application.isPlaying)
            {
                _hooked = true;
                RenderPipelineManager.beginCameraRendering += _enqueue;
            }
            return true;
        }

        private void Build(Camera camera, bool gamma)
        {
            var eye = camera.transform;
            Vector3 right = eye.right;
            Vector3 up = eye.up;
            // Upright billboard horizontal axis: keeps flame tongues rising vertically along world +Y.
            Vector3 flatRight = Vector3.Cross(Vector3.up, eye.forward);
            if (flatRight.sqrMagnitude < 1e-6f) flatRight = right;
            else flatRight.Normalize();
            Vector3 flatForward = Vector3.Cross(flatRight, Vector3.up).normalized;

            float t = (float)(_clock % 10000.0);
            float brightnessScale = FireLook.BrightnessScale;
            float warmthScale = FireLook.WarmthScale;

            for (int f = 0; f < _sourceCount; f++)
            {
                ref var s = ref _sources[f];
                float seedF = (s.Seed & 0xFFFFu) / 65535f;
                float alpha = s.HasLookStyle ? Mathf.Clamp01(s.Alpha) : 1.0f;
                float effIntensity = s.Intensity * brightnessScale;
                float tempScale = Mathf.Clamp((s.HasLookStyle ? Mathf.Clamp(s.TempScale, 0.35f, 1.0f) : 1.0f) * warmthScale, 0.35f, 1.0f);
                float smokeShare = s.HasLookStyle ? Mathf.Clamp(s.SmokeShare, 0f, 0.65f) : 0f;
                float flickerAmp = s.HasLookStyle ? Mathf.Clamp(s.FlickerAmp, 0.04f, 0.28f) : 0.10f;
                float flameTaper = s.HasLookStyle ? Mathf.Clamp(s.FlameTaper, 0.2f, 0.95f) : 0.58f;
                float turbulence = s.HasLookStyle ? Mathf.Clamp(s.Turbulence, 0.25f, 1.35f) : 1.0f;
                int emberCount = s.HasLookStyle ? Mathf.Clamp(s.EmberCount, 0, EmbersPerFire) : EmbersPerFire;
                float emberScale = s.HasLookStyle ? Mathf.Clamp(s.EmberScale, 0f, 1.5f) : 1.0f;
                Vector4 cStyle = new Vector4(flickerAmp, flameTaper, turbulence, alpha);
                _tint = s.HasLookStyle && s.TintAmount > 0f
                    ? new Vector4(s.TintR, s.TintG, s.TintB, Mathf.Clamp01(s.TintAmount))
                    : default;

                int plumes = s.PlumeCount > 1 ? Mathf.Clamp(s.PlumeCount, 2, FireCatalogue.MaxWallPlumes) : 1;
                if (s.BladeSheet)
                {
                    BuildBladeSheet(in s, seedF, effIntensity, alpha, tempScale, flickerAmp, emberCount, emberScale, cStyle,
                        right, up, flatRight, eye.forward, t);
                }
                else if (plumes > 1)
                {
                    BuildWideFire(in s, seedF, effIntensity, alpha, tempScale, smokeShare, emberCount, emberScale, cStyle,
                        right, up, flatRight, flatForward, t, plumes);
                }
                else
                {
                    // 0. Optional soft alpha-blended smoke wisps for smoky/faint-wisp Classic fires (Pass 2, drawn before flames).
                    if (smokeShare >= 0.05f)
                    {
                        float smokeAlpha = Mathf.Clamp(smokeShare * 0.65f, 0.06f, 0.42f);
                        float warmTint = Mathf.Clamp01(effIntensity * alpha * 0.85f);
                        for (int sm = 0; sm < SmokeLayers; sm++)
                        {
                            float sAng = seedF * 6.2832f + sm * 3.1416f + 0.7f;
                            float sRad = s.Radius * 0.22f;
                            Vector3 sOff = flatRight * (Mathf.Cos(sAng) * sRad)
                                         + flatForward * (Mathf.Sin(sAng) * sRad)
                                         + Vector3.up * (s.Height * (0.12f + 0.14f * sm));
                            float sWidth = s.Radius * (1.28f + 0.24f * sm);
                            float sHeight = s.Height * (1.22f + 0.22f * sm);
                            float sSpeed = 0.75f + 0.30f * Hash01(s.Seed, (uint)sm, 21);
                            AddSmokeBaseQuad(s.Base + sOff, flatRight, Vector3.up, sWidth, sHeight,
                                new Vector4(0, 0, seedF + sm * 0.413f, 3f),
                                new Vector4(smokeAlpha, sSpeed, warmTint, 1f),
                                cStyle);
                        }
                    }

                    // 1. Warm coal-bed glow nestled at the base of the fire.
                    Vector3 coalCenter = s.Base + Vector3.up * (s.Height * 0.10f);
                    AddCenteredQuad(coalCenter, right, up, s.Radius * 1.25f, s.Radius * 0.88f,
                        new Vector4(0, 0, seedF, 2f),
                        new Vector4(0.28f * effIntensity * alpha, 1f, 0f, tempScale),
                        cStyle);

                    // 2. Overlapping volumetric flame sheets staggered around the pit (3 when smoky, 5 when clean).
                    int layers = smokeShare >= 0.10f ? SmokyFlameLayers : FlameLayers;
                    float layerGainBase = effIntensity * alpha * 1.45f;
                    float outerWeight = layers > 1 ? 0.66f / (layers - 1) : 0f;
                    for (int l = 0; l < layers; l++)
                    {
                        float layerNorm = layers > 1 ? l / (float)(layers - 1) : 0f;
                        float ang = seedF * 6.2832f + l * (6.2832f / layers);
                        float radial = l == 0 ? 0f : s.Radius * (0.16f + 0.18f * (l & 1));
                        Vector3 offset = flatRight * (Mathf.Cos(ang) * radial)
                                       + flatForward * (Mathf.Sin(ang) * radial)
                                       + Vector3.up * (-s.Height * 0.04f + l * s.Height * 0.02f);

                        float width = s.Radius * (l == 0 ? 1.10f : (0.76f + 0.32f * Hash01(s.Seed, (uint)l, 1)));
                        float height = s.Height * (l == 0 ? 1.12f : (0.80f + 0.40f * Hash01(s.Seed, (uint)l, 2)));
                        float speed = 0.85f + 0.40f * Hash01(s.Seed, (uint)l, 3);
                        float layerSeed = seedF + l * 0.317f;
                        float layerIntensity = layerGainBase * (l == 0 ? 0.34f : outerWeight);

                        AddBaseQuad(s.Base + offset, flatRight, Vector3.up, width, height,
                            new Vector4(0, 0, layerSeed, 0f),
                            new Vector4(layerIntensity, speed, layerNorm, tempScale),
                            cStyle);
                    }

                    // 3. Rising sparks/embers scaled by measured strength and archetype ember style.
                    float minEmberSize = s.IsWeaponFire ? 0.05f : 0.14f;
                    float maxEmberSize = s.IsWeaponFire ? 0.22f : 0.52f;
                    for (int e = 0; e < emberCount; e++)
                    {
                        float r0 = Hash01(s.Seed, (uint)e, 10);
                        float r1 = Hash01(s.Seed, (uint)e, 11);
                        float r2 = Hash01(s.Seed, (uint)e, 12);
                        float r3 = Hash01(s.Seed, (uint)e, 13);
                        float life = (s.IsWeaponFire ? 0.85f : 1.6f) + (s.IsWeaponFire ? 0.95f : 2.2f) * r0;
                        float phase = ((t / life) + r1) % 1.0f;
                        if (phase < 0f) phase += 1f;

                        float swirl = r2 * 6.2832f + phase * (2.6f + 2.4f * r3) * ((e & 1) == 0 ? 1f : -1f);
                        float spread = s.Radius * (0.25f + 0.75f * r3) * (0.55f + 0.95f * phase);
                        float rise = s.Height * (0.15f + (1.55f + 0.85f * r0) * phase);
                        Vector3 pos = s.Base
                                    + flatRight * (Mathf.Cos(swirl) * spread)
                                    + flatForward * (Mathf.Sin(swirl) * spread)
                                    + Vector3.up * rise;

                        float fadeIn = Mathf.Clamp01(phase * 6f);
                        float fadeOut = Mathf.Clamp01((1f - phase) * 2.5f);
                        float size = Mathf.Clamp(s.Radius * (0.045f + 0.045f * r2) * emberScale, minEmberSize, maxEmberSize) * (0.65f + 0.35f * fadeOut);
                        float temp = 1f - phase * 0.85f;

                        AddCenteredQuad(pos, right, up, size, size,
                            new Vector4(0, 0, r1 + r2, 1f),
                            new Vector4(0.90f * effIntensity * alpha * fadeIn * fadeOut, 1f, temp, tempScale),
                            cStyle);
                    }
                }

                // 4. Warm local firelight volume matrix + property block.
                Vector3 lightCenter = s.Base + Vector3.up * (s.Height * 0.38f);
                float lightRadius = s.LightRadius;
                float reach = s.LightReach > 0f ? Mathf.Min(s.LightReach, lightRadius) : lightRadius;
                if (BenchLightReach > 0f && f == 0 && _campfireActive) reach = Mathf.Min(BenchLightReach, lightRadius);
                float diam = reach * 2f;
                _lightMatrices[f] = Matrix4x4.TRS(lightCenter, Quaternion.identity, new Vector3(diam, diam, diam));
                var block = _lightBlocks[f];
                block.SetVector(LightPosRadiusId, new Vector4(lightCenter.x, lightCenter.y, lightCenter.z, lightRadius));
                block.SetVector(LightColorPowerId, new Vector4(WarmLightColor.x, WarmLightColor.y, WarmLightColor.z, s.LightPower));
                block.SetFloat(LightReachId, reach);
                block.SetFloat(LightSeedId, seedF * 31.4f);
            }

            _mesh!.SetVertexBufferData(_vertices, 0, 0, _vertexCount, 0, Quiet);
            _mesh.SetIndexBufferData(_indices, 0, 0, _indexCount, Quiet);
            _mesh.SetSubMesh(0, new SubMeshDescriptor(0, _indexCount) { firstVertex = 0, vertexCount = _vertexCount }, Quiet);
            if (_smokeIndexCount > 0 && _smokeMesh != null)
            {
                _smokeMesh.SetVertexBufferData(_smokeVertices, 0, 0, _smokeVertexCount, 0, Quiet);
                _smokeMesh.SetIndexBufferData(_smokeIndices, 0, 0, _smokeIndexCount, Quiet);
                _smokeMesh.SetSubMesh(0, new SubMeshDescriptor(0, _smokeIndexCount) { firstVertex = 0, vertexCount = _smokeVertexCount }, Quiet);
            }
            _material!.SetFloat(TimeId, t);
            _material.SetFloat(GammaId, gamma ? 1f : 0f);
        }

        /// <summary>
        /// Lane B253: a burning blade as one sheet of fire (shader kinds 3 and 4): two quads in the camera-facing
        /// plane, each laid along the blade from grip to tip and as tall as its flames, an outer sheet and a smaller
        /// hotter inner one. The shader raises tongues from every point of the edge, so the run reads as one fire,
        /// not separate cones. The tops lean by <see cref="FireSource.Lean"/> (the swing's trail). Embers rise from
        /// points along the run.
        /// </summary>
        private void BuildBladeSheet(in FireSource s, float seedF, float effIntensity, float alpha, float tempScale,
            float flickerAmp, int emberCount, float emberScale, Vector4 cStyle,
            Vector3 right, Vector3 up, Vector3 flatRight, Vector3 forward, float t)
        {
            // the plane: x level across the view, y world up as seen from the camera
            Vector3 ex = flatRight;
            Vector3 ey = Vector3.Cross(forward, flatRight);
            if (ey.sqrMagnitude < 1e-6f) ey = up; else ey.Normalize();
            var e = new Vector2(Vector3.Dot(s.BladeHalf, ex), Vector3.Dot(s.BladeHalf, ey));
            if (e.y < 0f) e = -e; // grip and tip swap freely: the sheet is the same either way
            float len = e.magnitude;
            Vector2 bdir = len > 1e-4f ? e / len : new Vector2(1f, 0f);
            if (len < 1e-4f) e = Vector2.zero;
            Vector2 n = new Vector2(-bdir.y, bdir.x);
            if (n.y < 0f) n = -n;
            // as the shader's rise: up, tilted off a steep blade
            Vector2 rb = new Vector2(bdir.y, Mathf.Max(n.y, 0.35f)).normalized;
            float leanX = Vector3.Dot(s.Lean, ex);
            float leanReach = Mathf.Abs(leanX) * 1.7f;
            // as the shader's tongue width: a steep blade burns wider (B253 review round 2: the box widens with it, and
            // the shader fades to nothing inside this box, so no quad edge shows)
            float steepW = Mathf.Lerp(1.9f, 1f, Mathf.Clamp01(n.y));

            float gain = effIntensity * alpha * 0.5f;
            for (int layer = 0; layer < 2; layer++)
            {
                bool inner = layer == 1;
                float h = s.Height * (inner ? 0.62f : 1f);
                float w0 = s.Radius * (inner ? 0.6f : 1f);
                float w = w0 * steepW;
                float rise = h * 1.55f; // tallest tongue (1.12 of h) plus its wisps
                // an oriented box around the run and its rising flames, so no pixel outside the fire is shaded
                float a0 = -len - w * 2f - leanReach - Mathf.Max(0f, -rb.x) * rise;
                float a1 = len + w * 2f + leanReach + Mathf.Max(0f, rb.x) * rise;
                float n0 = -w * 1.6f - leanReach;
                float n1 = rb.y * rise + w * 2f + leanReach;
                var b = new Vector4(gain * (inner ? 0.85f : 1.05f), tempScale, e.x, e.y);
                var c = new Vector4(flickerAmp, h, w0, leanX);
                float kind = inner ? 4f : 3f;
                float seed = seedF + (inner ? 0.46f : 0f);
                AddSheetQuad(s.Base, ex, ey, bdir, n, a0, a1, n0, n1, seed, kind, b, c);
            }

            // embers rise from points along the run
            Vector3 axis = s.BladeHalf;
            for (int k = 0; k < emberCount; k++)
            {
                float r0 = Hash01(s.Seed, (uint)k, 10);
                float r1 = Hash01(s.Seed, (uint)k, 11);
                float r2 = Hash01(s.Seed, (uint)k, 12);
                float r3 = Hash01(s.Seed, (uint)k, 13);
                float life = 0.7f + 0.8f * r0;
                float phase = ((t / life) + r1) % 1.0f;
                if (phase < 0f) phase += 1f;
                float along = r3 * 2f - 1f;
                float rise = s.Height * (0.25f + (1.1f + 0.6f * r0) * phase);
                Vector3 pos = s.Base + axis * along + Vector3.up * rise + s.Lean * (phase * phase)
                    + flatRight * ((r2 - 0.5f) * s.Radius * 1.2f * phase);
                float fadeIn = Mathf.Clamp01(phase * 6f);
                float fadeOut = Mathf.Clamp01((1f - phase) * 2.5f);
                float size = Mathf.Clamp(s.Radius * (0.10f + 0.08f * r2) * emberScale, 0.04f, 0.16f) * (0.65f + 0.35f * fadeOut);
                AddCenteredQuad(pos, right, up, size, size,
                    new Vector4(0, 0, r1 + r2, 1f),
                    new Vector4(0.90f * effIntensity * alpha * fadeIn * fadeOut, 1f, 1f - phase * 0.85f, tempScale),
                    cStyle);
            }
        }

        /// <summary>Lane B253: one sheet quad, its corners given along the blade (a) and across it (n) in the plane.</summary>
        private void AddSheetQuad(Vector3 mid, Vector3 ex, Vector3 ey, Vector2 bdir, Vector2 n,
            float a0, float a1, float n0, float n1, float seed, float kind, Vector4 b, Vector4 c)
        {
            if (_vertexCount + 4 > MaxVertices || _indexCount + 6 > MaxIndices) return;
            int v = _vertexCount;
            SheetCorner(v + 0, mid, ex, ey, bdir * a0 + n * n0, seed, kind, b, c);
            SheetCorner(v + 1, mid, ex, ey, bdir * a1 + n * n0, seed, kind, b, c);
            SheetCorner(v + 2, mid, ex, ey, bdir * a1 + n * n1, seed, kind, b, c);
            SheetCorner(v + 3, mid, ex, ey, bdir * a0 + n * n1, seed, kind, b, c);
            EmitQuadIndices(v);
        }

        private void SheetCorner(int v, Vector3 mid, Vector3 ex, Vector3 ey, Vector2 p, float seed, float kind, Vector4 b, Vector4 c)
        {
            _vertices[v] = new Vertex { Pos = mid + ex * p.x + ey * p.y, A = new Vector4(p.x, p.y, seed, kind), B = b, C = c, D = _tint };
        }

        /// <summary>
        /// Lane B161: builds a wide multi-plume Remastered fire wall / fire pit spanning <c>s.SpanX</c> × <c>s.SpanZ</c>
        /// around <c>s.Base</c> so large scripted fires (Kilika Cloister pit &amp; doorways, giant wreckage infernos)
        /// keep their full physical width, height, and fiery presence instead of collapsing into a single brazier cone.
        /// </summary>
        private void BuildWideFire(in FireSource s, float seedF, float effIntensity, float alpha, float tempScale, float smokeShare,
            int emberCount, float emberScale, Vector4 cStyle,
            Vector3 right, Vector3 up, Vector3 flatRight, Vector3 flatForward, float t, int plumes)
        {
            float halfX = Mathf.Max(s.SpanX * 0.42f, s.Radius * 0.5f);
            float halfZ = Mathf.Max(s.SpanZ * 0.42f, s.Radius * 0.3f);
            int cols, rows;
            if (s.SpanX >= s.SpanZ * 1.4f)
            {
                rows = plumes >= 6 && s.SpanZ >= s.Radius * 1.8f ? 2 : 1;
                cols = Mathf.Max(1, (plumes + rows - 1) / rows);
            }
            else if (s.SpanZ >= s.SpanX * 1.4f)
            {
                cols = plumes >= 6 && s.SpanX >= s.Radius * 1.8f ? 2 : 1;
                rows = Mathf.Max(1, (plumes + cols - 1) / cols);
            }
            else
            {
                cols = Mathf.Max(2, Mathf.CeilToInt(Mathf.Sqrt(plumes)));
                rows = Mathf.Max(1, (plumes + cols - 1) / cols);
            }

            int layers = smokeShare >= 0.10f ? 2 : WallPlumeLayers;
            float layerGainBase = effIntensity * alpha * 2.05f;
            float outerWeight = layers > 1 ? 0.68f / (layers - 1) : 0f;
            float wallTemp = Mathf.Clamp(Mathf.Max(tempScale, 0.84f), 0.35f, 1.0f);
            Vector4 wallStyle = new Vector4(cStyle.x, Mathf.Clamp(cStyle.y + 0.08f, 0.2f, 0.95f), Mathf.Clamp(cStyle.z * 1.15f, 0.25f, 1.35f), cStyle.w);
            int emitted = 0;
            for (int r = 0; r < rows && emitted < plumes; r++)
            {
                float fz = rows > 1 ? (r / (float)(rows - 1)) * 2f - 1f : 0f;
                for (int c = 0; c < cols && emitted < plumes; c++, emitted++)
                {
                    float fx = cols > 1 ? (c / (float)(cols - 1)) * 2f - 1f : 0f;
                    uint pSeed = s.Seed ^ ((uint)(emitted + 1) * 2654435761u);
                    float jx = (Hash01(pSeed, 1, 1) - 0.5f) * (cols > 1 ? 0.34f / cols : 0.25f) * 2f;
                    float jz = (Hash01(pSeed, 2, 1) - 0.5f) * (rows > 1 ? 0.34f / rows : 0.25f) * 2f;
                    Vector3 pBase = s.Base + new Vector3((fx + jx) * halfX, 0f, (fz + jz) * halfZ);
                    float pSeedF = (pSeed & 0xFFFFu) / 65535f;
                    float hVar = 0.72f + 0.48f * Hash01(pSeed, 3, 2);
                    float wVar = 0.82f + 0.32f * Hash01(pSeed, 4, 2);
                    float pRad = s.Radius * wVar;
                    float pHeight = s.Height * hVar;

                    if (smokeShare >= 0.05f && (emitted & 1) == 0)
                    {
                        float smokeAlpha = Mathf.Clamp(smokeShare * 0.60f, 0.06f, 0.38f);
                        float warmTint = Mathf.Clamp01(effIntensity * alpha * 0.85f);
                        AddSmokeBaseQuad(pBase + Vector3.up * (pHeight * 0.14f), flatRight, Vector3.up,
                            pRad * 1.35f, pHeight * 1.20f,
                            new Vector4(0, 0, pSeedF + 0.413f, 3f),
                            new Vector4(smokeAlpha, 0.80f + 0.25f * Hash01(pSeed, 5, 21), warmTint, 1f),
                            wallStyle);
                    }

                    Vector3 coalCenter = pBase + Vector3.up * (pHeight * 0.08f);
                    AddCenteredQuad(coalCenter, right, up, pRad * 1.25f, pRad * 0.80f,
                        new Vector4(0, 0, pSeedF, 2f),
                        new Vector4(0.36f * effIntensity * alpha, 1f, 0f, wallTemp),
                        wallStyle);

                    for (int l = 0; l < layers; l++)
                    {
                        float layerNorm = layers > 1 ? l / (float)(layers - 1) : 0f;
                        float ang = pSeedF * 6.2832f + l * (6.2832f / layers);
                        float radial = l == 0 ? 0f : pRad * (0.20f + 0.18f * (l & 1));
                        Vector3 offset = flatRight * (Mathf.Cos(ang) * radial)
                                       + flatForward * (Mathf.Sin(ang) * radial)
                                       + Vector3.up * (-pHeight * 0.05f + l * pHeight * 0.02f);

                        float width = pRad * (l == 0 ? 1.12f : (0.78f + 0.30f * Hash01(pSeed, (uint)l, 1)));
                        float height = pHeight * (l == 0 ? 1.14f : (0.82f + 0.38f * Hash01(pSeed, (uint)l, 2)));
                        float speed = 0.85f + 0.48f * Hash01(pSeed, (uint)l, 3);
                        float layerSeed = pSeedF + l * 0.317f;
                        float layerIntensity = layerGainBase * (l == 0 ? 0.38f : outerWeight);

                        AddBaseQuad(pBase + offset, flatRight, Vector3.up, width, height,
                            new Vector4(0, 0, layerSeed, 0f),
                            new Vector4(layerIntensity, speed, layerNorm, wallTemp),
                            wallStyle);
                    }
                }
            }

            // Rising embers distributed across the entire wall/pit width.
            int wallEmbers = Mathf.Clamp(emberCount + plumes, 0, 28);
            for (int e = 0; e < wallEmbers; e++)
            {
                float r0 = Hash01(s.Seed, (uint)e, 10);
                float r1 = Hash01(s.Seed, (uint)e, 11);
                float r2 = Hash01(s.Seed, (uint)e, 12);
                float r3 = Hash01(s.Seed, (uint)e, 13);
                float life = 1.8f + 2.4f * r0;
                float phase = ((t / life) + r1) % 1.0f;
                if (phase < 0f) phase += 1f;

                float ex = (r2 * 2f - 1f) * halfX;
                float ez = (r3 * 2f - 1f) * halfZ;
                float swirl = r2 * 6.2832f + phase * (2.2f + 2.0f * r3) * ((e & 1) == 0 ? 1f : -1f);
                float sway = s.Radius * 0.35f * phase;
                float rise = s.Height * (0.10f + (1.35f + 0.70f * r0) * phase);
                Vector3 pos = s.Base + new Vector3(ex, rise, ez)
                            + flatRight * (Mathf.Cos(swirl) * sway)
                            + flatForward * (Mathf.Sin(swirl) * sway);

                float fadeIn = Mathf.Clamp01(phase * 6f);
                float fadeOut = Mathf.Clamp01((1f - phase) * 2.5f);
                float size = Mathf.Clamp(s.Radius * (0.035f + 0.035f * r2) * emberScale, 0.20f, 0.75f) * (0.65f + 0.35f * fadeOut);
                float temp = 1f - phase * 0.85f;

                AddCenteredQuad(pos, right, up, size, size,
                    new Vector4(0, 0, r1 + r2, 1f),
                    new Vector4(0.95f * effIntensity * alpha * fadeIn * fadeOut, 1f, temp, tempScale),
                    cStyle);
            }
        }

        private void AddBaseQuad(Vector3 baseCenter, Vector3 right, Vector3 up, float halfWidth, float height, Vector4 a, Vector4 b, Vector4 c)
        {
            if (_vertexCount + 4 > MaxVertices || _indexCount + 6 > MaxIndices) return;
            int v = _vertexCount;
            _vertices[v + 0] = new Vertex { Pos = baseCenter - right * halfWidth, A = new Vector4(-1f, 0f, a.z, a.w), B = b, C = c, D = _tint };
            _vertices[v + 1] = new Vertex { Pos = baseCenter + right * halfWidth, A = new Vector4(1f, 0f, a.z, a.w), B = b, C = c, D = _tint };
            _vertices[v + 2] = new Vertex { Pos = baseCenter + right * halfWidth + up * height, A = new Vector4(1f, 1f, a.z, a.w), B = b, C = c, D = _tint };
            _vertices[v + 3] = new Vertex { Pos = baseCenter - right * halfWidth + up * height, A = new Vector4(-1f, 1f, a.z, a.w), B = b, C = c, D = _tint };
            EmitQuadIndices(v);
        }

        private void AddCenteredQuad(Vector3 center, Vector3 right, Vector3 up, float halfW, float halfH, Vector4 a, Vector4 b, Vector4 c)
        {
            if (_vertexCount + 4 > MaxVertices || _indexCount + 6 > MaxIndices) return;
            int v = _vertexCount;
            _vertices[v + 0] = new Vertex { Pos = center - right * halfW - up * halfH, A = new Vector4(-1f, -1f, a.z, a.w), B = b, C = c, D = _tint };
            _vertices[v + 1] = new Vertex { Pos = center + right * halfW - up * halfH, A = new Vector4(1f, -1f, a.z, a.w), B = b, C = c, D = _tint };
            _vertices[v + 2] = new Vertex { Pos = center + right * halfW + up * halfH, A = new Vector4(1f, 1f, a.z, a.w), B = b, C = c, D = _tint };
            _vertices[v + 3] = new Vertex { Pos = center - right * halfW + up * halfH, A = new Vector4(-1f, 1f, a.z, a.w), B = b, C = c, D = _tint };
            EmitQuadIndices(v);
        }

        private void AddSmokeBaseQuad(Vector3 baseCenter, Vector3 right, Vector3 up, float halfWidth, float height, Vector4 a, Vector4 b, Vector4 c)
        {
            if (_smokeVertexCount + 4 > MaxSmokeVertices || _smokeIndexCount + 6 > MaxSmokeIndices) return;
            int v = _smokeVertexCount;
            _smokeVertices[v + 0] = new Vertex { Pos = baseCenter - right * halfWidth, A = new Vector4(-1f, 0f, a.z, a.w), B = b, C = c, D = _tint };
            _smokeVertices[v + 1] = new Vertex { Pos = baseCenter + right * halfWidth, A = new Vector4(1f, 0f, a.z, a.w), B = b, C = c, D = _tint };
            _smokeVertices[v + 2] = new Vertex { Pos = baseCenter + right * halfWidth + up * height, A = new Vector4(1f, 1f, a.z, a.w), B = b, C = c, D = _tint };
            _smokeVertices[v + 3] = new Vertex { Pos = baseCenter - right * halfWidth + up * height, A = new Vector4(-1f, 1f, a.z, a.w), B = b, C = c, D = _tint };
            _smokeIndices[_smokeIndexCount++] = (ushort)v;
            _smokeIndices[_smokeIndexCount++] = (ushort)(v + 1);
            _smokeIndices[_smokeIndexCount++] = (ushort)(v + 2);
            _smokeIndices[_smokeIndexCount++] = (ushort)v;
            _smokeIndices[_smokeIndexCount++] = (ushort)(v + 2);
            _smokeIndices[_smokeIndexCount++] = (ushort)(v + 3);
            _smokeVertexCount += 4;
        }

        private void EmitQuadIndices(int v)
        {
            _indices[_indexCount++] = (ushort)v;
            _indices[_indexCount++] = (ushort)(v + 1);
            _indices[_indexCount++] = (ushort)(v + 2);
            _indices[_indexCount++] = (ushort)v;
            _indices[_indexCount++] = (ushort)(v + 2);
            _indices[_indexCount++] = (ushort)(v + 3);
            _vertexCount += 4;
        }

        private static float Hash01(uint seed, uint a, uint b)
        {
            uint h = seed ^ (a * 374761393u) ^ (b * 668265263u);
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0xFFFFu) / 65535f;
        }

        /// <summary>
        /// Lane B131: evaluates a Remastered <see cref="FireSource"/> with the exact same visual metrics as
        /// <see cref="FireDetector.MeasureCataloguedFire"/> (mean/peak quad luminance, opacity, RGB, warmth,
        /// smoke share, temporal flicker over 18 ticks at 30 Hz, and height/width aspect) using
        /// <c>FfxuRemasterFire.shader</c>'s flame ramp, layer stacking, soft-clip, and flicker equations.
        /// Diagnostic/census/test helper only (never called per frame during gameplay).
        /// </summary>
        internal static FireLookMetrics MeasureRemasteredFire(in FireSource s)
        {
            float seedF = (s.Seed & 0xFFFFu) / 65535f;
            float intensity = Mathf.Max(0f, s.Intensity);
            float alpha = s.HasLookStyle ? Mathf.Clamp01(s.Alpha) : 1.0f;
            float tempScale = s.HasLookStyle ? Mathf.Clamp(s.TempScale, 0.35f, 1.0f) : 1.0f;
            float smokeShare = s.HasLookStyle ? Mathf.Clamp(s.SmokeShare, 0f, 0.65f) : 0f;
            float flickerAmp = s.HasLookStyle ? Mathf.Clamp(s.FlickerAmp, 0.04f, 0.28f) : 0.10f;
            float taper = s.HasLookStyle ? Mathf.Clamp(s.FlameTaper, 0.2f, 0.95f) : 0.58f;
            float turb = s.HasLookStyle ? Mathf.Clamp(s.Turbulence, 0.25f, 1.35f) : 1.0f;
            int layers = smokeShare >= 0.10f ? SmokyFlameLayers : FlameLayers;
            int smokeQuads = smokeShare >= 0.05f ? SmokeLayers : 0;
            float layerGainBase = intensity * alpha * 1.45f;
            float outerWeight = layers > 1 ? 0.66f / (layers - 1) : 0f;

            const int timeSteps = FireRuntime.MeasuredSettleSamples;
            float[] frameMeanLums = new float[timeSteps];
            float totalR = 0f, totalG = 0f, totalB = 0f, totalLum = 0f, totalAlpha = 0f;
            float peakLum = 0f;
            int totalSamples = 0;

            float baseW = Mathf.Lerp(0.96f, 0.78f, Mathf.Clamp01(taper));
            float tipW = Mathf.Lerp(0.40f, 0.18f, Mathf.Clamp01(taper));
            float taperPow = Mathf.Lerp(0.58f, 0.88f, Mathf.Clamp01(taper));

            for (int ti = 0; ti < timeSteps; ti++)
            {
                float t = 1.0f + ti * (1f / 30f);
                float fLumSum = 0f;
                int fCount = 0;
                for (int iy = 0; iy < 5; iy++)
                {
                    float v = 0.16f + iy * 0.17f; // 0.16 .. 0.84
                    float edgeTop = Smoothstep(1.0f, 0.60f, v);
                    float edgeBot = Smoothstep(0.0f, 0.14f, v);
                    float baseWidth = Mathf.Lerp(baseW, tipW, Mathf.Pow(Mathf.Clamp01(v), taperPow));
                    for (int ix = 0; ix < 5; ix++)
                    {
                        float u = -0.56f + ix * 0.28f; // -0.56 .. +0.56
                        float edgeX = Smoothstep(1.0f, 0.32f, Mathf.Abs(u));
                        float window = edgeX * edgeTop * edgeBot;
                        if (window <= 0.001f) continue;

                        float sumR = 0f, sumG = 0f, sumB = 0f;
                        for (int l = 0; l < layers; l++)
                        {
                            float layerNorm = layers > 1 ? l / (float)(layers - 1) : 0f;
                            float speed = 0.85f + 0.40f * Hash01(s.Seed, (uint)l, 3);
                            float layerSeed = seedF + l * 0.317f;
                            float layerInt = layerGainBase * (l == 0 ? 0.34f : outerWeight);
                            float lt = t * speed;
                            float sway = (0.14f * Mathf.Sin(lt * 2.1f + layerSeed * 6.2832f + v * 2.6f)
                                + 0.07f * Mathf.Sin(lt * 4.7f + layerSeed * 13.1f)) * v * v * turb;
                            float x = (u - sway) / Mathf.Max(baseWidth, 0.08f);
                            float r2 = x * x + Mathf.Pow(Mathf.Max(0f, v - 0.14f), 1.55f) * 0.75f;
                            float shape = 1.0f - r2 + 0.15f * (0.55f + 0.65f * v) * Mathf.Lerp(0.65f, 1.15f, Mathf.Clamp01(turb));
                            float density = Smoothstep(0.02f, 0.68f, shape);
                            float core = Mathf.Exp(-(x * x * 2.4f + Mathf.Pow(Mathf.Clamp01(v - 0.18f), 2.0f) * 5.0f)) * 0.90f;
                            float wisp = Smoothstep(0.18f, 0.78f, shape) * Smoothstep(0.25f, 0.88f, v) * 0.42f;
                            float temp = Mathf.Clamp01((density * 0.72f + core * 0.65f - v * 0.42f + layerNorm * 0.12f) * tempScale);
                            float flicker = (1.0f - flickerAmp) + flickerAmp * Mathf.Sin(lt * 5.3f + layerSeed * 19.0f) * Mathf.Sin(lt * 8.7f + layerSeed * 7.0f);
                            Vector3 ramp = EvalFireRamp(temp);
                            float gain = (density * 0.95f + core * 0.85f + wisp) * window * layerInt * flicker;
                            sumR += 1.0f - Mathf.Exp(-ramp.x * gain * 1.25f);
                            sumG += 1.0f - Mathf.Exp(-ramp.y * gain * 1.25f);
                            sumB += 1.0f - Mathf.Exp(-ramp.z * gain * 1.25f);
                        }
                        float cr = Mathf.Clamp01(sumR);
                        float cg = Mathf.Clamp01(sumG);
                        float cb = Mathf.Clamp01(sumB);
                        float lum = FireDetector.Luminance(cr, cg, cb);
                        if (lum > 0.005f)
                        {
                            totalR += cr; totalG += cg; totalB += cb;
                            totalLum += lum;
                            totalAlpha += Mathf.Max(cr, Mathf.Max(cg, cb));
                            if (lum > peakLum) peakLum = lum;
                            fLumSum += lum;
                            fCount++;
                            totalSamples++;
                        }
                    }
                }
                frameMeanLums[ti] = fCount > 0 ? fLumSum / fCount : 0f;
            }

            float meanLum = totalSamples > 0 ? totalLum / totalSamples : 0f;
            float mr = totalSamples > 0 ? totalR / totalSamples : 0f;
            float mg = totalSamples > 0 ? totalG / totalSamples : 0f;
            float mb = totalSamples > 0 ? totalB / totalSamples : 0f;
            float mOp = totalSamples > 0 ? totalAlpha / totalSamples : 0f;
            float flSum = 0f;
            for (int ti = 0; ti < timeSteps; ti++) flSum += frameMeanLums[ti];
            float flMean = flSum / timeSteps;
            float flVar = 0f;
            for (int ti = 0; ti < timeSteps; ti++)
            {
                float d = frameMeanLums[ti] - flMean;
                flVar += d * d;
            }
            float flickerCv = flMean > 1e-4f ? Mathf.Sqrt(flVar / timeSteps) / flMean : 0f;

            float effWidth = Mathf.Max(0.01f, s.Radius * 2.4f);
            float effHeight = s.Height * 1.12f;
            return new FireLookMetrics
            {
                MeanLum = meanLum,
                PeakLum = peakLum,
                Opacity = mOp,
                ColorR = mr,
                ColorG = mg,
                ColorB = mb,
                Warmth = FireDetector.WarmthOf(mr, mg, mb),
                SmokeShare = smokeShare,
                Flicker = flickerCv,
                HeightFlicker = 0f,
                Aspect = effHeight / effWidth,
                FlameQuads = layers,
                SmokeQuads = smokeQuads,
            };
        }

        private static float Smoothstep(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        internal static Vector3 EvalFireRamp(float temp)
        {
            float t = Mathf.Clamp01(temp);
            Vector3 c0 = new Vector3(0.65f, 0.04f, 0.002f);
            Vector3 c1 = new Vector3(1.00f, 0.22f, 0.005f);
            Vector3 c2 = new Vector3(1.00f, 0.56f, 0.03f);
            Vector3 c3 = new Vector3(1.00f, 0.90f, 0.26f);
            Vector3 col = Vector3.Lerp(c0, c1, Smoothstep(0f, 0.36f, t));
            col = Vector3.Lerp(col, c2, Smoothstep(0.30f, 0.72f, t));
            col = Vector3.Lerp(col, c3, Smoothstep(0.68f, 1.0f, t));
            return col;
        }

        private static Mesh MakeUnitCube()
        {
            var m = new Mesh { name = "FFXU Fire Light Volume", hideFlags = HideFlags.HideAndDontSave };
            m.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, -0.5f), new Vector3(0.5f, -0.5f, -0.5f),
                new Vector3(0.5f,  0.5f, -0.5f), new Vector3(-0.5f,  0.5f, -0.5f),
                new Vector3(-0.5f, -0.5f,  0.5f), new Vector3(0.5f, -0.5f,  0.5f),
                new Vector3(0.5f,  0.5f,  0.5f), new Vector3(-0.5f,  0.5f,  0.5f)
            };
            m.triangles = new[]
            {
                0, 2, 1, 0, 3, 2, // -Z
                4, 5, 6, 4, 6, 7, // +Z
                0, 1, 5, 0, 5, 4, // -Y
                2, 3, 7, 2, 7, 6, // +Y
                0, 4, 7, 0, 7, 3, // -X
                1, 2, 6, 1, 6, 5  // +X
            };
            m.bounds = new Bounds(Vector3.zero, Vector3.one);
            return m;
        }

        private void Enqueue(ScriptableRenderContext context, Camera camera)
        {
            if (_sourceCount == 0 || _indexCount == 0 || camera == null || camera != StateView3D.ClassicCamera || !FireLook.On) return;
            if (CensusHide == CensusHideMode.All) return;
            if (camera != _camera) { _camera = camera; _cameraData = camera.GetUniversalAdditionalCameraData(); }
            var renderer = _cameraData?.scriptableRenderer;
            if (renderer == null) return;
            renderer.EnqueuePass(_lightPass);
            if (CensusHide == CensusHideMode.None) renderer.EnqueuePass(_flamePass);
        }

        private void DrawLights(RasterCommandBuffer cmd)
        {
            if (_sourceCount == 0 || _cubeMesh == null || _material == null) return;
            LightPassFrames++;
            for (int i = 0; i < _sourceCount; i++)
                cmd.DrawMesh(_cubeMesh, _lightMatrices[i], _material, 0, 1, _lightBlocks[i]);
        }

        private void DrawFlames(RasterCommandBuffer cmd)
        {
            if (_material == null) return;
            bool drew = false;
            if (_smokeIndexCount > 0 && _smokeMesh != null)
            {
                cmd.DrawMesh(_smokeMesh, Matrix4x4.identity, _material, 0, 2);
                drew = true;
            }
            if (_indexCount > 0 && _mesh != null)
            {
                cmd.DrawMesh(_mesh, Matrix4x4.identity, _material, 0, 0);
                drew = true;
            }
            if (drew) FlamePassFrames++;
        }

        public override void Kill()
        {
            // During a live-look F7 switch to Classic, stop rendering immediately while keeping this room's locked
            // anchors parked so toggling back to Remastered (including on a held update) restores the exact bases.
            // On room change or standalone teardown, wipe every anchor cleanly.
            if (LiveLook.Classic && LiveLook.ChangedFrame == Time.frameCount)
            {
                _campfireActive = false;
                SuspendExtraFires();
                return;
            }
            ResetAnchors();
        }

        public override void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_hooked) { _hooked = false; RenderPipelineManager.beginCameraRendering -= _enqueue; }
            ResetAnchors();
            _cachedDraw = null;
            _cachedIdOf = null;
            CoreUtils.Destroy(_mesh);
            CoreUtils.Destroy(_smokeMesh);
            CoreUtils.Destroy(_cubeMesh);
            CoreUtils.Destroy(_material);
            _mesh = null;
            _smokeMesh = null;
            _cubeMesh = null;
            _material = null;
        }

        private sealed class LightPass : ScriptableRenderPass
        {
            private readonly FireReplacement _owner;
            internal LightPass(FireReplacement owner)
            {
                _owner = owner;
                renderPassEvent = (RenderPassEvent)((int)RenderPassEvent.AfterRenderingTransparents - 1);
                requiresIntermediateTexture = true;
            }
            private sealed class Data { public FireReplacement Owner = null!; public TextureHandle Depth; }
            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
            {
                var resources = frameData.Get<UniversalResourceData>();
                var depth = resources.activeDepthTexture;
                if (!depth.IsValid()) return;
                using var builder = graph.AddRasterRenderPass<Data>("FFXU remaster fire light", out var data);
                data.Owner = _owner;
                data.Depth = depth;
                builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
                builder.UseTexture(depth);
                builder.AllowGlobalStateModification(true);
                builder.AllowPassCulling(false);
                builder.SetRenderFunc(static (Data d, RasterGraphContext ctx) =>
                {
                    ctx.cmd.SetGlobalTexture(SceneDepthId, d.Depth);
                    d.Owner.DrawLights(ctx.cmd);
                });
            }
        }

        private sealed class FlamePass : ScriptableRenderPass
        {
            private readonly FireReplacement _owner;
            internal FlamePass(FireReplacement owner)
            {
                _owner = owner;
                renderPassEvent = (RenderPassEvent)((int)RenderPassEvent.AfterRenderingTransparents + 1);
                requiresIntermediateTexture = true;
            }
            private sealed class Data { public FireReplacement Owner = null!; }
            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
            {
                var resources = frameData.Get<UniversalResourceData>();
                using var builder = graph.AddRasterRenderPass<Data>("FFXU remaster fire flames", out var data);
                data.Owner = _owner;
                builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
                if (resources.activeDepthTexture.IsValid())
                    builder.SetRenderAttachmentDepth(resources.activeDepthTexture, AccessFlags.Read);
                builder.AllowPassCulling(false);
                builder.SetRenderFunc(static (Data d, RasterGraphContext ctx) => d.Owner.DrawFlames(ctx.cmd));
            }
        }
    }
}
