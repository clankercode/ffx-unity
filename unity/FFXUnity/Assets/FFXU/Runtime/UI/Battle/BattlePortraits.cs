#nullable enable
using System.Collections.Generic;
using FFXU.Api;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// The battlers' avatars: each is the battler's own model, drawn at run time into a cell of one render texture
    /// (nothing of the game is stored). Two large cells are live (who acts and who is aimed at); the small ones are
    /// stills, one per party member or kind of fiend, drawn once the model is there and refreshed one at a time
    /// now and then. Drawing a cell costs about 0.2 ms of the main thread, so the live cells share
    /// <see cref="LiveBudget"/> redraws a second, whatever the frame rate. One alone is redrawn
    /// <see cref="LiveRate"/> times a second: once per pose the game makes. While a command runs its user keeps
    /// that rate and its target takes the rest; while a target is chosen (both stand idle) they share evenly.
    ///
    /// A cell is drawn with a command buffer: the battler's renderers with their own materials, under a portrait
    /// camera's matrices (no camera object, no culling pass, no layer). The cells are drawn just before the
    /// frame's own cameras render: the models are posed and skinned for this frame by then, and the framing is
    /// read off the same posed bones, so a fast move cannot leave the picture.
    /// At most one live cell and one still are drawn in a frame, more only while pictures are missing.
    /// </summary>
    internal sealed class BattlePortraits
    {
        internal const int Lives = 2, Stills = 24, Cells = Lives + Stills;
        /// <summary>The most redraws of one live cell per second (the game poses its models 30 times a second).</summary>
        internal const double LiveRate = 30, StillEvery = 0.35;
        /// <summary>Redraws per second for the live cells together.</summary>
        internal const double LiveBudget = 40;
        private const float Fov = 22f;
        private const int Retakes = 5;
        private const double RetakeEvery = 0.4;

        private struct Cell
        {
            public RectInt Px;
            public int Key, Battler;
            public bool Ready, Framed;
            public int Taken;
            public string Why;
            public double Drawn;
            /// <summary>The bar's pass that last asked for this still.</summary>
            public int Used;
            // where the portrait camera looks (a live avatar's turns and zooms are eased)
            public Vector3 Centre, Direction;
            public float Radius;
        }
        private struct Draw
        {
            public Renderer Renderer;
            public Material Material;
            public int Submesh, Pass;
        }
        private sealed class DrawList
        {
            public ClassicLibrary.Instance? Model;
            public double Built, First;
            // a person's head, from the skeleton as it was bound: the lowest and the highest bone of its top
            // (-2: not looked for yet, -1: not found), and the body's size when it was first framed
            public int Head = -2, Crown = -1;
            public Transform? HeadBone, CrownBone;
            public float Height;
            public readonly List<Draw> Draws = new();
        }

        private static readonly int LinearOut = Shader.PropertyToID("_ffx_linear_out"), FogId = Shader.PropertyToID("_ffx_fog");
        private static readonly int AmbientId = Shader.PropertyToID("_ffx_ambient"), LightDirs = Shader.PropertyToID("_ffx_light_dirs"),
            LightColours = Shader.PropertyToID("_ffx_light_colours");
        private static readonly Vector4 NoFog = new(65536, 65537, 1, 0);
        // An avatar is lit the same in every room (a dark cave would leave it unreadable): one soft key light
        // from over the camera's shoulder, a dim one from behind for the outline, and an even ambient.
        private static readonly Vector4 StudioAmbient = new(.50f, .50f, .52f, 0);
        private static readonly Vector4[] StudioColours = { new(.72f, .70f, .64f, 0), new(.22f, .26f, .32f, 0), Vector4.zero };
        private readonly Vector4[] _studioDirs = new Vector4[3];
        private readonly List<Vector4> _roomDirs = new(), _roomColours = new();
        /// <summary>What stands behind a party member and behind a fiend (linear values).</summary>
        private static readonly Color PartyBack = new(.016f, .060f, .078f, 1), FoeBack = new(.070f, .022f, .060f, 1);
        private readonly Cell[] _cells = new Cell[Cells];
        private readonly List<DrawList> _lists = new();
        private readonly List<Material> _materials = new();
        // skinned battlers the main camera does not see are still posed, so that their avatars are not stale
        private readonly List<SkinnedMeshRenderer> _offscreen = new();
        private CommandBuffer? _commands;
        private int _nextStill, _nextMissing, _unit;
        private double _stillAt, _now;
        /// <summary>
        /// A still is in use while a row asked for it in the bar's newest pass or the one before (<see cref="Pass"/>).
        /// Passes are counted, not timed: however long a frame takes, a still that every pass asks for never lapses.
        /// </summary>
        private const int InUsePasses = 2;
        private int _pass;

        /// <summary>The bar starts laying out its rows: the stills it asks for until the next pass are the ones in use.</summary>
        internal void Pass() => _pass++;
        private bool InUse(in Cell c) => c.Key >= 0 && _pass - c.Used < InUsePasses;

        internal RenderTexture? Texture { get; private set; }
        internal int Width => 8 * _unit;
        internal int Height => 4 * _unit;
        /// <summary>Counts up when a cell's picture becomes available or is dropped.</summary>
        internal int Version { get; private set; }
        /// <summary>Cells drawn since the start (for the checks).</summary>
        internal long Drawn { get; private set; }
        /// <summary>
        /// For the cost check: the time and the allocations of drawing the avatars, and of that the time spent
        /// handing the draws to the graphics device.
        /// </summary>
        internal static bool Measure;
        internal static long Ticks, Bytes, ExecuteTicks;

        private Snapshot? _request;
        private BattleView? _requestView;
        private double _requestAt;

        internal BattlePortraits()
        {
            for (int i = 0; i < Cells; i++) _cells[i].Key = _cells[i].Battler = -1;
            Layout(UnitFor(Screen.height));
            RenderPipelineManager.beginContextRendering += BeforeRendering;
            Application.quitting += Quit;
        }

        private void Quit()
        {
            RenderPipelineManager.beginContextRendering -= BeforeRendering;
            Release();
        }

        /// <summary>Asks for this frame's avatars: they are drawn once the frame's models are posed and skinned.</summary>
        internal void Request(Snapshot s, BattleView v, double now)
        {
            _request = s; _requestView = v; _requestAt = now;
        }

        private void BeforeRendering(ScriptableRenderContext context, List<UnityEngine.Camera> cameras)
        {
            if (_request is not { } s || _requestView is not { } v) return;
            // another view's own render (a map, a preview) may come first: wait for the frame's
            if (StateView3D.ClassicCamera is { } main && !cameras.Contains(main)) return;
            _request = null;
            long ticks = 0, bytes = 0;
            if (Measure) { ticks = System.Diagnostics.Stopwatch.GetTimestamp(); bytes = System.GC.GetAllocatedBytesForCurrentThread(); }
            Render(s, v, _requestAt);
            if (Measure)
            {
                Ticks += System.Diagnostics.Stopwatch.GetTimestamp() - ticks;
                Bytes += System.GC.GetAllocatedBytesForCurrentThread() - bytes;
            }
        }

        /// <summary>
        /// A still's side in pixels for a screen this tall (a live cell is twice that): about twice what the bar
        /// shows, so that the picture is scaled down once, cleanly.
        /// </summary>
        internal static int UnitFor(int screenHeight) => screenHeight <= 800 ? 64 : screenHeight <= 1300 ? 96 : 128;

        /// <summary>The live cells side by side at the top left; the stills fill the rest, row by row.</summary>
        private void Layout(int unit)
        {
            _unit = unit;
            for (int i = 0; i < Lives; i++) _cells[i].Px = new RectInt(i * 2 * unit, 2 * unit, 2 * unit, 2 * unit);
            int cell = Lives;
            for (int row = 0; row < 4; row++)
                for (int column = row < 2 ? 2 * Lives : 0; column < 8 && cell < Cells; column++)
                    _cells[cell++].Px = new RectInt(column * unit, (3 - row) * unit, unit, unit);
        }

        private void Release()
        {
            if (Texture != null) { Texture.Release(); Object.Destroy(Texture); Texture = null; }
            _commands?.Release(); _commands = null;
        }

        internal bool Ready(int cell) => (uint)cell < Cells && _cells[cell].Ready;
        /// <summary>For the checks: when a cell was last drawn, and where its pixels are.</summary>
        internal double DrawnAt(int cell) => _cells[cell].Drawn;
        internal RectInt Pixels(int cell) => _cells[cell].Px;
        /// <summary>Cells in use that have no picture yet.</summary>
        internal int Pending
        {
            get
            {
                int n = 0;
                for (int i = 0; i < Cells; i++)
                    if (!_cells[i].Ready && (i < Lives ? _cells[i].Battler >= 0 : InUse(_cells[i]))) n++;
                return n;
            }
        }
        /// <summary>Stills in use whose first pictures are still being retaken.</summary>
        internal int Settling
        {
            get
            {
                int n = 0;
                for (int i = Lives; i < Cells; i++)
                    if (InUse(_cells[i]) && _cells[i].Taken < Retakes) n++;
                return n;
            }
        }
        internal int ReadyCount { get { int n = 0; for (int i = 0; i < Cells; i++) if (_cells[i].Ready) n++; return n; } }

        /// <summary>The cell's rectangle in the texture, v up.</summary>
        internal Rect Uv(int cell)
        {
            var px = _cells[cell].Px;
            return new Rect(px.x / (float)Width, px.y / (float)Height, px.width / (float)Width, px.height / (float)Height);
        }

        /// <summary>Forgets every picture (the battle is over).</summary>
        internal void Clear()
        {
            bool any = false;
            for (int i = 0; i < Cells; i++)
            {
                any |= _cells[i].Key >= 0 || _cells[i].Battler >= 0;
                _cells[i].Key = _cells[i].Battler = -1; _cells[i].Ready = _cells[i].Framed = false; _cells[i].Taken = 0;
            }
            _lists.Clear();
            for (int i = 0; i < _offscreen.Count; i++)
                if (_offscreen[i] != null) _offscreen[i].updateWhenOffscreen = false;
            _offscreen.Clear();
            if (any) Version++;
        }

        /// <summary>For the checks: every cell in use and, without a picture, why.</summary>
        internal string Describe()
        {
            var line = new System.Text.StringBuilder();
            for (int i = 0; i < Cells; i++)
            {
                var c = _cells[i];
                if (i < Lives ? c.Battler < 0 : !InUse(c)) continue;
                line.Append(line.Length > 0 ? "; " : "").Append(i < Lives ? "live " : "still ").Append(i).Append(" battler ").Append(c.Battler)
                    .Append(c.Ready ? " ready" : " no picture").Append(c.Ready || c.Why == null ? "" : " (" + c.Why + ")");
                if (c.Framed) line.Append(" at ").Append(c.Centre.ToString("F1")).Append(" radius ").Append(c.Radius.ToString("F1"));
            }
            return line.ToString();
        }

        private const string BoneName = "SkeletonNode_";
        private static readonly List<Matrix4x4> Binds = new();
        private static readonly List<(int Element, float Y, Transform Bone)> Bound = new();

        /// <summary>
        /// The head of a model that stands upright as bound: of the bones in the top sixth of its height, the lowest
        /// (the head's own) and the highest (the crown). A bone's snapshot element is in its name. Which way is up
        /// in the bound pose is read off the posed bones (most keep their order from feet to head).
        /// </summary>
        private static void FindHead(ClassicLibrary.Instance model, DrawList list, Actor a)
        {
            list.Head = list.Crown = -1;
            Bound.Clear();
            foreach (var part in model.Parts)
            {
                if (part.Renderer is not SkinnedMeshRenderer skin || part.Mesh == null) continue;
                var bones = skin.bones;
                part.Mesh.GetBindposes(Binds);
                for (int k = 0; k < bones.Length && k < Binds.Count; k++)
                    if (bones[k] != null && bones[k].name.StartsWith(BoneName, System.StringComparison.Ordinal)
                        && int.TryParse(bones[k].name.Substring(BoneName.Length), out int element) && element < a.Bones.Count)
                        Bound.Add((element, Binds[k].inverse.m13, bones[k]));
            }
            Binds.Clear();
            if (Bound.Count < 8) { Bound.Clear(); return; }
            float meanBound = 0, meanPosed = 0;
            foreach (var b in Bound) { meanBound += b.Y; meanPosed += GameStateView.BonePoint(a.World, a.Bones[b.Element].Matrix).y; }
            meanBound /= Bound.Count; meanPosed /= Bound.Count;
            float along = 0;
            foreach (var b in Bound) along += (b.Y - meanBound) * (GameStateView.BonePoint(a.World, a.Bones[b.Element].Matrix).y - meanPosed);
            float up = along < 0 ? -1 : 1, lo = float.PositiveInfinity, hi = float.NegativeInfinity;
            foreach (var b in Bound) { lo = Mathf.Min(lo, up * b.Y); hi = Mathf.Max(hi, up * b.Y); }
            float band = hi - (hi - lo) / 6, head = float.PositiveInfinity, crown = float.NegativeInfinity;
            foreach (var b in Bound)
            {
                float y = up * b.Y;
                if (y < band) continue;
                if (y < head) { head = y; list.Head = b.Element; list.HeadBone = b.Bone; }
                if (y > crown) { crown = y; list.Crown = b.Element; list.CrownBone = b.Bone; }
            }
            Bound.Clear();
            if (list.Crown < 0) list.Head = -1;
        }

        /// <summary>For the checks: where a battler's root, bones and drawn meshes are.</summary>
        internal static string Where(Snapshot s, BattlerInfo b)
        {
            Actor? actor = null;
            foreach (var a in s.Actors) if (a.Slot == b.Slot) { actor = a; break; }
            if (actor == null) return "no actor";
            var root = GameStateView.FieldPoint(actor.Position);
            Vector3 min = root, max = root;
            for (int i = 0; i < actor.Bones.Count; i++)
            {
                var p = GameStateView.BonePoint(actor.World, actor.Bones[i].Matrix);
                if (i == 0) { min = max = p; continue; }
                min = Vector3.Min(min, p); max = Vector3.Max(max, p);
            }
            string drawn = "no model";
            if (StateView3D.Instance?.ActorModel((ushort)b.Slot) is { } model && model.Parts.Count > 0)
            {
                drawn = "";
                foreach (var part in model.Parts)
                    if (part.Renderer != null)
                        drawn += $" [{part.Renderer.GetType().Name} {part.Renderer.name} {(part.Renderer.enabled ? "on" : "off")} size {part.Renderer.bounds.size:F1}]";
            }
            return $"root {root:F1}, {actor.Bones.Count} bones {min:F1}..{max:F1}, meshes {drawn}";
        }

        /// <summary>For the checks: the texture as a PNG.</summary>
        internal void Save(string path)
        {
            if (Texture == null) return;
            var active = RenderTexture.active;
            RenderTexture.active = Texture;
            var copy = new Texture2D(Width, Height, TextureFormat.RGBAFloat, false, true);
            copy.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            RenderTexture.active = active;
            var pixels = copy.GetPixels();
            for (int i = 0; i < pixels.Length; i++) { pixels[i] = pixels[i].gamma; pixels[i].a = 1; }
            copy.SetPixels(pixels);
            System.IO.File.WriteAllBytes(path, copy.EncodeToPNG());
            Object.Destroy(copy);
        }

        /// <summary>Live cell <paramref name="which"/> follows battler <paramref name="battler"/> (-1: nobody).</summary>
        internal void Live(int which, int battler)
        {
            ref var c = ref _cells[which];
            if (c.Battler == battler) return;
            c.Battler = battler; c.Framed = false;
            if (c.Ready) { c.Ready = false; Version++; }
        }

        /// <summary>The still cell of <paramref name="b"/>'s kind (shared by fiends of one kind), assigned when new.</summary>
        internal int Still(BattlerInfo b, BattleView v)
        {
            int key = b.PortraitKey, free = -1, oldest = -1;
            for (int i = Lives; i < Cells; i++)
            {
                ref var c = ref _cells[i];
                if (c.Key == key)
                {
                    c.Used = _pass;
                    // drawn from one that is still standing
                    if (c.Battler != b.Index && !(v.Find(c.Battler) is { Shown: true, Dead: false })) c.Battler = b.Index;
                    return i;
                }
                if (c.Key < 0) { if (free < 0) free = i; }
                else if (oldest < 0 || c.Used < _cells[oldest].Used) oldest = i;
            }
            int cell = free >= 0 ? free : oldest;
            ref var taken = ref _cells[cell];
            if (taken.Ready) Version++;
            taken.Key = key; taken.Battler = b.Index; taken.Ready = taken.Framed = false; taken.Used = _pass; taken.Taken = 0;
            return cell;
        }

        /// <summary>Draws what is due this frame.</summary>
        private void Render(Snapshot s, BattleView v, double now)
        {
            _now = now;
            // the world shows the battle once its map is up: until then the models stand where they last were
            if (!v.InBattle || StateView3D.Instance is not { } world || world.MapLevel != s.World.Level) return;
            int unit = UnitFor(Screen.height);
            if (unit != _unit)
            {
                // the window changed size: new cells, every picture drawn again
                Release();
                Layout(unit);
                for (int i = 0; i < Cells; i++) _cells[i].Ready = false;
                Version++;
            }
            int first = -1, second = -1, third = -1;
            // The live cells: each has its share of the budget, and the one most overdue is drawn (one a frame,
            // unless a picture is missing). Cell 0 is who acts or chooses, cell 1 who is aimed at.
            bool both = _cells[0].Battler >= 0 && _cells[1].Battler >= 0, running = v.ActingActor != BattleView.NoActor;
            int due = -1;
            // (a little under a whole interval: a frame that comes a hair early still counts)
            double most = .94;
            for (int i = 0; i < Lives; i++)
            {
                ref var c = ref _cells[i];
                if (c.Battler < 0) continue;
                if (!c.Ready) { if (first < 0) first = i; else second = i; continue; }
                double rate = !both ? LiveRate : !running ? LiveBudget / 2 : i == 0 ? LiveRate : LiveBudget - LiveRate;
                double overdue = (now - c.Drawn) * rate;
                if (overdue >= most) { most = overdue; due = i; }
            }
            if (due >= 0) { if (first < 0) first = due; else if (second < 0) second = due; }
            // one that cannot be drawn yet (its model still loads) must not hold up the others: they take turns
            for (int k = 0; k < Stills && third < 0; k++)
            {
                int i = Lives + (_nextMissing + k) % Stills;
                ref var c = ref _cells[i];
                if (!InUse(c)) continue;
                // the battle's opening moves everyone into place: a still's first pictures are retaken soon
                if (!c.Ready || c.Taken < Retakes && now - c.Drawn >= RetakeEvery) { third = i; _nextMissing = i - Lives + 1; }
            }
            if (third < 0 && now - _stillAt >= StillEvery)
            {
                _stillAt = now;
                for (int k = 0; k < Stills && third < 0; k++)
                {
                    int i = Lives + (_nextStill + k) % Stills;
                    // not while it acts: an attack's pose is no portrait
                    if (InUse(_cells[i]) && _cells[i].Battler != v.ActingActor) { third = i; _nextStill = i - Lives + 1; }
                }
            }
            if (first < 0 && second < 0 && third < 0) return;
            if (Texture == null)
            {
                // no alpha: a cell is a filled square (the element cuts the disc), whatever the materials blend
                Texture = new RenderTexture(Width, Height, 24, GraphicsFormat.B10G11R11_UFloatPack32)
                { name = "FFXU battle portraits", antiAliasing = 4, useMipMap = false, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
                Texture.Create();
                _commands ??= new CommandBuffer { name = "FFXU battle portraits" };
                var all = RenderTexture.active;
                RenderTexture.active = Texture;
                GL.Clear(true, true, Color.black);
                RenderTexture.active = all;
            }
            var cmd = _commands!;
            cmd.Clear();
            // the other cells' samples are kept: only the cells drawn change
            cmd.SetRenderTarget(Texture, RenderBufferLoadAction.Load, RenderBufferStoreAction.StoreAndResolve,
                RenderBufferLoadAction.DontCare, RenderBufferStoreAction.DontCare);
            // the classic shaders write display values for the game's gamma target; here they write linear ones,
            // which the UI reads back as any picture. The room's fog is for the room's camera, not this one.
            var fog = Shader.GetGlobalVector(FogId);
            var ambient = Shader.GetGlobalVector(AmbientId);
            Shader.GetGlobalVectorArray(LightDirs, _roomDirs);
            Shader.GetGlobalVectorArray(LightColours, _roomColours);
            cmd.SetGlobalFloat(LinearOut, 1);
            cmd.SetGlobalVector(FogId, NoFog);
            cmd.SetGlobalVector(AmbientId, StudioAmbient);
            cmd.SetGlobalVectorArray(LightColours, StudioColours);
            bool any = false;
            if (first >= 0) any |= DrawCell(cmd, world, first, s, v, now);
            if (second >= 0) any |= DrawCell(cmd, world, second, s, v, now);
            if (third >= 0) any |= DrawCell(cmd, world, third, s, v, now);
            cmd.DisableScissorRect();
            cmd.SetGlobalFloat(LinearOut, 0);
            cmd.SetGlobalVector(FogId, fog);
            cmd.SetGlobalVector(AmbientId, ambient);
            if (_roomDirs.Count > 0) cmd.SetGlobalVectorArray(LightDirs, _roomDirs);
            if (_roomColours.Count > 0) cmd.SetGlobalVectorArray(LightColours, _roomColours);
            if (!any) return;
            var active = RenderTexture.active;
            long at = Measure ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            Graphics.ExecuteCommandBuffer(cmd);
            if (Measure) ExecuteTicks += System.Diagnostics.Stopwatch.GetTimestamp() - at;
            RenderTexture.active = active;
        }

        private bool DrawCell(CommandBuffer cmd, StateView3D world, int cell, Snapshot s, BattleView v, double now)
        {
            ref var c = ref _cells[cell];
            if (v.Find(c.Battler) is not { Slot: >= 0 } b) { c.Why = "no battler"; return false; }
            if (!b.Shown) { c.Why = "not shown"; return false; }
            if (world.ActorModel((ushort)b.Slot) is not { } model || model.Parts.Count == 0) { c.Why = "no model"; return false; }
            if (!model.Root.activeInHierarchy) { c.Why = "model not drawn"; return false; }
            Actor? actor = null;
            foreach (var a in s.Actors) if (a.Slot == b.Slot) { actor = a; break; }
            if (actor == null) { c.Why = "no actor"; return false; }
            if (!GameStateView.Drawn(actor)) { c.Why = "hidden"; return false; }
            var list = ListOf(model, now);
            // a model is skinned when a camera first draws it: its first frames have nothing to show
            if (list.Draws.Count == 0) { c.Why = "nothing to draw"; return false; }
            if (now - list.First < 0.25) { c.Why = "new"; return false; }
            if (!Aim(actor, b, model, list, s, v, out var centre, out var direction, out float radius)) { c.Why = "no framing"; return false; }
            if (cell < Lives && c.Framed && (centre - c.Centre).sqrMagnitude < 2.25f * c.Radius * c.Radius)
            {
                // A live avatar: the camera turns and zooms gently, but stays on its subject. A leap crosses the
                // field in a few frames, and a camera that trails it shows the legs or nothing at all.
                float dt = (float)(now - c.Drawn), k = 1 - Mathf.Exp(-dt / .30f);
                c.Centre = Vector3.Lerp(c.Centre, centre, 1 - Mathf.Exp(-dt / .05f));
                var behind = c.Centre - centre;
                float most = .25f * radius;
                if (behind.sqrMagnitude > most * most) c.Centre = centre + behind.normalized * most;
                c.Direction = Vector3.Slerp(c.Direction, direction, k);
                c.Radius = Mathf.Lerp(c.Radius, radius, k);
            }
            else { c.Centre = centre; c.Direction = direction; c.Radius = radius; c.Framed = true; }

            float distance = c.Radius / Mathf.Tan(Fov * .5f * Mathf.Deg2Rad);
            Vector3 eye = c.Centre + c.Direction * distance;
            var view = Matrix4x4.TRS(eye, Quaternion.LookRotation(c.Centre - eye, Vector3.up), Vector3.one).inverse;
            // a camera looks along -z
            view.SetRow(2, -view.GetRow(2));
            var projection = Matrix4x4.Perspective(Fov, 1, distance * .2f, distance * 2.5f);
            // the clear is kept to the cell, and may change the matrices: set them after it
            var px = new Rect(c.Px.x, c.Px.y, c.Px.width, c.Px.height);
            cmd.SetViewport(px);
            cmd.EnableScissorRect(px);
            cmd.ClearRenderTarget(true, true, b.Monster ? FoeBack : PartyBack);
            cmd.SetViewProjectionMatrices(view, projection);
            // the lights go with the camera (a direction points from the surface to its light)
            Vector3 right = Vector3.Cross(Vector3.up, c.Direction).normalized;
            _studioDirs[0] = (c.Direction + .45f * Vector3.up + .40f * right).normalized;
            _studioDirs[1] = (-c.Direction + .30f * Vector3.up - .60f * right).normalized;
            _studioDirs[2] = Vector4.zero;
            cmd.SetGlobalVectorArray(LightDirs, _studioDirs);
            var draws = list.Draws;
            for (int i = 0; i < draws.Count; i++)
            {
                var d = draws[i];
                if (d.Renderer != null && d.Renderer.enabled && d.Renderer.gameObject.activeInHierarchy)
                    cmd.DrawRenderer(d.Renderer, d.Material, d.Submesh, d.Pass);
            }
            c.Drawn = now;
            if (c.Taken < Retakes) c.Taken++;
            Drawn++;
            if (!c.Ready) { c.Ready = true; Version++; }
            return true;
        }

        private DrawList ListOf(ClassicLibrary.Instance model, double now)
        {
            DrawList? list = null;
            for (int i = 0; i < _lists.Count; i++) if (ReferenceEquals(_lists[i].Model, model)) { list = _lists[i]; break; }
            if (list == null)
            {
                if (_lists.Count >= 40) _lists.Clear();
                _lists.Add(list = new DrawList { Model = model, Built = -100, First = now });
            }
            // materials may be replaced under us (other looks): look again now and then
            if (now - list.Built < 2) return list;
            list.Built = now;
            list.Draws.Clear();
            foreach (var part in model.Parts)
            {
                if (part.Renderer == null || part.Mesh == null) continue;
                if (part.Renderer is SkinnedMeshRenderer skin && !skin.updateWhenOffscreen)
                {
                    skin.updateWhenOffscreen = true;
                    _offscreen.Add(skin);
                }
                part.Renderer.GetSharedMaterials(_materials);
                int count = Mathf.Min(_materials.Count, part.Mesh.subMeshCount);
                for (int i = 0; i < count; i++)
                {
                    var material = _materials[i];
                    if (material == null) continue;
                    int pass = material.FindPass("UniversalForward");
                    list.Draws.Add(new Draw { Renderer = part.Renderer, Material = material, Submesh = i, Pass = pass < 0 ? 0 : pass });
                }
            }
            _materials.Clear();
            return list;
        }

        /// <summary>
        /// Where a battler's portrait camera looks: at a party member's head and shoulders, at all of a fiend
        /// (its head and shoulders too when it stands tall), from the side its opponents are on (so it is seen
        /// from the front), a little to one side and above.
        /// </summary>
        private static bool Aim(Actor a, BattlerInfo b, ClassicLibrary.Instance model, DrawList list, Snapshot s, BattleView v, out Vector3 centre, out Vector3 direction, out float radius)
        {
            var root = GameStateView.FieldPoint(a.Position);
            direction = Vector3.forward; centre = root; radius = 0;
            // the meshes say where the body is (a skeleton may hold bones far from it)
            bool any = false;
            Bounds box = default;
            foreach (var part in model.Parts)
            {
                if (part.Renderer == null || !part.Renderer.enabled) continue;
                if (any) box.Encapsulate(part.Renderer.bounds); else { box = part.Renderer.bounds; any = true; }
            }
            if (!any) return false;
            Vector3 min = box.min, max = box.max, size = box.size;
            float h = size.y, w = Mathf.Max(size.x, size.z);
            centre = box.center;
            // the party's own are people whatever their pose; anything else is framed by its shape
            bool person = b.Index < 8;
            int bones = a.Bones.Count;
            if (person)
            {
                // The head's bones are found once, in the pose the model was bound in, and followed from then on:
                // a leap, a raised arm or a fall keeps the face in the picture.
                if (list.Head == -2) { FindHead(model, list, a); list.Height = Mathf.Max(h, w); }
                if (list.HeadBone != null && list.CrownBone != null)
                {
                    // the bones as the model is posed this frame (between two of the game's poses), not the
                    // newest snapshot's: in a fast move those are further apart than the picture is wide
                    radius = .19f * list.Height;
                    centre = .5f * (list.HeadBone.position + list.CrownBone.position) - .22f * radius * Vector3.up;
                }
                else radius = .36f * size.magnitude;
            }
            else if (h > 1.35f * w)
            {
                // head and shoulders: the bones near the top say where the head is
                radius = Mathf.Max(.30f * h, .50f * w);
                float top = min.y, band;
                for (int i = 0; i < bones; i++)
                {
                    var p = GameStateView.BonePoint(a.World, a.Bones[i].Matrix);
                    if (box.Contains(p) && p.y > top) top = p.y;
                }
                if (top <= min.y) top = max.y;
                band = top - .12f * h;
                Vector3 sum = Vector3.zero; int n = 0;
                for (int i = 0; i < bones; i++)
                {
                    var p = GameStateView.BonePoint(a.World, a.Bones[i].Matrix);
                    if (box.Contains(p) && p.y >= band) { sum += p; n++; }
                }
                if (n > 0) centre = sum / n;
                centre.y = top - .50f * radius;
            }
            // all of it: a little inside its box, whose corners a body does not reach
            else radius = .30f * size.magnitude;
            if (!(radius > 1e-3f) || float.IsNaN(centre.x + centre.y + centre.z)) return false;

            // its opponents' side
            Vector3 toward = Vector3.zero; int others = 0;
            for (int i = 0; i < v.BattlerCount; i++)
            {
                var o = v.Battlers[i];
                if (o.Monster == b.Monster || o.Slot < 0 || !o.Shown || o.Dead) continue;
                foreach (var other in s.Actors)
                    if (other.Slot == o.Slot) { toward += GameStateView.FieldPoint(other.Position); others++; break; }
            }
            Vector3 flat = others > 0 ? toward / others - root : Ui.Camera != null ? Ui.Camera.transform.position - root : Vector3.forward;
            flat.y = 0;
            flat = flat.sqrMagnitude < 1e-6f ? Vector3.forward : flat.normalized;
            flat = Quaternion.AngleAxis(24, Vector3.up) * flat;
            direction = flat * Mathf.Cos(8 * Mathf.Deg2Rad) + Vector3.up * Mathf.Sin(8 * Mathf.Deg2Rad);
            return true;
        }
    }
}
