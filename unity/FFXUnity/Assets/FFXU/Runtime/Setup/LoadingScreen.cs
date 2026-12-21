#nullable enable
using System;
using System.Collections;
using System.IO;
using FFXU.Runtime.Media;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.Setup
{
    /// <summary>
    /// Hosts <see cref="LoadingView"/> on a panel of its own above the game's UI, for every run with a game: while the
    /// shown area is not the game's current one (the next map imports), the view lists the files and turns a showcase.
    /// Automated runs never show it, except its own check (<c>--loading-check</c>): self-tests, benches and the sweep's
    /// pictures, any developer-save run (<see cref="UserSettings.Automated"/>) and the other checks' pictures and
    /// benches (<see cref="PictureFlags"/>). <c>--no-loading-screen</c> turns it off.
    ///
    /// <c>--loading-check=DIR --devsave=N --loading-next=M</c> (pictures in DIR, with an explicit <c>--data-dir</c> under
    /// .scratch): from developer save N, once its room shows, loads developer save M (a room not imported yet: the
    /// screen with its list and, after the first room's weapon, a showcase), then N again (a quick change back, with
    /// no screen), then M again (a revisit: its import cached, its model read again). It pictures the list at its
    /// tallest (both groups full) and fails if any part of it runs past its box. It logs the waits and ends the
    /// player with <c>ffx loading: PASS</c> or <c>FAIL</c>. With
    /// <c>--no-loading-screen</c> or <c>--no-showcase</c> it measures the same waits without the screen or its showcase.
    /// </summary>
    [DefaultExecutionOrder(210)]
    public sealed class LoadingScreen : MonoBehaviour
    {
        internal static LoadingScreen? Instance { get; private set; }
        private LoadingView? _view;
        private PanelSettings? _settings;
        private readonly ShowcaseMemory _memory = new();
        private readonly LoadingWaitRule _waitRule = new();
        private bool _off;
        private int _nextNote;
        private bool _lastLoadDucked;
        private double _loadDuckedSince = -1;
        private Func<int, string>? _weaponOf;
        // the party's weapon names by gear record and language, asked of the game once each
        private readonly System.Collections.Generic.Dictionary<(long Record, byte Language), string> _weaponNames = new();
        /// <summary>The checks whose pictures or timings a loading screen would spoil (beside <see cref="UserSettings.Automated"/>).</summary>
        internal static readonly string[] PictureFlags = { "--map-shots", "--map-bench", "--look-shot", "--look-bench", "--battle-ui-shots", "--firstrun-shot-dir", "--movie-screenshot" };
        /// <summary>True while the screen is up (or fading); the check and the timing read it.</summary>
        internal bool Shown { get; private set; }
        /// <summary>The screen is off for this run (<c>--no-loading-screen</c>, picture and timing runs).</summary>
        internal bool Off => _off;
        /// <summary>True on frames where LateUpdate passed waiting=true to LoadingView.</summary>
        internal bool Waiting => _view?.Waiting ?? false;
        /// <summary>Current opacity of LoadingView (0..1).</summary>
        internal float Alpha => _view?.Alpha ?? 0f;
        /// <summary>True while the screen is at full opacity.</summary>
        internal bool FullyShown => _view?.FullyShown ?? false;
        /// <summary>The spare staged during play, and whether the screen's first visible frame already showed its model.</summary>
        internal string SpareReady => _view?.SpareReady ?? "";
        internal bool ModelOnFirstFrame => _view?.ModelOnFirstFrame ?? false;
        internal double SpareMs => _view?.SpareMs ?? 0;
        internal long SpareBytes => _view?.SpareBytes ?? 0;
        internal long SpareDelta => _view?.SpareDelta ?? 0;
        internal string ShowcaseShown => _view?.ShowcaseShown ?? "";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            var host = GameHost.Instance;
            if (host != null && !GameSettings.Flag("no-game")) host.gameObject.AddComponent<LoadingScreen>();
        }

        private void Awake()
        {
            Instance = this;
            bool check = GameSettings.Arg("loading-check") != null;
            _off = GameSettings.Flag("no-loading-screen")
                || IsAutomated(Environment.GetCommandLineArgs(), GameSettings.Int("devsave", 0)) && !check
                    && !GameSettings.Flag("selftest-popin") && !GameSettings.Flag("selftest-load-hold")
                    && !GameSettings.Flag("selftest-results-load-flash") && !GameSettings.Flag("selftest-load-anywhere");
            if (check) StartCoroutine(Check(GameSettings.Arg("loading-check")!));
        }

        /// <summary>Whether a run with <paramref name="args"/> takes pictures or timings the screen must stay out of.</summary>
        internal static bool IsAutomated(string[] args, int devsave)
        {
            if (FpsHud.IsAutomated(args) || UserSettings.IsAutomated(args, devsave)) return true;
            foreach (var arg in args)
                foreach (var flag in PictureFlags)
                    if (arg.StartsWith(flag, StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>Lane B280: the panel scale the screen draws at: the Interface scale's, at most
        /// <see cref="LoadingView.MaxPanelScale"/> (its list's box is window percent and holds its rows only up to
        /// it).</summary>
        internal static float Scale => Mathf.Min(UI.InterfaceScale.Current, LoadingView.MaxPanelScale);

        private void Build()
        {
            _settings = ScriptableObject.CreateInstance<PanelSettings>();
            _settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            _settings.referenceResolution = new Vector2Int(1280, 720);
            _settings.screenMatchMode = PanelScreenMatchMode.Expand;
            _settings.scale = Scale; // lane B280
            _settings.sortingOrder = UI.PanelSortOrder.LoadingScreen; // above the game's UI, below the welcome
            _settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("GameUiTheme");
            // a child of its own: a UIDocument on GameHost's object would take in the panels made under it later
            var layer = new GameObject("Loading screen");
            layer.SetActive(false);
            layer.transform.SetParent(transform, false);
            var doc = layer.AddComponent<UIDocument>();
            doc.panelSettings = _settings;
            layer.SetActive(true);
            var root = doc.rootVisualElement;
            root.pickingMode = PickingMode.Ignore;
            root.style.position = Position.Absolute; root.style.left = 0; root.style.top = 0; root.style.right = 0; root.style.bottom = 0;
            if (Resources.Load<StyleSheet>("ffxu-setup") is { } sheet) root.styleSheets.Add(sheet);
            if (Resources.Load<Font>("Lato-Regular") is { } font) root.style.unityFont = font;
            _view = new LoadingView(root);
        }

        private void SetLoadDucked(bool on, string level, string shown)
        {
            GameAudio.LoadDucked = on;
            if (on == _lastLoadDucked) return;
            double now = Time.realtimeSinceStartupAsDouble;
            _lastLoadDucked = on;
            if (on)
            {
                _loadDuckedSince = now;
                Debug.Log($"ffx: audio-duck: +LoadDucked level={level} shown={shown}");
            }
            else
            {
                double ms = _loadDuckedSince >= 0 ? Math.Max(0.0, (now - _loadDuckedSince) * 1000.0) : 0.0;
                _loadDuckedSince = -1;
                Debug.Log(FormattableString.Invariant($"ffx: audio-duck: -LoadDucked held={ms:F0}ms level={level} shown={shown}"));
            }
        }

        private void LateUpdate()
        {
            // lane B280: the screen's list and name follow the Interface scale as the game UI does (its layout is in
            // window percent, so only the text's size changes), up to the size its list's box holds
            if (_settings != null)
            {
                float scale = Scale;
                if (Mathf.Abs(_settings.scale - scale) > 1e-4f) _settings.scale = scale;
            }
            var world = StateView3D.Instance;
            Tick(GameHost.Instance, world != null, world?.MapLevel, world?.LoadHeld ?? false, world?.Library,
                Time.realtimeSinceStartupAsDouble);
        }

        internal void Clear(GameHost? host)
        {
            if (Saves.LoadCover.Rule.Active) Saves.LoadCover.Fail();
            SetLoadDucked(false, "", "");
            _waitRule.Reset();
            _view?.Clear();
            if (Shown)
            {
                (host ?? GameHost.Instance)?.Capture(this, false);
                Shown = false;
            }
        }

        internal void Tick(GameHost? host, bool hasWorld, string? mapLevel, bool loadHeld, ClassicLibrary? library, double now, float? deltaTime = null)
        {
            // lane B148/B287: clear the loading screen and every hold it owns when the game is not running or has stopped
            // (quit to title, failed load, crash restart) so it never stays up over recovery UI or keeps input/audio held
            if (host is not { Started: true, GameStopped: false } || host.Game is { IsRunning: false })
            {
                Clear(host);
                return;
            }
            if (GameAudio.LoadDucked && !Saves.LoadCover.Rule.Active) SetLoadDucked(false, "", "");
            if (host.View.Current is not { } snapshot) return;
            if (!hasWorld) return;
            string level = snapshot.World.Level;
            if (_off)
            {
                var offCover = Saves.LoadCover.Rule;
                if (offCover.Active)
                    offCover.Holding(now, level, mapLevel ?? "",
                        snapshot.World.MapChange, loadHeld, snapshot.World.EventFrame);
                SetLoadDucked(false, level, mapLevel ?? "");
                return;
            }
            bool shown = mapLevel == level;
            // what the showcase may turn: the shown room's weapons and objects, looked at now and then
            if (shown && Time.frameCount >= _nextNote)
            {
                _nextNote = Time.frameCount + 30;
                _memory.Note(snapshot.Actors, _weaponOf ??= Weapon);
            }
            bool resultsCovering = snapshot.Menus.BattleEnd.Open
                || Ui.Instance?.Battle?.End is { Covering: true };
            bool waiting = _waitRule.ShouldWait(
                mapLevel,
                level,
                MapPrefetch.IsMapLevel(level),
                snapshot.World.Battle,
                resultsCovering,
                SetupFlow.Instance is { Covering: true },
                MovieView.Instance is { Showing: true },
                now);
            // Lane B148: a load holds the cover from its press until the loaded room is shown (B95's rule), through a
            // battle being left or a scene the load takes over; one that leaves a scene shows it at once.
            var cover = Saves.LoadCover.Rule;
            bool loadCover = cover.Active && cover.Holding(now, level, mapLevel ?? "",
                snapshot.World.MapChange, loadHeld, snapshot.World.EventFrame);
            bool immediate = loadCover && cover.Immediate;
            SetLoadDucked(loadCover && cover.DuckAudio, level, mapLevel ?? "");
            waiting |= loadCover;
            // lane B141: a room shown under the screen keeps it until its foliage is revealed (the foliage holds the game)
            if (!waiting && Shown && Looks.Foliage.FoliageRuntime.Instance is { RevealHolding: true }) waiting = true;
            // Build during play too, so the next showcase can be instantiated before a wait begins.
            if (_view == null) { if (!waiting && !shown) return; Build(); }
            _view!.Tick(waiting, now, library, _memory, immediate, deltaTime);
            // While it shows, the screen holds the input: Escape opens no PC menu behind it (the menu draws below,
            // at sort order 10) and held keys are let go, so nothing moves unseen (PcMenuRouting: screenCaptured).
            if (_view.Visible != Shown) host.Capture(this, _view.Visible);
            Shown = _view.Visible;
        }

        // The member's weapon in the game's text: asked of the game once per weapon (the screen notes the room every
        // half second or so, all through play).
        private string Weapon(int member)
        {
            var host = GameHost.Instance;
            if (host?.Game is not { } game || host.View.Current is not { } s || member < 0 || member >= s.Save.Members.Count) return "";
            var gear = s.Save.Members[member].WeaponGear;
            if (!gear.Used) return "";
            var key = (Interop.FfxGame.GearRecord(gear), s.World.Language);
            if (!_weaponNames.TryGetValue(key, out var name))
                _weaponNames[key] = name = MessageView.Clean(game.WeaponName(key.Item1, MessageView.LanguageCode(key.Language)));
            return name;
        }

        // ---- the check -------------------------------------------------------------------------------------------

        private IEnumerator Check(string dir)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 240);
            bool Late() => Time.realtimeSinceStartupAsDouble > deadline;
            int first = GameSettings.Int("devsave", 0), next = GameSettings.Int("loading-next", 0);
            var data = GameSettings.Arg("data-dir");
            if (first <= 0 || next <= 0 || data == null || !data.Replace('\\', '/').Contains("/.scratch/"))
            { Finish(false, "use --loading-check=DIR --devsave=N --loading-next=M with a --data-dir under .scratch"); yield break; }
            dir = Path.GetFullPath(dir);
            Directory.CreateDirectory(dir);
            GameHost? host = null;
            StateView3D? world = null;
            // 1. the first room (a cold data folder: its own wait is the first visit)
            var firstWait = new Wait();
            while (!Late() && ((host = GameHost.Instance) is not { Started: true } || (world = StateView3D.Instance) == null)) yield return null;
            if (Late()) { Finish(false, "the game never started"); yield break; }
            while (!Late() && !InControl(host!, world!)) { firstWait.Tick(this); yield return null; }
            if (Late()) { Finish(false, "the first room never showed"); yield break; }
            string firstLevel = host!.View.Current!.World.Level;
            Debug.Log($"ffx loading: room 1 {firstLevel} shown; the screen was up {firstWait.Up:F2}s of the wait, files listed {firstWait.MostListed}");
            // let the room's people and their weapons arrive, so the memory holds a weapon
            for (double until = Time.realtimeSinceStartupAsDouble + 4; Time.realtimeSinceStartupAsDouble < until;) yield return null;
            string remembered = string.Join(", ", Remembered());
            Debug.Log($"ffx loading: the showcase may turn: {remembered}; weapons held: {Holders(host.View.Current!)}");
            // 2. a room not visited: the screen, its list, a showcase
            if (!host.Game!.RequestDevSave(next)) { Finish(false, $"developer save {next}: {host.Game.LastError}"); yield break; }
            bool listShot = false, fullShot = false, showcaseShot = false;
            string overflow = "";
            // pools pictured so far: the base wait's own pick counts here, not later — once the screen hides, a
            // borrowed aeon or party member goes back to its cache and the view's pick is cleared (lane B414)
            var seenPools = new System.Collections.Generic.HashSet<string>();
            while (!Late() && host.View.Current?.World.Level == firstLevel) yield return null;
            var secondWait = new Wait();
            string secondLevel = host.View.Current?.World.Level ?? "";
            while (!Late() && world!.MapLevel != host.View.Current?.World.Level)
            {
                secondWait.Tick(this);
                if (_view is { FullyShown: true } view)
                {
                    var l = view.Listed;
                    if (!listShot && (l.Loading + l.Loaded >= 12 || l.Loading + l.Loaded >= 3 && Time.realtimeSinceStartupAsDouble - secondWait.UpAt > 1.0))
                    { listShot = true; yield return Shot(dir, "1-first-visit-list"); }
                    if (!showcaseShot && view.ShowcaseShown.Length > 0 && Time.realtimeSinceStartupAsDouble - secondWait.UpAt > 1.0)
                    {
                        showcaseShot = true;
                        Debug.Log($"ffx loading: showcase screen: model {view.ShowcaseShown} pool={view.PickPool} clip={view.PickClip} frame={view.PickFrame}"
                            + $" pools g={view.GearPoolCount} a={view.AeonPoolCount} p={view.PartyPoolCount}");
                        yield return Shot(dir, "2-showcase");
                        if (seenPools.Add(view.PickPool))
                            yield return Shot(dir, $"6-showcase-{view.PickPool}-{view.ShowcaseShown}");
                    }
                    // the list at its tallest: both groups full, each with its "and N more"
                    if (!fullShot && l.Loaded == LoadingView.LoadedRoom && l.MoreLoaded > 0 && (l.Loading == LoadingView.LoadingRoom || l.MoreLoading > 0 || Time.realtimeSinceStartupAsDouble - secondWait.UpAt > 2.5))
                    { fullShot = true; yield return Shot(dir, "5-full-list"); }
                    if (overflow.Length == 0 && view.Overflows) overflow = $"the list runs past its box with {l.Loading}+{l.MoreLoading} loading, {l.Loaded}+{l.MoreLoaded} loaded";
                }
                yield return null;
            }
            secondLevel = host.View.Current?.World.Level ?? secondLevel;
            Debug.Log($"ffx loading: room 2 {secondLevel}: the wait took {secondWait.Seconds:F2}s, the screen up {secondWait.Up:F2}s, "
                + $"files listed {secondWait.MostListed}, showcase {(secondWait.Showcase.Length > 0 ? secondWait.Showcase : "none")}, "
                + $"the full list {(fullShot ? "pictured" : "not reached")}, {(overflow.Length > 0 ? overflow : "the list fits its box")}");
            // 3. back to the first room (kept parked: a quick change); pictures through the change prove no flash
            while (!Late() && !InControl(host, world!)) yield return null;
            for (double until = Time.realtimeSinceStartupAsDouble + 1; Time.realtimeSinceStartupAsDouble < until;) yield return null;
            if (!host.Game.RequestDevSave(first)) { Finish(false, $"developer save {first}: {host.Game.LastError}"); yield break; }
            bool duringShot = false;
            while (!Late() && host.View.Current?.World.Level == secondLevel) yield return null;
            var backWait = new Wait();
            while (!Late() && world!.MapLevel != host.View.Current?.World.Level)
            {
                backWait.Tick(this);
                // the wait's first frame: the room left stays drawn, no screen comes up
                if (!duringShot) { duringShot = true; yield return Shot(dir, "3-quick-change-during"); }
                yield return null;
            }
            backWait.Tick(this);
            yield return Shot(dir, "4-quick-change-after");
            Debug.Log($"ffx loading: back to {host.View.Current?.World.Level}: the wait took {backWait.Seconds:F2}s, the screen up {backWait.Up:F2}s");
            // 4. the second room again: its import is cached now, its model was dropped (a revisit)
            while (!Late() && !InControl(host, world!)) yield return null;
            for (double until = Time.realtimeSinceStartupAsDouble + 1; Time.realtimeSinceStartupAsDouble < until;) yield return null;
            if (!host.Game.RequestDevSave(next)) { Finish(false, $"developer save {next}: {host.Game.LastError}"); yield break; }
            string backLevel = host.View.Current?.World.Level ?? "";
            while (!Late() && host.View.Current?.World.Level == backLevel) yield return null;
            var againWait = new Wait();
            while (!Late() && world!.MapLevel != host.View.Current?.World.Level) { againWait.Tick(this); yield return null; }
            againWait.Tick(this);
            Debug.Log($"ffx loading: room 2 again {host.View.Current?.World.Level}: the wait took {againWait.Seconds:F2}s, the screen up {againWait.Up:F2}s");
            // 5. lane B414: more loading screens, each logged with its model, pool, clip and frame, and a still of
            // each pool pictured once. The showcase draws at random from three resident pools (gear, staged aeons,
            // held party members), so the waits cycle saves until every pool has been pictured or the rounds run
            // out; a pool with nothing resident (aeons before their preload finishes, a room with no weapons seen)
            // can never be pictured, and that is logged, not failed.
            var extras = new System.Collections.Generic.List<int>();
            foreach (var part in (GameSettings.Arg("loading-extra") ?? "").Split(',',
                StringSplitOptions.RemoveEmptyEntries))
                if (int.TryParse(part, out int save) && save > 0 && save != first && save != next) extras.Add(save);
            int screens = secondWait.Showcase.Length > 0 ? 1 : 0, extraIdx = 0;
            // --no-showcase (the list-alone baseline) shows no model: no rounds, and no screen count to pass
            bool showcase = !LoadingView.NoShowcase && !GameSettings.Flag("no-loading-screen");
            for (int round = 0; showcase && round < 16 && !Late() && (screens < 6 || seenPools.Count < 3); round++)
            {
                int save = extraIdx < extras.Count ? extras[extraIdx++] : round % 2 == 0 ? next : first;
                while (!Late() && !InControl(host, world!)) yield return null;
                for (double until = Time.realtimeSinceStartupAsDouble + 1; Time.realtimeSinceStartupAsDouble < until;) yield return null;
                if (!host.Game!.RequestDevSave(save)) { Debug.Log($"ffx loading: developer save {save}: {host.Game.LastError}"); continue; }
                string wasLevel = host.View.Current?.World.Level ?? "";
                double askedAt = Time.realtimeSinceStartupAsDouble;
                while (!Late() && host.View.Current?.World.Level == wasLevel
                    && Time.realtimeSinceStartupAsDouble - askedAt < 8) yield return null;
                if (host.View.Current?.World.Level == wasLevel) continue; // the save shares this room: no wait here
                var oneWait = new Wait();
                bool logged = false;
                while (!Late() && world!.MapLevel != host.View.Current?.World.Level)
                {
                    oneWait.Tick(this);
                    if (_view is { FullyShown: true } view && view.ShowcaseShown.Length > 0
                        && Time.realtimeSinceStartupAsDouble - oneWait.UpAt > 1.0)
                    {
                        if (!logged)
                        {
                            logged = true;
                            screens++;
                            Debug.Log($"ffx loading: showcase screen {screens}: model {view.ShowcaseShown} "
                                + $"pool={view.PickPool} clip={view.PickClip} frame={view.PickFrame}"
                                + $" pools g={view.GearPoolCount} a={view.AeonPoolCount} p={view.PartyPoolCount}");
                            if (seenPools.Add(view.PickPool))
                                yield return Shot(dir, $"6-showcase-{view.PickPool}-{view.ShowcaseShown}");
                        }
                    }
                    yield return null;
                }
            }
            string pools = seenPools.Count > 0 ? string.Join("/", seenPools) : "none";
            Debug.Log($"ffx loading: showcase screens {screens}, pools pictured {pools}"
                + (seenPools.Count < 3 ? $" (a pool with nothing resident is never shown; wanted gear/aeons/party)" : ""));
            bool quick = backWait.Seconds >= LoadingView.Delay || backWait.Up == 0;
            // without the screen (--no-loading-screen, the timing's baseline) only the waits are measured
            bool screen = !GameSettings.Flag("no-loading-screen");
            bool ok = !Late() && quick && (!screen || secondWait.Up > 0 && secondWait.MostListed >= 3 && listShot
                && overflow.Length == 0 && (!showcase || screens >= 6));
            Finish(ok, $"first visit {secondWait.Seconds:F2}s with the screen up {secondWait.Up:F2}s and {secondWait.MostListed} files listed"
                + $"{(overflow.Length > 0 ? " (" + overflow + ")" : "")}; "
                + $"showcase '{secondWait.Showcase}' (remembered: {remembered}); the change back {backWait.Seconds:F2}s, screen up {backWait.Up:F2}s; "
                + $"the revisit {againWait.Seconds:F2}s, screen up {againWait.Up:F2}s; showcase screens {screens}, pools {pools}");
        }

        private static bool InControl(GameHost host, StateView3D world) => host.View.Current is { } s && s.World.PlayerControl && !s.World.MapChange
            && MapPrefetch.IsMapLevel(s.World.Level) && world.MapLevel == s.World.Level;

        // each weapon actor, the slot it is bound to and that actor's model (why a name is there or not)
        private static string Holders(Api.Snapshot s)
        {
            var text = new System.Text.StringBuilder();
            foreach (var a in s.Actors)
            {
                if (a.Model.Length == 0 || a.Model[0] != 'w') continue;
                string holder = "none";
                foreach (var b in s.Actors) if (b.Slot == a.Parent) { holder = b.Model; break; }
                text.Append($"{a.Model}@{a.Slot}->{a.Parent} ({holder}, member {ShowcaseMemory.Owner(a, s.Actors)}); ");
            }
            return text.Length == 0 ? "none" : text.ToString();
        }

        private System.Collections.Generic.IEnumerable<string> Remembered()
        {
            foreach (var e in _memory.Entries) yield return e.Name.Length > 0 ? $"{e.Model} ({e.Name})" : e.Model;
        }

        /// <summary>One wait as the check saw it: how long, how long the screen was up, what it listed and turned.</summary>
        private sealed class Wait
        {
            private readonly double _start = Time.realtimeSinceStartupAsDouble;
            private double _last;
            public double Up, UpAt;
            public int MostListed;
            public string Showcase = "";
            public double Seconds => _last - _start;
            public void Tick(LoadingScreen screen)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (screen.Shown) { if (Up == 0) UpAt = now; Up += now - Math.Max(_last, _start); }
                _last = now;
                if (screen._view is { } view)
                {
                    var l = view.Listed;
                    MostListed = Math.Max(MostListed, l.Loading + l.MoreLoading + l.Loaded + l.MoreLoaded);
                    if (view.ShowcaseShown.Length > 0) Showcase = view.ShowcaseShown;
                }
            }
        }

        private static IEnumerator Shot(string dir, string name)
        {
            yield return new WaitForEndOfFrame();
            var file = Path.Combine(dir, $"{name}-{UnityEngine.Screen.width}x{UnityEngine.Screen.height}.png");
            var texture = ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(file, texture.EncodeToPNG());
            Destroy(texture);
            Debug.Log($"ffx loading: picture {file}");
        }

        private void Finish(bool pass, string why)
        {
            Debug.Log($"ffx loading: {(pass ? "PASS" : "FAIL")} ({why})");
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForEndOfFrame();
            yield return null;
            SelfTestExit.Quit(pass ? 0 : 1);
        }

        private void OnDestroy()
        {
            Clear(GameHost.Instance);
            if (Instance == this) Instance = null;
            _view?.Dispose();
            if (_settings != null)
            {
                if (Application.isPlaying) Destroy(_settings);
                else DestroyImmediate(_settings);
            }
        }
    }
}
