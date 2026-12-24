// FFXU (lane B600, mp-figures): draws the figures mods show beside the leader (RemoteFigures). Each is a party member's
// field model of its own, played out from its received poses (RemoteFigurePlayout) and moved with the member's own
// stand, walk and run clips at the game's rate, every frame between clip frames and faded over a change of move by the
// walking model's code (WalkFigurePose). Feet stand on the room's walk mesh. Nothing here is an actor of the game.
//   Remastered: the HD field model while high-detail field models are on, else the standard one, with smooth hands and
//   the look's hair. Classic: the standard model, as the game draws it. Both take the look's own lighting and shadows
//   from their materials and renderers, as every other character model.
#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FFXU.Api;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.UIElements;
using Camera = UnityEngine.Camera;

namespace FFXU.Runtime.Field
{
    [DefaultExecutionOrder(130)] // after StateView3D (100) and the camera modes (120), before the mods (150) and the shadows (150, 160)
    internal sealed class RemoteFigureStage : MonoBehaviour
    {
        internal static RemoteFigureStage? Instance { get; private set; }

        /// <summary>One loaded character model; a figure keeps the last one drawn while another loads.</summary>
        private sealed class Body
        {
            public readonly int Member;
            public readonly string Model, Clips;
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
            public Body(int member, string model) { Member = member; Model = model; Clips = RemoteFigures.StandardModel(member); }
        }

        private sealed class View
        {
            public readonly RemoteFigure Figure;
            public readonly GameObject Root;
            public Body? Drawn, Next;
            public WalkModel.Move Move = WalkModel.Move.None;
            public ReserveIdle.Clip? Clip;
            /// <summary>The model <see cref="Clip"/> is of: a clip never plays on another member's bones.</summary>
            public string ClipModel = "";
            public double Elapsed;
            /// <summary>The height the feet are drawn at, the ground's height it follows, and where the figure was then.</summary>
            public float Feet, GroundWas;
            public Vector3 AtWas;
            public readonly RemoteFigureFloor Ground = new RemoteFigureFloor();
            /// <summary>The HD model that could not be made for this figure: the standard one is drawn instead.</summary>
            public string Broken = "";
            public bool WasShown;
            public Label? Tag;
            public string TagText = "";
            public Color32 TagColor;
            public bool TagOn;
            /// <summary>The opacity the tag and its line were last given.</summary>
            public float Alpha = -1f;
            public readonly RemoteFigureTag Place = new RemoteFigureTag();
            /// <summary><see cref="Place"/> is among the tags arranged on the screen.</summary>
            public bool Arranged;
            /// <summary>Just over the hair on the screen, where the tag hangs unmoved and the line from a moved one ends.</summary>
            public Vector2 Over;
            public VisualElement? Line;
            public bool LineOn;
            /// <summary>What the tag and its line were last given: a style is written only when it changes.</summary>
            public bool TagSeen;
            public Vector2 TagAt, LineAt;
            public float LineLength;
            public View(RemoteFigure figure, Transform parent)
            {
                Figure = figure;
                Root = new GameObject("Remote figure");
                Root.transform.SetParent(parent, false);
                Root.SetActive(false);
            }
        }

        private readonly List<View> _views = new List<View>(RemoteFigures.MaxTotal);
        private readonly WalkModel.Gate _gate = new WalkModel.Gate();
        private readonly HiddenParts _parts = new HiddenParts();
        private readonly CancellationTokenSource _quit = new CancellationTokenSource();
        private readonly List<HudKeepOut> _keepOuts = new List<HudKeepOut>(8);
        private readonly List<RemoteFigureTag> _arranged = new List<RemoteFigureTag>(RemoteFigures.MaxTotal);
        private readonly List<Rect> _taken = new List<Rect>(9);
        private readonly Plane[] _planes = new Plane[6];
        private VisualElement? _tags;
        private int _room = int.MinValue;
        private bool _reported;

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
            SyncViews();
            if (_views.Count == 0)
            {
                _tags?.RemoveFromHierarchy();
                _tags = null;
                _gate.Reset();
                _room = int.MinValue;
                enabled = false; // Ensure wakes it with the next figure
                return;
            }
            var host = GameHost.Instance;
            var world = StateView3D.Instance;
            if (host == null || !host.Started || world == null || world.Library is not { Open: true } library || host.View.Current is not { } s)
            {
                for (int i = 0; i < _views.Count; i++) Hide(_views[i]);
                return;
            }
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
                Advance(v, library, highDetail);
                if (!field || !RemoteFigures.Shown(v.Figure, scene) || !Draw(v, library, planes, now, dt)) Hide(v);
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
                Playing = _gate.Step(SceneHold.PlayerControl(w), battle, w.MapChange, w.Level, host.View.Cut, w.Fading, s.Update, 0u),
                Covered = Media.MovieView.Instance is { IsActive: true } || (s.Menus.MainMask != 0 && !s.Menus.EscMenu)
                    || s.SphereGrid.Open || host.Game?.SaveScreen > 0 || nameEntry,
                Overlaid = pcMenu || s.Menus.EscMenu || RoomMap.MapView.Active || StateOverlay.FullOpen,
            };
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
            bool clips = ReserveIdle.TryClip(b.Clips, Motion(member, WalkModel.Move.Stand), out _)
                & ReserveIdle.TryClip(b.Clips, Motion(member, WalkModel.Move.Walk), out _)
                & ReserveIdle.TryClip(b.Clips, Motion(member, WalkModel.Move.Run), out _);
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

        private void Take(View v, Body b, ClassicLibrary.Instance made, ClassicLibrary library)
        {
            b.Instance = made;
            var t = made.Root.transform;
            t.SetParent(v.Root.transform, false);
            t.localPosition = Vector3.zero;
            t.localRotation = Quaternion.Euler(0f, 0f, 180f); // the exporter's FlipXY, as StateView3D
            t.localScale = Vector3.one;
            b.Bones = new StateView3D.BoneDriver(made);
            if (b.Model != b.Clips)
            {
                // its pose first: the model drawn now is given up only for one that can move
                b.Pose.Bind(made, b.Bones.BoneCount);
                b.Pose.Build(b.Clips, b.Model, b.Bones, library);
                if (b.Pose.Pose == null) { Fail(v, b); return; }
            }
            b.Hidden = _parts.Apply(made, WalkModel.WalkerHiddenParts(b.Model, ownMove: true), 0UL);
            made.Root.SetActive(true);
            if (v.Drawn != null) Drop(v.Drawn);
            v.Drawn = b;
            v.Next = null;
        }

        private static void Drop(Body b)
        {
            if (b.Make != null && SynchronizationContext.Current != null)
            {
                b.Make.ContinueWith(t =>
                {
                    if (t.IsCompletedSuccessfully && t.Result is { } late) { late.DisposeCloth(); DestroyObject(late.Root); }
                }, TaskScheduler.FromCurrentSynchronizationContext());
            }
            b.Make = null;
            b.Cull.Dispose();
            if (b.Instance != null) { b.Instance.DisposeCloth(); DestroyObject(b.Instance.Root); b.Instance = null; }
            b.Bones = null;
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

            // the clip: the last one goes on while a new one is read
            var move = RemoteFigures.MoveFor(s);
            bool cut = s.Snapped || !v.WasShown;
            if (v.ClipModel != body.Clips) v.Clip = null;
            if ((move != v.Move || v.Clip == null)
                && ReserveIdle.TryClip(body.Clips, Motion(body.Member, move), out var clip) && clip != null)
            {
                bool steps = v.Clip != null && v.Move != WalkModel.Move.Stand && move != WalkModel.Move.Stand;
                // walk to run keeps the foot that is forward: the same share of the loop
                v.Elapsed = steps ? RemoteFigures.ClipSeconds(v.Elapsed, v.Clip!.Length) / v.Clip.Length * clip.Length : 0.0;
                v.Clip = clip;
                v.ClipModel = body.Clips;
                v.Move = move;
            }
            else v.Elapsed += dt;
            if (v.Clip == null) return false;

            var at = GameStateView.FieldPoint(s.Position);
            // before the look at the picture: the ground a figure walks on is followed out of it and back
            float ground = v.Ground.Stand(at, s.Snapped);
            v.Feet = cut ? ground : RemoteFigures.FloorStep(v.Feet, v.GroundWas, ground, Vector3.Distance(at, v.AtWas), dt);
            v.GroundWas = ground;
            v.AtWas = at;
            var feet = new Vector3(at.x, v.Feet, at.z);
            if (!InView(planes, feet)) return false;
            v.Root.transform.SetPositionAndRotation(feet, RemoteFigures.Turn(s.Facing));

            double time = now / 1000.0;
            float seconds = RemoteFigures.ClipSeconds(v.Elapsed, v.Clip.Length);
            var pose = body.Pose;
            pose.Bind(instance, bones.BoneCount);
            if (body.Model != body.Clips)
            {
                pose.Build(body.Clips, body.Model, bones, library);
                if (pose.Pose == null) return false;
            }
            pose.Show(Motion(body.Member, v.Move), body.Clips, cut, time, WalkModel.FadeSeconds(0));
            if (pose.Pose != null) pose.Pose.Evaluate(v.Clip, seconds, bones);
            else bones.Play(v.Clip, seconds); // its own model: the clip's bones are its own
            pose.Finish(bones, time);

            StageDetailSync.Sync(instance, out _);
            body.Cull.Sync(instance, maybeBoneMirrored: bones.HasMirroredBone);
            if (!v.Root.activeSelf) v.Root.SetActive(true);
            if (body.Height <= 0f) body.Height = HeightOf(v.Root.transform, instance, bones);
            v.WasShown = true;
            return true;
        }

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

        private static Mesh? _bake;
        private static readonly List<Vector3> _baked = new List<Vector3>();

        /// <summary>The top of the drawn model over its root in its present pose, hair and all: the bones say little of
        /// it (some models' highest is the neck's, others' a hairpin's). The bones stand in for a mesh that cannot be read.</summary>
        private static float HeightOf(Transform root, ClassicLibrary.Instance model, StateView3D.BoneDriver bones)
        {
            float top = 0f, foot = root.position.y;
            for (int i = 0; i < model.Parts.Count; i++)
                if (model.Parts[i].Renderer is SkinnedMeshRenderer skin) top = Mathf.Max(top, SkinTop(skin, foot));
            if (top > 0f) return top;
            for (int i = 0; i < bones.BoneCount; i++)
                if (bones.BoneTransform(i) is { } t && t != null) top = Mathf.Max(top, t.position.y - foot);
            return top;
        }

        /// <summary>How far a skin's highest vertex is over <paramref name="foot"/> as its bones pose it now; 0 for one not drawn.</summary>
        internal static float SkinTop(SkinnedMeshRenderer skin, float foot)
        {
            if (skin == null || !skin.enabled || skin.sharedMesh == null) return 0f;
            _bake ??= new Mesh { name = "FFXU figure height", hideFlags = HideFlags.HideAndDontSave };
            _bake.Clear();
            skin.BakeMesh(_bake, true);
            _bake.GetVertices(_baked);
            // BakeMesh(useScale) writes the renderer's local space with its scale applied
            var m = Matrix4x4.TRS(skin.transform.position, skin.transform.rotation, Vector3.one);
            float top = 0f;
            for (int i = 0; i < _baked.Count; i++)
            {
                float y = m.MultiplyPoint3x4(_baked[i]).y - foot;
                if (float.IsFinite(y) && y > top) top = y;
            }
            return top;
        }

        private static void Hide(View v)
        {
            if (v.Root != null && v.Root.activeSelf) v.Root.SetActive(false);
            v.WasShown = false;
            v.Drawn?.Pose.Drop();
            ShowTag(v, false);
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

        private void PlaceTags(in RemoteFigures.Scene scene, GameHost host, Camera? camera, float dt)
        {
            if (camera == null || !AttachTags())
            {
                for (int i = 0; i < _views.Count; i++) { Unarrange(_views[i]); ShowTag(_views[i], false); }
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
                    ShowTag(v, false);
                }
            }
            if (_arranged.Count == 0) return;
            _taken.Clear();
            for (int i = 0; i < _keepOuts.Count; i++) _taken.Add(_keepOuts[i].Bounds);
            // a tag over the leader's head would read as the leader's name
            if (LeaderHead(host, camera, w, h, out var head)) _taken.Add(head);
            RemoteFigureTag.Arrange(_arranged, _taken, w, h);
            for (int i = 0; i < _views.Count; i++)
            {
                var v = _views[i];
                if (!v.Arranged) continue;
                var place = v.Place;
                place.Step(dt, !v.TagOn || !v.TagSeen);
                if (place.Gone)
                {
                    // laid out but unseen: without display it would lose the size it is arranged by
                    SeeTag(v, false);
                    ShowLine(v, false);
                    continue;
                }
                if (place.Alpha != v.Alpha)
                {
                    v.Alpha = place.Alpha > 0.995f ? 1f : place.Alpha;
                    v.Tag!.style.opacity = v.Line!.style.opacity = v.Alpha;
                }
                float y = place.Wanted.y + place.Shift;
                SeeTag(v, true);
                var spot = new Vector2(place.Box.x, y);
                if (spot != v.TagAt) { v.TagAt = spot; v.Tag!.style.translate = new Translate(spot.x, spot.y); }
                ShowTag(v, true);
                float from = y + place.Box.height, length = v.Over.y - from;
                bool line = place.Shift < -LineFrom && length > 1f;
                if (line)
                {
                    spot = new Vector2(Mathf.Clamp(v.Over.x, place.Box.xMin + 4f, place.Box.xMax - 4f), from);
                    if (spot != v.LineAt) { v.LineAt = spot; v.Line!.style.translate = new Translate(spot.x, spot.y); }
                    if (length != v.LineLength) { v.LineLength = length; v.Line!.style.scale = new Scale(new Vector3(1f, length, 1f)); }
                }
                ShowLine(v, line);
            }
        }

        /// <summary>A tag moved up this far (pixels) gets a line down to its figure's head.</summary>
        private const float LineFrom = 6f;

        /// <summary>Asks for the figure's tag over its head; false when its head is off the screen or the HUD is there.</summary>
        private bool WantTag(View v, Camera camera, float w, float h)
        {
            var top = v.Root.transform.position + Vector3.up * v.Drawn!.Height;
            if (!TagPlace(camera.WorldToViewportPoint(top), w, h, out _)) return false;
            var over = camera.WorldToViewportPoint(top + Vector3.up * TagGap);
            v.Over = new Vector2(over.x * w, (1f - over.y) * h);
            var tag = TagOf(v);
            float width = tag.layout.width, height = tag.layout.height;
            if (!(width > 0f) || !(height > 0f))
            {
                // display None has no size: the first frame lays the label out unseen
                SeeTag(v, false);
                Unarrange(v);
                ShowTag(v, true);
                return true;
            }
            var box = RemoteFigureTag.Clamp(TagBox(v.Over, width, height), w, h);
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
                v.Tag = null; v.TagOn = false;
                v.Line = null; v.LineOn = false;
            }
            return true;
        }

        private Label TagOf(View v)
        {
            if (v.Tag == null)
            {
                // rich text off: a name is another player's text and is drawn letter by letter
                v.Tag = new Label { pickingMode = PickingMode.Ignore, enableRichText = false };
                var st = v.Tag.style;
                st.position = Position.Absolute;
                st.left = 0; st.top = 0;
                st.fontSize = 18;
                st.whiteSpace = WhiteSpace.NoWrap;
                st.marginLeft = st.marginRight = st.marginTop = st.marginBottom = 0;
                st.paddingLeft = st.paddingRight = 7; st.paddingTop = st.paddingBottom = 1;
                // a dark plate: a pale name on sand or sky could not be read by its outline alone
                // the panel blends in linear light: at 0.72 red on sunlit sand had a contrast of 1.3, at 0.94 one of 3.6
                st.backgroundColor = new Color(0.02f, 0.04f, 0.08f, 0.94f);
                st.borderTopLeftRadius = st.borderTopRightRadius = st.borderBottomLeftRadius = st.borderBottomRightRadius = 4;
                st.display = DisplayStyle.None;
                _tags!.Add(v.Tag);
                // under every plate: it passes behind the tags between its own and the head
                v.Line = new VisualElement { pickingMode = PickingMode.Ignore };
                var ln = v.Line.style;
                ln.position = Position.Absolute;
                ln.left = 0; ln.top = 0; ln.width = 1; ln.height = 1;
                ln.transformOrigin = new TransformOrigin(0, 0, 0);
                ln.display = DisplayStyle.None;
                _tags.Insert(0, v.Line);
                v.LineOn = false;
                v.TagText = "";
                v.Alpha = -1f;
                v.TagColor = default;
                v.TagOn = false;
                v.TagSeen = true; // a new element is
                v.TagAt = v.LineAt = new Vector2(float.NaN, 0f);
                v.LineLength = -1f;
            }
            if (!string.Equals(v.TagText, v.Figure.Name, StringComparison.Ordinal)) v.Tag.text = v.TagText = v.Figure.Name;
            var c = v.Figure.Color;
            if (c.r != v.TagColor.r || c.g != v.TagColor.g || c.b != v.TagColor.b || c.a != v.TagColor.a)
            {
                v.TagColor = c;
                v.Tag.style.color = (Color)c;
                v.Line!.style.backgroundColor = (Color)c;
            }
            return v.Tag;
        }

        private static void ShowTag(View v, bool on)
        {
            if (!on) ShowLine(v, false);
            if (v.Tag == null || v.TagOn == on) return;
            v.TagOn = on;
            v.Tag.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private static void SeeTag(View v, bool seen)
        {
            if (v.Tag == null || v.TagSeen == seen) return;
            v.TagSeen = seen;
            v.Tag.style.visibility = seen ? Visibility.Visible : Visibility.Hidden;
        }

        private static void ShowLine(View v, bool on)
        {
            if (v.Line == null || v.LineOn == on) return;
            v.LineOn = on;
            v.Line.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private static void Destroy(View v)
        {
            if (v.Drawn != null) Drop(v.Drawn);
            if (v.Next != null) Drop(v.Next);
            v.Drawn = v.Next = null;
            v.Tag?.RemoveFromHierarchy();
            v.Tag = null;
            v.Line?.RemoveFromHierarchy();
            v.Line = null;
            DestroyObject(v.Root);
        }

        private void OnDestroy()
        {
            _quit.Cancel();
            for (int i = 0; i < _views.Count; i++) Destroy(_views[i]);
            _views.Clear();
            _tags?.RemoveFromHierarchy();
            _tags = null;
            DestroyObject(_bake);
            _bake = null;
            if (Instance == this) Instance = null;
        }
    }
}
