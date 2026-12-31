// FFXU (lane B600, mp-figures): draws the figures mods show beside the leader (RemoteFigures). Each is a party member's
// field model of its own, played out from its received poses (RemoteFigurePlayout) and moved with the member's own
// stand, walk and run clips at the game's rate, every frame between clip frames and faded over a change of move by the
// walking model's code (WalkFigurePose). Feet stand on the room's walk mesh. Nothing here is an actor of the game.
//   Remastered: the HD field model while high-detail field models are on, else the standard one, with smooth hands and
//   the look's hair. Classic: the standard model, as the game draws it. Both take the look's own lighting and shadows
//   from their materials and renderers, as every other character model.
// Lane mp-fiends-host: a figure can be a fiend, a monster's model in the motion it stands in (FiendStance), the same in both
// looks. It keeps to its stance on the way: only three monsters' files name a walk (m112, m124, m250), and those are not
// played. Its lowest point rests on the ground (FiendSeat), its model is one of the few kept (FiendModels). One whose model
// the game does not have, or that cannot be made, is a mark on the ground.
#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FFXU.Api;
using FFXU.Runtime.Field.ClickToMove;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.PartyPicker;
using UnityEngine;
using UnityEngine.UIElements;
using Camera = UnityEngine.Camera;

namespace FFXU.Runtime.Field
{
    // after StateView3D (100), the camera modes (120) and the mods (150): a pose a mod passes on is drawn in the same frame,
    // so in a new room the figures come with the room and not a frame behind it (lane mp-figures-polish)
    [DefaultExecutionOrder(152)]
    internal sealed class RemoteFigureStage : MonoBehaviour
    {
        internal static RemoteFigureStage? Instance { get; private set; }

        /// <summary>One loaded character model; a figure keeps the last one drawn while another loads.</summary>
        private sealed class Body
        {
            public readonly int Member;
            public readonly string Model, Clips;
            /// <summary>The model whose groups the clips are read from (<see cref="WalkModel.MotionsOf"/>).</summary>
            public readonly string Motions;
            public Task<ClassicLibrary.Asset?>? Load, ClipLoad;
            public Task<ClassicLibrary.Instance?>? Make;
            public ClassicLibrary.Instance? Instance;
            public StateView3D.BoneDriver? Bones;
            public readonly WalkFigurePose Pose = new WalkFigurePose();
            public readonly SkinMirrorCull Cull = new SkinMirrorCull();
            public ulong Hidden;
            /// <summary>The top of the head over the root, measured once in its first pose.</summary>
            public float Height;
            public bool Failed;
            /// <summary>A fiend's (lane mp-fiends-host): the motion it stands in, null for its rest pose, and the elements its
            /// rigid parts belong to.</summary>
            public ReserveIdle.Clip? Stance;
            /// <summary>The fiend's loaded model, shared with the others of its kind, and how it stands on the ground.</summary>
            public FiendModels.Model? Shared;
            public FiendSeat? Seat;
            /// <summary>How far the fiend is raised to stand on the ground.</summary>
            public float Raised;
            public Task<ushort[]>? Bases;
            public Body(int member, string model)
            { Member = member; Model = model; Clips = RemoteFigures.StandardModel(member); Motions = WalkModel.MotionsOf(Clips); }
            public Body(string fiend) { Model = Clips = Motions = fiend; }
        }

        private sealed class View
        {
            public readonly RemoteFigure Figure;
            public readonly GameObject Root;
            public Body? Drawn, Next;
            /// <summary>What a member's figure plays.</summary>
            public readonly Moves Moves = new Moves();
            /// <summary>How long a fiend's figure has stood (seconds).</summary>
            public double Elapsed;
            /// <summary>The height the feet are drawn at, the ground's height it follows, and where the figure was then.</summary>
            public float Feet, GroundWas;
            public Vector3 AtWas;
            public readonly RemoteFigureFloor Ground = new RemoteFigureFloor();
            /// <summary>The HD model that could not be made for this figure: the standard one is drawn instead.</summary>
            public string Broken = "";
            public bool WasShown;
            /// <summary>The name tag, made and laid out before the figure is first shown.</summary>
            public RemoteFigureLabel? Tag;
            public readonly RemoteFigureTag Place = new RemoteFigureTag();
            /// <summary><see cref="Place"/> is among the tags arranged on the screen.</summary>
            public bool Arranged;
            /// <summary>Just over the hair on the screen, where the tag hangs unmoved and the line from a moved one ends.</summary>
            public Vector2 Over;
            /// <summary>The mark that stands for a fiend without a model.</summary>
            public WalkMarker? Mark;
            private static int _made;
            public View(RemoteFigure figure, Transform parent)
            {
                Figure = figure;
                if (figure.Fiend != 0) Elapsed = _made++ % 16 * 0.37; // a pack does not breathe as one
                Root = new GameObject("Remote figure");
                Root.transform.SetParent(parent, false);
                Root.SetActive(false);
            }
        }

        /// <summary>Which of its member's clips a figure plays, and how far it is in it.</summary>
        internal sealed class Moves
        {
            public WalkModel.Move Move { get; private set; } = WalkModel.Move.None;
            public ReserveIdle.Clip? Clip { get; private set; }
            /// <summary>Seconds of the clip played since it began.</summary>
            public double Elapsed { get; private set; }
            /// <summary>The model <see cref="Clip"/> is of: a clip never plays on another member's bones.</summary>
            private string _model = "";

            /// <summary>
            /// A frame of <paramref name="dt"/> seconds in which <paramref name="member"/>, whose standard model is
            /// <paramref name="model"/>, makes <paramref name="move"/> (its clips in the groups of <paramref name="motions"/>). The
            /// last clip goes on while a new one is read; false while there is none at all.
            /// </summary>
            public bool Step(int member, string model, string motions, WalkModel.Move move, float dt)
            {
                if (_model != model) Clip = null;
                if ((move != Move || Clip == null)
                    && ReserveIdle.TryClip(model, motions, Motion(member, move), out var clip) && clip != null)
                {
                    bool steps = Clip != null && Move != WalkModel.Move.Stand && move != WalkModel.Move.Stand;
                    // walk to run keeps the foot that is forward: the same share of the loop
                    Elapsed = steps ? RemoteFigures.ClipSeconds(Elapsed, Clip!.Length) / Clip.Length * clip.Length : 0.0;
                    Clip = clip;
                    _model = model;
                    Move = move;
                }
                else Elapsed += dt * WalkModel.MoveRate(member, Move);
                return Clip != null;
            }
        }

        private readonly List<View> _views = new List<View>(RemoteFigures.MaxTotal + RemoteFigures.MaxFiends);
        private readonly WalkModel.Gate _gate = new WalkModel.Gate();
        private readonly HiddenParts _parts = new HiddenParts();
        private readonly CancellationTokenSource _quit = new CancellationTokenSource();
        private readonly List<HudKeepOut> _keepOuts = new List<HudKeepOut>(8);
        private readonly List<RemoteFigureTag> _arranged = new List<RemoteFigureTag>(RemoteFigures.MaxTotal + RemoteFigures.MaxFiends);
        private readonly List<Rect> _taken = new List<Rect>(9);
        private readonly Plane[] _planes = new Plane[6];
        private VisualElement? _tags;
        private int _room = int.MinValue;
        private bool _reported;
        /// <summary>A fiend's model was begun this frame: the next one's waits for the next frame, so a pack does not cost one.</summary>
        private bool _begun;
        /// <summary>The fiends' models, of the library they were loaded with.</summary>
        private FiendModels? _models;
        /// <summary>Time spent this frame on finding how new fiends stand (stopwatch ticks), and what a frame has for it: one
        /// pose of the largest model may take longer, and is the frame's only one then.</summary>
        private long _seating;
        private static readonly long MostSeating = System.Diagnostics.Stopwatch.Frequency / 500; // 2 ms

        /// <summary>Figures whose model was posed and shown last frame (the self-checks and the cost report).</summary>
        internal int ShownCount { get; private set; }

        internal static void Ensure()
        {
            if (Instance != null) { Instance.enabled = true; return; }
            var go = new GameObject("Remote figures");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<RemoteFigureStage>();
            go.AddComponent<RemoteFigureTagCover>();
        }

        private void LateUpdate()
        {
            long probe = BenchProbe.Begin();
            try { Tick(); }
            catch (Exception e)
            {
                // one line, not one a frame; the figures are dropped rather than left half posed
                if (!_reported) { _reported = true; Debug.LogException(e); }
                for (int i = 0; i < _views.Count; i++) Hide(_views[i]);
            }
            finally { BenchProbe.End("figures/total", probe); }
        }

        private void Tick()
        {
            ShownCount = 0;
            _begun = false;
            _seating = 0;
            SyncViews();
            if (_views.Count == 0)
            {
                _tags?.RemoveFromHierarchy();
                _tags = null;
                _gate.Reset();
                _room = int.MinValue;
                if (!GiveBack()) enabled = false; // Ensure wakes it with the next figure
                return;
            }
            var host = GameHost.Instance;
            var world = StateView3D.Instance;
            if (host == null || !host.Started || world == null || world.Library is not { Open: true } library || host.View.Current is not { } s)
            {
                _gate.Reset(); // no game: the next one starts over
                for (int i = 0; i < _views.Count; i++) Hide(_views[i]);
                return;
            }
            if (_models == null || !_models.Of(library)) RenewModels(library);
            _models!.Step();
            var scene = Read(host, world, s);
            if (scene.Room != _room)
            {
                _room = scene.Room;
                // what was received in another room is history; poses that already name this one stay
                for (int i = 0; i < _views.Count; i++)
                {
                    var p = _views[i].Figure.Playout;
                    if (p.Count > 0 && p.Newest.Room != _room) p.Clear();
                }
            }
            bool field = RemoteFigures.FieldShows(scene) && !world.HideCharacters;
            if (field) Rooms3D.WalkMeshFloor.Tick(s.World.Level, s.World.Map, false);
            bool highDetail = Looks.ModelDetail.ModelDetailSettings.HighDetailFieldEnabled;
            double now = RemoteFigures.NowMs;
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.25f);
            // the camera is this frame's: every camera mode has placed it by now (see the execution order)
            var camera = StateView3D.ClassicCamera;
            if (camera != null) GeometryUtility.CalculateFrustumPlanes(camera, _planes);
            var planes = camera != null ? _planes : null;
            for (int i = 0; i < _views.Count; i++)
            {
                var v = _views[i];
                bool fiend = v.Figure.Fiend != 0;
                if (fiend) AdvanceFiend(v, _models); else Advance(v, library, highDetail);
                if (!field || !RemoteFigures.Shown(v.Figure, scene) || !(fiend ? DrawFiend(v, planes, now, dt) : Draw(v, library, planes, now, dt))) Hide(v);
                else ShownCount++;
            }
            PlaceTags(scene, host, camera, dt);
        }

        private RemoteFigures.Scene Read(GameHost host, StateView3D world, Snapshot s)
        {
            var w = s.World;
            bool battle = w.Battle || Looks.ModelDetail.ModelDetailSettings.IsBattleLevel(w.Level) || MessageView.IsBlitzEvent(w.Event);
            bool pcMenu = Ui.Instance is { Pause: { Blocking: true } };
            bool nameEntry = Ui.Instance is { NameEntry: { Open: true } };
            return new RemoteFigures.Scene
            {
                Room = w.Map,
                FieldRoom = SceneHold.FieldRoom(w.Level) && world.MapLevel == w.Level,
                Loading = w.MapLoading || w.SceneLoading || w.MapChange,
                Battle = battle,
                Playing = Playing(_gate, w, battle, host.View.Cut, s.Update),
                Covered = Media.MovieView.Instance is { IsActive: true } || (s.Menus.MainMask != 0 && !s.Menus.EscMenu)
                    || s.SphereGrid.Open || host.Game?.SaveScreen > 0 || nameEntry,
                Overlaid = pcMenu || s.Menus.EscMenu || RoomMap.MapView.Active || StateOverlay.FullOpen,
            };
        }

        /// <summary>
        /// Whether the field is the player's (<see cref="WalkModel.Gate"/>). A save load starts its room over, as for the
        /// leader (StateView3D.DecideWalk): from the moment the game took the load until its cover goes, nothing of the gate
        /// is kept and only the player's control counts, or a save made in a scene would show the figures standing in it. A
        /// load only asked for may still be refused and leaves the room as it is. The gate is not stepped under the cover, so
        /// the first look after it is a fresh one, also within the same game update.
        /// </summary>
        internal static bool Playing(WalkModel.Gate gate, World w, bool battle, bool cut, uint update)
        {
            bool control = SceneHold.PlayerControl(w);
            if (Saves.LoadCover.Rule is { Active: true, Asked: false })
            {
                gate.Reset();
                return control && !battle && !w.MapChange;
            }
            return gate.Step(control, battle, w.MapChange, w.Level, cut, w.Fading, update, 0u);
        }

        private void SyncViews()
        {
            for (int i = _views.Count - 1; i >= 0; i--)
                if (_views[i].Figure.Removed) { Unarrange(_views[i]); Destroy(_views[i]); _views.RemoveAt(i); }
            var all = RemoteFigures.All;
            for (int i = 0; i < all.Count; i++)
            {
                bool has = false;
                for (int k = 0; k < _views.Count && !has; k++) has = ReferenceEquals(_views[k].Figure, all[i]);
                if (!has) _views.Add(new View(all[i], transform));
            }
        }

        // ---- the model ---------------------------------------------------------------------------------------------

        /// <summary>Loads the model the figure wants beside the one it shows, and swaps when it can be posed.</summary>
        private void Advance(View v, ClassicLibrary library, bool highDetail)
        {
            int member = v.Figure.Model;
            if (!highDetail) v.Broken = ""; // turned on again, it is tried again
            string want = RemoteFigures.WantedModel(member, highDetail,
                library.Failed("chr", RemoteFigures.DrawnModel(member, highDetail)), v.Broken);
            if (v.Drawn != null && v.Drawn.Model == want)
            {
                if (v.Next != null) { Drop(v.Next); v.Next = null; }
                return;
            }
            if (v.Next == null || v.Next.Model != want)
            {
                if (v.Next != null) Drop(v.Next);
                v.Next = new Body(member, want);
            }
            var b = v.Next;
            if (b.Failed) return;
            if (b.Make != null)
            {
                if (!b.Make.IsCompleted) return;
                var done = b.Make;
                b.Make = null;
                if (!done.IsCompletedSuccessfully || done.Result is not { } made) { Fail(v, b); return; }
                Take(v, b, made, library);
                return;
            }
            if (library.Failed("chr", b.Model) || library.Failed("chr", b.Clips)) { Fail(v, b); return; }
            b.Load ??= library.Load("chr", b.Model, quiet: true);
            // the clips are the standard model's: its skeleton is read from its imported file
            if (b.Clips != b.Model) b.ClipLoad ??= library.Load("chr", b.Clips, quiet: true);
            // its three clips too, so neither the first frame nor the first step waits for one
            bool clips = ReserveIdle.TryClip(b.Clips, b.Motions, Motion(member, WalkModel.Move.Stand), out _)
                & ReserveIdle.TryClip(b.Clips, b.Motions, Motion(member, WalkModel.Move.Walk), out _)
                & ReserveIdle.TryClip(b.Clips, b.Motions, Motion(member, WalkModel.Move.Run), out _);
            if (!clips || b.Load is not { IsCompleted: true } || (b.Clips != b.Model && b.ClipLoad is not { IsCompleted: true })) return;
            if (b.Load.IsCompletedSuccessfully && b.Load.Result is { } asset)
                b.Make = asset.Instantiate(v.Root.transform, _quit.Token, drapeCloth: true, waitHair: false);
            else Fail(v, b);
        }

        /// <summary>A model that cannot be drawn: an HD one gives way to the standard one, a standard one is final.</summary>
        private static void Fail(View v, Body b)
        {
            b.Failed = true;
            Debug.LogWarning("FFXU: a remote figure's model " + b.Model + " could not be made"
                + (b.Model != b.Clips ? "; the standard one is drawn" : "; the figure is not drawn"));
            if (b.Model == b.Clips) return;
            v.Broken = b.Model;
            Drop(b);
            if (ReferenceEquals(v.Next, b)) v.Next = null;
        }

        /// <summary>
        /// A fiend's model beside the one shown, as <see cref="Advance"/>: its file, the motion it stands in and where its rigid
        /// parts belong are all there before it is made, and how it stands on the ground before it is shown. Nothing of it is
        /// read before its model's turn comes.
        /// </summary>
        private void AdvanceFiend(View v, FiendModels models)
        {
            string want = RemoteFigures.FiendModel(v.Figure.Fiend);
            if (v.Drawn != null && v.Drawn.Model == want)
            {
                if (v.Next != null) { Drop(v.Next); v.Next = null; }
                return;
            }
            if (v.Next == null || v.Next.Model != want)
            {
                if (v.Next != null) Drop(v.Next);
                v.Next = new Body(want) { Shared = models.Take(want) };
            }
            var b = v.Next;
            if (b.Failed || b.Shared is not { } model) return;
            if (b.Make != null)
            {
                if (!b.Make.IsCompleted) return;
                var done = b.Make;
                b.Make = null;
                if (!done.IsCompletedSuccessfully || done.Result is not { } made) { FailFiend(v, b); return; }
                Put(v, b, made);
                if (b.Bones!.RigidCount > 0 && b.Bases is { IsCompletedSuccessfully: true } bases) b.Bones.AttachClipBases(bases.Result);
                b.Seat = model.SeatFor(b.Stance);
            }
            if (b is { Instance: { } instance, Bones: { } bones, Seat: { } seat })
            {
                while (!seat.Done)
                {
                    if (_seating >= MostSeating) return;
                    long from = System.Diagnostics.Stopwatch.GetTimestamp();
                    seat.Step(instance, bones);
                    _seating += System.Diagnostics.Stopwatch.GetTimestamp() - from;
                }
                b.Raised = seat.Raise;
                b.Height = seat.Height;
                instance.Root.transform.localPosition = new Vector3(0f, b.Raised, 0f);
                Swap(v, b, instance);
                return;
            }
            if (model.Failed) { FailFiend(v, b); return; }
            if (model.Waiting) return;
            b.Bases ??= PartyPickerStage.LoadModelBasesAsync(b.Model);
            bool stance = FiendStance.TryRead(v.Figure.Fiend, out b.Stance);
            if (!stance || _begun || model.Asset is not { } asset || !b.Bases.IsCompleted) return;
            _begun = true;
            b.Make = asset.Instantiate(v.Root.transform, _quit.Token, drapeCloth: true, waitHair: false);
        }

        /// <summary>No figure is left: gives the fiends' models back; true while one is still being read or made.</summary>
        private bool GiveBack()
        {
            if (_models == null) return false;
            if (StateView3D.Instance is { Library: { Open: true } library } && _models.Of(library))
            {
                _models.Step();
                _models.Forget();
                return _models.Importing + _models.Kept > 0;
            }
            _models.Dispose(); // the game they came from is gone
            _models = null;
            return false;
        }

        /// <summary>A new game has a new library: the fiends are loaded again from that one.</summary>
        private void RenewModels(ClassicLibrary library)
        {
            for (int i = 0; i < _views.Count; i++)
            {
                var v = _views[i];
                if (v.Figure.Fiend == 0) continue;
                if (v.Drawn != null) Drop(v.Drawn);
                if (v.Next != null) Drop(v.Next);
                v.Drawn = v.Next = null;
            }
            _models?.Dispose();
            _models = new FiendModels(new FiendModels.OfLibrary(library));
        }

        private static readonly HashSet<string> Missing = new HashSet<string>();

        /// <summary>A fiend the game has no model of, or one that cannot be made: from now on a mark stands for it.</summary>
        private static void FailFiend(View v, Body b)
        {
            b.Failed = true;
            b.Shared?.Release();
            b.Shared = null;
            if (v.Drawn != null) Drop(v.Drawn);
            v.Drawn = null;
            if (Missing.Add(b.Model)) Debug.LogWarning("FFXU: a mod's fiend " + b.Model + " has no model that can be made; a mark is drawn");
        }

        /// <summary>Hangs a made model under the figure's root and reads its bones.</summary>
        private static void Put(View v, Body b, ClassicLibrary.Instance made)
        {
            b.Instance = made;
            var t = made.Root.transform;
            t.SetParent(v.Root.transform, false);
            t.localPosition = Vector3.zero;
            t.localRotation = Quaternion.Euler(0f, 0f, 180f); // the exporter's FlipXY, as StateView3D
            t.localScale = Vector3.one;
            b.Bones = new StateView3D.BoneDriver(made);
        }

        /// <summary>Shows a model that can be posed in place of the last one.</summary>
        private static void Swap(View v, Body b, ClassicLibrary.Instance made)
        {
            made.Root.SetActive(true);
            if (v.Drawn != null) Drop(v.Drawn);
            v.Drawn = b;
            v.Next = null;
        }

        private void Take(View v, Body b, ClassicLibrary.Instance made, ClassicLibrary library)
        {
            Put(v, b, made);
            if (b.Model != b.Clips)
            {
                // its pose first: the model drawn now is given up only for one that can move
                b.Pose.Bind(made, b.Bones!.BoneCount);
                b.Pose.Build(b.Clips, b.Model, b.Bones, library);
                if (b.Pose.Pose == null) { Fail(v, b); return; }
            }
            b.Hidden = _parts.Apply(made, WalkModel.WalkerHiddenParts(b.Model, ownMove: true), 0UL);
            Swap(v, b, made);
        }

        private static void Drop(Body b)
        {
            var shared = b.Shared;
            b.Shared = null;
            if (b.Make != null && SynchronizationContext.Current != null)
            {
                var last = shared; // let go of only when the instance being made of it is gone
                shared = null;
                b.Make.ContinueWith(t =>
                {
                    if (t.IsCompletedSuccessfully && t.Result is { } late) { late.DisposeCloth(); DestroyObject(late.Root); }
                    last?.Release();
                }, TaskScheduler.FromCurrentSynchronizationContext());
            }
            b.Make = null;
            b.Cull.Dispose();
            if (b.Instance != null) { b.Instance.DisposeCloth(); DestroyObject(b.Instance.Root); b.Instance = null; }
            b.Bones = null;
            shared?.Release();
        }

        private static void DestroyObject(UnityEngine.Object? o)
        {
            if (o == null) return;
            if (Application.isPlaying) Destroy(o); else DestroyImmediate(o);
        }

        // ---- the picture -------------------------------------------------------------------------------------------

        /// <summary>Places and poses the figure for this frame; false while its model or clip is not there yet, and outside
        /// the picture, where only its time goes on.</summary>
        private static bool Draw(View v, ClassicLibrary library, Plane[]? planes, double now, float dt)
        {
            if (v.Drawn is not { Instance: { } instance, Bones: { BoneCount: > 0 } bones } body) return false;
            if (!v.Figure.Playout.Sample(now, out var s)) return false;

            bool cut = s.Snapped || !v.WasShown;
            if (!v.Moves.Step(body.Member, body.Clips, body.Motions, RemoteFigures.MoveFor(s), dt)) return false;
            var clip = v.Moves.Clip!;

            // before the look at the picture: the ground a figure walks on is followed out of it and back
            var feet = Stand(v, s, cut, dt);
            if (!InView(planes, feet)) return false;
            v.Root.transform.SetPositionAndRotation(feet, RemoteFigures.Turn(s.Facing));

            double time = now / 1000.0;
            float seconds = RemoteFigures.ClipSeconds(v.Moves.Elapsed, clip.Length);
            var pose = body.Pose;
            pose.Bind(instance, bones.BoneCount);
            if (body.Model != body.Clips)
            {
                pose.Build(body.Clips, body.Model, bones, library);
                if (pose.Pose == null) return false;
            }
            pose.Show(Motion(body.Member, v.Moves.Move), body.Clips, cut, time, WalkModel.FadeSeconds(0));
            if (pose.Pose != null) pose.Pose.Evaluate(clip, seconds, bones);
            else bones.Play(clip, seconds); // its own model: the clip's bones are its own
            pose.Finish(bones, time);

            StageDetailSync.Sync(instance, out _);
            body.Cull.Sync(instance, maybeBoneMirrored: bones.HasMirroredBone);
            if (!v.Root.activeSelf) v.Root.SetActive(true);
            if (body.Height <= 0f) body.Height = HeightOf(v.Root.transform, instance, bones);
            v.WasShown = true;
            return true;
        }

        /// <summary>Where the figure's feet are this frame, on the ground under it.</summary>
        private static Vector3 Stand(View v, in RemoteFigureState s, bool cut, float dt)
        {
            var at = GameStateView.FieldPoint(s.Position);
            float ground = v.Ground.Stand(at, s.Snapped);
            v.Feet = cut ? ground : RemoteFigures.FloorStep(v.Feet, v.GroundWas, ground, Vector3.Distance(at, v.AtWas), dt);
            v.GroundWas = ground;
            v.AtWas = at;
            return new Vector3(at.x, v.Feet, at.z);
        }

        /// <summary>The size of the mark that stands for a fiend without a model, and its tag's height over the ground.</summary>
        private const float MarkRadius = 6f, MarkTag = 12f;

        /// <summary>As <see cref="Draw"/>, for a fiend: its place the same way, its pose its stance, at the game's rate.</summary>
        private static bool DrawFiend(View v, Plane[]? planes, double now, float dt)
        {
            if (v.Drawn == null && v.Next is not { Failed: true }) return false; // its model is still being read
            if (!v.Figure.Playout.Sample(now, out var s)) return false;
            v.Elapsed += dt;
            var feet = Stand(v, s, s.Snapped || !v.WasShown, dt);
            var turn = RemoteFigures.Turn(s.Facing);
            var body = v.Drawn;
            if (!(body != null ? InView(planes, feet + new Vector3(0f, body.Raised, 0f), turn, body.Instance) : InView(planes, feet))) return false;
            v.Root.transform.SetPositionAndRotation(feet, turn);
            if (!v.Root.activeSelf) v.Root.SetActive(true);
            v.WasShown = true;
            if (body is not { Instance: { } instance, Bones: { } bones })
            {
                (v.Mark ??= new WalkMarker(v.Root.transform, "FFXU fiend mark")).Show(feet, MarkRadius, true, Looks.LiveLook.Classic, dt);
                return true;
            }
            v.Mark?.Hide();
            PoseFiend(bones, body.Stance, v.Elapsed);
            StageDetailSync.Sync(instance, out _);
            body.Cull.Sync(instance, maybeBoneMirrored: bones.HasMirroredBone);
            return true;
        }

        /// <summary>Poses a fiend's bones as its stance has them <paramref name="elapsed"/> seconds after it began, between the
        /// clip's frames; without one they stay in their rest pose.</summary>
        internal static void PoseFiend(StateView3D.BoneDriver bones, ReserveIdle.Clip? stance, double elapsed)
        {
            if (stance != null) bones.Play(stance, RemoteFigures.ClipSeconds(elapsed, stance.Length));
        }

        /// <summary>The same for a model of any size: by its own bounds when they are known.</summary>
        internal static bool InView(Plane[]? planes, Vector3 at, Quaternion turn, ClassicLibrary.Instance? model) =>
            planes == null || (model is { HasLocalBounds: true }
                ? GameStateView.InPaddedFrustum(planes, at, turn, Vector3.one, model.LocalBounds) : GameStateView.InPaddedFrustum(planes, at));

        /// <summary>Whether a figure standing at <paramref name="at"/> can be seen: the box the game's own characters are
        /// tested with, wide enough for its shadow; every place without a camera.</summary>
        internal static bool InView(Plane[]? planes, Vector3 at) => planes == null || GameStateView.InPaddedFrustum(planes, at);

        private static Vector3[] _near = new Vector3[48];

        /// <summary>
        /// The walk mesh's height at a point's x and z, the floor the game stands its characters on: of several within
        /// <see cref="RemoteFigures.FloorReach"/> up or down, the one nearest the point (under a low bridge the ground,
        /// on it the bridge). The drawn floor beside it (plating over the walk mesh, for cloth) is left out: the leader's
        /// feet are not on that either.
        /// </summary>
        internal static bool FloorNear(Vector3 at, out float y)
        {
            int n = RemoteFigureFloor.Gather(at, 0.05f, RemoteFigures.FloorReach, ref _near);
            return RemoteFigureFloor.Nearest(_near, n, at, out y);
        }

        /// <summary>The member's own motion number for a move (<see cref="WalkModel.MoveSets"/>).</summary>
        internal static int Motion(int member, WalkModel.Move move)
        {
            var sets = WalkModel.MoveSets;
            for (int i = 0; i < sets.Length; i++) if (sets[i].Character == member) return sets[i].Number(move);
            return 0;
        }

        /// <summary>Self-check: <paramref name="figure"/>'s model and the height its feet were put at, while it is drawn.</summary>
        internal bool DrawnForTest(RemoteFigure figure, out ClassicLibrary.Instance? model, out float feet)
        {
            model = null;
            feet = 0f;
            for (int i = 0; i < _views.Count; i++)
                if (ReferenceEquals(_views[i].Figure, figure) && _views[i].WasShown) { model = _views[i].Drawn?.Instance; feet = _views[i].Feet; }
            return model != null;
        }

        private static Mesh? _bake;
        private static readonly List<Vector3> _baked = new List<Vector3>();

        /// <summary>The top of the drawn model over its root in its present pose, hair and parts without a skin and all: the bones
        /// say little of it (some models' highest is the neck's, others' a hairpin's). They stand in for a mesh that cannot be read.</summary>
        internal static float HeightOf(Transform root, ClassicLibrary.Instance model, StateView3D.BoneDriver bones)
        {
            float low = 0f, top = 0f, foot = root.position.y;
            for (int i = 0; i < model.Parts.Count; i++) Reach(model.Parts[i].Renderer, foot, ref low, ref top);
            if (top > 0f) return top;
            for (int i = 0; i < bones.BoneCount; i++)
                if (bones.BoneTransform(i) is { } t && t != null) top = Mathf.Max(top, t.position.y - foot);
            return top;
        }

        /// <summary>How far a skin's highest vertex is over <paramref name="foot"/> as its bones pose it now; 0 for one not drawn.</summary>
        internal static float SkinTop(SkinnedMeshRenderer skin, float foot)
        {
            float low = 0f, top = 0f;
            Reach(skin, foot, ref low, ref top);
            return top;
        }

        /// <summary>
        /// Widens <paramref name="low"/> and <paramref name="high"/>, heights over <paramref name="foot"/>, to hold every vertex of a
        /// part as it is posed now, with a skin or without. A part that is not drawn, and a vertex that is nowhere, count for nothing.
        /// </summary>
        internal static void Reach(Renderer part, float foot, ref float low, ref float high)
        {
            if (part == null || !part.enabled) return;
            Matrix4x4 m;
            if (part is SkinnedMeshRenderer skin)
            {
                if (skin.sharedMesh == null) return;
                _bake ??= new Mesh { name = "FFXU figure height", hideFlags = HideFlags.HideAndDontSave };
                _bake.Clear();
                skin.BakeMesh(_bake, true);
                _bake.GetVertices(_baked);
                // BakeMesh(useScale) writes the renderer's local space with its scale applied
                m = Matrix4x4.TRS(skin.transform.position, skin.transform.rotation, Vector3.one);
            }
            else
            {
                if (!part.TryGetComponent<MeshFilter>(out var filter) || filter.sharedMesh == null || !filter.sharedMesh.isReadable) return;
                filter.sharedMesh.GetVertices(_baked);
                m = part.transform.localToWorldMatrix;
            }
            float x1 = m.m10, y1 = m.m11, z1 = m.m12, w1 = m.m13 - foot;
            for (int i = 0; i < _baked.Count; i++)
            {
                var p = _baked[i];
                float y = x1 * p.x + y1 * p.y + z1 * p.z + w1;
                if (!float.IsFinite(y)) continue;
                if (y < low) low = y;
                if (y > high) high = y;
            }
        }

        private static void Hide(View v)
        {
            if (v.Root != null && v.Root.activeSelf) v.Root.SetActive(false);
            v.WasShown = false;
            v.Drawn?.Pose.Drop();
            v.Tag?.See(false);
        }

        // ---- the name tags -----------------------------------------------------------------------------------------

        /// <summary>The opacity the tags' layer was last given.</summary>
        private float _tagsSeen = 1f;

        /// <summary>
        /// Dims every tag by as much as the picture under it is covered (<paramref name="cover"/>, 0 to 1), and takes them off
        /// under a full cover. The figures stay posed: the cover lies over them, and they come with the room as it lifts.
        /// </summary>
        internal static void CoverTags(VisualElement? tags, float cover, ref float seen)
        {
            float now = 1f - Mathf.Clamp01(cover);
            if (tags == null || now == seen) return;
            seen = now;
            tags.style.opacity = now; // not visibility: a tag's own would show it all the same
        }

        /// <summary>Called by <see cref="RemoteFigureTagCover"/>, when the frame's covers are decided.</summary>
        internal void CoverTags(float cover) => CoverTags(_tags, cover, ref _tagsSeen);

        /// <summary>From the top of the hair to the tag (world units): room for the step's bob.</summary>
        private const float TagGap = 1f;
        /// <summary>The most of it on the screen (panel units): beside the camera a world unit is hundreds of pixels (lane B617).</summary>
        internal const float TagGapMost = 6f;

        /// <summary>Where the tag's lower middle goes: over <paramref name="hair"/>, the top of the hair on the panel, towards
        /// <paramref name="lifted"/>, the point <see cref="TagGap"/> over it.</summary>
        internal static Vector2 TagOver(Vector2 hair, Vector2 lifted) =>
            hair + Vector2.ClampMagnitude(lifted - hair, TagGapMost);

        private void PlaceTags(in RemoteFigures.Scene scene, GameHost host, Camera? camera, float dt)
        {
            bool attached = AttachTags();
            // laid out from now on, seen or not, so a tag's size is known in the frame its figure comes
            for (int i = 0; attached && i < _views.Count; i++)
            {
                var v = _views[i];
                if (v.Figure.Name.Length > 0) (v.Tag ??= new RemoteFigureLabel(_tags!)).Look(v.Figure.Name, v.Figure.Color);
            }
            if (camera == null || !attached)
            {
                for (int i = 0; i < _views.Count; i++) { Unarrange(_views[i]); _views[i].Tag?.See(false); }
                return;
            }
            float w = _tags!.layout.width, h = _tags.layout.height;
            _keepOuts.Clear();
            if (ShownCount > 0 && !scene.Overlaid) HudAvoidance.CollectChromeKeepOuts(_tags, false, true, _keepOuts);
            for (int i = 0; i < _views.Count; i++)
            {
                var v = _views[i];
                if (!v.WasShown || !(w > 0f) || !(h > 0f) || !RemoteFigures.TagShown(v.Figure, scene) || !WantTag(v, camera, w, h))
                {
                    Unarrange(v);
                    v.Tag?.See(false);
                }
            }
            if (_arranged.Count == 0) return;
            _taken.Clear();
            for (int i = 0; i < _keepOuts.Count; i++) _taken.Add(_keepOuts[i].Bounds);
            // a tag over the leader's head would read as the leader's name
            if (LeaderHead(host, camera, w, h, out var head)) _taken.Add(head);
            RemoteFigureTag.Arrange(_arranged, _taken, w, h);
            for (int i = 0; i < _views.Count; i++)
                if (_views[i] is { Arranged: true, Tag: { } own } v) v.Place.Step(dt, !own.Seen);
            RemoteFigureTag.Settle(_arranged, _taken, w, h);
            for (int i = 0; i < _views.Count; i++)
            {
                var v = _views[i];
                if (!v.Arranged || v.Tag is not { } tag) continue;
                var place = v.Place;
                if (place.Gone) { tag.See(false); continue; }
                tag.Fade(place.Alpha);
                var at = place.Drawn;
                tag.Place(at.position);
                tag.See(true);
                float length = v.Over.y - at.yMax;
                if (place.Shift < -LineFrom && length > 1f)
                    tag.ShowLine(new Vector2(Mathf.Clamp(v.Over.x, at.xMin + 4f, at.xMax - 4f), at.yMax), length);
                else tag.HideLine();
            }
        }

        /// <summary>A tag moved up this far (pixels) gets a line down to its figure's head.</summary>
        private const float LineFrom = 6f;

        /// <summary>Asks for the figure's tag over its head; false when its head is off the screen or the HUD is there.</summary>
        private bool WantTag(View v, Camera camera, float w, float h)
        {
            var top = v.Root.transform.position + Vector3.up * (v.Drawn?.Height ?? MarkTag);
            if (!TagPlace(camera.WorldToViewportPoint(top), w, h, out var hair)) return false;
            var over = camera.WorldToViewportPoint(top + Vector3.up * TagGap);
            // the free unit can end behind the camera, where its place on the screen says nothing
            v.Over = over.z > 0f ? TagOver(hair, new Vector2(over.x * w, (1f - over.y) * h)) : hair - new Vector2(0f, TagGapMost);
            var size = v.Tag != null ? v.Tag.Size : default;
            if (!(size.x > 0f) || !(size.y > 0f)) return false; // made in this frame: laid out by the next
            var box = RemoteFigureTag.Clamp(TagBox(v.Over, size.x, size.y), w, h);
            if (Covered(box, _keepOuts)) return false;
            v.Place.Wanted = box;
            v.Place.Depth = over.z;
            if (!v.Arranged) { v.Arranged = true; _arranged.Add(v.Place); }
            return true;
        }

        private void Unarrange(View v)
        {
            if (!v.Arranged) return;
            v.Arranged = false;
            v.Place.Leave();
            _arranged.Remove(v.Place);
        }

        /// <summary>Where the party's heads are over their feet (world units), the smallest and the tallest member's.</summary>
        private const float ChinHeight = 13f, CrownHeight = 20f;

        private static bool LeaderHead(GameHost host, Camera camera, float w, float h, out Rect head)
        {
            head = default;
            foreach (var f in host.View.Actors())
            {
                if (!f.Actor.Player || !f.Shown) continue;
                var crown = camera.WorldToViewportPoint(f.Root.Origin + Vector3.up * CrownHeight);
                var chin = camera.WorldToViewportPoint(f.Root.Origin + Vector3.up * ChinHeight);
                if (!TagPlace(crown, w, h, out var top) || !(chin.z > 0f)) return false;
                float high = (1f - chin.y) * h - top.y;
                if (!(high > 0f)) return false;
                head = new Rect(top.x - high * 0.4f, top.y, high * 0.8f, high);
                return true;
            }
            return false;
        }

        /// <summary>A viewport point as the tag's lower middle in a panel of w x h; false behind the camera or off the screen.</summary>
        internal static bool TagPlace(Vector3 viewport, float w, float h, out Vector2 p)
        {
            p = new Vector2(viewport.x * w, (1f - viewport.y) * h);
            return viewport.z > 0f && float.IsFinite(p.x) && float.IsFinite(p.y)
                && viewport.x >= 0f && viewport.x <= 1f && viewport.y >= 0f && viewport.y <= 1f;
        }

        internal static Rect TagBox(Vector2 p, float w, float h)
        {
            if (!(w > 0f)) w = 0f;
            if (!(h > 0f)) h = 0f;
            return new Rect(p.x - w / 2f, p.y - h, w, h);
        }

        internal static bool Covered(Rect box, List<HudKeepOut> keepOuts)
        {
            for (int i = 0; i < keepOuts.Count; i++) if (keepOuts[i].Bounds.Overlaps(box)) return true;
            return false;
        }

        /// <summary>The tags' layer: the panel's first child, so every window, menu and dimmer of the game is over it.</summary>
        private bool AttachTags()
        {
            if (_tags is { panel: not null }) return true;
            if (Ui.Instance is not { } ui || !ui.TryGetComponent<UIDocument>(out var doc) || doc.rootVisualElement is not { } root) return false;
            _tags?.RemoveFromHierarchy();
            _tags = new VisualElement { name = "remote-figure-tags", pickingMode = PickingMode.Ignore };
            _tags.style.position = Position.Absolute;
            _tags.style.left = _tags.style.top = _tags.style.right = _tags.style.bottom = 0;
            root.Insert(0, _tags);
            _tagsSeen = 1f;
            for (int i = 0; i < _views.Count; i++)
            {
                var v = _views[i];
                Unarrange(v);
                v.Tag = null;
            }
            return true;
        }

        private static void Destroy(View v)
        {
            if (v.Drawn != null) Drop(v.Drawn);
            if (v.Next != null) Drop(v.Next);
            v.Drawn = v.Next = null;
            v.Mark?.Dispose();
            v.Mark = null;
            v.Tag?.Remove();
            v.Tag = null;
            DestroyObject(v.Root);
        }

        private void OnDestroy()
        {
            _quit.Cancel();
            for (int i = 0; i < _views.Count; i++) Destroy(_views[i]);
            _views.Clear();
            _models?.Dispose();
            _models = null;
            _tags?.RemoveFromHierarchy();
            _tags = null;
            DestroyObject(_bake);
            _bake = null;
            if (Instance == this) Instance = null;
        }
    }
}
