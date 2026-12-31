// FFXU (lane B483, walk-model-mod): live self-check for mod API 38 and the bundled Walking model mod.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Looks.Hair;
using FFXU.Runtime.Looks.ModelDetail;
using Unity.Profiling;
using UnityEngine;
using Snapshot = FFXU.Api.Snapshot;

namespace FFXU.Modding
{
    /// <summary>
    /// <c>--selftest-walk-model=walk|cutscene|wall|event|census|sphere|rooms|people --devsave=N --mods --assume-focus [--walk-shots=DIR] [--walk-cost=S]
    /// [--walk-jump=MAP,ENTRANCE]</c>: copies the bundled <c>walk-model</c> mod (enabled) into a private folder and
    /// drives its Settings › Mods row as the player does.
    /// <list type="bullet">
    /// <item><c>walk</c> (a save that starts with control, e.g. 7): for Yuna, Auron and Rikku's FFX-2 Thief in Classic,
    /// Remastered and Remastered with High-detail field models, the leader's slot must be drawn as the model the rules
    /// pick (<see cref="WalkModel.Visual"/>) within 10 s, its pool key must say so, and the leader must walk 2 units
    /// with the stick (pictures <c>&lt;member&gt;-&lt;look&gt;.png</c>). Then a room change (<c>--walk-jump</c>, default
    /// Besaid village 17,0) keeps the walker; Story and turning the mod off put Tidus back; <c>--walk-cost=S</c> measures
    /// S seconds each of no choice and of Auron walking (main-thread work minus waits, render, GPU; mean, p95, p99).</item>
    /// <item><c>cutscene</c> (a save that opens on a scene, e.g. 71 in Bevelle; 6 and 15 give control at once): with
    /// Auron chosen the leader must never be drawn as Auron while the player has had no control, and the choice must
    /// come once control does (pictures <c>cutscene-*.png</c>).</item>
    /// <item><c>wall</c> (lane B514; a save with control, e.g. 67 on the airship, and <c>--walk-jump=375,1</c>, the
    /// cabin): Yuna in her wedding dress (Remastered) runs 2.5 s each way along both axes, into the room's walls. Each
    /// frame logs how far the leader really moved and how far the dress's draped chains swing from hanging; a run is
    /// "blocked" while the stick is held and the leader moves under 15% of its free speed (<see cref="WallRunMeter"/>: a
    /// snap faster than any run is skipped, and a direction that covers under 2 units fails). <c>--walk-wall-max=DEG</c>
    /// fails the run when a blocked frame swings further than DEG; <c>--walk-clip=DIR</c> records a 60 fps clip;
    /// <c>--walk-choice=NAME</c> walks another choice (e.g. <c>yuna</c>), <c>--walk-stick=F</c> holds the stick at F
    /// (0.55 walks, 1 runs; under about 0.38 is inside the game's stick dead zone) and <c>--walk-rest=S</c>
    /// stands S seconds after each direction (idle); <c>--walk-cam=train|side|behind|front</c> (lane B616) puts
    /// a close camera on the walker (<c>train</c>: her and the floor behind her) and takes a picture at the end of each
    /// stand (<c>wall-DIRECTION.png</c>).</item>
    /// <item><c>hair</c> (lane B534): measures the hanging hair of each walk choice at each game speed while walking and
    /// standing (<see cref="Hair"/>; docs/dev-tools.md).</item>
    /// <item><c>event</c> (lane B525; devsave 6, Besaid beach, chests unopened): with Auron chosen, logs one line per
    /// change of control, camera cut, message window, leader motion or drawn model through a talk (worker 7), a chest
    /// (worker 16), a battle, a look switch and a room change (<c>--walk-jump</c>, default 17,0); legs that cannot run
    /// are logged and skipped, never a failure (pictures <c>event-*.png</c>). A random encounter during a wait is won
    /// through the battle-win gate (lane B525 (c)).</item>
    /// <item><c>census</c> (lane B541; any save whose leader is Tidus, any room through <c>--walk-jump</c>): with a
    /// choice made (<c>--walk-choice=NAME</c>, default <c>yuna-wedding</c>) opens the game's menu once (on the airship:
    /// the airship menu), then talks to each talkable worker of the room in turn (<c>--walk-talks=</c> list of ids and
    /// <c>a-b</c> ranges or <c>all</c>; <c>--walk-skip=</c> never these), confirming dialogue and first choices and
    /// cancelling out of game menus (<c>--walk-census-max=S</c> per event, default 40). One line per change of every
    /// signal the gate reads and one summary line per interaction. Observations only: the run passes whenever it
    /// started, and an event that outlasts its limit ends it.</item>
    /// <item><c>sphere</c> (lane B541; <c>--walk-sphere=WORKER</c>, a save sphere's worker id as the census lists it):
    /// touches it, confirms its window, cancels out of the save screen and waits for control: every frame the game
    /// draws the leader it must be drawn as the walker (pictures <c>sphere-*.png</c>).</item>
    /// <item><c>rooms</c> (lane B573; <c>--walk-rooms=MAP,ENT;MAP,ENT;...</c>, <c>--walk-exit=MAP</c>,
    /// <c>--walk-choice=NAME</c>, default <c>rikku</c>): with <c>--walk-exit</c> first walks out of the save's room by its
    /// exit to MAP (click to move), then jumps to each room in turn, and walks there with the stick
    /// (<c>--walk-seconds=S</c>, default 12, turning every 1.5 s). Counted from what the renderer draws each frame
    /// (its walk slot, <see cref="StateView3D.WalkSlotForTest"/>) whenever the game shows Tidus on stage: the room's
    /// entry before control (visible frames: how many drew the walker, found no leader, waited for the walker's
    /// model or were handed back; frames under a fade are logged, not judged) and, outside battle, the frames drawn
    /// as the walker, the frames under control that showed the game's own Tidus, and the flips between the two while
    /// control lasted, with every mini-game state seen. It fails on any Tidus frame under control, on a flip, on a
    /// walked exit's visible entry frame that was not the walker, and on a room it could not reach or count (a
    /// leader the game swapped, the chocobo, is reported, not judged; pictures <c>room-MAP-*.png</c>).
    /// <c>--walk-choice=story</c> is the comparison run: it counts nothing.</item>
    /// <item><c>people</c> (lane mp-full-avatar-roster; a save with control in an open room, e.g. 7): each of <c>--walk-choices=A,B</c>
    /// (default: the people of the story whose motions are a shared skeleton's) as the leader and, beside them, as another
    /// player's figure, standing, walking and running in Classic and in Remastered (<see cref="People"/>).</item>
    /// </list>
    /// Each step fails after 5 s without progress (the room loads after 120 s).
    /// </summary>
    internal sealed class WalkModelSelfTest : MonoBehaviour
    {
        private const string ModId = "walk-model";
        private const string Row = "walker";

        private string _mode = "", _folder = "", _bundled = "", _stores = "", _shots = "";
        private int _costSeconds, _jumpMap = 17, _jumpEntrance;
        private double _censusMax = 40;
        private bool _started, _finish;
        private double _nextWin;
        private readonly string[] _args = Environment.GetCommandLineArgs();
        private readonly List<string> _lines = new List<string>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Arg("selftest-walk-model") is not { Length: > 0 } mode) return;
            var test = new GameObject("Walk model check").AddComponent<WalkModelSelfTest>();
            DontDestroyOnLoad(test.gameObject);
            test._mode = mode.Trim().ToLowerInvariant();
            test._folder = Path.Combine(Paths.Data, "selftest-walk-mods");
            test._bundled = Path.Combine(Paths.Data, "selftest-walk-bundled");
            test._stores = Path.Combine(Paths.Data, "selftest-walk-stores");
            string shots = GameSettings.Arg("walk-shots") ?? "";
            test._shots = shots.Length == 0 ? Path.Combine(Paths.Data, "walk-shots")
                : Path.IsPathRooted(shots) ? shots : Path.Combine(Paths.Data, shots);
            test._costSeconds = GameSettings.Int("walk-cost", 0);
            test._censusMax = Math.Clamp(GameSettings.Float("walk-census-max", 40f), 5f, 300f);
            if (GameSettings.Arg("walk-jump") is { Length: > 0 } jump)
            {
                var p = jump.Split(',');
                if (!int.TryParse(p[0], out test._jumpMap) || (p.Length > 1 && !int.TryParse(p[1], out test._jumpEntrance)))
                { test.Finish(false, $"bad --walk-jump={jump} (use MAP,ENTRANCE)"); return; }
            }
            try { test.PrepareFolders(); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            { test.Finish(false, "preparing the walk-model mod folder: " + e.Message); return; }
            ModRuntime.FolderOverride = test._folder;
            ModRuntime.BundledOverride = test._bundled;
            ModRuntime.StoreOverride = test._stores;
        }

        private static void CopyDir(string src, string dst)
        {
            Directory.CreateDirectory(dst);
            foreach (var file in Directory.GetFiles(src))
                if (!file.EndsWith(".meta", StringComparison.Ordinal))
                    File.Copy(file, Path.Combine(dst, Path.GetFileName(file)), true);
        }

        private void PrepareFolders()
        {
            foreach (var dir in new[] { _folder, _bundled, _stores })
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(_folder);
            Directory.CreateDirectory(_shots);
            string src = Path.Combine(Application.streamingAssetsPath, "mods", ModId);
            if (!Directory.Exists(src)) throw new IOException($"missing bundled mod folder {src}");
            string dst = Path.Combine(_bundled, ModId);
            CopyDir(src, dst);
            string toml = Path.Combine(dst, "mod.toml");
            string text = File.ReadAllText(toml);
            if (!text.Contains("enabled = false")) throw new IOException("the bundled walk-model's mod.toml lacks 'enabled = false'");
            File.WriteAllText(toml, text.Replace("enabled = false", "enabled = true"));
        }

        private void Update()
        {
            if (_started || _finish || GameHost.Instance is not { Started: true } host) return;
            _started = true;
            if (_mode == "people")
            {
                SelfTestSteps.Start(this, People(host), GameSettings.Int("selftest-timeout", 420), why => Finish(false, why));
                return;
            }
            StartCoroutine(_mode == "walk" ? Walk(host) : _mode == "cutscene" ? Cutscene(host) : _mode == "wall" ? Wall(host)
                : _mode == "hair" ? Hair(host) : _mode == "event" ? Event(host) : _mode == "census" ? Census(host) : _mode == "sphere" ? Sphere(host)
                : _mode == "rooms" ? Rooms(host) : Unknown());
        }

        private IEnumerator Unknown()
        {
            Finish(false, $"unknown mode '{_mode}' (use walk, cutscene, wall, hair, event, census or sphere)");
            yield break;
        }

        // ---- waiting ----

        /// <summary>Asks for the room jump, again for up to 10 s while the game turns it down (a room still settling, a
        /// script holding the field), and again (up to 4 times) when a queued jump has not left the room 8 s later (on
        /// the airship, save 67, the cabin's own script sometimes drops it); fails with the game's reason.</summary>
        private IEnumerator Jump(GameHost host)
        {
            _waitOk = false;
            int from = host.View.Current?.World.Map ?? -1;
            string why = "";
            for (int ask = 1; ask <= 4; ask++)
            {
                bool queued = false;
                for (double end = Time.realtimeSinceStartupAsDouble + 10; ;)
                {
                    if (host.Game!.RequestMapJump(_jumpMap, _jumpEntrance)) { queued = true; break; }
                    why = host.Game.LastError;
                    if (Time.realtimeSinceStartupAsDouble > end) break;
                    for (double next = Time.realtimeSinceStartupAsDouble + .25; Time.realtimeSinceStartupAsDouble < next;) yield return null;
                }
                if (!queued)
                {
                    // the observing modes fail soft (their room steps log the block); other modes fail as before
                    if (Soft) { Debug.Log($"ffx selftest walk-model: RequestMapJump({_jumpMap},{_jumpEntrance}) refused for 10 s: {why}"); yield break; }
                    Finish(false, $"RequestMapJump({_jumpMap},{_jumpEntrance}) refused for 10 s: {why}"); yield break;
                }
                for (double end = Time.realtimeSinceStartupAsDouble + 8; Time.realtimeSinceStartupAsDouble < end;)
                {
                    // A view gone (the loading screen) or another room: the game is leaving.
                    if (host.View.Current is not { } now || now.World.Map != from) { _waitOk = true; yield break; }
                    yield return null;
                }
                Debug.Log($"ffx selftest walk-model: the jump to room {_jumpMap} was queued but room {from} did not change in 8 s (ask {ask})");
            }
            if (Soft) { Debug.Log($"ffx selftest walk-model: RequestMapJump({_jumpMap},{_jumpEntrance}) was queued 4 times but room {from} never changed"); yield break; }
            Finish(false, $"RequestMapJump({_jumpMap},{_jumpEntrance}) was queued 4 times but room {from} never changed");
        }

        /// <summary>
        /// Waits for <paramref name="ok"/>; fails after <paramref name="seconds"/>. Sets <see cref="_waitOk"/></summary>
        /// While it waits, a battle runs (<see cref="DriveBattle"/>): a random encounter mid-walk (Thunder Plains
        /// kami03) needs its commands issued or it idles forever and the wait times out in the battle (seen
        /// 2026-12-18: 120 s in <c>/btlmap/kami/kami00_a/</c>).
        /// </summary>
        private IEnumerator Until(Func<bool> ok, double seconds, string what)
        {
            _waitOk = false;
            double end = Time.realtimeSinceStartupAsDouble + seconds;
            double nextTap = 0;
            while (!ok())
            {
                if (Time.realtimeSinceStartupAsDouble > end) { Finish(false, $"waited {seconds:0} s for {what}: {Describe()}"); yield break; }
                var host = GameHost.Instance;
                var s = host?.View.Current;
                if (host != null && s != null && s.World.Battle && Time.realtimeSinceStartupAsDouble > nextTap
                    && DriveBattle(host, s))
                    nextTap = Time.realtimeSinceStartupAsDouble + 0.6;
                yield return null;
            }
            _waitOk = true;
        }

        private bool _waitOk, _won;

        /// <summary>
        /// Drives a battle the check fell into, one step. The battle-win gate ends it (<see
        /// cref="SelfTestInput.RequestBattleWinForSelfTest"/>: a self-test run in a development build; asked again
        /// 3 s later while the battle window is still up), and confirm taps drive the menus and the results meanwhile.
        /// True when the win or a tap was sent; sets <see cref="_won"/>.
        /// </summary>
        private bool DriveBattle(GameHost host, Snapshot s)
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (s.Menus.BattleWindow != 0 && !s.Menus.BattleEnd.Open && now > _nextWin)
            {
                _nextWin = now + 3.0;
                if (SelfTestInput.RequestBattleWinForSelfTest(host, _args))
                {
                    if (!_won) Debug.Log($"ffx selftest walk-model: battle won through the battle-win gate at update {s.Update} map {s.World.Map}");
                    _won = true;
                    return true;
                }
            }
            return SelfTestInput.TapIfIdle(host, 0x1c);
        }

        private static int _leaderSlot = -1;

        /// <summary>The actor flagged as the player (<c>g_Player</c>) that has a model; remembers its slot.</summary>
        private static Actor? Leader()
        {
            if (GameHost.Instance?.View.Current is null) return null;
            foreach (var f in GameHost.Instance.View.Actors())
                if (f.Actor.Player && f.Actor.Model.Length > 0) { _leaderSlot = f.Actor.Slot; return f.Actor; }
            return null;
        }

        /// <summary>
        /// The player's leader, or the actor on the slot the player was last flagged on: an event that takes control
        /// (a save sphere) clears the flag while its actor stays in the room, so the census still has a leader to watch.
        /// </summary>
        private static Actor? AnyLeader()
        {
            var l = Leader();
            if (l != null || _leaderSlot < 0 || GameHost.Instance?.View.Current is null) return l;
            foreach (var f in GameHost.Instance.View.Actors())
                if (f.Actor.Slot == _leaderSlot && f.Actor.Model.Length > 0) return f.Actor;
            return null;
        }

        private bool Soft => _mode == "event" || _mode == "census" || _mode == "sphere";

        private static bool FieldReady()
        {
            if (GameHost.Instance?.View.Current is not { } s || StateView3D.Instance is not { } world) return false;
            return !s.World.Battle && !s.World.MapChange && s.World.PlayerControl && world.MapLevel == s.World.Level
                && world.ModelsPending == 0 && world.Posed.Models > 0
                && WarpWait.HoldsClear(GameHost.Instance); // lane B588: a held room ignores the stick
        }

        private static string Describe()
        {
            var l = Leader();
            var w = StateView3D.Instance;
            string key = l != null && w != null ? w.PoolKeyForTest(l.Slot) ?? "-" : "-";
            var s = GameHost.Instance?.View.Current;
            return $"leader={l?.Model ?? "none"} slot={l?.Slot} key={key} walkSlot={w?.WalkSlotForTest} choice={WalkModel.ChosenMember}/"
                + $"{WalkModel.ChosenOutfit} story={WalkModel.StoryModel} shown={WalkModel.ShownModel} status={WalkModel.Status} "
                + $"control={s?.World.PlayerControl} level={s?.World.Level} classic={LiveLook.Classic} hd={ModelDetailSettings.HighDetailFieldEnabled}";
        }

        /// <summary>True when the leader is drawn as <paramref name="visual"/>: the decision and the instance on the slot agree.</summary>
        private static bool DrawnAs(string visual)
        {
            var l = Leader();
            if (l == null || StateView3D.Instance is not { } w) return false;
            return WalkModel.Status == WalkModel.StatusShown && WalkModel.ShownModel == visual && w.WalkSlotForTest == l.Slot
                && w.PoolKeyForTest(l.Slot) == WalkModel.PoolKey(l.Model, visual);
        }

        /// <summary>
        /// Writes the frame as <c>&lt;name&gt;.png</c>, taking it again (15 frames apart, for up to 5 s) while it reads back
        /// near black, as a room's fade-in does for its first frames (a busy shared GPU stretched one past 90 frames).
        /// </summary>
        private IEnumerator Shot(string name, bool scene = false)
        {
            Texture2D? rgba = null;
            double luma = 0;
            // a scene's own fades are dark by design: one capture, never a failure (the caller keeps only lit ones)
            float until = Time.realtimeSinceStartup + (scene ? 0f : 5f);
            for (int attempt = 0; attempt == 0 || Time.realtimeSinceStartup < until; attempt++)
            {
                if (rgba != null) { Destroy(rgba); for (int i = 0; i < 15; i++) yield return null; }
                yield return new WaitForEndOfFrame();
                rgba = ScreenCapture.CaptureScreenshotAsTexture();
                var px = rgba.GetPixels32();
                long sum = 0;
                int step = Math.Max(1, px.Length / 4096), n = 0;
                for (int i = 0; i < px.Length; i += step, n++) sum += px[i].r + px[i].g + px[i].b;
                luma = n > 0 ? sum / (n * 3.0) : 0;
                if (luma >= 5) break;
            }
            string file = Path.Combine(_shots, name + ".png");
            File.WriteAllBytes(file, rgba!.EncodeToPNG());
            Destroy(rgba);
            Debug.Log($"ffx selftest walk-model: picture {name}: {file} (mean luma {luma:0.0})");
            _lastLuma = luma;
            if (luma < 5 && !scene) Finish(false, $"picture {name} stayed black (mean luma {luma:0.0})");
        }

        private double _lastLuma;

        /// <summary>
        /// Lane B534: each C# cloth surface of the walker's hang angle, and (with <paramref name="depth"/>) how deep its
        /// deepest free slot is in its body, this frame, added per submesh.
        /// </summary>
        private static void SampleHangs(IDictionary<int, List<float>> into, IDictionary<int, List<float>>? depth = null)
        {
            var l = Leader();
            if (l == null || StateView3D.Instance?.ActorModel(l.Slot) is not { } model
                || Runtime.Effects.EffectsRuntime.Instance?.Cloth is not { } cloth) return;
            cloth.SampleHangs(model, into, depth);
        }

        /// <summary>What drives each of the walker's cloth surfaces (the game, the C# cloth, or nothing).</summary>
        private static string ClothSources()
        {
            var l = Leader();
            if (l == null || StateView3D.Instance?.ActorModel(l.Slot) is not { } model
                || Runtime.Effects.EffectsRuntime.Instance?.Cloth is not { } cloth) return "-";
            var sb = new System.Text.StringBuilder();
            cloth.DescribeSources(model, sb);
            return sb.Length > 0 ? sb.ToString() : "(none)";
        }

        private IEnumerator LoadMod()
        {
            _waitOk = false;
            ModRuntime? mods;
            double end = Time.realtimeSinceStartupAsDouble + 30;
            while ((mods = ModRuntime.Instance) == null || !mods.On || mods.Host.Find(ModId) == null)
            {
                if (Time.realtimeSinceStartupAsDouble > end) { Finish(false, $"walk-model never loaded (loader on: {mods?.On}; the check needs --mods)"); yield break; }
                yield return null;
            }
            var mod = mods.Host.Find(ModId);
            if (!mod.Running) { Finish(false, "walk-model failed: " + mod.Error); yield break; }
            _waitOk = true;
        }

        private static bool Choose(string value) =>
            ModRuntime.Instance is { } mods && mods.Host.SetModSettingValue(ModId, Row, value);

        // ---- walk ----

        private IEnumerator Walk(GameHost host)
        {
            yield return LoadMod();
            if (!_waitOk) yield break;
            var mods = ModRuntime.Instance!;
            yield return Until(FieldReady, 120, "the field with the player's control");
            if (!_waitOk) yield break;
            Debug.Log("ffx selftest walk-model: field: " + Describe());

            bool x2 = ModelDetailSettings.X2ArchiveAvailable;
            var choices = new[] { ("yuna", "yuna", ""), ("auron", "auron", ""), (x2 ? "rikku-x2-thief" : "rikku", "rikku", x2 ? "x2-thief" : ""),
                ("yuna-wedding", "yuna", "wedding") };
            var looks = new[] { ("classic", true, false), ("remastered", false, false), ("remastered-hd", false, true) };
            foreach (var (lookName, classic, hd) in looks)
            {
                LiveLook.Set(classic, "selftest-walk-model");
                ModelDetailSettings.OverrideForTest(null, hd);
                ModelDetailSettings.NotifyChanged();
                foreach (var (value, member, outfit) in choices)
                {
                    // a random encounter can still be running at a leg boundary (Thunder Plains kami03);
                    // wait it out (Until drives its menus with confirm taps) instead of failing on no leader.
                    yield return Until(FieldReady, 120, "the field again after a random encounter");
                    if (!_waitOk) yield break;
                    if (!Choose(value)) { Finish(false, $"the mod has no '{Row}' row to set to {value}"); yield break; }
                    if (WalkModel.ChosenMember != member || WalkModel.ChosenOutfit != outfit)
                    { Finish(false, $"row {value} chose {WalkModel.ChosenMember}/{WalkModel.ChosenOutfit}"); yield break; }
                    var leader = Leader();
                    if (leader == null) { Finish(false, "no leader: " + Describe()); yield break; }
                    string? want = WalkModel.Visual(leader.Model, ModelDetailSettings.HighDetailFieldEnabled, LiveLook.Classic,
                        WalkModel.ChoiceNeedsX2 && x2);
                    if (want == null) { Finish(false, $"{value} in {lookName} picks no model for {leader.Model}"); yield break; }
                    yield return Until(() => DrawnAs(want), 10, $"{value} drawn as {want} in {lookName}");
                    if (!_waitOk) yield break;
                    // walk: the walker moves with the leader, and the leader moves. A random encounter
                    // mid-walk (Thunder Plains kami03) rightly suppresses the walker for the battle; that
                    // is not a keep failure, so `kept` is only judged in the field (and the leg re-waits
                    // for the field before the second pass). The leg still fails when the walker is not
                    // drawn as chosen with control, after the battle settles.
                    Vector3 from = Leader()!.Position;
                    GameInput.SyntheticStick = new Vector2(0.2f, 1f);
                    double walkEnd = Time.realtimeSinceStartupAsDouble + 1.0;
                    bool kept = true;
                    while (Time.realtimeSinceStartupAsDouble < walkEnd)
                    {
                        if (FieldReady()) kept &= DrawnAs(want);
                        yield return null;
                    }
                    GameInput.SyntheticStick = Vector2.zero;
                    float moved = Vector3.Distance(from, Leader()!.Position);
                    yield return Shot($"{value}-{lookName}");
                    yield return Until(FieldReady, 120, "the field again after a random encounter");
                    if (!_waitOk) yield break;
                    GameInput.SyntheticStick = new Vector2(-0.2f, -1f);
                    walkEnd = Time.realtimeSinceStartupAsDouble + 1.0;
                    while (Time.realtimeSinceStartupAsDouble < walkEnd)
                    {
                        if (FieldReady()) kept &= DrawnAs(want);
                        yield return null;
                    }
                    GameInput.SyntheticStick = Vector2.zero;
                    if (FieldReady()) kept &= DrawnAs(want);
                    string line = $"{value} {lookName}: drawn as {want} ({WalkModel.PoolKey(leader.Model, want)}), walked {moved:0.0} units, "
                        + $"kept while walking {kept}";
                    _lines.Add(line);
                    Debug.Log("ffx selftest walk-model: " + line + "; cloth:" + ClothSources());
                    if (!kept) { Finish(false, line + ": " + Describe()); yield break; }
                    if (moved < 2f) { Finish(false, line + ": the leader did not walk"); yield break; }
                }
            }
            LiveLook.Set(false, "selftest-walk-model");
            ModelDetailSettings.OverrideForTest(null, null);
            ModelDetailSettings.NotifyChanged();

            if (_costSeconds > 0)
            {
                yield return Cost(mods);
                if (_finish) yield break;
            }

            // a room change keeps the walker
            if (!Choose("auron")) { Finish(false, "cannot choose auron"); yield break; }
            yield return Until(() => DrawnAs(WalkModel.Visual(Leader()?.Model ?? "c001", ModelDetailSettings.HighDetailFieldEnabled,
                LiveLook.Classic, false) ?? "?"), 10, "auron drawn before the room change");
            if (!_waitOk) yield break;
            int fromMap = host.View.Current!.World.Map;
            yield return Jump(host);
            if (!_waitOk) yield break;
            yield return Until(() => host.View.Current is { } s && s.World.Map == _jumpMap && FieldReady(), 120, $"room {_jumpMap} with control");
            if (!_waitOk) yield break;
            string room2 = WalkModel.Visual(Leader()?.Model ?? "c001", ModelDetailSettings.HighDetailFieldEnabled, LiveLook.Classic, false) ?? "?";
            yield return Until(() => DrawnAs(room2), 10, $"auron drawn in room {_jumpMap}");
            if (!_waitOk) yield break;
            yield return Shot($"auron-room-{_jumpMap}");
            _lines.Add($"room {fromMap} -> {_jumpMap}: still drawn as {room2}");

            // Story and turning the mod off put the story's Tidus back
            if (!Choose("story")) { Finish(false, "cannot choose story"); yield break; }
            yield return Until(() => !WalkModel.Chosen && WalkModel.Status == WalkModel.StatusOff && StateView3D.Instance!.WalkSlotForTest < 0,
                5, "Story to put Tidus back");
            if (!_waitOk) yield break;
            Choose("lulu");
            yield return Until(() => WalkModel.Status == WalkModel.StatusShown, 10, "lulu before turning the mod off");
            if (!_waitOk) yield break;
            mods.Host.SetEnabled(ModId, false);
            yield return Until(() => !WalkModel.Chosen && StateView3D.Instance!.WalkSlotForTest < 0, 5, "turning the mod off to put Tidus back");
            if (!_waitOk) yield break;
            yield return Shot("mod-off");
            _lines.Add("Story and mod off: Tidus back");
            Finish(true, string.Join("; ", _lines));
        }

        // ---- wall (lane B514) ----

        private IEnumerator Wall(GameHost host)
        {
            yield return LoadMod();
            if (!_waitOk) yield break;
            yield return Until(FieldReady, 120, "the field with the player's control");
            if (!_waitOk) yield break;
            LiveLook.Set(false, "selftest-walk-model");
            if (GameSettings.Arg("walk-jump") is { Length: > 0 } && host.View.Current!.World.Map != _jumpMap)
            {
                yield return Jump(host);
                if (!_waitOk) yield break;
                yield return Until(() => host.View.Current is { } s && s.World.Map == _jumpMap && FieldReady(), 120, $"room {_jumpMap} with control");
                if (!_waitOk) yield break;
            }
            string choice = GameSettings.Arg("walk-choice") is { Length: > 0 } c ? c.Trim().ToLowerInvariant() : "yuna-wedding";
            if (!Choose(choice)) { Finish(false, $"cannot choose {choice}"); yield break; }
            string want = WalkModel.Visual(Leader()?.Model ?? "c001", ModelDetailSettings.HighDetailFieldEnabled, LiveLook.Classic, false) ?? "?";
            yield return Until(() => DrawnAs(want), 15, $"{choice} drawn as {want}");
            if (!_waitOk) yield break;
            for (double settle = Time.realtimeSinceStartupAsDouble + 1.5; Time.realtimeSinceStartupAsDouble < settle;) yield return null;
            Debug.Log("ffx selftest walk-model: wall: " + Describe() + "; cloth:" + ClothSources());

            float max = GameSettings.Float("walk-wall-max", 0f);
            string clipDir = GameSettings.Arg("walk-clip") ?? "";
            Runtime.UI.Battle.Overdrive.FrameClip? clip = null;
            int prevCap = Application.targetFrameRate, prevVsync = QualitySettings.vSyncCount;
            if (clipDir.Length > 0)
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = 60;
                clip = new Runtime.UI.Battle.Overdrive.FrameClip(Path.IsPathRooted(clipDir) ? clipDir : Path.Combine(Paths.Data, clipDir), 2400);
            }
            var world = StateView3D.Instance!;
            float strength = Mathf.Clamp(GameSettings.Float("walk-stick", 1f), 0.05f, 1f);
            double rest = Mathf.Clamp(GameSettings.Float("walk-rest", 0.8f), 0.2f, 10f);
            var dirs = new[] { ("up", new Vector2(0, 1)), ("right", new Vector2(1, 0)), ("down", new Vector2(0, -1)), ("left", new Vector2(-1, 0)) };
            float worstBlocked = 0f;
            // Lane B616: a random battle ends the walk (omeg00): F3, the encounter booster, until it reads none
            for (int tries = 0; tries < 8 && host.View.Current is { } b && b.Boosters.Encounters != 0; tries++)
            {
                SelfTestInput.TapIfIdle(host, 0x3d, 3);
                for (double until = Time.realtimeSinceStartupAsDouble + .6; Time.realtimeSinceStartupAsDouble < until;) yield return null;
            }
            if (host.View.Current is { } on && on.Boosters.Encounters != 0)
                Debug.LogWarning($"ffx selftest walk-model: wall: F3 did not turn random battles off in 8 tries (encounter booster {on.Boosters.Encounters}); a battle may end the walk");
            // --walk-cam as in hair mode, and "train": from the side, low, with the floor in the picture
            string cam = (GameSettings.Arg("walk-cam") ?? "").ToLowerInvariant();
            Vector3 camFwd = Vector3.zero;
            string? stuck = null;
            try
            {
                foreach (var (name, stick) in dirs)
                {
                    var free = new List<float>(256); var blocked = new List<float>(256);
                    var freeMean = new List<float>(256); var blockedMean = new List<float>(256);
                    int floorFrames = 0;
                    var meter = new WallRunMeter();
                    Vector3 last = Leader()?.Position ?? Vector3.zero;
                    double end = Time.realtimeSinceStartupAsDouble + 2.5;
                    GameInput.SyntheticStick = stick * strength;
                    while (Time.realtimeSinceStartupAsDouble < end)
                    {
                        if (clip != null) { yield return new WaitForEndOfFrame(); clip.Frame(host.View.Current?.Update ?? 0); }
                        else yield return null;
                        FollowCam(cam, ref camFwd);
                        float dt = Mathf.Max(Time.unscaledDeltaTime, 1e-4f);
                        Vector3 now = Leader()?.Position ?? last;
                        Vector3 step = now - last; step.y = 0f;
                        last = now;
                        var kind = meter.Step(step.magnitude, dt);
                        float angle = world.WalkerDrapeAngleDeg();
                        if (angle < 0f || kind == WallRunMeter.Kind.Jump) continue;
                        float mean = world.WalkerDrapeMeanDeg(out int onFloor);
                        if (onFloor > 0) floorFrames++;
                        if (kind == WallRunMeter.Kind.Blocked) { blocked.Add(angle); blockedMean.Add(mean); }
                        else { free.Add(angle); freeMean.Add(mean); }
                    }
                    GameInput.SyntheticStick = Vector2.zero;
                    for (double still = Time.realtimeSinceStartupAsDouble + rest; Time.realtimeSinceStartupAsDouble < still;)
                    {
                        if (clip != null) { yield return new WaitForEndOfFrame(); clip.Frame(host.View.Current?.Update ?? 0); }
                        else yield return null;
                        FollowCam(cam, ref camFwd);
                    }
                    if (cam.Length > 0) yield return Shot("wall-" + name);
                    float worst = blocked.Count > 0 ? Max(blocked) : 0f;
                    worstBlocked = Mathf.Max(worstBlocked, worst);
                    string line = string.Format(CultureInfo.InvariantCulture,
                        "wall {0}: travelled {1:0.0} units (top speed {2:0.0}/s); drape swing from hanging free frames {3} max {4:0.0} deg, "
                        + "blocked frames {5} max {6:0.0} deg; mean over the links free {7:0.0} deg, blocked {8:0.0} deg (p95 {9:0.0}); "
                        + "frames on the floor {10}; jumps skipped {11}", name, meter.Travelled, meter.FreeSpeed, free.Count,
                        free.Count > 0 ? Max(free) : 0f, blocked.Count, worst, Average(freeMean), Average(blockedMean),
                        P95(blockedMean), floorFrames, meter.Jumps);
                    _lines.Add(line);
                    Debug.Log("ffx selftest walk-model: " + line);
                    if (!meter.Moved) stuck ??= name;
                }
            }
            finally
            {
                GameInput.SyntheticStick = Vector2.zero;
                if (clip != null)
                {
                    clip.Close();
                    Application.targetFrameRate = prevCap;
                    QualitySettings.vSyncCount = prevVsync;
                }
                if (cam.Length > 0 && StateView3D.Instance is { } cw) { cw.CloseUp = null; cw.CloseUpFov = 30f; }
            }
            if (clip != null)
            {
                double drain = Time.realtimeSinceStartupAsDouble + 15.0;
                while (clip.Pending > 0 && Time.realtimeSinceStartupAsDouble < drain) yield return null;
                Debug.Log($"ffx selftest walk-model: wall clip {clip.Frames} frames ({clip.Skipped} skipped) in {clipDir}");
            }
            yield return Shot("wall-end");
            if (stuck != null)
            {
                Finish(false, string.Join("; ", _lines) + $": the leader never moved {WallRunMeter.MinTravel:0} units going {stuck} "
                    + "(stick inside the dead zone, no control, or a wall at the start)");
                yield break;
            }
            if (max > 0f && worstBlocked > max)
            { Finish(false, string.Join("; ", _lines) + $": a blocked frame swung {worstBlocked:0.0} deg (limit {max:0.0})"); yield break; }
            Finish(true, string.Join("; ", _lines));
        }

        // ---- hair (lane B534) ----

        /// <summary>
        /// Lane B534: for each choice (<c>--walk-choices</c>, default <c>yuna,story</c>: the walker, then the story's own
        /// leader) and game speed (<c>--walk-speeds</c>, default 0.5,1,2), walks 3 s and stands 1.5 s at 60 fps, logging per
        /// drawn frame the hair's game time step, strand tip travel and swing (from its root), head move and offset-chain
        /// change (mean, p95, max), and pictures mid-walk. Fails a frame whose strand swings further than
        /// <c>--walk-hair-max=U</c> units (0: only measure).
        /// Review B534: the C# cloth surfaces' hang from vertical, and their depth in their body, are logged per window
        /// (<see cref="HangWindow"/>: <c>walk start</c>, <c>walk steady</c>, <c>stand</c>), not over the whole walk.
        /// <c>--walk-trace=DIR</c> writes <c>hangs.csv</c> (one row per frame and surface) without a clip's frames, and
        /// <c>--walk-seconds=S</c> shortens the walk.
        /// </summary>
        private IEnumerator Hair(GameHost host)
        {
            yield return LoadMod();
            if (!_waitOk) yield break;
            yield return Until(FieldReady, 120, "the field with the player's control");
            if (!_waitOk) yield break;
            LiveLook.Set(false, "selftest-walk-model");
            if (GameSettings.Arg("walk-jump") is { Length: > 0 } && host.View.Current!.World.Map != _jumpMap)
            {
                yield return Jump(host);
                if (!_waitOk) yield break;
                yield return Until(() => host.View.Current is { } s && s.World.Map == _jumpMap && FieldReady(), 120, $"room {_jumpMap} with control");
                if (!_waitOk) yield break;
            }
            var choices = (GameSettings.Arg("walk-choices") is { Length: > 0 } cs ? cs : "yuna,story").Split(',');
            var speeds = new List<double>();
            foreach (var part in (GameSettings.Arg("walk-speeds") is { Length: > 0 } sp ? sp : "0.5,1,2").Split(','))
                if (double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) speeds.Add(v);
            float limit = GameSettings.Float("walk-hair-max", 0f);
            float strength = Mathf.Clamp(GameSettings.Float("walk-stick", 0.55f), 0.05f, 1f);
            // review B534: a shorter walk (real seconds) keeps a ×4 run inside the room
            float walkSeconds = Mathf.Clamp(GameSettings.Float("walk-seconds", 3f), 0.5f, 30f);
            int prevCap = Application.targetFrameRate, prevVsync = QualitySettings.vSyncCount;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            float worst = 0f;
            string worstAt = "";
            Vector2 stick = new Vector2(0, 1);
            string clipDir = GameSettings.Arg("walk-clip") ?? "";
            Runtime.UI.Battle.Overdrive.FrameClip? clip = clipDir.Length > 0
                ? new Runtime.UI.Battle.Overdrive.FrameClip(Path.IsPathRooted(clipDir) ? clipDir : Path.Combine(Paths.Data, clipDir), 4000)
                : null;
            // --walk-cam=behind|side: a close camera on the walker (the game's camera keeps it small in most rooms)
            string cam = (GameSettings.Arg("walk-cam") ?? "").ToLowerInvariant();
            Vector3 camFwd = Vector3.zero;
            // with a clip, a per-frame trace beside it (trace.csv): which frame each spike is on
            var trace = clip != null ? new System.Text.StringBuilder("frame,choice,speed,phase,dt_ms,tip_travel,tip_swing,head_step,chain_step,tilt,offset,snaps,yaw\n") : null;
            // review B534: --walk-trace=DIR traces without the frames: hangs.csv, each C# cloth surface's hang and depth per frame
            string traceDir = GameSettings.Arg("walk-trace") ?? "";
            var hangTrace = clip == null && traceDir.Length > 0
                ? new System.Text.StringBuilder("frame,choice,speed,phase,window,sub,hang_deg,deep\n") : null;
            try
            {
                foreach (string raw in choices)
                {
                    string choice = raw.Trim().ToLowerInvariant();
                    if (!Choose(choice)) { Finish(false, $"cannot choose {choice}"); yield break; }
                    if (choice != "story")
                    {
                        string want = WalkModel.Visual(Leader()?.Model ?? "c001", ModelDetailSettings.HighDetailFieldEnabled, LiveLook.Classic, false) ?? "?";
                        yield return Until(() => DrawnAs(want), 15, $"{choice} drawn as {want}");
                        if (!_waitOk) yield break;
                    }
                    else
                    {
                        yield return Until(() => StateView3D.Instance!.WalkSlotForTest < 0, 15, "the story's leader back");
                        if (!_waitOk) yield break;
                    }
                    for (double settle = Time.realtimeSinceStartupAsDouble + 1.5; Time.realtimeSinceStartupAsDouble < settle;) yield return null;
                    Debug.Log($"ffx selftest walk-model: hair {choice}: " + Describe() + "; actors " + ActorModels());
                    // --walk-probe=MODEL: the hair of another actor drawn as MODEL (the same character as the real thing)
                    int probeSlot = Leader()?.Slot ?? -1;
                    if (choice == "story" && GameSettings.Arg("walk-probe") is { Length: > 0 } probeModel)
                    {
                        probeSlot = -2;
                        foreach (var f in host.View.Actors())
                            if (!f.Actor.Player && f.Shown && string.Equals(f.Actor.Model, probeModel, StringComparison.OrdinalIgnoreCase))
                            { probeSlot = f.Actor.Slot; break; }
                        Debug.Log($"ffx selftest walk-model: hair probe {probeModel}: slot {probeSlot}");
                    }
                    foreach (double speed in speeds)
                    {
                        host.Game!.SetSpeed(speed);
                        PartyHairRuntime.ProbeSlot = probeSlot;
                        // with a clip, the probed strands' solver inputs too (hair-CHOICE-xSPEED.rec): replayable offline
                        if (clip != null) PartyHairRuntime.ProbeRecord = new System.Text.StringBuilder(1 << 20);
                        var dt = new List<float>(512); var travel = new List<float>(512); var swing = new List<float>(512);
                        var restSwing = new List<float>(512);
                        var head = new List<float>(512); var chain = new List<float>(512);
                        var tilt = new List<float>(512); var offset = new List<float>(512);
                        int snaps = 0, frames = 0;
                        // review B534: per window (HangWindow), each surface's hang and its depth in its body
                        var hangs = new SortedDictionary<int, List<float>>[3];
                        var depths = new SortedDictionary<int, List<float>>[3];
                        for (int w = 0; w < 3; w++)
                        {
                            hangs[w] = new SortedDictionary<int, List<float>>();
                            depths[w] = new SortedDictionary<int, List<float>>();
                        }
                        foreach (var (phase, seconds, held) in new[] { ("walk", 3.0, stick), ("stand", 1.5, Vector2.zero) })
                        {
                            GameInput.SyntheticStick = held * strength;
                            bool shot = false;
                            double began = Time.realtimeSinceStartupAsDouble;
                            for (double end = began + seconds; Time.realtimeSinceStartupAsDouble < end;)
                            {
                                if (clip != null) { yield return new WaitForEndOfFrame(); clip.Frame(host.View.Current?.Update ?? 0); }
                                else yield return null;
                                FollowCam(cam, ref camFwd);
                                frames++;
                                dt.Add(PartyHairRuntime.ProbeGameDt * 1000f);
                                travel.Add(PartyHairRuntime.ProbeTipTravel);
                                swing.Add(PartyHairRuntime.ProbeTipSwing);
                                restSwing.Add(PartyHairRuntime.ProbeRestSwing);
                                head.Add(PartyHairRuntime.ProbeHeadStep);
                                chain.Add(PartyHairRuntime.ProbeChainStep);
                                tilt.Add(PartyHairRuntime.ProbeTilt);
                                offset.Add(PartyHairRuntime.ProbeOffset);
                                snaps += PartyHairRuntime.ProbeSnaps;
                                int window = HangWindow(phase, (float)((Time.realtimeSinceStartupAsDouble - began) * speed));
                                SampleHangs(hangs[window], depths[window]);
                                if (hangTrace != null)
                                    foreach (var kv in hangs[window])
                                    {
                                        var list = kv.Value;
                                        var deep = depths[window][kv.Key];
                                        hangTrace.AppendFormat(CultureInfo.InvariantCulture, "{0},{1},{2},{3},{4},{5},{6:0.0},{7:0.000}\n",
                                            frames, choice, speed, phase, WindowNames[window], kv.Key, list[list.Count - 1], deep[deep.Count - 1]);
                                    }
                                if (trace != null)
                                {
                                    float yaw = Leader() is { } tl && StateView3D.Instance?.RigView(tl.Slot) is { RootTransform: { } tr }
                                        ? tr.eulerAngles.y : float.NaN;
                                    trace.AppendFormat(CultureInfo.InvariantCulture,
                                        "{0},{1},{2},{3},{4:0.000},{5:0.0000},{6:0.0000},{7:0.0000},{8:0.0000},{9:0.00},{10:0.000},{11},{12:0.0}\n",
                                        clip?.Frames ?? frames, choice, speed, phase, PartyHairRuntime.ProbeGameDt * 1000f,
                                        PartyHairRuntime.ProbeTipTravel, PartyHairRuntime.ProbeTipSwing, PartyHairRuntime.ProbeHeadStep,
                                        PartyHairRuntime.ProbeChainStep, PartyHairRuntime.ProbeTilt, PartyHairRuntime.ProbeOffset,
                                        PartyHairRuntime.ProbeSnaps, yaw);
                                }
                                if (PartyHairRuntime.ProbeTipSwing > worst)
                                {
                                    worst = PartyHairRuntime.ProbeTipSwing;
                                    worstAt = $"{choice} x{speed} {phase}";
                                }
                                if (!shot && phase == "walk" && end - Time.realtimeSinceStartupAsDouble < 1.5)
                                {
                                    shot = true;
                                    // lane B534: what drives each cloth surface of the walker mid-walk (C# cloth: its body capsules, depth)
                                    Debug.Log($"ffx selftest walk-model: hair {choice} x{speed.ToString(CultureInfo.InvariantCulture)} cloth:" + ClothSources());
                                    // lane B568: the walker's bones posed from its own clips, and the frames they took them
                                    if (StateView3D.Instance is { } ov)
                                        Debug.Log($"ffx selftest walk-model: hair {choice} x{speed.ToString(CultureInfo.InvariantCulture)} own: tracks "
                                            + $"{ov.WalkOwnTrackCount} own-bone frames {ov.WalkOwnBoneFrames} own-move frames {ov.WalkOwnFrames}");
                                    yield return Shot($"hair-{choice}-x{speed.ToString(CultureInfo.InvariantCulture)}");
                                }
                                // lane B570: and one standing, near the stand's end (the walker at rest)
                                if (!shot && phase == "stand" && end - Time.realtimeSinceStartupAsDouble < 0.4)
                                {
                                    shot = true;
                                    yield return Shot($"hair-{choice}-x{speed.ToString(CultureInfo.InvariantCulture)}-stand");
                                }
                            }
                            GameInput.SyntheticStick = Vector2.zero;
                        }
                        if (PartyHairRuntime.ProbeRecord is { } rec)
                        {
                            PartyHairRuntime.ProbeRecord = null;
                            string recDir = Path.IsPathRooted(clipDir) ? clipDir : Path.Combine(Paths.Data, clipDir);
                            Directory.CreateDirectory(recDir);
                            File.WriteAllText(Path.Combine(recDir, $"hair-{choice}-x{speed.ToString(CultureInfo.InvariantCulture)}.rec"), rec.ToString());
                        }
                        stick = -stick; // back the other way next time, so the walk stays in the room
                        string line = string.Format(CultureInfo.InvariantCulture,
                            "hair {0} x{1}: frames {2}, strand resets {3}; game dt ms {4}; tip travel {5}; tip swing {6}; rest swing {7}; "
                            + "head step {8}; chain step {9}; head tilt deg {11}; offset from rest {12}; active strands {10}", choice, speed, frames, snaps, Stats(dt),
                            Stats(travel), Stats(swing), Stats(restSwing), Stats(head), Stats(chain), PartyHairRuntime.ActiveStrands,
                            Stats(tilt), Stats(offset));
                        _lines.Add(line);
                        Debug.Log("ffx selftest walk-model: " + line);
                        // review B534: each C# cloth surface's hang from vertical per window (the walk's start, its steady part,
                        // standing), not one moment and not mixed: a turn's swing is not the walk's hang. Depth: the deepest
                        // free slot's share of its body's radius over the window.
                        for (int w = 0; w < 3; w++)
                        {
                            if (hangs[w].Count == 0) continue;
                            var hb = new System.Text.StringBuilder();
                            foreach (var kv in hangs[w])
                                hb.Append(" [sub ").Append(kv.Key).Append(' ').Append(DegStats(kv.Value)).Append(" deep max ")
                                  .Append(Max(depths[w][kv.Key]).ToString("0.00", CultureInfo.InvariantCulture)).Append(']');
                            Debug.Log($"ffx selftest walk-model: hair {choice} x{speed.ToString(CultureInfo.InvariantCulture)} cloth hang deg ({WindowNames[w]}):" + hb);
                        }
                    }
                }
            }
            finally
            {
                GameInput.SyntheticStick = Vector2.zero;
                PartyHairRuntime.ProbeSlot = -1;
                PartyHairRuntime.ProbeRecord = null;
                host.Game?.SetSpeed(1);
                clip?.Close();
                Application.targetFrameRate = prevCap;
                QualitySettings.vSyncCount = prevVsync;
                if (cam.Length > 0 && StateView3D.Instance is { } cw) { cw.CloseUp = null; cw.CloseUpFov = 30f; }
            }
            if (clip != null)
            {
                double drain = Time.realtimeSinceStartupAsDouble + 15.0;
                while (clip.Pending > 0 && Time.realtimeSinceStartupAsDouble < drain) yield return null;
                Debug.Log($"ffx selftest walk-model: hair clip {clip.Frames} frames ({clip.Skipped} skipped) in {clipDir}");
                if (trace != null)
                    File.WriteAllText(Path.Combine(Path.IsPathRooted(clipDir) ? clipDir : Path.Combine(Paths.Data, clipDir), "trace.csv"), trace.ToString());
            }
            if (hangTrace != null)
            {
                string hangDir = Path.IsPathRooted(traceDir) ? traceDir : Path.Combine(Paths.Data, traceDir);
                Directory.CreateDirectory(hangDir);
                File.WriteAllText(Path.Combine(hangDir, "hangs.csv"), hangTrace.ToString());
                Debug.Log($"ffx selftest walk-model: hair trace: {Path.Combine(hangDir, "hangs.csv")}");
            }
            if (limit > 0f && worst > limit)
            { Finish(false, string.Join("; ", _lines) + $": a strand swung {worst:0.00} units in a frame ({worstAt}; limit {limit:0.00})"); yield break; }
            Finish(true, string.Join("; ", _lines) + $"; worst swing {worst:0.00} ({worstAt})");
        }

        /// <summary>
        /// Lane B534: points the close-up camera at the leader's hips from behind (or the right side), following the
        /// leader's facing smoothed over about half a second so the walk's sway shows against a steady frame.
        /// </summary>
        private static void FollowCam(string mode, ref Vector3 fwd)
        {
            if (mode.Length == 0 || StateView3D.Instance is not { } world || Leader() is not { } l) return;
            if (world.RigView(l.Slot) is not { RootTransform: { } root } rig) return;
            Vector3 face = root.forward;
            face.y = 0f;
            if (face.sqrMagnitude < 1e-6f) return;
            face.Normalize();
            fwd = fwd == Vector3.zero ? face : Vector3.Slerp(fwd, face, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 4f)).normalized;
            Vector3 hips = rig.Bone(FFXU.Runtime.Animation.CanonicalRig.Hips) is { } h ? h.position : root.position;
            Vector3 head = rig.Bone(FFXU.Runtime.Animation.CanonicalRig.Head) is { } hd ? hd.position : hips + Vector3.up * 8f;
            float height = Mathf.Max(2f, head.y - root.position.y);
            Vector3 at = Vector3.Lerp(hips, head, 0.35f);
            if (mode == "train")
            {
                Vector3 low = root.position + Vector3.up * height * 0.3f + fwd * height * 0.5f;
                world.CloseUpFov = 30f;
                world.CloseUp = (low + (Vector3.Cross(Vector3.up, fwd) + Vector3.up * 0.3f).normalized * height * 4.2f, low);
                return;
            }
            // the retargeted rig root faces away from the face here (a "-fwd" camera showed the front)
            Vector3 dir = mode == "side" ? Vector3.Cross(Vector3.up, fwd) : mode == "front" ? -fwd : fwd;
            world.CloseUpFov = 30f;
            world.CloseUp = (at + (dir + Vector3.up * 0.25f).normalized * height * 2.6f, at);
        }

        // ---- people ----

        /// <summary>How far under the floor below it a point of a drawn body may be, and how far over the ground the lowest one
        /// (units; Tidus is about 17 high). A running step leaves the ground, and no body is tilted to a slope: on save 7's beach they
        /// reach 1.62 into it at most (Yunalesca's figure, walking). Only Braska reaches further, 2.13 (<see cref="MostSunkBraska"/>).</summary>
        private const float MostSunk = 1.8f, MostRaised = 3.5f;

        /// <summary>The same for Braska. Standing, his wide hem is over the ground at his feet and 2.1 into the slope beside them. As the
        /// Classic leader, walking and running in Tidus's motion, it hangs 1.9 to 2.1 under the ground at his feet: the pose, not the slope.</summary>
        private const float MostSunkBraska = 2.6f;

        /// <summary>
        /// Lane mp-full-avatar-roster: each choice as the leader and as another player's figure beside them, who gets the leader's
        /// own way as poses. Three pictures a move from the front quarter (<c>LOOK-CHOICE-MOVE-N.png</c>) for the eye, and for each
        /// the lowest and highest point of both bodies over their ground, drawn as posed. Fails on a body that is not drawn, sinks,
        /// floats, or is no person's height.
        /// </summary>
        private IEnumerator People(GameHost host)
        {
            yield return LoadMod();
            if (!_waitOk) yield break;
            yield return Until(FieldReady, 120, "the field with the player's control");
            if (!_waitOk) yield break;
            var choices = (GameSettings.Arg("walk-choices") is { Length: > 0 } cs ? cs : "yunalesca,cid,kinoc,botta,jecht,braska").Split(',');
            var wrong = new List<string>();
            Vector3 home = Leader()?.Position ?? Vector3.zero;
            try
            {
                foreach (bool classic in new[] { true, false })
                {
                    LiveLook.Set(classic, "selftest-walk-model");
                    foreach (string raw in choices)
                    {
                        string choice = raw.Trim().ToLowerInvariant(), look = classic ? "classic" : "remastered";
                        int at = WalkModel.MemberIndex(choice);
                        if (at < 0 || !Choose(choice)) { Finish(false, $"cannot choose {choice}"); yield break; }
                        var who = WalkModel.Members[at];
                        string want = WalkModel.Visual(Leader()?.Model ?? "c001", ModelDetailSettings.HighDetailFieldEnabled, classic, false) ?? "?";
                        yield return Until(() => DrawnAs(want), 15, $"{choice} drawn as {want}");
                        if (!_waitOk) yield break;
                        Runtime.Field.RemoteFigures.RemoveOwner(ModId);
                        var figure = Runtime.Field.RemoteFigures.Add(ModId, who.Key, out string why);
                        if (figure == null) { Finish(false, $"no figure of {choice}: {why}"); yield break; }
                        figure.Name = who.Label;
                        float mostSunk = choice == "braska" ? MostSunkBraska : MostSunk;
                        // (a gait over RunGait runs: the stick at 0.44 is just over its dead zone and stays under it)
                        foreach (var (move, stick) in new[] { ("stand", 0f), ("walk", 0.44f), ("run", 1f) })
                        {
                            GameInput.SyntheticStick = new Vector2(0f, stick);
                            double began = Time.realtimeSinceStartupAsDouble, next = stick > 0f ? 0.6 : 0.9;
                            for (int shot = 1; shot <= 3;)
                            {
                                yield return null;
                                double now = Time.realtimeSinceStartupAsDouble - began;
                                if (Leader() is not { } l) { Finish(false, "no leader: " + Describe()); yield break; }
                                Beside(host, figure, l, stick);
                                if (now < next) continue;
                                next += 0.23; // three places of a step
                                yield return new WaitForEndOfFrame(); // posed, its cloth stepped, and drawn
                                string name = $"{look}-{choice}-{move}-{shot++}";
                                if (!DrawnAs(want)) wrong.Add($"{name}: the leader is not drawn as {want}");
                                else Measure(name + " leader", StateView3D.Instance!.ActorModel(l.Slot), GameStateView.FieldPoint(l.Position).y, mostSunk, wrong);
                                if (Runtime.Field.RemoteFigureStage.Instance is { } stage && stage.DrawnForTest(figure, out var model, out float feet))
                                    Measure(name + " figure", model, feet, mostSunk, wrong);
                                else wrong.Add($"{name}: the figure is not drawn");
                                float gait = host.Game!.PlayerGait();
                                Debug.Log($"ffx selftest walk-model: people {name}: own move {StateView3D.Instance!.WalkOwnMoveForTest}, gait {gait:0.0}, "
                                    + $"cloth {StateView3D.Instance!.WalkerDrapeMeanDeg(out int held):0} deg from hanging, {held} links on the floor, "
                                    + $"{(l.Position - home).magnitude:0} from where it began");
                                if (stick > 0f && (gait <= 0f || gait > Runtime.Field.RemoteFigurePlayout.RunGait != (move == "run")))
                                    wrong.Add($"{name}: a gait of {gait:0.0} is no {move}");
                                yield return Shot(name);
                                if (_finish) yield break;
                            }
                            // back to where it began, so all of it stays in the room
                            GameInput.SyntheticStick = new Vector2(0f, -stick);
                            float away = float.MaxValue;
                            double back = Time.realtimeSinceStartupAsDouble;
                            for (double end = back + 5; stick > 0f && Time.realtimeSinceStartupAsDouble < end;)
                            {
                                yield return null;
                                if (Leader() is not { } l) { Finish(false, "no leader on the way back: " + Describe()); yield break; }
                                Beside(host, figure, l, stick);
                                float now = (l.Position - home).magnitude;
                                // (turning round takes them a little further first)
                                if (now < 4f || now > away + 2f && Time.realtimeSinceStartupAsDouble > back + 0.7) break;
                                away = Mathf.Min(away, now);
                            }
                            GameInput.SyntheticStick = Vector2.zero;
                        }
                    }
                }
            }
            finally
            {
                GameInput.SyntheticStick = Vector2.zero;
                Runtime.Field.RemoteFigures.RemoveOwner(ModId);
                if (StateView3D.Instance is { } w) { w.CloseUp = null; w.CloseUpFov = 30f; }
            }
            if (wrong.Count > 0) { Finish(false, wrong.Count + " wrong: " + string.Join("; ", wrong)); yield break; }
            Finish(true, $"{choices.Length} people as leader and figure, standing, walking and running in both looks, on the ground");
        }

        /// <summary>Gives <paramref name="figure"/> the leader's pose, a few units to their side, and looks at both from the front quarter.</summary>
        private static void Beside(GameHost host, Runtime.Field.RemoteFigure figure, Actor l, float stick)
        {
            float gait = stick <= 0f ? 0f : Mathf.Max(0f, host.Game!.PlayerGait());
            var side = new Vector3(-Mathf.Sin(l.Yaw), 0f, Mathf.Cos(l.Yaw)) * 9f;
            double now = Runtime.Field.RemoteFigures.NowMs;
            figure.Playout.Push(new Runtime.Field.RemotePose
            {
                T = now, Room = host.View.Current!.World.Map, X = l.Position.x + side.x, Y = l.Position.y, Z = l.Position.z + side.z,
                Facing = Runtime.Cameras.CameraMath.WrapRadians(l.Yaw), Speed = gait * Runtime.Field.RemoteFigurePlayout.SpeedPerGait, Gait = gait,
            }, now, out _);
            Vector3 leader = GameStateView.FieldPoint(l.Position), other = GameStateView.FieldPoint(l.Position + side);
            Vector3 ahead = GameStateView.FieldPoint(l.Position + new Vector3(Mathf.Cos(l.Yaw), 0f, Mathf.Sin(l.Yaw))) - leader;
            Vector3 middle = (leader + other) * 0.5f + Vector3.up * 9f;
            var world = StateView3D.Instance!;
            world.CloseUpFov = 30f;
            world.CloseUp = (middle + (ahead.normalized * 0.75f + (other - leader).normalized * 0.65f + Vector3.up * 0.18f).normalized * 52f, middle);
        }

        /// <summary>The lowest and highest point of a drawn body over <paramref name="ground"/>, and how deep one is under the floor
        /// it is over (a train lies on a slope below the feet), in the log and, when it is no person on the ground (deeper than
        /// <paramref name="mostSunk"/>, say), in <paramref name="wrong"/>.</summary>
        private static void Measure(string what, ClassicLibrary.Instance? model, float ground, float mostSunk, List<string> wrong)
        {
            float low = float.MaxValue, high = float.MinValue, sunk = 0f;
            string deepest = "";
            for (int i = 0; model != null && i < model.Parts.Count; i++)
            {
                if (model.Parts[i].Renderer is not SkinnedMeshRenderer { enabled: true, sharedMesh: { } } skin) continue;
                _peopleBake ??= new Mesh { hideFlags = HideFlags.HideAndDontSave };
                skin.BakeMesh(_peopleBake, true);
                _peopleBake.GetVertices(_peopleVertices);
                var place = Matrix4x4.TRS(skin.transform.position, skin.transform.rotation, Vector3.one);
                foreach (var v in _peopleVertices)
                {
                    var at = place.MultiplyPoint3x4(v);
                    if (!float.IsFinite(at.y)) continue;
                    low = Mathf.Min(low, at.y - ground);
                    high = Mathf.Max(high, at.y - ground);
                    // (only what is low can be under the floor, and the floor is looked for from a little over the feet's)
                    if (at.y > ground + 1f || !Runtime.Rooms3D.WalkFloor.TryPlaneUnder(new Vector3(at.x, ground + 3f, at.z), out var floor)) continue;
                    float under = -(floor.normal.x * at.x + floor.normal.z * at.z + floor.distance) / floor.normal.y - at.y;
                    if (under <= sunk) continue;
                    sunk = under;
                    deepest = skin.name;
                }
            }
            string line = low > high ? what + ": nothing drawn" : string.Format(CultureInfo.InvariantCulture,
                "{0}: from {1:0.00} to {2:0.00} over the ground, {3:0.00} under the floor {4}", what, low, high, sunk, deepest);
            Debug.Log("ffx selftest walk-model: people " + line);
            if (low > high || sunk > mostSunk || low > MostRaised || high < 13f || high > 32f) wrong.Add(line);
        }

        private static Mesh? _peopleBake;
        private static readonly List<Vector3> _peopleVertices = new List<Vector3>();

        private static string ActorModels()
        {
            var sb = new System.Text.StringBuilder();
            if (GameHost.Instance?.View.Current is null) return "-";
            foreach (var f in GameHost.Instance.View.Actors())
                if (f.Shown && f.Actor.Model.Length > 0) sb.Append(f.Actor.Slot).Append('=').Append(f.Actor.Model).Append(' ');
            return sb.ToString();
        }

        // review B534: the hang windows live with the walk's rules (WalkModel.HangWindow), where the tests can read them
        private static readonly string[] WindowNames = WalkModel.HangWindows;
        private static int HangWindow(string phase, float gameSeconds) => WalkModel.HangWindow(phase, gameSeconds);

        private static string DegStats(List<float> values) => string.Format(CultureInfo.InvariantCulture,
            "mean {0:0.0} p95 {1:0.0} max {2:0.0}", Average(values), P95(values), Max(values));

        private static string Stats(List<float> values) => string.Format(CultureInfo.InvariantCulture,
            "mean {0:0.000} p95 {1:0.000} max {2:0.000}", Average(values), P95(values), Max(values));

        private static float Average(List<float> values)
        {
            if (values.Count == 0) return 0f;
            float sum = 0f;
            foreach (float v in values) sum += v;
            return sum / values.Count;
        }

        private static float P95(List<float> values)
        {
            if (values.Count == 0) return 0f;
            var sorted = new List<float>(values);
            sorted.Sort();
            return sorted[Mathf.Min(sorted.Count - 1, (int)(sorted.Count * 0.95f))];
        }

        private static float Max(List<float> values)
        {
            float m = 0f;
            foreach (var v in values) if (v > m) m = v;
            return m;
        }

        // ---- cutscene ----

        private IEnumerator Cutscene(GameHost host)
        {
            yield return LoadMod();
            if (!_waitOk) yield break;
            if (!Choose("auron")) { Finish(false, "cannot choose auron"); yield break; }
            // until the player first has control, the leader stays the story's (the scene plays with Tidus)
            // every scene frame counts (a scene may flag no actor as the player: then there is nothing to swap)
            int frames = 0, leaderFrames = 0, shownBefore = 0, shots = 0;
            double nextShot = Time.realtimeSinceStartupAsDouble + 2, end = Time.realtimeSinceStartupAsDouble + 240, nextTap = 0;
            bool control = false;
            while (!control)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > end) { Finish(false, "the scene never gave control: " + Describe()); yield break; }
                var s = host.View.Current;
                control = s != null && s.World.PlayerControl && !s.World.MapChange && !s.World.Battle;
                if (!control && s != null && !s.World.MapChange && !s.World.Battle)
                {
                    frames++;
                    if (Leader() != null) leaderFrames++;
                    if (StateView3D.Instance!.WalkSlotForTest >= 0 || WalkModel.Status == WalkModel.StatusShown) shownBefore++;
                    if (now > nextShot && shots < 3)
                    {
                        yield return Shot($"cutscene-{shots + 1}", scene: true);
                        if (_lastLuma >= 5) { shots++; nextShot = now + 4; } else nextShot = now + 1;
                    }
                    // talks wait for a press
                    if (s.Messages.Count > 0 && now > nextTap && SelfTestInput.TapIfIdle(host, 0x1c)) nextTap = now + 0.6;
                }
                yield return null;
            }
            string before = $"{frames} scene frames ({leaderFrames} with a leader), {shownBefore} drawn as the walker";
            Debug.Log("ffx selftest walk-model: " + before);
            if (frames < 30) { Finish(false, $"too few scene frames to judge ({before})"); yield break; }
            if (shownBefore > 0) { Finish(false, before + ": the scene must play with the story's Tidus"); yield break; }
            string want = WalkModel.Visual(Leader()?.Model ?? "c001", ModelDetailSettings.HighDetailFieldEnabled, LiveLook.Classic, false) ?? "?";
            yield return Until(() => DrawnAs(want), 15, "auron once control came");
            if (!_waitOk) yield break;
            yield return Shot("cutscene-control");
            Finish(true, before + $"; then drawn as {want} with control");
        }

        // ---- event (lane B525): what the leader is drawn as through every way control is lost or the room is rebuilt ----

        /// <summary>
        /// Lane B525 evidence mode: with Auron chosen, logs one line per game update when any of (control, cut,
        /// fading, message count, leader motion, minigame reason, shown model/status) changes, through: a chest
        /// (worker 16, Besaid beach), a talk (Keepa, worker 7), a battle forced with <c>--battle-win</c> and won, a
        /// Classic/Remastered look switch, and the <c>--walk-jump</c> room change. The mode never fails on what it
        /// observes (it logs it), excepting harness steps: it proves which model is drawn at each event.
        /// </summary>
        private IEnumerator Event(GameHost host)
        {
            yield return LoadMod();
            if (!_waitOk) yield break;
            // --battle=FIELD,GROUP,FORMATION rides along for the battle leg (the brief's Garuda 8,0,4 on save 7)
            int[] bf = { 8, 0, 4 };
            if (GameSettings.Arg("battle") is { Length: > 0 } b)
            {
                var p = b.Split(',');
                if (p.Length == 3 && int.TryParse(p[0], out int f) && int.TryParse(p[1], out int g) && int.TryParse(p[2], out int n))
                    bf = new[] { f, g, n };
            }
            yield return Until(FieldReady, 120, "the field with the player's control");
            if (!_waitOk) yield break;
            if (!Choose("auron")) { Finish(false, "cannot choose auron"); yield break; }
            yield return Until(() => DrawnAs(WalkModel.Visual(Leader()?.Model ?? "c001", ModelDetailSettings.HighDetailFieldEnabled, LiveLook.Classic, false) ?? "?"),
                15, "auron drawn");
            if (!_waitOk) yield break;
            Debug.Log("ffx selftest walk-model event: field: " + Describe());

            var log = new EventLog(host);
            log.Mark("baseline");

            yield return EventTalk(host, log);
            if (_finish) yield break;
            yield return EventChest(host, log);
            if (_finish) yield break;
            yield return EventBattle(host, log, bf);
            if (_finish) yield break;
            yield return EventLook(host, log);
            if (_finish) yield break;
            yield return EventRoom(host, log);
            if (_finish) yield break;

            Finish(true, "event log: " + log.Summary());
        }

        /// <summary>Per-update transition logger for the <c>event</c> mode: one line per change of any drawn-relevant signal.</summary>
        private sealed class EventLog
        {
            private readonly GameHost _host;
            private string _last = "", _phase = "";
            private int _lines;
            private readonly System.Text.StringBuilder _events = new System.Text.StringBuilder();

            public EventLog(GameHost host) => _host = host;

            /// <summary>Census detail: also the leader's slot, model, player flag and visibility, the menus and each
            /// open window, in every line.</summary>
            public bool Detail;

            public void Mark(string phase)
            {
                _phase = phase;
                _last = "";
                Poll(force: true);
            }

            public void Poll() => Poll(force: false);

            private void Poll(bool force)
            {
                var s = _host.View.Current;
                var l = Detail ? AnyLeader() : Leader();
                if (s == null) return;
                int msgs = 0;
                foreach (var m in s.Messages) if (m.State != 0) msgs++;
                uint mg = _host.Game?.MinigameState() ?? 0;
                string key = l != null && StateView3D.Instance is { } w ? w.PoolKeyForTest(l.Slot) ?? "-" : "-";
                // the compared signal excludes upd (it changes every update): one line per transition, not per update
                string pos = Detail && l != null ? " pos=" + (int)l.Position.x / 2 * 2 + "," + (int)l.Position.z / 2 * 2 : "";
                string signal = $"map={s.World.Map} lvl={s.World.Level} ev={s.World.Event} ctrl={s.World.PlayerControl}/{SceneHold.PlayerControl(s.World)} " +
                    $"cut={_host.View.Cut} fade={s.World.Fading} batt={s.World.Battle} mapchg={s.World.MapChange} msgs={msgs} " +
                    $"mini={mg & 0xff} motion=0x{(l?.Motion ?? 0):x8} move={WalkModel.MoveOf(l?.Motion ?? 0)} " +
                    $"shown={WalkModel.ShownModel} status={WalkModel.Status} slot={StateView3D.Instance?.WalkSlotForTest} key={key}";
                if (Detail) signal += DetailOf(s, l);
                if (force || signal != _last)
                {
                    _last = signal;
                    _lines++;
                    string line = $"ffx walk-event [{_phase}] upd={s.Update} {signal}{pos}";
                    Debug.Log(line);
                    _events.Append(_phase).Append(' ').Append(line).Append(' ');
                }
            }

            public string Summary() => $"{_lines} transitions logged";

            private static string DetailOf(Snapshot s, Actor? l)
            {
                var b = new System.Text.StringBuilder(200);
                b.Append(" pl=").Append(l?.Player).Append(" hid=").Append(l?.Hidden).Append(" drw=").Append(l?.Drawn)
                    .Append(" lslot=").Append(l?.Slot).Append(" lmodel=").Append(l?.Model)
                    .Append(" menu=").Append(s.Menus.MainMask.ToString("x")).Append('/').Append(s.Menus.SaveState.ToString("x"))
                    .Append(" save=").Append(GameHost.Instance?.Game?.SaveAvailability)
                    .Append(" story=").Append(s.World.Story);
                foreach (var m in s.Messages)
                    if (m.State != 0)
                        b.Append(" win=").Append(m.Window).Append(':').Append(m.State).Append('/').Append(m.Mode.ToString("x"))
                            .Append('/').Append(m.Flags.ToString("x")).Append('/').Append(m.Choice);
                return b.ToString();
            }
        }

        /// <summary>Polls the event log until <paramref name="ok"/> (after at least <paramref name="atLeast"/> seconds) or <paramref name="seconds"/> pass.</summary>
        private IEnumerator UntilLogged(EventLog log, Func<bool> ok, double seconds, double atLeast = 0)
        {
            double t0 = Time.realtimeSinceStartupAsDouble;
            while (Time.realtimeSinceStartupAsDouble - t0 < seconds)
            {
                log.Poll();
                if (Time.realtimeSinceStartupAsDouble - t0 >= atLeast && ok()) { _waitOk = true; yield break; }
                yield return null;
            }
            _waitOk = ok();
        }

        /// <summary>Free field: the player controls, no battle/map transition, and no OPEN message window (closed
        /// entries stay in the snapshot's list, so the open count is the test, as in PickupSelfTest.Open).</summary>
        private static bool FreeField()
        {
            var s = GameHost.Instance?.View.Current;
            if (s is not { } w || !w.World.PlayerControl || w.World.Battle || w.World.MapChange || w.World.MapLoading || w.World.Paused) return false;
            foreach (var m in w.Messages) if (m.State != 0) return false;
            return true;
        }

        private IEnumerator EventTalk(GameHost host, EventLog log)
        {
            log.Mark("talk");
            logSeenTalk = false;
            if (!host.Game!.PickupTestTalk(7)) { _lines.Add($"talk: SKIPPED (request refused: {host.Game.LastError})"); Debug.Log("ffx selftest walk-model event: talk leg skipped: " + host.Game.LastError); yield break; }
            Debug.Log($"ffx selftest walk-model event: talk to worker 7 asked at update {host.View.Current?.Update}");
            double t0 = Time.realtimeSinceStartupAsDouble, nextTap = 0;
            while (Time.realtimeSinceStartupAsDouble - t0 < 45)
            {
                log.Poll();
                var s = host.View.Current;
                if (s != null)
                {
                    foreach (var m in s.Messages) if (m.State != 0) { logSeenTalk = true; break; }
                    if (s.Messages.Count > 0 && Time.realtimeSinceStartupAsDouble > nextTap && SelfTestInput.TapIfIdle(host, 0x1c))
                        nextTap = Time.realtimeSinceStartupAsDouble + 0.6; // confirm: advance Keepa's lines
                    if (logSeenTalk && FreeField() && Time.realtimeSinceStartupAsDouble - t0 > 3) break;
                }
                yield return null;
            }
            log.Poll();
            _lines.Add($"talk: started={logSeenTalk} back to free field with walker={(DrawnAs(WalkModel.Visual(Leader()?.Model ?? "c001", ModelDetailSettings.HighDetailFieldEnabled, LiveLook.Classic, false) ?? "?"))}");
            yield return Shot("event-talk-end", scene: true);
        }

        private bool logSeenTalk;

        private IEnumerator EventChest(GameHost host, EventLog log)
        {
            log.Mark("chest");
            bool sawCtrlLoss = false, sawMsg = false, sawCut = false, sawScripted = false, sawWalkerDuringLoss = false;
            if (!host.Game!.PickupTestTalk(16)) { _lines.Add($"chest: SKIPPED (request refused: {host.Game.LastError})"); Debug.Log("ffx selftest walk-model event: chest leg skipped: " + host.Game.LastError); yield break; }
            Debug.Log($"ffx selftest walk-model event: chest worker 16 asked at update {host.View.Current?.Update}");
            double t0 = Time.realtimeSinceStartupAsDouble, nextTap = 0;
            while (Time.realtimeSinceStartupAsDouble - t0 < 30)
            {
                log.Poll();
                var s = host.View.Current;
                var l = Leader();
                if (s != null)
                {
                    bool ctrl = SceneHold.PlayerControl(s.World);
                    if (!ctrl) sawCtrlLoss = true;
                    int msgs = 0; foreach (var m in s.Messages) if (m.State != 0) msgs++;
                    if (msgs > 0) sawMsg = true;
                    if (host.View.Cut) sawCut = true;
                    if (l != null && WalkModel.MoveOf(l.Motion) == WalkModel.Move.None && l.Motion != 0) sawScripted = true;
                    if (!ctrl && WalkModel.Status == WalkModel.StatusShown) sawWalkerDuringLoss = true;
                    if (msgs > 0 && Time.realtimeSinceStartupAsDouble > nextTap && SelfTestInput.TapIfIdle(host, 0x1c))
                        nextTap = Time.realtimeSinceStartupAsDouble + 0.6; // confirm (Enter): advance/dismiss the pickup window
                    if (sawCtrlLoss && FreeField() && Time.realtimeSinceStartupAsDouble - t0 > 3) break;
                }
                yield return null;
            }
            string line = $"chest: controlLost={sawCtrlLoss} messages={sawMsg} cut={sawCut} scriptedMotion={sawScripted} walkerShownDuringLoss={sawWalkerDuringLoss} free={FreeField()} drawn={DrawnAs(WalkModel.Visual(Leader()?.Model ?? "c001", ModelDetailSettings.HighDetailFieldEnabled, LiveLook.Classic, false) ?? "?")}";
            _lines.Add(line);
            Debug.Log("ffx selftest walk-model event: " + line);
            yield return Shot("event-chest-end", scene: true);
            yield return UntilLogged(log, () => DrawnAs(WalkModel.Visual(Leader()?.Model ?? "c001", ModelDetailSettings.HighDetailFieldEnabled, LiveLook.Classic, false) ?? "?"), 10, 0.5);
        }

        private IEnumerator EventBattle(GameHost host, EventLog log, int[] bf)
        {
            log.Mark("battle");
            if (!host.Game!.RequestBattle(bf[0], bf[1], bf[2])) { Finish(false, $"battle refused: {host.Game.LastError}"); yield break; }
            Debug.Log($"ffx selftest walk-model event: battle {bf[0]},{bf[1]},{bf[2]} asked at update {host.View.Current?.Update}");
            bool sawBattle = false, sawWalkerInBattle = false, tapped = false;
            double t0 = Time.realtimeSinceStartupAsDouble, nextTap = 0;
            while (Time.realtimeSinceStartupAsDouble - t0 < 90)
            {
                log.Poll();
                var s = host.View.Current;
                if (s != null)
                {
                    if (s.World.Battle) { sawBattle = true; if (WalkModel.Status == WalkModel.StatusShown) sawWalkerInBattle = true; }
                    // after the fight the results screens wait for confirm; tap whenever the field is not free
                    // (the previous run's free=False: the taps fired, but a results/menu state kept the snapshot
                    // unfree and a queued map jump was then refused with "cannot warp during a battle")
                    // a battle (the one asked for, or a random encounter) is won through the gate (<see cref="DriveBattle"/>)
                    if (!FreeField() && Time.realtimeSinceStartupAsDouble > nextTap
                        && (s.World.Battle ? DriveBattle(host, s) : SelfTestInput.TapIfIdle(host, 0x1c)))
                    { nextTap = Time.realtimeSinceStartupAsDouble + (s.World.Battle ? 0.6 : 1.0); tapped = true; }
                    if (sawBattle && !s.World.Battle && FreeField() && Time.realtimeSinceStartupAsDouble - t0 > 3) break;
                }
                yield return null;
            }
            string line = $"battle: sawBattle={sawBattle} walkerInBattle={sawWalkerInBattle} confirmTapped={tapped} free={FreeField()}";
            _lines.Add(line);
            Debug.Log("ffx selftest walk-model event: " + line);
            if (!sawBattle) { Finish(false, line + ": the battle never started"); yield break; }
            yield return UntilLogged(log, () => DrawnAs(WalkModel.Visual(Leader()?.Model ?? "c001", ModelDetailSettings.HighDetailFieldEnabled, LiveLook.Classic, false) ?? "?"), 15, 0.5);
            _lines.Add($"battle return: drawn as walker after = {DrawnAs(WalkModel.Visual(Leader()?.Model ?? "c001", ModelDetailSettings.HighDetailFieldEnabled, LiveLook.Classic, false) ?? "?")} ({Describe()})");
            yield return Shot("event-battle-return", scene: true);
        }

        private IEnumerator EventLook(GameHost host, EventLog log)
        {
            log.Mark("look");
            bool wasClassic = LiveLook.Classic;
            LiveLook.Set(!wasClassic, "selftest-walk-model-event");
            Debug.Log($"ffx selftest walk-model event: look switched to {(LiveLook.Classic ? "Classic" : "Remastered")}");
            yield return UntilLogged(log, () => DrawnAs(WalkModel.Visual(Leader()?.Model ?? "c001", ModelDetailSettings.HighDetailFieldEnabled, LiveLook.Classic, false) ?? "?"), 15, 0.5);
            _lines.Add($"look switch: walker drawn in new look = {DrawnAs(WalkModel.Visual(Leader()?.Model ?? "c001", ModelDetailSettings.HighDetailFieldEnabled, LiveLook.Classic, false) ?? "?")} ({Describe()})");
            yield return Shot("event-look", scene: true);
            LiveLook.Set(wasClassic, "selftest-walk-model-event");
            yield return UntilLogged(log, () => DrawnAs(WalkModel.Visual(Leader()?.Model ?? "c001", ModelDetailSettings.HighDetailFieldEnabled, LiveLook.Classic, false) ?? "?"), 15, 0.5);
            _lines.Add($"look back: walker drawn = {DrawnAs(WalkModel.Visual(Leader()?.Model ?? "c001", ModelDetailSettings.HighDetailFieldEnabled, LiveLook.Classic, false) ?? "?")} ({Describe()})");
        }

        private IEnumerator EventRoom(GameHost host, EventLog log)
        {
            log.Mark("room");
            // a still-settling battle/results state refuses the jump (last run: "cannot warp during a battle"):
            // re-wait for a free field first, and fail soft — the room leg's failure must not discard the earlier
            // legs' lines (Finish above carries _lines; a blocked room is harness state, logged, not a FAIL)
            double t0 = Time.realtimeSinceStartupAsDouble;
            while (!FreeField() && Time.realtimeSinceStartupAsDouble - t0 < 30)
            {
                log.Poll();
                if (Time.realtimeSinceStartupAsDouble - t0 > 1 && SelfTestInput.TapIfIdle(host, 0x1c)) { }
                yield return null;
            }
            int from = host.View.Current!.World.Map;
            yield return Jump(host);
            if (!_waitOk)
            {
                string line = $"room {from} -> {_jumpMap}: JUMP BLOCKED (free={FreeField()})";
                _lines.Add(line);
                Debug.Log("ffx selftest walk-model event: " + line);
                yield break;
            }
            yield return UntilLogged(log, () => host.View.Current is { } s && s.World.Map == _jumpMap && FreeField(), 120, 1);
            _lines.Add($"room {from} -> {_jumpMap}: free={FreeField()}");
            yield return UntilLogged(log, () => DrawnAs(WalkModel.Visual(Leader()?.Model ?? "c001", ModelDetailSettings.HighDetailFieldEnabled, LiveLook.Classic, false) ?? "?"), 15, 0.5);
            _lines.Add($"room return: walker drawn in {_jumpMap} = {DrawnAs(WalkModel.Visual(Leader()?.Model ?? "c001", ModelDetailSettings.HighDetailFieldEnabled, LiveLook.Classic, false) ?? "?")} ({Describe()})");
            yield return Shot($"event-room-{_jumpMap}", scene: true);
        }

        // ---- census and the save sphere (lane B541) ----

        private static string WalkerChoice() => GameSettings.Arg("walk-choice") is { Length: > 0 } c ? c : "yuna-wedding";

        /// <summary>
        /// True when the leader's slot is drawn as the chosen walker (review B541: comparing the pool key against
        /// <see cref="WalkModel.ShownModel"/> itself passed on a previous choice still loading, so the talk was
        /// requested mid-load-in and its first frames counted as hand-backs).
        /// </summary>
        private static bool WalkerDrawn()
        {
            var l = AnyLeader();
            if (l == null || StateView3D.Instance is not { } w) return false;
            return WalkModel.Status == WalkModel.StatusShown && w.WalkSlotForTest == l.Slot
                && WalkerKey(l) != null && w.PoolKeyForTest(l.Slot) == WalkerKey(l);
        }

        /// <summary>The pool key the chosen walker has on <paramref name="l"/>'s model (null: no walker for it).</summary>
        private static string? WalkerKey(Actor l)
        {
            string? visual = WalkModel.Visual(l.Model, ModelDetailSettings.HighDetailFieldEnabled, LiveLook.Classic,
                WalkModel.ChoiceNeedsX2 && ModelDetailSettings.X2ArchiveAvailable);
            return visual == null ? null : WalkModel.PoolKey(l.Model, visual);
        }

        private static int OpenMessages(Snapshot s)
        {
            int n = 0;
            foreach (var m in s.Messages) if (m.State != 0) n++;
            return n;
        }

        private static bool ChoiceOpen(Snapshot s)
        {
            foreach (var m in s.Messages) if (m.State != 0 && (m.Mode & 0x02) != 0) return true;
            return false;
        }

        /// <summary>An event has taken the field: no control, an open window, a game menu, a battle or a room change.</summary>
        private static bool EventStarted(Snapshot? s) =>
            s != null && (!FreeField() || !SceneHold.PlayerControl(s.World) || SceneHold.GameMenu(s));

        /// <summary>The ids in a <c>--walk-talks</c> or <c>--walk-skip</c> list (<c>7,16,20-30</c>); null when unset.</summary>
        private static HashSet<int>? Ids(string name)
        {
            if (GameSettings.Arg(name) is not { Length: > 0 } text) return null;
            var set = new HashSet<int>();
            foreach (string part in text.Split(','))
            {
                string[] range = part.Split('-');
                if (range.Length == 2 && int.TryParse(range[0], out int a) && int.TryParse(range[1], out int b))
                    for (int i = Math.Min(a, b); i <= Math.Max(a, b); i++) set.Add(i);
                else if (int.TryParse(part, out int one)) set.Add(one);
            }
            return set;
        }

        /// <summary>
        /// What one event did, counted per frame while the field was held (no control, or a game menu). <see
        /// cref="Shapes"/> lists the combinations seen without control: <c>P</c> the leader is flagged as the player,
        /// <c>N</c> no leader actor, <c>H</c> the leader hidden or not drawn, <c>S</c> a scripted motion (no field
        /// move), <c>W</c> a window open, <c>C</c> a choice window, <c>M</c> a game menu, <c>V</c> the save screen.
        /// </summary>
        private sealed class EventTally
        {
            public int Kind, Frames, Held, NoControl, Present, PlayerFlagged, Hidden, WalkerThrough, HandBack, Bare, LongestHandBack, Run, FreeRun;
            public int Confirms, Cancels;
            public float Far;
            private bool _placed;
            private float _x, _z;
            public string Refused = "", Story = "";
            public bool Started, Window, Choice, GameMenu, SaveScreen, Cut, Fade, Battle, Won, MapChange, StoryChange, EndedFree;
            public readonly SortedSet<string> Shapes = new SortedSet<string>();
            public readonly List<string> Motions = new List<string>();

            public void Count(Snapshot s, GameHost host)
            {
                Frames++;
                var l = AnyLeader();
                int open = OpenMessages(s);
                bool control = SceneHold.PlayerControl(s.World), menu = SceneHold.GameMenu(s);
                bool save = FFXU.Runtime.UI.SaveLoadView.MachineShowsScreen(s.Menus.SaveState);
                if (host.View.Cut) Cut = true;
                if (s.World.Fading) Fade = true;
                if (s.World.Battle) { Battle = true; return; }   // the battle draws its own party: not counted
                // how far the leader was moved from where it stood when the event began
                if (l != null && !_placed) { _placed = true; _x = l.Position.x; _z = l.Position.z; }
                if (l != null && _placed)
                {
                    float dx = l.Position.x - _x, dz = l.Position.z - _z;
                    Far = Math.Max(Far, (float)Math.Sqrt(dx * dx + dz * dz));
                }
                if (s.World.MapChange) MapChange = true;
                if (Story.Length > 0 && s.World.Story.ToString() != Story) StoryChange = true;
                if (control && !menu && open == 0) { FreeRun++; return; }
                FreeRun = 0;
                Held++;
                if (open > 0) Window = true;
                if (ChoiceOpen(s)) Choice = true;
                if (menu) GameMenu = true;
                if (save) SaveScreen = true;
                if (l == null) { if (!control) { NoControl++; Shapes.Add("N"); } return; }
                Present++;
                bool scripted = l.Motion != 0 && WalkModel.MoveOf(l.Motion) == WalkModel.Move.None;
                if (!control)
                {
                    NoControl++;
                    string shape = open > 0 ? (ChoiceOpen(s) ? "CW" : "W") : "";
                    if (menu) shape += save ? "V" : "M";
                    if (l.Player) { PlayerFlagged++; shape = "P" + shape; }
                    if (l.Hidden != 0 || !l.Drawn) { Hidden++; shape = "H" + shape; }
                    else if (scripted) shape = "S" + shape;
                    Shapes.Add(shape);
                }
                if (scripted && Motions.Count < 12 && !Motions.Contains(l.Motion.ToString("x"))) Motions.Add(l.Motion.ToString("x"));
                // what the slot shows while the game draws the leader: the walker, another model, or nothing
                if (!GameStateView.Drawn(l)) return;
                string? key = StateView3D.Instance?.PoolKeyForTest(l.Slot);
                if (key != null && key == WalkerKey(l)) { WalkerThrough++; Run = 0; }
                else if (string.IsNullOrEmpty(key)) Bare++;
                else { HandBack++; if (++Run > LongestHandBack) LongestHandBack = Run; }
            }

            public string Line(int worker)
            {
                var b = new System.Text.StringBuilder(400);
                b.Append("ffx walk-census: worker ").Append(worker).Append(" type ").Append(Kind).Append(": started=").Append(Started);
                if (Refused.Length > 0) b.Append(" refused: ").Append(Refused);
                b.Append(" frames=").Append(Frames).Append(" held=").Append(Held).Append(" noControl=").Append(NoControl)
                    .Append(" present=").Append(Present).Append(" (player=").Append(PlayerFlagged).Append(" hidden=").Append(Hidden)
                    .Append(") walkerThrough=").Append(WalkerThrough).Append(" handBack=").Append(HandBack).Append(" bare=").Append(Bare).Append(" (longest ")
                    .Append(LongestHandBack).Append(") window=").Append(Window).Append(" choice=").Append(Choice).Append(" menu=")
                    .Append(GameMenu).Append(" save=").Append(SaveScreen).Append(" moved=").Append(Far.ToString("0.0")).Append(" fade=").Append(Fade).Append(" cut=").Append(Cut).Append(" battle=").Append(Battle)
                    .Append(" won=").Append(Won).Append(" mapChange=").Append(MapChange).Append(" storyChange=").Append(StoryChange)
                    .Append(" confirms=").Append(Confirms).Append(" cancels=").Append(Cancels).Append(" shapes=")
                    .Append(string.Join(",", Shapes)).Append(" motions=").Append(string.Join(",", Motions))
                    .Append(" endedFree=").Append(EndedFree);
                return b.ToString();
            }
        }

        /// <summary>
        /// Follows an event frame by frame (the tally, the log) until the field has been free again for 30 frames, at
        /// least 1 s after the start, or <paramref name="seconds"/> pass. It confirms through dialogue and the first
        /// choices (40 taps), cancels out of game menus (16 taps) and wins battles. With a <paramref name="shots"/> prefix
        /// it takes a picture when the event's window first opens (review B541: the first no-control frame is usually
        /// before any window, so a shot then shows only the room), when a game menu first shows, and at the end.
        /// </summary>
        private IEnumerator Follow(GameHost host, EventLog log, EventTally t, double seconds, string shots)
        {
            double t0 = Time.realtimeSinceStartupAsDouble, nextTap = 0;
            bool shotHold = shots.Length == 0, shotMenu = shots.Length == 0, shotSwap = shots.Length == 0;
            _won = false;
            while (Time.realtimeSinceStartupAsDouble - t0 < seconds && !_finish)
            {
                var s = host.View.Current;
                if (s != null)
                {
                    double now = Time.realtimeSinceStartupAsDouble;
                    log.Poll();
                    t.Count(s, host);
                    if (!shotHold && (t.Window || t.GameMenu
                        || (t.NoControl > 60 && !s.World.Fading && !s.World.MapChange)))
                    {
                        shotHold = true;
                        // review B541: the window fades in over its first updates; a shot on the first
                        // window frame missed it entirely (lit room, no box). Let it settle first; the
                        // event waits for input meanwhile, so nothing is confirmed away.
                        yield return new WaitForSecondsRealtime(1f);
                        yield return Shot(shots + "-1-touch", scene: true);
                        continue;
                    }
                    if (!shotMenu && t.GameMenu) { shotMenu = true; yield return Shot(shots + "-2-menu", scene: true); continue; }
                    // lane B573: the first frame the game draws a leader it swapped (the chocobo f051), settled 2 s
                    if (!shotSwap && WalkModel.StoryModel.Length > 0 && !WalkModel.IsSwappableLeader(WalkModel.StoryModel)
                        && !s.World.Fading && !s.World.MapChange && !s.World.Battle)
                    {
                        shotSwap = true;
                        Debug.Log($"ffx walk-census: swapped leader {WalkModel.StoryModel} status {WalkModel.Status}");
                        yield return new WaitForSecondsRealtime(2f);
                        yield return Shot(shots + "-swap-" + WalkModel.StoryModel, scene: true);
                        continue;
                    }
                    if (s.World.Battle) { if (DriveBattle(host, s)) nextTap = now + 0.6; if (_won) t.Won = true; }
                    else if (!s.World.MapChange && now > nextTap)
                    {
                        if (SceneHold.GameMenu(s))
                        {
                            if (t.Cancels < 16 && SelfTestInput.TapIfIdle(host, 0x2d)) { t.Cancels++; nextTap = now + 0.8; }
                        }
                        else if (OpenMessages(s) > 0 && t.Confirms < 40 && SelfTestInput.TapIfIdle(host, 0x1c))
                        { t.Confirms++; nextTap = now + 0.6; }
                    }
                    if (t.Started && t.FreeRun >= 30 && now - t0 > 1) { t.EndedFree = true; break; }
                }
                yield return null;
            }
            log.Poll();
            if (shots.Length > 0) yield return Shot(shots + "-3-end", scene: true);
        }

        /// <summary>Asks for the worker's talk and follows what it starts (<see cref="Follow"/>).</summary>
        private IEnumerator CensusTalk(GameHost host, EventLog log, int worker, EventTally t, string shots = "")
        {
            log.Mark($"w{worker}");
            if (!host.Game!.PickupTestTalk(worker)) { t.Refused = host.Game.LastError; yield break; }
            double t0 = Time.realtimeSinceStartupAsDouble;
            while (!EventStarted(host.View.Current) && Time.realtimeSinceStartupAsDouble - t0 <= 2 && !_finish) yield return null;
            if (!EventStarted(host.View.Current)) yield break;
            t.Started = true;
            log.Mark($"w{worker}");
            yield return Follow(host, log, t, _censusMax, shots);
        }

        private IEnumerator Census(GameHost host)
        {
            yield return LoadMod();
            if (!_waitOk) yield break;
            string choice = WalkerChoice();
            if (!Choose(choice)) { Finish(false, $"cannot choose {choice}"); yield break; }
            // the choice is on before the room is up, so a save that opens on a story scene is counted with it
            var log = new EventLog(host) { Detail = true };
            var opening = new EventTally();
            log.Mark("opening");
            double boot = Time.realtimeSinceStartupAsDouble;
            while (!FieldReady() && !_finish)
            {
                log.Poll();
                if (host.View.Current is { } s0) opening.Count(s0, host);
                if (Time.realtimeSinceStartupAsDouble - boot > 120) { Finish(false, "waited 120 s for the field: " + Describe()); yield break; }
                yield return null;
            }
            yield return Until(WalkerDrawn, 15, choice + " drawn");
            if (!_waitOk) yield break;
            opening.Started = true;
            Debug.Log("ffx selftest walk-model: field: " + Describe());
            if (GameSettings.Arg("walk-jump") is { Length: > 0 })
            {
                yield return Jump(host);
                if (!_waitOk) { Finish(false, $"cannot reach room {_jumpMap} (entry {_jumpEntrance}): the jump was refused"); yield break; }
                yield return Until(FieldReady, 120, $"room {_jumpMap} with the player's control");
                if (!_waitOk) yield break;
            }
            Debug.Log(opening.Line(-1).Replace("worker -1", "the opening"));

            // the game's own menu once: on the airship it is the airship menu
            int map = host.View.Current!.World.Map;
            string story = host.View.Current.World.Story.ToString();
            var menu = new EventTally { Story = story };
            log.Mark("menu");
            menu.Started = SelfTestInput.TapIfIdle(host, 0x2f);
            yield return Follow(host, log, menu, Math.Min(_censusMax, 15), "");
            string line = menu.Line(-1).Replace("worker -1 type 0: ", "the game menu: ");
            _lines.Add(line);
            Debug.Log(line);

            var visited = new HashSet<int>();
            HashSet<int>? only = Ids("walk-talks"), skip = Ids("walk-skip"), extra = Ids("walk-extra");
            int workers = 0, kept = 0, handed = 0, nothing = 0;
            string stop = "";
            for (int pass = 1; pass <= 4 && stop.Length == 0 && !_finish; pass++)
            {
                var buffer = new FFXU.Interop.TalkTargetInfo[128];
                int n = FreeField() ? host.Game!.ReadTalkTargets(buffer) : 0;
                var fresh = new List<(int Id, byte Type)>(n);
                for (int i = 0; i < n; i++)
                {
                    int id = buffer[i].WorkerId;
                    bool wanted = (only == null || only.Contains(id)) && (skip == null || !skip.Contains(id));
                    Debug.Log($"ffx walk-census: target w={id} type={buffer[i].WorkerType} slot={buffer[i].ActorSlot} "
                        + $"pos=({buffer[i].PosX:0},{buffer[i].PosY:0},{buffer[i].PosZ:0}){(wanted ? "" : " (not visited)")}{(visited.Contains(id) ? " (visited)" : "")}");
                    if (wanted && !visited.Contains(id)) fresh.Add((id, buffer[i].WorkerType));
                }
                // ids outside the talk list (a save sphere's touch trigger): asked in order, marked type 0
                foreach (int id in extra ?? new HashSet<int>())
                    if (!visited.Contains(id) && (skip == null || !skip.Contains(id))) fresh.Add((id, 0));
                if (fresh.Count == 0) break;
                foreach (var (id, kind) in fresh)
                {
                    if (kind == 0) Debug.Log($"ffx walk-census: target w={id} type=0 (extra)");
                    visited.Add(id);
                    var t = new EventTally { Kind = kind, Story = story };
                    // lane B573: --walk-census-shots takes the event's pictures (window, swapped leader, end)
                    yield return CensusTalk(host, log, id, t, GameSettings.Flag("walk-census-shots") ? $"census-w{id}" : "");
                    if (_finish) yield break;
                    line = t.Line(id);
                    _lines.Add(line);
                    Debug.Log(line);
                    workers++;
                    if (!t.Started) nothing++;
                    else if (t.HandBack > 0) handed++;
                    else kept++;
                    if (t.MapChange || host.View.Current is { } now && (now.World.Map != map || now.World.Battle || now.World.MapChange))
                    { stop = $"stopped after worker {id}: the room changed"; break; }
                    if (t.Started && !t.EndedFree) { stop = $"stopped after worker {id}: its event outlasted {_censusMax:0} s"; break; }
                }
            }
            Finish(true, $"census of {workers} interactions in map {map}: {kept} kept the walker, {handed} handed it back, "
                + $"{nothing} raised nothing; {stop}{log.Summary()}");
        }

        /// <summary>
        /// Lane B573: one room of <see cref="Rooms"/>, counted from what the renderer draws: the slot it draws as the
        /// walker (<see cref="StateView3D.WalkSlotForTest"/>), so a leader found by character id in a walk-in counts
        /// too. Review (B573): a frame is the walker's by that slot, never by <see cref="WalkModel.Status"/>
        /// (<c>"loading"</c> is also the story's Tidus on screen while the walker is read), and a frame counts
        /// whenever the game shows Tidus at all, whether or not the renderer found a leader: the bug this test is for
        /// (owner, 2026-12-20, sins04) drew Tidus because none was found, which the status alone could not see. A
        /// frame without the walker says why: no leader was found, the walker's model was still loading, or the gate
        /// handed the leader back. Only frames under control and outside battle count toward a Tidus frame or a flip
        /// (a battle's own report and a scene's hand-back are not flicker), and the entry is judged by the room's
        /// mode (a walked exit's visible walk-in frames must all be the walker; a jump's entry is only logged).
        /// </summary>
        private sealed class RoomTally
        {
            public int EntryFrames, EntryShown, EntryNoLeader, EntryLoading, EntryHanded, EntryFadingFrames,
                EntryFadingShown;
            public int Frames, Shown, Loading, StoryUnderControl, Flips, Swapped;
            public string SwappedModel = "", States = "";
            private bool _seenWalker, _lastWalker;
            private readonly HashSet<uint> _states = new HashSet<uint>();

            /// <summary>The story's Tidus is on the leader while the walker's own model is not ready.</summary>
            private static bool WalkerLoading =>
                WalkModel.Status == WalkModel.StatusLoading || WalkModel.Status == WalkModel.StatusNoRig;

            public void Count(GameHost host, bool entry)
            {
                // the story's own Tidus (the choice "story"): nothing to judge
                if (!WalkModel.Chosen) return;
                if (host.View.Current is not { } s || s.World.Battle) return;
                if (WalkModel.Status == WalkModel.StatusBattle) return;
                uint mg = host.Game?.MinigameState() ?? 0;
                if ((mg & 0xff) != 0 && _states.Add(mg))
                    States += (States.Length > 0 ? "," : "") + $"0x{mg:x8}";
                bool walker = StateView3D.Instance is { } view && view.WalkSlotForTest >= 0;
                if (entry)
                {
                    if (!TidusShown(host)) return;
                    // a frame under a fade is logged, not judged: what the owner can see is the frame after it
                    if (s.World.Fading) { EntryFadingFrames++; if (walker) EntryFadingShown++; return; }
                    EntryFrames++;
                    if (walker) EntryShown++;
                    else if (WalkModel.StoryModel.Length == 0) EntryNoLeader++;
                    else if (WalkerLoading) EntryLoading++;
                    // any other such frame: the gate's verdict handed the leader back (status "story" or "minigame")
                    else EntryHanded++;
                    return;
                }
                Frames++;
                bool tidus = WalkModel.IsSwappableLeader(WalkModel.StoryModel);
                if (!tidus && WalkModel.StoryModel.Length > 0) { Swapped++; SwappedModel = WalkModel.StoryModel; }
                if (walker) Shown++;
                else if (WalkerLoading) Loading++;
                bool control = SceneHold.PlayerControl(s.World);
                if (control && !walker && TidusShown(host)) StoryUnderControl++;
                if (!control) { _seenWalker = false; return; }
                if (_seenWalker && walker != _lastWalker) Flips++;
                _seenWalker = true;
                _lastWalker = walker;
            }
        }

        /// <summary>
        /// Review (B573): the game shows Tidus this frame (the leader's model, c001/c101, not hidden or culled),
        /// whether or not the renderer found him.
        /// </summary>
        private static bool TidusShown(GameHost host)
        {
            foreach (var f in host.View.Actors())
                if (f.Shown && f.Actor.Hidden == 0 && WalkModel.IsSwappableLeader(f.Actor.Model)) return true;
            return false;
        }

        /// <summary>
        /// Review (B573): walks the leader out of this room by the exit that leads to <paramref name="toMap"/> (click to
        /// move onto the exit's middle), as the owner did from sins09 into sins04; sets <see cref="_waitOk"/> when the
        /// room changed. Fails soft (a line) when the room has no such exit or the walk cannot start.
        /// </summary>
        private IEnumerator WalkOut(GameHost host, int toMap)
        {
            _waitOk = false;
            var s0 = host.View.Current;
            var ctrl = FFXU.Runtime.Field.ClickToMove.ClickToMoveController.Instance;
            if (s0 == null || ctrl == null || host.Game == null)
            { _lines.Add($"walk-exit {toMap}: no field or no click-to-move"); yield break; }
            var data = FFXU.Runtime.RoomMap.MapData.Parse(host.Game.ClassicMapGameData(s0.World.Level), s0.World.Map);
            FFXU.Runtime.RoomMap.MapExit? exit = null;
            foreach (var e in data?.Exits ?? Array.Empty<FFXU.Runtime.RoomMap.MapExit>())
                if (e.Maps != null && Array.IndexOf(e.Maps, toMap) >= 0) { exit = e; break; }
            if (exit is not { } x) { _lines.Add($"walk-exit {toMap}: room {s0.World.Map} has no exit to it"); yield break; }
            ctrl.WarmUpNow();
            for (double end = Time.realtimeSinceStartupAsDouble + 10; !ctrl.HasNav && Time.realtimeSinceStartupAsDouble < end;)
            { yield return null; ctrl.WarmUpNow(); }
            // an exit line sits at the walk mesh's edge, often just off it: every goal is snapped onto open floor (the
            // path finder refuses a goal off the mesh), and the walk tries the line's middle, then its ends, then between
            var tries = new[] { x.Middle, x.A, x.B, Vector3.Lerp(x.A, x.B, 0.25f), Vector3.Lerp(x.A, x.B, 0.75f) };
            int from = s0.World.Map, next = 0, started = 0, refused = 0, pushes = 0;
            string last = "";
            double pushUntil = 0;
            try
            {
                for (double end = Time.realtimeSinceStartupAsDouble + 60; Time.realtimeSinceStartupAsDouble < end && !_finish;)
                {
                    var now = host.View.Current;
                    if (now == null || now.World.Map != from) { _waitOk = true; yield break; }
                    double t = Time.realtimeSinceStartupAsDouble;
                    if (t < pushUntil)
                    {
                        // live 2026-12-20: click walks to sins09's exit all stopped Stuck at the mesh edge, short of the
                        // exit line the game's trigger checks; the stick then walks on across it, as the owner did
                        GameInput.SyntheticStick = FieldReady() ? StickToward(x.Middle) : Vector2.zero;
                    }
                    else if (FieldReady() && !ctrl.IsWalking)
                    {
                        if (GameInput.SyntheticStick != Vector2.zero) GameInput.SyntheticStick = Vector2.zero;
                        else if (started > 0 && pushes < started)
                        {
                            last = ctrl.LastStopReason.ToString();
                            pushes++;
                            pushUntil = t + 3.0;
                        }
                        else
                        {
                            Vector3 goal = tries[next++ % tries.Length];
                            if (ctrl.Nav is { } nav && nav.NearestOpenPoint(goal, 40f, out Vector3 open, out _)) goal = open;
                            if (ctrl.StartWalkToWorldPoint(goal)) started++; else refused++;
                        }
                    }
                    yield return null;
                }
            }
            finally { GameInput.SyntheticStick = Vector2.zero; }
            _lines.Add($"walk-exit {toMap}: room {from} did not change in 60 s (walks {started} started, {refused} refused, "
                + $"{pushes} stick pushes, last stop {(last.Length > 0 ? last : "none")}; {Describe()})");
        }

        /// <summary>A full left stick toward <paramref name="target"/> from the leader, in the drawn camera's frame.</summary>
        private static Vector2 StickToward(Vector3 target)
        {
            var cam = StateView3D.ClassicCamera;
            if (cam == null) return Vector2.zero;
            Vector3 at = Vector3.zero;
            bool found = false;
            foreach (var a in GameHost.Instance!.View.Actors())
                if (a.Actor.Player) { at = a.Root.Origin; found = true; break; }
            if (!found) return Vector2.zero;
            var d = new Vector2(target.x - at.x, target.z - at.z);
            if (d.sqrMagnitude < 1e-4f) return Vector2.zero;
            return FFXU.Runtime.Field.ClickToMove.ClickToMoveMath.StickForDirection(d.normalized, 100f,
                FFXU.Runtime.Cameras.CameraMath.Flat(cam.transform.forward), FFXU.Runtime.Cameras.CameraMath.Flat(cam.transform.right), false);
        }

        private IEnumerator Rooms(GameHost host)
        {
            yield return LoadMod();
            if (!_waitOk) yield break;
            string choice = GameSettings.Arg("walk-choice") is { Length: > 0 } c ? c.Trim().ToLowerInvariant() : "rikku";
            if (!Choose(choice)) { Finish(false, $"cannot choose {choice}"); yield break; }
            yield return Until(FieldReady, 120, "the field with the player's control");
            if (!_waitOk) yield break;
            // "story" (the game's own Tidus) is the comparison run for the walked exit: no walker to wait for
            if (choice != "story")
            {
                yield return Until(WalkerDrawn, 15, choice + " drawn");
                if (!_waitOk) yield break;
            }
            double walkSeconds = Math.Clamp(GameSettings.Float("walk-seconds", 12f), 2f, 120f);
            var rooms = new List<(int Map, int Entrance)>();
            foreach (var part in (GameSettings.Arg("walk-rooms") ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var p = part.Split(',');
                if (!int.TryParse(p[0], out int m) || (p.Length > 1 && !int.TryParse(p[1], out _)))
                { Finish(false, $"bad --walk-rooms part '{part}' (use MAP,ENTRANCE;...)"); yield break; }
                rooms.Add((m, p.Length > 1 ? int.Parse(p[1]) : 0));
            }
            // the start room counts too: the save's own room, walked
            rooms.Insert(0, (-1, 0));
            // review (B573): --walk-exit=MAP walks out of the start room by its exit to MAP first (the owner's sins09 to
            // sins04), so the walk-in is a walked exit's, not a jump's; its entry frames must all be the walker
            if (GameSettings.Arg("walk-exit") is { Length: > 0 } we && int.TryParse(we, out int exitMap))
                rooms.Insert(1, (exitMap, -2));
            bool bad = false;
            foreach (var (map, entrance) in rooms)
            {
                var t = new RoomTally();
                bool walked = entrance == -2;
                if (map >= 0)
                {
                    if (walked)
                    {
                        yield return WalkOut(host, map);
                        if (!_waitOk) { bad = true; continue; }
                    }
                    else
                    {
                        _jumpMap = map;
                        _jumpEntrance = entrance;
                        yield return Jump(host);
                        if (!_waitOk) { _lines.Add($"room {map}: the jump was refused"); bad = true; continue; }
                    }
                    double entryEnd = Time.realtimeSinceStartupAsDouble + 120;
                    while (!FieldReady() && Time.realtimeSinceStartupAsDouble < entryEnd && !_finish)
                    {
                        if (host.View.Current is { } es && !es.World.MapChange && es.World.Map == map) t.Count(host, entry: true);
                        if (host.View.Current is { } bs && bs.World.Battle && Time.realtimeSinceStartupAsDouble > _nextTap)
                            if (DriveBattle(host, bs)) _nextTap = Time.realtimeSinceStartupAsDouble + 0.6;
                        yield return null;
                    }
                    if (!FieldReady()) { _lines.Add($"room {map}: no control within 120 s ({Describe()})"); bad = true; continue; }
                    // a walked exit's walk-in keeps the walker on every visible frame the game shows Tidus walking in
                    // (frames under the fade-in are logged, not judged)
                    if (walked && t.EntryShown < t.EntryFrames) bad = true;
                }
                int here = host.View.Current!.World.Map;
                string level = host.View.Current.World.Level;
                var dirs = new[] { new Vector2(0.15f, 1f), new Vector2(1f, -0.1f), new Vector2(-0.15f, -1f), new Vector2(-1f, 0.1f) };
                double start = Time.realtimeSinceStartupAsDouble;
                bool shot = false;
                while (Time.realtimeSinceStartupAsDouble - start < walkSeconds && !_finish)
                {
                    int leg = (int)((Time.realtimeSinceStartupAsDouble - start) / 1.5);
                    GameInput.SyntheticStick = dirs[leg % dirs.Length] * 0.6f;
                    var now = host.View.Current;
                    // a jump the room's own script turned into another room, or a battle: counted no further
                    if (now == null || now.World.Map != here) break;
                    if (now.World.Battle)
                    {
                        GameInput.SyntheticStick = Vector2.zero;
                        if (Time.realtimeSinceStartupAsDouble > _nextTap && DriveBattle(host, now)) _nextTap = Time.realtimeSinceStartupAsDouble + 0.6;
                        yield return null;
                        continue;
                    }
                    t.Count(host, entry: false);
                    if (!shot && Time.realtimeSinceStartupAsDouble - start > 1.0 && FieldReady())
                    {
                        GameInput.SyntheticStick = Vector2.zero;
                        shot = true;
                        yield return Shot($"room-{here}-{choice}");
                        if (_finish) yield break;
                        continue;
                    }
                    yield return null;
                }
                GameInput.SyntheticStick = Vector2.zero;
                string entered = $"entry {t.EntryShown}/{t.EntryFrames} visible frames drawn as the walker"
                    + (t.EntryNoLeader > 0 ? $" ({t.EntryNoLeader} with no leader found)" : "")
                    + (t.EntryLoading > 0 ? $" ({t.EntryLoading} while the walker's model loaded)" : "")
                    + (t.EntryHanded > 0 ? $" ({t.EntryHanded} handed back)" : "")
                    + (t.EntryFadingFrames > 0 ? $", {t.EntryFadingShown}/{t.EntryFadingFrames} while fading" : "");
                string line = $"room {here} {level}{(walked ? " (walked in)" : "")}: {entered}"
                    + $"; walking {t.Shown}/{t.Frames} drawn as the walker"
                    + (t.Loading > 0 ? $" ({t.Loading} while the walker's model loaded)" : "")
                    + $", {t.StoryUnderControl} Tidus frames under control, {t.Flips} flips"
                    + $"{(t.Swapped > 0 ? $", {t.Swapped} frames of a leader the game swapped ({t.SwappedModel}, status {WalkModel.Status})" : "")}"
                    + $"; mini-game states [{t.States}]";
                _lines.Add(line);
                Debug.Log("ffx selftest walk-model: " + line);
                // the choice "story" counts nothing (it is the comparison run)
                if (WalkModel.Chosen && (t.StoryUnderControl > 0 || t.Flips > 0 || t.Frames == 0)) bad = true;
            }
            Finish(!bad, string.Join("; ", _lines));
        }

        private double _nextTap;

        /// <summary>
        /// Touches one worker (<c>--walk-sphere</c>, a save sphere), confirms its window, cancels out of the save
        /// screen and waits for control: every frame the game draws the leader it must be drawn as the walker.
        /// </summary>
        private IEnumerator Sphere(GameHost host)
        {
            yield return LoadMod();
            if (!_waitOk) yield break;
            if (GameSettings.Arg("walk-sphere") is not { Length: > 0 } text || !int.TryParse(text, out int worker))
            { Finish(false, "sphere mode needs --walk-sphere=WORKER (a save sphere's worker id; the census mode lists them)"); yield break; }
            yield return Until(FieldReady, 120, "the field with the player's control");
            if (!_waitOk) yield break;
            if (GameSettings.Arg("walk-jump") is { Length: > 0 })
            {
                yield return Jump(host);
                if (!_waitOk) { Finish(false, $"cannot reach room {_jumpMap} (entry {_jumpEntrance}): the jump was refused"); yield break; }
                yield return Until(FieldReady, 120, $"room {_jumpMap} with the player's control");
                if (!_waitOk) yield break;
            }
            string choice = WalkerChoice();
            if (!Choose(choice)) { Finish(false, $"cannot choose {choice}"); yield break; }
            yield return Until(WalkerDrawn, 15, choice + " drawn");
            if (!_waitOk) yield break;
            Debug.Log("ffx selftest walk-model: field: " + Describe());
            var log = new EventLog(host) { Detail = true };
            log.Mark("baseline");
            var t = new EventTally { Story = host.View.Current?.World.Story.ToString() ?? "" };
            yield return CensusTalk(host, log, worker, t, "sphere");
            string line = t.Line(worker);
            Debug.Log(line);
            if (!t.Started)
            {
                Finish(false, t.Refused.Length > 0 ? $"worker {worker}: talk refused: {t.Refused}"
                    : $"worker {worker}: nothing started within 2 s ({Describe()})");
                yield break;
            }
            if (!t.EndedFree) { Finish(false, $"worker {worker}: the event did not end within {_censusMax:0} s: {line}"); yield break; }
            if (t.HandBack > 0)
            {
                Finish(false, $"worker {worker}: the leader was drawn as another model for {t.HandBack} frames (longest run "
                    + $"{t.LongestHandBack}): {line}");
                yield break;
            }
            Finish(true, $"worker {worker}: the walker stayed through all {t.WalkerThrough} frames the game drew the leader: {line}");
        }

        // ---- cost ----

        private static ProfilerRecorder Recorder(string name)
        {
            try { return ProfilerRecorder.StartNew(ProfilerCategory.Render, name); }
            catch (ArgumentException) { return default; }
        }

        private static double Ms(ProfilerRecorder r) => r.Valid && r.Count > 0 && r.LastValue > 0 ? r.LastValue * 1e-6 : -1;

        private IEnumerator Cost(ModRuntime mods)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            var main = Recorder("CPU Main Thread Frame Time");
            var wait = Recorder("CPU Main Thread Present Wait Time");
            var gfxWait = Recorder("Gfx.WaitForPresentOnGfxThread");
            var render = Recorder("CPU Render Thread Frame Time");
            var gpu = Recorder("GPU Frame Time");
            try
            {
                foreach (var (name, value) in new[] { ("none-1", "story"), ("auron-1", "auron"), ("none-2", "story"), ("auron-2", "auron") })
                {
                    Choose(value);
                    double warm = Time.realtimeSinceStartupAsDouble + 2.0;
                    while (Time.realtimeSinceStartupAsDouble < warm) yield return null;
                    bool shown = WalkModel.Status == WalkModel.StatusShown;
                    if (shown != (value != "story")) { Finish(false, $"cost {name}: shown={shown}: {Describe()}"); yield break; }
                    var work = new List<double>(8192); var renderMs = new List<double>(8192); var gpuMs = new List<double>(8192);
                    var gap = new List<double>(8192);
                    double end = Time.realtimeSinceStartupAsDouble + _costSeconds;
                    while (Time.realtimeSinceStartupAsDouble < end)
                    {
                        yield return null;
                        gap.Add(Time.unscaledDeltaTime * 1000.0);
                        double m = Ms(main);
                        if (m > 0) work.Add(Math.Max(0, m - Math.Max(Math.Max(Ms(wait), 0), Math.Max(Ms(gfxWait), 0))));
                        double r = Ms(render);
                        if (r > 0) renderMs.Add(r);
                        double g = Ms(gpu);
                        if (g > 0) gpuMs.Add(g);
                    }
                    string line = $"cost {name} (frames {gap.Count}): mainWork {Stat(work)}, render {Stat(renderMs)}, gpu {Stat(gpuMs)}; gap {Stat(gap)} "
                        + $"({Screen.width}x{Screen.height} {SystemInfo.graphicsDeviceType})";
                    _lines.Add(line);
                    Debug.Log("ffx selftest walk-model: " + line);
                }
            }
            finally
            {
                if (main.Valid) main.Dispose();
                if (wait.Valid) wait.Dispose();
                if (gfxWait.Valid) gfxWait.Dispose();
                if (render.Valid) render.Dispose();
                if (gpu.Valid) gpu.Dispose();
                Application.targetFrameRate = 60;
            }
        }

        private static string Stat(List<double> values)
        {
            if (values.Count == 0) return "n/a";
            values.Sort();
            double sum = 0;
            foreach (var v in values) sum += v;
            double p95 = values[Math.Min(values.Count - 1, (int)(values.Count * .95))];
            double p99 = values[Math.Min(values.Count - 1, (int)(values.Count * .99))];
            return string.Format(CultureInfo.InvariantCulture, "mean {0:F3} / p95 {1:F3} / p99 {2:F3} ms", sum / values.Count, p95, p99);
        }

        private void Finish(bool pass, string why)
        {
            if (_finish) return;
            _finish = true;
            GameInput.SyntheticStick = Vector2.zero;
            string line = $"ffx selftest: {(pass ? "PASS" : "FAIL")} (selftest-walk-model {_mode}: {why})";
            if (pass) Debug.Log(line); else Debug.LogError(line);
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForSecondsRealtime(1.5f);
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
