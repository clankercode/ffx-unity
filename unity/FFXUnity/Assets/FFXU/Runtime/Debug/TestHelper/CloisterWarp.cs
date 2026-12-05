// FFXU (lane B44, debug-launcher): warp to a Cloister of Trials, and skip it, as test helper jobs.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.RoomMap;
using FFXU.Runtime.Saves;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Cloister;
using UnityEngine;

namespace FFXU.Runtime.DebugTools
{
    /// <summary>
    /// The Cloisters tab's jobs. How a warp works (lane B44's choice; the brief offered three):
    /// <list type="number">
    /// <item><b>A save pack</b> the run was given (<c>--cloister-warp-pack=name:PATH</c>) or one kept in FFXU's data folder
    /// (<see cref="CloisterSite.KeptPack"/>): loaded through the native save load (<c>ffxu_request_load_pack</c>, as the
    /// Saves page loads), which the game takes only from free control in the field or the title, and which lands the game
    /// exactly where the pack was made: in the cloister's first room, in a state the game itself saved.</item>
    /// <item>Otherwise <b>the nearest developer save and a walk</b>: B38's routes over the room's walk mesh, confirming the
    /// dialogs on the way, as the player would. On arrival the warp keeps a pack of the room (the player's own game made
    /// it, in their data folder; nothing is shipped), so the next warp there is a load.</item>
    /// </list>
    /// Not the native map jump: it is off (<c>ffxu_request_map_jump</c> refuses) because nothing checks a jump is safe from
    /// the current field, battle or event state, and a jump would land with the story and the room's script state the
    /// game never set up together. A load or a walk only ever reaches states the game made itself.
    /// <para>The skips then run the cloister skip exactly as the offer panel's choices do
    /// (<see cref="CloisterView.PickChoice"/>), and check the game's bits after: the room left, the story at or past the
    /// trial's done value, and the Anima bit set (with the sphere) or unchanged (without).</para>
    /// <para>Each step fails at once, with a red line and an error in the log, when the game stops moving (no update for
    /// <see cref="StallSeconds"/>) or the step runs past its own limit; a walk fails when the leader has made no progress
    /// for about 5 s (RULES).</para>
    /// </summary>
    internal static class CloisterWarp
    {
        internal const double StallSeconds = 5.0;
        private static readonly int[] ArrowScans = { 0xc8, 0xd0, 0xcb, 0xcd }; // Up, Down, Left, Right
        private const int ConfirmScan = 0x1c;

        internal enum Skip { None, NoSphere, WithSphere }

        /// <summary>The outcome of the last job (the self-check reads it).</summary>
        internal static bool LastOk { get; private set; }
        internal static string LastResult { get; private set; } = "";
        internal static int Finished { get; private set; }

        private static void Done(bool ok, string result)
        {
            LastOk = ok;
            LastResult = result;
            Finished++;
            TestHelper.Say(result, ok ? TestHelper.Level.Ok : TestHelper.Level.Error);
        }

        /// <summary>The warp (and skip) job for <paramref name="site"/>.</summary>
        internal static IEnumerator Run(CloisterSite site, Skip skip)
        {
            var host = GameHost.Instance;
            var ui = Ui.Instance;
            if (host == null || host.Game == null || ui == null) { Done(false, "No game running."); yield break; }
            string what = skip switch { Skip.NoSphere => "Warp + skip (no sphere)", Skip.WithSphere => "Warp + skip (with sphere)", _ => "Warp" };
            TestHelper.Say($"{what}: {site.Name}.");
            var warp = new Job(host, ui, site);
            // already standing in the cloister with control: no warp needed
            bool there = host.View.Current is { } now && now.World.Map == site.Room && now.World.PlayerControl && !now.World.MapChange;
            if (!there)
            {
                IEnumerator inner = warp.Reach();
                while (Step(inner)) yield return inner.Current;
                if (warp.Failed) { Done(false, $"{site.Name}: {warp.Error}"); yield break; }
            }
            else TestHelper.Say($"Already in {site.Name}'s cloister.");
            if (skip == Skip.None)
            {
                Done(true, $"In {site.Name}'s cloister (room {site.Room}).");
                yield break;
            }
            IEnumerator skipping = warp.RunSkip(skip == Skip.WithSphere);
            while (Step(skipping)) yield return skipping.Current;
            if (warp.Failed) { Done(false, $"{site.Name}: {warp.Error}"); yield break; }
            Done(true, warp.Result);
        }

        private static bool Step(IEnumerator e) => e.MoveNext();

        /// <summary>The steps of one warp (state kept between them, the stall and cancel rules in one place).</summary>
        private sealed class Job
        {
            private readonly GameHost _host;
            private readonly Ui _ui;
            private readonly CloisterSite _site;
            private readonly bool[] _arrows = new bool[4];
            private CutsceneSkip.PlainMessageConfirmer _confirmer;
            private readonly Action<int, int> _tap;
            private uint _lastUpdate;
            private double _lastUpdateAt;
            internal bool Failed;
            internal string Error = "", Result = "";

            internal Job(GameHost host, Ui ui, CloisterSite site)
            {
                _host = host; _ui = ui; _site = site;
                _tap = (scan, updates) => _host.TapUpdates(scan, updates);
                _lastUpdateAt = Time.realtimeSinceStartupAsDouble;
            }

            private FfxGame Game => _host.Game!;

            private bool Fail(string why)
            {
                Failed = true;
                Error = why;
                ReleaseArrows();
                if (Game != null && Math.Abs(Game.Speed - CutsceneSkip.SkipSpeed) < 1e-6) Game.SetSpeed(1.0);
                return false;
            }

            /// <summary>
            /// The common checks of every wait: cancelled, an error in the host, the game stopped moving. False (and
            /// <see cref="Failed"/>) when the job must end. <paramref name="moving"/>: whether a stalled update counts (a
            /// load that parks the game at a boundary doesn't run updates for a moment).
            /// </summary>
            private bool Alive(string step, bool moving = true)
            {
                if (TestHelper.Instance?.CancelRequested == true) return Fail($"stopped during {step}.");
                if (_host.Error.Length != 0) return Fail($"the game failed during {step}: {_host.Error}");
                double now = Time.realtimeSinceStartupAsDouble;
                if (_host.View.Current is { } s && s.Update != _lastUpdate) { _lastUpdate = s.Update; _lastUpdateAt = now; }
                else if (moving && now - _lastUpdateAt > StallSeconds)
                    return Fail($"{step} stalled: no game update for {StallSeconds:F0} s (update {_lastUpdate}).");
                return true;
            }

            private void Confirm(Snapshot s)
            {
                if (CutsceneSkip.HasChoice(s)) return;
                uint hidden = PickupToasts.Active ? Game.PickupHidden(s.Update) : 0u;
                _confirmer.Tick(s, hidden, _tap);
            }

            // ---- reaching the cloister ----------------------------------------------------------------------------------

            internal IEnumerator Reach()
            {
                string? given = _site.GivenPack();
                string? pack = given != null && File.Exists(given) ? given : File.Exists(_site.KeptPack) ? _site.KeptPack : null;
                if (pack != null)
                {
                    TestHelper.Say($"Loading the {(pack == given ? "given" : "kept")} pack of {_site.Name}'s cloister.");
                    var load = LoadPack(pack);
                    while (load.MoveNext()) yield return load.Current;
                    if (Failed) yield break;
                    // the load's answer comes before the map change starts: wait for the cloister's own room, not any field
                    var settle = Settle($"the load of {_site.Name}'s pack into room {_site.Room} (a stale pack?)", 30, _site.Room);
                    while (settle.MoveNext()) yield return settle.Current;
                    if (Failed) yield break;
                    if (_host.View.Current is not { } at || at.World.Map != _site.Room)
                    {
                        Fail($"the pack landed in room {_host.View.Current?.World.Map}, not {_site.Room}: delete {_site.KeptPack} if it is stale.");
                        yield break;
                    }
                    TestHelper.Say($"In {_site.Name}'s cloister (room {_site.Room}, story {at.World.Story}).", TestHelper.Level.Ok);
                    yield break;
                }
                if (_site.DevSave <= 0)
                {
                    Fail($"no developer save reaches {_site.Name}'s cloister and no pack is kept: stand in its first room and choose "
                        + "\"Keep this cloister\", or run with --cloister-warp-pack=" + _site.Name.ToLowerInvariant() + ":PATH.");
                    yield break;
                }
                TestHelper.Say($"Loading developer save {_site.DevSave} (map {_site.DevSaveMap}).");
                if (!Game.RequestDevSave(_site.DevSave)) { Fail($"developer save {_site.DevSave} was refused: {Game.LastError}"); yield break; }
                // the load runs at the next native boundary; give it a moment to start changing the map
                double asked = Time.realtimeSinceStartupAsDouble;
                while (Time.realtimeSinceStartupAsDouble - asked < 1.0) { if (!Alive("the developer save's load", false)) yield break; yield return null; }
                var settled = Settle($"developer save {_site.DevSave}", 45, _site.DevSaveMap);
                while (settled.MoveNext()) yield return settled.Current;
                if (Failed) yield break;
                foreach (var raw in _site.Walk.Split(','))
                {
                    if (raw.Length == 0) continue;
                    var walk = WalkStep(raw.Trim());
                    while (walk.MoveNext()) yield return walk.Current;
                    if (Failed) yield break;
                }
                if (_host.View.Current is not { } arrived || arrived.World.Map != _site.Room)
                {
                    Fail($"the walk ended in room {_host.View.Current?.World.Map}, not {_site.Room}.");
                    yield break;
                }
                TestHelper.Say($"In {_site.Name}'s cloister (room {_site.Room}, story {arrived.World.Story}).", TestHelper.Level.Ok);
                var keep = KeepPack(_site, Game, quiet: true);
                while (keep.MoveNext()) yield return keep.Current;
            }

            private IEnumerator LoadPack(string path)
            {
                byte[] bytes;
                try { bytes = File.ReadAllBytes(path); }
                catch (Exception e) { Fail($"can't read {path}: {e.Message}"); yield break; }
                if (bytes.Length != SaveLibrary.SaveSize) { Fail($"{path} is {bytes.Length} bytes, not a 0x6900-byte save."); yield break; }
                // the game takes a load only from free control in the field or the title's menu: wait for one
                double since = Time.realtimeSinceStartupAsDouble;
                while (Game.LoadAvailability != 1)
                {
                    if (!Alive("the wait for a moment the game can load")) yield break;
                    if (_host.View.Current is { } s && !s.World.PlayerControl) Confirm(s);
                    if (Time.realtimeSinceStartupAsDouble - since > 20)
                    { Fail($"the game didn't allow a load for 20 s (load availability {Game.LoadAvailability}: a battle, a menu or a scene)."); yield break; }
                    yield return null;
                }
                if (!Game.RequestSaveLoad(bytes, false)) { Fail($"the load was refused: {Game.LastError}"); yield break; }
                var text = new byte[2048];
                since = Time.realtimeSinceStartupAsDouble;
                while (true)
                {
                    int code = Game.TakeSaveLoad(text);
                    if (code == 1) { TestHelper.Say(FfxGame.SaveResponseText(text)); break; }
                    if (code != 0) { Fail($"the load failed: {FfxGame.SaveResponseText(text)}"); yield break; }
                    if (!Alive("the load", false)) yield break;
                    if (Time.realtimeSinceStartupAsDouble - since > 15) { Fail("no answer to the load in 15 s."); yield break; }
                    yield return null;
                }
            }

            /// <summary>Waits for the field with the player's control (confirming dialogs), in <paramref name="map"/> if given.</summary>
            private IEnumerator Settle(string step, double limit, int map = -1)
            {
                double since = Time.realtimeSinceStartupAsDouble;
                while (true)
                {
                    if (!Alive(step)) yield break;
                    if (!_host.StartupPackPending && _host.View.Current is { } s && !s.World.MapChange && !s.World.SceneLoading
                        && s.World.Level.StartsWith("/map/", StringComparison.Ordinal) && (map < 0 || s.World.Map == map))
                    {
                        if (s.World.PlayerControl && StateView3D.Instance?.MapLevel == s.World.Level) yield break;
                        if (!s.World.PlayerControl) Confirm(s);
                    }
                    if (Time.realtimeSinceStartupAsDouble - since > limit)
                    {
                        var w = _host.View.Current?.World;
                        Fail($"{step} didn't reach the field with control in {limit:F0} s (map {w?.Map}, control {w?.PlayerControl}).");
                        yield break;
                    }
                    yield return null;
                }
            }

            // ---- the walk (B38's walker, CloisterSelfTest.ReachAndSave, as a job) ---------------------------------------

            private IEnumerator WalkStep(string step)
            {
                var s0 = _host.View.Current!;
                int fromMap = s0.World.Map, startStory = s0.World.Story;
                string fromLevel = s0.World.Level;
                bool talk = step.StartsWith("talk:", StringComparison.Ordinal);
                bool point = step.StartsWith("pt:", StringComparison.Ordinal);
                int target = -1, actor = -1;
                Vector3 goal = default;
                var data = MapData.Parse(Game.ClassicMapGameData(fromLevel), fromMap);
                if (data?.Walk == null) { Fail($"room {fromMap} has no walk mesh for the step {step}."); yield break; }
                if (talk)
                {
                    actor = int.Parse(step.Substring(5), CultureInfo.InvariantCulture);
                    bool found = false;
                    foreach (var a in s0.Actors) if (a.Id == actor) { goal = GameStateView.FieldPoint(a.Position); found = true; break; }
                    if (!found) { Fail($"room {fromMap} has no actor {actor} to talk to."); yield break; }
                }
                else if (point)
                {
                    var c = step.Substring(3).Split(';');
                    goal = new Vector3(float.Parse(c[0], CultureInfo.InvariantCulture), float.Parse(c[1], CultureInfo.InvariantCulture),
                        float.Parse(c[2], CultureInfo.InvariantCulture));
                }
                else
                {
                    target = int.Parse(step, CultureInfo.InvariantCulture);
                    if (fromMap == target) yield break;
                    MapExit? door = null;
                    foreach (var e in data.Exits) if (Array.IndexOf(e.Maps, target) >= 0) { door = e; break; }
                    if (door is not { } d) { Fail($"room {fromMap} has no exit to {target}."); yield break; }
                    goal = d.Middle;
                }
                if (!PlayerPoint(s0, out var start)) { Fail($"no leader in room {fromMap}."); yield break; }
                var way = MapRoute.Find(data.Walk, start, goal);
                if (way.Count == 0) { Fail($"no walk route in room {fromMap} to {step}."); yield break; }
                if (target >= 0)
                {
                    var before = way.Count > 1 ? way[way.Count - 2] : start;
                    var through = Flat(goal - before);
                    way.Add(goal + (through.sqrMagnitude > 1e-4f ? through.normalized : Vector3.forward) * 40f);
                }
                TestHelper.Say(target >= 0 ? $"Walking from room {fromMap} to {target}." : talk ? $"Talking to actor {actor} in room {fromMap}." : $"Walking to a point in room {fromMap}.");
                _host.Capture(this, true);
                float side = 1f, best = float.MaxValue, dodge = 0f;
                double now0 = Time.realtimeSinceStartupAsDouble, progressed = now0, moved = now0, dodgeUntil = 0, lastTap = 0, lastChoiceTap = 0, choiceSince = -1;
                Vector3 lastPos = start;
                int flips = 0, dodges = 0;
                bool talked = false;
                try
                {
                    while (true)
                    {
                        if (!Alive($"the walk in room {fromMap}")) yield break;
                        var s = _host.View.Current!;
                        if (s.World.Map != fromMap || s.World.MapChange) break;
                        double now = Time.realtimeSinceStartupAsDouble;
                        if (now - now0 > 90.0) { Fail($"the walk in room {fromMap} ({step}) did not finish in 90 s."); yield break; }
                        if (talk && talked && s.World.PlayerControl && s.World.Story != startStory) { Game.SetSpeed(1.0); break; }
                        if (!s.World.PlayerControl || !PlayerPoint(s, out var p))
                        {
                            if (talk) talked = true;
                            Steer(Vector3.zero, side);
                            if (Math.Abs(Game.Speed - CutsceneSkip.SkipSpeed) > 1e-4) Game.SetSpeed(CutsceneSkip.SkipSpeed);
                            if (CutsceneSkip.HasChoice(s))
                            {
                                if (_site.PickChoice)
                                {
                                    if (now - lastChoiceTap > 0.5) { _tap(ConfirmScan, 2); lastChoiceTap = now; }
                                }
                                else
                                {
                                    if (choiceSince < 0) choiceSince = now;
                                    else if (now - choiceSince > StallSeconds)
                                    { Fail($"unexpected choice during walk in room {fromMap} ({step})."); yield break; }
                                }
                            }
                            else
                            {
                                choiceSince = -1;
                                Confirm(s);
                            }
                            progressed = moved = now;
                            yield return null;
                            continue;
                        }
                        choiceSince = -1;
                        if (Math.Abs(Game.Speed - 1.0) > 1e-4) Game.SetSpeed(1.0);
                        int near = 0; float nearest = float.MaxValue;
                        for (int i = 0; i < way.Count; i++) { float d = Flat(way[i] - p).sqrMagnitude; if (d < nearest) { nearest = d; near = i; } }
                        int aim = Mathf.Min(near + 1, way.Count - 1);
                        while (aim < way.Count - 1 && Flat(way[aim] - p).sqrMagnitude < 36f) aim++;
                        var towards = Flat(way[aim] - p);
                        float left = towards.magnitude + (way.Count - 1 - aim) * 1000f;
                        if ((talk || point) && Flat(goal - p).magnitude < 28f && now - lastTap > 0.35) { _tap(ConfirmScan, 2); lastTap = now; }
                        if (left < best - 1f) { best = left; progressed = now; flips = 0; }
                        if (Flat(p - lastPos).sqrMagnitude > 1f) { lastPos = p; moved = now; }
                        if (now >= dodgeUntil && now - moved > 0.7)
                        {
                            dodges++;
                            dodge = (dodges % 2 == 1 ? 1f : -1f) * Mathf.Min(55f + 10f * (dodges / 2), 110f);
                            dodgeUntil = now + 0.5 + 0.15 * (dodges / 2);
                            moved = now;
                        }
                        if (now - progressed > 5.0)
                        {
                            if (++flips > 2) { Fail($"stuck walking in room {fromMap} at {p:F0} (no progress for 5 s, three tries)."); yield break; }
                            side = -side; best = float.MaxValue; progressed = now;
                        }
                        Steer(now < dodgeUntil ? Quaternion.Euler(0f, dodge, 0f) * towards : towards, side);
                        yield return null;
                    }
                }
                finally
                {
                    ReleaseArrows();
                    _host.Capture(this, false);
                }
                Game.SetSpeed(1.0);
                if (talk) yield break;
                // the next room (a point step is a door or an event that leads out): wait for it with control, confirming
                // its scenes at the skip's speed
                double since = Time.realtimeSinceStartupAsDouble;
                lastChoiceTap = 0;
                while (true)
                {
                    if (!Alive(target >= 0 ? $"the way into room {target}" : $"the way out of room {fromMap}")) { Game.SetSpeed(1.0); yield break; }
                    var s = _host.View.Current!;
                    if (s.World.Map != fromMap && !s.World.MapChange)
                    {
                        if (s.World.PlayerControl) break;
                        if (Math.Abs(Game.Speed - CutsceneSkip.SkipSpeed) > 1e-4) Game.SetSpeed(CutsceneSkip.SkipSpeed);
                        double now = Time.realtimeSinceStartupAsDouble;
                        if (CutsceneSkip.HasChoice(s) && _site.PickChoice)
                        {
                            if (now - lastChoiceTap > 0.5) { _tap(ConfirmScan, 2); lastChoiceTap = now; }
                        }
                        else Confirm(s);
                    }
                    if (Time.realtimeSinceStartupAsDouble - since > 60)
                    { Game.SetSpeed(1.0); Fail($"the next room didn't give control back in 60 s (from {fromMap}, now map {s.World.Map})."); yield break; }
                    yield return null;
                }
                Game.SetSpeed(1.0);
            }

            private static bool PlayerPoint(Snapshot s, out Vector3 at)
            {
                foreach (var a in s.Actors) if (a.Player) { at = GameStateView.FieldPoint(a.Position); return true; }
                if (s.Actors.Count > 0) { at = GameStateView.FieldPoint(s.Actors[0].Position); return true; }
                at = default;
                return false;
            }

            private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

            private void Steer(Vector3 direction, float side)
            {
                float ahead = 0f, across = 0f;
                if (direction.sqrMagnitude > 1e-6f && StateView3D.ClassicCamera is { } camera)
                {
                    direction.Normalize();
                    var fwd = Flat(camera.transform.forward);
                    var right = Flat(camera.transform.right);
                    if (fwd.sqrMagnitude > 1e-6f && right.sqrMagnitude > 1e-6f)
                    {
                        ahead = Vector3.Dot(direction, fwd.normalized);
                        across = Vector3.Dot(direction, right.normalized) * side;
                    }
                }
                Hold(0, ahead > .38f); Hold(1, ahead < -.38f); Hold(2, across < -.38f); Hold(3, across > .38f);
            }

            private void Hold(int arrow, bool down)
            {
                if (_arrows[arrow] == down) return;
                _arrows[arrow] = down;
                _host.Game?.ScanInput(ArrowScans[arrow], down);
            }

            private void ReleaseArrows() { for (int i = 0; i < 4; i++) Hold(i, false); }

            // ---- the skip -----------------------------------------------------------------------------------------------

            internal IEnumerator RunSkip(bool sphere)
            {
                var cl = _ui.Cloister;
                // wait for the cloister's own state to agree: the room, control, safe to act
                double since = Time.realtimeSinceStartupAsDouble;
                while (true)
                {
                    if (!Alive("the wait for the cloister to be ready")) yield break;
                    var st = cl.State;
                    if (_host.View.Current is { } s && st.Room == s.World.Map && st.Room == _site.Room && st.PlayerControl && st.SafeNow && !s.World.MapChange)
                        break;
                    if (_host.View.Current is { } s2 && !s2.World.PlayerControl) Confirm(s2);
                    if (Time.realtimeSinceStartupAsDouble - since > 15)
                    { Fail($"the cloister didn't become safe to skip in 15 s (room {st.Room}, control {st.PlayerControl}, safe {st.SafeNow})."); yield break; }
                    yield return null;
                }
                var start = cl.State;
                if (!start.Unfinished)
                {
                    Fail($"{_site.Name}'s trial is already done in this save (story {start.Story} ≥ {_site.DoneStory}): nothing to skip.");
                    yield break;
                }
                if (sphere && CloisterRules.Choice1Greyed(start, out string reason))
                {
                    Fail($"\"with sphere\" can't run here: {reason}");
                    yield break;
                }
                ushort startRoom = start.Room, startStory = start.Story;
                byte startBits = start.ChestBits;
                TestHelper.Say(sphere ? "Skipping the trial and taking the Destruction Sphere…" : "Skipping the trial…");
                // the offer panel's own choices (0: skip + sphere, 1: skip): the same call the panel's Enter makes
                if (!cl.PickChoice(sphere ? 0 : 1)) { Fail($"the skip was refused: {cl.LastResult}"); yield break; }
                bool sawChest = false;
                since = Time.realtimeSinceStartupAsDouble;
                while (true)
                {
                    if (!Alive("the skip"))
                    {
                        cl.CancelSkip(Game, _host);
                        yield break;
                    }
                    var st = cl.State;
                    if (st.Room == startRoom && st.ChestOpen) sawChest = true;
                    if (st.Room != startRoom && !cl.SkipActive) break;
                    if (!cl.SkipActive && st.Room == startRoom && Time.realtimeSinceStartupAsDouble - since > 1.5)
                    { Fail($"the skip stopped in room {st.Room}: {cl.LastResult} (stop reason {st.StopReason})."); yield break; }
                    if (Time.realtimeSinceStartupAsDouble - since > 60)
                    {
                        cl.CancelSkip(Game, _host);
                        Fail($"the skip didn't finish in 60 s (step {st.StepIndex}/{st.StepCount}, state {st.SkipState}).");
                        yield break;
                    }
                    yield return null;
                }
                // the next room loaded (its own scene may hold control for a while: Besaid's aeon scene does), then the bits
                since = Time.realtimeSinceStartupAsDouble;
                while (true)
                {
                    if (!Alive("the way into the room after the cloister")) yield break;
                    if (_host.View.Current is { } s && s.World.Map != startRoom && !s.World.MapChange && !s.World.SceneLoading
                        && StateView3D.Instance?.MapLevel == s.World.Level && Time.realtimeSinceStartupAsDouble - since > 1.5)
                        break;
                    if (Time.realtimeSinceStartupAsDouble - since > 30)
                    { Fail($"the room after the cloister didn't load in 30 s (map {_host.View.Current?.World.Map})."); yield break; }
                    yield return null;
                }
                var end = cl.State;
                var snap = _host.View.Current!;
                byte endBits = end.ChestBits;
                int story = snap.World.Story;
                string bits = $"room {startRoom}→{snap.World.Map}, story {startStory}→{story}, Anima bits 0x{startBits:x2}→0x{endBits:x2}";
                if (story < _site.DoneStory) { Fail($"the story is {story}, below the trial's done value {_site.DoneStory} ({bits})."); yield break; }
                if (Math.Abs(Game.Speed - 1.0) > 1e-4) { Fail($"the speed wasn't put back: {Game.Speed:F2} ({bits})."); yield break; }
                if (sphere)
                {
                    if ((endBits & _site.Bit) == 0) { Fail($"the Destruction Sphere's bit 0x{_site.Bit:x2} isn't set ({bits})."); yield break; }
                    if ((endBits & ~(startBits | _site.Bit)) != 0) { Fail($"other Anima bits changed ({bits})."); yield break; }
                    Result = $"{_site.Name}: skipped with the sphere ({bits}, chest seen open {sawChest}): {cl.LastResult}.";
                }
                else
                {
                    if (endBits != startBits) { Fail($"the Anima bits changed without the sphere ({bits})."); yield break; }
                    Result = $"{_site.Name}: skipped without the sphere ({bits}): {cl.LastResult}.";
                }
            }
        }

        // ---- keeping a pack -------------------------------------------------------------------------------------------

        /// <summary>
        /// Packs the game where it stands (the native save pack, as the Saves page's save) into the cloister's kept pack, so
        /// later warps there are a load. Only from the cloister's own room with control.
        /// </summary>
        internal static IEnumerator KeepPack(CloisterSite site, FfxGame game, bool quiet = false)
        {
            if (GameHost.Instance?.View.Current is not { } s || s.World.Map != site.Room || !s.World.PlayerControl)
            {
                TestHelper.Say($"Stand in {site.Name}'s cloister (room {site.Room}) with control to keep it.", TestHelper.Level.Error);
                yield break;
            }
            if (!game.RequestSavePack())
            {
                TestHelper.Say($"Couldn't pack the game here: {game.LastError}", quiet ? TestHelper.Level.Info : TestHelper.Level.Error);
                yield break;
            }
            var bytes = new byte[SaveLibrary.SaveSize];
            var text = new byte[512];
            double since = Time.realtimeSinceStartupAsDouble, lastUpdateAt = since;
            uint lastUpdate = GameHost.Instance?.View.Current?.Update ?? 0;
            while (true)
            {
                int code = game.TakeSavePack(bytes, text);
                if (code == 1) break;
                if (TestHelper.Instance?.CancelRequested == true)
                {
                    TestHelper.Say($"Stopped keeping {site.Name}.", quiet ? TestHelper.Level.Info : TestHelper.Level.Error);
                    yield break;
                }
                double now = Time.realtimeSinceStartupAsDouble;
                if (GameHost.Instance?.View.Current is { } cur && cur.Update != lastUpdate) { lastUpdate = cur.Update; lastUpdateAt = now; }
                else if (now - lastUpdateAt > StallSeconds)
                {
                    TestHelper.Say($"Keeping {site.Name} stalled: no game update for {StallSeconds:F0} s (update {lastUpdate}).",
                        quiet ? TestHelper.Level.Info : TestHelper.Level.Error);
                    yield break;
                }
                if (code != 0 || now - since > 10)
                {
                    TestHelper.Say(code != 0 ? $"The pack failed: {FfxGame.SaveResponseText(text)}" : "No pack in 10 s.",
                        quiet ? TestHelper.Level.Info : TestHelper.Level.Error);
                    yield break;
                }
                yield return null;
            }
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(site.KeptPack)!);
                File.WriteAllBytes(site.KeptPack, bytes);
                TestHelper.Say($"Kept {site.Name}'s cloister: the next warp there loads it.", TestHelper.Level.Ok);
            }
            catch (Exception e)
            {
                TestHelper.Say($"Couldn't write the kept pack: {e.Message}", TestHelper.Level.Error);
            }
        }
    }
}
