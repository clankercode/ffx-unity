#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using FFXU.Interop;
using FFXU.Runtime.RoomMap;
using FFXU.Runtime.UI.Battle.Overdrive;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Camera = UnityEngine.Camera;

namespace FFXU.Runtime.Field.ClickToMove
{
    /// <summary>
    /// Lane B99 (<c>--selftest-click-props</c>): clicks on a prop a character holds (Kilika's hammers, a guard's weapon).
    /// Lists the room's characters (slot, kind, model, the slot it is bound to) and the game's talk targets, then for the
    /// first held prop on screen whose holder is talkable: hovers the prop (which slot the outline draws), clicks it (what
    /// the click picks and where the walk goes), then the holder's body and the floor beside them, logging each, with a
    /// picture per step and, with <c>--clip</c>, a 60 fps clip of the prop click. Fails when the prop click does not
    /// resolve to its holder (<c>--click-props-expect=holder</c>, the default; <c>any</c> only logs, for the "before").
    /// </summary>
    internal sealed class ClickPropsSelfTest : MonoBehaviour
    {
        private const double StallSeconds = 5.0;
        private string _dir = "";
        private bool _recordClip;
        private bool _expectHolder = true;
        private Mouse? _mouse;
        private bool _started;
        private readonly List<Renderer> _renderers = new List<Renderer>(16);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-click-props") || GameHost.Instance == null) return;
            var go = new GameObject("Click-props self-test");
            DontDestroyOnLoad(go);
            var test = go.AddComponent<ClickPropsSelfTest>();
            test._dir = Path.GetFullPath(Path.Combine(Paths.Data, GameSettings.Arg("click-props-dir") ?? "click-props"));
            test._recordClip = GameSettings.Flag("clip");
            test._expectHolder = (GameSettings.Arg("click-props-expect") ?? "holder") != "any";
        }

        private void OnDestroy() => Release();

        private void Release()
        {
            if (_mouse == null) return;
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = new Vector2(-10, -10) });
            InputSystem.RemoveDevice(_mouse);
            _mouse = null;
        }

        private void Update()
        {
            if (_started || GameHost.Instance is not { Started: true } host) return;
            _started = true;
            StartCoroutine(Run(host));
        }

        private IEnumerator Run(GameHost host)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 200);
            bool Late() => Time.realtimeSinceStartupAsDouble > deadline;
            while (!Late() && !Settled(host)) yield return null;
            if (Late()) { Finish(false, "the field never settled"); yield break; }
            var ctrl = ClickToMoveController.Instance;
            if (ctrl == null) { Finish(false, "ClickToMoveController not installed"); yield break; }
            Directory.CreateDirectory(_dir);
            _mouse = InputSystem.AddDevice<Mouse>("FFXU virtual click-props mouse");
            Move(new Vector2(8f, 8f));
            // the room's characters settle in over a few seconds (models load, workers start their loops)
            double settle = Time.realtimeSinceStartupAsDouble + GameSettings.Int("click-props-settle", 4);
            while (Time.realtimeSinceStartupAsDouble < settle) yield return null;
            ctrl.WarmUpNow();
            double navWait = Time.realtimeSinceStartupAsDouble + 10.0;
            while (!ctrl.HasNav && Time.realtimeSinceStartupAsDouble < navWait) yield return null;
            if (!ctrl.HasNav) { Finish(false, "walk mesh failed to load"); yield break; }
            yield return null;
            ctrl.WarmUpNow();

            var s = host.View.Current!;
            var cam = StateView3D.ClassicCamera!;
            var world = StateView3D.Instance!;
            Debug.Log($"ffx click-props: {s.World.Level} map {s.World.Map}, player {PlayerPos(host):F1}, {ctrl.TalkTargetCount} talk targets");

            // every character, with the slot it is bound to
            var actors = new List<GameStateView.ActorFrame>(host.View.Actors());
            foreach (var f in actors)
            {
                var a = f.Actor;
                string screen = TryCenter(world, a.Slot, out Vector3 c) && cam.WorldToScreenPoint(c) is var sp && sp.z > 0
                    ? FormattableString.Invariant($"screen ({sp.x:F0},{sp.y:F0})") : "off screen";
                Debug.Log(FormattableString.Invariant(
                    $"ffx click-props: actor #{a.Slot} id {a.Id} kind {a.Kind} {a.Model} parent {a.Parent} element {a.ParentBone} shown {f.Shown} player {a.Player} at {f.Root.Origin:F1}, {screen}"));
            }
            for (int i = 0; i < ctrl.TalkTargetCount; i++)
            {
                var t = ctrl.GetTalkTarget(i);
                string drawn = "";
                foreach (var f in actors)
                    if (f.Actor.Slot == t.ActorSlot) { drawn = FormattableString.Invariant($", its actor drawn at {f.Root.Origin:F1} ({f.Actor.Model} kind {f.Actor.Kind} parent {f.Actor.Parent})"); break; }
                Debug.Log(FormattableString.Invariant(
                    $"ffx click-props: talk worker {t.WorkerId} type {t.WorkerType} slot {t.ActorSlot} at {MapData.World(t.PosX, t.PosY, t.PosZ):F1} reach {t.Reach:F1}{drawn}"));
            }

            // the first held prop on screen whose holder the game can talk to (else any held prop on screen); none on
            // screen: walk toward the nearest talkable holder (as a player would) and look again
            GameStateView.ActorFrame? prop = null, holder = null;
            Vector2 propScreen = default;
            int holderWorker = -1;
            for (int approach = 0; approach < 4; approach++)
            {
                // View.Actors() refills one shared list: copy it before nesting loops over it
                var now = new List<GameStateView.ActorFrame>(host.View.Actors());
                FindProp(ctrl, world, cam, now, out prop, out holder, out propScreen, out holderWorker);
                if (prop != null) break;
                Vector3 me = PlayerPos(host);
                Vector3? goal = null;
                float best = float.PositiveInfinity;
                foreach (var f in now)
                {
                    if (f.Actor.Parent < 0 || f.Actor.Player) continue;
                    foreach (var g in now)
                    {
                        if (g.Actor.Slot != f.Actor.Parent) continue;
                        float d = Flat(g.Root.Origin - me);
                        if (d < best) { best = d; goal = g.Root.Origin; }
                    }
                }
                if (goal is not { } hp || ctrl.Nav == null) break;
                // stop about 30 units short, on the player's side, so the holder and its prop are in view
                Vector3 toMe = me - hp; toMe.y = 0;
                Vector3 stand = hp + (toMe.sqrMagnitude > 1f ? toMe.normalized * 30f : Vector3.zero);
                if (!ctrl.Nav.NearestOpenPoint(stand, 40f, out Vector3 open, out _) || !ctrl.StartWalkToWorldPoint(open)) break;
                Debug.Log(FormattableString.Invariant($"ffx click-props: walking toward the holder at {hp:F1} (to {open:F1}) to bring its prop on screen"));
                Vector3 last = me; double moved = Time.realtimeSinceStartupAsDouble;
                while (!Late() && ctrl.IsWalking)
                {
                    yield return null;
                    Vector3 p = PlayerPos(host);
                    if (Flat(p - last) > 1.2f) { last = p; moved = Time.realtimeSinceStartupAsDouble; }
                    else if (Time.realtimeSinceStartupAsDouble - moved > StallSeconds) { ctrl.StopWalk(WalkCancelReason.Stuck); break; }
                }
                // the walk can cross one of the room's own scene triggers (save 79: Datto calls out on the way to the
                // workers): confirm through its lines until the player has control again
                double talkEnd = Time.realtimeSinceStartupAsDouble + 25.0;
                int confirms = 0;
                while (!Late() && Time.realtimeSinceStartupAsDouble < talkEnd && host.View.Current is { } cs
                       && (cs.Messages.Count > 0 || !cs.World.PlayerControl))
                {
                    if (confirms++ == 0) Debug.Log("ffx click-props: a scene took control on the way; confirming through it");
                    host.TapUpdates(GameInput.ConfirmAction, 2);
                    double next = Time.realtimeSinceStartupAsDouble + 0.6;
                    while (Time.realtimeSinceStartupAsDouble < next) yield return null;
                }
                // the game's camera follows a while after the walk
                double still = Time.realtimeSinceStartupAsDouble + 2.5;
                while (Time.realtimeSinceStartupAsDouble < still) yield return null;
                cam = StateView3D.ClassicCamera!;
                ctrl.WarmUpNow();
                yield return null;
            }
            if (prop is not { } pf || holder is not { } hfr)
            {
                Finish(false, "no held prop on screen (no character bound to another one and drawn apart from it)");
                yield break;
            }
            Debug.Log(FormattableString.Invariant(
                $"ffx click-props: held prop #{pf.Actor.Slot} {pf.Actor.Model} kind {pf.Actor.Kind} on #{hfr.Actor.Slot} {hfr.Actor.Model} element {pf.Actor.ParentBone} (holder's talk worker {holderWorker}), prop at screen ({propScreen.x:F0},{propScreen.y:F0})"));
            yield return HoverAndClick(host, ctrl, cam, pf, hfr, propScreen, holderWorker, Late);
        }

        private void FindProp(ClickToMoveController ctrl, StateView3D world, Camera cam, List<GameStateView.ActorFrame> actors,
            out GameStateView.ActorFrame? prop, out GameStateView.ActorFrame? holder, out Vector2 propScreen, out int holderWorker)
        {
            prop = null; holder = null; propScreen = default; holderWorker = -1;
            for (int pass = 0; pass < 2 && prop == null; pass++)
                foreach (var f in actors)
                {
                    if (f.Actor.Parent < 0 || !f.Shown || f.Actor.Player) continue;
                    GameStateView.ActorFrame? h = null;
                    foreach (var g in actors) if (g.Actor.Slot == f.Actor.Parent) { h = g; break; }
                    if (h is not { } hf || hf.Actor.Player) continue;
                    int worker = -1;
                    for (int i = 0; i < ctrl.TalkTargetCount; i++)
                        if (ctrl.GetTalkTarget(i).ActorSlot == hf.Actor.Slot) { worker = ctrl.GetTalkTarget(i).WorkerId; break; }
                    if (pass == 0 && worker < 0) continue;
                    if (!PropScreenPoint(world, cam, f.Actor.Slot, hf.Actor.Slot, out Vector2 ps)) continue;
                    prop = f; holder = hf; propScreen = ps; holderWorker = worker;
                    break;
                }
        }

        private IEnumerator HoverAndClick(GameHost host, ClickToMoveController ctrl, Camera cam, GameStateView.ActorFrame pf,
            GameStateView.ActorFrame hfr, Vector2 propScreen, int holderWorker, Func<bool> Late)
        {
            // 0. what a click on the holder's body and on the floor beside them would pick (rays only, no click)
            var world3 = StateView3D.Instance!;
            if (TryCenter(world3, hfr.Actor.Slot, out Vector3 bodyC))
            {
                Vector3 bs = cam.WorldToScreenPoint(bodyC);
                bool bp = ctrl.PickTalkForTest(cam.ScreenPointToRay(bs), out TalkTargetInfo bt);
                Debug.Log(FormattableString.Invariant(
                    $"ffx click-props: the holder's body at screen ({bs.x:F0},{bs.y:F0}) picks {(bp ? $"worker {bt.WorkerId} slot {bt.ActorSlot}" : "no talk target")}"));
                Vector3 fs = cam.WorldToScreenPoint(hfr.Root.Origin + cam.transform.right * 14f);
                Ray fr = cam.ScreenPointToRay(fs);
                bool fp = ctrl.PickTalkForTest(fr, out TalkTargetInfo ft);
                bool floor = ctrl.Nav != null && ctrl.Nav.Raycast(fr, out WalkRayHit fh, WalkMeshNav.DefaultSnapRadius) && !fh.Snapped;
                Debug.Log(FormattableString.Invariant(
                    $"ffx click-props: the floor beside them at screen ({fs.x:F0},{fs.y:F0}) picks {(fp ? $"worker {ft.WorkerId} slot {ft.ActorSlot}" : "no talk target")}, open floor under it {floor}"));
            }

            // 1. hover the prop
            Move(propScreen - new Vector2(5f, 5f));
            yield return Frames(2);
            Move(propScreen);
            yield return Frames(8);
            int outlined = ctrl.OutlinedSlot, hoverWorker = ctrl.HoveredTalkWorker;
            Debug.Log($"ffx click-props: hover on the prop: worker {hoverWorker}, outline on slot {outlined} (prop #{pf.Actor.Slot}, holder #{hfr.Actor.Slot})");
            yield return Shot("01-hover-prop.png");

            // 2. click the prop
            Ray propRay = cam.ScreenPointToRay(propScreen);
            bool picked = ctrl.PickTalkForTest(propRay, out TalkTargetInfo pick);
            Debug.Log(picked
                ? $"ffx click-props: the prop's ray picks worker {pick.WorkerId} slot {pick.ActorSlot}"
                : "ffx click-props: the prop's ray picks no talk target");
            Vector3 before = PlayerPos(host);
            FrameClip? clip = null;
            int prevCap = Application.targetFrameRate, prevVsync = QualitySettings.vSyncCount;
            if (_recordClip)
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = 60;
                clip = new FrameClip(Path.Combine(_dir, "clip"), 900);
            }
            yield return Click(propScreen);
            int goal = ctrl.TalkGoalWorker;
            Vector3 dest = ctrl.Destination;
            Debug.Log(FormattableString.Invariant(
                $"ffx click-props: click on the prop: walking {ctrl.IsWalking}, talk worker {goal}, destination {dest:F1} ({Flat(dest - hfr.Root.Origin):F1} from the holder, {Flat(dest - before):F1} from the player)"));
            yield return Shot("02-click-prop.png");
            bool talked = false;
            Vector3 last = PlayerPos(host);
            double lastMoved = Time.realtimeSinceStartupAsDouble, end = Time.realtimeSinceStartupAsDouble + 20.0;
            while (!Late() && Time.realtimeSinceStartupAsDouble < end)
            {
                if (clip != null) { yield return new WaitForEndOfFrame(); clip.Frame(host.View.Current?.Update ?? 0); }
                else yield return null;
                var cur = host.View.Current;
                if (cur != null && (cur.Messages.Count > 0 || !cur.World.PlayerControl)) { talked = true; break; }
                Vector3 p = PlayerPos(host);
                if (Flat(p - last) > 1.2f) { last = p; lastMoved = Time.realtimeSinceStartupAsDouble; }
                else if (!ctrl.IsWalking || Time.realtimeSinceStartupAsDouble - lastMoved > StallSeconds) break;
            }
            if (clip != null)
            {
                for (int i = 0; i < 45 && talked; i++) { yield return new WaitForEndOfFrame(); clip.Frame(host.View.Current?.Update ?? 0); }
                double drain = Time.realtimeSinceStartupAsDouble + 15.0;
                while (clip.Pending > 0 && Time.realtimeSinceStartupAsDouble < drain) yield return null;
                Debug.Log($"ffx click-props clip: {clip.Frames} frames ({clip.Skipped} skipped) in {Path.Combine(_dir, "clip")}");
                clip.Close();
                Application.targetFrameRate = prevCap;
                QualitySettings.vSyncCount = prevVsync;
            }
            Vector3 after = PlayerPos(host);
            Debug.Log(FormattableString.Invariant(
                $"ffx click-props: after the prop click: talk {talked}, stop {ctrl.LastStopReason}, confirms {ctrl.ConfirmsSent}, refused {ctrl.TalksRefused}, player {before:F1} -> {after:F1} ({Flat(after - hfr.Root.Origin):F1} from the holder)"));
            yield return Shot("03-after-prop-click.png");

            bool propOk = outlined == hfr.Actor.Slot && (holderWorker < 0 ? !talked : goal == holderWorker || talked && ctrl.LastPredictedTalkWinner == holderWorker);
            if (_expectHolder && !propOk)
            {
                Finish(false, $"the prop click did not resolve to its holder #{hfr.Actor.Slot} (outline slot {outlined}, talk worker {goal}, holder's worker {holderWorker}, talk {talked})");
                yield break;
            }
            Finish(true, $"prop #{pf.Actor.Slot} {pf.Actor.Model} on #{hfr.Actor.Slot} {hfr.Actor.Model}: outline slot {outlined}, talk worker {goal}, talk {talked}");
        }

        /// <summary>A screen point on the prop's drawing away from its holder's own parts (so the ray meets the prop).</summary>
        private bool PropScreenPoint(StateView3D world, Camera cam, ushort propSlot, ushort holderSlot, out Vector2 screen)
        {
            screen = default;
            if (!TryBounds(world, propSlot, out Bounds pb)) return false;
            TryBounds(world, holderSlot, out Bounds hb);
            // the prop's farthest corner from the holder's centre, pulled a little toward the prop's own centre
            Vector3 best = pb.center;
            float bestD = -1f;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = new Vector3(i % 2 == 0 ? pb.min.x : pb.max.x, (i / 2) % 2 == 0 ? pb.min.y : pb.max.y, i / 4 == 0 ? pb.min.z : pb.max.z);
                float d = (corner - hb.center).sqrMagnitude;
                if (d > bestD) { bestD = d; best = corner; }
            }
            Vector3 aim = Vector3.Lerp(pb.center, best, 0.5f);
            Vector3 sp = cam.WorldToScreenPoint(aim);
            if (sp.z <= 1f || sp.x < 8 || sp.y < 8 || sp.x > Screen.width - 8 || sp.y > Screen.height - 8) return false;
            screen = new Vector2(sp.x, sp.y);
            return true;
        }

        private bool TryBounds(StateView3D world, ushort slot, out Bounds b)
        {
            b = default;
            _renderers.Clear();
            if (!world.Renderers(slot, _renderers)) return false;
            bool any = false;
            foreach (var r in _renderers)
            {
                if (r == null) continue;
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            _renderers.Clear();
            return any;
        }

        private bool TryCenter(StateView3D world, ushort slot, out Vector3 c)
        {
            bool ok = TryBounds(world, slot, out Bounds b);
            c = b.center;
            return ok;
        }

        private static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;

        private static bool Settled(GameHost host) =>
            host.View.Current is { } s && s.World.PlayerControl && !s.World.MapChange && !s.World.SceneLoading
            && !s.World.MapLoading && s.World.Level.StartsWith("/map/", StringComparison.Ordinal)
            && StateView3D.Instance != null && StateView3D.Instance.MapLevel == s.World.Level
            && StateView3D.ClassicCamera != null && s.Messages.Count == 0;

        private static Vector3 PlayerPos(GameHost host)
        {
            foreach (var a in host.View.Actors()) if (a.Actor.Player) return a.Root.Origin;
            return Vector3.zero;
        }

        private void Move(Vector2 screen)
        {
            if (_mouse == null) return;
            _mouse.MakeCurrent();
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = screen });
        }

        private IEnumerator Click(Vector2 screen)
        {
            if (_mouse == null) yield break;
            Move(screen);
            yield return null;
            _mouse.MakeCurrent();
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = screen }.WithButton(MouseButton.Left, true));
            yield return null;
            yield return null;
            Move(screen);
            yield return null;
        }

        private static IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }

        private IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            if (tex == null) yield break;
            try { File.WriteAllBytes(Path.Combine(_dir, name), tex.EncodeToPNG()); Debug.Log($"ffx click-props shot: {name}"); }
            finally { Destroy(tex); }
        }

        private void Finish(bool ok, string message)
        {
            Release();
            Debug.Log(ok ? $"ffx click-props PASS: {message}" : $"ffx click-props FAIL: {message}");
            if (!ok) Debug.LogError($"ffx click-props FAIL: {message}");
#if !UNITY_EDITOR
            SelfTestExit.Quit(ok ? 0 : 1);
#endif
        }
    }
}
