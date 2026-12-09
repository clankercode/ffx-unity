// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B193, petrify-look): Remastered stone crumble debris when a petrified fighter shatters.
#nullable enable
using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Effects.Remaster
{
    /// <summary>
    /// Lane B193 (<c>petrify-look</c>): spawns a lightweight, GPU-instanced burst of angular stone
    /// chunks sampled from the shattering fighter's posed mesh when a petrified party member or
    /// monster shatters (<see cref="FxEvent.Death"/> with <see cref="FxEvent.DeathKind"/> == 7).
    /// Runs alongside the game's own shatter VFX (never suppresses it), uses a fixed pre-allocated
    /// pool with zero per-frame managed allocations, advances strictly on the game clock
    /// (smooth across ×1/×2/×4 and frozen when paused), and clears immediately in Classic or on map change.
    /// </summary>
    public sealed class StoneCrumble : IDisposable
    {
        public const int ShatterDeathKind = 7;
        public const int ChunksPerBurst = 48;
        public const int MaxChunks = ChunksPerBurst * 3; // matches MsStoneEffectProcess's 3-at-a-time cap

        private const float Gravity = 85f; // FFX world units (~8.5 m/s^2 at 10 units/m, matching RagdollDirector)
        private const float BounceRestitution = 0.24f;
        private const float FloorFriction = 0.56f;
        private const float AngularDampOnBounce = 0.55f;
        private const float MinLife = 1.05f;
        private const float MaxLife = 1.60f;
        private const float ShrinkDuration = 0.34f;

        private static readonly int ChunkColorId = Shader.PropertyToID("_ChunkColor");

        private struct Chunk
        {
            public bool Alive;
            public Vector3 Pos;
            public Vector3 Vel;
            public Quaternion Rot;
            public Vector3 AngVel;
            public Vector3 BaseScale;
            public float Radius;
            public float FloorY;
            public float Age;
            public float Life;
            public Vector4 Color;
        }

        private readonly Chunk[] _chunks = new Chunk[MaxChunks];
        private readonly Matrix4x4[] _matrices = new Matrix4x4[MaxChunks];
        private readonly Vector4[] _colors = new Vector4[MaxChunks];
        private readonly Vector3[] _samplePoints = new Vector3[ChunksPerBurst];
        private readonly BodySampler _sampler = new();
        private readonly MaterialPropertyBlock _props = new();

        private Mesh? _mesh;
        private Material? _material;
        private bool _triedResources;
        private int _active;
        private int _nextSlot;

        /// <summary>Total shatter bursts spawned since startup (for self-tests).</summary>
        public int SpawnedBursts { get; private set; }
        /// <summary>Live stone chunks currently in flight or settling (for self-tests).</summary>
        public int ActiveChunks => _active;

        /// <summary>Whether <paramref name="e"/> is a petrify shatter death event (kind 7).</summary>
        public static bool IsShatterEvent(in FxEvent e) =>
            e.Kind == FxEvent.Death && e.DeathKind == ShatterDeathKind;

        /// <summary>Spawns stone crumble chunks across the shattering fighter's body.</summary>
        public void Spawn(in FxEvent e, StateView3D? world)
        {
            uint seed = e.Serial != 0 ? e.Serial : (uint)(e.Slot + 1) * 2654435761u;
            int sampled = 0;
            Vector3 centre = e.Position + Vector3.up * 8f;
            float bulkRadius = 6f;
            float floorY = e.Position.y;

            if (world != null && e.Slot >= 0)
            {
                ushort slot = (ushort)e.Slot;
                var model = world.ActorModel(slot);
                var rig = world.RigView(slot);
                if (rig != null)
                    sampled = _sampler.Sample(rig, _samplePoints, seed, model);
                else if (model != null)
                    sampled = _sampler.Sample(model, _samplePoints, seed);

                if (sampled > 0)
                {
                    centre = _sampler.BulkCentre;
                    bulkRadius = Mathf.Clamp(_sampler.BulkRadius, 3f, 22f);
                    float minY = float.MaxValue;
                    for (int i = 0; i < sampled; i++)
                        if (_samplePoints[i].y < minY) minY = _samplePoints[i].y;
                    floorY = minY;
                }
                else if (world.ActorRoot(slot) is { } root)
                {
                    floorY = root.position.y;
                    centre = root.position + Vector3.up * 8f;
                }
            }

            SpawnInternal(sampled, centre, bulkRadius, floorY, seed);
        }

        /// <summary>For EditMode tests: spawns a deterministic burst without needing a live scene.</summary>
        internal void SpawnAtForTest(Vector3 centre, float bulkRadius, float floorY, uint seed)
        {
            SpawnInternal(0, centre, Mathf.Clamp(bulkRadius, 2f, 22f), floorY, seed);
        }

        private void SpawnInternal(int sampled, Vector3 centre, float bulkRadius, float floorY, uint seed)
        {
            SpawnedBursts++;
            uint state = seed * 747796405u + 2891336453u;
            float baseSize = Mathf.Clamp(bulkRadius * 0.145f, 0.35f, 1.75f);

            for (int i = 0; i < ChunksPerBurst; i++)
            {
                int idx = _nextSlot;
                _nextSlot = (_nextSlot + 1) % MaxChunks;
                if (!_chunks[idx].Alive) _active++;

                Vector3 pos;
                if (sampled > 0)
                {
                    pos = _samplePoints[i % sampled];
                }
                else
                {
                    Vector3 rndDir = RandomUnit(ref state);
                    float rad = bulkRadius * Mathf.Pow(NextFloat(ref state), 0.55f);
                    pos = centre + new Vector3(rndDir.x * rad * 0.7f, rndDir.y * rad, rndDir.z * rad * 0.7f);
                    if (pos.y < floorY + 0.5f) pos.y = floorY + 0.5f;
                }

                // Vary chunk scale: mix of jagged slabs, medium stone lumps, and small rubble chips.
                float tier = NextFloat(ref state);
                float sizeMul = tier < 0.20f ? Mathf.Lerp(1.15f, 1.55f, NextFloat(ref state))
                    : tier < 0.65f ? Mathf.Lerp(0.70f, 1.15f, NextFloat(ref state))
                    : Mathf.Lerp(0.32f, 0.68f, NextFloat(ref state));
                Vector3 aspect = new Vector3(
                    Mathf.Lerp(0.65f, 1.35f, NextFloat(ref state)),
                    Mathf.Lerp(0.55f, 1.25f, NextFloat(ref state)),
                    Mathf.Lerp(0.65f, 1.35f, NextFloat(ref state)));
                Vector3 scale = aspect * (baseSize * sizeMul);
                float radius = Mathf.Max(scale.x, Mathf.Max(scale.y, scale.z)) * 0.45f;

                Vector3 outDir = pos - centre;
                float dist = outDir.magnitude;
                outDir = dist > 1e-3f ? outDir / dist : RandomUnit(ref state);
                Vector3 jitter = RandomUnit(ref state);
                float burstSpeed = Mathf.Lerp(10f, 28f, NextFloat(ref state)) * Mathf.Clamp(bulkRadius / 7f, 0.7f, 1.8f);
                float upLift = Mathf.Lerp(6f, 22f, NextFloat(ref state)) + Mathf.Max(0f, pos.y - floorY) * 0.45f;
                Vector3 vel = (outDir * 0.75f + jitter * 0.35f) * burstSpeed;
                vel.y = Mathf.Max(vel.y * 0.5f + upLift, 4f);

                float shade = Mathf.Lerp(0.68f, 1.18f, NextFloat(ref state));
                float warm = Mathf.Lerp(-0.04f, 0.04f, NextFloat(ref state));
                Vector4 color = new Vector4(
                    Mathf.Clamp01(shade + warm),
                    Mathf.Clamp01(shade),
                    Mathf.Clamp01(shade - warm * 0.7f),
                    NextFloat(ref state));

                _chunks[idx] = new Chunk
                {
                    Alive = true,
                    Pos = pos,
                    Vel = vel,
                    Rot = Quaternion.Euler(
                        NextFloat(ref state) * 360f,
                        NextFloat(ref state) * 360f,
                        NextFloat(ref state) * 360f),
                    AngVel = RandomUnit(ref state) * Mathf.Lerp(4f, 13f, NextFloat(ref state)),
                    BaseScale = scale,
                    Radius = radius,
                    FloorY = floorY,
                    Age = 0f,
                    Life = Mathf.Lerp(MinLife, MaxLife, NextFloat(ref state)),
                    Color = color,
                };
            }
        }

        /// <summary>Advances physics on game-clock <paramref name="dt"/> and submits one instanced draw.</summary>
        public void Tick(float dt, Camera? camera)
        {
            if (_active == 0) return;

            int drawn = 0;
            for (int i = 0; i < MaxChunks; i++)
            {
                ref var c = ref _chunks[i];
                if (!c.Alive) continue;

                if (dt > 0f)
                {
                    c.Age += dt;
                    if (c.Age >= c.Life)
                    {
                        c.Alive = false;
                        _active--;
                        continue;
                    }

                    c.Vel.y -= Gravity * dt;
                    c.Pos += c.Vel * dt;

                    float ground = c.FloorY + c.Radius;
                    if (c.Pos.y < ground)
                    {
                        c.Pos.y = ground;
                        if (c.Vel.y < -3f)
                        {
                            c.Vel.y = -c.Vel.y * BounceRestitution;
                            c.Vel.x *= FloorFriction;
                            c.Vel.z *= FloorFriction;
                            c.AngVel *= AngularDampOnBounce;
                        }
                        else
                        {
                            c.Vel.y = 0f;
                            float drag = Mathf.Exp(-7.5f * dt);
                            c.Vel.x *= drag;
                            c.Vel.z *= drag;
                            c.AngVel *= drag;
                        }
                    }

                    float angSpeed = c.AngVel.magnitude;
                    if (angSpeed > 1e-3f)
                    {
                        Quaternion step = Quaternion.AngleAxis(angSpeed * Mathf.Rad2Deg * dt, c.AngVel / angSpeed);
                        c.Rot = step * c.Rot;
                    }
                }

                float remain = c.Life - c.Age;
                float fade = remain < ShrinkDuration ? Smooth(remain / ShrinkDuration) : 1f;
                Vector3 s = c.BaseScale * fade;
                if (s.sqrMagnitude < 1e-6f) continue;

                _matrices[drawn] = Matrix4x4.TRS(c.Pos, c.Rot, s);
                _colors[drawn] = c.Color;
                drawn++;
            }

            if (drawn == 0 || camera == null) return;
            if (!EnsureResources()) return;

            _props.Clear();
            _props.SetVectorArray(ChunkColorId, _colors);
            Graphics.DrawMeshInstanced(
                _mesh,
                0,
                _material,
                _matrices,
                drawn,
                _props,
                ShadowCastingMode.Off,
                receiveShadows: false,
                layer: 0,
                camera: camera);
        }

        /// <summary>Clears all active chunks immediately (map change, Classic look, shutdown).</summary>
        public void Kill()
        {
            if (_active == 0) return;
            for (int i = 0; i < MaxChunks; i++) _chunks[i].Alive = false;
            _active = 0;
        }

        public void Dispose()
        {
            Kill();
            if (_material != null) { CoreUtils.Destroy(_material); _material = null; }
            if (_mesh != null) { CoreUtils.Destroy(_mesh); _mesh = null; }
        }

        private bool EnsureResources()
        {
            if (_mesh != null && _material != null) return true;
            if (_triedResources) return false;
            _triedResources = true;

            var shader = Resources.Load<Shader>("FfxuStoneChunk");
            if (shader == null) return false;

            _material = new Material(shader)
            {
                name = "FFXU Stone Chunk",
                hideFlags = HideFlags.HideAndDontSave,
                enableInstancing = true,
            };
            _mesh = BuildRockMesh();
            return _mesh != null && _material != null;
        }

        /// <summary>Builds a flat-shaded, irregularly chipped 20-triangle icosahedral stone chunk mesh.</summary>
        internal static Mesh BuildRockMesh()
        {
            const float phi = 1.61803398875f;
            var rawVerts = new Vector3[]
            {
                new Vector3(-1,  phi, 0), new Vector3( 1,  phi, 0), new Vector3(-1, -phi, 0), new Vector3( 1, -phi, 0),
                new Vector3( 0, -1,  phi), new Vector3( 0,  1,  phi), new Vector3( 0, -1, -phi), new Vector3( 0,  1, -phi),
                new Vector3( phi, 0, -1), new Vector3( phi, 0,  1), new Vector3(-phi, 0, -1), new Vector3(-phi, 0,  1),
            };
            // Deterministic irregular rock bevel weights so each chunk reads as a fractured stone shard.
            float[] radii = { 0.92f, 1.08f, 0.85f, 1.04f, 0.96f, 1.12f, 0.88f, 1.05f, 0.94f, 1.10f, 0.86f, 1.02f };
            for (int i = 0; i < rawVerts.Length; i++)
                rawVerts[i] = rawVerts[i].normalized * (0.5f * radii[i]);

            int[] faces =
            {
                0, 11, 5,  0, 5, 1,   0, 1, 7,   0, 7, 10,  0, 10, 11,
                1, 5, 9,   5, 11, 4,  11, 10, 2, 10, 7, 6,  7, 1, 8,
                3, 9, 4,   3, 4, 2,   3, 2, 6,   3, 6, 8,   3, 8, 9,
                4, 9, 5,   2, 4, 11,  6, 2, 10,  8, 6, 7,   9, 8, 1,
            };

            // Flat-shaded vertices (3 per triangle) for crisp fractured-rock facets.
            var verts = new Vector3[faces.Length];
            var norms = new Vector3[faces.Length];
            var tris = new int[faces.Length];
            for (int i = 0; i < faces.Length; i += 3)
            {
                Vector3 a = rawVerts[faces[i]];
                Vector3 b = rawVerts[faces[i + 1]];
                Vector3 c = rawVerts[faces[i + 2]];
                Vector3 n = Vector3.Cross(b - a, c - a).normalized;
                verts[i] = a; verts[i + 1] = b; verts[i + 2] = c;
                norms[i] = n; norms[i + 1] = n; norms[i + 2] = n;
                tris[i] = i; tris[i + 1] = i + 1; tris[i + 2] = i + 2;
            }

            var mesh = new Mesh
            {
                name = "FFXU Stone Chunk Mesh",
                hideFlags = HideFlags.HideAndDontSave,
            };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        private static float NextFloat(ref uint state)
        {
            state = state * 1664525u + 1013904223u;
            return ((state >> 8) & 0x00ffffffu) * (1f / 16777216f);
        }

        private static Vector3 RandomUnit(ref uint state)
        {
            float z = NextFloat(ref state) * 2f - 1f;
            float a = NextFloat(ref state) * (Mathf.PI * 2f);
            float r = Mathf.Sqrt(Mathf.Max(0f, 1f - z * z));
            return new Vector3(r * Mathf.Cos(a), z, r * Mathf.Sin(a));
        }

        private static float Smooth(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }
    }
}
